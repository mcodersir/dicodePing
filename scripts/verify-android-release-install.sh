#!/usr/bin/env bash
set -euo pipefail

api=$1
abi=$2
alternate=$3
shift 3

version=5.1.91
version_code=55109100
prefix="dist-android/DicodePing-$version"

python3 scripts/verify-android-installation.py --version "$version" --code "$version_code" \
    --baselines "$@" --candidate "$prefix-$abi.apk" --alternate "$prefix-$alternate.apk"

if [[ $api == 36 ]]; then
    for baseline in "$@"; do
        python3 scripts/verify-apk-installer-ui.py --abi "$abi" --version "$version" \
            --baseline "install-check/$baseline.apk"
        mv installer-ui-evidence "installer-ui-evidence-$baseline"
    done
fi
