#!/usr/bin/env python3
"""Archive the optional desktop engines and generate a smaller portable edition."""

import argparse
import hashlib
import pathlib
import shutil
import subprocess
import tempfile
import zipfile

CORE_FOLDERS = {"aether": "aether", "sing_box": "sing-box", "mihomo": "mihomo"}


def archive_tree(source, archive, root):
    with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as output:
        for directory in source:
            for file in sorted(directory.rglob("*")):
                if file.is_file():
                    output.write(file, file.relative_to(root))


parser = argparse.ArgumentParser()
parser.add_argument("--platform", required=True, choices=["windows-x64", "linux-x64", "macos-x64", "macos-arm64"])
parser.add_argument("--version", required=True)
args = parser.parse_args()
dist = pathlib.Path("dist")
prefix = f"DicodePing-{args.version}-{args.platform}"
is_mac = args.platform.startswith("macos")
is_windows = args.platform.startswith("windows")
full = dist / "app-bundle" if is_mac else pathlib.Path("publish")
bin_path = pathlib.Path("DicodePing.app/Contents/MacOS/bin") if is_mac else pathlib.Path("bin")
optional = tuple(full / bin_path / name for name in CORE_FOLDERS)
for directory in optional:
    if not directory.is_dir() or not any(directory.iterdir()):
        raise RuntimeError(f"Optional runtime absent from the complete package: {directory}")

runtime_pack = dist / f"{prefix}-optional-cores.zip"
archive_tree(optional, runtime_pack, full / bin_path)
individual_packs = []
for folder, slug in CORE_FOLDERS.items():
    archive = dist / f"{prefix}-optional-{slug}.zip"
    archive_tree((full / bin_path / folder,), archive, full / bin_path)
    individual_packs.append(archive)
portable = dist / f"{prefix}-optimized.zip"
executable = ".exe" if is_windows else ""
with tempfile.TemporaryDirectory(prefix="dicode-optimized-") as directory:
    optimized = pathlib.Path(directory) / "build"
    shutil.copytree(full, optimized)
    for name in CORE_FOLDERS:
        shutil.rmtree(optimized / bin_path / name)
    for required in ("fox/dicode-fox", "xray/xray"):
        if not (optimized / bin_path / (required + executable)).is_file():
            raise RuntimeError(f"Required optimized core is missing: {required}")
    if is_mac:
        app = optimized / "DicodePing.app"
        subprocess.run(["codesign", "--force", "--deep", "--sign", "-", str(app)], check=True)
        subprocess.run(["codesign", "--verify", "--deep", "--strict", str(app)], check=True)
    with zipfile.ZipFile(portable, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as output:
        for file in sorted(optimized.rglob("*")):
            if file.is_file():
                output.write(file, file.relative_to(optimized))

with (dist / f"SHA256SUMS-{args.platform}.txt").open("a", encoding="utf-8") as sums:
    for asset in (runtime_pack, *individual_packs, portable):
        with asset.open("rb") as file:
            digest = hashlib.file_digest(file, "sha256").hexdigest()
        sums.write(f"{digest}  {asset.name}\n")
