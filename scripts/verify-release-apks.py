#!/usr/bin/env python3
"""Check upgrade identity, signing certificate and native Xray/Fox packaging."""
import argparse, os, pathlib, re, subprocess, zipfile, json, hashlib
from verify_elf_alignment import verify_elf
from apk_install_container import validate_install_container
from android_core_editions import (
    BUNDLED_519_AETHER, BUNDLED_519_ALL, PRIMARY_REQUIRED, STABLE_CODES, is_optional_entry,
    stable_514_main_assets, validate_primary_target, validate_stable_514_payload,
)
parser = argparse.ArgumentParser()
parser.add_argument("--version", default="5.0.5")
parser.add_argument("--code", type=int, default=55000500)
parser.add_argument("--tv-splits", action="store_true")
editions = parser.add_mutually_exclusive_group()
editions.add_argument("--optimized", action="store_true")
editions.add_argument("--optimized-primary", action="store_true")
args = parser.parse_args()
try:
    validate_primary_target(args.version, args.code, args.optimized_primary, complete_matrix=args.tv_splits)
except ValueError as error:
    parser.error(str(error))
root = pathlib.Path("dist-android")
if args.version in STABLE_CODES and {file.name for file in root.glob("*.apk")} != stable_514_main_assets(args.version):
    parser.error(f"{args.version} main APK directory must contain exactly the eight phone/TV APKs")
tools = pathlib.Path(os.environ["ANDROID_HOME"]) / "build-tools" / "37.0.0"
expected_cert = "0a483317ee0bd0e2aea48d2be72c30f206d3cceb3f178ea18ca22a17d6cdfcc0"
abis = {"universal": 0, "arm64-v8a": 1, "armeabi-v7a": 2, "x86_64": 3, "x86": 4}
tv_abis = ["tv-universal"] + (["tv-arm64-v8a", "tv-armeabi-v7a"] if args.tv_splits else [])
for abi in [*abis, *tv_abis, *(["android-optimized-universal"] if args.optimized else [])]:
    apk = root / f"DicodePing-{args.version}-{abi}.apk"
    signer = subprocess.run([str(tools / "apksigner"), "verify", "--min-sdk-version", "21", "--verbose", "--print-certs", str(apk)], check=True, capture_output=True, text=True).stdout
    certs = re.findall(r"certificate SHA-256 digest: ([0-9a-fA-F]+)", signer)
    assert certs and all(c.lower() == expected_cert for c in certs), "APK signing identity changed"
    for scheme in (1, 2, 3):
        assert re.search(rf"Verified using v{scheme} scheme .*: true", signer), f"Missing valid APK signature scheme v{scheme}"
    manifest = subprocess.run([str(tools / "aapt2"), "dump", "badging", str(apk)], check=True, capture_output=True, text=True).stdout
    expected_id = 'ir.dicode.ping.tv' if abi.startswith('tv-') else 'ir.dicode.ping.fdroid'
    assert f"name='{expected_id}'" in manifest, "Android application ID changed"
    assert f"versionName='{args.version}'" in manifest and f"versionCode='{args.code}'" in manifest, "APK version mismatch"
    assert "targetSdkVersion:'36'" in manifest, "APK targets a preview SDK"
    assert "maxSdkVersion:" not in manifest, "APK declares a maximum Android SDK"
    xmltree = subprocess.run([str(tools / "aapt2"), "dump", "xmltree", "--file", "AndroidManifest.xml", str(apk)], check=True, capture_output=True, text=True).stdout
    assert re.search(r"extractNativeLibs\([^)]*\)=true(?:\s|$)", xmltree), "Native executables require extracted libraries"
    subprocess.run([str(tools / "zipalign"), "-c", "-P", "16", "-v", "4", str(apk)], check=True, stdout=subprocess.DEVNULL)
    with zipfile.ZipFile(apk) as archive:
        validate_install_container(archive)
        if args.version in STABLE_CODES:
            validate_stable_514_payload(apk.name, manifest, archive.namelist(), version=args.version)
        if args.optimized_primary:
            assert not any(is_optional_entry(n, primary=True, version=args.version) for n in archive.namelist()), f"{apk.name}: optional engine unexpectedly bundled"
        for name in archive.namelist():
            parts = name.split('/')
            if len(parts) == 3 and parts[0] == 'lib' and name.endswith('.so'):
                verify_elf(archive.read(name), parts[1], name)
        default_pins = "scripts/runtime-pins-5.1.9.json" if args.version >= "5.1.9" else "scripts/runtime-pins-5.0.5.json"
        for item in json.loads(pathlib.Path(os.environ.get("DICODE_GEODATA_PINS", default_pins)).read_text())["android_geodata"]:
            content = archive.read("assets/" + item["name"])
            assert hashlib.sha256(content).hexdigest() == item["sha256"], "Missing or altered Android Geo asset: " + item["name"]
        for notice in ["NOTICE.txt", "LICENSE-GPL-3.0.txt", "LICENSE-CC-BY-SA-4.0.txt"]:
            assert "assets/routing-data/" + notice in archive.namelist(), "Routing data attribution is missing"
        packaged = [a for a in abis if a != "universal"] if abi.endswith("universal") else [abi.removeprefix("tv-")]
        actual_abis = {name.split("/")[1] for name in archive.namelist()
                       if name.startswith("lib/") and name.endswith(".so")}
        assert actual_abis == set(packaged), f"{apk.name}: unexpected native ABI set {actual_abis}"
        assert "<uses-split" not in manifest and "split='" not in manifest
        for architecture in packaged:
            if args.optimized_primary:
                required_set = BUNDLED_519_ALL if args.version >= "5.1.9" else PRIMARY_REQUIRED
                if args.version >= "5.1.9" and architecture in ("arm64-v8a", "armeabi-v7a", "x86_64"):
                    required_set = required_set | BUNDLED_519_AETHER
                for required in sorted(required_set):
                    assert f"lib/{architecture}/{required}" in archive.namelist(), f"{apk.name}: missing {architecture}/{required}"
            storage = archive.read(f"lib/{architecture}/libmmkv.so")
            assert storage[:4] == b"\x7fELF" and storage[4] == (2 if architecture in ("arm64-v8a", "x86_64") else 1), "Storage native library missing or architecture mismatch"
            if abi == "android-optimized-universal":
                for optional in ("libaether.so", "libsingbox.so", "liblyrebird.so", "libpsiphon-tunnel-core.so"):
                    assert f"lib/{architecture}/{optional}" not in archive.namelist()
                for required in ("libgojni.so", "libhev-socks5-tunnel.so"):
                    assert f"lib/{architecture}/{required}" in archive.namelist()
            else:
                singbox = archive.read(f"lib/{architecture}/libsingbox.so")
                assert singbox[:4] == b"\x7fELF" and singbox[4] == (2 if architecture in ("arm64-v8a", "x86_64") else 1), "sing-box missing or wrong architecture"
            fox = archive.read(f"lib/{architecture}/libdicodefox.so")
            assert fox[:4] == b"\x7fELF" and fox[4] == (2 if architecture in ("arm64-v8a", "x86_64") else 1), "Fox helper architecture mismatch"
        assert b"-----BEGIN CERTIFICATE-----" in archive.read("assets/mozilla_roots.pem"), "Fox trust bundle missing"
        for notice in ["LICENSE-FoxyVPN.txt", "LICENSE-ArmanVPN.txt", "LICENSE-Go.txt", "LICENSE-DicodePing.txt"]:
            assert "assets/fox/" + notice in archive.namelist(), "Fox license is missing: " + notice
    print("Verified signed upgrade and native core:", apk.name)

