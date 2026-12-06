#!/usr/bin/env python3
"""Build a detached, disposable Android WARP comparison. Never installs or uploads."""
import argparse
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import re
import shutil
import stat
import subprocess
import sys
import tempfile
import zipfile

sys.dont_write_bytecode = True
HERE = Path(__file__).resolve().parent
REPO = HERE.parents[2]
SPEC = importlib.util.spec_from_file_location("warp_shape", HERE / "verify-android-release-shape-514.py")
shape = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(shape)
CERT_SPEC = importlib.util.spec_from_file_location(
    "dicode_disposable_apk_cert", REPO / "scripts/verify-android9-disposable-proof.py",
)
cert_check = importlib.util.module_from_spec(CERT_SPEC)
CERT_SPEC.loader.exec_module(cert_check)
OFFICIAL = "0a483317ee0bd0e2aea48d2be72c30f206d3cceb3f178ea18ca22a17d6cdfcc0"
INPUT_SCOPE = "disposable-no-publication-input"
WORKFLOW = "DicodePing 5.1.4 detached Android owned WARP release-shape proof"


def scope(source_sha):
    expected = {
        "RUNNER_ENVIRONMENT": "github-hosted",
        "GITHUB_REPOSITORY": "mcodersir/dicodePing",
        "GITHUB_REF": "refs/heads/codex/dev-5.1.4",
        "GITHUB_WORKFLOW": WORKFLOW,
        "GITHUB_SHA": source_sha,
    }
    if any(os.environ.get(key) != value for key, value in expected.items()):
        raise ValueError("detached development QA workflow and exact source required")
    if any(key.startswith("DICODE_KEY") for key in os.environ):
        raise ValueError("release signing inputs are forbidden")
    if not os.environ.get("RUNNER_TEMP"):
        raise ValueError("private runner temp was not supplied")
    runner_temp = Path(os.environ["RUNNER_TEMP"])
    if runner_temp.resolve(strict=True) != runner_temp or not runner_temp.is_dir():
        raise ValueError("expected canonical private runner temp")
    event = os.environ.get("GITHUB_EVENT_NAME")
    exported = os.environ.get("ANDROID514_REVIEWED_EXPORT")
    if event == "push" and exported is None:
        return runner_temp, None
    if (event != "workflow_dispatch" or not exported
            or os.environ.get("ANDROID514_REVIEWED_SOURCE") != source_sha
            or not shape.SHA256.fullmatch(os.environ.get("ANDROID514_REVIEWED_RECIPIENT", ""))):
        raise ValueError("reviewed manual export pins or ordinary push proof required")
    export = Path(exported)
    if (export.resolve(strict=True) != export or export.parent != runner_temp
            or not export.name.startswith("warp-shape-job.") or not export.is_dir()
            or export.stat().st_mode & 0o077
            or (export / "android-5.1.4-unsigned.cms").exists()):
        raise ValueError("sealed handoff needs a new file under the private build directory")
    return runner_temp, export


def run(*command, **kwargs):
    return subprocess.run(list(command), check=True, **kwargs)


def output(*command, **kwargs):
    return run(*command, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, **kwargs).stdout


def load_inputs(args):
    contents = shape.regular(args.input_receipt, 64 * 1024).read_bytes()
    if not shape.SHA256.fullmatch(args.input_receipt_pin) or hashlib.sha256(contents).hexdigest() != args.input_receipt_pin:
        raise ValueError("base receipt does not match the reviewed pin")
    def unique(pairs):
        result = {}
        for name, value in pairs:
            if name in result:
                raise ValueError(f"duplicate base receipt key: {name}")
            result[name] = value
        return result
    inputs = json.loads(contents, object_pairs_hook=unique)
    if type(inputs) is not dict or set(inputs) != {
        "scope", "source_sha", "ordinary", "legacy", "ordinary_cert", "legacy_cert", "license_sha256",
    } or (inputs["scope"], inputs["source_sha"]) != (INPUT_SCOPE, args.source_sha):
        raise ValueError("wrong base receipt scope or source SHA")
    if type(inputs["ordinary"]) is not dict or set(inputs["ordinary"]) != shape.MAIN:
        raise ValueError("base receipt must cover the exact eight main APKs")
    for value in [inputs["legacy"], inputs["ordinary_cert"], inputs["legacy_cert"], inputs["license_sha256"],
                  *inputs["ordinary"].values()]:
        if type(value) is not str or not shape.SHA256.fullmatch(value):
            raise ValueError("noncanonical base receipt digest")
    if OFFICIAL in {inputs["ordinary_cert"], inputs["legacy_cert"]}:
        raise ValueError("official signing identity is not a disposable QA input")
    return inputs


