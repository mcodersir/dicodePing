#!/usr/bin/env bash
set -euo pipefail

api=$1
abi=$2
alternate=$3
shift 3

version=5.1.2
version_code=55100200
prefix="dist-android/DicodePing-$version"

python3 scripts/verify-android-installation.py --version "$version" --code "$version_code" \
    --baselines "$@" --candidate "$prefix-$abi.apk" --alternate "$prefix-$alternate.apk"

if [[ $abi == universal ]]; then
    mv install-check/installation-results.json install-check/full-installation-results.json
    python3 scripts/verify-android-installation.py --version "$version" --code "$version_code" \
        --baselines 5.0.2 5.0.3 5.0.9 5.1.0 5.1.1 --candidate "$prefix-android-optimized-universal.apk" --alternate "$prefix-universal.apk"
fi

if [[ $api == 36 ]]; then
    for baseline in "$@"; do
        python3 scripts/verify-apk-installer-ui.py --abi "$abi" --version "$version" \
            --baseline "install-check/$baseline.apk"
        mv installer-ui-evidence "installer-ui-evidence-$baseline"
    done
fi
