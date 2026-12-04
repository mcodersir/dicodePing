# DicodePing 5.1.3 development checklist

Development only, based on public v5.1.2. The maintainer's latest direction is a prerelease once the implementation checklist is complete and automated build/tests pass. Real-world ISP and device validation may happen after that on the prerelease; do not present those results as verified. No partial previews or downloads are to be delivered. Do not publish a stable release or deploy the download site under this instruction.

- [x] Add support and Telegram header links; explain full vs optimized Android packages and back up before uninstalling. Verified in both languages, narrow and wide Chromium viewports.
- [x] CLI displays its actual development version in both help languages and documents traffic output. Built and checked the help/version entry points; packaged network fixture still needs to run.
- [x] RouterOS container adds a local status command with no account secrets or provider request; focused tests pass. Container image and physical RouterOS not yet qualified.
- [x] Desktop Liquid Glass migration, localized presets, severity icons, search/select/cancel of subscriptions, and clipping edge fades. Focused Avalonia tests and the [full desktop development matrix](https://github.com/mcodersir/dicodePing/actions/runs/47250235483) passed; final snapshot verification is separate.
- [x] Android Liquid Glass scenes and message styles. The debug build, unit tests, and all [nine Android 16 emulator scenarios](https://github.com/mcodersir/dicodePing/actions/runs/47254309356) passed. This is not a signed APK qualification.
- [x] Fix the desktop ping completion card and automatic Xray selection for incompatible Community-style shared profiles. Targeted regression and headless UI tests passed; this does not prove a live Community route on the reporter's network.
- [x] Desktop optional cores: individual downloads, selected-only shared bundle fallback, verification, progress and cancellation. Tested in 320px RTL and with local HTTP ZIP fixtures. Real release assets have not been produced.
- [ ] Android optional cores: availability, progress and cancel integrated. Additional cores still arrive together in the signed full APK, not as individual downloads; run the installer path on device.
- [x] Searchable bilingual GPS presets and narrowly scoped advertising filters. Tests passed for presets/rules; desktop picker verified at 320px in both directions. Android device UI still needs testing. In-stream YouTube ads cannot reliably be separated from video by domain rules alone.
- [ ] Re-run CodeQL and check the five historical alerts. The private notification actions passed Android emulator instrumentation; the old alert paths are absent and 40 current Python files were checked for explicit obsolete TLS/SSL settings. This is not a fresh CodeQL scan. The alert dashboard was not accessible, so no old alerts were dismissed.
- [ ] Qualify Android 9 and below optimized build. The app floor remains API 29. Standalone ARM64 Xray, Fox and sing-box API 28 link/alignment checks passed; these are not an API 28 APK or an install/connectivity test. A lower manifest alone is not qualified. Require signed install and actual normal/Fox connectivity before claiming support.
- [x] Replace fake-percent loading with static glass cues in desktop and Android. Narrow RTL loading and Android header-height regression tests passed; measured progress remains determinate.
- [x] Keep connected status compact: a short state, country flag/code and traffic. Emulator tests passed at 320 dp and 1.7× font scale, and verified the Persian details dialog, full IPv6 visibility only in details, the copy action's presence and the retest flow.
- [x] Android GPS session lengths of 1, 5 (default) and 15 minutes. Deadline and cleanup logic passed unit tests; real device mock-provider behavior remains open. Desktop remains scoped to its offline test page.

## Optimized primary downloads (release gate)

- [ ] Ship one optimized primary edition on Desktop and Android, not a second heavy download. Keep the existing desktop portable ZIP name so the old in-app updater finds it. Keep the separate Windows installer, architecture variants, and standalone CLI.
- [ ] Confirm essential engines, Fox and VPN/TUN assets stay bundled. Android's standard ABI packages keep Xray, both HEV paths, Fox and sing-box for normal profiles. Do not confuse the independent Aether feature with Fox's protected WARP provider.
- [ ] Extra engines must install individually from Settings. For Android, prove official signed per-core splits against the installed package/signer/version/ABI, require system consent, and exercise the actual package-owned executable and upgrades. A full replacement APK is not individual delivery.
- [ ] Prepare exactly three download tabs (Desktop, Android, CLI) and a separate router area in a draft. Do not deploy the site or change its live download links under 5.1.3. Apply only after approval for stable 5.1.4.
- [x] A distinct optimized Android 9 ARM64 APK passed official signer/API28/alignment checks, with real local VPN lifecycle on the Android 9 emulator [qualification run](https://github.com/mcodersir/dicodePing/actions/runs/47361614663). No physical device or Android 8-and-older support is claimed, and new WARP integration is separate.

## Upstream regression review

- [PattNG and PattN compatibility checklist (Persian)](PATT-COMPATIBILITY-5.1.3.md): covers the current issue inventory and records tests still needed on both platforms.

- [ ] **Galaxy A25 5G ARM64 APK installation report:** exact APK filename/hash, installer error, Android/One UI, clean install vs existing package and previous install source required. Published 5.1.2 ARM64 was accepted by an Android 16 emulator advertising ARM64, not tested on the physical Galaxy. Candidate install qualification remains open; see the linked Persian checklist.

## Fox on Telecom networks and prerelease gates

- [ ] **Optional WARP entry from the Fox screen:** keep the existing Fox connection as the default. Do not silently substitute a WARP exit for Mozilla. Check the [Arman v1.0.22 reference](https://github.com/armanlife/arman-vpn-client/releases/tag/v1.0.22) and the [regression gates in Persian](FOX-WARP-5.1.3.md). No claim of working on a real Telecom connection.
- [ ] **One complete prerelease only:** no separate Windows or Android previews. Record exact source SHA, asset checksums, package identity and signer compatibility; keep the stable release and download website unchanged. Publish only after required implementation, build, and packaging checks pass. Clearly list empirical device/ISP checks for testers.

## Latest test evidence (development builds only)

- [Android emulator run](https://github.com/mcodersir/dicodePing/actions/runs/47264828900): 11 scenarios passed, including the optional-core panel. Fresh test APK install, wrong-signer rejection, same-signer in-place 5.1.2 → 5.1.3-dev with retained data, and downgrade rejection all passed using disposable debug certificates on the emulator.
- An ARM64-only debug build from the same Android source passed 934 local JVM tests (one release-only case skipped), package identity, signature consistency and 16 KB alignment. A physical Galaxy A25, stable signer qualification and a production upgrade remain open.
- [Isolated WARP TLS tests](https://github.com/mcodersir/dicodePing/actions/runs/47265915083) both passed with real BoringSSL. This is not a live WARP route and does not change Fox or other bundled cores.
- [Both pinned Linux TUN engines](https://github.com/mcodersir/dicodePing/actions/runs/47267236482) passed controlled loopback with real tunnel interfaces. This is not a test of a user ISP, a Windows TUN deployment or Linux distributions in general.

- [Windows isolated native startup](https://github.com/mcodersir/dicodePing/actions/runs/47270745151/job/144832450494) passed with clean settings. This does not qualify the signed installer, driver or a user's PC.
- [Android backup regression and emulator](https://github.com/mcodersir/dicodePing/actions/runs/47270677174) passed: empty restored store count does not trigger a configuration refresh or service restart. Local ZIP handling and mock restore count covered; a full MMKV roundtrip still needs validation.

- [Android 16 emulator run](https://github.com/mcodersir/dicodePing/actions/runs/47274305503) passed all 14 scenarios (including Persian Fox country search and live ping order), plus clean install, same-signer upgrade with data, and wrong-signer/downgrade rejection using disposable debug certificates.

- [Android 16 emulator run](https://github.com/mcodersir/dicodePing/actions/runs/47289716123) passed all 18 cases. The native MMKV fixture verifies one isolated backup/restore and confirms an empty ZIP leaves the existing marker untouched. This does not qualify whole-app migrations or physical devices.

## Still open before prerelease

- Implement WARP as an explicit opt-in Fox entry on both clients, preserving the existing Fox default and exit. Exercise the integrated route with controlled fixtures. Standalone TLS and local transport tests do not mean the feature is present.
- Recheck the distinct signed Android 9 ARM64 optimized edition against the final prerelease source and tested native feature support. Ordinary Android builds keep API 29.
- Produce and verify candidate Windows and Android packages from the exact source SHA. Check Windows installer contents, app startup and version, APK signatures and upgrade compatibility, and the individually delivered optional cores in a controlled environment. Debug APK signing does not prove compatibility with the production signer.
- Run a fresh authorized CodeQL scan; do not manually dismiss the old alerts without evidence.

## For testers after prerelease

- Real Telecom tests for WARP on Android and Windows: sign-in, country selection, traffic, reconnect, and confirm the Fox outlet is unchanged.
- Windows Community Configs with an actual subscription. Report protocol/core and error without publishing credentials.
- Official APK clean install and in-place upgrade on Galaxy A25 5G and other reporter devices; legacy signed package on an Android 9 device.
- Physical Windows tunnel/driver and router device testing on the supported configurations.
