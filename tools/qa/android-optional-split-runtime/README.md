# Offline split consent fixture

Use a fresh, unlocked English-language x86_64 Android emulator (API 28, 29 or
36), standard Android SDK platform/build tools, recent adb, JDK 21, Linux x86_64
C toolchain and Python. No production APK, release credentials, external
requests, or published artifacts are used.

    bash tools/qa/android-optional-split-runtime.sh build-only
    ANDROID_SERIAL=emulator-5554 bash tools/qa/android-optional-split-runtime.sh consent

`build-only` compiles the Java probe, assembles independent same-package base
and split APKs with disposable certs, and verifies metadata, signer and 16 KiB
package alignment. `consent` installs the synthetic base and enables only its
fixture-specific unknown-app AppOp. A foreground Activity then stages its
same-signer split from a signed local asset into a real
`MODE_INHERIT_EXISTING` PackageInstaller session. The scoped receiver must
observe Android's `STATUS_PENDING_USER_ACTION`; there must be no installed
split before acceptance. The QA script first selects Cancel in Android's
system-owned installer (no split, settings retained). On a second attempt it
selects Install/Update and checks that the package manager installed the split,
the package-owned native executable returns the expected probe result, and the
base's sample config is unchanged after restart. The exact window must belong
to the resolved system installer and have the expected labeled action. Test
device side changes are removed with the randomly named fixture package.

Allow roughly 2–5 minutes per API after emulator boot. The default `run` mode
still exercises shell-managed upgrade/restart/split removal and wrong-signer
rejection separately. `consent` uses temporary adb UI automation only to press
the visible system button, not to install the feature. This is proof for a
synthetic Android platform/app-consent mechanism, not the production APK,
official release signer, Aether, or network download.
