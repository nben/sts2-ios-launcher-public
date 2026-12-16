#!/usr/bin/env bash
# Builds SelfLoading's zip as an author would ship it: SelfLoading/ with its DLL, manifest, a library under lib/1.0/, a zip of
# data, and a manifest of those files' hashes. Usage: tests/SelfLoadingMod/build-package.sh <output.zip>
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
output="$(cd "$(dirname "$1")" && pwd)/$(basename "$1")"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
dotnet build "$here/SelfLoadingMod.csproj" -c Release -o "$work/build" > "$work/build.log" 2>&1 || { cat "$work/build.log"; exit 1; }
dotnet build "$here/Neighbour/Neighbour.csproj" -c Release -o "$work/neighbour" > "$work/neighbour.log" 2>&1 || { cat "$work/neighbour.log"; exit 1; }
mod="$work/package/SelfLoading"
mkdir -p "$mod/lib/1.0" "$work/assets/data"
cp "$work/build/SelfLoading.dll" "$here/SelfLoading.json" "$mod/"
cp "$work/neighbour/Neighbour.dll" "$mod/lib/1.0/"
echo "hello from assets.zip" > "$work/assets/data/greeting.txt"
(cd "$work/assets" && zip -qrX "$mod/assets.zip" data)
(cd "$mod" && for file in lib/1.0/Neighbour.dll assets.zip; do echo "$(shasum -a 256 "$file" | cut -d' ' -f1) $file"; done) > "$mod/selfloading-variants.manifest"
rm -f "$output"
(cd "$work/package" && zip -qrX "$output" SelfLoading)
echo "$output"
