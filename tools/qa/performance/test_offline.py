"""Synthetic tests; no calls to ADB or an outside endpoint."""
from pathlib import Path
from types import SimpleNamespace
import tempfile
import unittest
from unittest.mock import patch
import offline


class OfflineTests(unittest.TestCase):
    def test_nonemulator_refused_before_tools(self):
        for serial in ("5554", "192.0.2.5:5555", "emulator-5554;sh", "emulator-5554\n"):
            self.assertFalse(offline.approved_serial(serial))
        self.assertTrue(offline.approved_serial("emulator-5554"))
        with patch.object(offline, "executable") as tool:
            with self.assertRaises(RuntimeError):
                offline.android(SimpleNamespace(serial="physical"))
            tool.assert_not_called()

    def test_only_numeric_metrics(self):
        self.assertEqual(offline.timings("Status: ok\nActivity: fixture/Main\nTotalTime: 42\n"), {"os_total_ms":42})
        self.assertEqual(offline.memory("TOTAL PSS: 2,500 TOTAL RSS: 9,900"), {"total_pss_kib":2500,"total_rss_kib":9900})
        with self.assertRaises(RuntimeError):
            offline.timings("Status: timeout\n")
        self.assertEqual(offline.cpu_ticks("123 (synthetic app) " + " ".join(["1"]*12 + ["6"])), 7)
        self.assertIsNone(offline.cpu_ticks("truncated"))

    def test_trace_filter_distinguishes_inet_and_unix(self):
        self.assertIsNotNone(offline.INET.search(b"connect(4, {sa_family=AF_INET6}, 28) = -1"))
        self.assertIsNone(offline.INET.search(b"sendmsg(4, {sa_family=AF_UNIX}, 16)"))

    def test_existing_app_or_online_emulator_never_installs(self):
        with tempfile.TemporaryDirectory() as folder:
            apk = Path(folder) / "synthetic.apk"
            apk.touch()
            for packages, counts in (("package:ir.dicode.ping.fdroid", "0 0 0 0"), ("", "0 0 0 1")):
                calls = []
                def command(args, **_):
                    calls.append(args)
                    if "badging" in args: return "package: name='ir.dicode.ping.fdroid' versionCode='1' versionName='fixture'"
                    if "ro.kernel.qemu" in args or "sys.boot_completed" in args: return "1"
                    if "ro.build.version.sdk" in args: return "36"
                    if "packages" in args: return packages
                    return counts
                with patch.object(offline, "executable", side_effect=lambda _, n: n), \
                        patch.object(offline.subprocess, "check_output", side_effect=command):
                    with self.assertRaises(RuntimeError):
                        offline.android(SimpleNamespace(serial="emulator-5554",apk=apk,adb=None,aapt2=None,runs=1))
                self.assertFalse(any("install" in cmd or "uninstall" in cmd for cmd in calls))


if __name__ == "__main__":
    unittest.main()
