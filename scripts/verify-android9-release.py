#!/usr/bin/env python3
"""Check a pinned signed Android 9 optimized ARM64 APK; never upload it."""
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
RELEASE_CODES = {"5.1.3": "55100300", "5.1.4": "55100400", "5.1.5": "55100500"}
DEFAULT_VERSION = "5.1.3"  # Preserve the historical preflight invocation.
ABI = "arm64-v8a"
BASE = f"lib/{ABI}/"
CORE = {"libgojni.so", "libdicodefox.so", "libhev-socks5-tunnel.so", "libhevsockstun.so"}
REQUIRED = CORE | {"libmmkv.so"}
OPTIONAL = {"libaether.so", "libsingbox.so", "liblyrebird.so", "libpsiphon-tunnel-core.so"}


def require(condition, message):
    if not condition:
        raise SystemExit(message)


def release_code(version):
    require(version in RELEASE_CODES, "Unqualified Android 9 release")
    return RELEASE_CODES[version]


def verify_filename(apk, version):
    release_code(version)
    require(apk.name == f"DicodePing-{version}-android9-optimized-{ABI}.apk",
            "Incorrect Android 9 edition filename")


def verify_signer(signer):
    count_lines = [line for line in signer.splitlines() if line.startswith("Number of signers:")]
    certs = set(re.findall(r"certificate sha-256 digest: ([0-9a-f]{64})(?=\s|$)", signer.lower()))
    require(count_lines == ["Number of signers: 1"] and certs == {CERT},
            "Android 9 APK does not have exactly one official Android signing identity")


def verify_badging(badging, version):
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
    require(rows("sdkVersion", "minSdkVersion") in (["sdkVersion:'28'"], ["minSdkVersion:'28'"]),
            "Incorrect legacy package minimum SDK")
    require(rows("targetSdkVersion") == ["targetSdkVersion:'36'"],
            "Incorrect legacy package target SDK")
    require(rows("native-code") == [f"native-code: '{ABI}'"], "Incorrect legacy APK ABI")
    require("application-debuggable" not in badging, "Legacy release APK is debuggable")


def verify(apk, version=DEFAULT_VERSION):
    verify_filename(apk, version)
    sdk_tools = pathlib.Path(os.environ["ANDROID_HOME"]) / "build-tools/37.0.0"
    readelf = pathlib.Path(os.environ["NDK_HOME"]) / "toolchains/llvm/prebuilt/linux-x86_64/bin/llvm-readelf"
    verify_signer(subprocess.check_output(
        [sdk_tools / "apksigner", "verify", "--min-sdk-version", "28", "--verbose", "--print-certs", apk],
        text=True,
    ))
    verify_badging(subprocess.check_output([sdk_tools / "aapt", "dump", "badging", apk], text=True), version)
    subprocess.run([sdk_tools / "zipalign", "-c", "-P", "16", "4", apk], check=True)

    with zipfile.ZipFile(apk) as archive, tempfile.TemporaryDirectory() as work:
        native = {n for n in archive.namelist() if n.startswith("lib/") and n.endswith(".so")}
        libs = {n.rsplit("/", 1)[1] for n in native}
        require(REQUIRED <= libs and not OPTIONAL & libs and all(n.startswith(BASE) for n in native),
                "Incorrect native engine set for optimized ARM64 package")
        require(b"-----BEGIN CERTIFICATE-----" in archive.read("assets/mozilla_roots.pem"),
                "Fox trust roots are missing")
        for lib in sorted(libs):
            payload = archive.read(BASE + lib)
            verify_elf(payload, ABI, BASE + lib)
            if lib in CORE:
                path = pathlib.Path(work) / lib
                path.write_bytes(payload)
                note = subprocess.check_output([readelf, "-n", path], text=True)
                require(re.search(r"description data: 1c 00 00 00(?: |$)", note),
                        f"{lib} did not compile for Android API 28")
        pins = json.loads((ROOT / os.environ.get(
            "DICODE_GEODATA_PINS", "scripts/geodata-pins-5.0.9.json")).read_text())
        for item in pins["android_geodata"]:
            content = archive.read("assets/" + item["name"])
            require(hashlib.sha256(content).hexdigest() == item["sha256"],
                    "Incorrect geodata: " + item["name"])
        for notice in ("LICENSE-FoxyVPN.txt", "LICENSE-ArmanVPN.txt", "LICENSE-Go.txt", "LICENSE-DicodePing.txt"):
            require("assets/fox/" + notice in archive.namelist(), "Missing required Fox license: " + notice)
    print("PASS signed optimized Android 9 ARM64 APK: identity, alignment and native compatibility")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("apk", type=pathlib.Path)
    parser.add_argument("--version", choices=RELEASE_CODES, default=DEFAULT_VERSION)
    args = parser.parse_args()
    verify(args.apk, args.version)
