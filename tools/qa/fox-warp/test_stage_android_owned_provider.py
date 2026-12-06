import hashlib
import pathlib
import tempfile
import unittest
from unittest.mock import patch
import warnings
import zipfile

from stage_android_owned_provider import (
    ABI, ASSET, INPUT, LIBRARY, NATIVE_ENTRY, STAGED_ALLOWLIST, STAGED_LIBRARY,
    manifest_bytes, stage, verify_apk,
)
from test_verify_android_owned_provider import fake_elf


class ProviderPackagingTest(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = pathlib.Path(temp.name)
        self.provider = self.root / INPUT
        self.payload = fake_elf()
        self.provider.write_bytes(self.payload)
        self.pin = hashlib.sha256(self.payload).hexdigest()
        self.output = self.root / "staging"
        self.apk = self.root / "fixture.apk"

    def stage(self, *, candidate=None, abi=ABI, pin=None):
        stage(candidate or self.provider, abi, pin or self.pin, self.root, self.output)

    def build_apk(self, names=None, payload=None, metadata=None):
        with zipfile.ZipFile(self.apk, "w") as archive, warnings.catch_warnings():
            warnings.simplefilter("ignore", UserWarning)
            for name in names if names is not None else (NATIVE_ENTRY,):
                archive.writestr(name, self.payload if payload is None else payload)
            archive.writestr(f"assets/{ASSET}", manifest_bytes(self.pin) if metadata is None else metadata)

    @patch("stage_android_owned_provider.verify_native_imports")
    def test_exact_input_stages_only_renamed_library_and_allowlist(self, imports):
        self.stage()
        imports.assert_called_once()
        found = {path.relative_to(self.output) for path in self.output.rglob("*") if path.is_file()}
        self.assertEqual(found, {STAGED_LIBRARY, STAGED_ALLOWLIST})
        self.assertEqual((self.output / STAGED_LIBRARY).read_bytes(), self.payload)
        self.assertEqual((self.output / STAGED_ALLOWLIST).read_bytes(), manifest_bytes(self.pin))
        with self.assertRaisesRegex(ValueError, "overwrite"):
            self.stage()

    @patch("stage_android_owned_provider.verify_native_imports")
    def test_rejects_bad_pin_wrong_abi_and_already_renamed_input(self, imports):
        renamed = self.root / LIBRARY
        renamed.write_bytes(self.payload)
        for kwargs, error in (({"pin": "0" * 64}, "SHA-256"),
                              ({"abi": "x86_64"}, "Only arm64-v8a"),
                              ({"candidate": renamed}, "upstream executable")):
            with self.subTest(kwargs=kwargs), self.assertRaisesRegex(ValueError, error):
                self.stage(**kwargs)
            self.assertFalse(self.output.exists())
        imports.assert_not_called()

    @patch("stage_android_owned_provider.verify_native_imports")
    def test_matching_hash_does_not_allow_wrong_elf_abi(self, imports):
        wrong = fake_elf(machine=62)
        self.provider.write_bytes(wrong)
        with self.assertRaisesRegex(ValueError, "AArch64"):
            self.stage(pin=hashlib.sha256(wrong).hexdigest())
        self.assertFalse(self.output.exists())
        imports.assert_not_called()

    @patch("stage_android_owned_provider.verify_native_imports", side_effect=ValueError("bad imports"))
    def test_failed_native_import_check_leaves_no_stage(self, imports):
        with self.assertRaisesRegex(ValueError, "bad imports"):
            self.stage()
        self.assertFalse(self.output.exists())

    def test_final_apk_must_have_exact_immutable_copy(self):
        self.build_apk()
        verify_apk(self.apk, ABI, self.pin)
        self.build_apk(metadata=manifest_bytes("0" * 64))
        with self.assertRaisesRegex(ValueError, "allowlist"):
            verify_apk(self.apk, ABI, self.pin)
        self.build_apk(payload=self.payload + b"x")
        with self.assertRaisesRegex(ValueError, "SHA-256"):
            verify_apk(self.apk, ABI, self.pin)

    def test_final_apk_rejects_duplicate_wrong_path_and_missing_rename(self):
        for names in ((NATIVE_ENTRY, NATIVE_ENTRY),
                      (NATIVE_ENTRY, f"lib/x86_64/{LIBRARY}"),
                      (f"lib/{ABI}/{INPUT}",),
                      ()):
            with self.subTest(names=names):
                self.build_apk(names=names)
                with self.assertRaisesRegex(ValueError, "correctly named"):
                    verify_apk(self.apk, ABI, self.pin)


if __name__ == "__main__":
    unittest.main()
