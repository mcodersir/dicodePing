#!/usr/bin/env bash
# Enter only a fresh private network namespace on a disposable hosted runner.
set -euo pipefail

[[ "$#" == 1 && "${RUNNER_ENVIRONMENT:-}" == github-hosted ]] || exit 2
input=$(realpath -- "$1")
[[ "$input" == "${RUNNER_TEMP:?}"/dicode-android-launch-514.* && -d "$input" ]] || exit 2
qa_dir=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
sdk=$(realpath -- "${ANDROID_HOME:?}")
avd_home="${ANDROID_AVD_HOME:-${ANDROID_USER_HOME:-$HOME/.android}/avd}"
test -f "$avd_home/dicode-tv-514.avd/config.ini"
host_netns=$(readlink /proc/self/ns/net)
[[ "$host_netns" =~ ^net:\[[0-9]+\]$ ]]
uid=$(id -u)
gid=$(id -g)
test "$uid" != 0


nonce=$(od -An -N16 -tx1 /dev/urandom | tr -d ' \n')
[[ "$nonce" =~ ^[0-9a-f]{32}$ ]]
hash=$(sha256sum -- "$input/DicodePing-5.1.4-tv-universal.apk" | cut -d' ' -f1)
[[ "$hash" =~ ^[0-9a-f]{64}$ ]]
receipt="DICODE_TV_QA_RECEIPT_V1 $nonce $hash"
evidence=$(mktemp "$input/tv-evidence.XXXXXXXX")
trap 'rm -f -- "$evidence"' EXIT
# Only lo is configured, and only *after* entering a distinct namespace.
# No host-wide firewall, route, iptables or interface changes are performed.
sudo -- unshare --net -- bash "$qa_dir/run_tv_isolated_worker.sh" namespace \
  "$host_netns" "$uid" "$gid" "$HOME" "$sdk" "$avd_home" "$qa_dir" "$input" "$nonce" \
  </dev/null | tee "$evidence"
# Successful emulator boot or an empty worker is never a successful TV test.
# Require exactly one same-run, exact-artifact receipt from the isolated guard.
if [[ "$(grep -c '^DICODE_TV_QA_RECEIPT_V1 ' "$evidence")" != 1 ||
      "$(grep -Fxc -- "$receipt" "$evidence")" != 1 ]]; then
  echo 'Android TV QA: missing, duplicate or invalid install-and-launch receipt' >&2
  exit 1
fi
echo 'PASS isolated Android TV install-and-launch receipt verified'
