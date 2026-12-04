#!/usr/bin/env bash
# Build the one dedicated provider from a pinned, reviewed stack inside CI.
# Do not run deployment or send any WARP/registration requests.
set -euo pipefail
stage=${1:?provide an empty staging directory}
test ! -e "$stage"
repo=${GITHUB_WORKSPACE:?}
temp=${RUNNER_TEMP:?}
scratch=$(mktemp -d "$temp/fox-owned-window.XXXXXXXX")
trap 'rm -rf -- "$scratch"' EXIT
bash "$repo/tools/qa/fox-warp/prepare-owned-provider-source.sh" "$scratch"
rustup toolchain install 1.95.0 --profile minimal --target x86_64-pc-windows-msvc
cd "$scratch/aether"
cargo +1.95.0 test --locked --target x86_64-pc-windows-msvc --lib --features fox-owned-entry fox_owned_entry_windows
cargo +1.95.0 build --locked --target x86_64-pc-windows-msvc --release --features fox-owned-entry --bin dicode-fox-owned-provider
source_path="$scratch/aether/target/x86_64-pc-windows-msvc/release/dicode-fox-owned-provider.exe"
test -f "$source_path"
mkdir -p "$stage"
cp "$source_path" "$stage/dicode-fox-owned-provider.exe"
cp "$scratch/LICENSE" "$stage/LICENSE-Aether-AGPL.txt"
# Hash bytes, not a DOS filename: GNU checksum output escapes backslashes.
digest_line=$(sha256sum < "$stage/dicode-fox-owned-provider.exe")
digest=${digest_line%% *}
if [[ ! "$digest" =~ ^[0-9a-f]{64}$ ]]; then
  printf '%s\n' 'Windows owned provider: invalid SHA-256 output' >&2
  exit 1
fi
printf '%s\n' "$digest" > "$stage/owned-warp.sha256"
if [[ $(wc -c < "$stage/owned-warp.sha256") -ne 65 ]]; then
  printf '%s\n' 'Windows owned provider: digest sidecar must contain 64 hex digits and one LF' >&2
  exit 1
fi
