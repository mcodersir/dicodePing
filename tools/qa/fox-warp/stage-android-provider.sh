#!/usr/bin/env bash
# Build and verify the dedicated ARM64 provider for Android 9+; no install or upload.
set -euo pipefail
destination=${1:?provide an empty stage path}
test ! -e "$destination"
repo=${GITHUB_WORKSPACE:?}
temp=${RUNNER_TEMP:?}
sdk=${ANDROID_HOME:?}
scratch=$(mktemp -d "$temp/fox-owned-android.XXXXXXXX")
trap 'rm -rf -- "$scratch"' EXIT
bash "$repo/tools/qa/fox-warp/prepare-owned-provider-source.sh" "$scratch"
export ANDROID_NDK_HOME="$sdk/ndk/29.0.14206865"
export ANDROID_NDK_ROOT="$ANDROID_NDK_HOME"
export BORING_BSSL_RUST_CPPLIB_aarch64_linux_android='static:-bundle=c++'
export RUSTFLAGS='-Clink-arg=-Wl,-z,max-page-size=16384 -Clink-arg=-Wl,-z,common-page-size=16384'
export CARGO_TERM_COLOR=never
export PYTHONPATH="$repo/scripts"
llvm="$ANDROID_NDK_HOME/toolchains/llvm/prebuilt/linux-x86_64"
test -x "$llvm/bin/aarch64-linux-android28-clang"
rustup toolchain install 1.95.0 --profile minimal --target aarch64-linux-android
cargo +1.95.0 install cargo-ndk --version '=4.1.2' --locked
cd "$scratch/aether"
cargo +1.95.0 ndk -t arm64-v8a --platform 28 build --locked --release --no-default-features --features fox-owned-entry --bin dicode-fox-owned-provider
exe="$scratch/aether/target/aarch64-linux-android/release/dicode-fox-owned-provider"
digest=$(sha256sum "$exe" | cut -d' ' -f1)
python3 "$repo/tools/qa/fox-warp/stage_android_owned_provider.py" stage "$exe" "$llvm" "$destination" --abi arm64-v8a --sha256 "$digest"
cp "$scratch/LICENSE" "$destination/assets/dicode/fox-owned-entry/LICENSE-Aether-AGPL.txt"
printf '%s\n' "$digest" > "$destination/owned-warp.sha256"
