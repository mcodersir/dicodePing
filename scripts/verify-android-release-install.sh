#!/usr/bin/env bash
set -euo pipefail

api=$1
abi=$2
alternate=$3
shift 3

version=5.1.95
version_code=55109500
prefix="dist-android/DicodePing-$version"

# A missing or silently substituted API level must not count as a valid install proof.
actual_api=$(adb shell getprop ro.build.version.sdk | tr -d '\r\n')
[[ "$actual_api" == "${api%%.*}" ]] || { echo "Expected API $api, booted API $actual_api" >&2; exit 1; }

python3 scripts/verify-android-installation.py --version "$version" --code "$version_code" \
    --baselines "$@" --candidate "$prefix-$abi.apk" --alternate "$prefix-$alternate.apk"

if [[ ${api%%.*} -ge 36 ]]; then
    for baseline in "$@"; do
        python3 scripts/verify-apk-installer-ui.py --abi "$abi" --version "$version" \
            --baseline "install-check/$baseline.apk"
        mv installer-ui-evidence "installer-ui-evidence-$baseline"
    done
fi
