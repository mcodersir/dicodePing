#!/usr/bin/env bash
# Entered by run_host_isolated_phone_pair.py only after verifying immutable artifact provenance.
set -euo pipefail

fail() { printf '%s\n' "NOT VERIFIED: isolated phone namespace guard failed ($1)." >&2; exit 1; }
offline() {
  local links ipv4 ipv6
  [[ "$(readlink /proc/self/ns/net)" != "$host_ns" ]] || return 1
  links=$(ip -o link show) || return 1
  [[ "$links" != *$'\n'* && "$links" =~ ^[0-9]+:[[:space:]]+lo:\  ]] || return 1
  ipv4=$(ip -4 route show default) || return 1
  ipv6=$(ip -6 route show default) || return 1
  [[ -z "$ipv4" && -z "$ipv6" ]]
}

[[ "$#" == 12 ]] || fail 'argument count'
mode=$1
shift
host_ns=$1 uid=$2 gid=$3 sdk=$4 java=$5 avd=$6 workspace=$7 root=$8 sandbox=$9
kind=${10} digest=${11}
[[ "$host_ns" =~ ^net:\[[0-9]+\]$ && "$uid" =~ ^[1-9][0-9]*$ && "$gid" =~ ^[0-9]+$ &&
   "$digest" =~ ^[a-f0-9]{64}$ && ( "$kind" == split || "$kind" == lockdown ) ]] || fail 'argument shape'
