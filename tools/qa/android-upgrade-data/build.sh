#!/usr/bin/env bash
# Produces unsigned fixture APK. Trust/signing belongs exclusively to release CI.
set -euo pipefail
[[ $# == 1 ]] || { echo "Usage: $0 <unsigned-output.apk>" >&2; exit 2; }
src=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
out=$(realpath -m -- "$1")
[[ ! -e "$out" ]] || { echo 'Refusing to overwrite an existing APK' >&2; exit 2; }
sdk=${ANDROID_HOME:-${ANDROID_SDK_ROOT:-/usr/local/lib/android/sdk}}
tools=${DICODE_TEST_ANDROID_TOOLS:-"$sdk/build-tools/37.0.0"}
platform=${DICODE_TEST_ANDROID_JAR:-"$sdk/platforms/android-37.0/android.jar"}
work=$(mktemp -d)
trap 'rm -rf -- "$work"' EXIT
mkdir "$work/classes" "$work/dex"
javac --release 11 -Xlint:all -Werror -cp "$platform" -d "$work/classes" "$src/UpgradeProbe.java"
"$tools/d8" --min-api 28 --lib "$platform" --output "$work/dex" \
    "$work/classes/ir/dicode/fixture/upgradedata/UpgradeProbe.class"
"$tools/aapt2" link -I "$platform" --manifest "$src/AndroidManifest.xml" -o "$work/base.apk"
python3 - "$work" <<'PY'
from pathlib import Path
import sys
from zipfile import ZipFile, ZIP_STORED
path = Path(sys.argv[1])
with ZipFile(path / "base.apk", "a", compression=ZIP_STORED) as apk:
    apk.write(path / "dex/classes.dex", "classes.dex")
PY
mkdir -p -- "$(dirname -- "$out")"
"$tools/zipalign" -f -P 16 4 "$work/base.apk" "$out"
"$tools/zipalign" -c -P 16 4 "$out"
printf 'Built and aligned unsigned upgrade-data instrumentation APK\n'
