#!/usr/bin/env python3
"""Disposable 5.1.4 archive proof: never an input to release tooling."""
import hashlib
import importlib.util
import os
import mmap
import struct
import zlib
from pathlib import Path
import re
import shutil
import stat
import sys
import zipfile

SCRIPTS = Path(__file__).resolve().parents[3] / "scripts"
sys.path.insert(0, str(SCRIPTS))
from desktop_package_policy import OWNED_PIN, OWNED_PROVIDER, verify_tree

TRIO = {
    "owned-warp.sha256": OWNED_PIN,
    "dicode-fox-owned-provider.exe": OWNED_PROVIDER,
    "LICENSE-Aether-AGPL.txt": "bin/fox/LICENSE-Aether-AGPL.txt",
}


# .NET 10 apphost marker, v6 manifest and FileEntry from dotnet/runtime v10.0.0:
# src/native/corehost/apphost/bundle_marker.cpp and
# src/installer/managed/Microsoft.NET.HostModel/Bundle/{Manifest,FileEntry}.cs.
MARKER = bytes.fromhex("8b1202b96a612038727b930214d7a03213f5b9e6efae3318ee3b2dce24b36aae")
APP = "DicodePing.exe"
DLL = "ServiceLib.dll"
MAX_DLL = 32 * 1024 * 1024


def service_lib(data):
    marker = data.find(MARKER)
    if data[:2] != b"MZ" or marker < 8 or data.find(MARKER, marker + 1) != -1:
        raise ValueError("Missing or ambiguous .NET bundle marker")
    header, = struct.unpack_from("<Q", data, marker - 8)
    if not marker + len(MARKER) <= header <= len(data) - 12:
        raise ValueError("Invalid .NET bundle header offset")
    pos = header

    def read(length):
        nonlocal pos
        if pos + length > len(data):
            raise ValueError("Truncated bundle manifest")
        result = data[pos:pos + length]
        pos += length
        return result

    def string():
        length = 0
        for shift in range(0, 14, 7):
            item = read(1)[0]
            length |= (item & 127) << shift
            if item < 128:
                if length < 1 or length > 4096 or (shift and length < 128):
                    raise ValueError("Invalid bundle string length")
                return read(length).decode("utf-8")
        raise ValueError("Unsupported bundle string length")

    major, minor, count = struct.unpack("<III", read(12))
    if (major, minor) != (6, 0) or not 1 <= count <= 4096:
        raise ValueError("Unsupported bundle manifest")
    string()
    read(40)
    found = None
    for _ in range(count):
        start, size, compressed, kind = struct.unpack("<QQQB", read(25))
        name = string()
        if name.replace("\\", "/").rsplit("/", 1)[-1].casefold() != DLL.casefold():
            continue
        if (found is not None or name != DLL or kind != 1 or
                not 0 < size <= MAX_DLL or compressed > size or
                not marker + len(MARKER) <= start < start + (compressed or size) <= header):
            raise ValueError("Invalid or ambiguous embedded ServiceLib entry")
        found = (start, size, compressed)
    if found is None:
        raise ValueError("ServiceLib is not embedded")
    start, size, compressed = found
    payload = data[start:start + (compressed or size)]
    if compressed:
        reader = zlib.decompressobj(wbits=-15)
        payload = reader.decompress(payload, size + 1)
        if not reader.eof or reader.unused_data or reader.unconsumed_tail:
            raise ValueError("Invalid compressed ServiceLib entry")
    if len(payload) != size or payload[:2] != b"MZ":
        raise ValueError("Invalid embedded ServiceLib image")
    return payload


