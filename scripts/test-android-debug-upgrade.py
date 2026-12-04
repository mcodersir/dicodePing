#!/usr/bin/env python3
"""Exercise the isolated-emulator guard without calling a real device."""
import importlib.util
from pathlib import Path
import subprocess
import unittest
from unittest.mock import patch

path = Path(__file__).with_name("verify-android-debug-upgrade.py")
spec = importlib.util.spec_from_file_location("debug_upgrade", path)
upgrade = importlib.util.module_from_spec(spec)
spec.loader.exec_module(upgrade)


def result(stdout):
    return subprocess.CompletedProcess(args=("adb",), returncode=0, stdout=stdout)


class EnvironmentGuardTest(unittest.TestCase):
    def test_refuses_a_physical_device_or_ambiguous_targets(self):
        for rows in ("ABC123\tdevice", "emulator-5554\tdevice\nABC123\tdevice", "emulator-5554\toffline"):
            with self.subTest(rows=rows), patch.object(
                upgrade, "adb", return_value=result("List of devices attached\n" + rows)
            ) as adb:
                with self.assertRaises(RuntimeError):
                    upgrade.require_emulator()
                adb.assert_called_once_with("devices")

    def test_requires_an_emulator_property_and_device_id(self):
        devices = result("List of devices attached\nemulator-5554\tdevice\n")
        with patch.object(upgrade, "adb", side_effect=[devices, result("0"), result("")]):
            with self.assertRaises(RuntimeError):
                upgrade.require_emulator()
        with patch.object(upgrade, "adb", side_effect=[devices, result(""), result("1")]):
            upgrade.require_emulator()

    def test_version_name_and_code_are_exact(self):
        with patch.object(upgrade, "adb", return_value=result("  versionCode=55100300 minSdk=29\n  versionName=5.1.3-dev\n")):
            upgrade.version_matches("5.1.3-dev", 55100300)
            with self.assertRaises(RuntimeError):
                upgrade.version_matches("5.1.3", 55100300)
            with self.assertRaises(RuntimeError):
                upgrade.version_matches("5.1.3-dev", 551003)


if __name__ == "__main__":
    unittest.main()
