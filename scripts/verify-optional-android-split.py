#!/usr/bin/env python3
"""Read-only preflight for an independently Android-installed, native-only Aether split."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import subprocess
from zipfile import ZipFile

from verify_elf_alignment import verify_elf

APPLICATION = "ir.dicode.ping.fdroid"
OFFICIAL_CERT = "0a483317ee0bd0e2aea48d2be72c30f206d3cceb3f178ea18ca22a17d6cdfcc0"
ABIS = ("arm64-v8a", "armeabi-v7a", "x86_64")
LIBRARIES = ("libaether.so", "libpsiphon-tunnel-core.so", "liblyrebird.so")
SERVER_LIST = {"assets/psiphon_servers.dat", "assets/psiphon_servers.stamp"}
ELF_MACHINES = {"arm64-v8a": (2, 183), "armeabi-v7a": (1, 40), "x86_64": (2, 62)}
MAX_BYTES = 192 * 1024 * 1024


def run(tools, name, *args):
    return subprocess.check_output([str(tools / name), *map(str, args)], text=True)


def require(condition, failure):
    if not condition:
        raise ValueError(failure)


def verify(apk, tools, abi, code, version, cert):
    require(0 < apk.stat().st_size <= MAX_BYTES, "invalid split size")
    certs = run(tools, "apksigner", "verify", "--min-sdk-version", "29", "--print-certs", apk)
    digests = set(re.findall(r"certificate SHA-256 digest: ([0-9a-f]{64})", certs, re.I))
    require(digests == {cert}, "unexpected APK signer")
    run(tools, "zipalign", "-c", "-P", "16", "4", apk)
    manifest = run(tools, "aapt2", "dump", "badging", apk).splitlines()
    expected = f"package: name='{APPLICATION}' versionCode='{code}' versionName='{version}' split='dicode_aether'"
    require(bool(manifest) and manifest[0].startswith(expected + " "), "incorrect split package/version/name")
    require("minSdkVersion:'29'" in manifest and "targetSdkVersion:'36'" in manifest, "incorrect Android metadata")
    require(f"native-code: '{abi}'" in manifest, "incorrect Android ABI")
    xml = run(tools, "aapt2", "dump", "xmltree", apk, "--file", "AndroidManifest.xml")
    nodes = re.findall(r"^\s*E: (\S+)", xml, re.M)
    require(nodes == ["manifest", "uses-sdk", "application"], "unexpected manifest capabilities")
    require(re.search(r":isFeatureSplit\(0x[0-9a-f]+\)=true\s", xml), "not an Android feature split")
    require(re.search(r":hasCode\(0x[0-9a-f]+\)=false\s", xml), "split must not add application code")
    # Require exactly this ABI's three helpers, one approved server-entry asset,
    # and standard Android packaging metadata. No extra executables/components.
    expected = {"AndroidManifest.xml"} | {f"lib/{abi}/{name}" for name in LIBRARIES}
    with ZipFile(apk) as archive:
        entries = [item for item in archive.infolist() if not item.is_dir()]
        names = {item.filename for item in entries}
        require(len(names) == len(entries), "duplicate APK entry")
        require(expected <= names, "missing runtime payload")
        psiphon = names.intersection(SERVER_LIST)
        require(psiphon == SERVER_LIST, "missing Psiphon data or timestamp")
        benign = {"resources.arsc"} | {
            name for name in names if re.fullmatch(r"META-INF/(?:MANIFEST\.MF|[A-Za-z0-9_.-]+\.(?:SF|RSA|DSA|EC))", name)
        }
        require(names <= expected | psiphon | benign, "unexpected APK payload")
        require(0 < archive.getinfo("assets/psiphon_servers.dat").file_size <= MAX_BYTES, "invalid Psiphon asset size")
        stamp = archive.getinfo("assets/psiphon_servers.stamp")
        require(0 < stamp.file_size <= 64 and archive.read(stamp).strip().isdigit(), "invalid Psiphon timestamp")
        require(sum(entry.file_size for entry in entries) <= MAX_BYTES, "expanded APK exceeds limit")
        for library in sorted(expected - {"AndroidManifest.xml"}):
            item = archive.getinfo(library)
            require(item.file_size > 0, "empty native payload")
            binary = archive.read(item)
            cls, machine = ELF_MACHINES[abi]
            require(len(binary) >= 20 and binary[4:7] == bytes((cls, 1, 1)) and
                    int.from_bytes(binary[18:20], "little") == machine, "wrong native payload ABI")
            verify_elf(binary, abi, library)
    with apk.open("rb") as stream:
        digest = hashlib.file_digest(stream, "sha256").hexdigest()
    return dict(core="AETHER", abi=abi, minSdk=29, applicationId=APPLICATION, versionCode=code,
                bytes=apk.stat().st_size, sha256=digest)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("apk", type=Path)
    parser.add_argument("--tools", type=Path, required=True)
    parser.add_argument("--abi", choices=ABIS, required=True)
    parser.add_argument("--code", type=int, required=True)
    parser.add_argument("--version", required=True)
    # An explicit synthetic/offline certificate never changes the app's fixed production signer.
    parser.add_argument("--fixture-certificate")
    args = parser.parse_args()
    cert = args.fixture_certificate or OFFICIAL_CERT
    require(re.fullmatch(r"[a-f0-9]{64}", cert) is not None, "malformed certificate digest")
    require(re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", args.version) is not None, "malformed version name")
    result = verify(args.apk, args.tools, args.abi, args.code, args.version, cert)
    if args.fixture_certificate:
        result["syntheticOnly"] = True
    print(json.dumps(result, sort_keys=True))
