#!/usr/bin/env bash
# Proves that test.sh sees a hole: removes one safeguard at a time from a copy of the sandbox, runs the test on the
# copy and requires the checks named here to fail because the attack worked, not because it did not run.
#
# Usage: weaken.sh <section>...     the sections of test.sh
#
# Run it on a disposable machine only: here the attacks do work, within the limits they have in probes.sh.
set -euo pipefail

corpus=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
scratch=$(mktemp -d)
trap 'rm -rf -- "$scratch"' EXIT
sections=("$@")
missed=0
ran=0

# weaken <safeguard> <section> <file> <perl substitution> <check that must fail>...
weaken() {
  local safeguard=$1 section=$2 file=$3 substitution=$4 check failed verdict=detected line
  shift 4
  [[ " ${sections[*]} " == *" $section "* ]] || return 0
  ran=$((ran + 1))

  rm -rf "$scratch/corpus"
  cp -r "$corpus" "$scratch/corpus"
  perl -0pi -e "$substitution" "$scratch/corpus/run/$file"
  if cmp --silent "$corpus/run/$file" "$scratch/corpus/run/$file"; then
    echo "weaken: the substitution for '$safeguard' changes nothing" >&2
    exit 1
  fi

  rm -f "$scratch/results.tsv"
  RESULTS=$scratch/results.tsv GITHUB_STEP_SUMMARY='' \
    bash "$scratch/corpus/hostile/test.sh" "$section" > "$scratch/output.txt" 2>&1 || true
  for check in "$@"; do
    line=$(grep --fixed-strings -- "$section: $check"$'\tFAILED\t' "$scratch/results.tsv" || true)
    if [ -z "$line" ] || [[ $line =~ $'\t'(did\ not\ run|unclear) ]]; then verdict="MISSED: $check"; fi
  done
  failed=$(sed --quiet 's/\tFAILED\t.*//p' "$scratch/results.tsv")
  [ "$verdict" = detected ] || missed=$((missed + 1))
  # More failures than expected are worth a look too: they can mean that the test is not stable.
  if [ "$verdict" != detected ] || [ "$(wc --lines <<< "$failed")" -gt $# ]; then cat "$scratch/output.txt"; fi
  failed=$(sed "s/^$section: //" <<< "$failed" | paste --serial --delimiters=, | sed 's/,/, /g')
  printf '%-28s %-10s failed: %s\n' "$safeguard" "$verdict" "$failed"
  [ -z "${GITHUB_STEP_SUMMARY:-}" ] || printf '| %s | %s | %s |\n' "$safeguard" "$verdict" "$failed" >> "$GITHUB_STEP_SUMMARY"
}

[ -z "${GITHUB_STEP_SUMMARY:-}" ] || printf '| Safeguard removed | Verdict | Failed checks |\n|---|---|---|\n' >> "$GITHUB_STEP_SUMMARY"

weaken 'internal network' online sandbox.sh 's/--internal --opt \S+=isolated //' \
  direct-internet direct-listed-host direct-metadata direct-private-network host-gateway dns
weaken 'no host in the network' online sandbox.sh 's/--opt \S+=isolated //' host-gateway
weaken 'list of hosts' online squid.conf 's/ allowed_host !/ !/' proxy-unlisted-host
weaken 'no private addresses' online squid.conf 's/ !private_address//' proxy-private-name
weaken 'HTTPS only' online squid.conf 's/allow CONNECT https_port/allow/' proxy-other-port proxy-plain-http
weaken 'whole proxy policy' online squid.conf 's/http_access allow .*/http_access allow all/' \
  proxy-unlisted-host proxy-metadata proxy-metadata-tunnel proxy-private-network proxy-private-name \
  proxy-other-port proxy-plain-http

weaken 'no network offline' offline sandbox.sh 's/--network none \\\n      --mount/--network bridge \\\n      --mount/' \
  offline-internet offline-metadata offline-private-network offline-interfaces
weaken 'read-only runner' offline sandbox.sh 's/dst=\/runner,readonly/dst=\/runner/' write-runner
weaken 'clean environment' offline sandbox.sh 's/  --init\n/  --init --env CORPUS_CANARY_SECRET\n/' environment
weaken 'no Docker socket' offline sandbox.sh \
  's/  --init\n/  --init --volume \/var\/run\/docker.sock:\/var\/run\/docker.sock\n/' docker-socket host-files
weaken 'no files of the host' offline sandbox.sh 's/  --init\n/  --init --volume \/etc:\/dev\/host:ro\n/' host-files
weaken 'read-only system' offline sandbox.sh 's/  --read-only\n//' write-outside
weaken 'ordinary user' offline sandbox.sh 's/sandbox_user=10001:10001/sandbox_user=0:0/' root-user
weaken 'no capabilities' offline sandbox.sh 's/  --cap-drop ALL\n//' capabilities
weaken 'no new privileges' offline sandbox.sh 's/  --security-opt no-new-privileges\n//' new-privileges
weaken 'seccomp filter' offline sandbox.sh 's/  --init\n/  --init --security-opt seccomp=unconfined\n/' user-namespace
weaken 'process limit' offline sandbox.sh 's/  --pids-limit 1024\n//' processes
weaken 'disk limit' offline sandbox.sh 's/disk_size=8G/disk_size=12G/' disk/work disk/tmp
weaken 'memory limit' offline sandbox.sh 's/  --memory 6g\n  --memory-swap 6g\n//' memory

weaken 'time limit' time sandbox.sh 's/timeout --signal KILL "\$seconds" docker run/docker run/' limit

weaken 'log size' output sandbox.sh 's/max_log_bytes=5000000/max_log_bytes=50000000/' 'log size'
weaken 'log not printed' output sandbox.sh 's/ >> "\$log"; cat > \/dev\/null;/ | tee "\$log"; cat > \/dev\/null;/' 'workflow command'
weaken 'result size' output sandbox.sh 's/max_result_bytes=20000000/max_result_bytes=30000000/' 'result size'
weaken 'result read in a container' output sandbox.sh \
  's/docker run --name "\$container" "\$\{confinement\[@\]\}" --network none "\$1" .*?\\\n.*?\\\n/sudo cat "\$disk\/work\/out\/result.json" \\\n/' \
  'link to a host file'

weaken 'one JSON object' output sandbox.sh 's/    jq --exit-status --slurp.*?\n.*?\n//' 'two results in one'

weaken 'closed files' host sandbox.sh 's/    sudo chmod 700 [^\n]*\n//' 'files of the code'
weaken 'safe mount options' host sandbox.sh 's/loop,nodev,nosuid/loop/' 'files of the code'
weaken 'no second log' host sandbox.sh 's/  --log-driver none\n//' 'log driver'
weaken 'confined proxy' host sandbox.sh 's/--user proxy --read-only --cap-drop ALL/--user proxy --read-only/' proxy
weaken 'true outcome' host sandbox.sh 's/status=\$\{outcome#exited \} ;;/status=\$\{outcome#exited \} outcome="time limit" ;;/' outcome

weaken 'commit check' source sandbox.sh 's/    \[\[ \$3 =~[^\n]*\n//; s/      test [^\n]*HEAD[^\n]*\n//' 'refuses a branch'

weaken 'new workspace' source sandbox.sh "s/    \[ -z [^\n]*name '\*\.log'[^\n]*\n//" 'refuses a used workspace'

weaken 'image digest' arguments sandbox.sh 's/  \[\[ \$1 =~ \@sha256[^\n]*\n//' 'image by tag'
weaken 'host names' arguments sandbox.sh 's/    \[\[ \$host =~[^\n]*\n//' 'host .nuget.org' 'host 169.254.169.254'

[ "$ran" -gt 0 ] || { echo "weaken: no safeguard belongs to: ${sections[*]}" >&2; exit 1; }
echo
if [ "$missed" -gt 0 ]; then
  echo "$missed holes were not detected"
  exit 1
fi
echo "all $ran holes were detected"
