#!/usr/bin/env bash
# Enter only a fresh private network namespace on a disposable hosted runner.
set -euo pipefail

[[ "$#" == 1 && "${RUNNER_ENVIRONMENT:-}" == github-hosted ]] || exit 2
input=$(realpath -- "$1")
[[ "$input" == "${RUNNER_TEMP:?}"/dicode-android-launch-514.* && -d "$input" ]] || exit 2
qa_dir=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
sdk=$(realpath -- "${ANDROID_HOME:?}")
avd_home="${ANDROID_AVD_HOME:-${ANDROID_USER_HOME:-$HOME/.android}/avd}"
test -f "$avd_home/dicode-tv-514.avd/config.ini"
host_netns=$(readlink /proc/self/ns/net)
[[ "$host_netns" =~ ^net:\[[0-9]+\]$ ]]
uid=$(id -u)
gid=$(id -g)
test "$uid" != 0

# Only lo is configured, and only *after* entering a distinct namespace.
# No host-wide firewall, route, iptables or interface changes are performed.
sudo -- unshare --net -- bash -s -- "$host_netns" "$uid" "$gid" "$HOME" "$sdk" "$avd_home" "$qa_dir" "$input" <<'ROOT'
set -euo pipefail
host_netns=$1
uid=$2
gid=$3
worker_home=$4
sdk=$5
avd_home=$6
qa_dir=$7
input=$8
current=$(readlink /proc/self/ns/net)
[[ "$current" =~ ^net:\[[0-9]+\]$ && "$current" != "$host_netns" ]]
links=$(ip -o link show)
[[ "$links" != *$'\n'* && "$links" =~ ^[0-9]+:[[:space:]]+lo: ]]
ip link set lo up

# Drop root/capabilities before starting the private ADB and emulator.
exec setpriv --reuid "$uid" --regid "$gid" --init-groups --no-new-privs -- \
  env -i HOME="$worker_home" PATH="$sdk/platform-tools:$sdk/emulator:/usr/sbin:/usr/bin:/bin" \
  ANDROID_HOME="$sdk" ANDROID_SDK_ROOT="$sdk" ANDROID_AVD_HOME="$avd_home" \
  DICODE_HOST_NETNS="$host_netns" ANDROID_ADB_SERVER_PORT=5039 \
  ANDROID_SERIAL=emulator-5556 \
  bash -s -- "$qa_dir" "$input" <<'GUEST'
set -euo pipefail
qa_dir=$1
input=$2
test "$(id -u)" != 0
test "$(readlink /proc/self/ns/net)" != "$DICODE_HOST_NETNS"
emu_pid=
cleanup() {
  if [[ -n "$emu_pid" ]]; then
    timeout 10 adb -P 5039 emu kill >/dev/null 2>&1 || true
    for attempt in 1 2 3; do
      kill -0 "$emu_pid" 2>/dev/null || break
      sleep 1
    done
    kill -KILL "$emu_pid" 2>/dev/null || true
    wait "$emu_pid" 2>/dev/null || true
  fi
  timeout 10 adb -P 5039 kill-server >/dev/null 2>&1 || true
}
trap cleanup EXIT
timeout 15 adb -P 5039 start-server
emulator -avd dicode-tv-514 -port 5556 -accel on -gpu swiftshader_indirect \
  -no-window -no-snapshot -noaudio -no-boot-anim -memory 4096 \
  >"$input/tv-emulator.log" 2>&1 &
emu_pid=$!
booted=0
deadline=$((SECONDS + 300))
while (( SECONDS < deadline )); do
  if ! kill -0 "$emu_pid" 2>/dev/null; then break; fi
  completed=$(timeout 5 adb -P 5039 shell getprop sys.boot_completed 2>/dev/null | tr -d '\r' || true)
  if [[ "$completed" == 1 ]]; then booted=1; break; fi
  sleep 2
done
if [[ "$booted" != 1 ]]; then
  tail -n 40 "$input/tv-emulator.log" >&2
  echo 'Android TV QA: isolated emulator did not boot' >&2
  exit 1
fi
timeout 10 adb -P 5039 shell input keyevent 82
bash "$qa_dir/verify_tv_offline_launch.sh" "$input"
GUEST
ROOT
