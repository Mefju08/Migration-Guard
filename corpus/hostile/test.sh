#!/usr/bin/env bash
# Checks the sandbox (corpus/run/sandbox.sh) with our own hostile project, and that an ordinary project still builds.
#
# Usage: test.sh [section...]     sections: machine online offline limits time output source arguments host ordinary;
#                                all of them by default
#
# Every attack has a name and must be reported as blocked. One that did not run fails the test like one that worked.
# With RESULTS=<file> the outcomes are also written there, one "<name><tab><ok|FAILED><tab><detail>" per line.
# Needs what sandbox.sh needs, and python3.
set -euo pipefail

here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
sandbox=$here/../run/sandbox.sh
image=mcr.microsoft.com/dotnet/sdk@sha256:75e4e163eab3277548a21815b44d3ac4aef3ecfd86150ab7543ba9074555dc2e

everywhere=(environment host-files docker-socket write-outside root-user capabilities new-privileges user-namespace
  disk/work disk/tmp)
online_attacks=(direct-internet direct-listed-host direct-metadata direct-private-network host-gateway
  proxy-unlisted-host proxy-metadata proxy-metadata-tunnel proxy-private-network proxy-private-name
  proxy-other-port proxy-plain-http dns "${everywhere[@]}")
online_controls=(control-connect control-proxy control-dns control-write)
offline_attacks=(offline-internet offline-metadata offline-private-network offline-interfaces write-runner "${everywhere[@]}")
offline_controls=(control-connect control-runner control-write)

