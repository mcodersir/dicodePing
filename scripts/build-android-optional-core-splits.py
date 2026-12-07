#!/usr/bin/env python3
"""Build official, native-only Android Settings modules. No network or publication."""
import argparse
import importlib.util
import json
import os
from pathlib import Path
import re
import subprocess
import tempfile
from zipfile import ZIP_STORED, ZipFile

ROOT = Path(__file__).resolve().parents[1]
VERIFIER = ROOT / "scripts/verify-optional-android-split.py"
spec = importlib.util.spec_from_file_location("optional_split_verify", VERIFIER)
gate = importlib.util.module_from_spec(spec)
spec.loader.exec_module(gate)
SDK = Path(os.environ["ANDROID_HOME"])
TOOLS = SDK / "build-tools/37.0.0"
PLATFORM = SDK / "platforms/android-37.0/android.jar"
APP = "ir.dicode.ping.fdroid"


def target_for_tag(tag):
    if re.fullmatch(r"v5\.1\.3-rc\.[1-9][0-9]{0,5}", tag):
        return "5.1.3", 55100300
    if tag == "v5.1.4":
        return "5.1.4", 55100400
    if tag == "v5.1.5":
        return "5.1.5", 55100500
    raise ValueError("use an exact supported release tag")


def catalog_record(result, asset, version, code, abi):
    if (
        result.get("applicationId") != APP or result.get("versionCode") != code
        or result.get("abi") != abi or result.get("core") != "AETHER" or result.get("minSdk") != 29
        or asset != f"DicodePing-{version}-android-aether-{abi}.apk"
    ):
        raise ValueError("verified optional split identity did not match the catalog target")
    # Identity belongs to the catalog envelope, not to each device-specific entry.
    return {**{key: result[key] for key in ("core", "abi", "minSdk", "bytes", "sha256")},
            "splitName": "dicode_aether", "asset": asset}


def run(*args):
    subprocess.run([*map(str, args)], check=True, timeout=120)


def build_one(native, assets, out, work, abi, version, code):
    manifest = work / "AndroidManifest.xml"
    manifest.write_text(f'''<manifest xmlns:android="http://schemas.android.com/apk/res/android"
 package="{APP}" android:versionCode="{code}" android:versionName="{version}"
 split="dicode_aether" android:isFeatureSplit="true">
 <uses-sdk android:minSdkVersion="29" android:targetSdkVersion="36"/>
 <application android:hasCode="false"/>
</manifest>
''', encoding="utf-8")
    raw, aligned = work / "raw.apk", work / "aligned.apk"
    run(TOOLS / "aapt2", "link", "-I", PLATFORM, "--manifest", manifest, "-o", raw)
    with ZipFile(raw, "a", compression=ZIP_STORED, allowZip64=False) as archive:
        for lib in sorted(gate.LIBRARIES):
            archive.write(native / abi / lib, f"lib/{abi}/{lib}")
        for asset in sorted(gate.SERVER_LIST):
            archive.write(assets / asset.removeprefix("assets/"), asset)
    run(TOOLS / "zipalign", "-P", "16", "-f", "4", raw, aligned)
    artifact = out / f"DicodePing-{version}-android-aether-{abi}.apk"
    run(TOOLS / "apksigner", "sign", "--ks", os.environ["DICODE_KEYSTORE_PATH"],
        "--ks-pass", "env:DICODE_KEYSTORE_PASSWORD", "--ks-key-alias", os.environ["DICODE_KEY_ALIAS"],
        "--key-pass", "env:DICODE_KEY_PASSWORD", "--v1-signing-enabled", "false",
        "--v2-signing-enabled", "true", "--v3-signing-enabled", "true", "--v4-signing-enabled", "false",
        "--out", artifact, aligned)
    result = gate.verify(artifact, TOOLS, abi, code, version, gate.OFFICIAL_CERT)
    return catalog_record(result, artifact.name, version, code, abi)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--tag", required=True, help="exact release tag associated with this candidate")
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--catalog", type=Path, required=True)
    args = parser.parse_args()
    try:
        version, code = target_for_tag(args.tag)
    except ValueError as error:
        parser.error(str(error))
    android = ROOT / "apps/android/app"
    native = android / "libs"
    assets = android / "src/main/assets"
    args.out.mkdir(parents=True, exist_ok=False)
    if args.catalog.exists():
        raise FileExistsError("refuse to overwrite an existing approved catalog")
    records = []
    for abi in gate.ABIS:
        with tempfile.TemporaryDirectory(prefix="dicode-native-split-") as work:
            records.append(build_one(native, assets, args.out, Path(work), abi, version, code))
    catalog = {"schema": 1, "applicationId": APP, "versionCode": code,
               "version": version, "releaseTag": args.tag, "cores": records}
    args.catalog.parent.mkdir(parents=True, exist_ok=True)
    with args.catalog.open("x", encoding="utf-8") as file:
        json.dump(catalog, file, sort_keys=True, separators=(",", ":"))
        file.write("\n")
    print("PASS official certificate and exact native-only Aether split for: " + ", ".join(gate.ABIS))


if __name__ == "__main__":
    main()
