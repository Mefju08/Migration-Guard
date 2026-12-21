#!/usr/bin/env bash
# Writes one CycloneDX SBOM per package and checks each of them.
#
# Usage: create-sboms.sh <version> <directory with the packages>
# The versions of the MigrationGuard packages come from the restore result, so the solution must have been
# restored with the same version (-p:Version=...).
set -euo pipefail

version=$1
output=$2
packages=(MigrationGuard.Annotations MigrationGuard.Core MigrationGuard.Testing MigrationGuard.Tool)

packed=$(cd "$output" && printf '%s\n' *.nupkg)
expected=$(printf "%s.$version.nupkg\n" "${packages[@]}")
if [ "$packed" != "$expected" ]; then
  echo "::error::the packages in $output are not the ones listed in $0. A new package needs an entry there and its own SBOM step in release.yml."
  exit 1
fi

dotnet tool restore

for package in "${packages[@]}"; do
  type=Library
  if [ "$package" = MigrationGuard.Tool ]; then type=Application; fi
  sbom="$package.$version.cdx.json"

  dotnet tool run dotnet-CycloneDX "src/$package/$package.csproj" \
    --disable-package-restore --recursive --include-project-references --set-nuget-purl \
    --set-name "$package" --set-version "$version" --set-type "$type" \
    --output-format Json --output "$output" --filename "$sbom"

  # actions/attest refuses an SBOM without a serial number.
  jq --exit-status --arg name "$package" --arg version "$version" '
    (.serialNumber // "" | startswith("urn:uuid:"))
    and .metadata.component.name == $name
    and .metadata.component.version == $version
    and all(.components[]; (.name | startswith("MigrationGuard.") | not) or .version == $version)
  ' "$output/$sbom" > /dev/null || {
    echo "::error::$sbom has no serial number, or a wrong package name or version"
    exit 1
  }
done
