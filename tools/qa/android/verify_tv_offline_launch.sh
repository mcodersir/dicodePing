#!/usr/bin/env bash
# Release-shaped TV launch QA. Run only on a fresh disposable TV emulator.
set -euo pipefail

fail() { echo "Android TV QA: $*" >&2; exit 1; }
adb_tv() { adb -P 5039 "$@" </dev/null | tr -d '\r'; }
assert_offline() {
  local current links v4 v6
  current=$(readlink /proc/self/ns/net) || return 1
  [[ "${DICODE_HOST_NETNS:-}" =~ ^net:\[[0-9]+\]$ && "$current" =~ ^net:\[[0-9]+\]$ &&
     "$current" != "$DICODE_HOST_NETNS" ]] || return 1
  links=$(ip -o link show) || return 1
  [[ "$links" != *$'\n'* && "$links" =~ ^[0-9]+:[[:space:]]+lo: ]] || return 1
  v4=$(ip -4 route show table all) || return 1
  v6=$(ip -6 route show table all) || return 1
  awk 'NF && ($1 == "default" || $0 !~ /(^|[[:blank:]])dev lo([[:blank:]]|$)/) { bad=1 }
       END { exit bad }' <<< "$v4"$'\n'"$v6"
}

[[ "$#" == 1 && "${ANDROID_SERIAL:-}" == emulator-5556 ]] ||
  fail 'requires the selected disposable emulator'
assert_offline || fail 'TV smoke requires a distinct loopback-only host network namespace'
[[ "${DICODE_TV_PROOF_NONCE:-}" =~ ^[0-9a-f]{32}$ ]] || fail 'missing fresh TV proof challenge'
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
# The emulator can still expose a synthetic default Ethernet route through
# QEMU's userspace NIC; QEMU and private ADB have only namespaced loopback.
# Observe the guest route for diagnostics, never infer egress from that alone.
guest_network=$(adb_tv shell dumpsys connectivity)
grep -E '^[[:space:]]*Active default network:' <<< "$guest_network" || fail 'cannot read guest network state'
assert_offline || fail 'host network isolation was lost before install'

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
package_info=$(adb_tv shell dumpsys package "$app") || fail 'could not read installed TV package version'
grep -Eq '^[[:space:]]*versionName=5\.1\.4[[:space:]]*$' <<< "$package_info" ||
  fail 'installed TV version name does not match'
grep -Eq '^[[:space:]]*versionCode=55100400([[:space:]]|$)' <<< "$package_info" ||
  fail 'installed TV version code does not match'
echo 'Verified installed TV APK digest and exact version name/code'

resolved=$(adb_tv shell cmd package resolve-activity --brief --user 0 \
  -a android.intent.action.MAIN -c "$category" -p "$app" 2>/dev/null) ||
  fail 'Leanback intent resolution command failed'
selected=$(tail -n1 <<< "$resolved")
[[ "$selected" == "$activity" ]] || fail 'exact Leanback entry point did not resolve'
printf 'Verified Leanback intent resolves to %s\n' "$selected"
# Launchers start the component they discovered, rather than asking Android to
# resolve a package-only start intent again. Keep the queried Leanback category.
# Never use a fallback or start a component when this resolver check failed.
launch_result() {
  local output=$1
  if grep -Eq '^Status: ok[[:space:]]*$' <<< "$output"; then
    echo status-ok
  elif grep -Eq '^Status: timeout[[:space:]]*$' <<< "$output"; then
    echo status-timeout
  elif grep -Eq '^Error: Activity not started, unable to resolve([[:space:]]|$)' <<< "$output"; then
    echo intent-not-resolved
  elif grep -Eq '^Error type 3[[:space:]]*$' <<< "$output"; then
    echo class-not-found
  elif grep -Eq '(^Error: Permission Denial|^java\.lang\.SecurityException:|^[[:space:]]*SecurityException:)' <<< "$output"; then
    echo permission-denied
  else
    echo unrecognized
  fi
}
launch_rc=0
launch=$(adb_tv shell am start -W --user 0 \
  -a android.intent.action.MAIN -c "$category" -n "$selected" 2>&1) || launch_rc=$?
