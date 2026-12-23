#!/usr/bin/env bash
# Runs code we do not trust in disposable containers: restoring packages and building a project execute its code.
#
# Usage: sandbox.sh <command> <workspace> ...
#   create       <workspace>
#   fetch-source <workspace> <image> <https repository> <commit SHA>          first; the checkout is /work/source
#   online       <workspace> <image> <seconds> <host>[,<host>...] <command>   network: only these hosts, by HTTPS
#   offline      <workspace> <image> <seconds> <runner directory> <command>   no network; the directory is /runner
#   collect      <workspace> <image> <file>                                   copies /work/out/result.json
#   destroy      <workspace>
#
# <workspace> is a new directory on the host. Its /work and /tmp are kept between the phases. <image> must be
# pinned by digest. The exit code is the one of the command, 124 after the time limit and 125 when the sandbox
# itself could not do its job. The command can end with 124 or 125 too, so what really happened in the last phase is
# in <workspace>/outcome: "exited <code>" or "time limit", and nothing when the sandbox failed. "exited <code>, out of
# memory" means that the kernel killed at least one process at the memory limit.
#
# The output of a container never goes to our output, because GitHub Actions executes "::commands::" found there.
# It is in <workspace>/<command>.log, and the requests that reached the proxy are in <workspace>/proxy.log.
#
# What it does not stop: the proxy sees the name in the tunnel request but not the one inside TLS, so another site of
# the same content delivery network may be reachable. The code can also write any result it likes.
# A container shares the kernel with its host, so it is not a full security boundary. Run other people's code only
# on a disposable machine without secrets, never on a developer's one. Needs Linux, root by sudo, Docker 28 and jq.
set -euo pipefail

proxy_image=ubuntu/squid@sha256:6a097f68bae708cedbabd6188d68c7e2e7a38cedd05a176e1cc0ba29e3bbe029
proxy_name=proxy.corpus.internal
sandbox_user=10001:10001
disk_size=8G
max_log_bytes=5000000
max_result_bytes=20000000
fetch_seconds=600

here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)

fail() {
  echo "sandbox: $*" >&2
  exit 125
}

[ $# -ge 2 ] || fail "usage: sandbox.sh <command> <workspace> ..."
command=$1
workspace=$(realpath --canonicalize-missing -- "$2")
shift 2

disk=$workspace/disk
id=corpus-$$-$RANDOM
container=$id-sandbox
proxy=$id-proxy
inner_network=$id-inner
outer_network=$id-outer

confinement=(
  --init
  --pull never
  --user "$sandbox_user"
  --cap-drop ALL
  --security-opt no-new-privileges
  # The code can write only to its disk, mounted below, and to /dev/shm, which counts as memory.
  --read-only
  --mount "type=bind,src=$disk/work,dst=/work"
  --mount "type=bind,src=$disk/tmp,dst=/tmp"
  --memory 6g
  --memory-swap 6g
  --pids-limit 1024
  --log-driver none
  --hostname sandbox
  --workdir /work
  --env HOME=/work/home
  --env NUGET_PACKAGES=/work/packages
  --env DOTNET_CLI_TELEMETRY_OPTOUT=1
  --env DOTNET_NOLOGO=1
)

unfinished_workspace=
clean_up() {
  [ -z "$unfinished_workspace" ] || rm -r --one-file-system -- "$unfinished_workspace"
  docker rm --force "$container" "$proxy" > /dev/null 2>&1 || true
  docker network rm "$inner_network" "$outer_network" > /dev/null 2>&1 || true
}
trap clean_up EXIT
trap 'exit 125' INT TERM

require_workspace() {
  mountpoint --quiet "$disk" || fail "$workspace is not a workspace"
}

require_image() {
  [[ $1 =~ @sha256:[0-9a-f]{64}$ ]] || fail "the image is not pinned by digest: $1"
  docker image inspect "$1" > /dev/null 2>&1 || docker pull --quiet "$1" > /dev/null || fail "cannot pull $1"
}

# Every command that starts a container for the code goes through here.
enter() { # <image>
  require_workspace
  require_image "$1"
}

# run <log> <image> <seconds> <command> [docker options]
run() {
  local log=$1 image=$2 seconds=$3 script=$4 status=0 outcome
  shift 4
  [[ $seconds =~ ^[1-9][0-9]*$ ]] || fail "not a number of seconds: $seconds"

  rm -f "$workspace/outcome"
  # KILL, because the docker client answers every other signal by waiting for the container. The client is all it
  # stops: removing the container is what kills the code.
  timeout --signal KILL "$seconds" docker run --name "$container" "${confinement[@]}" "$@" \
    "$image" bash -c "$script" < /dev/null 2>&1 \
    | { head --bytes "$max_log_bytes" >> "$log"; cat > /dev/null; } \
    || status=${PIPESTATUS[0]}
  outcome=$(docker inspect "$container" 2> /dev/null --format \
    '{{.State.Status}} {{.State.ExitCode}}{{if .State.OOMKilled}}, out of memory{{end}}' || true)
  docker rm --force "$container" > /dev/null || fail "cannot remove the container $container"
  case "$status $outcome" in
    *' exited '*) status=${outcome#exited } status=${status%,*} ;;
    '137 running '*) status=124 outcome='time limit' ;;
    *) fail "the container did not run, see $log" ;;
  esac
  echo "$outcome" > "$workspace/outcome"
  return "$status"
}

