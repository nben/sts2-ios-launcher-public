#!/usr/bin/env bash
# Stage the edited copy of Harmony the app ships (tools/HarmonyEdit), for both target frameworks. No game file takes part.
#
#   scripts/stage-harmony.sh <new folder>
set -euo pipefail
repo_root="$(cd "$(dirname "$0")/.." && pwd)"
cd "$repo_root"
out="${1:?Give a new output folder.}"
# The repository's own package folder, as setup and the tests use, never the user's ~/.nuget.
export NUGET_PACKAGES="${NUGET_PACKAGES:-$repo_root/.tools/nuget/packages}"
harmony="$NUGET_PACKAGES/lib.harmony/2.4.2/lib"
mkdir -p "$out"
dotnet build tools/HarmonyEdit --nologo -v:q > "$out/harmony-edit-build.log" 2>&1
# The host targets net9.0 on desktop and net10.0 on iOS; the edit checks each input against tools/dependencies.json.
for target in net9.0 net10.0; do
    dotnet run --no-build --project tools/HarmonyEdit -- "$harmony/$target/0Harmony.dll" "$out/harmony/$target/0Harmony.dll" \
        > "$out/harmony-stage-$target.log" 2>&1
done
