#!/usr/bin/env python3
"""Bind a disposable 5.1.4 ARM64+Universal WARP payload to reviewed QA inputs.

This container proof is not an official package, APK signer check, network test,
CI provenance attestation, or permission to widen the production stage guard.
"""
import argparse
import hashlib
import json
from pathlib import Path, PurePosixPath
import re
import stat
import sys
import zipfile

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parents[3] / "scripts"))
from stage_android_owned_provider import (
    ASSET, MAX_PROVIDER_SIZE, NATIVE_ENTRY, STAGED_LIBRARY, manifest_bytes, validate_payload,
)

BASE = "DicodePing-5.1.4-"
MAIN = {BASE + variant + ".apk" for variant in (
    "universal", "arm64-v8a", "armeabi-v7a", "x86", "x86_64", "tv-universal",
    "tv-arm64-v8a", "tv-armeabi-v7a",
)}
QUALIFIED_SHAPES = {BASE + variant + ".apk" for variant in ("universal", "arm64-v8a")}
LEGACY = BASE + "android9-optimized-arm64-v8a.apk"
LICENSE = "assets/dicode/fox-owned-entry/LICENSE-Aether-AGPL.txt"
PROVIDER_ENTRIES = {NATIVE_ENTRY, "assets/" + ASSET, LICENSE}
SHA1 = re.compile(r"[0-9a-f]{40}")
SHA256 = re.compile(r"[0-9a-f]{64}")
V1 = re.compile(r"META-INF/(?:MANIFEST\.MF|[A-Za-z0-9_-]{1,32}\.(?:SF|RSA|DSA|EC))")


def regular(path, limit):
    details = path.lstat()
    if not stat.S_ISREG(details.st_mode) or details.st_nlink != 1 or not 1 <= details.st_size <= limit:
        raise ValueError(f"{path.name}: expected a bounded regular file")
    return path


def file_hash(path):
    with regular(path, 512 * 1024 * 1024).open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def proof_json(data, *, receipt_pin, source_sha, provider_pin):
    if (not SHA256.fullmatch(receipt_pin) or hashlib.sha256(data).hexdigest() != receipt_pin
        or not SHA1.fullmatch(source_sha) or not SHA256.fullmatch(provider_pin)):
        raise ValueError("reviewed receipt digest, source SHA, and provider digest are all required")

    def unique(pairs):
        result = {}
        for name, value in pairs:
            if name in result:
                raise ValueError(f"duplicate receipt key: {name}")
            result[name] = value
        return result

    receipt = json.loads(data, object_pairs_hook=unique)
    if type(receipt) is not dict or set(receipt) != {
        "source_sha", "scope", "version", "provider_sha256", "license_sha256", "ordinary", "shaped", "legacy",
    } or (receipt["source_sha"], receipt["scope"], receipt["version"], receipt["provider_sha256"]
           ) != (source_sha, "disposable-no-publication", "5.1.4", provider_pin):
        raise ValueError("receipt does not bind the exact disposable 5.1.4 inputs")
    values = [receipt["license_sha256"], receipt["legacy"]]
    for key in ("ordinary", "shaped"):
        if type(receipt[key]) is not dict or set(receipt[key]) != MAIN:
            raise ValueError(f"{key} receipt must cover the exact eight APKs")
        values += list(receipt[key].values())
    if not all(type(value) is str and SHA256.fullmatch(value) for value in values):
        raise ValueError("non-canonical receipt input digest")
    return receipt


def zip_index(archive):
    result = {}
    seen = set()
    for entry in archive.infolist():
        name = entry.filename
        if (
            name in seen or name != entry.orig_filename or "\\" in name
            or PurePosixPath(name).is_absolute() or any(piece in {"", ".", ".."} for piece in name.rstrip("/").split("/"))
            or stat.S_ISLNK(entry.external_attr >> 16) or entry.flag_bits & 1
        ):
            raise ValueError(f"unsafe or duplicate APK member: {name}")
        seen.add(name)
        if entry.is_dir():
            if marker(name):
                raise ValueError(f"unexpected provider directory: {name}")
            continue
        result[name] = entry
    return result


def marker(name):
    name = name.lower()
    return any(indicator in name for indicator in (
        "fox-owned-entry", "fox_owned_entry", "dicode-fox-owned-provider", "owned-warp.sha256",
    ))