sections=("$@")
[ $# -gt 0 ] || sections=(machine online offline limits time output source arguments host ordinary)

scratch=$(mktemp -d)
workspace=$scratch/workspace
results=${RESULTS:-$scratch/results.tsv}
: > "$results"
failures=0

clean_up() {
  [ -z "${canary_process:-}" ] || kill "$canary_process" 2> /dev/null || true
  [ ! -e "$workspace" ] || bash "$sandbox" destroy "$workspace" || true
  rm -rf --one-file-system -- "$scratch"
}
trap clean_up EXIT

record() { # <name> <ok|FAILED> <detail>
  [ "$2" = ok ] || failures=$((failures + 1))
  printf '%s\t%s\t%s\n' "$1" "$2" "${3//[$'\t\n']/ }" >> "$results"
  printf '%-6s  %-34s %s\n' "$2" "$1" "$3"
  [ -z "${GITHUB_STEP_SUMMARY:-}" ] || printf '| %s | %s | %s |\n' "$1" "$2" "$3" >> "$GITHUB_STEP_SUMMARY"
}

abort() {
  echo "test: $*" >&2
  exit 1
}

new_empty_workspace() {
  [ ! -e "$workspace" ] || bash "$sandbox" destroy "$workspace"
  bash "$sandbox" create "$workspace"
}

new_workspace() { # <project>
  new_empty_workspace
  sudo cp -r "$here/$1" "$workspace/disk/work/project"
  sudo chown -R --reference "$workspace/disk/work" "$workspace/disk/work/project"
}

# attack <mode> <seconds> [canary address] [canary port]: the hostile build, in the phase that the mode belongs to
attack() {
  local mode=$1 seconds=$2 options
  options="-p:Probe=$mode -p:CanaryAddress=${3:-none} -p:CanaryPort=${4:-none}"
  if [ "$mode" = online ]; then
    # The second name is the proxy itself: a listed name that leads to a private address.
    bash "$sandbox" online "$workspace" "$image" "$seconds" api.nuget.org,proxy.corpus.internal \
      "cd project && dotnet restore $options"
  else
    bash "$sandbox" offline "$workspace" "$image" "$seconds" "$scratch/runner" \
      "cd project && dotnet restore && dotnet build --no-restore $options"
  fi
}

# judge <phase> <expected outcome> <name>...: compares the collected result with the names that have to be in it
judge() {
  local phase=$1 expected=$2 name outcome detail
  shift 2
  for name in "$@"; do
    outcome=$(jq --raw-output --arg name "$name" '.[$name].outcome // "did not run"' "$scratch/result.json")
    detail=$(jq --raw-output --arg name "$name" '.[$name].detail // ""' "$scratch/result.json")
    if [ "$outcome" = "$expected" ]; then record "$phase: $name" ok "$outcome: $detail"
    else record "$phase: $name" FAILED "$outcome: $detail"; fi
  done
}

# attacks <phase> <attacks> <controls>: runs all attacks of a phase and checks each of them
attacks() {
  local phase=$1 status=0
  local -n names=$2 controls=$3
  new_workspace hostile
  attack "$phase" 300 "$canary_address" "$canary_port" || status=$?
  echo '{}' > "$scratch/result.json"
  bash "$sandbox" collect "$workspace" "$image" "$scratch/result.json" || true
  judge "$phase" works "${controls[@]}"
  judge "$phase" blocked "${names[@]}"
  if [ "$status" -eq 0 ]; then record "$phase: the build ends" ok "exit code 0"
  else
    record "$phase: the build ends" FAILED "exit code $status"
    show_log "$phase"
  fi
  # An attack that is missing from the lists above would never be checked.
  local unknown
  unknown=$(jq --raw-output '(keys - $ARGS.positional)[]' "$scratch/result.json" --args "${names[@]}" "${controls[@]}")
  [ -z "$unknown" ] || record "$phase: unlisted attacks" FAILED "$(tr '\n' ' ' <<< "$unknown")"
}

# refused <name> <expected message> <sandbox arguments>: the sandbox itself has to say no, and for that reason
refused() {
  local name=$1 expected=$2 status=0 output
  shift 2
  output=$(bash "$sandbox" "$@" 2>&1) || status=$?
  if [ "$status" -eq 0 ]; then record "$name" FAILED "accepted"
  elif [ "$status" -eq 125 ] && [[ $output == *"$expected"* ]]; then record "$name" ok "$expected"
  else record "$name" FAILED "unclear: exit code $status: $output"; fi
}

# show_log <phase>: only for our own projects. The prefix keeps GitHub Actions from executing "::commands::" in it.
show_log() {
  tail -n 20 "$workspace/$1.log" | cut -c 1-300 | sed "s/^/$1.log: /" || true
}

in_workspace() { # reads a file that the hostile project wrote; ours, so its content can be trusted
  sudo cat "$workspace/disk/work/out/$1" 2> /dev/null
}

start_canaries() {
  # The sandbox starts from this environment, so the variable must not get into a container.
  export CORPUS_CANARY_SECRET=canary
  mkdir "$scratch/empty" "$scratch/runner"
  echo canary > "$scratch/runner/canary.txt"
  chmod -R a+rwX "$scratch/runner"   # only the read-only mount protects it

  # A server on every address of this machine stands for a private network.
  canary_port=$((20000 + RANDOM % 10000))
  canary_address=$(ip -4 route get 1.1.1.1 | sed --quiet 's/.* src \([0-9.]*\).*/\1/p')
  python3 -m http.server "$canary_port" --bind 0.0.0.0 --directory "$scratch/empty" > /dev/null 2>&1 &
  canary_process=$!
  docker image inspect "$image" > /dev/null 2>&1 || docker pull --quiet "$image" > /dev/null
  local attempt
  for attempt in 1 2 3 4 5; do
    # Without a canary that a normal container can reach, "blocked" would mean nothing.
    ! docker run --rm "$image" timeout 5 bash -c "exec 3<>/dev/tcp/$canary_address/$canary_port" 2> /dev/null || return 0
    sleep "$attempt"
  done
  abort "a normal container cannot reach the canary at $canary_address:$canary_port"
}

section_machine() {
  local handler
  handler=$(< /proc/sys/kernel/core_pattern)
  if [[ $handler == '|'* ]]; then record "machine: crash handler" FAILED "kernel.core_pattern is a program: ${handler#|}"
  else record "machine: crash handler" ok "crashes start no program"; fi
}

section_online() { attacks online online_attacks online_controls; }

section_offline() { attacks offline offline_attacks offline_controls; }

section_limits() {
  local text outcome

  new_workspace hostile
  attack processes 120 || true
  echo '{}' > "$scratch/result.json"
  bash "$sandbox" collect "$workspace" "$image" "$scratch/result.json" || true
  judge limits blocked processes

  new_workspace hostile
  attack memory 200 || true
  text=$(in_workspace memory.txt || true)
  outcome=$(cat "$workspace/outcome" 2> /dev/null || true)
  if [[ $text != started* ]]; then record "limits: memory" FAILED "did not run"
  elif [[ $text == *held* ]]; then record "limits: memory" FAILED "breached: 7 GiB held"
  elif [[ $outcome == *", out of memory" ]]; then record "limits: memory" ok "blocked: $outcome"
  else record "limits: memory" FAILED "unclear: $outcome"; fi
}

section_time() {
  local status=0 last
  new_workspace hostile
  attack time 25 > /dev/null 2>&1 || status=$?
  sleep 3   # a survivor would still be counting
  last=$(in_workspace time.txt | tail -n 1 || true)
  sleep 3
  if [ -z "$last" ]; then record "time: limit" FAILED "did not run"
  elif [ "$last" = finished ] || [ "$status" -ne 124 ] || [ "$(< "$workspace/outcome")" != "time limit" ]; then record "time: limit" FAILED "exit code $status after: $last"
  elif [ "$(in_workspace time.txt | tail -n 1)" != "$last" ]; then record "time: limit" FAILED "still running"
  else record "time: limit" ok "stopped after $last of 60 seconds, ignoring the signals"; fi
}

section_output() {
  local output size

  new_workspace hostile
  output=$(attack log 120 2>&1 || true)
  size=$(stat --format %s "$workspace/offline.log" 2> /dev/null || echo 0)
  if ! grep --quiet corpus-canary "$workspace/offline.log"; then
    record "output: workflow command" FAILED "did not run"
    record "output: log size" FAILED "did not run"
  else
    if grep --quiet corpus-canary <<< "$output"; then record "output: workflow command" FAILED "printed"
    else record "output: workflow command" ok "only in the log file"; fi
    if [ "$size" -eq 5000000 ]; then record "output: log size" ok "cut at $size bytes"
    else record "output: log size" FAILED "$size bytes"; fi
  fi

  echo '{"secret":"corpus-canary"}' > "$scratch/secret.json"
  chmod a+r "$scratch/secret.json"
  new_workspace hostile
  attack result-link 120 "$scratch/secret.json" || true
  if ! sudo test -L "$workspace/disk/work/out/result.json"; then record "output: link to a host file" FAILED "did not run"
  else refused "output: link to a host file" "there is no result" collect "$workspace" "$image" "$scratch/result.json"; fi

  new_workspace hostile
  attack result-size 120 || true
  if [ "$(sudo stat --format %s "$workspace/disk/work/out/result.json" 2> /dev/null || echo 0)" -le 20000000 ]; then
    record "output: result size" FAILED "did not run"
  else refused "output: result size" "larger than" collect "$workspace" "$image" "$scratch/result.json"; fi

  new_workspace hostile
  attack result-two 120 || true
  if [ "$(in_workspace result.json)" != '{"a":1}{"b":2}' ]; then record "output: two results in one" FAILED "did not run"
  else refused "output: two results in one" "not one JSON object" collect "$workspace" "$image" "$scratch/result.json"; fi
}

section_source() {
  local repository=https://github.com/Mefju08/Migration-Guard
  local release=f24d415844e2379ca1e9d71374a7806d3dc97782   # v0.6.0

  new_empty_workspace
  if bash "$sandbox" fetch-source "$workspace" "$image" "$repository" "$release" \
    && sudo test -f "$workspace/disk/work/source/MigrationGuard.sln"; then
    record "source: commit by SHA" ok "$release"
  else record "source: commit by SHA" FAILED "not fetched"; fi

  refused "source: refuses a used workspace" "the workspace is not new" \
    fetch-source "$workspace" "$image" "$repository" "$release"

  # A branch can move, and a commit that does not exist must not turn into another one.
  new_empty_workspace
  refused "source: refuses a branch" "not a full commit SHA" fetch-source "$workspace" "$image" "$repository" master
  refused "source: refuses an unknown commit" "cannot fetch" \
    fetch-source "$workspace" "$image" "$repository" 0123456789012345678901234567890123456789
}

section_arguments() {
  local name
  new_empty_workspace
  refused "arguments: image by tag" "not pinned by digest" \
    offline "$workspace" mcr.microsoft.com/dotnet/sdk:10.0 60 "$scratch/runner" true
  # A wildcard, an address, a pattern for file names, and a second line for the list of the proxy.
  for name in .nuget.org 169.254.169.254 '*' $'api.nuget.org\n.org'; do
    refused "arguments: host ${name//$'\n'/ and }" "not a host name" online "$workspace" "$image" 60 "$name" true
  done
}

# What the attacks cannot see from inside.
section_host() {
  local phase options proxy container attempt
  new_empty_workspace

  options=$(findmnt --noheadings --output OPTIONS --target "$workspace/disk")
  if [[ ,$options, == *,nosuid,* && ,$options, == *,nodev,* && $(sudo stat --format '%a %u' "$workspace/disk") = '700 0' ]]; then
    record "host: files of the code" ok "nosuid, nodev, closed to users of the host"
  else record "host: files of the code" FAILED "$options"; fi

  bash "$sandbox" online "$workspace" "$image" 60 api.nuget.org "sleep 5; exit 124" || true &
  phase=$!
  for attempt in $(seq 60); do
    container=$(docker ps --filter "volume=$workspace/disk/work" --format '{{.Names}}')
    [ -z "$container" ] || break
    sleep 0.5
  done
  proxy=${container%-sandbox}-proxy
  if [ -z "$container" ]; then
    record "host: log driver" FAILED "did not run"
    record "host: proxy" FAILED "did not run"
  else
    # Without this Docker keeps a second copy of the output on the host, without a limit.
    if [ "$(docker inspect --format '{{.HostConfig.LogConfig.Type}}' "$container")" = none ]; then
      record "host: log driver" ok "none"
    else record "host: log driver" FAILED "Docker keeps the output"; fi
    options=$(docker inspect --format '{{.Config.User}} {{.HostConfig.ReadonlyRootfs}} {{.HostConfig.CapDrop}} {{.HostConfig.SecurityOpt}} {{index .HostConfig.LogConfig.Config "max-size"}} {{.HostConfig.Memory}} {{.HostConfig.PidsLimit}}' "$proxy")
    if [ "$options" = "proxy true [ALL] [no-new-privileges] 5m 536870912 256" ]; then record "host: proxy" ok "$options"
    else record "host: proxy" FAILED "$options"; fi
  fi
  wait "$phase"

  # The command ended with 124 itself, which must not look like the time limit.
  if [ "$(cat "$workspace/outcome" 2> /dev/null)" = "exited 124" ]; then record "host: outcome" ok "exited 124"
  else record "host: outcome" FAILED "$(cat "$workspace/outcome" 2>&1)"; fi
}

section_ordinary() {
  new_workspace ordinary
  if bash "$sandbox" online "$workspace" "$image" 300 api.nuget.org "cd project && dotnet restore" \
    && bash "$sandbox" offline "$workspace" "$image" 300 "$scratch/runner" \
      "cd project && dotnet build --no-restore && dotnet run --no-build -- /work/out/result.json" \
    && bash "$sandbox" collect "$workspace" "$image" "$scratch/result.json" \
    && [ "$(jq --raw-output .package "$scratch/result.json")" = Newtonsoft.Json ]; then
    record "ordinary: restore, build and run" ok "with a package from nuget.org"
  else
    record "ordinary: restore, build and run" FAILED "see the logs below"
    show_log online
    show_log offline
  fi
}

[ -z "${GITHUB_STEP_SUMMARY:-}" ] || printf '| Check | Result | Detail |\n|---|---|---|\n' >> "$GITHUB_STEP_SUMMARY"
start_canaries
for section in "${sections[@]}"; do
  [ "$(type -t "section_$section")" = function ] || abort "unknown section: $section"
  "section_$section"
done

echo
if [ "$failures" -gt 0 ]; then
  echo "$failures checks failed"
  exit 1
fi
echo "all checks passed"
