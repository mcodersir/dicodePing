#!/usr/bin/env python3
"""Check the signed 5.1.3 Android 9 optimized ARM64 APK; never upload it."""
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
ABI = "arm64-v8a"
BASE = f"lib/{ABI}/"
CORE = {"libgojni.so", "libdicodefox.so", "libhev-socks5-tunnel.so", "libhevsockstun.so"}
REQUIRED = CORE | {"libmmkv.so"}
OPTIONAL = {"libaether.so", "libsingbox.so", "liblyrebird.so", "libpsiphon-tunnel-core.so"}


def require(condition, message):
    if not condition:
        raise SystemExit(message)


def verify(apk):
    require(apk.name == "DicodePing-5.1.3-android9-optimized-arm64-v8a.apk",
            "Incorrect Android 9 edition filename")
    sdk_tools = pathlib.Path(os.environ["ANDROID_HOME"]) / "build-tools/37.0.0"
    readelf = pathlib.Path(os.environ["NDK_HOME"]) / "toolchains/llvm/prebuilt/linux-x86_64/bin/llvm-readelf"
    signer = subprocess.check_output(
        [sdk_tools / "apksigner", "verify", "--min-sdk-version", "28", "--print-certs", apk],
        text=True,
    )
    certs = set(re.findall(r"certificate sha-256 digest: ([0-9a-f]{64})", signer.lower()))
    require(certs == {CERT}, "Android 9 APK does not have the official Android signing identity")
    badging = subprocess.check_output([sdk_tools / "aapt", "dump", "badging", apk], text=True)
    package = next((line for line in badging.splitlines() if line.startswith("package:")), "")
    require(all(token in package for token in (
        "name='ir.dicode.ping.fdroid'", "versionCode='55100300'", "versionName='5.1.3'",
    )) and "split=" not in package, "Legacy APK is not a standalone upgrade of DicodePing")
    lines = [line.strip() for line in badging.splitlines()]
    def field(name):
        return next((line for line in lines if line.startswith(name + ":")), "<missing>")
    for label, expected in {
        "sdkVersion": "sdkVersion:'28'",
        "targetSdkVersion": "targetSdkVersion:'36'",
        "native-code": f"native-code: '{ABI}'",
    }.items():
        require(field(label) == expected, f"Incorrect legacy package {label}: {field(label)}")
    require("application-debuggable" not in badging, "Legacy release APK is debuggable")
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
    verify(parser.parse_args().apk)
