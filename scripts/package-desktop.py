#!/usr/bin/env python3
"""Archive the published client with Unix executable permissions intact."""
import argparse
import os
import hashlib
import pathlib
import stat
import zipfile
import shutil
import plistlib
import subprocess
import tempfile

APPIMAGE_UPDATE_INFO = "gh-releases-zsync|mcodersir|dicodePing|latest|DicodePing-*-linux-x64.AppImage.zsync"


def desktop_bundle(root: pathlib.Path, platform: str, output: pathlib.Path) -> pathlib.Path:
    """Build a Finder application, or a Linux desktop/install entry point."""
    icon = pathlib.Path('apps/desktop/v2rayN.Desktop/DicodePing.png')
    if platform.startswith('macos'):
        stage = output / 'app-bundle'
        app = stage / 'DicodePing.app'
        if app.exists(): shutil.rmtree(app)
        binary = app / 'Contents/MacOS'
        shutil.copytree(root, binary)
        resources = app / 'Contents/Resources'
        resources.mkdir(parents=True)
        shutil.copy2(icon, resources / 'DicodePing.png')
        (app / 'Contents/Info.plist').write_bytes(plistlib.dumps({
            'CFBundleName': 'DicodePing', 'CFBundleDisplayName': 'DicodePing',
            'CFBundleIdentifier': 'ir.dicode.ping.desktop', 'CFBundlePackageType': 'APPL',
            'CFBundleExecutable': 'DicodePing', 'CFBundleShortVersionString': '5.1.2',
            'CFBundleVersion': '501000', 'NSHighResolutionCapable': True,
            'LSMinimumSystemVersion': '12.0',
        }))
        subprocess.run(['codesign', '--force', '--deep', '--sign', '-', str(app)], check=True)
        subprocess.run(['codesign', '--verify', '--deep', '--strict', str(app)], check=True)
        (stage / 'README.txt').write_text('Move DicodePing.app to Applications and open it. The graphical interface runs as your user; TUN asks for administrator authorization inside the application. This community build is ad-hoc signed, not Apple notarized.\n')
        return stage
    if platform == 'linux-x64':
        shutil.copy2(icon, root / 'DicodePing.png')
        (root / 'Start-DicodePing.sh').write_text('#!/bin/sh\ncd -- "$(dirname -- "$0")" || exit 1\nexec ./DicodePing "$@"\n')
        (root / 'Start-DicodePing.sh').chmod(0o755)
        entry = '[Desktop Entry]\nType=Application\nName=DicodePing\nComment=VPN client\nExec=/opt/dicodeping/DicodePing\nIcon=/opt/dicodeping/DicodePing.png\nTerminal=false\nCategories=Network;\nStartupWMClass=DicodePing\n'
        (root / 'DicodePing.desktop').write_text(entry)
        (root / 'Install-Desktop-Entry.sh').write_text('''#!/bin/sh
set -eu
cd -- "$(dirname -- "$0")"
app_dir=$(pwd)
dest="${XDG_DATA_HOME:-$HOME/.local/share}/applications"
mkdir -p "$dest"
# Remove only older launchers whose own Exec points at a DicodePing binary.
for entry in "$dest"/*[Dd]icode*[Pp]ing*.desktop; do
  [ -f "$entry" ] || continue
  [ "$(basename "$entry")" = DicodePing.desktop ] && continue
  if grep -Eq '^Exec=.*[/]DicodePing([ "]|$)' "$entry"; then
    rm -- "$entry"
  fi
done
sed "s|/opt/dicodeping|$app_dir|g" DicodePing.desktop > "$dest/DicodePing.desktop"
chmod +x "$dest/DicodePing.desktop"
''')
        (root / 'Install-Desktop-Entry.sh').chmod(0o755)
        shutil.copy2('docs/LINUX-TUN.md', root / 'LINUX-TUN.md')
        with tempfile.TemporaryDirectory(prefix='dicode-deb-') as tmp:
            stage = pathlib.Path(tmp)
            shutil.copytree(root, stage / 'opt/dicodeping')
            control = stage / 'DEBIAN'; control.mkdir()
            (control / 'control').write_text('Package: dicodeping\nVersion: 5.1.2\nArchitecture: amd64\nMaintainer: DicodePing\nDepends: libx11-6, libice6, libsm6, libfontconfig1, libglib2.0-0, libgtk-3-0, libwebkit2gtk-4.1-0, sudo\nDescription: DicodePing graphical VPN client\n')
            entries = stage / 'usr/share/applications'; entries.mkdir(parents=True)
            (entries / 'dicodeping.desktop').write_text(entry)
            subprocess.run(['dpkg-deb', '--build', '--root-owner-group', str(stage), str(output / 'DicodePing-5.1.2-linux-x64.deb')], check=True)
    return root


