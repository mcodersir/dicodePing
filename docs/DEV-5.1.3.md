# DicodePing 5.1.3 development checklist

Development only, based on the public v5.1.2 tag. No public tag, release, or Pages deployment until the maintainer explicitly requests release. The download-page preview keeps the public v5.1.2 artifact links.

- [x] Add support and Telegram header links; explain full vs optimized Android packages and back up before uninstalling. Verified in both languages, narrow and wide Chromium viewports.
- [x] CLI displays its actual development version in both help languages and documents traffic output. Built and checked the help/version entry points; packaged network fixture still needs to run.
- [x] RouterOS container adds a local status command with no account secrets or provider request; focused tests pass. Container image and physical RouterOS not yet qualified.
- [x] Desktop Liquid Glass migration, localized presets, severity icons, search/select/cancel of subscriptions, and clipping edge fades. Focused Avalonia tests passed; the full integrated desktop matrix is still a gate.
- [ ] Android Liquid Glass scenes and message styles: integrated with native instrumentation; the debug app builds; at least one emulator assertion failed, with per-test reporting added for the next run.
- [x] Fix the desktop ping completion card and automatic Xray selection for incompatible Community-style shared profiles. Targeted regression and headless UI tests passed; this does not prove a live Community route on the reporter's network.
- [x] Desktop optional cores: individual downloads, selected-only shared bundle fallback, verification, progress and cancellation. Tested in 320px RTL and with local HTTP ZIP fixtures. Real release assets have not been produced.
- [ ] Android optional cores: availability, progress and cancel integrated. Additional cores still arrive together in the signed full APK, not as individual downloads; run the installer path on device.
- [x] Searchable bilingual GPS presets and narrowly scoped advertising filters. Tests passed for presets/rules; desktop picker verified at 320px in both directions. Android device UI still needs testing. In-stream YouTube ads cannot reliably be separated from video by domain rules alone.
- [ ] Re-run CodeQL and check the five historical alerts. Candidate Android alert hardening landed in development; no old alerts dismissed.
- [ ] Qualify Android 9 and below optimized build. Current application and native binding floor is API 29; a lower manifest alone is not qualified. Require signed install and actual normal/Fox connectivity before claiming support.
- [ ] Replace the fake-percent loading bar with static glass cues. Audit headers, editors, setup, Fox and server-pool loading; keep measured progress determinate. Check the narrow RTL layout and loading transition.
- [ ] Keep connected status compact: a short state, country flag/code and traffic, with a separate detail surface for the full IPv6 or IPv4 address. Validate RTL at 320 dp and larger fonts.
- [ ] Exercise Android GPS session lengths of 1, 5 (default) and 15 minutes. Stop, timeout and leaving the app must release mock providers. Desktop remains scoped to its offline test page.
