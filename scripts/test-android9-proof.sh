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
./gradlew :app:connectedFdroidDebugAndroidTest --no-daemon -PdicodeAndroid9Proof=true \
  "-PdicodeVersion=$version" -PABI_FILTERS=x86_64 \
  -Pandroid.testInstrumentationRunnerArguments.class='com.v2ray.ang.core.FoxNativeTest#nativeXrayBridgeMovesAnHttpRequestThroughTheSocksEndpoint,com.v2ray.ang.core.FoxNativeTest#normalVlessVpnStartsPassesTrafficAndSurvivesASecondSession'