def normalize_appimage_metadata(appdir: pathlib.Path) -> None:
    """Remove host-only ACLs; distribute readable ELF payloads with execute bits."""
    for path in (appdir, *appdir.rglob("*")):
        if path.is_symlink():
            continue
        for attribute in os.listxattr(path, follow_symlinks=False):
            if attribute in {"system.posix_acl_access", "system.posix_acl_default"}:
                os.removexattr(path, attribute, follow_symlinks=False)
        if path.is_file():
            with path.open("rb") as stream:
                if stream.read(4) == b"\x7fELF":
                    mode = stat.S_IMODE(path.stat().st_mode)
                    path.chmod(mode | 0o111)


def stage_linux_appimage(root: pathlib.Path, appdir: pathlib.Path) -> None:
    shutil.copytree(root, appdir / "usr/lib/dicodeping")
    shutil.copy2(root / "DicodePing.png", appdir / "DicodePing.png")
    (appdir / ".DirIcon").symlink_to("DicodePing.png")
    entry = (root / "DicodePing.desktop").read_text()
    entry = entry.replace("Exec=/opt/dicodeping/DicodePing", "Exec=DicodePing")
    entry = entry.replace("Icon=/opt/dicodeping/DicodePing.png", "Icon=DicodePing")
    desktop_id = "ir.dicode.ping.desktop"
    desktop_dir = appdir / "usr/share/applications"
    desktop_dir.mkdir(parents=True)
    (desktop_dir / desktop_id).write_text(entry)
    (appdir / desktop_id).symlink_to(f"usr/share/applications/{desktop_id}")
    icon_dir = appdir / "usr/share/icons/hicolor/512x512/apps"
    icon_dir.mkdir(parents=True)
    shutil.copy2(root / "DicodePing.png", icon_dir / "DicodePing.png")
    desktop_metadata = "ir.dicode.ping.appdata.xml"
    metadata_dir = appdir / "usr/share/metainfo"
    metadata_dir.mkdir(parents=True)
    shutil.copy2(pathlib.Path("apps/desktop/packaging/linux") / desktop_metadata, metadata_dir / desktop_metadata)
    launcher = appdir / "AppRun"
    launcher.write_text('#!/bin/sh\ncd -- "$(dirname -- "$0")/usr/lib/dicodeping" || exit 1\nexec ./DicodePing "$@"\n')
    launcher.chmod(0o755)
    normalize_appimage_metadata(appdir)


def image_bundle(root: pathlib.Path, platform: str, output: pathlib.Path) -> pathlib.Path:
    if platform.startswith("macos"):
        image = output / f"DicodePing-5.1.2-{platform}.dmg"
        mebibyte = 1024 * 1024
        source_size = sum(file.stat().st_size for file in root.rglob("*") if file.is_file())
        # Allow for filesystem metadata and allocation overhead in the temporary volume.
        volume_mebibytes = (source_size * 2 + mebibyte - 1) // mebibyte + 128
        subprocess.run(["hdiutil", "create", "-ov", "-format", "UDZO", "-volname",
                        "DicodePing", "-size", f"{volume_mebibytes}m", "-srcfolder",
                        str(root), str(image)], check=True)
        subprocess.run(["hdiutil", "verify", str(image)], check=True)
        return image

    image = output / "DicodePing-5.1.2-linux-x64.AppImage"
    with tempfile.TemporaryDirectory(prefix="dicode-appimage-") as tmp:
        appdir = pathlib.Path(tmp) / "DicodePing.AppDir"
        stage_linux_appimage(root, appdir)
        env = {**os.environ, "ARCH": "x86_64", "APPIMAGE_EXTRACT_AND_RUN": "1"}
        tool = str(pathlib.Path(os.environ["DICODE_APPIMAGETOOL"]).resolve())
        subprocess.run([tool, "-u", APPIMAGE_UPDATE_INFO, str(appdir), str(image)], env=env, check=True)
    image.chmod(0o755)
    metadata = image.with_name(image.name + ".zsync")
    subprocess.run(["zsyncmake", "-u", image.name, "-o", str(metadata), str(image)], check=True)
    subprocess.run([os.sys.executable, "scripts/verify-appimage-update.py", str(image)], check=True)
    image.chmod(0o755)
    return image