for path in "$sdk" "$java" "$avd" "$workspace" "$root" "$sandbox"; do
  [[ "$path" == /* && -d "$path" ]] || fail 'required directory'
done
[[ "$avd" == "$root/avds" && "$sandbox" == "$root/$kind-home" ]] || fail 'scratch ownership boundary'

case "$mode" in
  namespace)
    [[ "$(id -u)" == 0 ]] || fail 'namespace setup owner'
    offline || fail 'network namespace not separate and loopback-only'
    ip link set lo up
    offline || fail 'network namespace changed'
    exec setpriv --reuid "$uid" --regid "$gid" --init-groups --no-new-privs -- \
      env -i HOME="$sandbox" ANDROID_USER_HOME="$sandbox/.android" ANDROID_SERIAL=emulator-5554 \
      PATH="$java/bin:$sdk/platform-tools:$sdk/emulator:/usr/local/bin:/usr/sbin:/usr/bin:/bin" \
      JAVA_HOME="$java" ANDROID_HOME="$sdk" ANDROID_SDK_ROOT="$sdk" ANDROID_AVD_HOME="$avd" LANG=C \
      bash "$workspace/tools/qa/android-owned-enforcement/host_phone_namespace.sh" boot \
      "$host_ns" "$uid" "$gid" "$sdk" "$java" "$avd" "$workspace" "$root" "$sandbox" "$kind" "$digest"
    ;;
  boot)
    [[ "$(id -u)" == "$uid" && -z "${GH_TOKEN+x}${GITHUB_TOKEN+x}${ADB_SERVER_SOCKET+x}" ]] || fail 'boot privilege or inherited environment'
    offline || fail 'lost network isolation before startup'
    name="dicode-owned-$kind-514"
    [[ -f "$avd/$name.ini" && -f "$avd/$name.avd/config.ini" ]] || fail 'AVD config missing'
    [[ "$(find "$avd/$name.avd" -mindepth 1 -maxdepth 1 -printf '%f\n')" == config.ini ]] || fail 'AVD already used'
    [[ -c /dev/kvm && -r /dev/kvm && -w /dev/kvm ]] || fail 'KVM absent inside namespace'
    ;;
  *) fail 'unknown mode' ;;
esac

device() { timeout 25 adb -s "$ANDROID_SERIAL" "$@"; }
emu_pid=
cleanup() {
  local result=$? listeners
  trap - EXIT INT TERM
  if [[ -n "$emu_pid" ]]; then
    timeout 6 adb -s "$ANDROID_SERIAL" emu kill >/dev/null 2>&1 || true
    for _ in 1 2 3; do
      kill -0 "$emu_pid" 2>/dev/null || break
      sleep 1
    done
    kill -KILL "$emu_pid" 2>/dev/null || true
    wait "$emu_pid" 2>/dev/null || true
    if kill -0 "$emu_pid" 2>/dev/null; then result=1; fi
  fi
  timeout 8 adb kill-server >/dev/null 2>&1 || true
  if ! listeners=$(ss -H -ltn '( sport = :5037 or sport = :5554 or sport = :5555 )'); then
    result=1
  elif [[ -n "$listeners" ]]; then
    result=1
  fi
  if ! offline; then result=1; fi
  if [[ "$result" != 0 ]]; then
    printf '%s\n' "NOT VERIFIED: $kind test or private-emulator teardown did not complete." >&2
  fi
  exit "$result"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM
mkdir -p "$ANDROID_USER_HOME"
timeout 15 adb start-server </dev/null >/dev/null 2>&1
[[ "$(timeout 10 adb devices | tr -d '\r')" == 'List of devices attached' ]] || fail 'another device is attached'

emulator -avd "$name" -port 5554 -accel on -gpu swiftshader_indirect -no-window -no-snapshot \
  -wipe-data -noaudio -no-boot-anim -memory 4096 >"$root/$kind-emulator.log" 2>&1 &
emu_pid=$!
deadline=$((SECONDS + 300))
booted=false
while (( SECONDS < deadline )); do
  kill -0 "$emu_pid" 2>/dev/null || fail 'emulator exited before boot'
  if [[ "$(timeout 5 adb -s "$ANDROID_SERIAL" shell getprop sys.boot_completed 2>/dev/null | tr -d '\r' || true)" == 1 ]]; then
    booted=true
    break
  fi
  sleep 2
done
"$booted" || fail 'emulator failed to boot'
[[ "$(timeout 10 adb devices | tr -d '\r')" == "$(printf 'List of devices attached\nemulator-5554\tdevice')" ]] || fail 'unexpected devices'
[[ "$(device emu avd name | tr -d '\r')" == "$(printf '%s\nOK' "$name")" &&
   "$(device shell getprop ro.kernel.qemu | tr -d '\r')" == 1 &&
   "$(device shell getprop ro.build.version.sdk | tr -d '\r')" == 36 &&
   "$(device shell getprop ro.product.cpu.abi | tr -d '\r')" == x86_64 &&
   "$(device shell am get-current-user | tr -d '\r')" == 0 ]] || fail 'wrong fresh phone emulator'
offline || fail 'lost network isolation after startup'

cd -- "$workspace"
if [[ "$kind" == split ]]; then
  [[ "$(device shell dpm list-owners | tr -d '\r')" == 'no owners' ]] || fail 'unexpected test owner'
  device shell cmd connectivity airplane-mode enable >/dev/null
  device shell svc wifi disable >/dev/null
  device shell svc data disable >/dev/null
  [[ "$(device shell settings get global airplane_mode_on | tr -d '\r')" == 1 ]] || fail 'split guest did not enter airplane mode'
  for package in ir.dicode.ping.fdroid ir.dicode.ping.fdroid.test; do
    [[ -z "$(device shell pm list packages --user 0 "$package" | tr -d '\r')" ]] || fail 'unexpected package already present'
  done
  device install -t "$root/debug.apk" | tr -d '\r' | grep -Fxq Success || fail 'debug install failed'
  device install -t "$root/instrumentation.apk" | tr -d '\r' | grep -Fxq Success || fail 'instrumentation install failed'
  # Existing test-only consent convention, safe only after exact emulator/namespace checks above.
  device shell appops set ir.dicode.ping.fdroid ACTIVATE_VPN allow >/dev/null
  timeout 180 adb -s "$ANDROID_SERIAL" shell am instrument -w -r -e dicodeOwnedSplitVpnApi36 true \
    -e class 'com.v2ray.ang.core.SplitTunnelOwnedVpn514Test#allowlistAppliesToItsExactVpnAndLeavesNoReceiptAfterStopOrFailedReplacement' \
    ir.dicode.ping.fdroid.test/androidx.test.runner.AndroidJUnitRunner >"$root/split.log"
  for package in ir.dicode.ping.fdroid.test ir.dicode.ping.fdroid; do
    device uninstall "$package" | tr -d '\r' | grep -Fxq Success || fail 'split package cleanup failed'
    [[ -z "$(device shell pm list packages --user 0 "$package" | tr -d '\r')" ]] || fail 'split package still installed'
  done
else
  # The host echo server, both ADB endpoints, and the emulator share this same loopback-only namespace.
  python3 tools/qa/android-lockdown/run_owned_lockdown.py --i-confirm-disposable-empty-avd \
    --serial "$ANDROID_SERIAL" --avd "$name" --sdk "$sdk" --debug-apk "$root/debug.apk" --sha256 "$digest" \
    >"$root/lockdown.log"
fi
offline || fail 'lost network isolation after fixture'
