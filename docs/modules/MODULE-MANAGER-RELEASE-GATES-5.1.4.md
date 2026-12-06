# Module Manager and Smart Engine: 5.1.4 acceptance gates

This is an engineering checklist, not release notes. Do not mark unfinished,
unqualified or field-only checks as passed. The previous 42-file package proof
does not qualify changes to the module manager or executable packages.

## Shared contract and platform adapters

- [x] Deterministic Desktop and Android metadata projections from one validated
  catalog. The catalog does not enable any capability by itself.
- [ ] Both apps use the same IDs, versions, categories, validation and
  compatibility semantics. Show why a path is unavailable. A missing adapter,
  permission, supported core, route ownership or runtime prerequisite cannot
  be treated as support.
- [ ] Demonstrate atomic/reversible settings edits, dependency and conflict
  decisions, stale generation and revision rejection, and no edits to
  imported JSON. Independently qualify measurement and location capabilities.
- [ ] For each of the initially code-backed modules, report desired versus
  effective state, exact qualifying runtime path, missing permissions,
  activation/deactivation, reconnect requirement, health and bounded outcomes.
  No background work before activation. One module's error must not terminate
  a connection or the process.
- [ ] Validate Desktop platform-specific network ownership and Android's
  VPN/Always-on/lockdown constraints in applicable test environments.
  Never describe best-effort tunneling as confirmed kill switch or leak
  protection. Unknown/unqualified combinations should fail closed.

## Smart Engine

- [ ] Desktop and Android make an explicit, reversible choice between
  Performance, Balanced, Security, Stability, and Custom. Do not use blanket
  security/performance promises. Verify all real changes with a supported route.
- [ ] Android Apply consumes an actual application-owned route context. Reject
  stale proposals and show a useful reason for exclusions. A successful change
  is consumed by the correct next connection, never by a changed profile,
  incompatible core, custom JSON, proxy chain or other unqualified path.
- [ ] Keep manual settings independent and reversible. Do not silently reconnect
  or alter active configuration while merely previewing or saving. Any
  autonomous policy remains off by default and requires qualified safe
  recovery and separately tested limits.
- [ ] Exercise scoped state after edit/cancel/undo/restart. Verify real settings
  in generated configs and UI in the languages that ship, not only the
  preview output or a settings storage unit test.

## Resource, privacy, and cleanup tests

- [ ] Bounded module resources: at most two health workers and eight pending,
  generation deduplication, real deadline/cancellation, minimum per-kind
  interval, bounded history (100), and stale in-flight outcomes discarded.
- [ ] Use only controlled fixtures for availability/compatibility evidence.
  Do not add a new default destination, telemetry, disclosure of identifiers,
  config data, tokens, browsing history, SSIDs, or network addresses.
- [ ] Test policy corruption, duplicate requests, queue saturation, exceptions,
  stale startup/cancellation and state cleanup. Compare startup/runtime costs
  against the baseline. Use native verification for OS-specific claims.

## Narrow checks already verified in development

Use this evidence to triage what's left, not to skip the release rerun. Each
check refers to the linked development source and its test environment, not the
final signed executable or any user network.