# run_online <log> <image> <seconds> <hosts> <command>
run_online() {
  local log=$1 image=$2 seconds=$3 script=$5 status=0 host hosts
  mapfile -t -d , hosts < <(printf %s "$4")
  require_image "$proxy_image"

  : > "$workspace/allowed-hosts"
  for host in "${hosts[@]}"; do
    # A leading dot would allow every subdomain, and an address is not a name. The last label must have a letter.
    [[ $host =~ ^([a-z0-9-]+\.)+[a-z][a-z0-9-]*$ ]] || fail "not a host name: $host"
    echo "$host" >> "$workspace/allowed-hosts"
  done

  # "internal" removes the route out, and "isolated" the address that the host would have in the network.
  docker network create --internal --opt com.docker.network.bridge.gateway_mode_ipv4=isolated \
    "$inner_network" > /dev/null || fail "cannot create the inner network"
  docker network create "$outer_network" > /dev/null || fail "cannot create the outer network"

  docker run --detach --name "$proxy" --network "$outer_network" --pull never \
    --user proxy --read-only --cap-drop ALL --security-opt no-new-privileges --memory 512m --pids-limit 256 \
    --log-opt max-size=5m \
    --mount "type=bind,src=$here/squid.conf,dst=/etc/squid/squid.conf,readonly" \
    --mount "type=bind,src=$workspace/allowed-hosts,dst=/etc/squid/allowed-hosts,readonly" \
    --entrypoint squid "$proxy_image" -N -f /etc/squid/squid.conf > /dev/null || fail "cannot start the proxy"
  docker network connect --alias "$proxy_name" "$inner_network" "$proxy" || fail "cannot connect the proxy"
  timeout 30 bash -c 'until docker exec "$0" bash -c "exec 3<>/dev/tcp/127.0.0.1/3128" 2> /dev/null; do sleep 0.2; done' \
    "$proxy" || fail "the proxy does not answer"

  local url=http://$proxy_name:3128
  run "$log" "$image" "$seconds" "$script" --network "$inner_network" \
    --env "HTTP_PROXY=$url" --env "HTTPS_PROXY=$url" --env "http_proxy=$url" --env "https_proxy=$url" || status=$?
  docker logs "$proxy" >> "$workspace/proxy.log" 2>&1
  return "$status"
}

