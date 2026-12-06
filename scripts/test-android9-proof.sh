#!/usr/bin/env bash
set -euo pipefail
version=${1:-5.1.3-api28-proof}
if [[ "$#" -gt 1 || ( "$version" != 5.1.3-api28-proof && "$version" != 5.1.4-api28-proof ) ]]; then
  echo 'Expected a supported API 28 debug proof version.' >&2
  exit 2
fi
[[ "$(adb shell getprop ro.build.version.sdk | tr -d '\r')" == 28 ]]
cd apps/android
apk="app/build/outputs/apk/fdroid/debug/DicodePing-$version-x86_64.apk"
app=ir.dicode.ping.fdroid
adb install "$apk"
adb shell am start -W -n "$app/com.v2ray.ang.ui.main.MainActivity" | grep -F 'Status: ok'
sleep 3
adb shell pidof "$app" | grep -E '[0-9]+'
apk_path=$(adb shell pm path "$app" | tr -d '\r' | sed -n 's/^package://p' | head -1)
test -n "$apk_path"
native="$(dirname "$apk_path")/lib/x86_64/libdicodefox.so"
adb shell run-as "$app" "$native" --version | grep -F 'DicodePing Fox 5.1.2 '
if [[ -n "${DICODE_API28_HOST_NETNS:-}" ]]; then
  [[ "$version" == 5.1.4-api28-proof && "$(readlink /proc/self/ns/net)" != "$DICODE_API28_HOST_NETNS" ]]
  test_app="$app.test"
  test_runner="$test_app/androidx.test.runner.AndroidJUnitRunner"
  mapfile -d '' -t test_apks < <(find app/build/outputs/apk/androidTest/fdroid/debug -type f -name '*.apk' -print0)
  [[ "${#test_apks[@]}" -eq 1 ]] || { echo 'Expected exactly one prebuilt API 28 test APK.' >&2; exit 1; }
  adb install -t "${test_apks[0]}"
  adb shell pm list instrumentation | tr -d '\r' | grep -Fxq "instrumentation:$test_runner (target=$app)"
  verifier="../../tools/qa/android/verify_api28_instrumentation.py"
  cases=$(python -B "$verifier" --cases)
  receipt=$(mktemp)
  trap 'rm -f -- "$receipt"' EXIT
  adb logcat -c
  status=0
  timeout 780 adb shell am instrument -w -r -e class "$cases" "$test_runner" >"$receipt" || status=$?
  # Emit fixed fixture diagnostics only, never raw instrumentation output.
  (adb logcat -d -s 'DicodeVlessProof514:I' '*:S' | grep -Eo \
    'HEV=(true|false) TLS=(true|false) hits=[0-9]{1,6} server=(true|false) vpn=(true|false) http=(true|false) kind=[A-Za-z0-9]{1,80} stage=(idle|connect|response) localSocks=(true|false)' | tail -n 8) || true
  [[ "$status" == 0 ]] || { echo "Android 9 instrumentation transport failed: $status" >&2; exit 1; }
  python -B "$verifier" "$receipt"
  exit 0
fi
if [[ "$version" == 5.1.4-api28-proof ]]; then
  # The emulator action and Gradle may select different disposable debug
  # keys; avoid accidentally exercising an in-place upgrade in this lane.
  adb uninstall "$app" | grep -Fx Success
  rm -rf app/build/outputs/androidTest-results/connected
  adb logcat -c
fi
cases='com.v2ray.ang.core.FoxNativeTest#nativeXrayBridgeMovesAnHttpRequestThroughTheSocksEndpoint,com.v2ray.ang.core.FoxNativeTest#normalVlessVpnStartsPassesTrafficAndSurvivesASecondSession'
if [[ "$version" == 5.1.4-api28-proof ]]; then
  cases="$cases,com.v2ray.ang.core.FoxNativeTest#api28ConnectionOwnerLookupReturnsUnknownWithoutPlatformCall"
fi
gradle_status=0
./gradlew :app:connectedFdroidDebugAndroidTest --no-daemon -PdicodeAndroid9Proof=true \
  "-PdicodeVersion=$version" -PABI_FILTERS=x86_64 \
  "-Pandroid.testInstrumentationRunnerArguments.class=$cases" || gradle_status=$?
if [[ "$version" == 5.1.4-api28-proof ]]; then
  # Select fixed fields from the dedicated controlled fixture tag only.
  (adb logcat -d -s 'DicodeVlessProof514:I' '*:S' | grep -Eo \
    'HEV=(true|false) TLS=(true|false) hits=[0-9]{1,6} server=(true|false) vpn=(true|false) http=(true|false) kind=[A-Za-z0-9]{1,80} stage=(idle|connect|response) localSocks=(true|false)|fixtureRaw=[a-z0-9_]{1,35} generated=(unavailable|socks_(true|false)_peer_(true|false))' | tail -n 8) || true
  # An instrumentation install/launch failure can return a misleading
  # Gradle zero; require a fresh XML result for all exact cases.
  python - <<'PY'
from pathlib import Path
import re
import xml.etree.ElementTree as ET

root = Path("app/build/outputs/androidTest-results/connected")
expected = {
    "api28ConnectionOwnerLookupReturnsUnknownWithoutPlatformCall",
    "nativeXrayBridgeMovesAnHttpRequestThroughTheSocksEndpoint",
    "normalVlessVpnStartsPassesTrafficAndSurvivesASecondSession",
}
seen = set()
files = sorted(root.rglob("TEST-*.xml"))
print(f"API 28 Android test result files: {len(files)}")
failed = False
for file in files:
    suite = ET.parse(file).getroot()
    for case in suite.iter("testcase"):
        name = case.get("name")
        if case.get("classname") != "com.v2ray.ang.core.FoxNativeTest" or name not in expected:
            continue
        issue = next((node for tag in ("error", "failure", "skipped") if (node := case.find(tag)) is not None), None)
        if name in seen or issue is not None:
            failed = True
            print(f"FAIL Android 9: {name}")
            if issue is not None:
                issue_type = issue.get("type", "")
                if re.fullmatch(r"[a-zA-Z0-9._$-]{1,120}", issue_type):
                    print(f"  exception: {issue_type}")
                assertion = issue.get("message", "") + "\n" + (issue.text or "")
                fixture = re.search(
                    r"VPN service failed with HEV=(true|false) TLS=(true|false), hits=([0-9]{1,6}), serverRunning=(true|false)",
                    assertion,
                )
                if fixture:
                    hev, tls, hits, server_running = fixture.groups()
                    print(f"  synthetic checkpoint: HEV={hev} TLS={tls} HTTP hits={hits} test server alive={server_running}")
                if "Synthetic fixture VPN consent is not available" in assertion:
                    print("  synthetic checkpoint: VPN consent unavailable")
                # Log source locations and fixed fixture states only, never raw payloads or account values.
                frames = re.findall(r"\b(?:FoxNativeTest|CoreVpnService|CoreServiceManager|CoreNativeManager)\.kt:[0-9]{1,5}\b", issue.text or "")
                for frame in dict.fromkeys(frames[:12]):
                    print(f"  at {frame}")
        else:
            print(f"PASS Android 9: {name}")
        seen.add(name)
if seen != expected:
    raise SystemExit(f"Android 9 instrumentation missing fresh results: {sorted(expected - seen)}")
if failed:
    raise SystemExit("Android 9 instrumentation reported a failure")
PY
fi
exit "$gradle_status"
