# Android 5.1.4 owned enforcement gate (manual QA, no automatic dispatch)

This is a recipe for a **frozen same-source** Android candidate after normal builds and tests. It does not activate a workflow, install a production build, or publish anything. A source build, UI/daemon flag, test not executed, static APK check, generic green workflow, or empty receipt is not a pass. At the preparation checkpoint these owned enforcement fixtures are **not executed**.

The existing [development job](../../../.github/workflows/android-dev-514.yml) acquires the native inputs, compiles the F-Droid debug build, runs its listed API 36 instrumentation, and then runs an upgrade guard and owned VLESS comparator. Its exact selector does **not** include the split-tunnel case below and it never provisions the dedicated lockdown fixture. Do not append these cases to its existing AVD or infer a pass from that job. Prefer two short separately approved isolated emulator jobs using the same build artifacts; do not merge them into the main Android test lane.

## 1. Freeze one build and record provenance

1. Check out the exact final candidate by its full commit SHA. Record the commit and tree, build workflow and run/job/attempt identifiers, SDK, platform/system image, NDK, Gradle and build-tools versions. Require a clean build checkout/staging directory, with no imported hidden local settings or previous artifact substitutions.
2. Use the same native-payload validation and acquisition steps as the existing development workflow **before** isolating the emulator network. Record the input cache-key and immutable payload/hash manifest for Xray, HEV, optional binaries and bundled geodata. Pin the Android build inputs to this candidate’s workflow, not “latest.” Use only local artifacts during the test legs; no subscription, user account, official signing keys, password, or released APK is needed.
3. Build from the same checkout and Gradle parameters:

   ```sh
   cd apps/android
   ./gradlew assembleFdroidDebug assembleFdroidDebugAndroidTest --no-daemon \
     -PdicodeVersion=5.1.4-dev -PdicodeDebugVersionCode=501004
   ```

   Use exactly `app/build/outputs/apk/fdroid/debug/DicodePing-5.1.4-dev-x86_64.apk` and the single corresponding APK under `app/build/outputs/apk/androidTest/fdroid/debug/`. Verify both APK signatures and equal **debug signer certificate fingerprints** with `apksigner verify --print-certs`, package `ir.dicode.ping.fdroid`, test package `ir.dicode.ping.fdroid.test`, target package and `androidx.test.runner.AndroidJUnitRunner` via the manifest, debug status, actual version/code, and x86_64 native payload. Record the two SHA-256 values **in the build job**, together with the artifact IDs. Verify them in each runner before installation. If either APK is missing, replaced, re-signed, or regenerated in an emulator job, stop; the filename is not provenance. Neither debug APK is the release-signed Android artifact.
4. Save the original logs and outcome codes in each trusted run. Use `set -euo pipefail` when teeing output; a receipt parser does not replace checking command exit. Use new run-specific log paths, not files that can contain results from a prior run. Record explicit approval that both AVDs are disposable.

## 2. Split-tunnel OS UID assignment (AVD A)

- Start a **fresh, explicitly disposable** Android API **36** x86_64 Google APIs AVD (`-no-snapshot-load -no-snapshot-save -wipe-data`), no accounts/real app data or existing app installs, no earlier VPN and no device/profile owner. Verify only that emulator is online using `adb devices`, exact serial `emulator-NNNN`, AVD name, QEMU property, SDK 36, x86_64 and primary user 0 before any setup. Use `adb -s "$SPLIT_SERIAL"` for every command.
- Enforce no connected non-VPN carrier with Android airplane mode and Wi-Fi off on **that disposable AVD only**; record the isolation and let the instrumentation independently reject an internet-capable non-VPN network before it starts. Never call `dumpsys connectivity --diag`; the fixture reads `dumpsys -t 3 connectivity networks` only. Install the two exact verified debug APKs locally.
- Establish permission only on this owned AVD. If the approved isolated runner uses the repository’s existing test-only VLESS/Lifecycle consent mechanism, it can provision app-level debug consent for **this package only** with `adb -s "$SPLIT_SERIAL" shell appops set ir.dicode.ping.fdroid ACTIVATE_VPN allow`. This is not a proof of a real user consent flow. Otherwise use Android’s actual foreground VPN permission dialog with a throwaway local fixture profile and stop it before the test. Do not provision device owner, enable real user settings, or begin any other VPN in this lane. The test itself requires `VpnService.prepare(context) == null` and rejects missing consent.
- Run only this exact selector, without optional feature flags or other suites, for the explicit owned-emulator argument:

  ```sh
  set -euo pipefail
  adb -s "$SPLIT_SERIAL" shell am instrument -w -r \
    -e dicodeOwnedSplitVpnApi36 true \
    -e class 'com.v2ray.ang.core.SplitTunnelOwnedVpn514Test#allowlistAppliesToItsExactVpnAndLeavesNoReceiptAfterStopOrFailedReplacement' \
    ir.dicode.ping.fdroid.test/androidx.test.runner.AndroidJUnitRunner | tee "$SPLIT_LOG"
  ```

