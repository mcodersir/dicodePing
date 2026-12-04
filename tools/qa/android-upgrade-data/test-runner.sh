#!/usr/bin/env bash
# Host-only runner test. No Android app, signer, or physical device is touched.
set -euo pipefail
dir=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
scratch=$(mktemp -d)
trap 'rm -rf -- "$scratch"' EXIT
cat > "$scratch/adb" <<'STUB'
#!/usr/bin/env bash
set -euo pipefail
case "$*" in
    devices) printf 'List of devices attached\nemulator-5554\tdevice\n'; exit ;;
    '-s emulator-5554 shell getprop ro.kernel.qemu') printf '1\n'; exit ;;
    '-s emulator-5554 shell am instrument -w -r '*) ;;
    '-s emulator-5554 shell am instrument -w '*) raw=no ;;
    *) exit 2 ;;
esac
shift 6
if [[ "${raw:-yes}" == yes ]]; then shift; fi
phase=$3
nonce=$6
case "${FIXTURE_FAKE_RESULT:-ok}" in
    ok) p=profile_id; s=subscription_id; code=-1 ;;
    changed) p=wrong_profile; s=subscription_id; code=-1 ;;
    failed) p=profile_id; s=subscription_id; code=0 ;;
    datacheck) printf 'INSTRUMENTATION_RESULT: stream=\nFAIL_UPGRADE_DATA:read-decrypted-vault:AssertionError\n\nINSTRUMENTATION_CODE: 0\n'; exit ;;
    conflicting) p=profile_id; s=subscription_id; code=$'-1\nINSTRUMENTATION_CODE: 0' ;;
    *) exit 3 ;;
esac
if [[ "${raw:-yes}" == no ]]; then
    # AOSP pretty formatting prints stream text without the final result code.
    printf '\nPASS_UPGRADE_DATA:%s:%s:%s:%s\n\n' "$phase" "$nonce" "$p" "$s"
else
    printf 'INSTRUMENTATION_RESULT: stream=\nPASS_UPGRADE_DATA:%s:%s:%s:%s\n\nINSTRUMENTATION_CODE: %s\n' "$phase" "$nonce" "$p" "$s" "$code"
fi
STUB
chmod +x "$scratch/adb"
export PATH="$scratch:$PATH"
unset ANDROID_SERIAL
"$dir/run.sh" seed "$scratch/receipt"
"$dir/run.sh" verify "$scratch/receipt"
if "$dir/run.sh" seed "$scratch/receipt"; then exit 1; fi
if FIXTURE_FAKE_RESULT=changed "$dir/run.sh" verify "$scratch/receipt"; then exit 1; fi
if FIXTURE_FAKE_RESULT=failed "$dir/run.sh" verify "$scratch/receipt"; then exit 1; fi
if FIXTURE_FAKE_RESULT=conflicting "$dir/run.sh" verify "$scratch/receipt"; then exit 1; fi
if FIXTURE_FAKE_RESULT=datacheck "$dir/run.sh" verify "$scratch/receipt" 2>"$scratch/error"; then exit 1; fi
grep -Fxq 'FAIL_UPGRADE_DATA:read-decrypted-vault:AssertionError' "$scratch/error"
echo 'PASS host-only fixture runner receipt, altered ID, and failed Android result'
