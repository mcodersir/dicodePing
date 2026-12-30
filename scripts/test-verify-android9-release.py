#!/usr/bin/env python3
"""Unit checks for the official Android 9 release verifier's closed version policy."""
import importlib.util
import pathlib
import unittest

SCRIPT = pathlib.Path(__file__).with_name("verify-android9-release.py")
spec = importlib.util.spec_from_file_location("verify_android9_release", SCRIPT)
policy = importlib.util.module_from_spec(spec)
spec.loader.exec_module(policy)


def package(version, code):
    return (
        f"package: name='ir.dicode.ping.fdroid' versionCode='{code}' "
        f"versionName='{version}' platformBuildVersionName='16' compileSdkVersion='37'\n"
        "sdkVersion:'28'\n"
        "targetSdkVersion:'36'\n"
        "native-code: 'arm64-v8a'\n"
    )


class LegacyAndroidReleasePolicyTest(unittest.TestCase):
    def test_existing_default_and_explicit_new_version(self):
        self.assertEqual("5.1.3", policy.DEFAULT_VERSION)
        for version, code in (("5.1.3", "55100300"), ("5.1.4", "55100400"), ("5.1.5", "55100500")):
            with self.subTest(version=version):
                policy.verify_filename(pathlib.Path(f"DicodePing-{version}-android9-optimized-arm64-v8a.apk"), version)
                policy.verify_badging(package(version, code), version)
        for abi in ("arm64-v8a", "armeabi-v7a"):
            for version in ("5.1.9", "5.1.91", "5.1.92", "5.1.93", "5.1.94", "5.1.95", "5.1.96", "5.1.97"):
                with self.subTest(version=version, abi=abi):
                    policy.verify_filename(pathlib.Path(f"DicodePing-{version}-android9-optimized-{abi}.apk"), version, abi)

    def test_unqualified_versions_stay_closed(self):
        for version in ("", "5.1.2", "5.1.4-dev", "5.1.4-rc.1", "5.1.6"):
            with self.subTest(version=version), self.assertRaises(SystemExit):
                policy.release_code(version)

    def test_disposable_or_other_version_filename_is_rejected(self):
        for filename in (
            "qa-disposable-signed-5.1.4-api28-arm64-v8a.apk",
            "DicodePing-5.1.3-android9-optimized-arm64-v8a.apk",
            "DicodePing-5.1.4-android9-optimized-x86_64.apk",
            "DicodePing-5.1.4-arm64-v8a.apk",
        ):
            with self.subTest(filename=filename), self.assertRaises(SystemExit):
                policy.verify_filename(pathlib.Path(filename), "5.1.4")

    def test_exact_package_version_and_variant_are_required(self):
        base = package("5.1.4", "55100400")
        for actual in (
            package("5.1.3", "55100300"),
            package("5.1.4", "55100300"),
            package("5.1.4-dev", "55100400"),
            base.replace("ir.dicode.ping.fdroid", "ir.dicode.ping.tv"),
            base.replace("platformBuildVersionName", "split"),
            base.replace("platformBuildVersionName='16'", "versionCode='55100400'"),
            base + base,
        ):
            with self.subTest(actual=actual), self.assertRaises(SystemExit):
                policy.verify_badging(actual, "5.1.4")

    def test_badging_rejects_nonlegacy_sdk_wrong_arch_and_debug(self):
        base = package("5.1.4", "55100400")
        for actual in (
            base.replace("sdkVersion:'28'", "sdkVersion:'29'"),
            base.replace("targetSdkVersion:'36'", "targetSdkVersion:'37'"),
            base.replace("'arm64-v8a'", "'arm64-v8a' 'x86_64'"),
            base + "application-debuggable\n",
            base + "minSdkVersion:'28'\n",
        ):
            with self.subTest(actual=actual), self.assertRaises(SystemExit):
                policy.verify_badging(actual, "5.1.4")

    def test_only_the_designated_single_official_identity_is_accepted(self):
        key = policy.CERT
        signer = f"Number of signers: 1\nSigner #1 certificate SHA-256 digest: {key}\n"
        policy.verify_signer(signer)
        for actual in (
            signer.replace(key, "a" * 64),
            signer.replace("signers: 1", "signers: 2"),
            signer.split("\n", 1)[1],
            signer + f"Signer #2 certificate SHA-256 digest: {'a' * 64}\n",
            signer + "Number of signers: 1\n",
        ):
            with self.subTest(actual=actual), self.assertRaises(SystemExit):
                policy.verify_signer(actual)


if __name__ == "__main__":
    unittest.main()
