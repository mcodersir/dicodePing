#!/usr/bin/env python3
"""Check that the standalone installer QA fixture is absent from preflight APKs."""
import argparse
import pathlib
import re
import shutil
import struct
import subprocess
import sys
import tempfile
import zipfile

EXPECTED = {
    **{f"DicodePing-5.1.4-{abi}.apk": "ir.dicode.ping.fdroid"
       for abi in ("universal", "arm64-v8a", "armeabi-v7a", "x86_64", "x86")},
    **{f"DicodePing-5.1.4-tv-{abi}.apk": "ir.dicode.ping.tv"
       for abi in ("universal", "arm64-v8a", "armeabi-v7a")},
}
DEX_NAME = re.compile(r"classes([2-9]|[1-9][0-9]+)?\.dex\Z")
DESCRIPTOR = re.compile(rb"\s*Class descriptor\s*:\s*'(L[^'\r\n]+;)'\s*")
FIXTURE = b"Lir/dicode/installprobe/"
DEX_LIMIT = 128 * 1024 * 1024
REPORT_LIMIT = 256 * 1024 * 1024


def check_badging(output, expected):
    packages = [line for line in output.splitlines() if line.startswith("package:")]
    if (len(packages) != 1
            or re.findall(r"\bname='([^']*)'", packages[0]) != [expected]
            or re.search(r"\bsplit=", packages[0])
            or re.search(r"(?m)^\s*application-debuggable\b", output)):
        raise ValueError("unexpected, split, or debuggable APK identity")


def dex_members(archive):
    entries = archive.infolist()
    if len({item.filename for item in entries}) != len(entries):
        raise ValueError("duplicate APK member")
    by_number = {}
    for item in entries:
        if item.is_dir() or not item.filename.lower().endswith(".dex"):
            continue
        match = DEX_NAME.fullmatch(item.filename)
        if not match or not 112 <= item.file_size <= DEX_LIMIT:
            raise ValueError("unsupported APK DEX member")
        number = int(match[1]) if match[1] else 1
        by_number[number] = item
    if not by_number or sorted(by_number) != list(range(1, len(by_number) + 1)):
        raise ValueError("missing or noncontiguous APK DEX members")
    return [by_number[n] for n in range(1, len(by_number) + 1)]


def class_count(header, size):
    if (len(header) != 112 or not re.fullmatch(rb"dex\n03[5-9]\x00|dex\n040\x00", header[:8])
            or struct.unpack_from("<III", header, 32) != (size, 112, 0x12345678)):
        raise ValueError("invalid or unsupported DEX header")
    count, offset = struct.unpack_from("<II", header, 96)
    if not (0 < count <= 65536 and 112 <= offset <= size - count * 32):
        raise ValueError("invalid DEX class table")
    return count


def check_descriptors(lines, expected):
    descriptors = set()
    for line in lines:
        if not line.lstrip().startswith(b"Class descriptor"):
            continue
        match = DESCRIPTOR.fullmatch(line)
        if not match or match[1] in descriptors:
            raise ValueError("malformed or duplicate DEX class report")
        if match[1].startswith(FIXTURE):
            raise ValueError("QA fixture class is present in product APK")
        descriptors.add(match[1])
    if len(descriptors) != expected:
        raise ValueError("incomplete DEX class report")


def verify_apk(apk, expected, tools, scratch):
    badging = subprocess.run(
        [tools / "aapt2", "dump", "badging", apk], check=True,
        stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, text=True, timeout=30,
    )
    check_badging(badging.stdout, expected)
    dex = scratch / "classes.dex"
    with zipfile.ZipFile(apk) as archive:
        members = dex_members(archive)
        for item in members:
            with archive.open(item) as source, dex.open("wb") as target:
                header = source.read(112)
                expected_count = class_count(header, item.file_size)
                target.write(header)
                shutil.copyfileobj(source, target)
            with tempfile.TemporaryFile(dir=scratch) as report:
                subprocess.run([tools / "dexdump", "-n", "-l", "plain", dex],
                               check=True, stdout=report, stderr=subprocess.DEVNULL, timeout=120)
                if not 0 < report.tell() <= REPORT_LIMIT:
                    raise ValueError("missing or oversized DEX class report")
                report.seek(0)
                check_descriptors(report, expected_count)
    return len(members)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--tools", required=True, type=pathlib.Path)
    parser.add_argument("--directory", required=True, type=pathlib.Path)
    args = parser.parse_args()
    try:
        apks = {apk.name: apk for apk in args.directory.glob("*.apk")}
        if set(apks) != set(EXPECTED) or any(not p.is_file() or p.is_symlink() for p in apks.values()):
            raise ValueError("expected exactly eight regular phone and TV APKs")
        with tempfile.TemporaryDirectory() as work:
            dex_count = sum(verify_apk(apks[name], package, args.tools, pathlib.Path(work))
                            for name, package in EXPECTED.items())
    except ValueError:
        # Only fixed verifier messages are safe to print. Some exceptions from
        # library parsers also derive from ValueError, so do not forward str(exc).
        print("Android fixture absence proof failed: invalid identity or DEX evidence.", file=sys.stderr)
        return 2
    except (OSError, EOFError, RuntimeError, subprocess.SubprocessError, zipfile.BadZipFile):
        print("Android fixture absence proof failed: APK or SDK tooling unavailable.", file=sys.stderr)
        return 2
    print(f"PASS: eight non-debuggable product APKs; no installer fixture class in {dex_count} DEX files.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
