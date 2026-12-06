#!/usr/bin/env python3
"""Stage and verify the 5.1.3 RC's binaries; never contact GitHub or publish.

The main preflight and the separate API 28 proof must package the same source
commit. Their run/attempt evidence is independent; keep both manifests until
all file sizes and digests have been checked for the intended prerelease.
"""

import argparse
import hashlib
import json
from pathlib import Path
import re
import shutil

VERSION = "5.1.3"
TAG = "v5.1.3-rc.1"
PREFIX = f"DicodePing-{VERSION}-"
PLATFORMS = ("windows-x64", "linux-x64", "macos-x64", "macos-arm64")
PHONE_ABIS = ("universal", "arm64-v8a", "armeabi-v7a", "x86_64", "x86")
TV_ABIS = ("universal", "arm64-v8a", "armeabi-v7a")
SPLIT_ABIS = ("arm64-v8a", "armeabi-v7a", "x86_64")
GROUPS = (*PLATFORMS, "android", "android9-arm64")
PRIMARY_GROUPS = GROUPS[:-1]
MANIFEST = "candidate-manifest.json"


def roles(group):
    if group == "android":
        return {
            **{f"{PREFIX}{abi}.apk": "android-api29" for abi in PHONE_ABIS},
            **{f"{PREFIX}tv-{abi}.apk": "android-tv-api29" for abi in TV_ABIS},
            **{f"{PREFIX}android-aether-{abi}.apk": "android-api29-aether-split" for abi in SPLIT_ABIS},
        }
    if group == "android9-arm64":
        return {f"{PREFIX}android9-optimized-arm64-v8a.apk": "android-api28-legacy-arm64"}
    platform = f"{PREFIX}{group}"
    files = {f"{platform}-{kind}.zip": {
        "portable": "desktop-optimized", "cli": "cli-full", "optional-cores": "desktop-recovery-bundle"
    }.get(kind, "desktop-recovery-core") for kind in (
        "portable", "cli", "optional-cores", "optional-aether", "optional-mihomo", "optional-sing-box"
    )}
    if group == "windows-x64":
        files[f"{platform}-installer.exe"] = "desktop-optimized-installer"
    elif group == "linux-x64":
        files.update({f"{platform}.deb": "desktop-optimized-deb",
                      f"{platform}.AppImage": "desktop-optimized-appimage",
                      f"{platform}.AppImage.zsync": "desktop-appimage-update-metadata"})
    else:
        files[f"{platform}.dmg"] = "desktop-optimized-dmg"
    return files


def provenance(sha, run, attempt):
    if not re.fullmatch(r"[a-f0-9]{40}", sha) or not all(
        re.fullmatch(r"[1-9][0-9]*", v) for v in (run, attempt)
    ):
        raise ValueError("invalid candidate provenance")
    return {"schema": 1, "tag": TAG, "sourceSha": sha, "runId": run, "runAttempt": attempt}


def record(path, role):
    if not path.is_file() or path.is_symlink() or path.stat().st_size <= 0:
        raise ValueError(f"not a nonempty regular candidate file: {path}")
    with path.open("rb") as source:
        digest = hashlib.file_digest(source, "sha256").hexdigest()
    return {"name": path.name, "role": role, "bytes": path.stat().st_size, "sha256": digest}


def group_manifest(group, path, source):
    return {**source, "group": group,
            "assets": [record(path / name, role) for name, role in sorted(roles(group).items())]}


def write_json(path, value):
    path.write_text(json.dumps(value, ensure_ascii=True, indent=2, sort_keys=True) + "\n",
                    encoding="utf-8", newline="\n")


def stage(group, directories, out, source):
    expected = roles(group)
    files = {}
    for directory in directories:
        if not directory.is_dir():
            raise ValueError(f"missing candidate source directory: {directory}")
        for path in directory.iterdir():
            if path.name not in expected:
                continue  # Do not copy logs, proof APKs, auxiliary manifests, or signing material.
            if path.name in files:
                raise ValueError(f"duplicate source asset: {path.name}")
            record(path, expected[path.name])
            files[path.name] = path
    if missing := sorted(expected.keys() - files.keys()):
        raise ValueError(f"missing candidate assets: {missing}")
    out.mkdir(parents=True, exist_ok=False)
    for name in sorted(files):
        shutil.copyfile(files[name], out / name)
    write_json(out / MANIFEST, group_manifest(group, out, source))


def aggregate(incoming, out, source):
    if {path.name for path in incoming.iterdir()} != set(PRIMARY_GROUPS):
        raise ValueError("candidate groups are missing or unexpected")
    assets = {}
    for group in PRIMARY_GROUPS:
        path = incoming / group
        if not path.is_dir() or path.is_symlink() or {p.name for p in path.iterdir()} != {*roles(group), MANIFEST}:
            raise ValueError(f"{group}: unexpected or missing artifact members")
        metadata = path / MANIFEST
        if not metadata.is_file() or metadata.is_symlink():
            raise ValueError(f"{group}: invalid artifact manifest")
        actual = group_manifest(group, path, source)
        if json.loads(metadata.read_text(encoding="utf-8")) != actual:
            raise ValueError(f"{group}: candidate checksum, role or provenance mismatch")
        for item in actual["assets"]:
            name = item["name"]
            if name in assets:
                raise ValueError(f"duplicate candidate asset: {name}")
            assets[name] = (path / name, item)
    out.mkdir(parents=True, exist_ok=False)
    ordered = sorted(assets.items())
    for name, (path, _) in ordered:
        shutil.copyfile(path, out / name)
    manifest = {**source, "groups": list(PRIMARY_GROUPS), "assets": [item for _, (_, item) in ordered]}
    write_json(out / MANIFEST, manifest)
    (out / "SHA256SUMS.txt").write_text("".join(
        f"{item['sha256']}  {item['name']}\n" for item in manifest["assets"]
    ), encoding="ascii", newline="\n")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--sha", required=True)
    parser.add_argument("--run", required=True)
    parser.add_argument("--attempt", required=True)
    parser.add_argument("--out", required=True, type=Path)
    commands = parser.add_subparsers(dest="command", required=True)
    stage_args = commands.add_parser("stage")
    stage_args.add_argument("--group", required=True, choices=GROUPS)
    stage_args.add_argument("--from", dest="directories", required=True, action="append", type=Path)
    aggregate_args = commands.add_parser("aggregate")
    aggregate_args.add_argument("--incoming", required=True, type=Path)
    args = parser.parse_args()
    source = provenance(args.sha, args.run, args.attempt)
    if args.command == "stage":
        stage(args.group, args.directories, args.out, source)
    else:
        aggregate(args.incoming, args.out, source)


if __name__ == "__main__":
    main()
