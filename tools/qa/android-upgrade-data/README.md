# In-place Android upgrade data fixture

This test APK is separate from the DicodePing app and is never a release asset. It targets the official sideload package `ir.dicode.ping.fdroid`. Build it without a signer:

```sh
bash tools/qa/android-upgrade-data/build.sh install-check/upgrade-data-unsigned.apk
```

The authorized release CI must sign the aligned fixture with the **same official Android signer as the tested app**, to a different file (e.g. `install-check/upgrade-data.apk`), using its existing signer variables and without exporting secrets or uploading the test APK. The fixture has no release lineage of its own. Run only on a disposable Android emulator. With the official baseline installed and the signed fixture APK installed separately (`adb install -r install-check/upgrade-data.apk`):

```sh
bash tools/qa/android-upgrade-data/run.sh seed install-check/receipt-for-this-baseline.txt
adb install --no-streaming -r dist-android/DicodePing-5.1.3-arm64-v8a.apk
bash tools/qa/android-upgrade-data/run.sh verify install-check/receipt-for-this-baseline.txt
```

Use a new receipt and clean emulator target per **baseline scenario**, but no target uninstall or clear between its `seed` and `verify` calls. Capture the fixture's result before running any further test that resets app settings. The same receipt can verify again after a same-signer architecture switch. Do not execute against a user's phone: the fixture refuses to seed an existing Fox vault, but it does write a real language setting and synthetic profile. Use the existing package/marker-only lane for older releases which predate these storage APIs.

The smoke driver requires an emulator, the exact expected package ID and target UID, and a passing Android instrumentation code. The instrumented Android process calls the **installed target's** Fox account and MMKV classes through exact Java reflection. Baseline seeding uses the app's AndroidKeyStore-backed encrypted vault, a never-real `.invalid` identity, an intentionally invalid offline token, the production language setting, and `FoxAccounts.sync` to create the app's real subscription, profile and raw configuration. It does not call login, connect, update the subscription, or select the synthetic profile.

Verification calls the production decrypt/read APIs, checks the synthetic fields, preference and quota, matches the original IDs (not new lookalikes), and checks subscription/profile membership and raw Fox metadata. It does **not** rewrite or repair them. Receipts contain a random synthetic seed and record IDs only; no real user data, URLs with credentials, or decrypted objects are printed. An unavailable baseline API or unexpected migration fails; do not lower this to a marker test for a 5.1.x build without documenting the incompatibility. Passing is representative app-state evidence, not proof of every prior app version, config protocol, issuer, or physical device.

Host-only verification:

```sh
bash tools/qa/android-upgrade-data/test-runner.sh
```

The host runner test uses a stub ADB to exercise receipt matching, altered IDs and rejected instrumentation status. Only a signed, real emulator run proves the storage upgrade.
