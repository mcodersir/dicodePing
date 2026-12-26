#!/usr/bin/env bash
# Build the pinned normal HEV payload for one ABI at API 24 or 28. No signing.
set -euo pipefail
case "${1:-}" in arm64-v8a|armeabi-v7a|x86_64) abi=$1;; *) exit 2;; esac
upstream=${2:?PattNG source is required}
output=${3:?output directory is required}
api=${4:-28}
case "$api" in 24|28) ;; *) echo "Unsupported legacy HEV API: $api" >&2; exit 2;; esac
head_rev=$(git -C "$upstream" rev-parse HEAD)
test "$head_rev" = 79e2b783a692e8926a2060bfa4e1dafcf11cbfba -o "$head_rev" = a9833ac19c63eecad94b9bac9ae2d95451f802e4 -o "$head_rev" = 96fece8d0383116edf6425c8fd300f4575c3a3d6 -o "$head_rev" = 7698fc97df33b90e891aa19c5bbc993fd6bf35b2
test "$(git -C "$upstream/hev-socks5-tunnel" rev-parse HEAD)" = 75dbc1e9ace6c70d3d1b94df7c283efe1de7effc -o "$(git -C "$upstream/hev-socks5-tunnel" rev-parse HEAD)" = 74a76b9eca60f34b72f333f8664d353a0c9adf20
test "$(grep -c 'APP_PLATFORM=android-29' "$upstream/compile-hevtun.sh")" = 2
test "$(grep -c '^ABIS="armeabi-v7a arm64-v8a x86 x86_64"$' "$upstream/compile-hevtun.sh")" = 1
script=$(mktemp "$upstream/dicode-api${api}-XXXXXX.sh")
trap 'rm -f -- "$script"' EXIT
sed -e "s/APP_PLATFORM=android-29/APP_PLATFORM=android-${api}/g" \
    -e "s/^ABIS=.*/ABIS=\"$abi\"/" "$upstream/compile-hevtun.sh" > "$script"
bash "$script"
install -D -m 755 "$upstream/libs/$abi/libhev-socks5-tunnel.so" "$output/$abi/libhev-socks5-tunnel.so"
install -D -m 755 "$upstream/libs/$abi/libhevsockstun.so" "$output/$abi/libhevsockstun.so"
