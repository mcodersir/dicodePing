# Unreleased upstream review: PattNG P86 and PattN P52

Reviewed exact tag ranges: PattNG 2.4.6-P83 to 2.4.9-P86 (7698fc97df33b90e891aa19c5bbc993fd6bf35b2); PattN 8.0.5-P49 to 8.0.6-P52 (d2dd9b8c1ba541052a1e118248a5a1e8c8e7161f). This is a selective port, not wholesale replacement of DicodePing or a claim of full upstream parity.

## Implemented
- Desktop: certificate chain trust intersection, host aliases, config-file containment, absent Wintun cleanup, single-address TUN exclusions, nested/inverted sing-box rules, DNS defaults, naive TLS fragment exclusion, profile sort/route move bounds, group enum, PAC loopback/concurrent/timeouts, Xray native settings.multiplex and unconditional freedom firewall block. User custom configurations and existing UI settings remain intact.
- Android: scoped routing does not leak to global DNS/LAN; unresolved app UID rules skipped; balancer policies normalized, import ownership preserved, stale XHTTP extra cleared, malformed URLs rejected, Psiphon editor creates storage; Fox screen now reflects daemon-owned active account/profile even after navigation. Generated Xray native Mux and unconditional firewall blocks preserve existing semantics without rewriting raw custom profiles.
- Legacy: independent Framework 4.8 x86/x64 builds with official sing-box 1.14.11 Windows 7 assets and own Fox helper built from exact Go 1.27.3 source plus pinned Windows compatibility patches. Direct Mozilla login/OTP, DPAPI state, local bridge; no embedded browser WebChannel, WARP or TUN. Tested on Windows 11 host, real Win7/device/provider tests delegated to users.

## Scope retained
Unshipped upstream WebAPI/WPF UI changes are not applicable. Full new per-profile Mux editor/database migration and arbitrary SNI/default fingerprint changes are not blindly copied; generated configs map existing user settings safely. Further Linux TUN and Aether compatibility changes are being assessed separately. No production traffic, no release, no push.

## Verification so far
Desktop integrated tests 87 passed, including generated native Xray config tests; isolated desktop upstream port tests 146 passed. Android port+Fox tests 103 passed in real FdroidDebug compile using the official 26.12.25 AAR test fixture (the release still needs source-built patched AAR). Fox Go full suite passed. Verified local Legacy packages both sing-box and Fox helper versions + native x86/x64 app UI and loopback tests. Native patched Xray x64/x86 accepted three existing Serverless profiles using verified latest routing files. No tests ran on actual Win7 or a Mozilla account.
