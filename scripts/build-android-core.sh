#!/usr/bin/env bash
set -euo pipefail
project_root=$(cd "$(dirname "$0")/.." && pwd)
native_root="$project_root/native-upstream/AndroidLibXrayLite"
android_api=${DICODE_XRAY_ANDROID_API:-29}
android_target=${DICODE_XRAY_ANDROID_TARGET:-android/arm,android/arm64,android/386,android/amd64}
case "$android_api:$android_target" in
    29:android/arm,android/arm64,android/386,android/amd64|28:android/arm64|28:android/amd64|24:android/arm,android/arm64|24:android/arm64|24:android/arm) ;;
    *) echo "Unsupported Android Xray build target: $android_api:$android_target" >&2; exit 2 ;;
esac
wrapper_pin=${DICODE_ANDROID_XRAY_WRAPPER:-c4f9fe839be9878c144b788b813e4a7ab1b7db07}
core_pin=${DICODE_ANDROID_XRAY_CORE:-a961f9a47fe69e64a6090706061541c54315c933}
git -C "$native_root" fetch --depth 1 origin "$wrapper_pin"
git -C "$native_root" checkout --detach FETCH_HEAD
test "$(git -C "$native_root" rev-parse HEAD)" = "$wrapper_pin"
git -C "$native_root" apply --check "$project_root/scripts/patches/android-core-health.patch"
git -C "$native_root" apply "$project_root/scripts/patches/android-core-health.patch"
# Backport PattNG P80's geodata reload and regression test without changing the wrapper API.
if [ "$wrapper_pin:$core_pin" = 31b8ca3bdab48f1726cbe6951ed83b7edd0a1431:15494e07126ff81ca9fbd898aabfeabb9690aa4e ]; then
    git -C "$native_root" apply "$project_root/scripts/patches/android-pattng-p80-geodata.patch"
fi
cp "$project_root/scripts/patches/libv2ray_dicode_health_test.go.txt" "$native_root/libv2ray_dicode_health_test.go"
# The source-built AAR has no pre-generated Geo assets. Bundle the files
# referenced by default/user routing in the APK; native Xray can read APK assets
# directly, including before the UI has copied them into the user asset folder.
python "$project_root/scripts/stage-android-geodata.py"
cd "$native_root"
if [ "$core_pin" = a961f9a47fe69e64a6090706061541c54315c933 ] || [ "$core_pin" = 1d9d88dfb28ce22e02288992c7bdf14d1c9a4ddf ] || [ "$core_pin" = 15494e07126ff81ca9fbd898aabfeabb9690aa4e ] || [ "$core_pin" = 6de03d0cd7fd487ba9744d0e6cb8ead686a0e7ca ] || [ "$core_pin" = be084ade21cd469ae036342107325a631ba23996 ]; then
    case "$core_pin" in
        a961f9a47fe69e64a6090706061541c54315c933) xray_tag=v26.12.27 ;;
        1d9d88dfb28ce22e02288992c7bdf14d1c9a4ddf) xray_tag=v26.12.25 ;;
        be084ade21cd469ae036342107325a631ba23996) xray_tag=v26.12.15 ;;
        6de03d0cd7fd487ba9744d0e6cb8ead686a0e7ca) xray_tag=v26.12.8 ;;
        15494e07126ff81ca9fbd898aabfeabb9690aa4e) xray_tag=v26.12.1 ;;
    esac
    source_path=$(mktemp -d)
    trap 'rm -rf "$source_path"' EXIT
    git clone --quiet --depth 1 --branch "$xray_tag" https://github.com/patterniha/Xray-core.git "$source_path/xray"
    test "$(git -C "$source_path/xray" rev-parse HEAD)" = "$core_pin"
    git -C "$source_path/xray" apply "$project_root/scripts/patches/xray-legacy-config.patch"
    go mod edit -replace=github.com/xtls/xray-core="$source_path/xray"
else
    go mod edit -replace=github.com/xtls/xray-core=github.com/patterniha/xray-core@"$core_pin"
fi
go mod tidy
go test -timeout 120s ./...
# Match the module's pinned mobile bindings instead of installing an unbounded latest tool.
go install golang.org/x/mobile/cmd/gomobile@v0.0.0-20261011034528-197770444867
export PATH="$(go env GOPATH)/bin:$PATH"
gomobile init
mkdir -p "$project_root/apps/android/app/libs"
gomobile bind -target="$android_target" -androidapi "$android_api" -trimpath \
    -ldflags='-s -w -buildid= -checklinkname=0' -o "$project_root/apps/android/app/libs/libv2ray.aar" ./
sha256sum "$project_root/apps/android/app/libs/libv2ray.aar"
