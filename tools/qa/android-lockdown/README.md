# Disposable Android VPN lockdown proof

This opt-in fixture tests one narrow claim: Android's own always-on VPN lockdown can block a separate test app from reaching an owned emulator-network endpoint while the exact DicodePing debug package is enrolled, but its process/tunnel is absent. It does not test the UI status card, DNS/IPv6, active-tunnel leaks, other devices, or continuous fail-closed behavior.

Do not run this on a phone, personal emulator, work profile, signed production build, or AVD with data. Use a newly wiped, isolated API 35+ Android Studio Emulator (exactly one emulator attached, primary user only, no accounts, admin owners, VPN policy, or fixture/VPN installations). Keep it isolated from services you do not own. This is intentionally outside ordinary CI. The script refuses to change device ownership without an explicit confirmation, exact emulator ID/name, a matching debug package and digest, and the empty-device checks.

Install JDK 17+, Python 3.11+, Android platform 35, build-tools 35.0.0, adb and an API 35+ emulator image. Build the matching F-Droid debug artifact for the commit being qualified. Pass its exact SHA-256 from the verified build.

```sh
python3 tools/qa/android-lockdown/run_owned_lockdown.py \
  --i-confirm-disposable-empty-avd \
  --serial emulator-5554 --avd DicodeLockdownFresh \
  --sdk "$ANDROID_SDK_ROOT" --debug-apk /path/to/fdroid-debug.apk \
  --sha256 <verified-lowercase-sha256>
```

The test-only DPC/Instrumentation APK is built and disposable-signed in a host temporary directory; it is not included in the product. Enrollment uses public [DevicePolicyManager](https://developer.android.com/reference/android/app/admin/DevicePolicyManager#setAlwaysOnVpnPackage(android.content.ComponentName,java.lang.String,boolean,java.util.Set)) APIs with the installed DicodePing debug package and an empty bypass list, under a disposable device owner. The distinct test UID uses only an ordinary TCP socket to `10.0.2.2`, Android Emulator's [alias for its own host loopback](https://developer.android.com/studio/run/emulator-networking-address); the host listens on `127.0.0.1` at a single ephemeral port. Guest loopback is not evidence that Android blocks non-VPN routes. No shell-UID probes, DNS, HTTP services, external addresses, proxy bypasses or firewall changes are used by the fixture.

1. With no VPN transport or policy, prove exact nonce round-trip from the fixture UID and exactly one host accept.
2. Enroll the debug VPN under Android lockdown, stop the test app's VPN process, and require it stays absent around the negative leg. Check the exact policy/getters, empty bypass list and absent VPN transport before and after the probed attempts. Require zero additional host accepts and no connected client socket.
3. Clear the fixture policy and prove the same nonce round-trip and exactly one additional accept at the same endpoint.
4. Verify policy clearing, removal of the fixture device owner, and removal of both APK installations. No unrelated policy is cleared. If teardown is inconclusive, stop using that disposable emulator and discard it.

A missing setting, VPN process respawn, connected socket, altered owner, missing baseline/restored response, or teardown failure rejects the result. A skipped or unrun fixture is not a pass. A further independently owned data-path test is needed for IPv6/leak or active/reconnect claims.
