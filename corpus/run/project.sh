#!/usr/bin/env bash
# Builds one project of a manifest (corpus/manifest.json) in the sandbox and analyzes its migrations.
#
# Usage: project.sh <manifest> <owner/name> <runner directory> <output directory>
#
# <runner directory> has one published build of tools/MigrationGuard.Corpus per runtime: net10.0, net11.0.
# <output directory>/<owner_name>/ gets run.json, which says how far the project got, and result.json when it was
# analyzed. A project that does not build is a result too, so the exit code is 0; it is not 0 only when nothing could
# be written. Like sandbox.sh, on a disposable machine only.
#
# Only facts of our own form are printed: the logs of the sandbox can hold commands for GitHub Actions and pieces of
# other people's code.
set -euo pipefail

[ $# -eq 4 ] || { echo "usage: project.sh <manifest> <owner/name> <runner directory> <output directory>" >&2; exit 2; }
manifest=$1
name=$2
runner=$(realpath -- "$3")
output=$(realpath --canonicalize-missing -- "$4")/${name//\//_}
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
workspace=$(mktemp --directory)/workspace

project=$(jq --exit-status --arg name "$name" '.projects[] | select(.name == $name)' "$manifest") \
  || { echo "project: not in the manifest" >&2; exit 2; }
field() { jq --raw-output "$1" <<< "$project"; }

commit=$(field .commit)
sdk=$(field .sdk)
image=$(jq --raw-output --arg sdk "$sdk" '.images[$sdk]' "$manifest")
hosts=$(field '["api.nuget.org"] + (.hosts | keys) | join(",")')

# About the code of the project, not about how it is isolated: a warning must not stop a build that worked for the
# authors (a package can get a vulnerability report after the commit), and the tool needs the packages next to the
# assembly, as its documentation says.
properties='-p:TreatWarningsAsErrors=false -p:NuGetAudit=false -p:RunAnalyzers=false -p:CopyLocalLockFileAssemblies=true'

# The commands for the sandbox. A project is built from its own directory, because that is where the search for
# global.json starts.
restore=true
build=true
analyze='set --'
while IFS=$'\t' read -r path framework contexts; do
  enter=$(printf 'cd /work/source/%q' "$(dirname "$path")")
  file=$(printf %q "$(basename "$path")")
  restore+=" && $enter && dotnet restore $file $properties"
  build+=" && $enter && dotnet build $file --no-restore --framework $framework $properties"
  analyze+=" && $enter && assembly=\$(dotnet msbuild $file -p:TargetFramework=$framework $properties -getProperty:TargetPath)"
  for context in $contexts; do
    analyze+=" && set -- \"\$@\" \"\$assembly\" ${context%:*} ${context#*:}"
  done
done < <(field '.targets[] | [.project, .framework, ([.contexts[] | "\(.name):\(.engine)"] | join(" "))] | @tsv')
analyze+=" && rm -f /work/out/result.json"
analyze+=" && dotnet /runner/net$sdk/MigrationGuard.Corpus.dll analyze /work/source /work/out/result.json \"\$@\""

mkdir -p "$output"
started=$SECONDS
stage=source
outcome=

# run_stage <stage> <sandbox command> <argument>...: sets $stage and $outcome; fails when the project cannot go on
run_stage() {
  local from=$SECONDS
  stage=$1
  shift
  rm -f "$workspace/outcome"
  bash "$here/sandbox.sh" "$1" "$workspace" "${@:2}" || true
  outcome=$(cat "$workspace/outcome" 2> /dev/null || echo 'sandbox failed')
  echo "$name: $stage: $outcome after $((SECONDS - from)) s"
  # A process killed at the memory limit makes the result doubtful even when the command succeeded.
  [ "$outcome" = 'exited 0' ]
}

read_result() {
  stage=result
  outcome='sandbox failed'
  bash "$here/sandbox.sh" collect "$workspace" "$image" "$workspace/collected.json" || return
  outcome='exited 1'
  dotnet "$runner/net11.0/MigrationGuard.Corpus.dll" check "$manifest" "$name" "$workspace/collected.json" "$output/result.json" || return
  stage="done"
  outcome='exited 0'
}

bash "$here/sandbox.sh" create "$workspace"
# The analysis starts the tool once more for every commit that drops or renames something, and each time it searches all
# sources of that commit.
if run_stage source fetch-source "$image" "https://github.com/$name" "$commit" \
  && run_stage restore online "$image" 1200 "$hosts" "$restore" \
  && run_stage build offline "$image" 1800 "$runner" "$build" \
  && run_stage analyze offline "$image" 2400 "$runner" "$analyze"; then
  read_result || true
fi

# Only codes and names with a fixed form leave the logs.
error_codes=
if [ "$stage" != "done" ]; then
  error_codes=$(cat "$workspace"/{online,offline}.log 2> /dev/null \
    | grep --text --only-matching --extended-regexp 'error [A-Z]{2,10}[0-9]{2,5}\b' | cut --delimiter ' ' --fields 2 | sort --unique | head --lines 10 || true)
fi
refused_hosts=$(grep --text --only-matching --extended-regexp 'TCP_DENIED/[0-9]+ [0-9]+ CONNECT [a-z0-9.-]{1,100}:[0-9]+ ' "$workspace/proxy.log" 2> /dev/null \
  | cut --delimiter ' ' --fields 4 | cut --delimiter : --fields 1 | sort --unique | head --lines 10 || true)

jq --null-input --arg project "$name" --arg commit "$commit" --arg stage "$stage" --arg outcome "$outcome" \
  --arg errors "$error_codes" --arg hosts "$refused_hosts" --argjson seconds $((SECONDS - started)) \
  --argjson disk "$(df --output=used --block-size=1M "$workspace/disk" | tail --lines 1)" \
  '{project: $project, commit: $commit, stage: $stage, outcome: $outcome, errorCodes: ($errors | split("\n") | map(select(. != ""))),
    refusedHosts: ($hosts | split("\n") | map(select(. != ""))), seconds: $seconds, diskMegabytes: $disk}' > "$output/run.json"
jq --compact-output . "$output/run.json"
bash "$here/sandbox.sh" destroy "$workspace"
