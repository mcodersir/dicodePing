#!/usr/bin/env bash
# Release-shaped TV launch QA. Run only on a fresh disposable TV emulator.
set -euo pipefail

fail() { echo "Android TV QA: $*" >&2; exit 1; }
adb_tv() { adb "$@" | tr -d '\r'; }
assert_offline() {
  local state
  state=$(adb_tv shell dumpsys connectivity)
  grep -Eq '^[[:space:]]*Active default network: none[[:space:]]*$' <<< "$state"
}

[[ "$#" == 1 && "${ANDROID_SERIAL:-}" =~ ^emulator-[0-9]+$ ]] ||
  fail 'requires the selected disposable emulator'
cd -- "$1"
app=ir.dicode.ping.tv
activity="$app/com.v2ray.ang.ui.main.MainActivity"
apk=DicodePing-5.1.4-tv-universal.apk
category=android.intent.category.LEANBACK_LAUNCHER

qemu=$(adb_tv shell getprop ro.boot.qemu)
[[ -n "$qemu" ]] || qemu=$(adb_tv shell getprop ro.kernel.qemu)
[[ "$qemu" == 1 || "$qemu" == true ]] || fail 'not an emulator'
test "$(adb_tv shell getprop ro.build.version.sdk)" = 36 || fail 'wrong system image API'
test "$(adb_tv shell getprop ro.product.cpu.abi)" = x86_64 || fail 'wrong system image ABI'
# The console/host config and the guest prove TV independently. Product
# build-characteristics tokens alone do not identify an Android TV runtime.
avd=dicode-tv-514
console=$(adb_tv emu avd name)
test "$console" = "$(printf '%s\nOK' "$avd")" || fail 'unexpected emulator console AVD'
avd_home="${ANDROID_AVD_HOME:-${ANDROID_USER_HOME:-$HOME/.android}/avd}"
config=$(cat -- "$avd_home/$avd.avd/config.ini") || fail 'missing host AVD config'
config_value() {
  awk -F= -v key="$1" '{
    k=$1; gsub(/^[ \t]+|[ \t]+$/, "", k)
    if (k == key) { x=substr($0, index($0, "=")+1); gsub(/^[ \t]+|[ \t\r]+$/, "", x); value=x; count++ }
  } END { if (count != 1 || value == "") exit 2; print value }' <<< "$config"
}
test "$(config_value tag.id)" = android-tv || fail 'host AVD is not tagged Android TV'
test "$(config_value hw.device.name)" = tv_1080p || fail 'host AVD is not the 1080p television profile'
image=$(config_value image.sysdir.1) || fail 'missing or ambiguous host system image'
expected_image=system-images/android-36/android-tv/x86_64
case "${image%/}" in
  "$expected_image"|"${ANDROID_HOME:?}/$expected_image") ;;
  *) fail 'host AVD uses an unexpected system image' ;;
esac
features=$(adb_tv shell pm list features)
grep -Fqx 'feature:android.software.leanback' <<< "$features" || fail 'missing Leanback platform feature'
mode_dump=$(adb_tv shell dumpsys uimode)
mode=$(sed -nE 's/.*(^|[[:blank:]])mCurUiMode=0x([[:xdigit:]]{1,4})([[:blank:]].*)?$/\2/p' <<< "$mode_dump")
[[ "$mode" =~ ^[[:xdigit:]]{1,4}$ ]] && (( (16#$mode & 15) == 4 )) ||
  fail 'guest is not in television UI mode'
characteristics=$(adb_tv shell getprop ro.build.characteristics)
printf 'Verified TV AVD tag/profile and guest Leanback/TV UI mode; build characteristics: %s\n' "$characteristics"

adb_tv shell cmd connectivity airplane-mode enable
if grep -Fqx 'feature:android.hardware.wifi' <<< "$features"; then adb_tv shell svc wifi disable; fi
if grep -Fqx 'feature:android.hardware.telephony' <<< "$features"; then adb_tv shell svc data disable; fi
test "$(adb_tv shell settings get global airplane_mode_on)" = 1 || fail 'airplane mode did not enable'
for attempt in {1..15}; do
  if assert_offline; then break; fi
  if [[ "$attempt" == 15 ]]; then fail 'TV still has an active default network'; fi
  sleep 1
done

before=$(adb_tv shell pm list packages --user 0 "$app")
if grep -Fqx "package:$app" <<< "$before"; then fail 'unexpected preinstalled test package'; fi
expected_line=$(cat tv-expected.sha256)
[[ "$expected_line" =~ ^([0-9a-f]{64})[[:blank:]][[:blank:]]DicodePing-5\.1\.4-tv-universal\.apk$ ]] ||
  fail 'missing exact TV APK checksum'
expected="${BASH_REMATCH[1]}"
sha256sum --strict -c tv-expected.sha256

adb_tv install --no-streaming "$apk" | grep -Fx Success
pm_path=$(adb_tv shell pm path --user 0 "$app")
[[ "$pm_path" =~ ^package:(/data/app/[A-Za-z0-9_~.+=/-]+/base\.apk)$ ]] ||
  fail 'expected a single installed standalone APK'
installed_path="${BASH_REMATCH[1]}"
[[ "$installed_path" != */../* && "$installed_path" != */./* ]] ||
  fail 'unexpected installed APK path'
digest_line=$(adb_tv shell sha256sum "$installed_path")
test "$digest_line" = "$expected  $installed_path" || fail 'installed APK differs from the verified artifact'
package_info=$(adb_tv shell dumpsys package "$app")
grep -Eq '^[[:space:]]*versionName=5\.1\.4[[:space:]]*$' <<< "$package_info"
grep -Eq '^[[:space:]]*versionCode=55100400([[:space:]]|$)' <<< "$package_info"

resolved=$(adb_tv shell cmd package resolve-activity --brief --user 0 \
  -a android.intent.action.MAIN -c "$category" -p "$app")
test "$(tail -n1 <<< "$resolved")" = "$activity" || fail 'exact Leanback entry point did not resolve'
launch=$(adb_tv shell am start -W --user 0 \
  -a android.intent.action.MAIN -c "$category" -p "$app")
grep -Eq '^Status: ok[[:space:]]*$' <<< "$launch"
sleep 4

assert_foreground() {
  local running activities
  running=$(adb_tv shell pidof "$app")
  grep -Eq '^[0-9]+([[:space:]]+[0-9]+)*[[:space:]]*$' <<< "$running"
  activities=$(adb_tv shell dumpsys activity activities)
  grep -E '(topResumedActivity|mResumedActivity)' <<< "$activities" | grep -F " $app/" > /dev/null
}
assert_foreground
for key in KEYCODE_DPAD_DOWN KEYCODE_DPAD_UP KEYCODE_DPAD_LEFT KEYCODE_DPAD_RIGHT; do
  adb_tv shell input keyevent "$key"
done
assert_foreground
assert_offline || fail 'network changed during local launch smoke'
adb_tv uninstall "$app" | grep -Fx Success
echo 'PASS Android 16 TV emulator: exact canonical Universal TV APK installed and launched through Leanback; remained foreground after four D-pad inputs (disposable signer).'