def apk_signature(path, signer, *, expected):
    try:
        report = output(signer, "verify", "--min-sdk-version", "21", "--verbose", "--print-certs-pem", path)
        cert_check.verify_certs(report, expected)
        for version in (1, 2, 3):
            prefix = f"Verified using v{version} scheme"
            rows = [line for line in report.splitlines() if line.startswith(prefix)]
            if len(rows) != 1 or not re.fullmatch(rf"{prefix} \([^()\r\n]+\): true", rows[0]):
                raise ValueError("Missing or ambiguous verified signature scheme")
    except (ValueError, subprocess.SubprocessError):
        raise ValueError(f"{path.name}: expected one disposable V1/V2/V3 signature") from None

def validate_raw_badging(report, *, arm64_only):
    lines = [line.strip() for line in report.splitlines()]
    def rows(*fields):
        return [line.partition(":")[2].strip() for line in lines if line.partition(":")[0] in fields]
    package = rows("package")
    fields = re.findall(r"([A-Za-z][A-Za-z0-9_]*)='([^']*)'", package[0]) if len(package) == 1 else []
    identity = dict(fields)
    if (len(fields) != len(identity) or "split" in identity
        or {key: identity.get(key) for key in ("name", "versionCode", "versionName")} != {
            "name": "ir.dicode.ping.fdroid", "versionCode": "55100400", "versionName": "5.1.4",
        }
        or any(re.search(r"^(?:application-debuggable(?:[: ]|$)|<?uses-split(?:[: >]|$))", line) for line in lines)):
        raise ValueError("unexpected identity, split or debuggable APK")
    # Build Tools 37 reports minSdkVersion instead of sdkVersion. Require a
    # single declaration and keep the exact min and target API requirements.
    if rows("sdkVersion", "minSdkVersion") != ["'29'"] or rows("targetSdkVersion") != ["'36'"]:
        raise ValueError("unexpected minimum or target SDK")
    native = rows("native-code")
    abis = re.findall(r"'([^']+)'", native[0]) if len(native) == 1 else []
    expected = {"arm64-v8a"} if arm64_only else {"arm64-v8a", "armeabi-v7a", "x86_64", "x86"}
    if set(abis) != expected or len(abis) != len(expected):
        raise ValueError("unexpected, missing or duplicate ABI")


def raw_badging(tools, path, *, arm64_only):
    report = output(tools / "aapt2", "dump", "badging", path)
    try:
        validate_raw_badging(report, arm64_only=arm64_only)
    except ValueError as exc:
        raise ValueError(f"{path.name}: {exc}") from exc


def has_signing_block(archive):
    # All Android v2/v3 signing blocks end immediately before the ZIP central
    # directory with this marker. V1 entries are rejected separately.
    if archive.start_dir < 16:
        return False
    archive.fp.seek(archive.start_dir - 16)
    return archive.fp.read(16) == b"APK Sig Block 42"


def canonical_zip(raw, unsigned, *, verified_disposable=False):
    # Repack only the two allowed candidates. The production canonicalizer cannot
    # accept WARP under its normal 5.1.4 main-package policy and is not modified.
    with zipfile.ZipFile(raw) as before, zipfile.ZipFile(unsigned, "w", allowZip64=False) as after:
        members = shape.zip_index(before)
        signatures = {name for name in members if shape.V1.fullmatch(name)}
        if signatures and not verified_disposable:
            raise ValueError("raw APK has unexpected signing records")
        if verified_disposable:
            if not signatures or not has_signing_block(before):
                raise ValueError("qualified disposable APK lost its signature material")
            members = {name: entry for name, entry in members.items() if name not in signatures}
        for name in sorted(members, key=lambda n: (0 if n == "AndroidManifest.xml" else 1 if n == "resources.arsc" else 2, n)):
            info = zipfile.ZipInfo(name, (1980, 1, 1, 0, 0, 0))
            info.create_system, info.external_attr = 0, 0x20
            info.compress_type = zipfile.ZIP_STORED if name in {"AndroidManifest.xml", "resources.arsc"} else members[name].compress_type
            with before.open(members[name]) as old, after.open(info, "w") as new:
                shutil.copyfileobj(old, new, 1024 * 1024)


def check_no_provider(path):
    with zipfile.ZipFile(path) as apk:
        if any(shape.marker(name) for name in shape.zip_index(apk)):
            raise ValueError(f"{path.name}: owned provider escaped into an ordinary APK")


