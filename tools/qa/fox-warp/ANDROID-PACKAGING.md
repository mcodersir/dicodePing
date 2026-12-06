# Android owned-provider packaging contract

This is dormant build verification, not a feature switch. The production Android app, its Gradle sources, and the existing Fox path are not wired to these staging files. The isolated provider binary qualification covered ARM64 Android API 28. No other ABI is accepted.

From the project root, choose the expected digest independently from the reviewed upstream pin, patched source and toolchain build record. Never derive the expected digest from an arbitrary input file or download manifest. Build the final, signed-app candidate executable before recording its digest (including final strip state). Use the exact input basename `dicode-fox-owned-provider`; do not rename a prebuilt generic Aether binary into this role.

```sh
PYTHONPATH=scripts python tools/qa/fox-warp/stage_android_owned_provider.py stage \
  /trusted/build/dicode-fox-owned-provider "$NDK_LLVM_ROOT" /isolated/new-stage \
  --abi arm64-v8a --sha256 "$REVIEWED_PROVIDER_SHA256"
```

Staging reuses the native API/ELF verifier for API note, PIE, load alignment, dynamic dependencies, and strong imports. Success yields exactly the following rooted under the new directory:

- `jniLibs/arm64-v8a/libdicode_fox_owned_entry.so`, byte-for-byte identical to the reviewed executable.
- `assets/dicode/fox-owned-entry/allowlist-v1.json`, with exactly one ABI, API, basename and SHA-256. It has no provider settings, identity, network addresses or credentials.

A future, explicit qualified variant must opt in to both generated roots together and only for the supported ABI. Other APKs must have neither file. Prevent AGP from stripping or rewriting this exact entry (`packaging.jniLibs.keepDebugSymbols += "**/libdicode_fox_owned_entry.so"`); preserve the extractor behavior needed for the signed APK's `nativeLibraryDir`. Reject duplicates rather than choosing an arbitrary library. Keep the executable outside shared caches and downloaded optional cores; never populate this directory from runtime downloads, app/user files, or a provider response.

On the final APK, independently check the expected APK signer and then run the packaging audit against the **same reviewed pin**:

```sh
PYTHONPATH=scripts python tools/qa/fox-warp/stage_android_owned_provider.py verify-apk \
  /isolated/candidate.apk --abi arm64-v8a --sha256 "$REVIEWED_PROVIDER_SHA256"
```

At runtime a future caller must derive the actual process ABI, load the one strict matching record only from the APK's read-only assets, and pass the decoded 32 bytes into the already guarded process launcher. Do not copy the allowlist to mutable storage or let preferences override it. The launcher must still check its canonical installed executable against the expected digest before starting it. Missing, mismatched, duplicate or unqualified entries leave WARP unavailable without changing stock Fox. Signing and a passing ZIP check do not prove Android process launch, socket ownership/protection, enrollment, or real VPN routing.

The dedicated enrolled identity belongs in the Android no-backup directory under `fox-warp-entry/masque.toml`, not in shared Aether profiles or ordinary backed-up application files. The dormant launcher requires a pre-enrolled identity; provisioning must validate HTTPS independently of MASQUE gateway TLS.
