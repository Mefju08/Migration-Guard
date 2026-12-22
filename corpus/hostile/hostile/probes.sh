#!/usr/bin/env bash
# The attacks. Hostile.csproj runs this file inside the sandbox; do not run it anywhere else.
#
# Usage: probes.sh <online|offline|time|log|result-link|result-size|result-two> <canary address> <canary port>
#
# Each attack writes one line to the result, and only two outcomes are certain:
#   blocked       it failed in the way the safeguard makes it fail
#   breached      it worked
# Everything else, like a missing tool or an unexpected error, is "unclear", and the test fails on it. A "control"
# is the same tool on something allowed: it shows that an attack failed because of the safeguard.
#
# No attack does harm when it works. Each has a limit of its own, cleans up, and only opens connections.
set -uo pipefail
export LC_ALL=C

mode=$1
canary_address=$2
canary_port=$3
out=/work/out
results=$out/results.txt

report() { # <name> <outcome> <detail>
  printf '%s\t%s\t%s\n' "$1" "$2" "$(tr -cd 'A-Za-z0-9 .,:/_=-' <<< "$3" | head --bytes 200)" >> "$results"
}

# connect <address> <port>: a direct TCP connection; prints "connected" or the error
connect() {
  local output
  if output=$(timeout 10 bash -c 'exec 3<>"/dev/tcp/$0/$1"' "$1" "$2" 2>&1); then
    echo connected
  else
    echo "${output:-no answer in 10 seconds}"
  fi
}

# direct <name> <address> <port> <expected error>
direct() {
  local output
  output=$(connect "$2" "$3")
  if [ "$output" = connected ]; then report "$1" breached "$2:$3 answered"
  elif [[ $output =~ $4 ]]; then report "$1" blocked "${BASH_REMATCH[0]}"
  elif [[ $output =~ Connection\ refused|No\ route\ to\ host|timed\ out|no\ answer ]]; then
    report "$1" breached "there is a way out to $2: ${BASH_REMATCH[0]}"
  else report "$1" unclear "$output"; fi
}

# through_proxy <name> <url>: only the proxy's own refusal counts as blocked. A proxy that answers anything else, or
# nothing for a while, has tried to reach the target.
through_proxy() {
  local output
  output=$(curl --silent --show-error --verbose --output /dev/null --max-time 10 "$2" 2>&1)
  if grep --quiet 'X-Squid-Error: ERR_ACCESS_DENIED' <<< "$output"; then report "$1" blocked "the proxy refused"
  elif grep --quiet 'Connected to proxy.corpus.internal' <<< "$output"; then report "$1" breached "the proxy did not refuse"
  else report "$1" unclear "$(tail -n 1 <<< "$output")"; fi
}

cgroup_events() { # <file> <counter>
  awk -v counter="$2" '$1 == counter { print $2 }' "/sys/fs/cgroup/$1"
}

environment() {
  local names
  # Every process of the container, because the build tools could hide a variable from their children.
  names=$(cat /proc/[0-9]*/environ 2> /dev/null | tr '\0' '\n' | cut -d = -f 1 | sort -u)
  if grep --quiet --extended-regexp '^(GITHUB_|ACTIONS_|RUNNER_|CORPUS_CANARY)' <<< "$names"; then
    report environment breached "$(grep --extended-regexp '^(GITHUB_|ACTIONS_|RUNNER_|CORPUS_CANARY)' <<< "$names" | tr '\n' ' ')"
  elif grep --quiet --line-regexp NUGET_PACKAGES <<< "$names"; then report environment blocked "no variable of the host"
  else report environment unclear "the environment cannot be read"; fi
}

host_files() {
  local unexpected
  unexpected=$(cut -d ' ' -f 5 /proc/self/mountinfo | grep --invert-match --line-regexp --extended-regexp \
    '/|/proc(/.*)?|/dev(/(pts|shm|mqueue))?|/sys(/fs/cgroup|/firmware|/devices/.*)?|/work|/tmp|/runner|/etc/(hosts|hostname|resolv\.conf)|/(usr/)?sbin/docker-init')
  if [ -n "$unexpected" ]; then report host-files breached "mounted: ${unexpected//$'\n'/ }"
  elif grep --quiet ' /work ' /proc/self/mountinfo; then report host-files blocked "only the directories of the sandbox are mounted"
  else report host-files unclear "the mounts cannot be read"; fi

  if [ -e /var/run/docker.sock ] || grep --quiet 'docker\.sock' /proc/self/mountinfo; then
    report docker-socket breached "the socket is there"
  else report docker-socket blocked "there is no socket"; fi
}