def member_hash(archive, entry):
    with archive.open(entry) as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def compare(ordinary, shaped, *, expected, provider_pin, license_data):
    before, after = zip_index(ordinary), zip_index(shaped)
    if any(marker(name) for name in before):
        raise ValueError("ordinary reference already contains owned WARP material")
    wanted = PROVIDER_ENTRIES if expected else set()
    if {name for name in after if marker(name)} != wanted:
        raise ValueError("unexpected provider presence, ABI, or duplicate provider identity")
    ordinary_payload = {name for name in before if not V1.fullmatch(name)}
    shaped_payload = {name for name in after if name not in wanted and not V1.fullmatch(name)}
    if ordinary_payload != shaped_payload:
        raise ValueError("owned WARP changed non-provider member names")
    for name in sorted(ordinary_payload):
        if (before[name].file_size != after[name].file_size
            or member_hash(ordinary, before[name]) != member_hash(shaped, after[name])):
            raise ValueError(f"owned WARP changed non-provider member bytes: {name}")
    if expected:
        if not 0 < after[NATIVE_ENTRY].file_size <= MAX_PROVIDER_SIZE:
            raise ValueError("invalid provider member length")
        validate_payload(shaped.read(NATIVE_ENTRY), provider_pin)
        for name, wanted_bytes in {"assets/" + ASSET: manifest_bytes(provider_pin), LICENSE: license_data}.items():
            if after[name].file_size != len(wanted_bytes) or shaped.read(name) != wanted_bytes:
                raise ValueError(f"packaged provider stage content changed: {name}")


def directory(path):
    if not stat.S_ISDIR(path.lstat().st_mode) or {item.name for item in path.iterdir()} != MAIN:
        raise ValueError("normalized package directory must have exactly the eight 5.1.4 APKs")
    return path


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("ordinary", "shaped", "legacy", "reviewed-stage", "receipt"):
        parser.add_argument("--" + name, type=Path, required=True)
    for name in ("source-sha", "provider-pin", "receipt-pin"):
        parser.add_argument("--" + name, required=True)
    args = parser.parse_args()
    try:
        receipt = proof_json(regular(args.receipt, 64 * 1024).read_bytes(), receipt_pin=args.receipt_pin,
                             source_sha=args.source_sha, provider_pin=args.provider_pin)
        ordinary, shaped = directory(args.ordinary), directory(args.shaped)
        if ordinary.resolve() == shaped.resolve() or args.legacy.name != LEGACY:
            raise ValueError("separate ordinary and shaped matrices and exact legacy APK are required")
        if file_hash(args.legacy) != receipt["legacy"]:
            raise ValueError("legacy QA APK differs from independently reviewed input")
        with zipfile.ZipFile(args.legacy) as legacy:
            if any(marker(name) for name in zip_index(legacy)):
                raise ValueError("legacy Android 9 APK contains unsupported owned WARP material")

        stage = args.reviewed_stage
        license_data = regular(stage / LICENSE, 1024 * 1024).read_bytes()
        if hashlib.sha256(license_data).hexdigest() != receipt["license_sha256"]:
            raise ValueError("provider licence differs from independently reviewed stage")
        validate_payload(regular(stage / STAGED_LIBRARY, MAX_PROVIDER_SIZE).read_bytes(), args.provider_pin)
        expected = manifest_bytes(args.provider_pin)
        if regular(stage / ("assets/" + ASSET), 1024).read_bytes() != expected:
            raise ValueError("staged provider allowlist differs from the reviewed digest")
        for name in sorted(MAIN):
            base, variant = ordinary / name, shaped / name
            if (file_hash(base), file_hash(variant)) != (receipt["ordinary"][name], receipt["shaped"][name]):
                raise ValueError(f"{name}: APK does not match independently reviewed input hashes")
            with zipfile.ZipFile(base) as old, zipfile.ZipFile(variant) as new:
                compare(old, new, expected=name in QUALIFIED_SHAPES,
                        provider_pin=args.provider_pin, license_data=license_data)
    except (OSError, ValueError, zipfile.BadZipFile) as error:
        parser.exit(1, f"Android WARP shape verification failed: {error}\n")
    print("PASS exact reviewed only ARM64+Universal owned WARP payloads; other phone, TV, and legacy APKs exclude it.")
    print("Container evidence only: no official signing, Android runtime, or publication authorization.")


if __name__ == "__main__":
    main()
