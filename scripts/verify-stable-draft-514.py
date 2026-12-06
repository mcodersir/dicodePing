#!/usr/bin/env python3
"""Read-only comparison of local 5.1.4 bytes and saved stable draft metadata.

The approved digest, source SHA, GitHub evidence and bootstrapped Android SDK
must come from a separately trusted release process. This tool cannot grant
publication approval, attest CI provenance, or verify desktop code signing.
"""
import argparse
import hashlib
import importlib.util
import json
from pathlib import Path
import re
import stat
import subprocess
import sys

sys.dont_write_bytecode = True

VERSION = "5.1.4"
TAG = f"v{VERSION}"
PREFIX = f"DicodePing-{VERSION}-"
BASE = f"https://github.com/mcodersir/dicodePing/releases/download/{TAG}/"
CHECKSUMS = "SHA256SUMS.txt"
HEX40 = re.compile(r"[0-9a-f]{40}")
HEX64 = re.compile(r"[0-9a-f]{64}")
CORE_SCRIPTS = Path(__file__).resolve().parent


def sibling(filename):
    spec = importlib.util.spec_from_file_location(filename, CORE_SCRIPTS / filename)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def load_object(data):
    def pairs(items):
        result = {}
        for key, value in items:
            if key in result:
                raise ValueError(f"duplicate JSON key: {key}")
            result[key] = value
        return result

    result = json.loads(data, object_pairs_hook=pairs)
    if type(result) is not dict:
        raise ValueError("JSON root must be an object")
    return result


def allowed_inventory(inventory):
    """Reuse the existing QA catalogue without treating its coverage as provenance."""
    required = {name: (row["role"], row["arch"]) for lane in inventory.values()
                for name, row in lane["packages"].items()}
    # Android 9 must be separately authenticated; it is not one of the modern APKs.
    required[PREFIX + "android9-optimized-arm64-v8a.apk"] = ("android-legacy", "arm64-v8a")
    add_ons = {PREFIX + f"android-aether-{arch}.apk": ("android-optional-core", arch)
               for arch in ("arm64-v8a", "armeabi-v7a", "x86_64")}
    required[CHECKSUMS] = ("checksums", "none")
    return required, add_ons


def reviewed_inventory(data, digest, commit, inventory):
    if not HEX64.fullmatch(digest) or hashlib.sha256(data).hexdigest() != digest:
        raise ValueError("candidate approval manifest does not match the reviewed SHA-256")
    if not HEX40.fullmatch(commit):
        raise ValueError("source SHA must be exact")
    document = load_object(data)
    if set(document) != {"repository", "source_sha", "tag", "prerelease", "assets"} or (
        document["repository"] != "mcodersir/dicodePing" or document["source_sha"] != commit
        or document["tag"] != TAG or document["prerelease"] is not False
        or type(document["assets"]) is not list
    ):
        raise ValueError("approval manifest must bind the exact stable release and source")
    required, add_ons = allowed_inventory(inventory)
    rows = {}
    for entry in document["assets"]:
        if type(entry) is not dict or set(entry) != {"name", "role", "arch", "size", "sha256"}:
            raise ValueError("malformed asset approval entry")
        name, size, sha = (entry[key] for key in ("name", "size", "sha256"))
        if type(name) is not str or name in rows or type(size) is not int or size < 1:
            raise ValueError("duplicate or malformed approved asset")
        if name == CHECKSUMS and size > 256 * 1024:
            raise ValueError("release checksum list exceeds the supported bound")
        if type(sha) is not str or not HEX64.fullmatch(sha):
            raise ValueError(f"malformed approved digest: {name}")
        expected = required.get(name) or add_ons.get(name)
        if expected != (entry["role"], entry["arch"]):
            raise ValueError(f"unrecognized filename, role, or architecture: {name}")
        rows[name] = entry
    if not required.keys() <= rows.keys():
        raise ValueError(f"missing reviewed required assets: {sorted(required.keys() - rows.keys())}")
    if add_ons.keys() & rows.keys() and not add_ons.keys() <= rows.keys():
        raise ValueError("optional Android Aether must be approved as a complete ABI group")
    return rows