category_result=$(launch_result "$launch")
printf 'Leanback selected-component launch result: exit=%s result=%s\n' "$launch_rc" "$category_result"
if [[ "$launch_rc" != 0 || "$category_result" != status-ok ||
      "$(grep -c '^Status:' <<< "$launch")" != 1 ]]; then
  fail 'selected Leanback component did not launch successfully'
fi
echo 'Leanback selected-component launch returned Status: ok; checking actual top-resumed activity'

bounded_state() { timeout 4 adb -P 5039 "$@" </dev/null | tr -d '\r'; }
wait_for_foreground() {
  local stage=$1 attempts=$2 running snapshot pkg component state reported_pid consecutive=0 last= sample summary
  for ((sample=1; sample<=attempts; sample++)); do
    reported_pid=absent
    running=$(bounded_state shell pidof "$app" 2>/dev/null) || running=
    if [[ "$running" =~ ^[0-9]+([[:space:]]+[0-9]+)*[[:space:]]*$ ]]; then reported_pid=present; fi
    # Android 16 ActivityTaskManagerService selects only
    # RootWindowContainer.getTopResumedActivity() for this command.
    # ActivityRecord.dump reports exact packageName, mActivityComponent and state.
    # Keep raw output private: it may include unrelated intent/history fields.
    snapshot=$(bounded_state shell dumpsys activity top-resumed 2>/dev/null) || snapshot=
    pkg= component= state=
    if grep -Fqx 'ACTIVITY MANAGER TOP-RESUMED (dumpsys activity top-resumed)' <<< "$snapshot"; then
      pkg=$(sed -nE 's/^[[:space:]]*packageName=([[:alnum:]_.]+) processName=.*$/\1/p' <<< "$snapshot")
      component=$(sed -nE 's/^[[:space:]]*mActivityComponent=([[:alnum:]_.$]+\/[[:alnum:]_.$]+)[[:space:]]*$/\1/p' <<< "$snapshot")
      state=$(sed -nE 's/^[[:space:]]*state=([A-Z_]+)([[:space:]].*)?$/\1/p' <<< "$snapshot")
    fi
    [[ "$pkg" =~ ^[[:alnum:]_.]+$ ]] || pkg=unavailable
    [[ "$component" =~ ^[[:alnum:]_.$]+/[[:alnum:]_.$]+$ ]] || component=unavailable
    [[ "$state" =~ ^[A-Z_]+$ ]] || state=unavailable
    summary="app-pid=$reported_pid top-package=$pkg top-component=$component state=$state"
    if [[ "$summary" != "$last" ]]; then
      printf 'Android TV QA [%s] %s\n' "$stage" "$summary"
      last=$summary
    fi
    if [[ "$reported_pid" == present && "$pkg" == "$app" && "$component" == "$activity" && "$state" == RESUMED ]]; then
      consecutive=$((consecutive + 1))
      if [[ "$consecutive" == 2 ]]; then
        printf 'Verified TV activity stayed top-resumed during %s\n' "$stage"
        return 0
      fi
    else
      consecutive=0
    fi
    if (( sample < attempts )); then sleep 1; fi
  done
  fail "TV did not stay top-resumed during $stage"
}
wait_for_foreground initial-launch 7
for key in KEYCODE_DPAD_DOWN KEYCODE_DPAD_UP KEYCODE_DPAD_LEFT KEYCODE_DPAD_RIGHT; do
  adb_tv shell input keyevent "$key" || fail "remote input failed: $key"
done
wait_for_foreground after-dpad 5
assert_offline || fail 'host network isolation was lost during launch smoke'
adb_tv uninstall "$app" | grep -Fx Success
echo 'PASS Android 16 TV emulator: exact canonical Universal TV APK installed and launched through Leanback; remained foreground after four D-pad inputs (disposable signer).'
printf 'DICODE_TV_QA_RECEIPT_V1 %s %s\n' "$DICODE_TV_PROOF_NONCE" "$expected"
