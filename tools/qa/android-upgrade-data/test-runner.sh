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
    '-s emulator-5554 shell am instrument -w '*) ;;
    *) exit 2 ;;
esac
phase=$9
nonce=${12}
case "${FIXTURE_FAKE_RESULT:-ok}" in
    ok) p=profile_id; s=subscription_id; code=-1 ;;
    changed) p=wrong_profile; s=subscription_id; code=-1 ;;
    failed) p=profile_id; s=subscription_id; code=0 ;;
    *) exit 3 ;;
esac
printf 'PASS_UPGRADE_DATA:%s:%s:%s:%s\nINSTRUMENTATION_CODE: %s\n' "$phase" "$nonce" "$p" "$s" "$code"
STUB
chmod +x "$scratch/adb"
export PATH="$scratch:$PATH"
unset ANDROID_SERIAL
"$dir/run.sh" seed "$scratch/receipt"
"$dir/run.sh" verify "$scratch/receipt"
if "$dir/run.sh" seed "$scratch/receipt"; then exit 1; fi
if FIXTURE_FAKE_RESULT=changed "$dir/run.sh" verify "$scratch/receipt"; then exit 1; fi
if FIXTURE_FAKE_RESULT=failed "$dir/run.sh" verify "$scratch/receipt"; then exit 1; fi
echo 'PASS host-only fixture runner receipt, altered ID, and failed Android result'
