#!/usr/bin/env bash
# Run one STS2_PORTRAIT_PROOF mode on the simulator: screenshot each "Portrait proof step: <step>" into
# .work/shots/<name>/, acknowledge it through Documents/proof-next.txt (the proof waits about two minutes per step
# without it), and stop at the proof's last line. It kills a run of the app already on that simulator.
#
#   scripts/simulator-proof.sh <name> <mode> <timeout s> [ENV=VALUE ...]
#
# The log is copied to .work/simlogs/<name>.log.
set -uo pipefail
if (( $# < 3 )); then
    echo 'Usage: scripts/simulator-proof.sh <name> <mode> <timeout s> [ENV=VALUE ...]' >&2
    exit 2
fi
name=$1; mode=$2; limit=$3; shift 3
root="$(cd "$(dirname "$0")/.." && pwd)"
cd "$root"
read -r udid bundle <<< "$(tools/python/bin/python3 tools/mono/simulator_app.py --print-target)"
if ! container="$(xcrun simctl get_app_container "$udid" "$bundle" data 2>/dev/null)"; then
    echo "The app ($bundle) is not installed on the simulator. Run scripts/simulator.sh first." >&2
    exit 1
fi
documents="$container/Documents"; log="$documents/full-game-startup.log"
shots=".work/shots/$name"
mkdir -p "$shots" .work/simlogs
xcrun simctl terminate "$udid" "$bundle" >/dev/null 2>&1 || true
sleep 1
rm -f "$log" "$documents/proof-next.txt"
envs=("SIMCTL_CHILD_STS2_AUTO_TAP=Play" "SIMCTL_CHILD_STS2_PORTRAIT_PROOF=$mode")
for pair in "$@"; do envs+=("SIMCTL_CHILD_$pair"); done
launch=$(env "${envs[@]}" xcrun simctl launch "$udid" "$bundle") || exit 1
game_pid=${launch##*: }

orientation() {
    xcrun devicectl device orientation get --device "$udid" --quiet --json-output - |
        tools/python/bin/python3 -c 'import json, sys; r = json.load(sys.stdin)["result"]; print(r["deviceOrientation"], r["deviceOrientationNonFlat"])'
}

set_orientation() {
    local state
    xcrun devicectl device orientation set --device "$udid" "$1" --quiet || return 1
    state=$(orientation) && [[ ${state%% *} == "$1" ]]
}

app_pid() {
    xcrun simctl spawn "$udid" launchctl list |
        awk -v app="UIKitApplication:${1}[" 'index($3, app) == 1 && $1 ~ /^[0-9]+$/ {print $1}'
}

wait_for_focus() {
    local message=$1 first=$2 deadline=$((SECONDS + 12))
    while (( SECONDS < deadline )); do
        if tail -n "+$first" "$log" | grep -Fx "$message" >/dev/null; then return 0; fi
        sleep 0.25
    done
    echo "Missing $message" >&2
    return 1
}

interrupt_step() (
    local state initial nonflat rotated before settings_pid="" previous_settings launch resumed first
    state=$(orientation) || exit 1
    read -r initial nonflat <<< "$state"
    [[ $initial == unknown ]] && initial=$nonflat
    case "$nonflat" in
        portrait|portraitUpsideDown) rotated=landscapeLeft ;;
        landscapeLeft|landscapeRight) rotated=portrait ;;
        *) echo "Cannot establish initial orientation: $state" >&2; exit 1 ;;
    esac
    previous_settings=$(app_pid com.apple.Preferences) || exit 1
    before=$(app_pid "$bundle") || exit 1
    [[ $game_pid =~ ^[0-9]+$ && $before == "$game_pid" ]] || exit 1
    restore() {
        local status=$? current
        set_orientation "$nonflat" || status=1
        if [[ $initial != "$nonflat" ]]; then set_orientation "$initial" || status=1; fi
        if [[ -n $settings_pid && -z $previous_settings ]]; then
            current=$(app_pid com.apple.Preferences) || status=1
            if [[ $current == "$settings_pid" ]]; then
                xcrun simctl terminate "$udid" com.apple.Preferences || status=1
                current=$(app_pid com.apple.Preferences) || status=1
                [[ $current != "$settings_pid" ]] || status=1
            fi
        fi
        exit "$status"
    }
    trap restore EXIT
    trap 'exit 1' HUP INT TERM
    set_orientation "$rotated" || exit 1
    first=$(( $(wc -l < "$log") + 1 ))
    launch=$(xcrun simctl launch "$udid" com.apple.Preferences) || exit 1
    settings_pid=${launch##*: }
    [[ $settings_pid =~ ^[0-9]+$ ]] || exit 1
    wait_for_focus "Sequence focus lost: $1" "$first" || exit 1
    first=$(( $(wc -l < "$log") + 1 ))
    resumed=$(xcrun simctl launch "$udid" "$bundle") || exit 1
    [[ ${resumed##*: } == "$game_pid" ]] || exit 1
    wait_for_focus "Sequence focus returned: $1" "$first" || exit 1
    echo "$1: rotated $initial to $rotated, Settings backgrounded and resumed game PID $game_pid"
)

start=$(date +%s); seen=0; status=1; result="TIMEOUT after $limit s"
while (( $(date +%s) - start < limit )); do
    if [[ -f $log ]]; then
        steps=$(grep -c "Portrait proof step: " "$log" || true)
        if (( steps > seen )); then
            seen=$((seen + 1))
            step=$(grep "Portrait proof step: " "$log" | sed -n "${seen}p" | sed -E 's/.*Portrait proof step: ([^ ]+).*/\1/')
            # The save message starts fading before the usual wait ends.
            if [[ $step != sequence-save ]]; then sleep 1; fi
            if ! xcrun simctl io "$udid" screenshot ${STS2_SIMULATOR_DISPLAY:+"--display=$STS2_SIMULATOR_DISPLAY"} \
                    "$shots/$(printf '%02d' "$seen")-$step.png" >/dev/null 2>&1; then
                result="screenshot failed at $step"
                break
            fi
            case "$step" in
                sequence-drag-held|sequence-reward-selected)
                    if ! interrupt_step "$step"; then
                        result="rotation or foreground check failed at $step"
                        break
                    fi ;;
            esac
            if ! echo ok > "$documents/proof-next.txt"; then
                result="could not acknowledge $step"
                break
            fi
            continue
        fi
        if terminal=$(grep -m1 -E "Portrait proof (ready|failed|unknown mode)" "$log"); then
            result=${terminal:0:200}
            if [[ $terminal == "Portrait proof ready: $mode "* ]] && ! grep -q "Portrait proof step ack timeout" "$log"; then
                status=0
            fi
            break
        fi
    fi
    sleep 0.5
done
sleep 2
cp "$log" ".work/simlogs/$name.log" 2>/dev/null || true
echo "$mode: $(grep -c 'Portrait proof step ack timeout' "$log" 2>/dev/null || true) ack timeouts, $seen steps in $(( $(date +%s) - start )) s: $result"
exit $status
