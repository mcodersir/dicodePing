"""Shared desktop/CLI package trust and checksum helpers."""

import hashlib
import re
import stat

OPTIONAL_ONLY = ("aether", "mihomo")
OWNED_PROVIDER = "bin/fox/dicode-fox-owned-provider.exe"
OWNED_PIN = "bin/fox/owned-warp.sha256"


def required_runtime(platform, edition, optimized, owned_shasum=None):
    windows = platform == "windows-x64"
    suffix = ".exe" if windows else ""
    files = [
        f"{'dicodeping' if edition == 'cli' else 'DicodePing'}{suffix}",
        f"bin/xray/xray{suffix}",
        f"bin/sing_box/sing-box{suffix}",
        f"bin/fox/dicode-fox{suffix}",
    ]
    if edition == "desktop":
        files.append(f"AmazTool{suffix}")
    if not optimized:
        files += [
            f"bin/mihomo/mihomo{suffix}", f"bin/aether/aether{suffix}",
            f"bin/aether/pt/lyrebird{suffix}", f"bin/aether/pt/psiphon-tunnel-core{suffix}",
        ]
    if owned_shasum:
        files += [OWNED_PROVIDER, OWNED_PIN]
    executable_names = [] if windows else files.copy()
    if windows:
        files += ["wintun.dll", "bin/xray/wintun.dll", "bin/xray/LICENSE-Wintun"]
    files += ["bin/geoip.dat", "bin/geosite.dat", "runtime-versions.json"]
    return files, executable_names


def verify_tree(root, platform, edition, optimized, owned_shasum=None):
    required, executable = required_runtime(platform, edition, optimized, owned_shasum)
    for name in required:
        path = root / name
        if not path.is_file() or path.is_symlink() or path.stat().st_size == 0:
            raise RuntimeError(f"Required package payload missing or empty: {name}")
        if name in executable and not path.stat().st_mode & 0o111:
            raise RuntimeError(f"Published executable permission missing: {name}")
    if optimized and any((root / "bin" / folder).exists() for folder in OPTIONAL_ONLY):
        raise RuntimeError("The desktop staging tree is not optimized")
    owned = root / OWNED_PROVIDER
    if owned_shasum:
        if platform != "windows-x64" or edition != "desktop" or not re.fullmatch(r"[a-f0-9]{64}", owned_shasum):
            raise RuntimeError("Invalid owned WARP provider approval")
        if file_digest(owned) != owned_shasum:
            raise RuntimeError("Owned WARP provider digest mismatch")
        with (root / OWNED_PIN).open("rb") as pin:
            if pin.read(66) != (owned_shasum + "\n").encode("ascii"):
                raise RuntimeError("Owned WARP package pin mismatch")
    elif owned.exists() or owned.is_symlink() or (root / OWNED_PIN).exists() or (root / OWNED_PIN).is_symlink():
        raise RuntimeError("Unapproved owned WARP provider in package")


def file_digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def update_checksums(manifest, files):
    rows = {}
    if manifest.exists():
        for row in manifest.read_text(encoding="utf-8-sig").splitlines():
            if row:
                match = re.fullmatch(r"([a-fA-F0-9]{64})\s+[ *]?([^/\\]+)", row)
                if not match:
                    raise RuntimeError(f"Invalid checksum line in {manifest.name}")
                sha256, name = match.groups()
                rows[name] = sha256.lower()
    for file in files:
        rows[file.name] = file_digest(file)
    manifest.write_text("".join(f"{sha256}  {name}\n" for name, sha256 in sorted(rows.items())), encoding="utf-8")


def verify_zip_members(archive, required, executable):
    for name in required:
        entry = archive.getinfo(name)
        if entry.file_size <= 0:
            raise RuntimeError(f"Empty archive entry: {name}")
        if name in executable and (entry.create_system != 3 or
            not stat.S_ISREG(entry.external_attr >> 16) or not (entry.external_attr >> 16) & 0o111):
            raise RuntimeError(f"Archive lost Unix executable permissions: {name}")
