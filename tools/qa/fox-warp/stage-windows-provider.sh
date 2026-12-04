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
pinned=f129cc45ae1a190ea3546d4a571a3db4a52babfe
git init -q "$scratch"
git -C "$scratch" remote add origin https://github.com/arman-org/Aether.git
git -C "$scratch" fetch --no-tags --depth 1 origin refs/tags/arman-v2.4.0-1
git -C "$scratch" checkout --quiet --detach FETCH_HEAD
test "$(git -C "$scratch" rev-parse HEAD)" = "$pinned"
patches="$repo/tools/qa/fox-warp"
cd "$patches"
sha256sum --check <<'PINS'
2290c676bc04ab424e68896bad76d4424c8caf9a3ea0d432be6645f548d41123  aether-fail-closed.patch
27577d51684c83d6e846d3823825f762c71ec1702dc93197d094f06b0f8818ac  aether-owned-entry.patch
8ce6bf5d3261415c7fe7b491bbf9e48d70f8c1c52ff612651ed8d9b1069f2f9f  aether-owned-launch.patch
ed2547da2b071ef5271385c347d5abb67c9f27f2781c9929ee785a26c1694430  aether-owned-data-bridge.patch
ab6075acd0f259979f97c8bc27e4170ad001078693d53ec48e6888b51f698285  aether-windows-owned-entry.patch
6dabcb796523cd997c1868a99b8412b301f0daade203a84d726e1cb2dd4cd9ba  aether-windows-owned-launch.patch
09acddfa66b79cc24b3e5bc85d579583a2edf504df889dc54909e283ed574767  aether-owned-enrollment.patch
9c4548cc31cc956ef4b645df7d6baa562a4a9fc8c65912fd86e6cf525cd73191  aether-owned-identity.patch
6af90aaf91424c18b88eff859f6204a96ec468f449993fff9ba8798caaac07f0  aether-owned-enrollment-pipe.patch
PINS
for name in aether-fail-closed aether-owned-entry aether-owned-launch aether-owned-data-bridge aether-windows-owned-entry aether-windows-owned-launch aether-owned-enrollment aether-owned-identity aether-owned-enrollment-pipe; do
  git -C "$scratch" apply --check "$patches/$name.patch"
  git -C "$scratch" apply "$patches/$name.patch"
done
rustup toolchain install 1.95.0 --profile minimal --target x86_64-pc-windows-msvc
cd "$scratch/aether"
cargo +1.95.0 test --locked --target x86_64-pc-windows-msvc --lib --features fox-owned-entry fox_owned_entry_windows
cargo +1.95.0 build --locked --target x86_64-pc-windows-msvc --release --features fox-owned-entry --bin dicode-fox-owned-provider
source_path="$scratch/aether/target/x86_64-pc-windows-msvc/release/dicode-fox-owned-provider.exe"
test -f "$source_path"
mkdir -p "$stage"
cp "$source_path" "$stage/dicode-fox-owned-provider.exe"
sha256sum "$stage/dicode-fox-owned-provider.exe" | cut -d' ' -f1 > "$stage/owned-warp.sha256"
test "$(wc -c < "$stage/owned-warp.sha256")" -eq 65
