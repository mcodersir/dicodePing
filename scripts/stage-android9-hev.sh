#!/usr/bin/env bash
# Build the pinned normal HEV payload for one ABI at API 28. No signing.
set -euo pipefail
case "${1:-}" in arm64-v8a|x86_64) abi=$1;; *) exit 2;; esac
upstream=${2:?PattNG source is required}
output=${3:?output directory is required}
test "$(git -C "$upstream" rev-parse HEAD)" = 79e2b783a692e8926a2060bfa4e1dafcf11cbfba
test "$(git -C "$upstream/hev-socks5-tunnel" rev-parse HEAD)" = 75dbc1e9ace6c70d3d1b94df7c283efe1de7effc
test "$(grep -c 'APP_PLATFORM=android-29' "$upstream/compile-hevtun.sh")" = 2
test "$(grep -c '^ABIS="armeabi-v7a arm64-v8a x86 x86_64"$' "$upstream/compile-hevtun.sh")" = 1
script=$(mktemp "$upstream/dicode-api28-XXXXXX.sh")
trap 'rm -f -- "$script"' EXIT
sed -e 's/APP_PLATFORM=android-29/APP_PLATFORM=android-28/g' \
    -e "s/^ABIS=.*/ABIS=\"$abi\"/" "$upstream/compile-hevtun.sh" > "$script"
bash "$script"
install -D -m 755 "$upstream/libs/$abi/libhev-socks5-tunnel.so" "$output/$abi/libhev-socks5-tunnel.so"
install -D -m 755 "$upstream/libs/$abi/libhevsockstun.so" "$output/$abi/libhevsockstun.so"
