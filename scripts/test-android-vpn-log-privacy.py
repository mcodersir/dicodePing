"""Guard the VPN service's error logs against profile and settings disclosure."""

import re
import unittest
from pathlib import Path


class VpnLogPrivacyTest(unittest.TestCase):
    def test_vpn_service_logs_only_categorical_configuration_failures(self):
        path = (Path(__file__).resolve().parents[1]
                / "apps/android/app/src/main/java/com/v2ray/ang/service/CoreVpnService.kt")
        source = path.read_text(encoding="utf-8")
        logs = re.findall(r"^\s*LogUtil\.[ew]\(AppConfig\.TAG, (.+)\)$", source, re.MULTILINE)
        self.assertTrue(any("Android rejected a configured DNS server" in log for log in logs))
        self.assertTrue(any("Failed to close interface" in log for log in logs))
        self.assertTrue(any("IPv6 establish failed" in log for log in logs))
        for log in logs:
            with self.subTest(log=log):
                self.assertNotRegex(log, r"getSelectServer\(|\$server\b|\.(message|localizedMessage)\b")
                self.assertTrue(log.endswith('"'), "Do not attach an exception with private settings")


    def test_notification_stats_logs_only_a_categorical_failure(self):
        path = (Path(__file__).resolve().parents[1]
                / "apps/android/app/src/main/java/com/v2ray/ang/handler/NotificationManager.kt")
        source = path.read_text(encoding="utf-8")
        loop = source.split("fun startSpeedNotification()", 1)[1].split(
            "fun showNotification(", 1)[0]
        self.assertRegex(loop, r"catch \(cancelled: CancellationException\) \{\s+throw cancelled")
        logs = re.findall(r"^\s*LogUtil\.[ew]\(AppConfig\.TAG, (.+)\)$", loop, re.MULTILINE)
        self.assertEqual(logs, ['"Traffic stats query failed; retrying"'])


if __name__ == "__main__":
    unittest.main()
