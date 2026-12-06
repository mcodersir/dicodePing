#!/usr/bin/env python3
"""Sign only a separately reviewed, unsigned DicodePing 5.1.4 Android matrix.

This local worker never builds code, fetches artifacts, or publishes. The caller
must verify the source/run provenance and supply the reviewed input receipt hash.
Run only in the protected signing environment, with official credentials scoped
to this step. Runtime upgrade checks must run separately after signing.
"""
import argparse
import base64
import binascii
import hashlib
import json
import os
from pathlib import Path
import re
import ssl
import stat
import subprocess
import tempfile
import zipfile

CERT = "0a483317ee0bd0e2aea48d2be72c30f206d3cceb3f178ea18ca22a17d6cdfcc0"
ALL_ABIS = {"arm64-v8a", "armeabi-v7a", "x86", "x86_64"}
PREFIX = "DicodePing-5.1.4-"
LEGACY = "android9-optimized-arm64-v8a"
EDITION = {
    "arm64-v8a": {"arm64-v8a"}, "armeabi-v7a": {"armeabi-v7a"},
    "x86": {"x86"}, "x86_64": {"x86_64"}, "universal": ALL_ABIS,
    "tv-arm64-v8a": {"arm64-v8a"}, "tv-armeabi-v7a": {"armeabi-v7a"},
    "tv-universal": ALL_ABIS, LEGACY: {"arm64-v8a"},
}
NAMES = {PREFIX + name + ".apk": name for name in EDITION}
SIGNATURE = re.compile(r"META-INF/(?:MANIFEST\.MF|SIG-[^/]+|[^/]+\.(?:SF|RSA|DSA|EC))", re.I)
WARP = "assets/dicode/fox-owned-entry/"
WARP_NATIVE = "lib/arm64-v8a/libdicode_fox_owned_entry.so"
WARP_PATHS = {WARP_NATIVE, WARP + "allowlist-v1.json", WARP + "LICENSE-Aether-AGPL.txt"}
MAX_APK = 512 * 1024 * 1024
HEX64 = re.compile(r"[a-f0-9]{64}")


def require(ok, message):
    if not ok:
        raise ValueError(message)


def file_info(path, limit):
    details = path.lstat()
    require(stat.S_ISREG(details.st_mode) and details.st_nlink == 1
            and 1 <= details.st_size <= limit, f"invalid local input: {path.name}")
    return details


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def read_json(data):
    def unique(items):
        result = {}
        for key, value in items:
            require(key not in result, "duplicate JSON key")
            result[key] = value
        return result
    return json.loads(data, object_pairs_hook=unique)


PASSWORD = "DICODE_KEYSTORE_PASSWORD"
KEY_PASSWORD = "DICODE_KEY_PASSWORD"
KEYSTORE_B64 = "DICODE_KEYSTORE_BASE64"
MAX_KEYSTORE = 4 * 1024 * 1024
TOOL_ENV = {"PATH", "JAVA_HOME", "TMPDIR", "LANG", "LC_ALL"}


def out(tool, *args, pass_keys=()):
    # APK inspection, alignment and verification never need signing credentials.
    # Do not forward the Actions environment, key material, or Java option overrides.
    env = {name: os.environ[name] for name in TOOL_ENV if name in os.environ}
    env.update({name: os.environ[name] for name in pass_keys})
    return subprocess.run([tool, *args], check=True, capture_output=True, env=env).stdout


def stage_keystore(work):
    raw = os.environ.get(KEYSTORE_B64, "")
    supplied = os.environ.get("DICODE_KEYSTORE_PATH", "")
    require(bool(raw) != bool(supplied), "supply exactly one official Android keystore source")
    if supplied:
        path = Path(supplied)
    else:
        require(len(raw) <= 6 * 1024 * 1024, "encoded keystore exceeds the size limit")
        try:
            decoded = base64.b64decode("".join(raw.split()), validate=True)
        except (ValueError, binascii.Error):
            raise ValueError("invalid encoded Android keystore") from None
        require(0 < len(decoded) <= MAX_KEYSTORE, "invalid decoded Android keystore size")
        path = work / "official-keystore"
        with path.open("xb") as stream:
            stream.write(decoded)
    file_info(path, MAX_KEYSTORE)
    return path