- [x] Desktop Modules: review/save/restore exactly four app-owned switches;
  read-only structure check uses the explicitly selected core. Tested by
  [Desktop Verify](https://github.com/mcodersir/dicodePing/actions/runs/47589753571).
- [x] Android Modules: emulator exercised checkpoint save/review/restore
  without restart, explicit paste and core choice without displaying pasted
  content, and private report through the system share chooser. Tested by
  [Android development CI](https://github.com/mcodersir/dicodePing/actions/runs/47589753655).
- [x] Development history on `c897ffb5`: the desktop UI and Android 16
  runtime-status checks passed. It reflects existing opted-in checks only.
  [Desktop CI](https://github.com/mcodersir/dicodePing/actions/runs/47590880074),
  [Android CI](https://github.com/mcodersir/dicodePing/actions/runs/47590880091).
- [x] Development managed filter exceptions on `41f4e40e`: Desktop Verify
  and Android 16 emulator review/save/stale/clear passed. The exceptions
  remove only app-owned family matchers, never force a route. The Android
  test exercised the real screen and verified no automatic reconnect.
  [Desktop CI](https://github.com/mcodersir/dicodePing/actions/runs/47591549925),
  [Android CI](https://github.com/mcodersir/dicodePing/actions/runs/47591549900).
- [x] Development Smart Engine Apply/Cancel/Undo reached the supported
  app-owned route on both apps. The Android emulator proved the eligible
  generated Xray route consumed the setting on the next compatible connection.
  This is not qualification for imported JSON, proxy chains, or all presets and
  cores. [Desktop CI](https://github.com/mcodersir/dicodePing/actions/runs/47586774039),
  [Android CI](https://github.com/mcodersir/dicodePing/actions/runs/47586774021).
- [x] Reopened module status and stop cleanup were exercised by real Android
  daemon instrumentation on `2b95ac57`. The same CI run verified a test-signed
  5.1.2 upgrade with preserved data, not official signing.
  [Android CI](https://github.com/mcodersir/dicodePing/actions/runs/47594751140).
- [x] Desktop Persian and English module review rejects a stale profile
  selection after an A → B → A switch. The setting does not start a core.
  [Desktop CI](https://github.com/mcodersir/dicodePing/actions/runs/47596339223).
- [x] On Desktop, the tracking card distinguishes a saved preference from the
  rule in the startup configuration of an eligible, app-owned Xray session.
  It reports the last refresh, not measured traffic blocking. The generation,
  owner and UI fixtures passed on
  [Desktop Verify for `71153a2`](https://github.com/mcodersir/dicodePing/actions/runs/47618409783).
- [x] Android module rows discarded stale active status during reconnect and on
  start failure. Re-entry and data-preserving test-signer upgrade, onboarding
  Skip, and both foreground GPS tests passed in the
  [`efe2875` emulator and receipt stages](https://github.com/mcodersir/dicodePing/actions/runs/47620098085).
  The full Android job still failed Lint. GPS readings are synthetic.
- [x] On Android, the running daemon reported the included Ads rule and an
  omitted Tracking rule when all tracker families were excepted. The named
  emulator test on [`5714ae2`](https://github.com/mcodersir/dicodePing/actions/runs/47623043192)
  also verified stop clears the status. This measures rule inclusion, not
  observed traffic blocking or full module compatibility. Lint remained open.
- [x] The isolated Android 9 x86_64 emulator exercised the owned Xray HTTP
  fixture, two successive VLESS VPN sessions and the API 28 ownership fallback.
  The ARM64 debug job verified only package contents and native binary format.
  [API 28 development proof](https://github.com/mcodersir/dicodePing/actions/runs/47607951777).
- [x] The desktop Glass language dropdown was opened at 320px in the
  [`748ba6d` headless UI run](https://github.com/mcodersir/dicodePing/actions/runs/47620362878),
  including live light/dark repaint and Escape closing the nested dropdown.
  The Windows process-start check does not verify native popup rendering.
- [x] Desktop named-proxy recovery now snapshots WinINet LAN and RAS dial-up
  options before mutation and rolls applied connections back in reverse order
  if ownership is lost or an OS write fails after mutation begins (`ProxySettingWindows.TrySetProxyWithRollback`
  + `SysProxyHandler`). Verified by both reverse-order seam tests and live
  Windows WinINet readback in `DesktopRecoveryProxyOwnershipTests`.
- [ ] The controlled WARP and Community Configs scenarios are not mobile
  network or ISP field results. Live carrier/ISP field behavior is post-release
  validation only and must not be claimed as pre-passed.

## Remaining feature qualification

The catalog still includes unqualified entries. Existing building blocks are
not proof that their corresponding requested modules work. For each requested
feature, either supply a real adapter and test evidence for supported paths,
or record an explicit product scope decision. Never promote entries solely
to make a capability count or release checkbox pass. In particular:

- Privacy/security: native kill switch, DNS/IPv6 leak protection and lab,
  secure DNS, checked threat/filter lists and statistics, app firewall, Wi-Fi.
- Performance and stability: adaptive quality, transport/MTU/IP management,
  battery, handover, reconnect/backoff, failover and load balancing.
- Routing: regional/banking/ISP behavior, qualified core selection and quality
  diagnosis, split and per-app routing/statistics, usage limits, sharing,
  scheduling and local network access.
- Recovery/observability: validated configuration, core health, meaningful
  connection memory, last-known-good state, recovery, diagnostics, history,
  lab and application UX. Do not infer these from the optional route check.

## Release

- [ ] Integrate, review, and freeze the tested source; verify warnings/errors,
  Android install/upgrade/signer, native Desktop/CLI and Android TV/9
  qualifications for this exact source. Stage the complete stable inventory;
  no public partial release and no deployment of the previous candidate.
- [ ] Check signed outputs and the final manifest independently, publish the
  stable tag to the exact qualified source, verify assets, then deploy the
  pinned download site and smoke-test its links.
