#!/usr/bin/env bash
# Publishes tools/MigrationGuard.Corpus for corpus/run/project.sh, one build per runtime.
#
# Usage: publish-runner.sh <directory>
set -euo pipefail

here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
for framework in net10.0 net11.0; do
  dotnet publish "$here/../../tools/MigrationGuard.Corpus" --configuration Release --framework "$framework" \
    --output "$1/$framework"
done
