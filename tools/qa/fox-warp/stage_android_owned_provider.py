#!/usr/bin/env python3
"""Stage and verify the dormant Fox-owned Android provider, outside the app tree."""

import argparse
import hashlib
import hmac
import json
import pathlib
import re
import stat
import subprocess
import sys
import tempfile
import zipfile

from verify_android_owned_provider import API, check_elf

ABI = "arm64-v8a"
INPUT = "dicode-fox-owned-provider"
LIBRARY = "libdicode_fox_owned_entry.so"
NATIVE_ENTRY = f"lib/{ABI}/{LIBRARY}"
ASSET = "dicode/fox-owned-entry/allowlist-v1.json"
STAGED_LIBRARY = pathlib.Path("jniLibs", ABI, LIBRARY)
STAGED_ALLOWLIST = pathlib.Path("assets", ASSET)
MAX_PROVIDER_SIZE = 64 * 1024 * 1024
MAX_ALLOWLIST_SIZE = 1024


def digest_for(abi: str, expected_digest: str) -> str:
    if abi != ABI:
        raise ValueError(f"Only {ABI} has a qualified Android provider binary contract")
    if not re.fullmatch(r"[a-f0-9]{64}", expected_digest):
        raise ValueError("An explicit, independently reviewed lowercase SHA-256 pin is required")
    return expected_digest


def manifest_bytes(expected_digest: str) -> bytes:
    return (json.dumps({
        "schema": 1,
        "providers": {ABI: {"api": API, "file": LIBRARY, "sha256": expected_digest}},
    }, sort_keys=True, separators=(",", ":")) + "\n").encode("ascii")


def validate_payload(data: bytes, pin: str) -> None:
    if len(data) > MAX_PROVIDER_SIZE:
        raise ValueError("Provider exceeds staging size limit")
    if not hmac.compare_digest(hashlib.sha256(data).hexdigest(), pin):
        raise ValueError("Provider SHA-256 does not match the reviewed pin")
    check_elf(data)


def verify_native_imports(path: pathlib.Path, llvm_root: pathlib.Path) -> None:
    verifier = pathlib.Path(__file__).with_name("verify_android_owned_provider.py")
    subprocess.run([sys.executable, verifier, path, llvm_root], check=True, timeout=100)


def stage(provider: pathlib.Path, abi: str, pin: str, llvm_root: pathlib.Path,
          output: pathlib.Path) -> None:
    pin = digest_for(abi, pin)
    if provider.name != INPUT or provider.is_symlink() or not provider.is_file():
        raise ValueError(f"Provider must be the regular upstream executable named {INPUT}")
    if output.exists() or output.is_symlink():
        raise ValueError("Refusing to overwrite an existing staging directory")
    with provider.open("rb") as source:
        data = source.read(MAX_PROVIDER_SIZE + 1)
    validate_payload(data, pin)

    # Validate exactly the bytes to be exposed, not a second read of the input.
    with tempfile.TemporaryDirectory(prefix="fox-owned-android-", dir=output.parent) as temp:
        prepared = pathlib.Path(temp, "qualified")
        library = prepared / STAGED_LIBRARY
        library.parent.mkdir(parents=True)
        library.write_bytes(data)
        library.chmod(0o755)
        verify_native_imports(library, llvm_root)
        allowlist = prepared / STAGED_ALLOWLIST
        allowlist.parent.mkdir(parents=True)
        allowlist.write_bytes(manifest_bytes(pin))
        prepared.rename(output)


def verify_apk(apk: pathlib.Path, abi: str, pin: str) -> None:
    pin = digest_for(abi, pin)
    with zipfile.ZipFile(apk) as archive:
        native, asset = [], []
        for entry in archive.infolist():
            name = entry.filename
            path = pathlib.PurePosixPath(name)
            if path.name in (INPUT, LIBRARY):
                native.append(entry)
            if path.name == "allowlist-v1.json" and "fox-owned-entry" in path.parts:
                asset.append(entry)
        if [i.filename for i in native] != [NATIVE_ENTRY]:
            raise ValueError("APK must contain exactly one correctly named provider at the approved ABI")
        if [i.filename for i in asset] != [f"assets/{ASSET}"]:
            raise ValueError("APK must contain one canonical provider allowlist asset")
        for entry, max_size in ((native[0], MAX_PROVIDER_SIZE), (asset[0], MAX_ALLOWLIST_SIZE)):
            if entry.is_dir() or stat.S_ISLNK(entry.external_attr >> 16) or entry.file_size > max_size:
                raise ValueError("APK provider entry is not a bounded regular file")
        if archive.read(asset[0]) != manifest_bytes(pin):
            raise ValueError("APK provider allowlist differs from the reviewed build metadata")
        validate_payload(archive.read(native[0]), pin)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    pack = commands.add_parser("stage")
    pack.add_argument("provider", type=pathlib.Path)
    pack.add_argument("llvm_root", type=pathlib.Path)
    pack.add_argument("output", type=pathlib.Path)
    verify = commands.add_parser("verify-apk")
    verify.add_argument("apk", type=pathlib.Path)
    for command in (pack, verify):
        command.add_argument("--abi", required=True)
        command.add_argument("--sha256", required=True)
    args = parser.parse_args()
    try:
        if args.command == "stage":
            stage(args.provider, args.abi, args.sha256, args.llvm_root, args.output)
        else:
            verify_apk(args.apk, args.abi, args.sha256)
    except (OSError, ValueError, subprocess.SubprocessError, zipfile.BadZipFile) as error:
        parser.exit(1, f"Provider packaging verification failed: {error}\n")


if __name__ == "__main__":
    main()
