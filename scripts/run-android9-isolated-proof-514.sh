#!/usr/bin/env bash
# API 28 fixtures only. The disposable emulator and ADB share a private,
# loopback-only host namespace. Host routes/firewall are never modified.
set -euo pipefail

mode=${1:-}
case "$mode" in
  "")
    [[ "$#" == 0 && "${GITHUB_ACTIONS:-}" == true && "${RUNNER_ENVIRONMENT:-}" == github-hosted ]] || exit 2
    self=$(realpath -- "${BASH_SOURCE[0]}")
    workspace=$(cd -- "$(dirname -- "$self")/.." && pwd)
    sdk=$(realpath -- "${ANDROID_HOME:?}")
    java=$(realpath -- "${JAVA_HOME:?}")
    avd="${ANDROID_AVD_HOME:-${ANDROID_USER_HOME:-$HOME/.android}/avd}"
    host_netns=$(readlink /proc/self/ns/net)
    [[ "$host_netns" =~ ^net:\[[0-9]+\]$ && "$(id -u)" != 0 ]]
    [[ -f "$avd/dicode-api28-514.avd/config.ini" && -x "$java/bin/java" ]]
    output=$(mktemp -d "${RUNNER_TEMP:?}/dicode-api28-514.XXXXXXXX")
    trap 'rm -rf -- "$output"' EXIT
    sudo -- unshare --net -- bash "$self" namespace "$host_netns" "$(id -u)" "$(id -g)" \
      "$HOME" "$sdk" "$java" "$avd" "$workspace" "$output"
    ;;
  namespace)
    [[ "$#" == 10 && "$(id -u)" == 0 ]] || exit 2
    shift
    host_netns=$1 uid=$2 gid=$3 home=$4 sdk=$5 java=$6 avd=$7 workspace=$8 output=$9
    current=$(readlink /proc/self/ns/net)
    [[ "$current" =~ ^net:\[[0-9]+\]$ && "$current" != "$host_netns" ]]
    links=$(ip -o link show)
    [[ "$links" != *$'\n'* && "$links" =~ ^[0-9]+:[[:space:]]+lo: ]]
    ip link set lo up
    exec setpriv --reuid "$uid" --regid "$gid" --init-groups --no-new-privs -- \
      env -i HOME="$home" PATH="$java/bin:$sdk/platform-tools:$sdk/emulator:/usr/sbin:/usr/bin:/bin" \
      JAVA_HOME="$java" ANDROID_HOME="$sdk" ANDROID_SDK_ROOT="$sdk" ANDROID_AVD_HOME="$avd" \
      DICODE_API28_HOST_NETNS="$host_netns" ANDROID_SERIAL=emulator-5554 \
      bash "$workspace/scripts/run-android9-isolated-proof-514.sh" boot "$workspace" "$output"
    ;;
  boot)
    [[ "$#" == 3 && "$(id -u)" != 0 ]] || exit 2
    workspace=$2 output=$3
    [[ "$(readlink /proc/self/ns/net)" != "${DICODE_API28_HOST_NETNS:?}" ]]
    links=$(ip -o link show)
    [[ "$links" != *$'\n'* && "$links" =~ ^[0-9]+:[[:space:]]+lo: ]]
    [[ -z "$(ip -4 route show default)" && -z "$(ip -6 route show default)" ]]
    emu_pid=
    cleanup() {
      if [[ -n "$emu_pid" ]]; then
        timeout 10 adb emu kill >/dev/null 2>&1 || true
        for attempt in 1 2 3; do
          kill -0 "$emu_pid" 2>/dev/null || break
          sleep 1
        done
        kill -KILL "$emu_pid" 2>/dev/null || true
        wait "$emu_pid" 2>/dev/null || true
      fi
      timeout 10 adb kill-server >/dev/null 2>&1 || true
    }
    trap cleanup EXIT
    timeout 15 adb start-server </dev/null
    emulator -avd dicode-api28-514 -port 5554 -accel on -gpu swiftshader_indirect \
      -no-window -no-snapshot -noaudio -no-boot-anim -memory 4096 >"$output/emulator.log" 2>&1 &
    emu_pid=$!
    deadline=$((SECONDS + 300))
    booted=0
    while (( SECONDS < deadline )); do
      kill -0 "$emu_pid" 2>/dev/null || break
      if [[ "$(timeout 5 adb shell getprop sys.boot_completed 2>/dev/null | tr -d '\r' || true)" == 1 ]]; then
        booted=1
        break
      fi
      sleep 2
    done
    [[ "$booted" == 1 ]] || { echo 'API 28 QA: isolated emulator did not boot' >&2; exit 1; }
    timeout 10 adb shell input keyevent 82 </dev/null
    cd -- "$workspace"
    timeout 1200 bash scripts/test-android9-proof.sh 5.1.4-api28-proof </dev/null
    echo 'PASS API 28 isolated emulator runtime receipt'
    ;;
  *) exit 2 ;;
esac
