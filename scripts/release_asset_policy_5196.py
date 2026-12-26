"""Exact stable 5.1.96 asset and manifest contract; shared by staging and draft verification."""
from collections import Counter
from hashlib import file_digest
from html.parser import HTMLParser
from pathlib import Path
import re

VERSION = "5.1.96"
PREFIX = f"DicodePing-{VERSION}-"
GROUPS = {
    "android": [f"{v}.apk" for v in ("universal", "arm64-v8a", "armeabi-v7a", "x86", "x86_64", "tv-universal", "tv-arm64-v8a", "tv-armeabi-v7a")],
    "android-legacy": [f"android9-optimized-{abi}.apk" for abi in ("arm64-v8a", "armeabi-v7a")],
    "windows-legacy": [f"windows-legacy-{arch}-portable.zip" for arch in ("x86", "x64")],
    "routeros-arm64": ["routeros-arm64.tar"],
    "routeros-x86_64": ["routeros-x86_64.tar"],
}
for os_arch in ("windows-x64", "windows-x86", "linux-x64", "macos-arm64", "macos-x64"):
    GROUPS[os_arch + "-cli"] = [os_arch + "-cli.zip"]
    entries = [os_arch + "-portable.zip", os_arch + "-optional-cores.zip"]
    cores = ("sing-box", "usque") if os_arch == "windows-x86" else ("aether", "sing-box", "mihomo", "usque")
    entries.extend(f"{os_arch}-optional-{core}.zip" for core in cores)
    if os_arch.startswith("windows"):
        entries.append(os_arch + "-installer.exe")
    elif os_arch.startswith("macos"):
        entries.append(os_arch + ".dmg")
    else:
        entries.extend(os_arch + ext for ext in (".AppImage", ".AppImage.zsync", ".deb"))
    GROUPS[os_arch] = entries

MANIFESTS = {f"SHA256SUMS-{group}.txt": {PREFIX + suffix for suffix in suffixes} for group, suffixes in GROUPS.items()}
PACKAGES = set().union(*MANIFESTS.values())
WEBSITE = {name for name in PACKAGES if "-optional-" not in name or name.endswith("-optional-cores.zip")}
assert (len(PACKAGES), len(MANIFESTS), len(WEBSITE)) == (54, 15, 36)


class DownloadLinks(HTMLParser):
    def __init__(self):
        super().__init__()
        self.names = []

    def handle_starttag(self, tag, attrs):
        values = [value for key, value in attrs if key == "data-asset"]
        if values:
            if tag != "a" or len(values) != 1:
                raise ValueError("Invalid package link")
            name = PREFIX + values[0]
            urls = [value for key, value in attrs if key == "href"]
            expected = f"https://github.com/mcodersir/dicodePing/releases/download/v{VERSION}/{name}"
            if urls != [expected]:
                raise ValueError(f"Invalid package URL: {name}")
            self.names.append(name)


def require_website(page):
    parser = DownloadLinks()
    parser.feed(page.read_text(encoding="utf-8"))
    parser.close()
    if Counter(parser.names) != Counter(WEBSITE):
        raise ValueError("Release website is missing or duplicates exact package links")


def read_checksums(root):
    manifest_paths = {path.name: path for path in root.glob("SHA256SUMS-*.txt")}
    if manifest_paths.keys() != MANIFESTS.keys():
        raise ValueError(f"Unexpected checksum manifest names: {set(manifest_paths) ^ set(MANIFESTS)}")
    checksums = {}
    for name, path in manifest_paths.items():
        names = set()
        for line in path.read_text(encoding="utf-8-sig").splitlines():
            if not line.strip():
                continue
            match = re.fullmatch(r"([0-9a-fA-F]{64})\s+\*?([A-Za-z0-9][A-Za-z0-9._-]*)", line.strip())
            if not match or match[2] not in MANIFESTS[name] or match[2] in checksums:
                raise ValueError(f"Malformed, misplaced or duplicate package checksum: {name}")
            checksums[match[2]] = match[1].lower()
            names.add(match[2])
        if names != MANIFESTS[name]:
            raise ValueError(f"Incomplete package checksum groups: {name}")
    return checksums


def verify_local(root, checksums):
    actual = {p.name for p in root.iterdir()}
    if actual != PACKAGES | MANIFESTS.keys():
        raise ValueError(f"Unexpected staged files: {actual ^ (PACKAGES | MANIFESTS.keys())}")
    for name, expected in checksums.items():
        path = root / name
        if path.is_symlink() or not path.is_file() or path.stat().st_size <= 0:
            raise ValueError(f"Missing regular package: {name}")
        with path.open("rb") as stream:
            if file_digest(stream, "sha256").hexdigest() != expected:
                raise ValueError(f"Package checksum mismatch: {name}")


def verify_draft(release, checksum_root, checksums):
    if release.get("tag_name") != f"v{VERSION}" or release.get("draft") is not True or release.get("prerelease") is not False:
        raise ValueError("Wrong stable draft release")
    assets = release.get("assets", [])
    names = [a.get("name") for a in assets]
    if Counter(names) != Counter(PACKAGES | MANIFESTS.keys()):
        raise ValueError("Draft release does not contain exactly 69 distinct assets")
    for asset in assets:
        name = asset["name"]
        if name in MANIFESTS:
            with (checksum_root / name).open("rb") as stream:
                expected = file_digest(stream, "sha256").hexdigest()
        else:
            expected = checksums[name]
        if (asset.get("state") != "uploaded" or type(asset.get("size")) != int or asset["size"] <= 0
                or asset.get("digest") != "sha256:" + expected):
            raise ValueError(f"Published draft digest, size, or state mismatch: {name}")
