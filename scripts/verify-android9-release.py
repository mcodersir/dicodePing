#!/usr/bin/env python3
"""Check a pinned signed legacy Android (API 24/28) APK; never upload it."""
import argparse
import hashlib
import json
import os
import pathlib
import re
import subprocess
import tempfile
import zipfile

from verify_elf_alignment import verify_elf

ROOT = pathlib.Path(__file__).resolve().parents[1]
CERT = "0a483317ee0bd0e2aea48d2be72c30f206d3cceb3f178ea18ca22a17d6cdfcc0"
RELEASE_CODES = {"5.1.3": "55100300", "5.1.4": "55100400", "5.1.5": "55100500", "5.1.9": "55100900", "5.1.91": "55109100", "5.1.92": "55109200", "5.1.93": "55109300", "5.1.94": "55109400", "5.1.95": "55109500", "5.1.96": "55109600", "5.1.97": "55109700"}
DEFAULT_VERSION = "5.1.3"  # Preserve the historical preflight invocation.
SUPPORTED_ABIS = ("arm64-v8a", "armeabi-v7a")
ABI = "arm64-v8a"
BASE = f"lib/{ABI}/"
CORE = {"libgojni.so", "libdicodefox.so", "libhev-socks5-tunnel.so", "libhevsockstun.so"}
REQUIRED = CORE | {"libmmkv.so"}
BUNDLED_519 = {"libsingbox.so", "libusque.so", "libaether.so", "liblyrebird.so", "libpsiphon-tunnel-core.so"}
OPTIONAL = {"libaether.so", "libsingbox.so", "liblyrebird.so", "libpsiphon-tunnel-core.so"}


def require(condition, message):
    if not condition:
        raise SystemExit(message)


def release_code(version):
    require(version in RELEASE_CODES, "Unqualified Android 9 release")
    return RELEASE_CODES[version]


def expected_min_sdk(version):
    return "24" if version >= "5.1.9" else "28"


def verify_filename(apk, version, abi=ABI):
    release_code(version)
    allowed_abis = SUPPORTED_ABIS if version >= "5.1.9" else (ABI,)
    require(abi in allowed_abis and apk.name == f"DicodePing-{version}-android9-optimized-{abi}.apk",
            "Incorrect Android 9 edition filename")


def verify_signer(signer):
    count_lines = [line for line in signer.splitlines() if line.startswith("Number of signers:")]
    certs = set(re.findall(r"certificate sha-256 digest: ([0-9a-f]{64})(?=\s|$)", signer.lower()))
    require(count_lines == ["Number of signers: 1"] and certs == {CERT},
            "Android 9 APK does not have exactly one official Android signing identity")


def verify_badging(badging, version, abi=ABI):
    code = release_code(version)
    lines = [line.strip() for line in badging.splitlines()]

    def rows(*keys):
        return [line for line in lines if line.partition(":")[0] in keys]

    package = rows("package")
    require(len(package) == 1, "Expected exactly one legacy package identity")
    fields = re.fullmatch(r"package:\s+(.+)", package[0])
    pairs = re.findall(r"([A-Za-z]+)='([^']*)'\s*", fields[1] if fields else "")
    identity = dict(pairs)
    require(fields and re.sub(r"[A-Za-z]+='[^']*'\s*", "", fields[1]) == ""
            and len(identity) == len(pairs) and "split" not in identity
            and {"name": identity.get("name"), "versionCode": identity.get("versionCode"),
                 "versionName": identity.get("versionName")} ==
            {"name": "ir.dicode.ping.fdroid", "versionCode": code, "versionName": version},
            "Legacy APK is not a standalone upgrade of DicodePing")
    sdk = expected_min_sdk(version)
    require(rows("sdkVersion", "minSdkVersion") in ([f"sdkVersion:'{sdk}'"], [f"minSdkVersion:'{sdk}'"]),
            "Incorrect legacy package minimum SDK")
    require(rows("targetSdkVersion") == ["targetSdkVersion:'36'"],
            "Incorrect legacy package target SDK")
    require(rows("native-code") == [f"native-code: '{abi}'"], "Incorrect legacy APK ABI")
    require("application-debuggable" not in badging, "Legacy release APK is debuggable")


def verify(apk, version=DEFAULT_VERSION, abi=ABI):
    verify_filename(apk, version, abi)
    min_sdk = expected_min_sdk(version)
    sdk_tools = pathlib.Path(os.environ["ANDROID_HOME"]) / "build-tools/37.0.0"
    readelf = pathlib.Path(os.environ["NDK_HOME"]) / "toolchains/llvm/prebuilt/linux-x86_64/bin/llvm-readelf"
    verify_signer(subprocess.check_output(
        [sdk_tools / "apksigner", "verify", "--min-sdk-version", min_sdk, "--verbose", "--print-certs", apk],
        text=True,
    ))
    verify_badging(subprocess.check_output([sdk_tools / "aapt", "dump", "badging", apk], text=True), version, abi)
    subprocess.run([sdk_tools / "zipalign", "-c", "-P", "16", "4", apk], check=True)

    base = f"lib/{abi}/"
    note_hex = "18" if min_sdk == "24" else "1c"
    with zipfile.ZipFile(apk) as archive, tempfile.TemporaryDirectory() as work:
        native = {n for n in archive.namelist() if n.startswith("lib/") and n.endswith(".so")}
        libs = {n.rsplit("/", 1)[1] for n in native}
        if version >= "5.1.9":
            require((REQUIRED | BUNDLED_519) <= libs and all(n.startswith(base) for n in native),
                    f"Incorrect bundled engine set for legacy {abi} package")
        else:
            require(REQUIRED <= libs and not OPTIONAL & libs and all(n.startswith(base) for n in native),
                    "Incorrect native engine set for optimized ARM64 package")
        require(b"-----BEGIN CERTIFICATE-----" in archive.read("assets/mozilla_roots.pem"),
                "Fox trust roots are missing")
        for lib in sorted(libs):
            payload = archive.read(base + lib)
            verify_elf(payload, abi, base + lib)
            if lib in CORE:
                path = pathlib.Path(work) / lib
                path.write_bytes(payload)
                note = subprocess.check_output([readelf, "-n", path], text=True)
                require(re.search(rf"description data: {note_hex} 00 00 00(?: |$)", note),
                        f"{lib} did not compile for Android API {min_sdk}")
        default_pins = "scripts/runtime-pins-5.1.9.json" if version >= "5.1.9" else "scripts/geodata-pins-5.0.9.json"
        pins = json.loads((ROOT / os.environ.get("DICODE_GEODATA_PINS", default_pins)).read_text())
        for item in pins["android_geodata"]:
            content = archive.read("assets/" + item["name"])
            require(hashlib.sha256(content).hexdigest() == item["sha256"],
                    "Incorrect geodata: " + item["name"])
        for notice in ("LICENSE-FoxyVPN.txt", "LICENSE-ArmanVPN.txt", "LICENSE-Go.txt", "LICENSE-DicodePing.txt"):
            require("assets/fox/" + notice in archive.namelist(), "Missing required Fox license: " + notice)
    print(f"PASS signed legacy Android (API {min_sdk}) {abi} APK: identity, alignment and native compatibility")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("apk", type=pathlib.Path)
    parser.add_argument("--version", choices=RELEASE_CODES, default=DEFAULT_VERSION)
    parser.add_argument("--abi", choices=SUPPORTED_ABIS, default=ABI)
    args = parser.parse_args()
    verify(args.apk, args.version, args.abi)