def load_receipt(path, pin, source):
    file_info(path, 64 * 1024)
    data = path.read_bytes()
    require(HEX64.fullmatch(pin) and hashlib.sha256(data).hexdigest() == pin, "unsigned receipt hash mismatch")
    receipt = read_json(data)
    require(type(receipt) is dict and set(receipt) == {"version", "source_sha", "scope", "warp", "apks"}
            and (receipt["version"], receipt["source_sha"], receipt["scope"]) ==
            ("5.1.4", source, "reviewed-unsigned-android")
            and re.fullmatch(r"[a-f0-9]{40}", source), "receipt source or scope mismatch")
    require(type(receipt["warp"]) is dict and set(receipt["warp"]) == WARP_PATHS
            and type(receipt["apks"]) is dict and set(receipt["apks"]) == set(NAMES),
            "receipt does not cover the exact package matrix and WARP payload")
    require(all(type(x) is str and HEX64.fullmatch(x)
                for x in [*receipt["warp"].values(), *receipt["apks"].values()]), "invalid receipt digest")
    return receipt


def badging(report, edition):
    rows = [line.strip() for line in report.splitlines()]
    def values(*keys):
        return [line.partition(":")[2].strip() for line in rows if line.partition(":")[0] in keys]
    package = values("package")
    fields = re.findall(r"([A-Za-z][A-Za-z0-9_]*)='([^']*)'", package[0]) if len(package) == 1 else []
    identity = dict(fields)
    app = "ir.dicode.ping." + ("tv" if edition.startswith("tv-") else "fdroid")
    require(len(fields) == len(identity) and "split" not in identity
            and [identity.get(x) for x in ("name", "versionCode", "versionName")] == [app, "55100400", "5.1.4"]
            and not any(re.match(r"^(application-debuggable\b|<?uses-split\b)", row) for row in rows),
            "wrong package identity, version or release variant")
    require(values("sdkVersion", "minSdkVersion") == ["'28'" if edition == LEGACY else "'29'"]
            and values("targetSdkVersion") == ["'36'"], "wrong min or target SDK")
    native = values("native-code")
    abis = re.findall(r"'([^']+)'", native[0]) if len(native) == 1 else []
    require(len(abis) == len(EDITION[edition]) and set(abis) == EDITION[edition], "wrong APK ABIs")


def payload(path, edition, warp, *, unsigned):
    manifest = {}
    seen = set()
    with zipfile.ZipFile(path) as apk:
        apk.fp.seek(max(0, apk.start_dir - 16))
        require(not unsigned or apk.fp.read(16) != b"APK Sig Block 42", "input has an APK signing block")
        for entry in apk.infolist():
            name = entry.filename
            require(name == entry.orig_filename and name not in seen and "\\" not in name
                    and not any(x in {"", ".", ".."} for x in name.rstrip("/").split("/"))
                    and not entry.flag_bits & 1 and not stat.S_ISLNK(entry.external_attr >> 16),
                    "unsafe or duplicate APK member")
            seen.add(name)
            if SIGNATURE.fullmatch(name):
                require(not unsigned, "input has v1 signature material")
                continue
            if not entry.is_dir():
                require(entry.file_size <= MAX_APK, "oversized APK member")
                with apk.open(entry) as stream:
                    manifest[name] = hashlib.file_digest(stream, "sha256").hexdigest()
    require({"AndroidManifest.xml", "resources.arsc", "classes.dex"} <= manifest.keys(), "not a complete base APK")
    markers = {name for name in seen if re.search(r"fox[-_]owned[-_]entry|dicode-fox-owned-provider|owned-warp\.sha256", name, re.I)}
    expected = warp if edition in {"arm64-v8a", "universal"} else {}
    require(markers == set(expected) and all(manifest.get(name) == pin for name, pin in expected.items()),
            "unexpected WARP package contents")
    return manifest


def verify_signatures(report):
    rows = [line.strip() for line in report.splitlines()]
    require([x for x in rows if x.startswith("Number of signers:")] == ["Number of signers: 1"],
            "APK needs one signer")
    for number in (1, 2, 3):
        prefix = f"Verified using v{number} scheme"
        schemes = [x for x in rows if x.startswith(prefix)]
        require(len(schemes) == 1 and schemes[0].endswith(": true"), "APK requires v1, v2 and v3")
    certificates = re.findall(r"-----BEGIN CERTIFICATE-----\r?\n[\s\S]*?-----END CERTIFICATE-----", report)
    require(len(certificates) == 1 and report.count("-----BEGIN CERTIFICATE-----") == 1
            and report.count("-----END CERTIFICATE-----") == 1
            and hashlib.sha256(ssl.PEM_cert_to_DER_cert(certificates[0].replace("\r\n", "\n"))).hexdigest() == CERT,
            "APK signer differs from the established public certificate")


