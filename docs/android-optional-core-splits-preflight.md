# Android optional-core split preflight (disabled prototype)

The modern optimized APK retains Xray, HEV, Fox, and independent sing-box so
existing profiles remain usable. This prototype treats generic Aether with its
Psiphon/lyrebird dependencies as one optional engine; it does not touch Fox or
its dedicated WARP provider. API 28 Android 9 remains separately qualified for
ARM64 essentials, and generic Aether is unavailable there. Aether is unavailable
for x86 32-bit because the pinned runtime has no such release.

A repository build can generate separate native-only same-package feature APKs;
normal AGP ABI APKs are monolithic bases, not feature splits. Build for each
reviewed ABI from pinned sources, align/sign via the official signer in the
release lane, and pin the **final signed** exact APK size and SHA-256 inside
the base app's signed catalog. Build the module before the base app embedding
the catalog. The split must contain only `libaether.so`,
`libpsiphon-tunnel-core.so`, `liblyrebird.so`, and the two Psiphon list assets,
apart from signing and Android metadata. Run `scripts/verify-optional-android-split.py`
before entering any record into the base catalog. Fixture records are never
valid production records. Complete official-pinned runtime review first.

From the side-loaded `.fdroid` build only, use a foreground Settings action;
let the user select and approve before creating an OS installer session. Stage
the APK privately from an authenticated known release URL; the prototype hashes
exactly what gets written into a `MODE_INHERIT_EXISTING` session. Do not copy
executables to or run them from writable storage. Supply an explicit,
app-owned installer result target (mutable where required for Android results),
scope results to the owned session and handle Android's confirmation explicitly.
Never report "installed" until package metadata plus verified executable
availability are re-queried. Do not use this private distribution mechanism on
Google Play; separately evaluate Play Feature Delivery.

## Integration gates (not passed by JVM or packaging fixtures)

- API 29+ direct install with a representative base for each eligible ABI and
  Samsung/modern Android behavior, verify split names and actual executable
  extraction into the package-owned `nativeLibraryDir`. Verify required legal
  notices and refresh of Psiphon assets through the existing asset installer.
- Real PackageInstaller consent and cancellation on API 29/36, wrong package,
  signer or architecture, no deletion of user config, restart and data retention.
  Include an API 28 no-offer proof and 16 KiB native verification lane.
- Reinstall/update monolithic versions with and without previously installed
  modules; define whether approved same-version modules should be reinstalled
  after updates and never reuse older modules implicitly. Confirm Xray, Fox and
  sing-box from the optimized base continue working with no module installed.
- Verify package-native helper execution and localized Settings status by runtime
  test, not only by the presence of files. Do not ship the old complete-APK
  Settings prompt as if it were per-engine delivery.

References: [PackageInstaller session contract](https://developer.android.com/reference/android/content/pm/PackageInstaller.Session),
[Android executable storage rules](https://developer.android.com/about/versions/10/behavior-changes-10),
[Play Feature Delivery](https://developer.android.com/guide/playcore/feature-delivery/on-demand).
