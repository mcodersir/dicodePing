#!/usr/bin/env python3
"""Archive the published client with Unix executable permissions intact."""
import argparse
import os
import pathlib
import stat
import zipfile
import shutil
import plistlib
import subprocess
import tempfile
import time

from desktop_package_policy import required_runtime, update_checksums, verify_tree, verify_zip_members

APPIMAGE_UPDATE_INFO = "gh-releases-zsync|mcodersir|dicodePing|latest|DicodePing-*-linux-x64.AppImage.zsync"


def desktop_bundle(root: pathlib.Path, platform: str, output: pathlib.Path, version: str) -> pathlib.Path:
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
            'CFBundleExecutable': 'DicodePing', 'CFBundleShortVersionString': version,
            'CFBundleVersion': {'5.1.2': '501000', '5.1.3': '501003', '5.1.4': '501004', '5.1.5': '501005', '5.1.9': '501009', '5.1.91': '501091', '5.1.92': '501092', '5.1.93': '501093', '5.1.94': '501094', '5.1.95': '501095', '5.1.96': '501096', '5.1.97': '501097'}[version], 'NSHighResolutionCapable': True,
            'LSMinimumSystemVersion': '12.0',
        }))
        subprocess.run(['codesign', '--force', '--deep', '--sign', '-', str(app)], check=True)
        subprocess.run(['codesign', '--verify', '--deep', '--strict', str(app)], check=True)
        (stage / 'README.txt').write_text('Move DicodePing.app to Applications and open it. The graphical interface runs as your user; TUN asks for administrator authorization inside the application. This community build is ad-hoc signed, not Apple notarized.\n')
        (stage / 'First-Run-Guide-macOS.txt').write_text(
            'DicodePing macOS First-Run Guide / راهنمای اولین اجرای دیکد پینگ در مک\n'
            '===================================================================\n\n'
            '1. Drag DicodePing.app into the Applications folder.\n'
            '2. Open DicodePing once. Close the Apple security prompt if shown.\n'
            '3. Open System Settings -> Privacy & Security.\n'
            '4. Scroll down to Security and click "Open Anyway".\n'
            '5. Confirm with your Mac password or Touch ID.\n\n'
            'Note: This community build is ad-hoc signed (not Apple Developer ID notarized).\n'
            'TUN mode asks for administrator authorization inside the app only when enabled.\n\n'
            '-------------------------------------------------------------------\n'
            '۱. برنامه DicodePing.app را به پوشه Applications بکشید.\n'
            '۲. برنامه را یک بار باز کنید و پیام امنیتی اپل را ببندید.\n'
            '۳. وارد System Settings -> Privacy & Security شوید.\n'
            '۴. پایین صفحه در بخش Security روی Open Anyway کلیک کنید.\n'
            '۵. با رمز مک یا Touch ID اجرا را تأیید کنید.\n'
        )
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
            (control / 'control').write_text(f'Package: dicodeping\nVersion: {version}\nArchitecture: amd64\nMaintainer: DicodePing\nDepends: libx11-6, libice6, libsm6, libfontconfig1, libglib2.0-0, libgtk-3-0, libwebkit2gtk-4.1-0, sudo\nDescription: DicodePing graphical VPN client\n')
            entries = stage / 'usr/share/applications'; entries.mkdir(parents=True)
            (entries / 'dicodeping.desktop').write_text(entry)
            subprocess.run(['dpkg-deb', '--build', '--root-owner-group', str(stage), str(output / f'DicodePing-{version}-linux-x64.deb')], check=True)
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


