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
if [[ "$version" == 5.1.4-api28-proof ]]; then
  # The emulator action and Gradle may select different disposable debug
  # keys; avoid accidentally exercising an in-place upgrade in this lane.
  adb uninstall "$app" | grep -Fx Success
  rm -rf app/build/outputs/androidTest-results/connected
fi
./gradlew :app:connectedFdroidDebugAndroidTest --no-daemon -PdicodeAndroid9Proof=true \
  "-PdicodeVersion=$version" -PABI_FILTERS=x86_64 \
  -Pandroid.testInstrumentationRunnerArguments.class='com.v2ray.ang.core.FoxNativeTest#nativeXrayBridgeMovesAnHttpRequestThroughTheSocksEndpoint,com.v2ray.ang.core.FoxNativeTest#normalVlessVpnStartsPassesTrafficAndSurvivesASecondSession'

if [[ "$version" == 5.1.4-api28-proof ]]; then
  # Gradle can exit zero after a runner/install failure. Require fresh results
  # for both named tests instead of inferring execution from its exit code.
  python - <<'PY'
from pathlib import Path
import xml.etree.ElementTree as ET

root = Path("app/build/outputs/androidTest-results/connected")
expected = {
    "nativeXrayBridgeMovesAnHttpRequestThroughTheSocksEndpoint",
    "normalVlessVpnStartsPassesTrafficAndSurvivesASecondSession",
}
seen = set()
for file in sorted(root.rglob("TEST-*.xml")):
    suite = ET.parse(file).getroot()
    for case in suite.iter("testcase"):
        name = case.get("name")
        if case.get("classname") != "com.v2ray.ang.core.FoxNativeTest" or name not in expected:
            continue
        if name in seen or any(case.find(tag) is not None for tag in ("error", "failure", "skipped")):
            raise SystemExit(f"Duplicate or unsuccessful Android 9 test: {name}")
        seen.add(name)
if seen != expected:
    raise SystemExit(f"Android 9 instrumentation missing fresh results: {sorted(expected - seen)}")
for name in sorted(seen):
    print(f"PASS Android 9: {name}")
PY
fi