case $command in
  create)
    [ $# -eq 0 ] || fail "usage: sandbox.sh create <workspace>"
    [ ! -e "$workspace" ] || fail "$workspace already exists"
    # When a process crashes, the kernel would start this program outside the container, as root, and give it the
    # memory of the process.
    [[ $(< /proc/sys/kernel/core_pattern) != '|'* ]] \
      || fail "kernel.core_pattern starts a program on this machine; run: sudo sysctl --write kernel.core_pattern=core"
    unfinished_workspace=$workspace
    mkdir -p "$disk"
    # Reserved now, so that a full sandbox disk cannot fill the disk of the host.
    fallocate --length "$disk_size" "$workspace/disk.img" || fail "no room for a disk of $disk_size"
    mkfs.ext4 -q -E nodiscard "$workspace/disk.img"
    sudo mount -o loop,nodev,nosuid "$workspace/disk.img" "$disk"
    unfinished_workspace=
    sudo mkdir "$disk/work" "$disk/work/home" "$disk/work/out" "$disk/tmp"
    sudo chown -R "$sandbox_user" "$disk/work" "$disk/tmp"
    # Users of the host have no way into the files of the code, for example to follow its symbolic links.
    sudo chmod 700 "$disk"
    ;;

  fetch-source)
    [ $# -eq 3 ] || fail "usage: sandbox.sh fetch-source <workspace> <image> <https repository> <commit SHA>"
    enter "$1"
    [[ $2 =~ ^https://github\.com/[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$ ]] || fail "not a GitHub repository: $2"
    [[ $3 =~ ^[0-9a-f]{40}$ ]] || fail "not a full commit SHA: $3"
    # Code that already ran could have left a git configuration or a repository that lies about the commit.
    [ -z "$(find "$workspace" -maxdepth 1 -name '*.log' -print -quit)" ] || fail "the workspace is not new"
    # A phase of its own: nothing from the repository runs here, so the code cannot fake the check, and the phases
    # that do run it need no access to github.com. The whole history, because the analysis compares each migration with
    # the version before it.
    run_online "$workspace/fetch-source.log" "$1" "$fetch_seconds" github.com "
      set -eu
      git init --quiet /work/source
      cd /work/source
      git fetch --quiet --no-tags '$2' '$3'
      git -c advice.detachedHead=false checkout --quiet FETCH_HEAD
      test \"\$(git rev-parse HEAD)\" = '$3'
    " || fail "cannot fetch $3 from $2, see $workspace/fetch-source.log"
    ;;

  online)
    [ $# -eq 4 ] || fail "usage: sandbox.sh online <workspace> <image> <seconds> <hosts> <command>"
    enter "$1"
    run_online "$workspace/online.log" "$@"
    ;;

  offline)
    [ $# -eq 4 ] || fail "usage: sandbox.sh offline <workspace> <image> <seconds> <runner directory> <command>"
    enter "$1"
    [ -d "$3" ] || fail "no such directory: $3"
    run "$workspace/offline.log" "$1" "$2" "$4" --network none \
      --mount "type=bind,src=$(realpath -- "$3"),dst=/runner,readonly"
    ;;

  collect)
    [ $# -eq 2 ] || fail "usage: sandbox.sh collect <workspace> <image> <file>"
    enter "$1"
    # A container reads the file, so a symbolic link leads to a file of the container and never to one of the host.
    result=$workspace/result.json
    status=0
    docker run --name "$container" "${confinement[@]}" --network none "$1" timeout 60 bash -c \
      "test -f /work/out/result.json || exit 3; head --bytes $((max_result_bytes + 1)) /work/out/result.json" \
      > "$result" || status=$?
    [ "$status" -ne 3 ] || fail "there is no result"
    [ "$status" -eq 0 ] || fail "cannot read the result, exit code $status"
    [ "$(stat --format %s "$result")" -le "$max_result_bytes" ] || fail "the result is larger than $max_result_bytes bytes"
    jq --exit-status --slurp 'length == 1 and (.[0] | type == "object")' "$result" > /dev/null 2>&1 \
      || fail "the result is not one JSON object"
    cp -- "$result" "$2"
    ;;

  destroy)
    [ $# -eq 0 ] || fail "usage: sandbox.sh destroy <workspace>"
    require_workspace
    sudo umount "$disk"
    rm -r --one-file-system -- "$workspace"
    ;;

  *)
    fail "unknown command: $command"
    ;;
esac
