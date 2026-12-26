#!/usr/bin/env python3
"""Offline synthetic coverage of 5.1.4 packaging gates; no SDK or keys required."""
import os
import pathlib
import shutil
import subprocess
import sys
import tempfile
import unittest
import zipfile

from android_core_editions import stable_514_main_assets, validate_primary_target, validate_stable_514_payload

from desktop_package_policy import OPTIONAL_ONLY, OWNED_PROVIDER, required_runtime

SCRIPTS = pathlib.Path(__file__).resolve().parent
VERSION = "5.1.4"
CODE = 55100400
PHONE = "DicodePing-5.1.4-arm64-v8a.apk"
TV = "DicodePing-5.1.4-tv-universal.apk"
BADGING = (
    "package: name='ir.dicode.ping.fdroid' versionCode='55100400' versionName='5.1.4' platformBuildVersionName='16'\n"
    "sdkVersion:'29'\ntargetSdkVersion:'36'\n"
)


class Package514Preflight(unittest.TestCase):
    def test_exact_main_matrix(self):
        names = stable_514_main_assets(VERSION)
        self.assertEqual(len(names), 8)
        self.assertIn(TV, names)
        self.assertIn(PHONE, names)
        self.assertIn("DicodePing-5.1.4-x86.apk", names)
        self.assertFalse(any("optimized" in name or "android9" in name for name in names))
        validate_primary_target(VERSION, CODE, True, complete_matrix=True)
        for args in ((VERSION, 55100300, True, True), (VERSION, CODE, False, True),
                     (VERSION, CODE, True, False), ("5.1.6", 55100600, True, True)):
            with self.subTest(args=args), self.assertRaises(ValueError):
                validate_primary_target(*args[:3], complete_matrix=args[3])
        validate_primary_target("5.1.5", 55100500, True, complete_matrix=True)
        badging_515 = BADGING.replace("55100400", "55100500").replace("5.1.4", "5.1.5")
        validate_stable_514_payload("DicodePing-5.1.5-arm64-v8a.apk", badging_515, [])

    def test_exact_package_versions_and_sdk(self):
        validate_stable_514_payload(PHONE, BADGING, ["lib/arm64-v8a/libdicodefox.so"])
        validate_stable_514_payload(TV, BADGING.replace("ir.dicode.ping.fdroid", "ir.dicode.ping.tv"), [])
        for bad in (BADGING.replace("55100400", "55100300"), BADGING.replace("5.1.4", "5.1.3"),
                    BADGING.replace("ir.dicode.ping.fdroid", "ir.dicode.ping.tv"),
                    BADGING.replace("sdkVersion:'29'", "sdkVersion:'28'"),
                    BADGING.replace("targetSdkVersion:'36'", "targetSdkVersion:'37'"),
                    BADGING.replace("platformBuildVersionName", "split='dicode_aether' platformBuildVersionName")):
            with self.subTest(bad=bad), self.assertRaises(ValueError):
                validate_stable_514_payload(PHONE, bad, [])
        with self.assertRaises(ValueError):
            validate_stable_514_payload("DicodePing-5.1.4-android9-optimized-arm64-v8a.apk", BADGING, [])

    def test_aapt2_minimum_sdk_label(self):
        new_label = BADGING.replace("sdkVersion:", "minSdkVersion:")
        validate_stable_514_payload(PHONE, new_label, [])
        for bad in (new_label.replace("minSdkVersion:'29'", "minSdkVersion:'28'"),
                    new_label + "sdkVersion:'29'\n", BADGING + "minSdkVersion:'28'\n",
                    new_label + "minSdkVersion:'29'\n"):
            with self.subTest(bad=bad), self.assertRaisesRegex(ValueError, "SDK 29"):
                validate_stable_514_payload(PHONE, bad, [])

    def test_owned_fox_provider_cannot_enter_main_android(self):
        for entry in ("lib/arm64-v8a/libdicode_fox_owned_entry.so",
                      "assets/dicode/fox-owned-entry/allowlist-v1.json"):
            with self.subTest(entry=entry), self.assertRaises(ValueError):
                validate_stable_514_payload(PHONE, BADGING, [entry])

    def test_historical_modes_still_admitted(self):
        validate_primary_target("5.1.3", 55100300, True, complete_matrix=False)
        validate_primary_target("5.1.2", 55100200, False, complete_matrix=False)

    def test_real_windows_zip_path_with_synthetic_tree(self):
        with tempfile.TemporaryDirectory() as work:
            folder = pathlib.Path(work)
            source, stage = folder / "publish", folder / "optimized"
            required, _ = required_runtime("windows-x64", "desktop", optimized=False)
            for name in required:
                file = source / name
                file.parent.mkdir(parents=True, exist_ok=True)
                file.write_bytes(name.encode())
            def run(script, *args):
                return subprocess.run(
                    [sys.executable, str(SCRIPTS / script), "--version", VERSION,
                     "--platform", "windows-x64", *map(str, args)],
                    cwd=work, capture_output=True, text=True, timeout=10,
                )
            staged = run("package-optional-cores.py", "--root", source, "--stage-primary", stage)
            self.assertEqual(staged.returncode, 0, staged.stderr)
            archived = run("package-desktop.py", "--root", stage)
            self.assertEqual(archived.returncode, 0, archived.stderr)
            with zipfile.ZipFile(folder / "dist/DicodePing-5.1.4-windows-x64-portable.zip") as packed:
                members = packed.namelist()
                self.assertTrue("bin/fox/dicode-fox.exe" in members)
                self.assertTrue("bin/sing_box/sing-box.exe" in members)
                self.assertFalse(any(name.startswith(f"bin/{optional}/") for name in members for optional in OPTIONAL_ONLY))
            with zipfile.ZipFile(folder / "dist/DicodePing-5.1.4-windows-x64-optional-aether.zip") as packed:
                self.assertIn("aether/aether.exe", packed.namelist())
            (stage / OWNED_PROVIDER).write_bytes(b"unqualified")
            rejected = run("package-desktop.py", "--root", stage)
            self.assertNotEqual(rejected.returncode, 0)
            self.assertIn("Unapproved owned WARP", rejected.stderr)

    def test_script_guards_before_platform_tools(self):
        checks = (
            ("package-desktop.py", ["--platform", "windows-x64", "--owned-warp-sha256", "a" * 64], "only to 5.1.3"),
            ("package-optional-cores.py", ["--platform", "windows-x64"], "--stage-primary"),
            ("package-optional-cores.py", ["--platform", "windows-x64", "--stage-primary", "primary",
                                          "--owned-warp-sha256", "a" * 64], "only to the 5.1.3"),
            ("canonicalize-apks.py", ["--code", str(CODE), "--optimized-primary", "--count", "7"], "all eight"),
            ("canonicalize-apks.py", ["--code", str(CODE), "--optimized-primary", "--count", "8"], "exactly the eight"),
            ("verify-release-apks.py", ["--code", str(CODE), "--optimized-primary", "--tv-splits"], "exactly the eight"),
            ("verify-release-apks.py", ["--code", str(CODE), "--optimized-primary"], "all eight"),
        )
        with tempfile.TemporaryDirectory() as work:
            isolated = pathlib.Path(work) / "scripts"
            isolated.mkdir()
            for script in {case[0] for case in checks} | {
                "android_core_editions.py", "desktop_package_policy.py", "verify_elf_alignment.py", "apk_install_container.py",
            }:
                shutil.copyfile(SCRIPTS / script, isolated / script)
            for script, args, expected in checks:
                with self.subTest(script=script, args=args):
                    result = subprocess.run(
                        [sys.executable, str(isolated / script), "--version", VERSION, *args], cwd=work,
                        env={**os.environ, "ANDROID_HOME": str(pathlib.Path(work) / "no-sdk")},
                        capture_output=True, text=True, timeout=10,
                    )
                    self.assertEqual(result.returncode, 2, result.stderr)
                    self.assertIn(expected, result.stderr)


if __name__ == "__main__":
    unittest.main()
