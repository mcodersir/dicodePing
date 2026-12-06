#!/usr/bin/env python3
"""Offline adversarial fixtures for the 5.1.4 owned-WARP package comparison."""
from contextlib import contextmanager
import hashlib
import io
import json
import unittest
from unittest.mock import patch
from zipfile import ZipFile

if "shape" not in globals():
    import importlib.util
    from pathlib import Path
    SPEC = importlib.util.spec_from_file_location("shape", Path(__file__).with_name("verify-android-release-shape-514.py"))
    shape = importlib.util.module_from_spec(SPEC)
    SPEC.loader.exec_module(shape)

PROVIDER = b"fixture not an ELF"
PIN = hashlib.sha256(PROVIDER).hexdigest()
SOURCE = "12" * 20
LICENSE_BYTES = b"fixture license"
REQUIRED_FIXTURE = {
    "classes.dex": b"same code",
    "AndroidManifest.xml": b"same identity",
    "resources.arsc": b"same resources",
    "lib/arm64-v8a/libgojni.so": b"same required Xray",
    "lib/arm64-v8a/libsingbox.so": b"same required sing-box",
    "lib/arm64-v8a/libdicodefox.so": b"same required Fox",
}


@contextmanager
def archive(rows):
    sink = io.BytesIO()
    with ZipFile(sink, "w") as app:
        for name, body in rows.items():
            app.writestr(name, body)
    sink.seek(0)
    with ZipFile(sink) as app:
        yield app


class ShapeProof(unittest.TestCase):
    def setUp(self):
        self.payload = {
            shape.NATIVE_ENTRY: PROVIDER,
            "assets/" + shape.ASSET: shape.manifest_bytes(PIN),
            shape.LICENSE: LICENSE_BYTES,
        }

    def check(self, after, *, should_include=True, before=None):
        with archive(REQUIRED_FIXTURE if before is None else before) as baseline, archive(after) as candidate:
            # This fixture is not ELF; keep the real ELF verifier for the CLI and
            # assert its call with the exact staged provider and expected digest.
            with patch.object(shape, "validate_payload") as fingerprint:
                shape.compare(baseline, candidate, expected=should_include,
                              provider_pin=PIN, license_data=LICENSE_BYTES)
                if should_include:
                    fingerprint.assert_called_once_with(PROVIDER, PIN)
                else:
                    fingerprint.assert_not_called()

    def test_allowed_payload_equivalence(self):
        self.check({**REQUIRED_FIXTURE, **self.payload, "META-INF/FIXTURE.SF": b"different signature"})
        self.check(REQUIRED_FIXTURE, should_include=False)

    def test_wrong_abi_and_missing_assets(self):
        wrong = "lib/x86_64/" + shape.NATIVE_ENTRY.rsplit("/", 1)[1]
        bad = {**self.payload}
        bad[wrong] = bad.pop(shape.NATIVE_ENTRY)
        for payload in ({}, bad, {**self.payload, "assets/fox-owned-entry/copy.bin": b"unexpected"}):
            with self.assertRaisesRegex(ValueError, "provider presence"):
                self.check({**REQUIRED_FIXTURE, **payload})

    def test_unqualified_and_reference_presence(self):
        with self.assertRaisesRegex(ValueError, "provider presence"):
            self.check({**REQUIRED_FIXTURE, **self.payload}, should_include=False)
        with self.assertRaisesRegex(ValueError, "ordinary reference"):
            self.check(REQUIRED_FIXTURE, should_include=False, before={**REQUIRED_FIXTURE, **self.payload})

    def test_nonprovider_dex_and_core_mutations_or_missing(self):
        for name in ("classes.dex", "lib/arm64-v8a/libgojni.so"):
            with self.assertRaisesRegex(ValueError, "member bytes"):
                self.check({**REQUIRED_FIXTURE, **self.payload, name: b"another payload"})
        after = {**REQUIRED_FIXTURE, **self.payload}
        del after["lib/arm64-v8a/libsingbox.so"]
        with self.assertRaisesRegex(ValueError, "member names"):
            self.check(after)

    def test_allowlist_licence_and_zip_paths(self):
        for name in ("assets/" + shape.ASSET, shape.LICENSE):
            with self.assertRaisesRegex(ValueError, "stage content changed"):
                self.check({**REQUIRED_FIXTURE, **self.payload, name: b"wrong"})
        with self.assertRaisesRegex(ValueError, "unsafe"):
            self.check({**REQUIRED_FIXTURE, **self.payload, "assets/../other": b"no"})

    def test_provider_pin_delegates_to_real_elf_check(self):
        with self.assertRaisesRegex(ValueError, "Provider SHA-256"):
            shape.validate_payload(b"different provider", PIN)

    def test_exact_reviewed_receipt(self):
        sample = {"source_sha": SOURCE, "scope": "disposable-no-publication",
                  "version": "5.1.4", "provider_sha256": PIN, "license_sha256": "0" * 64,
                  "ordinary": {name: "1" * 64 for name in shape.MAIN},
                  "shaped": {name: "2" * 64 for name in shape.MAIN}, "legacy": "3" * 64}
        data = json.dumps(sample).encode()
        receipt = hashlib.sha256(data).hexdigest()
        self.assertEqual(shape.proof_json(data, receipt_pin=receipt, source_sha=SOURCE, provider_pin=PIN), sample)
        with self.assertRaisesRegex(ValueError, "exact disposable"):
            shape.proof_json(data, receipt_pin=receipt, source_sha="56" * 20, provider_pin=PIN)
        with self.assertRaisesRegex(ValueError, "all required"):
            shape.proof_json(data, receipt_pin="0" * 64, source_sha=SOURCE, provider_pin=PIN)


if __name__ == "__main__":
    unittest.main()