def read_service_lib(path):
    if not path.is_file() or is_redirected(path):
        raise ValueError("Expected a regular apphost file")
    with path.open("rb") as stream, mmap.mmap(stream.fileno(), 0, access=mmap.ACCESS_READ) as data:
        return service_lib(data)


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def is_redirected(path):
    return path.is_symlink() or bool(
        getattr(path.lstat(), "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT
    )


def inside(parent, path):
    return path.resolve(strict=True).is_relative_to(parent) and not is_redirected(path)


def prove(root):
    unowned, native, pinned = (root / name for name in ("unowned", "native", "pinned"))
    if not all(inside(root, path) for path in (unowned, native, pinned)):
        raise ValueError("Proof inputs must be inside the disposable directory")
    for folder in (unowned, native, pinned):
        if any(is_redirected(path) for path in folder.rglob("*")):
            raise ValueError("Proof input includes a symlink or reparse point")
    provider = native / "dicode-fox-owned-provider.exe"
    pin = digest(provider)
    verify_tree(unowned, "windows-x64", "desktop", optimized=True)
    spec = importlib.util.spec_from_file_location("dicode_package", SCRIPTS / "package-desktop.py")
    package = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(package)
    staged = root / "qa-pinned"
    shutil.copytree(unowned, staged)
    # Keep the actual pinned single-file executable, not an unshipped sidecar.
    original_lib = read_service_lib(unowned / APP)
    pinned_lib = read_service_lib(pinned / APP)
    if original_lib == pinned_lib or (staged / DLL).exists():
        raise ValueError("Expected distinct embedded builds with no ServiceLib sidecar")
    shutil.copy2(pinned / APP, staged / APP)
    for filename, relative in TRIO.items():
        dest = staged / relative
        if dest.exists():
            raise ValueError("Owned fixture path unexpectedly occupied")
        shutil.copy2(native / filename, dest)

    archive = root / "qa-only-windows-514-warp-proof.zip"
    package.package(staged, archive, windows=True, platform="windows-x64", owned_shasum=pin)
    extracted = root / "qa-roundtrip"
    expected = {p.relative_to(staged).as_posix(): p for p in staged.rglob("*") if p.is_file()}
    with zipfile.ZipFile(archive) as bundle:
        names = bundle.namelist()
        if len(names) != len(expected) or set(names) != set(expected):
            raise ValueError("The archive does not round-trip the exact staged file set")
        bundle.extractall(extracted)
    verify_tree(extracted, "windows-x64", "desktop", optimized=True, owned_shasum=pin)
    for name in (*TRIO.values(), APP):
        if digest(extracted / name) != digest(expected[name]):
            raise ValueError("A binding file changed during the archive round-trip")
    if not (extracted / TRIO["LICENSE-Aether-AGPL.txt"]).stat().st_size:
        raise ValueError("Provider attribution missing")
    if read_service_lib(extracted / APP) != pinned_lib:
        raise ValueError("Embedded assembly did not survive the archive round-trip")
    print("PASS exact Windows single-file stage and QA ZIP, embedded assembly and provider round-trip")


if __name__ == "__main__":
    if os.name != "nt" or os.environ.get("RUNNER_ENVIRONMENT") != "github-hosted":
        sys.exit("Run this only in the isolated hosted Windows proof job")
    if len(sys.argv) not in (2, 4):
        sys.exit("Invalid proof operation")
    raw = Path(sys.argv[1])
    root = raw.resolve(strict=True)
    temp = Path(os.environ["RUNNER_TEMP"]).resolve(strict=True)
    if root.parent != temp or not re.fullmatch(r"dicode-warp-binding-514-[0-9a-f]{32}", root.name) or is_redirected(raw):
        sys.exit("Refusing to use a non-disposable proof directory")
    if len(sys.argv) == 2:
        prove(root)
    else:
        app = Path(sys.argv[2])
        allowed = {root / "qa-roundtrip" / APP, Path(os.environ["ProgramFiles"]) / "DicodePing" / APP}
        output = root / "probe-servicelib.dll"
        if app.resolve(strict=True) not in allowed or sys.argv[3] != "extract":
            sys.exit("Unapproved single-file proof input")
        if output.exists() and is_redirected(output):
            sys.exit("Unapproved single-file proof destination")
        output.write_bytes(read_service_lib(app))