def image_bundle(root: pathlib.Path, platform: str, output: pathlib.Path, version: str) -> pathlib.Path:
    if platform.startswith("macos"):
        image = output / f"DicodePing-{version}-{platform}.dmg"
        mebibyte = 1024 * 1024
        source_size = sum(file.stat().st_size for file in root.rglob("*") if file.is_file())
        # Allow for filesystem metadata and allocation overhead in the temporary volume.
        volume_mebibytes = (source_size * 2 + mebibyte - 1) // mebibyte + 128
        with tempfile.TemporaryDirectory(prefix="dicode-dmg-") as tmp:
            dmg_stage = pathlib.Path(tmp) / "DicodePing"
            shutil.copytree(root, dmg_stage, symlinks=True)
            apps_link = dmg_stage / "Applications"
            if not apps_link.exists() and not apps_link.is_symlink():
                apps_link.symlink_to("/Applications")
            # macOS runners intermittently return EBUSY from Spotlight while packing a fresh tree.
            rw_image = pathlib.Path(tmp) / "rw.dmg"
            created_rw = False
            for attempt in range(1, 5):
                try:
                    subprocess.run(["hdiutil", "create", "-ov", "-format", "UDRW", "-volname",
                                    "DicodePing", "-size", f"{volume_mebibytes}m", "-srcfolder",
                                    str(dmg_stage), str(rw_image)], check=True)
                    created_rw = True
                    break
                except subprocess.CalledProcessError:
                    if attempt == 4:
                        raise
                    time.sleep(attempt * 5)
            mount_point = None
            if created_rw and os.sys.platform == "darwin":
                try:
                    attached = subprocess.check_output(
                        ["hdiutil", "attach", "-readwrite", "-noverify", "-noautoopen", str(rw_image)],
                        text=True,
                    )
                    for line in attached.splitlines():
                        parts = line.split("\t")
                        if len(parts) >= 3 and parts[-1].startswith("/Volumes/"):
                            mount_point = parts[-1].strip()
                            break
                    if mount_point:
                        vol_name = pathlib.Path(mount_point).name
                        script = f'''
                        tell application "Finder"
                          tell disk "{vol_name}"
                            open
                            set current view of container window to icon view
                            set toolbar visible of container window to false
                            set statusbar visible of container window to false
                            set bounds of container window to {{200, 120, 820, 520}}
                            set viewOptions to the icon view options of container window
                            set arrangement of viewOptions to not arranged
                            set icon size of viewOptions to 96
                            try
                              set position of item "DicodePing.app" of container window to {{170, 165}}
                            end try
                            try
                              set position of item "Applications" of container window to {{450, 165}}
                            end try
                            try
                              set position of item "First-Run-Guide-macOS.txt" of container window to {{310, 310}}
                            end try
                            close
                            open
                            update without registering applications
                            delay 1
                          end tell
                        end tell
                        '''
                        subprocess.run(["osascript", "-e", script], check=False, timeout=25)
                except Exception as exc:
                    print(f"WARN: Finder DMG layout skipped: {exc}", flush=True)
                finally:
                    if mount_point:
                        for detach_attempt in range(1, 4):
                            args = ["hdiutil", "detach", mount_point, "-quiet"]
                            if detach_attempt >= 2:
                                args.append("-force")
                            if subprocess.run(args, check=False).returncode == 0:
                                break
                            time.sleep(2)
                        time.sleep(2)
            for attempt in range(1, 5):
                try:
                    subprocess.run(["hdiutil", "convert", str(rw_image), "-ov", "-format", "UDZO",
                                    "-imagekey", "zlib-level=6", "-o", str(image)], check=True)
                    break
                except subprocess.CalledProcessError:
                    if attempt == 4:
                        raise
                    if mount_point:
                        subprocess.run(["hdiutil", "detach", mount_point, "-force", "-quiet"], check=False)
                    time.sleep(attempt * 5)
        subprocess.run(["hdiutil", "verify", str(image)], check=True)
        return image

    image = output / f"DicodePing-{version}-linux-x64.AppImage"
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


