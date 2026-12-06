# Android 9 optimized variant: feasibility, not a released package

The standard and optimized packages currently target the same API 29 minimum,
and the optimized APK is produced from that same signed package by trimming
selected payloads. It is not a legacy platform flavor. Nothing in this note
changes the existing package ID, signer, version code or minimum OS.

## Why changing the manifest is insufficient

- `apps/android/app/build.gradle.kts` sets `minSdk = 29`, and the Android package
  repair validation enforces API 29/36 for current official packages.
- `scripts/build-android-core.sh` binds the pinned Xray AAR with
  `gomobile bind -androidapi 29`. Both `scripts/stage-fox.py` and
  `scripts/stage-singbox.py` select NDK API-29 Clang toolchains. Native ELF/API
  compatibility must be established separately for every architecture; a
  manifest change cannot change their imports or runtime behavior.
- The current signed phone install matrix bottoms out at API 29. Existing
  successes do not cover API 28 (Android 9) or older.
- Fox relies on the system WebView in addition to its native helper, VPN
  plumbing and certificate validation. Successful startup is not proof of
  browser login, enrollment, or traffic through a live VPN connection.

## Isolated API 28 proof, not a compatible app

- The exact pinned Xray bridge passed source tests and rebuilt for ARM64 with the official NDK and pinned gomobile targeting API 28. The resulting isolated AAR declares API 28, has no undefined `android_get_device_api_level` or `LIBC_Q` import, and passed the project's ELF and 16 KiB check. Other native components are not qualified on Android 9.
- The VPN builder's `setMetered` and `setHttpProxy` calls start at API 29. They are guarded without changing the existing behavior on supported devices. Any legacy profile still needs explicit labeling for unsupported options, clean install, and a real traffic test.
- Fox, sing-box, HEV and available Aether payloads still have API 29 build declarations; their dependency imports were inspected but this is not device compatibility. Validate or rebuild each one in an isolated API 28 toolchain before changing any app floor.

## Gates for deliberately testing Android 9 support

1. Build a separately named, non-published candidate using minimum API 28;
   validate transitive Android dependencies, platform API/lint use, native
   toolchains, and embedded assets, including Fox and Xray. Audit ABI and
   native libraries before attempting install. Do not mix API-29 native
   caches into an API-28 candidate.
2. On API 28 x86_64 emulator and physical ARM64, test clean install, upgrade
   scenarios supported by the same package identity and signer, configuration
   import, actual non-Fox VPN traffic, revoke/reconnect, retained settings,
   and meaningful errors without disabling TLS or certificate checks.
3. Verify Mozilla login, tunnel establishment, traffic and reconnection on
   API 28 with a current compatible WebView and an authorized test account.
   Control for retired WebViews and self-signed lab certificates; do not make
   contemporary WebView availability or older Android guarantees without proof.
4. Verify the supported API 29 and API 36 packages still pass their existing
   checks before approving any separate Android 9 artifact. Add earlier API
   levels only with equivalent evidence.