- **Affirmative evidence** is one actual successful case with no skip: Android registers a VPN owned by DicodePing scoped to the one selected different UID, plus matching daemon counts. After stop the interface and positive receipt disappear; a freshly created replacement has a new network ID and reports an unavailable entry separately; an unavailable-only allowlist fails startup without falling back to unrestricted selection. The fixture reserves only a guest IPv4 loopback endpoint and asserts it received **no traffic**.
- Verify there is no remaining owned VPN on the emulator, uninstall both fixture APKs, confirm package removal, and destroy this AVD, without saving a reusable snapshot. If teardown cannot be verified, discard it and mark the leg incomplete. This is **OS UID assignment and live receipt evidence only**, not a packet path/bypass test, an IPv6 claim, or proof of deny-list behavior. Do not reuse the lockdown AVD.

## 3. Android OS lockdown with no VPN service (AVD B)

- A separate job/AVD (prefer another runner; a reused numeric adb port is not a shared device) must be **newly wiped, explicitly named**, alone online, API 35+, with primary user 0, no accounts, app installs or admin owner. Use API 36 x86_64 to align with the approved split run. Never use a physical device or a user's emulator. Do not set up VPN consent or enrol another package first.
- Allow the emulator's **owned host-loopback alias only** for test traffic. Ensure that the owned runner network policy allows its `10.0.2.2` path to the host `127.0.0.1` listener but blocks off-host egress for that emulator process/isolated guest. Make this restriction *after* obtaining build/SDK inputs, *before* boot/installation. Record the runner isolation policy rather than making an external connectivity probe. If the runner cannot keep the host alias available while excluding outside traffic, do not run the lockdown leg. Do **not** put this AVD in the split lane’s carrier-off mode: that would eliminate the positive control. Never change host firewall/network settings on a shared or user machine.
- Install SDK platform 35/build-tools 35.0.0 and Java/Python prerequisites for the disposable DPC. Invoke its guarded [owned lockdown fixture](../android-lockdown/README.md) with the exact build-job APK SHA-256:

  ```sh
  set -euo pipefail
  python3 tools/qa/android-lockdown/run_owned_lockdown.py \
    --i-confirm-disposable-empty-avd --serial "$LOCKDOWN_SERIAL" --avd "$LOCKDOWN_AVD" \
    --sdk "$ANDROID_SDK_ROOT" --debug-apk "$FROZEN_DEBUG_APK" --sha256 "$FROZEN_DEBUG_SHA256" \
    | tee "$LOCKDOWN_LOG"
  ```

- **Affirmative evidence** requires a successful exact nonce reply from the separate fixture UID without lockdown; documented Android DevicePolicyManager selects only the exact DicodePing debug package with lockdown active and an empty allowlist; DicodePing VPN process/transport is absent; the same owned endpoint receives **zero accepts** during the negative leg; removal of policy restores that same endpoint from the same probe UID. The fixture must report verified removal of its device owner and both APK installations. An app boolean, a route that failed already before lockdown, a missing ready receipt, or just a timeout is not proof.
- Stop and destroy the disposable AVD after cleanup. If the fixture cannot verify removal, report the cleanup blocker, discard that emulator and do not call the leg a pass. Do not try to repair or clear policies on any real/administered device. This is **IPv4 TCP absent-VPN lockdown** evidence for the observed Android image and one probe UID, not IPv6, a DNS leak test, active-tunnel performance, protection over reconnects, or all apps/OS versions. It does not certify the user-controlled Settings UI or an official signed release.

## 4. Accept only paired, exact receipts

After confirming both original exit statuses, candidate/build hashes, isolation, separate AVDs and teardown in the trusted run:

```sh
python3 tools/qa/android-owned-enforcement/verify_receipts.py \
  --source "$FROZEN_SOURCE_SHA" --split "$SPLIT_LOG" --lockdown "$LOCKDOWN_LOG"
```

Capture the two logs with the build/job provenance, not alongside private settings or raw config. The offline helper rejects absent, duplicate, skipped, wrong or malformed results; it cannot establish that off-host traffic was blocked or that logs/artifacts truly came from the supplied source. The tool does not dispatch, run or alter the emulator.

Android **9 / API 28** is outside both gates: the public `VpnService` policy getters are Android 10/API 29+, the DPC harness here requires the specified modern emulator, and the per-app fixture targets API 36 AOSP diagnostics. Do not infer that Android 9 lacks an OS feature, or claim Android 9 package installation/upgrade or enforcement here. That compatibility gate has its own `.github/workflows/android9-proof-514.yml` and must independently qualify the official APK; native payload structure or syntax alone does not establish Android 9 VPN behavior.
