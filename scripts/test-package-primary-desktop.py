#!/usr/bin/env python3
"""Offline primary desktop/CLI package verification, with no external engines."""

import hashlib
import pathlib
import subprocess
import sys
import tempfile
import unittest
import zipfile

from desktop_package_policy import OWNED_PIN, OWNED_PROVIDER, required_runtime

SCRIPTS = pathlib.Path(__file__).parent.resolve()
OPTIONAL = ("aether", "mihomo", "sing-box")
PLATFORMS = ("windows-x64", "linux-x64", "macos-x64", "macos-arm64")


def command(root, script, *args, check=True):
    return subprocess.run([sys.executable, SCRIPTS / script, "--version", "5.1.3", *args],
                          cwd=root, check=check, capture_output=True, text=True)


def fill(root, platform, edition):
    names, executable = required_runtime(platform, edition, optimized=False)
    for name in names:
        file = root / name
        file.parent.mkdir(parents=True, exist_ok=True)
        file.write_text("fixture:" + name, encoding="utf-8")
        if name in executable:
            file.chmod(0o755)
    return set(names)


class PrimaryDesktopPackaging(unittest.TestCase):
    def test_primary_stage_uses_required_runtime_and_optional_checksums(self):
        for platform in PLATFORMS:
            with self.subTest(platform=platform), tempfile.TemporaryDirectory() as work:
                root = pathlib.Path(work)
                full = root / "publish"
                fill(full, platform, "desktop")
                stage_args = ("--platform", platform, "--stage-primary", "optimized-publish")
                raw = command(root, "package-desktop.py", "--platform", platform, check=False)
                self.assertNotEqual(raw.returncode, 0)
                self.assertIn("not optimized", raw.stderr)
                command(root, "package-optional-cores.py", *stage_args)
                stage = root / "optimized-publish"
                expected, _ = required_runtime(platform, "desktop", optimized=True)
                self.assertEqual({f.relative_to(stage).as_posix() for f in stage.rglob("*") if f.is_file()}, set(expected))
                self.assertTrue((full / "bin/aether").is_dir())
                self.assertTrue((full / "bin/mihomo").is_dir())
                self.assertFalse(any((root / "dist").glob("*-optimized.zip")))
                prefix = "DicodePing-5.1.3-" + platform
                dist = root / "dist"
                marker = dist / "inspection.done"
                marker.write_bytes(b"fixture")
                if platform == "windows-x64":
                    command(root, "package-desktop.py", "--platform", platform, "--root", "optimized-publish")
                    with zipfile.ZipFile(dist / f"{prefix}-portable.zip") as archive:
                        self.assertEqual(set(archive.namelist()), set(expected))
                for slug in OPTIONAL:
                    with zipfile.ZipFile(dist / f"{prefix}-optional-{slug}.zip") as archive:
                        self.assertTrue(archive.namelist())
                self.assertTrue((dist / f"{prefix}-optional-cores.zip").is_file())
                manifest = (dist / f"SHA256SUMS-{platform}.txt").read_text(encoding="utf-8")
                rows = dict(reversed(line.split("  ", 1)) for line in manifest.splitlines())
                self.assertEqual(len(rows), 5 if platform == "windows-x64" else 4)
                for name, digest in rows.items():
                    self.assertEqual(digest, hashlib.sha256((dist / name).read_bytes()).hexdigest())

    def test_warp_pin_approval_and_windows_driver_fail_closed(self):
        with tempfile.TemporaryDirectory() as work:
            root = pathlib.Path(work)
            full = root / "publish"
            platform = "windows-x64"
            fill(full, platform, "desktop")
            (full / OWNED_PROVIDER).write_bytes(b"owned-provider fixture bytes")
            digest = hashlib.sha256((full / OWNED_PROVIDER).read_bytes()).hexdigest()
            (full / OWNED_PIN).write_bytes((digest + "\n").encode())
            args = ("--platform", platform, "--stage-primary", "optimized-publish")
            self.assertIn("Unapproved", command(root, "package-optional-cores.py", *args, check=False).stderr)
            self.assertIn("digest mismatch", command(root, "package-optional-cores.py", *args,
                "--owned-warp-sha256", "0" * 64, check=False).stderr)
            (full / OWNED_PIN).write_bytes((digest + "\r\n").encode())
            self.assertIn("pin mismatch", command(root, "package-optional-cores.py", *args,
                "--owned-warp-sha256", digest, check=False).stderr)
            (full / OWNED_PIN).write_bytes((digest + "\n").encode())
            (full / "bin/xray/wintun.dll").unlink()
            self.assertIn("wintun.dll", command(root, "package-optional-cores.py", *args,
                "--owned-warp-sha256", digest, check=False).stderr)
            fill(full, platform, "desktop")
            command(root, "package-optional-cores.py", *args, "--owned-warp-sha256", digest)
            command(root, "package-desktop.py", "--platform", platform, "--root", "optimized-publish",
                "--owned-warp-sha256", digest)
            with zipfile.ZipFile(root / "dist/DicodePing-5.1.3-windows-x64-portable.zip") as archive:
                self.assertEqual(archive.read(OWNED_PIN), (digest + "\n").encode())
                self.assertEqual(hashlib.sha256(archive.read(OWNED_PROVIDER)).hexdigest(), digest)

    def test_independent_cli_all_supported_archives_keep_all_engines(self):
        for platform in PLATFORMS:
            with self.subTest(platform=platform), tempfile.TemporaryDirectory() as work:
                root = pathlib.Path(work)
                source = root / "cli-publish"
                expected = fill(source, platform, "cli")
                command(root, "package-desktop.py", "--platform", platform, "--root", "cli-publish", "--edition", "cli")
                with zipfile.ZipFile(root / f"dist/DicodePing-5.1.3-{platform}-cli.zip") as archive:
                    self.assertEqual(set(archive.namelist()), expected)
                    if platform != "windows-x64":
                        self.assertTrue((archive.getinfo("dicodeping").external_attr >> 16) & 0o111)


if __name__ == "__main__":
    unittest.main()