def verify_draft(draft, rows, commit):
    if type(draft.get("id")) is not int or draft["id"] < 1 or (
        draft.get("url") != f"https://api.github.com/repos/mcodersir/dicodePing/releases/{draft['id']}"
        or draft.get("tag_name") != TAG or draft.get("target_commitish") != commit
        or draft.get("draft") is not True or draft.get("prerelease") is not False
        or not isinstance(draft.get("assets"), list)
    ):
        raise ValueError("saved metadata is not the exact stable draft for the approved source")
    seen = set()
    for asset in draft["assets"]:
        if type(asset) is not dict or type(asset.get("name")) is not str:
            raise ValueError("invalid saved draft asset")
        name = asset["name"]
        row = rows.get(name)
        if name in seen or not row:
            raise ValueError(f"duplicate or unexpected draft asset: {name}")
        if (type(asset.get("size")) is not int or asset["size"] != row["size"]
            or asset.get("state") != "uploaded" or asset.get("digest") != "sha256:" + row["sha256"]
            or asset.get("browser_download_url") != BASE + name):
            raise ValueError(f"draft asset metadata does not match approval: {name}")
        seen.add(name)
    if seen != set(rows):
        raise ValueError("saved draft does not contain every approved asset")


def verify_files(directory, rows):
    if not stat.S_ISDIR(directory.lstat().st_mode):
        raise ValueError("asset directory must be a real frozen directory")
    if {path.name for path in directory.iterdir()} != set(rows):
        raise ValueError("local asset filenames differ from the approved inventory")
    for name, row in rows.items():
        path = directory / name
        info = path.lstat()
        if not stat.S_ISREG(info.st_mode) or info.st_nlink != 1 or info.st_size != row["size"]:
            raise ValueError(f"local asset is not an expected standalone file: {name}")
        with path.open("rb") as stream:
            if hashlib.file_digest(stream, "sha256").hexdigest() != row["sha256"]:
                raise ValueError(f"local asset hash mismatch: {name}")
    checks = {}
    for line in (directory / CHECKSUMS).read_text(encoding="utf-8-sig").splitlines():
        match = re.fullmatch(r"([0-9a-f]{64}) [ *]([A-Za-z0-9._-]+)", line)
        if not match or match[2] in checks:
            raise ValueError("invalid or duplicate released checksum row")
        checks[match[2]] = match[1]
    if checks != {name: row["sha256"] for name, row in rows.items() if name != CHECKSUMS}:
        raise ValueError("released checksums do not cover the exact approved payloads")


def verify_checkout(checkout, commit):
    def git(*args):
        return subprocess.run(
            ["git", "--no-optional-locks", "-c", "core.fsmonitor=false", "-C", str(checkout), *args],
            check=True, stdout=subprocess.PIPE,
        ).stdout

    if git("rev-parse", "--verify", "HEAD^{commit}").strip().decode("ascii") != commit:
        raise ValueError("checkout differs from the approved source SHA")
    if git("status", "--porcelain=v1", "--untracked-files=all", "--ignore-submodules=none"):
        raise ValueError("checkout is not clean")


def read_evidence(path):
    info = path.lstat()
    if not stat.S_ISREG(info.st_mode) or info.st_size > 1024 * 1024:
        raise ValueError("evidence must be a regular JSON file no larger than 1 MiB")
    return path.read_bytes()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("approval-manifest", "saved-draft", "assets", "checkout", "apksigner"):
        parser.add_argument("--" + name, type=Path, required=True)
    parser.add_argument("--approved-sha256", required=True)
    parser.add_argument("--source-sha", required=True)
    args = parser.parse_args()
    try:
        checkout = args.checkout.resolve(strict=True)
        if CORE_SCRIPTS != checkout / "scripts" or args.assets.resolve().is_relative_to(checkout):
            raise ValueError("use the exact checkout guard and keep candidate files outside it")
        verify_checkout(checkout, args.source_sha)
        rows = reviewed_inventory(read_evidence(args.approval_manifest), args.approved_sha256,
                                  args.source_sha, sibling("stage-release-candidate-514.py").inventory())
        verify_draft(load_object(read_evidence(args.saved_draft)), rows, args.source_sha)
        verify_files(args.assets, rows)
        verifier = sibling("verify-uploaded-apk-signatures.py")
        for name in sorted(name for name in rows if name.endswith(".apk")):
            verifier.verify_signature(args.apksigner.resolve(strict=True), args.assets / name)
    except (ValueError, OSError, subprocess.SubprocessError) as error:
        parser.exit(1, f"draft evidence mismatch: {error}\n")
    print("PASS draft metadata, local bytes, release checksums and pinned APK certificate agree.")
    print("No publication authorization, CI provenance, or live Pages proof was granted.")


if __name__ == "__main__":
    main()
