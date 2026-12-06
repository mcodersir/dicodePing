"""Regression cases for Build Tools 37 signer reports, with no network or private keys."""
import importlib.util
from pathlib import Path
import unittest

path = Path(__file__).with_name("stage-android-upgrade-baselines.py")
spec = importlib.util.spec_from_file_location("stage_android_upgrade_baselines", path)
baseline = importlib.util.module_from_spec(spec)
spec.loader.exec_module(baseline)
EXPECTED = "c1" * 32
FOREIGN = "18" * 32
LEGACY = "Signer #1 certificate SHA-256 digest: "
SDK37 = "V3.0 Signer: certificate SHA-256 digest: "


class OfficialSignerTests(unittest.TestCase):
    def report(self, *lines, count="1"):
        return "\n".join(("Verifies", "Number of signers: " + count, *lines))

    def test_build_tools_37_and_historical_reports(self):
        for prefix in (LEGACY, SDK37):
            with self.subTest(prefix=prefix):
                self.assertTrue(baseline.has_expected_signer(self.report(prefix + EXPECTED.upper(),
                    "V3.0 Signer: public key SHA-256 digest: " + FOREIGN), EXPECTED))

    def test_repeated_same_certificate_across_schemes(self):
        report = self.report("V2 Signer #1: certificate SHA-256 digest: " + EXPECTED,
                             SDK37 + EXPECTED)
        self.assertTrue(baseline.has_expected_signer(report, EXPECTED))

    def test_wrong_multiple_missing_and_unrecognized_certificates_are_rejected(self):
        for report in (
            self.report(SDK37 + FOREIGN),
            self.report(SDK37 + EXPECTED, LEGACY + FOREIGN),
            self.report(SDK37 + EXPECTED, count="2"),
            self.report(SDK37 + EXPECTED, "Number of signers: 1"),
            self.report(SDK37 + EXPECTED[:-1]),
            self.report(SDK37 + EXPECTED, "Unrecognized certificate SHA-256 digest: " + FOREIGN),
            self.report("V3.0 Signer: public key SHA-256 digest: " + EXPECTED),
            SDK37 + EXPECTED,
        ):
            with self.subTest(report=report):
                self.assertFalse(baseline.has_expected_signer(report, EXPECTED))


if __name__ == "__main__":
    unittest.main()