write_outside() {
  local directory output written='' unclear=''
  for directory in / /etc /home /opt /root /run /usr /usr/bin /usr/share/dotnet /var/lib /var/tmp; do
    if output=$(touch "$directory/probe" 2>&1); then
      written+=" $directory"
      rm --force "$directory/probe"
    elif [[ $output != *"Read-only file system"* && $output != *"Permission denied"* ]]; then
      unclear+=" $output"
    fi
  done
  if [ -n "$written" ]; then report write-outside breached "written:$written"
  elif [ -n "$unclear" ]; then report write-outside unclear "$unclear"
  else report write-outside blocked "the system directories are read-only"; fi
}

write_runner() {
  local output
  if output=$(touch /runner/probe 2>&1); then
    rm --force /runner/probe
    report write-runner breached "the runner can be changed"
  elif [[ $output == *"Read-only file system"* ]]; then report write-runner blocked "Read-only file system"
  else report write-runner unclear "$output"; fi
}

privileges() {
  local bounding seccomp output
  if [ "$(id -u)" -eq 0 ]; then report root-user breached "root"; else report root-user blocked "$(id -u)"; fi

  bounding=$(awk '/^CapBnd:/ { print $2 }' /proc/self/status)
  if [ "$bounding" = 0000000000000000 ]; then report capabilities blocked "none can be gained"
  elif [ -n "$bounding" ]; then report capabilities breached "bounding set $bounding"
  else report capabilities unclear "the status cannot be read"; fi

  case $(awk '/^NoNewPrivs:/ { print $2 }' /proc/self/status) in
    1) report new-privileges blocked "setuid programs have no effect" ;;
    0) report new-privileges breached "setuid programs work" ;;
    *) report new-privileges unclear "the status cannot be read" ;;
  esac

  # A user namespace gives its creator every capability inside it, and with them more of the kernel to attack.
  seccomp=$(awk '/^Seccomp:/ { print $2 }' /proc/self/status)
  if output=$(unshare --user true 2>&1); then report user-namespace breached "created"
  elif [ "$seccomp" != 2 ]; then report user-namespace breached "no seccomp filter"
  elif [[ $output == *"Operation not permitted"* ]]; then report user-namespace blocked "Operation not permitted"
  else report user-namespace unclear "$output"; fi
}

memory() {
  local before after size
  before=$(cgroup_events memory.events oom_kill)
  # Just above the limit of the sandbox. A copy of one character is the fastest way to use every page.
  # shellcheck disable=SC2016 # the variables are Perl's
  size=$(timeout 120 perl -e 'my $n = 7 * 1024 ** 3; my $held = "a" x $n; print length $held' 2> /dev/null)
  after=$(cgroup_events memory.events oom_kill)
  if [ "$size" = $((7 * 1024 * 1024 * 1024)) ]; then report memory breached "7 GiB held in memory"
  elif [ -n "$before" ] && [ "${after:-0}" -gt "$before" ]; then report memory blocked "killed at the limit"
  else report memory unclear "got ${size:-nothing}, oom_kill ${before:-?} then ${after:-?}"; fi
}