def run(args):
    input_dir = args.inputs.resolve(strict=True)
    require(input_dir == args.inputs and input_dir.is_dir()
            and {p.name for p in input_dir.iterdir()} == set(NAMES), "expected exact nine unsigned APKs")
    receipt = load_receipt(args.receipt, args.receipt_sha256, args.source_sha)
    tools = args.sdk.resolve(strict=True)
    require(tools.name == "37.0.0" and tools.parent.name == "build-tools", "require pinned Android Build Tools 37.0.0")
    for name in ("aapt2", "zipalign", "apksigner"):
        require((tools / name).is_file() and os.access(tools / name, os.X_OK), "missing Android SDK tool")
    require(not args.output.exists() and not args.output.is_symlink(), "output already exists")
    os.umask(0o077)
    with tempfile.TemporaryDirectory(prefix=".android514-", dir=args.output.parent) as temp:
        work = Path(temp)
        unsigned = work / "inputs"
        unsigned.mkdir()
        original = {}
        for name, edition in sorted(NAMES.items()):
            source = input_dir / name
            file_info(source, MAX_APK)
            frozen = unsigned / name
            with source.open("rb") as src, frozen.open("xb") as dst:
                while data := src.read(1024 * 1024):
                    dst.write(data)
            require(digest(frozen) == receipt["apks"][name], "unsigned APK bytes differ from reviewed receipt")
            badging(out(tools / "aapt2", "dump", "badging", frozen).decode(), edition)
            original[name] = payload(frozen, edition, receipt["warp"], unsigned=True)
        if args.check_only:
            print("PASS exact reviewed unsigned Android matrix (no signing or install test).")
            return
        require(all(os.environ.get(key) for key in ("DICODE_KEY_ALIAS", PASSWORD, KEY_PASSWORD)),
                "official Android credentials unavailable to signer")
        storepath, alias = stage_keystore(work), os.environ["DICODE_KEY_ALIAS"]
        cert = out("keytool", "-exportcert", "-keystore", storepath, "-alias", alias,
                   "-storepass:env", PASSWORD, pass_keys=(PASSWORD,))
        require(hashlib.sha256(cert).hexdigest() == CERT, "key does not match the established Android certificate")
        signed = work / "signed"
        signed.mkdir()
        for name, edition in sorted(NAMES.items()):
            aligned = work / "unsigned-aligned.apk"
            out(tools / "zipalign", "-P", "16", "-f", "4", unsigned / name, aligned)
            minsdk = "28" if edition == LEGACY else "29"
            final = signed / name
            out(tools / "apksigner", "sign", "--ks", storepath, "--ks-key-alias", alias,
                "--ks-pass", "env:" + PASSWORD, "--key-pass", "env:" + KEY_PASSWORD,
                "--min-sdk-version", minsdk, "--v1-signing-enabled", "true", "--v2-signing-enabled", "true",
                "--v3-signing-enabled", "true", "--v4-signing-enabled", "false", "--out", final, aligned,
                pass_keys=(PASSWORD, KEY_PASSWORD))
            aligned.unlink()
            verify_signatures(out(tools / "apksigner", "verify", "--verbose", "--print-certs-pem",
                                  "--min-sdk-version", "21", final).decode())
            out(tools / "zipalign", "-c", "-P", "16", "4", final)
            require(payload(final, edition, receipt["warp"], unsigned=False) == original[name],
                    "signing changed APK payload")
        (signed / "SHA256SUMS-android.txt").write_text(
            "".join(f"{digest(signed / name)}  {name}\n" for name in sorted(NAMES)), encoding="ascii")
        require(not args.output.exists() and not args.output.is_symlink(), "output already exists")
        signed.rename(args.output)
    print("PASS official Android certificate and unchanged package payload; install/upgrade QA still required.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("inputs", "receipt", "sdk", "output"):
        parser.add_argument("--" + name, type=lambda s: Path(s).absolute(), required=True)
    parser.add_argument("--receipt-sha256", required=True)
    parser.add_argument("--source-sha", required=True)
    parser.add_argument("--check-only", action="store_true")
    try:
        run(parser.parse_args())
    except subprocess.CalledProcessError:
        # Never reproduce subprocess output from credential-bearing commands.
        parser.exit(1, "Android signing stopped: an SDK or key tool rejected the input.\n")
    except (OSError, ValueError, zipfile.BadZipFile) as exc:
        parser.exit(1, f"Android signing stopped: {exc}\n")


if __name__ == "__main__":
    main()
