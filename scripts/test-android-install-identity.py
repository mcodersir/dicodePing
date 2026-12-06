#!/usr/bin/env python3
"""Offline tests for strict evidence parsing and enforcement (no ADB/device needed)."""

import hashlib
import io
import unittest
from types import SimpleNamespace

from android_install_identity import (
    InstallEvidenceError, parse_apk_path, parse_app_uid, parse_app_version,
    parse_remote_hash, verify_identity,
)


PACKAGE = "ir.dicode.ping.fdroid"
PATH = "/data/app/~~Abc-D_ef==/ir.dicode.ping.fdroid-xyz==/base.apk"
DATA = b"exact fixture apk"
DIGEST = hashlib.sha256(DATA).hexdigest()


def dump(code=55100400, name="5.1.4", package=PACKAGE):
    return f"""Dexopt state:
Packages:
  Package [{package}] (a5fe0f):
    appId=10254
    versionCode={code} minSdk=29 targetSdk=36
    versionName={name}
    User 0: installed=true hidden=false
"""


def device(*, code=55100400, name="5.1.4", uid=10254, path=PATH, digest=DIGEST, fail=None):
    outputs = {
        ("shell", "pm", "list", "packages", "--user", "0", "-U", PACKAGE): f"package:{PACKAGE} uid:{uid}\n",
        ("shell", "pm", "path", "--user", "0", PACKAGE): f"package:{path}\n",
        ("shell", "sha256sum", path): f"{digest}  {path}\n",
        ("shell", "dumpsys", "package", PACKAGE): dump(code, name),
    }
    def adb(*args):
        return SimpleNamespace(returncode=int(fail is not None and fail in args), stdout=outputs[args])
    return adb


APK = SimpleNamespace(open=lambda mode: io.BytesIO(DATA))


class IdentityEvidenceTests(unittest.TestCase):
    def test_exact_package_version_is_selected_with_noise(self):
        output = dump(package=PACKAGE + ".copy", code=1, name="5.1.4.0") + dump()
        self.assertEqual(parse_app_version(output, PACKAGE), (55100400, "5.1.4"))

    def test_other_or_duplicate_package_rejected(self):
        for output in (dump(package=PACKAGE + ".copy"), dump() + dump()):
            with self.subTest(output=output), self.assertRaises(InstallEvidenceError):
                parse_app_version(output, PACKAGE)

    def test_duplicate_or_non_numeric_version_rejected(self):
        for output in (dump(code="55100400oops"), dump() + "    versionName=5.1.4\n"):
            with self.subTest(output=output), self.assertRaises(InstallEvidenceError):
                parse_app_version(output, PACKAGE)

    def test_primary_uid_is_exact_and_unambiguous(self):
        line = f"package:{PACKAGE} uid:10254"
        self.assertEqual(parse_app_uid(line + f"\npackage:{PACKAGE}.test uid:10255", PACKAGE), 10254)
        for output in (line + "\n" + line, line.replace("10254", "110254"), f"package:{PACKAGE}.test uid:10255"):
            with self.subTest(output=output), self.assertRaises(InstallEvidenceError):
                parse_app_uid(output, PACKAGE)

    def test_single_safe_base_path(self):
        self.assertEqual(parse_apk_path(f"package:{PATH}\n"), PATH)
        for extra in (
            f"package:{PATH}\npackage:{PATH.replace('base.apk','split_config.apk')}\n",
            "package:/data/app/../base.apk",
            "package:/data/app/good;bad/base.apk",
            "package:/system/app/test/base.apk",
            "package:/data/app/good/other.apk",
        ):
            with self.subTest(extra=extra), self.assertRaises(InstallEvidenceError):
                parse_apk_path(extra)

    def test_hash_exact_path_and_one_result(self):
        line = f"{DIGEST}  {PATH}\n"
        self.assertEqual(parse_remote_hash(line, PATH), DIGEST)
        for output in (line + line, line.replace("base.apk", "other.apk"), f"{DIGEST}\n"):
            with self.subTest(output=output), self.assertRaises(InstallEvidenceError):
                parse_remote_hash(output, PATH)

    def test_full_identity_happy_path_and_baseline_without_version(self):
        self.assertEqual(verify_identity(device(), PACKAGE, APK, expected_version=(55100400, "5.1.4"), prior_uid=10254), 10254)
        self.assertEqual(verify_identity(device(code=12345, name="some-baseline"), PACKAGE, APK), 10254)

    def test_verifier_rejects_uid_code_name_hash_and_adb_failures(self):
        for bad in (
            dict(uid=10255), dict(code=55100401), dict(name="5.1.4-rc.1"),
            dict(digest="0" * 64), dict(fail="sha256sum"),
        ):
            with self.subTest(bad=bad), self.assertRaises(InstallEvidenceError):
                verify_identity(device(**bad), PACKAGE, APK, expected_version=(55100400, "5.1.4"), prior_uid=10254)


if __name__ == "__main__":
    unittest.main()
