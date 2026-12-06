"""Offline and synthetic package-collection tests; no release or GitHub calls."""
import importlib.util
import json
from pathlib import Path
import tempfile
import unittest

spec = importlib.util.spec_from_file_location("collect", Path(__file__).with_name("collect-513-rc.py"))
collect = importlib.util.module_from_spec(spec)
spec.loader.exec_module(collect)


class CollectionTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.incoming = self.root / "incoming"
        self.ready = self.root / "ready"
        self.info = collect.provenance("e" * 40, "123", "2")

    def populate(self, group):
        directory = self.root / group
        directory.mkdir()
        for filename in collect.roles(group):
            (directory / filename).write_bytes(filename.encode())
        return directory

    def complete(self):
        for group in collect.PRIMARY_GROUPS:
            collect.stage(group, [self.populate(group)], self.incoming / group, self.info)

    def test_exact_inventory_platforms_roles_and_sorted_sums(self):
        self.complete()
        collect.aggregate(self.incoming, self.ready, self.info)
        manifest = json.loads((self.ready / collect.MANIFEST).read_text())
        self.assertEqual(len(manifest["assets"]), 41)
        self.assertEqual(manifest["tag"], "v5.1.3-rc.1")
        names = [entry["name"] for entry in manifest["assets"]]
        self.assertEqual(names, sorted(names))
        self.assertEqual(len((self.ready / "SHA256SUMS.txt").read_text().splitlines()), 41)
        names_roles = {entry["name"]: entry["role"] for entry in manifest["assets"]}
        self.assertEqual(names_roles["DicodePing-5.1.3-android-aether-x86_64.apk"], "android-api29-aether-split")
        self.assertNotIn("DicodePing-5.1.3-android-aether-x86.apk", names)
        self.assertNotIn("DicodePing-5.1.3-android9-optimized-arm64-v8a.apk", names)

    def test_stage_accepts_only_expected_legacy_release_name(self):
        group = "android9-arm64"
        src = self.populate(group)
        (src / "DicodePing-5.1.3-api28-proof-x86_64.apk").write_bytes(b"debug")
        (src / "example-signing-material.jks").write_bytes(b"mock")
        collect.stage(group, [src], self.ready, self.info)
        self.assertEqual({p.name for p in self.ready.iterdir()}, {*collect.roles(group), collect.MANIFEST})

    def test_modified_bytes_rejected(self):
        self.complete()
        (self.incoming / "linux-x64" / "DicodePing-5.1.3-linux-x64.deb").write_bytes(b"modified")
        with self.assertRaisesRegex(ValueError, "checksum"):
            collect.aggregate(self.incoming, self.ready, self.info)
        self.assertFalse(self.ready.exists())

    def test_wrong_role_rejected(self):
        self.complete()
        metadata = self.incoming / "android" / collect.MANIFEST
        changed = json.loads(metadata.read_text())
        changed["assets"][0]["role"] = "desktop-optimized"
        collect.write_json(metadata, changed)
        with self.assertRaisesRegex(ValueError, "role"):
            collect.aggregate(self.incoming, self.ready, self.info)

    def test_wrong_attempt_rejected(self):
        self.complete()
        with self.assertRaisesRegex(ValueError, "provenance"):
            collect.aggregate(self.incoming, self.ready, {**self.info, "runAttempt": "1"})

    def test_missing_and_duplicate_assets_rejected(self):
        folder = self.populate("android")
        with self.assertRaisesRegex(ValueError, "duplicate"):
            collect.stage("android", [folder, folder], self.ready, self.info)
        (folder / "DicodePing-5.1.3-universal.apk").unlink()
        with self.assertRaisesRegex(ValueError, "missing candidate assets"):
            collect.stage("android", [folder], self.ready, self.info)

    def test_extra_collected_file_rejected(self):
        self.complete()
        (self.incoming / "android" / "stray.txt").write_text("stray")
        with self.assertRaisesRegex(ValueError, "unexpected"):
            collect.aggregate(self.incoming, self.ready, self.info)


if __name__ == "__main__":
    unittest.main()