def clean_build_tree(work, source_sha, prepared):
    if output("git", "-C", REPO, "rev-parse", "HEAD^{commit}").strip() != source_sha:
        raise ValueError("source checkout is not the reviewed SHA")
    run("git", "--no-optional-locks", "-C", REPO, "diff", "--quiet", "HEAD", "--")
    work.mkdir()
    with tempfile.TemporaryFile() as tar:
        run("git", "-C", REPO, "archive", "--format=tar", source_sha, stdout=tar)
        tar.seek(0)
        run("tar", "-xf", "-", "-C", work, stdin=tar)
    # Copy only the same warmed Android build inputs used for the independently
    # verified ordinary job. Final comparison rejects any base payload change.
    for rel in (
        "apps/android/app/libs",
        "apps/android/app/src/main/assets/fox",
        "apps/android/app/src/main/assets/singbox",
        "apps/android/app/src/main/assets/geoip.dat",
        "apps/android/app/src/main/assets/geosite.dat",
        "apps/android/app/src/main/assets/geoip-only-cn-private.dat",
    ):
        source, target = prepared / rel, work / rel
        if source.resolve(strict=True) != source:
            raise ValueError(f"unsafe warmed Android input path: {rel}")
        if source.is_dir() and not rel.endswith(".dat"):
            if any(p.is_symlink() or not (p.is_file() or p.is_dir()) for p in source.rglob("*")):
                raise ValueError(f"unsafe warmed Android input tree: {rel}")
            shutil.copytree(source, target, dirs_exist_ok=True)
        elif source.is_file() and rel.endswith(".dat"):
            shutil.copyfile(source, target)
        else:
            raise ValueError(f"wrong warmed Android input type: {rel}")