def package(root: pathlib.Path, archive: pathlib.Path, windows: bool, cli: bool = False,
            *, platform=None, owned_shasum=None, version=None) -> None:
    prefix = 'DicodePing.app/Contents/MacOS/' if (root / 'DicodePing.app').exists() else ''
    if platform:
        verify_tree(root / prefix, platform, "cli" if cli else "desktop", optimized=not cli, owned_shasum=owned_shasum, version=version)
        required, executables = required_runtime(platform, "cli" if cli else "desktop", optimized=not cli, owned_shasum=owned_shasum, version=version)
        required = [prefix + name for name in required]
        executables = {prefix + name for name in executables}
    else:
        executables = [] if windows else [prefix + name for name in [
            "dicodeping" if cli else "DicodePing", *([] if cli else ["AmazTool"]), "bin/xray/xray", "bin/mihomo/mihomo", "bin/sing_box/sing-box",
            "bin/fox/dicode-fox", "bin/aether/aether", "bin/aether/pt/lyrebird", "bin/aether/pt/psiphon-tunnel-core",
        ]]
        for name in executables:
            if not (root / name).is_file() or not (root / name).stat().st_mode & 0o111:
                raise RuntimeError("Published executable is missing or not executable: " + name)
        if windows and not cli and not (root / "AmazTool.exe").is_file():
            raise RuntimeError("Desktop updater is missing")
        required = executables
    archive.parent.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as bundle:
        for file in sorted(root.rglob("*")):
            if file.is_file():
                bundle.write(file, file.relative_to(root).as_posix())
    with zipfile.ZipFile(archive) as bundle:
        verify_zip_members(bundle, required, executables)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--version", choices=["5.1.2", "5.1.3", "5.1.4", "5.1.5", "5.1.9", "5.1.91", "5.1.92", "5.1.93", "5.1.94", "5.1.95", "5.1.96", "5.1.97"], default="5.1.2")
    parser.add_argument("--root", default="publish", type=pathlib.Path)
    parser.add_argument("--platform", required=True, choices=["windows-x64", "windows-x86", "linux-x64", "macos-x64", "macos-arm64"])
    parser.add_argument("--output", default="dist", type=pathlib.Path)
    parser.add_argument("--edition", choices=["desktop", "cli"], default="desktop")
    parser.add_argument("--owned-warp-sha256")
    args = parser.parse_args()
    versioned = args.version in ("5.1.3", "5.1.4", "5.1.5", "5.1.9", "5.1.91", "5.1.92", "5.1.93", "5.1.94", "5.1.95", "5.1.96", "5.1.97")
    is_windows = args.platform.startswith("windows")
    if args.owned_warp_sha256 and args.version != "5.1.3":
        parser.error("owned WARP approval applies only to 5.1.3 desktop")
    args.output.mkdir(parents=True, exist_ok=True)
    if versioned:
        verify_tree(args.root, args.platform, args.edition, optimized=args.edition == "desktop",
                    owned_shasum=args.owned_warp_sha256, version=args.version)
    if args.edition == "desktop" and not is_windows:
        args.root = desktop_bundle(args.root, args.platform, args.output, args.version)
    suffix = "-cli" if args.edition == "cli" else ""
    archive = args.output / f"DicodePing-{args.version}-{args.platform}{suffix or '-portable'}.zip"
    package(args.root, archive, is_windows, args.edition == "cli",
            platform=args.platform if versioned else None, owned_shasum=args.owned_warp_sha256, version=args.version)
    assets = [archive]
    if args.platform == "linux-x64" and args.edition == "desktop":
        assets.append(args.output / f"DicodePing-{args.version}-linux-x64.deb")
    if args.edition == "desktop" and not is_windows:
        image = image_bundle(args.root, args.platform, args.output, args.version)
        assets.append(image)
        if image.suffix == ".AppImage":
            assets.append(image.with_name(image.name + ".zsync"))
    sums = args.output / f"SHA256SUMS-{args.platform}{suffix}.txt"
    if not versioned:
        sums.unlink(missing_ok=True)
    update_checksums(sums, assets)
    print("Archived and verified", archive.name)
