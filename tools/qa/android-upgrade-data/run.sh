#!/usr/bin/env bash
# Run only against the disposable signed-upgrade emulator. The target is never cleared/uninstalled here.
set -euo pipefail
[[ $# == 2 && ("$1" == seed || "$1" == verify) ]] ||
    { echo "Usage: $0 seed|verify <fixture-receipt-file>" >&2; exit 2; }
phase=$1
receipt=$2
comp=ir.dicode.fixture.upgradedata/.UpgradeProbe
serial=${ANDROID_SERIAL:-$(adb devices | awk '/^emulator-[0-9]+[[:space:]]+device([[:space:]]|$)/ { print $1 }')}
[[ "$serial" =~ ^emulator-[0-9]+$ ]]
[[ "$(adb -s "$serial" shell getprop ro.kernel.qemu | tr -d '\r')" == 1 ]]
nonce_pattern='^[0-9a-f]{32}$'
guid_pattern='^[A-Za-z0-9_-]{1,128}$'
if [[ "$phase" == seed ]]; then
    [[ ! -e "$receipt" ]] || { echo 'Refusing to reuse a fixture receipt' >&2; exit 2; }
    nonce=$(python3 -c 'import secrets; print(secrets.token_hex(16))')
    profile=
    subscription=
else
    [[ -f "$receipt" && ! -L "$receipt" && "$(wc -c < "$receipt")" -lt 300 ]]
    IFS=: read -r nonce profile subscription < "$receipt"
    [[ "$nonce" =~ $nonce_pattern && "$profile" =~ $guid_pattern && "$subscription" =~ $guid_pattern ]]
fi
out=$(timeout 120 adb -s "$serial" shell am instrument -w -r -e phase "$phase" -e nonce "$nonce" \
    -e profile "${profile:-none}" -e subscription "${subscription:-none}" "$comp" | tr -d '\r')
pattern="^PASS_UPGRADE_DATA:$phase:$nonce:([A-Za-z0-9_-]{1,128}):([A-Za-z0-9_-]{1,128})$"
matched=$(printf '%s\n' "$out" | grep -E "$pattern" || true)
if ! [[ "$matched" =~ $pattern ]] || [[ "$(grep -E '^INSTRUMENTATION_CODE: ' <<<"$out" || true)" != 'INSTRUMENTATION_CODE: -1' ]]; then
    # Deliberately do not dump process stdout, stack traces or the app's account state.
    grep -E '^FAIL_UPGRADE_DATA:[A-Za-z0-9_-]+:[A-Za-z0-9_-]+$' <<<"$out" >&2 || true
    echo "Real Android upgrade-data fixture failed ($phase)" >&2
    exit 1
fi
found_profile=${BASH_REMATCH[1]}
found_subscription=${BASH_REMATCH[2]}
if [[ "$phase" == seed ]]; then
    ( set -o noclobber; umask 077; printf '%s:%s:%s\n' "$nonce" "$found_profile" "$found_subscription" >"$receipt" )
else
    [[ "$profile" == "$found_profile" && "$subscription" == "$found_subscription" ]] ||
        { echo 'Upgrade changed the fixture profile/subscription IDs' >&2; exit 1; }
fi
printf 'PASS Android %s: decrypted Fox vault, MMKV setting, original subscription/profile\n' "$phase"
