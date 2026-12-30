#!/usr/bin/env python3
"""Archive the optional desktop engines and generate a smaller portable edition."""

import argparse
import hashlib
import pathlib
import shutil
import subprocess
import tempfile
import zipfile

from desktop_package_policy import optional_folders, update_checksums, verify_tree, verify_zip_members

ALL_CORE_FOLDERS = {"aether": "aether", "sing_box": "sing-box", "mihomo": "mihomo", "usque": "usque"}
LEGACY_CORE_FOLDERS = {"aether": "aether", "sing_box": "sing-box", "mihomo": "mihomo"}
X86_CORE_FOLDERS = {"sing_box": "sing-box", "usque": "usque"}


def archive_tree(source, archive, root):
    with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as output:
        for directory in source:
            for file in sorted(directory.rglob("*")):
                if file.is_file():
                    output.write(file, file.relative_to(root))


parser = argparse.ArgumentParser()
parser.add_argument("--platform", required=True, choices=["windows-x64", "windows-x86", "linux-x64", "macos-x64", "macos-arm64"])
parser.add_argument("--version", required=True)
parser.add_argument("--root", type=pathlib.Path, default=pathlib.Path("publish"))
parser.add_argument("--stage-primary", type=pathlib.Path)
parser.add_argument("--owned-warp-sha256")
args = parser.parse_args()
dist = pathlib.Path("dist")
prefix = f"DicodePing-{args.version}-{args.platform}"
is_mac = args.platform.startswith("macos")
is_windows = args.platform.startswith("windows")
primary = args.version in ("5.1.3", "5.1.4", "5.1.5", "5.1.9", "5.1.91", "5.1.92", "5.1.93", "5.1.94", "5.1.95", "5.1.96", "5.1.97")
if args.platform == "windows-x86":
    CORE_FOLDERS = X86_CORE_FOLDERS
elif args.version >= "5.1.9":
    CORE_FOLDERS = ALL_CORE_FOLDERS
else:
    CORE_FOLDERS = LEGACY_CORE_FOLDERS
if primary != (args.stage_primary is not None):
    parser.error("Only 5.1.3, 5.1.4, 5.1.5, 5.1.9, 5.1.91, 5.1.92, 5.1.93, 5.1.94, 5.1.95, 5.1.96, and 5.1.97 use and require --stage-primary")
if args.owned_warp_sha256 and args.version != "5.1.3":
    parser.error("Owned WARP approval applies only to the 5.1.3 primary stage")
full = args.root if primary or not is_mac else dist / "app-bundle"
bin_path = pathlib.Path("DicodePing.app/Contents/MacOS/bin") if is_mac and not primary else pathlib.Path("bin")
dist.mkdir(parents=True, exist_ok=True)
optional = tuple(full / bin_path / name for name in CORE_FOLDERS)
for directory in optional:
    if not directory.is_dir() or not any(directory.iterdir()):
        raise RuntimeError(f"Optional runtime absent from the verified input tree: {directory}")
if primary:
    extension = ".exe" if is_windows else ""
    for folder, slug in CORE_FOLDERS.items():
        directory = full / bin_path / folder
        if directory.is_symlink() or any(file.is_symlink() for file in directory.rglob("*")):
            raise RuntimeError(f"Optional runtime contains a symlink: {folder}")
        binary = full / bin_path / folder / (slug + extension)
        if not binary.is_file() or binary.is_symlink() or not binary.stat().st_size or (
            not is_windows and not binary.stat().st_mode & 0o111
        ):
            raise RuntimeError(f"Required optional archive entry invalid: {binary}")
    stage = args.stage_primary
    source_path, stage_path = full.resolve(), stage.resolve()
    if stage.exists() or stage.is_symlink() or source_path == stage_path or source_path in stage_path.parents:
        parser.error("--stage-primary must be a new directory outside the source tree")
    excluded_folders = optional_folders(args.platform, args.version)
    def ignore_optional(path, names):
        return set(names).intersection(excluded_folders) if pathlib.Path(path).resolve() == (full / bin_path).resolve() else set()
    stage.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix=".dicode-primary-", dir=stage.parent) as temp:
        candidate = pathlib.Path(temp) / "primary"
        shutil.copytree(full, candidate, ignore=ignore_optional, symlinks=True)
        for file in candidate.rglob("*"):
            if file.is_symlink():
                raise RuntimeError("Primary desktop payload contains a symlink")
        verify_tree(candidate, args.platform, "desktop", optimized=True, owned_shasum=args.owned_warp_sha256, version=args.version)
        candidate.rename(stage)


runtime_pack = dist / f"{prefix}-optional-cores.zip"
archive_tree(optional, runtime_pack, full / bin_path)
individual_packs = []
for folder, slug in CORE_FOLDERS.items():
    archive = dist / f"{prefix}-optional-{slug}.zip"
    archive_tree((full / bin_path / folder,), archive, full / bin_path)
    individual_packs.append(archive)
if primary:
    for folder, slug in CORE_FOLDERS.items():
        relative = f"{folder}/{slug}{extension}"
        for archive in (runtime_pack, dist / f"{prefix}-optional-{slug}.zip"):
            with zipfile.ZipFile(archive) as zip:
                verify_zip_members(zip, [relative], [] if is_windows else [relative])
    update_checksums(dist / f"SHA256SUMS-{args.platform}.txt", [runtime_pack, *individual_packs])
    print("Staged verified optimized desktop tree:", stage)
    raise SystemExit(0)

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
