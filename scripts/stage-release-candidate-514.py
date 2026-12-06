#!/usr/bin/env python3
"""Read-only inventory and digest checker for normalized 5.1.4 QA candidate files.

This is not a signing, provenance, APK ABI, or release approval tool.
"""
import argparse
import hashlib
import json
from pathlib import Path
import re
import stat

VERSION = "5.1.4"
PREFIX = f"DicodePing-{VERSION}-"
CHANNEL = "stable-candidate"
META = "candidate.json"
DESKTOP = ".github/workflows/package-preflight-desktop-514.yml"
ANDROID = ".github/workflows/package-preflight-android-514.yml"
ROUTER = ".github/workflows/router-preflight-514.yml"
SHA = re.compile(r"[0-9a-f]{40}")
DIGEST_ROW = re.compile(r"([0-9a-f]{64}) [ *]([A-Za-z0-9._-]+)")


def inventory():
    lanes = {}
    for platform, extras in {
        "windows-x64": [("installer.exe", "desktop-installer")],
        "linux-x64": [(".deb", "desktop-installer"), (".AppImage", "desktop-appimage"),
                      (".AppImage.zsync", "desktop-update-metadata")],
        "macos-x64": [(".dmg", "desktop-installer")],
        "macos-arm64": [(".dmg", "desktop-installer")],
    }.items():
        desktop = f"SHA256SUMS-{platform}.txt"
        cli = f"SHA256SUMS-{platform}-cli.txt"
        packages = {}
        for suffix, role, checksum_file in [
            ("portable.zip", "desktop-portable", desktop), ("cli.zip", "cli", cli),
            *((f"optional-{slug}.zip", "desktop-optional-core", desktop)
              for slug in ("cores", "aether", "sing-box", "mihomo")),
            *((ext, role, desktop) for ext, role in extras),
        ]:
            join = "" if suffix.startswith(".") else "-"
            packages[PREFIX + platform + join + suffix] = {
                "role": role, "arch": platform.rsplit("-", 1)[1], "manifest": checksum_file,
            }
        lanes[platform] = {"workflow": DESKTOP, "packages": packages}
    packages = {}
    for form, variants in {
        "phone": ("universal", "arm64-v8a", "armeabi-v7a", "x86", "x86_64"),
        "tv": ("universal", "arm64-v8a", "armeabi-v7a"),
    }.items():
        for variant in variants:
            suffix = variant if form == "phone" else "tv-" + variant
            packages[PREFIX + suffix + ".apk"] = {
                "role": f"android-{form}", "arch": variant, "manifest": "SHA256SUMS-android.txt",
            }
    lanes["android-main"] = {"workflow": ANDROID, "packages": packages}
    for arch in ("x86_64", "arm64"):
        lanes[f"routeros-{arch}"] = {"workflow": ROUTER, "packages": {
            PREFIX + f"routeros-{arch}.tar": {"role": "routeros-image", "arch": arch, "manifest": "SHA256SUMS"},
        }}
    return lanes


PENDING = (
    "official Android signing and install/upgrade verification",
    "official Android 9 ARM64 package",
    "Android optional Aether package group outside this QA matrix",
    "official automatic WARP provider qualification",
    "final release inventory, notes, and site link audit",
)


def unique_keys(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError(f"duplicate metadata key: {key}")
        result[key] = value
    return result


class DirectorySource:
    """Read a frozen normalized artifact directory without writing it."""
    def __init__(self, path):
        self.path = path
        if not stat.S_ISDIR(path.lstat().st_mode):
            raise ValueError("input must be a real candidate directory")

    def get_path(self, lane, name=None):
        path = self.path / lane if lane else self.path
        if lane and not stat.S_ISDIR(path.lstat().st_mode):
            raise ValueError(f"invalid candidate lane directory: {lane}")
        if name is None:
            return path
        path = path / name
        info = path.lstat()
        if not stat.S_ISREG(info.st_mode) or info.st_nlink != 1 or info.st_size == 0:
            raise ValueError(f"expected regular nonempty candidate file: {name}")
        return path

    def names(self, lane=None):
        return {entry.name for entry in self.get_path(lane).iterdir()}

    def read_small(self, lane, name):
        with self.get_path(lane, name).open("rb") as stream:
            data = stream.read(256 * 1024 + 1)
        if len(data) > 256 * 1024:
            raise ValueError(f"oversized metadata or checksum file: {name}")
        return data.decode("utf-8-sig")

    def digest(self, lane, name):
        with self.get_path(lane, name).open("rb") as stream:
            return hashlib.file_digest(stream, "sha256").hexdigest()


def require_names(actual, expected, description):
    if actual != expected:
        raise ValueError(f"{description}: missing {sorted(expected - actual)}; unexpected {sorted(actual - expected)}")


def check(source, commit):
    if not SHA.fullmatch(commit):
        raise ValueError("expected exact 40-character lower-case source SHA")
    lanes = inventory()
    require_names(source.names(), set(lanes) | {META}, "candidate layout")
    supplied = json.loads(source.read_small(None, META), object_pairs_hook=unique_keys)
    expected = {"version": VERSION, "channel": CHANNEL, "source_sha": commit,
                "lanes": {lane: {"source_sha": commit, "workflow": config["workflow"]}
                          for lane, config in lanes.items()}}
    if supplied != expected:
        raise ValueError("candidate version, channel, source SHA, or lane workflow label mismatch")

    verified = {}
    for lane, config in lanes.items():
        packages = config["packages"]
        manifests = {package["manifest"] for package in packages.values()}
        require_names(source.names(lane), set(packages) | manifests, lane)
        for manifest in sorted(manifests):
            expected_here = {name for name, metadata in packages.items() if metadata["manifest"] == manifest}
            entries = {}
            for line in source.read_small(lane, manifest).splitlines():
                match = DIGEST_ROW.fullmatch(line)
                if not match:
                    raise ValueError(f"invalid checksum row: {lane}/{manifest}")
                digest, name = match.groups()
                if name in entries or name in verified:
                    raise ValueError(f"duplicate checksum entry: {name}")
                entries[name] = digest
            require_names(set(entries), expected_here, f"{lane}/{manifest}")
            for name, digest in entries.items():
                if source.digest(lane, name) != digest:
                    raise ValueError(f"hash mismatch: {lane}/{name}")
                verified[name] = {"lane": lane, **packages[name], "sha256": digest}
    return {"version": VERSION, "source_sha": commit, "verified_packages": verified,
            "release_ready": False, "outside_this_check": PENDING}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--inventory", action="store_true")
    parser.add_argument("--input", type=Path)
    parser.add_argument("--source-sha")
    args = parser.parse_args()
    if args.inventory and args.input is None and args.source_sha is None:
        print(json.dumps({"version": VERSION, "lanes": inventory(), "outside_this_check": PENDING}, indent=2))
    elif not args.inventory and args.input is not None and args.source_sha is not None:
        try:
            print(json.dumps(check(DirectorySource(args.input), args.source_sha), indent=2, sort_keys=True))
        except (OSError, ValueError) as error:
            parser.exit(1, f"candidate QA check failed: {error}\n")
    else:
        parser.error("use --inventory or --input DIRECTORY --source-sha SHA")


if __name__ == "__main__":
    main()