# An architecture-specific APK must contain the exact native payload tested in
# the universal APK. Compare every library, including gomobile and TUN JNI.
with zipfile.ZipFile(root / f'DicodePing-{args.version}-universal.apk') as universal:
    for abi in ('arm64-v8a', 'armeabi-v7a', 'x86_64', 'x86'):
        prefix = f'lib/{abi}/'
        expected = {n for n in universal.namelist() if n.startswith(prefix) and n.endswith('.so')}
        assert expected, 'Universal APK has no native libraries for ' + abi
        for required in ('libgojni.so', 'libhev-socks5-tunnel.so', 'libdicodefox.so', 'libsingbox.so'):
            assert prefix + required in expected, 'Required native component missing: ' + abi + '/' + required
        with zipfile.ZipFile(root / f'DicodePing-{args.version}-{abi}.apk') as split:
            actual = {n for n in split.namelist() if n.startswith('lib/') and n.endswith('.so')}
            assert actual == expected, 'Split/universal native library mismatch: ' + abi
            for name in expected:
                assert hashlib.sha256(universal.read(name)).digest() == hashlib.sha256(split.read(name)).digest(), 'Different native payload: ' + name
        print('Verified identical split/universal native payload:', abi)

if args.tv_splits:
    with zipfile.ZipFile(root / f"DicodePing-{args.version}-tv-universal.apk") as tv:
        for abi in ("arm64-v8a", "armeabi-v7a"):
            with zipfile.ZipFile(root / f"DicodePing-{args.version}-tv-{abi}.apk") as split:
                prefix = f"lib/{abi}/"
                libraries = {name for name in tv.namelist() if name.startswith(prefix) and name.endswith(".so")}
                assert libraries == {name for name in split.namelist() if name.startswith(prefix) and name.endswith(".so")}
                for name in libraries:
                    assert tv.read(name) == split.read(name), name
