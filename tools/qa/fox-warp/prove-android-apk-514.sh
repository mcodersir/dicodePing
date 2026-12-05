#!/usr/bin/env bash
# Detached packaging proof only; no install, execution, enrollment or publication.
set -euo pipefail
stage=$(realpath "${1:?provide the verified staged provider path}")
root=$(cd "$(dirname "$0")/../../.." && pwd)
install_root=${RUNNER_TEMP:?}
sdk=${ANDROID_HOME:?}
logs=$(mktemp -d "$install_root/fox-warp-apk-guards-514.XXXXXXXX")
trap 'rm -rf -- "$logs"' EXIT
[[ "$stage" == "$install_root"/fox-warp-apk-514-stage ]]
pin=$(cat "$stage/owned-warp.sha256")
[[ "$pin" =~ ^[0-9a-f]{64}$ ]]
export PYTHONPATH="$root/scripts"
provider="$stage/jniLibs/arm64-v8a/libdicode_fox_owned_entry.so"
test "$(sha256sum "$provider" | cut -d' ' -f1)" = "$pin"
python3 "$root/tools/qa/fox-warp/verify_android_owned_provider.py" "$provider" \
    "$sdk/ndk/29.0.14206865/toolchains/llvm/prebuilt/linux-x86_64"

cd "$root/apps/android"
base=(-PdicodeVersion=5.1.4 -PABI_FILTERS=arm64-v8a)
qa=("-PdicodeOwnedWarpQa514Stage=$stage" "-PdicodeOwnedWarpQa514Sha256=$pin")
g() { bash ./gradlew --no-build-cache --no-configuration-cache --console=plain "$@"; }
reject() {
    local reason=$1
    shift
    if "$@" > "$logs/negative.log" 2>&1 || ! grep -Fq -- "$reason" "$logs/negative.log"; then
        cat "$logs/negative.log"
        echo "Expected closed guard not observed: $reason" >&2
        exit 1
    fi
}
ban="5.1.4 WARP QA supports only the ARM64 fdroid debug build"
reject "only qualified for the 5.1.3 candidate" g :app:tasks "${base[@]}" "-PdicodeOwnedWarpStage=$stage"
reject "requires both the isolated provider stage" g :app:tasks "${base[@]}" "${qa[0]}"
reject "$ban" g :app:tasks -PdicodeVersion=5.1.3 -PABI_FILTERS=arm64-v8a "${qa[@]}"
reject "$ban" g :app:tasks -PdicodeVersion=5.1.4 -PABI_FILTERS=x86_64 "${qa[@]}"
for legacy in dicodeAndroid9Proof dicodeAndroid9Release dicodeAndroid9DisposableProof; do
    reject "$ban" g :app:tasks "${base[@]}" "${qa[@]}" "-P$legacy=true"
done
release_input() { DICODE_KEYSTORE_PATH=/nonexistent/test-sentinel g "$@"; }
reject "cannot use release signing inputs" release_input :app:tasks "${base[@]}" "${qa[@]}"
tampered_stage="$stage-tampered"
cp -a -- "$stage" "$tampered_stage"
printf 'a' >> "$tampered_stage/assets/dicode/fox-owned-entry/allowlist-v1.json"
reject "provider bytes or allowlist differ" g :app:tasks "${base[@]}" \
    "-PdicodeOwnedWarpQa514Stage=$tampered_stage" "${qa[1]}"
reject "'assembleFdroidRelease'" g :app:assembleFdroidRelease "${base[@]}" "${qa[@]}"
reject "'assembleTvDebug'" g :app:assembleTvDebug "${base[@]}" "${qa[@]}"
reject "'assemblePlaystoreDebug'" g :app:assemblePlaystoreDebug "${base[@]}" "${qa[@]}"
echo 'PASS closed guards: original 5.1.3 gate intact; non-ARM64, legacy, release inputs, release/TV/Play variant and tamper rejected.'

g :app:clean :app:assembleFdroidDebug "${base[@]}"
plain="app/build/outputs/apk/fdroid/debug/DicodePing-5.1.4-arm64-v8a.apk"
test -f "$plain"
python3 - "$plain" <<'PY'
import pathlib
import sys
import zipfile

with zipfile.ZipFile(sys.argv[1]) as archive:
    for name in archive.namelist():
        path = pathlib.PurePosixPath(name)
        if "fox-owned-entry" in path.parts or path.name in {
            "libdicode_fox_owned_entry.so", "dicode-fox-owned-provider",
        }:
            raise SystemExit("Ordinary 5.1.4 APK unexpectedly contains owned WARP material")
print("PASS ordinary ARM64 5.1.4 APK has no owned WARP material.")
PY

g :app:clean :app:assembleFdroidDebug "${base[@]}" "${qa[@]}"
apk="app/build/outputs/apk/fdroid/debug/qa-fox-warp-5.1.4-arm64-v8a.apk"
test -f "$apk"
test "$(find app/build/outputs/apk -type f -name '*.apk' | wc -l)" -eq 1
tools="$sdk/build-tools/37.0.0"
"$tools/apksigner" verify --print-certs "$apk"
"$tools/aapt2" dump badging "$apk" > "$logs/manifest.txt"
grep -q "^package: name='ir.dicode.ping.fdroid.warpqa514' .*versionName='5.1.4'" "$logs/manifest.txt"
grep -Fxq "minSdkVersion:'29'" "$logs/manifest.txt"
grep -Fxq "targetSdkVersion:'36'" "$logs/manifest.txt"
grep -Fxq "application-debuggable" "$logs/manifest.txt"
grep -Fxq "native-code: 'arm64-v8a'" "$logs/manifest.txt"
python3 "$root/tools/qa/fox-warp/stage_android_owned_provider.py" verify-apk "$apk" \
    --abi arm64-v8a --sha256 "$pin"
python3 - "$apk" "$stage" <<'PY'
import pathlib
import sys
import zipfile

with zipfile.ZipFile(sys.argv[1]) as archive:
    license_name = "assets/dicode/fox-owned-entry/LICENSE-Aether-AGPL.txt"
    if archive.namelist().count(license_name) != 1 or archive.read(license_name) != (pathlib.Path(sys.argv[2]) / license_name).read_bytes():
        raise SystemExit("QA APK license does not match the reviewed provider stage")
print("PASS one separate ARM64 QA APK, digest-bound provider and matching license; no official signature, installed/runtime, or release claim.")
PY
rm -- "$apk"
