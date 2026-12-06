#!/usr/bin/env python3
"""Offline acceptance and rejection tests for the disposable verifier."""
import base64
import hashlib
import importlib.util
import pathlib
import unittest

spec = importlib.util.spec_from_file_location(
    "disposable_api28", pathlib.Path(__file__).with_name("verify-android9-disposable-proof.py"))
proof = importlib.util.module_from_spec(spec)
spec.loader.exec_module(proof)

BADGING = """package: name='ir.dicode.ping.fdroid' versionCode='55100400' versionName='5.1.4' compileSdkVersion='37'
sdkVersion:'28'
targetSdkVersion:'36'
native-code: 'arm64-v8a'
"""
# Synthetic certificate bytes exercise the output parser; apksigner verifies the
# X.509 structure and package signatures before the production call to the parser.
DER = b"fixture-certificate-der"
CERT = hashlib.sha256(DER).hexdigest()
PEM = ("-----BEGIN CERTIFICATE-----\n" + base64.b64encode(DER).decode("ascii")
       + "\n-----END CERTIFICATE-----\n")
SIGNER = "Number of signers: 1\n" + "Signer #1 certificate SHA-256 digest: " + CERT + "\n" + PEM
NATIVE = [f"lib/arm64-v8a/{name}" for name in sorted(proof.REQUIRED)]


class DisposableProofTests(unittest.TestCase):
    def test_badging_accepts_both_exact_minimum_labels(self):
        proof.verify_badging(BADGING)
        proof.verify_badging(BADGING.replace("sdkVersion:", "minSdkVersion:"))

    def test_badging_rejects_mismatches_and_duplicates(self):
        for bad in (BADGING.replace("55100400", "55100300"), BADGING.replace("5.1.4", "5.1.4-dev"),
                    BADGING.replace("fdroid", "tv"), BADGING.replace("'28'", "'29'"),
                    BADGING + "minSdkVersion:'28'\n", BADGING + "targetSdkVersion:'36'\n",
                    BADGING.replace("compileSdkVersion", "split"),
                    BADGING.replace("'arm64-v8a'", "'arm64-v8a' 'x86_64'"),
                    BADGING + "application-debuggable\n"):
            with self.subTest(bad=bad), self.assertRaises(ValueError):
                proof.verify_badging(bad)

    def test_one_expected_nonofficial_signer_only(self):
        for report in (SIGNER, SIGNER.replace("Signer #1", "Signer (minSdkVersion=28, maxSdkVersion=36)"),
                       "Number of signers: 1\n" + PEM):
            proof.verify_certs(report, CERT)
        for signature, expected in ((SIGNER, "b" * 64), (SIGNER, "bogus"),
                                    (SIGNER, proof.OFFICIAL_CERT),
                                    (SIGNER + PEM, CERT),
                                    (SIGNER.replace("signers: 1", "signers: 2"), CERT),
                                    (SIGNER + "Number of signers: 1\n", CERT),
                                    (PEM, CERT), (SIGNER.replace(PEM, ""), CERT),
                                    (SIGNER.replace("BEGIN CERTIFICATE", "BEGIN PUBLIC KEY"), CERT),
                                    (SIGNER.replace(PEM, PEM.replace("Zml4", "*ml4")), CERT)):
            with self.subTest(signature=signature, expected=expected), self.assertRaises(ValueError):
                proof.verify_certs(signature, expected)

    def test_exact_native_scope_and_forbidden_provider(self):
        self.assertEqual(proof.REQUIRED, proof.validate_native_names(NATIVE))
        for bad in (NATIVE[1:], NATIVE + [NATIVE[0]],
                    NATIVE + ["lib/x86_64/libmmkv.so"],
                    NATIVE + ["lib/arm64-v8a/libaether.so"],
                    NATIVE + ["lib/arm64-v8a/libdicode_fox_owned_entry.so"],
                    NATIVE + ["assets/dicode/fox-owned-entry/allowlist-v1.json"]):
            with self.subTest(bad=bad), self.assertRaises(ValueError):
                proof.validate_native_names(bad)


if __name__ == "__main__":
    unittest.main()
