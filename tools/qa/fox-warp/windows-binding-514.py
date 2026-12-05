#!/usr/bin/env python3
"""Disposable 5.1.4 archive proof: never an input to release tooling."""
import hashlib
import importlib.util
import os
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
    shutil.copy2(pinned / "ServiceLib.dll", staged / "ServiceLib.dll")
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
    for name in (*TRIO.values(), "ServiceLib.dll"):
        if digest(extracted / name) != digest(expected[name]):
            raise ValueError("A binding file changed during the archive round-trip")
    if not (extracted / TRIO["LICENSE-Aether-AGPL.txt"]).stat().st_size:
        raise ValueError("Provider attribution missing")
    print("PASS exact Windows stage and QA ZIP, pin/sidecar/license/assembly round-trip")


if __name__ == "__main__":
    if len(sys.argv) != 2 or os.name != "nt" or os.environ.get("RUNNER_ENVIRONMENT") != "github-hosted":
        sys.exit("Run this only in the isolated hosted Windows proof job")
    raw = Path(sys.argv[1])
    root = raw.resolve(strict=True)
    temp = Path(os.environ["RUNNER_TEMP"]).resolve(strict=True)
    if root.parent != temp or not re.fullmatch(r"dicode-warp-binding-514-[0-9a-f]{32}", root.name) or is_redirected(raw):
        sys.exit("Refusing to use a non-disposable proof directory")
    prove(root)
