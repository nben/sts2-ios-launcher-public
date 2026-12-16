#!/usr/bin/env bash
# Builds ScriptScene's zip as a Godot export ships it: ScriptScene/ with its DLL, manifest and a pack holding the scene and
# a line break for the script's .cs file. Usage: tests/ScriptSceneMod/build-package.sh <output.zip>
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$here/../.." && pwd)"
output="$(cd "$(dirname "$1")" && pwd)/$(basename "$1")"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
dotnet build "$here/ScriptSceneMod.csproj" -c Release -o "$work/build" > "$work/build.log" 2>&1 || { cat "$work/build.log"; exit 1; }
mod="$work/package/ScriptScene"
mkdir -p "$mod"
cp "$work/build/ScriptScene.dll" "$here/ScriptScene.json" "$mod/"
"$root/tools/python/bin/python3" -I - "$root/tools" "$here/ScriptScene" "$mod/ScriptScene.pck" <<'PY'
import sys
from pathlib import Path
sys.path.insert(0, sys.argv[1])
from godot_pack import write_pack
source = Path(sys.argv[2])
files = [("ScriptScene/check_panel.tscn", (source / "check_panel.tscn").read_bytes()), ("ScriptScene/CheckPanel.cs", b"\n")]
with open(sys.argv[3], "wb") as stream:
    write_pack(stream, files)
PY
rm -f "$output"
(cd "$work/package" && zip -qrX "$output" ScriptScene)
echo "$output"