def package(root: pathlib.Path, archive: pathlib.Path, windows: bool, cli: bool = False) -> None:
    prefix = 'DicodePing.app/Contents/MacOS/' if (root / 'DicodePing.app').exists() else ''
    executables = [] if windows else [prefix + name for name in [
        "dicodeping" if cli else "DicodePing", *([] if cli else ["AmazTool"]), "bin/xray/xray", "bin/mihomo/mihomo", "bin/sing_box/sing-box",
        "bin/fox/dicode-fox", "bin/aether/aether", "bin/aether/pt/lyrebird", "bin/aether/pt/psiphon-tunnel-core",
    ]]
    for name in executables:
        if not (root / name).is_file() or not (root / name).stat().st_mode & 0o111:
            raise RuntimeError("Published executable is missing or not executable: " + name)
    if windows and not cli and not (root / "AmazTool.exe").is_file():
        raise RuntimeError("Desktop updater is missing")
    archive.parent.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as bundle:
        for file in sorted(root.rglob("*")):
            if file.is_file():
                bundle.write(file, file.relative_to(root).as_posix())
    with zipfile.ZipFile(archive) as bundle:
        for name in executables:
            entry = bundle.getinfo(name)
            mode = entry.external_attr >> 16
            if entry.create_system != 3 or not stat.S_ISREG(mode) or not mode & 0o111:
                raise RuntimeError("Archive lost Unix executable permissions: " + name)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--version", choices=["5.1.2", "5.1.3"], default="5.1.2")
    parser.add_argument("--root", default="publish", type=pathlib.Path)
    parser.add_argument("--platform", required=True, choices=["windows-x64", "linux-x64", "macos-x64", "macos-arm64"])
    parser.add_argument("--output", default="dist", type=pathlib.Path)
    parser.add_argument("--edition", choices=["desktop", "cli"], default="desktop")
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    if args.edition == 'desktop' and args.platform != 'windows-x64':
        args.root = desktop_bundle(args.root, args.platform, args.output)
    if args.version != "5.1.2" and args.platform != "windows-x64":
        parser.error("this preflight version is available only for Windows packaging")
    archive = args.output / (f"DicodePing-{args.version}-" + args.platform + ("-cli.zip" if args.edition == "cli" else "-portable.zip"))
    package(args.root, archive, args.platform == "windows-x64", args.edition == "cli")
    hasher = hashlib.sha256()
    with archive.open("rb") as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            hasher.update(block)
    digest = hasher.hexdigest()
    (args.output / ("SHA256SUMS-" + args.platform + ("-cli" if args.edition == "cli" else "") + ".txt")).write_text(
        digest + "  " + archive.name + "\n", encoding="utf-8"
    )
    if args.platform == 'linux-x64' and args.edition == 'desktop':
        deb = args.output / 'DicodePing-5.1.2-linux-x64.deb'
        with (args.output / 'SHA256SUMS-linux-x64.txt').open('a') as sums:
            sums.write(hashlib.sha256(deb.read_bytes()).hexdigest() + '  ' + deb.name + '\n')
    if args.edition == 'desktop' and args.platform != 'windows-x64':
        image = image_bundle(args.root, args.platform, args.output)
        with image.open("rb") as stream:
            digest = hashlib.file_digest(stream, "sha256").hexdigest()
        with (args.output / f"SHA256SUMS-{args.platform}.txt").open("a") as sums:
            sums.write(f"{digest}  {image.name}\n")
            if image.suffix == ".AppImage":
                metadata = image.with_name(image.name + ".zsync")
                with metadata.open("rb") as stream:
                    digest = hashlib.file_digest(stream, "sha256").hexdigest()
                sums.write(f"{digest}  {metadata.name}\n")
    print("Archived and verified", archive.name)