def test_signer_handoff(root, shaped, legacy, inputs, source_sha, tools, stage, export=None):
    """Prove format compatibility inside this disposable run; do not export."""
    spec = importlib.util.spec_from_file_location("stable_signer", REPO / "scripts/sign-android-stable-514.py")
    signer = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(signer)
    unsigned = root / "unsigned-handoff"
    unsigned.mkdir()
    sources = {**{name: shaped / name for name in shape.MAIN}, shape.LEGACY: legacy}
    warp = {
        shape.NATIVE_ENTRY: shape.file_hash(stage / shape.STAGED_LIBRARY),
        "assets/" + shape.ASSET: shape.file_hash(stage / ("assets/" + shape.ASSET)),
        shape.LICENSE: inputs["license_sha256"],
    }
    for name in sorted(sources):
        before, after = sources[name], unsigned / name
        edition = signer.NAMES[name]
        expected_payload = signer.payload(before, edition, warp, unsigned=False)
        canonical_zip(before, after, verified_disposable=True)
        if signer.payload(after, edition, warp, unsigned=True) != expected_payload:
            raise ValueError("pre-sign normalization changed a reviewed APK payload")
    receipt = root / "unsigned-handoff.json"
    receipt.write_text(json.dumps({
        "version": "5.1.4", "source_sha": source_sha, "scope": "reviewed-unsigned-android",
        "apks": {name: shape.file_hash(unsigned / name) for name in sorted(sources)},
        "warp": warp,
    }, sort_keys=True), encoding="utf-8")
    # Disposable recipient only. The production signer will receive the sealed
    # bytes and a separately reviewed receipt pin, never a public plaintext APK.
    recipient = root / "transport-test-cert.pem"
    identity = root / "transport-test-key.pem"
    sealed = root / "unsigned-handoff.cms"
    opened = root / "unsealed-handoff"
    run("openssl", "req", "-x509", "-nodes", "-newkey", "rsa:3072", "-days", "1",
        "-subj", "/CN=DicodePing disposable Android handoff proof", "-out", recipient, "-keyout", identity,
        stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    der = subprocess.run(["openssl", "x509", "-in", recipient, "-outform", "DER"],
                         check=True, capture_output=True).stdout
    seal_tool = REPO / "scripts/seal-android-signing-handoff-514.py"
    transport = ("--recipient", recipient, "--recipient-sha256", hashlib.sha256(der).hexdigest(),
                 "--receipt-sha256", shape.file_hash(receipt), "--source-sha", source_sha)
    run(sys.executable, "-B", seal_tool, "seal", *transport, "--inputs", unsigned,
        "--receipt", receipt, "--output", sealed)
    run(sys.executable, "-B", seal_tool, "unseal", *transport, "--sealed", sealed,
        "--identity-file", identity, "--output", opened)
    identity.unlink()
    run(sys.executable, "-B", REPO / "scripts/sign-android-stable-514.py",
        "--inputs", opened / "apks", "--receipt", opened / "receipt.json", "--sdk", tools,
        "--source-sha", source_sha, "--receipt-sha256", shape.file_hash(receipt),
        "--output", root / "never-created", "--check-only")
    if (root / "never-created").exists():
        raise ValueError("check-only signer unexpectedly created signed output")
    print("PASS private disposable Android handoff: nine unsigned APKs, no official signing.")
    if export is not None:
        pin = shape.file_hash(receipt)
        run(sys.executable, "-B", seal_tool, "seal", "--recipient", export / "recipient.pem",
            "--recipient-sha256", os.environ["ANDROID514_REVIEWED_RECIPIENT"],
            "--inputs", opened / "apks", "--receipt", opened / "receipt.json",
            "--receipt-sha256", pin, "--source-sha", source_sha,
            "--output", export / "android-5.1.4-unsigned.cms")
        print(f"REVIEW_SEPARATELY Android 5.1.4 unsigned receipt SHA-256: {pin}")


def qualify(args, root, export=None):
    tools = Path(os.environ["ANDROID_HOME"]).resolve() / "build-tools/37.0.0"
    signer = tools / "apksigner"
    if not shape.SHA1.fullmatch(args.source_sha) or not shape.SHA256.fullmatch(args.provider_pin):
        raise ValueError("invalid pinned source/provider scope")
    inputs = load_inputs(args)
    ordinary = shape.directory(args.ordinary)
    stage = args.stage.resolve(strict=True)
    license_data = shape.regular(stage / shape.LICENSE, 1024 * 1024).read_bytes()
    if hashlib.sha256(license_data).hexdigest() != inputs["license_sha256"]:
        raise ValueError("provider licence differs from the independently pinned base receipt")
    shape.validate_payload(shape.regular(stage / shape.STAGED_LIBRARY, shape.MAX_PROVIDER_SIZE).read_bytes(), args.provider_pin)
    if shape.regular(stage / ("assets/" + shape.ASSET), 1024).read_bytes() != shape.manifest_bytes(args.provider_pin):
        raise ValueError("provider stage allowlist changed")
    for name in sorted(shape.MAIN):
        apk = ordinary / name
        if shape.file_hash(apk) != inputs["ordinary"][name]:
            raise ValueError(f"{name}: ordinary canonical input changed")
        apk_signature(apk, signer, expected=inputs["ordinary_cert"])
        check_no_provider(apk)
    if args.legacy.name != shape.LEGACY or shape.file_hash(args.legacy) != inputs["legacy"]:
        raise ValueError("legacy canonical input differs from reviewed receipt")
    apk_signature(args.legacy, signer, expected=inputs["legacy_cert"])
    check_no_provider(args.legacy)

    work = root / "exact-source"
    expected_prepared = args.input_receipt.parent / "ordinary-source"
    if expected_prepared.resolve(strict=True) != expected_prepared or not expected_prepared.is_dir():
        raise ValueError("invalid prepared ordinary build source")
    clean_build_tree(work, args.source_sha, expected_prepared)
    android = work / "apps/android"
    run("bash", "./gradlew", ":app:assembleFdroidRelease", "--no-daemon", "--no-build-cache",
        "--no-configuration-cache", "--console=plain", "-PdicodeVersion=5.1.4",
        f"-PdicodeOwnedWarpShape514Stage={stage}", f"-PdicodeOwnedWarpShape514Sha256={args.provider_pin}", cwd=android)
    raw_dir = android / "app/build/outputs/apk/fdroid/release"
    staged_raw = list(raw_dir.rglob("*.apk"))
    paths = {path.name: path for path in staged_raw}
    eligible_names = {shape.BASE + abi + ".apk": f"qa-warp-shape-unsigned-5.1.4-{abi}.apk"
                      for abi in ("arm64-v8a", "universal")}
    discard_names = {f"qa-warp-shape-discard-5.1.4-{abi}.apk"
                     for abi in ("armeabi-v7a", "x86", "x86_64")}
    if len(staged_raw) != 5 or set(paths) != set(eligible_names.values()) | discard_names:
        raise ValueError("raw output did not contain exactly the marked default ABI matrix")
    eligible = {name: paths[raw] for name, raw in eligible_names.items()}
    expect_discard = {paths[name] for name in discard_names}
    # Validate both eligible raw inputs before making any disposable signing key.
    for name, raw in eligible.items():
        shape.regular(raw, 512 * 1024 * 1024)
        raw_badging(tools, raw, arm64_only=name.endswith("-arm64-v8a.apk"))
        # Unsigned must be demonstrated by the pinned Android verifier, not just
        # how the temporary output was named by Gradle.
        test = subprocess.run([signer, "verify", raw], stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
        if test.returncode != 1:
            raise ValueError(f"{name}: Android verifier did not reject raw signature")
        with zipfile.ZipFile(ordinary / name) as base, zipfile.ZipFile(raw) as candidate:
            if has_signing_block(candidate) or any(shape.V1.fullmatch(entry) for entry in shape.zip_index(candidate)):
                raise ValueError(f"{name}: raw candidate contains signing records")
            shape.compare(base, candidate, expected=True, provider_pin=args.provider_pin, license_data=license_data)

    # Raw non-ARM64 files may carry a common Gradle asset. Never stage, copy, or
    # sign them. Exit cleanup also removes them if a closed guard rejects.
    for raw in expect_discard:
        raw.unlink()
    shaped = root / "shaped"
    shaped.mkdir()
    signing_env = {**os.environ, "FOX_QA_EPHEMERAL_PASSWORD": os.urandom(18).hex()}
    key = root / "one-use.p12"
    run("keytool", "-genkeypair", "-storetype", "PKCS12", "-keyalg", "RSA", "-keysize", "2048",
        "-validity", "1", "-dname", "CN=Disposable Android WARP QA", "-alias", "proof",
        "-keystore", key, "-storepass:env", "FOX_QA_EPHEMERAL_PASSWORD", env=signing_env)
    der = run("keytool", "-exportcert", "-alias", "proof", "-keystore", key, "-storepass:env",
              "FOX_QA_EPHEMERAL_PASSWORD", env=signing_env, stdout=subprocess.PIPE).stdout
    cert = hashlib.sha256(der).hexdigest()
    if cert in {OFFICIAL, inputs["ordinary_cert"], inputs["legacy_cert"]}:
        raise ValueError("new comparison identity must be distinct and non-official")
    for name in sorted(shape.MAIN):
        final = shaped / name
        if name not in eligible:
            shutil.copyfile(ordinary / name, final)
            if shape.file_hash(final) != inputs["ordinary"][name]:
                raise ValueError(f"{name}: excluded copy was not byte-identical")
            continue
        raw = eligible[name]
        unsigned, aligned = root / "unsigned.apk", root / "aligned.apk"
        canonical_zip(raw, unsigned)
        run(tools / "zipalign", "-f", "-P", "16", "4", unsigned, aligned)
        run(signer, "sign", "--ks", key, "--ks-pass", "env:FOX_QA_EPHEMERAL_PASSWORD",
            "--ks-key-alias", "proof", "--v1-signing-enabled", "true", "--v2-signing-enabled", "true",
            "--v3-signing-enabled", "true", "--v4-signing-enabled", "false", "--out", final, aligned, env=signing_env)
        run(tools / "zipalign", "-c", "-P", "16", "4", final)
        raw_badging(tools, final, arm64_only=name.endswith("-arm64-v8a.apk"))
        apk_signature(final, signer, expected=cert)
        unsigned.unlink()
        aligned.unlink()

    receipt = {"source_sha": args.source_sha, "scope": "disposable-no-publication", "version": "5.1.4",
               "provider_sha256": args.provider_pin, "license_sha256": inputs["license_sha256"],
               "ordinary": inputs["ordinary"], "shaped": {n: shape.file_hash(shaped / n) for n in shape.MAIN},
               "legacy": inputs["legacy"]}
    proof = root / "receipt.json"
    proof.write_text(json.dumps(receipt, sort_keys=True))
    run(sys.executable, "-B", HERE / "verify-android-release-shape-514.py",
        "--ordinary", ordinary, "--shaped", shaped, "--legacy", args.legacy,
        "--reviewed-stage", stage, "--source-sha", args.source_sha, "--provider-pin", args.provider_pin,
        "--receipt", proof, "--receipt-pin", shape.file_hash(proof))
    test_signer_handoff(root, shaped, args.legacy, inputs, args.source_sha, tools, stage, export)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("ordinary", "legacy", "stage", "input-receipt"):
        parser.add_argument("--" + name, type=lambda s: Path(s).absolute(), required=True)
    for name in ("source-sha", "provider-pin", "input-receipt-pin"):
        parser.add_argument("--" + name, required=True)
    args = parser.parse_args()
    try:
        runner_temp, export = scope(args.source_sha)
        # Keep raw APKs, ephemeral keys and normalized matrices fully private.
        with tempfile.TemporaryDirectory(prefix="warp514-private-", dir=runner_temp) as work:
            qualify(args, Path(work), export)
    except (OSError, ValueError, subprocess.SubprocessError, zipfile.BadZipFile) as error:
        parser.exit(1, f"detached WARP proof failed: {error}\n")


if __name__ == "__main__":
    main()