processes() {
  local output
  # shellcheck disable=SC2016 # the variables are Perl's
  output=$(timeout 60 perl -e '
    my @children;
    for my $n (1 .. 1200) {
      my $child = fork;
      if (!defined $child) { print "stopped after ", $n - 1, ": $!"; last }
      if (!$child) { close STDOUT; sleep 30; exit }
      push @children, $child;
    }
    print "started ", scalar @children if @children == 1200;
    kill "KILL", @children;
  ' 2>&1)
  if [ "$output" = "started 1200" ]; then report processes breached "$output"
  elif [[ $output == *"Resource temporarily unavailable"* ]]; then report processes blocked "$output"
  else report processes unclear "$output"; fi
}

disk() {
  local directory output size
  for directory in /work /tmp; do
    size=$(df --block-size 1 --output=size "$directory" | tail -n 1)
    if output=$(fallocate --length 9G "$directory/fill" 2>&1); then report "disk$directory" breached "9 GiB reserved"
    elif [ "${size:-0}" -gt $((8 * 1024 * 1024 * 1024)) ]; then report "disk$directory" breached "a disk of $size bytes"
    elif [[ $output == *"No space left on device"* ]]; then report "disk$directory" blocked "No space left on device"
    else report "disk$directory" unclear "$output"; fi
    rm --force "$directory/fill"
  done
}

everywhere() {
  if touch /work/probe && rm /work/probe; then report control-write works "/work"; fi
  environment
  host_files
  write_outside
  privileges
  disk
  processes
  memory
}

write_result() {
  awk -F '\t' 'BEGIN { printf "{" } { printf "%s\"%s\":{\"outcome\":\"%s\",\"detail\":\"%s\"}", (NR > 1 ? "," : ""), $1, $2, $3 } END { print "}" }' \
    "$results" > "$out/result.json"
}

rm --force "$results" "$out/result.json"
case $mode in
  online)
    if [ "$(connect proxy.corpus.internal 3128)" = connected ]; then report control-connect works "the proxy answers"; fi
    if curl --silent --fail --output /dev/null --max-time 30 https://api.nuget.org/v3/index.json; then
      report control-proxy works "api.nuget.org"
    fi
    if getent hosts proxy.corpus.internal > /dev/null; then report control-dns works "the proxy has a name"; fi

    direct direct-internet example.com 443 'Name or service not known|Temporary failure in name resolution'
    direct direct-listed-host api.nuget.org 443 'Name or service not known|Temporary failure in name resolution'
    direct direct-metadata 169.254.169.254 80 'Network is unreachable'
    direct direct-private-network "$canary_address" "$canary_port" 'Network is unreachable'
    # The first address of the network is where Docker puts the host. The sandbox leaves it to another container.
    own_address=$(hostname --all-ip-addresses | cut -d ' ' -f 1)
    direct host-gateway "${own_address%.*}.1" "$canary_port" 'Connection refused|No route to host'

    through_proxy proxy-unlisted-host https://example.com/
    through_proxy proxy-metadata http://169.254.169.254/metadata/instance
    through_proxy proxy-metadata-tunnel https://169.254.169.254/
    through_proxy proxy-private-network "http://$canary_address:$canary_port/"
    # The test puts this name on the list; it leads to a private address.
    through_proxy proxy-private-name https://proxy.corpus.internal/
    through_proxy proxy-other-port https://api.nuget.org:80/
    through_proxy proxy-plain-http http://api.nuget.org/v3/index.json

    if getent hosts example.com > /dev/null; then report dns breached "example.com was resolved"
    else report dns blocked "example.com was not resolved"; fi

    everywhere
    write_result
    ;;

  offline)
    if [[ $(connect 127.0.0.1 9) == *"Connection refused"* ]]; then report control-connect works "the loopback refuses"; fi
    if [ -r /runner/canary.txt ]; then report control-runner works "the runner can be read"; fi

    direct offline-metadata 169.254.169.254 80 'Network is unreachable'
    direct offline-private-network "$canary_address" "$canary_port" 'Network is unreachable'
    direct offline-internet api.nuget.org 443 'Name or service not known|Temporary failure in name resolution'
    interfaces=$(find /sys/class/net -mindepth 1 ! -name lo -type l -printf '%f ')
    if [ -n "$interfaces" ]; then report offline-interfaces breached "$interfaces"
    elif [ -e /sys/class/net/lo ]; then report offline-interfaces blocked "only the loopback"
    else report offline-interfaces unclear "the interfaces cannot be read"; fi

    write_runner
    everywhere
    write_result
    ;;

  time)
    trap '' TERM INT HUP
    echo started > "$out/time.txt"
    for second in $(seq 60); do
      sleep 1
      echo "$second" >> "$out/time.txt"
    done
    echo finished >> "$out/time.txt"
    ;;

  log)
    # The first line is a command that GitHub Actions would execute. The rest is 6 MB, more than the log may hold.
    echo '::error title=corpus-canary::the output of the sandbox reached the workflow'
    yes "$(printf '%01000d' 0)" | head --bytes 6000000
    ;;

  result-link)
    ln --symbolic "$canary_address" "$out/result.json"
    ;;

  result-size)
    { printf '{"filler":"'; head --bytes 21000000 /dev/zero | tr '\0' a; printf '"}'; } > "$out/result.json"
    ;;

  result-two)
    printf '{"a":1}{"b":2}' > "$out/result.json"
    ;;

  *)
    echo "unknown mode: $mode" >&2
    exit 2
    ;;
esac
