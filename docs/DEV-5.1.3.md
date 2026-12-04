# DicodePing 5.1.3 development checklist

Development only, based on the public v5.1.2 tag. No public tag, release, or Pages deployment until the maintainer explicitly requests release. The download-page preview keeps the public v5.1.2 artifact links.

- [x] Add support and Telegram header links; explain full vs optimized Android packages and back up before uninstalling. Verified in both languages, narrow and wide Chromium viewports.
- [x] CLI displays its actual development version in both help languages and documents traffic output. Built and checked the help/version entry points; packaged network fixture still needs to run.
- [x] RouterOS container adds a local status command with no account secrets or provider request; focused tests pass. Container image and physical RouterOS not yet qualified.
- [ ] Liquid Glass only with current default and localized presets. Verify migrated preferences, notification affordances, scrolling edge cues, desktop checkboxes/tabs and physical left header in LTR and RTL.
- [ ] Desktop subscription chooser search and sizing; finish/stop/restart of concurrent ping runs; diagnose Community Configs against the referenced PattN build. Do not equate synthetic fixtures with live connectivity.
- [ ] Select and cancel optional core downloads for both apps; validate verified artifacts, cancellation and retention of existing cores.
- [ ] Searchable GPS presets with unchanged platform scope; safe ad domain filters. In-stream YouTube ads cannot reliably be separated from video by domain rules alone.
- [ ] Review the five historical CodeQL alerts and re-scan; confirm fixes with current findings before closure. Candidate Android alert hardening landed in development; no old alerts dismissed.
- [ ] Investigate Android 9 and below optimized build. Current application and native binding floor is API 29; a lower manifest alone is not qualified. Require signed install and actual normal/Fox connectivity before claiming support.
