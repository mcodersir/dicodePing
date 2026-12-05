#!/usr/bin/env python3
"""Verify only a disposable 5.1.4 ARM64 API28 QA artifact; never publish it."""
import argparse
import base64
import binascii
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
FILENAME = "qa-disposable-signed-5.1.4-api28-arm64-v8a.apk"
OFFICIAL_CERT = "0a483317ee0bd0e2aea48d2be72c30f206d3cceb3f178ea18ca22a17d6cdfcc0"
ABI = "arm64-v8a"
CORE = {"libgojni.so", "libdicodefox.so", "libhev-socks5-tunnel.so", "libhevsockstun.so"}
REQUIRED = CORE | {"libmmkv.so"}
FORBIDDEN = {"libaether.so", "libsingbox.so", "liblyrebird.so", "libpsiphon-tunnel-core.so",
             "libdicode_fox_owned_entry.so"}


def require(condition, message):
    if not condition:
        raise ValueError(message)


def verify_badging(badging):
    lines = [line.strip() for line in badging.splitlines()]

    def rows(*keys):
        return [line for line in lines if line.partition(":")[0] in keys]

    package = rows("package")
    require(len(package) == 1, "Expected exactly one package identity")
    fields = re.fullmatch(r"package:\s+(.+)", package[0])
    pairs = re.findall(r"([A-Za-z]+)='([^']*)'\s*", fields[1] if fields else "")
    require(fields and re.sub(r"[A-Za-z]+='[^']*'\s*", "", fields[1]) == ""
            and len(dict(pairs)) == len(pairs)
            and {key: dict(pairs).get(key) for key in ("name", "versionCode", "versionName")} ==
            {"name": "ir.dicode.ping.fdroid", "versionCode": "55100400", "versionName": "5.1.4"}
            and "split" not in dict(pairs) and not re.search(r"\bsplit=", package[0]),
            "Incorrect standalone package identity")
    require(rows("sdkVersion", "minSdkVersion") in (["sdkVersion:'28'"], ["minSdkVersion:'28'"]),
            "Expected exactly one API28 minimum")
    require(rows("targetSdkVersion") == ["targetSdkVersion:'36'"], "Incorrect target SDK")
    require(rows("native-code") == [f"native-code: '{ABI}'"], "Expected sole ARM64 ABI")
    require("application-debuggable" not in badging, "QA release-shaped APK is debuggable")


def verify_certs(output, expected):
    require(re.fullmatch(r"[a-f0-9]{64}", expected) and expected != OFFICIAL_CERT,
            "Expected a new disposable certificate; the official signer is forbidden")
    # AOSP apksigner renders human-readable fingerprint labels separately from
    # PEM. Bind the actual verified X.509 bytes to the keytool-exported DER
    # fingerprint, instead of assuming a particular numbered signer label.
    lines = output.splitlines()
    counts = [line for line in lines if line.startswith("Number of signers:")]
    require(counts == ["Number of signers: 1"], "APK signer count is missing, ambiguous, or not one")
    begin, end = "-----BEGIN CERTIFICATE-----", "-----END CERTIFICATE-----"
    starts = [i for i, line in enumerate(lines) if begin in line]
    ends = [i for i, line in enumerate(lines) if end in line]
    require(len(starts) == len(ends) == 1, "Expected exactly one verified signer PEM certificate")
    first, last = starts[0], ends[0]
    require(lines[first] == begin and lines[last] == end and first + 1 < last,
            "Malformed verified signer PEM boundaries")
    encoded = "".join(lines[first + 1:last])
    require(len(encoded) <= 64 * 1024, "Verified signer PEM is too large")
    try:
        certificate = base64.b64decode(encoded, validate=True)
    except (ValueError, binascii.Error):
        raise ValueError("Malformed verified signer PEM encoding") from None
    require(certificate and base64.b64encode(certificate).decode("ascii") == encoded,
            "Non-canonical verified signer PEM encoding")
    require(hashlib.sha256(certificate).hexdigest() == expected,
            "Verified signer certificate differs from exported disposable certificate")


def validate_native_names(names):
    require(len(names) == len(set(names)), "Duplicate ZIP names")
    require(not any("fox-owned-entry" in name.split("/") or
                    pathlib.PurePosixPath(name).name in FORBIDDEN for name in names),
            "Optional or owned WARP payload is outside this proof")
    native = [name for name in names if name.startswith("lib/") and not name.endswith("/")]
    matches = [re.fullmatch(r"lib/arm64-v8a/([A-Za-z0-9_.-]+\.so)", name) for name in native]
    require(all(matches), "Unexpected native APK path or non-ARM64 ABI")
    libs = {match[1] for match in matches}
    require(REQUIRED <= libs, "Missing a required optimized native engine")
    return libs


def verify(apk, expected):
    require(apk.name == FILENAME, "Wrong filename or not a disposable QA package")
    sdk_tools = pathlib.Path(os.environ["ANDROID_HOME"]) / "build-tools/37.0.0"
    readelf = pathlib.Path(os.environ["NDK_HOME"]) / "toolchains/llvm/prebuilt/linux-x86_64/bin/llvm-readelf"
    verify_certs(subprocess.check_output(
        [sdk_tools / "apksigner", "verify", "--min-sdk-version", "28", "--verbose", "--print-certs-pem", apk], text=True,
    ), expected)
    verify_badging(subprocess.check_output([sdk_tools / "aapt", "dump", "badging", apk], text=True))
    subprocess.run([sdk_tools / "zipalign", "-c", "-P", "16", "4", apk], check=True)

    with zipfile.ZipFile(apk) as archive, tempfile.TemporaryDirectory() as work:
        libs = validate_native_names(archive.namelist())
        require(b"-----BEGIN CERTIFICATE-----" in archive.read("assets/mozilla_roots.pem"),
                "Fox trust roots are missing")
        for lib in sorted(libs):
            name = f"lib/{ABI}/{lib}"
            payload = archive.read(name)
            verify_elf(payload, ABI, name)
            if lib in CORE:
                path = pathlib.Path(work) / lib
                path.write_bytes(payload)
                note = subprocess.check_output([readelf, "-n", path], text=True)
                require(re.search(r"description data: 1c 00 00 00(?: |$)", note, re.MULTILINE),
                        f"{lib} did not compile for Android API 28")
        pins = json.loads((ROOT / "scripts/geodata-pins-5.0.9.json").read_text())
        for item in pins["android_geodata"]:
            content = archive.read("assets/" + item["name"])
            require(hashlib.sha256(content).hexdigest() == item["sha256"],
                    "Incorrect pinned geodata: " + item["name"])
        for notice in ("LICENSE-FoxyVPN.txt", "LICENSE-ArmanVPN.txt", "LICENSE-Go.txt", "LICENSE-DicodePing.txt"):
            require(archive.read("assets/fox/" + notice).strip(), "Missing required Fox license: " + notice)
    print("PASS disposable Android 9 ARM64 APK: identity, alignment and native compatibility (not runtime)")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("apk", type=pathlib.Path)
    parser.add_argument("--expected-disposable-cert", required=True)
    args = parser.parse_args()
    verify(args.apk, args.expected_disposable_cert)
