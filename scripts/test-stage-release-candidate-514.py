#!/usr/bin/env python3
"""Offline fixture tests for the 5.1.4 QA candidate inventory."""
import hashlib
import importlib.util
import json
from pathlib import Path
import tempfile
import unittest

if "candidate" not in globals():
    SPEC = importlib.util.spec_from_file_location("candidate",
                Path(__file__).with_name("stage-release-candidate-514.py"))
    candidate = importlib.util.module_from_spec(SPEC)
    SPEC.loader.exec_module(candidate)

COMMIT = "12" * 20


class MemorySource:
    def __init__(self):
        self.lanes = candidate.inventory()
        self.files = {}
        self.payload = {}
        self.metadata = {
            "version": "5.1.4", "channel": "stable-candidate", "source_sha": COMMIT,
            "lanes": {lane: {"source_sha": COMMIT, "workflow": config["workflow"]}
                      for lane, config in self.lanes.items()},
        }
        self.files[None] = {"candidate.json": json.dumps(self.metadata)}
        for lane, config in self.lanes.items():
            self.files[lane] = {}
            self.payload[lane] = {}
            for name, metadata in config["packages"].items():
                data = name.encode()
                self.payload[lane][name] = data
                manifest = metadata["manifest"]
                self.files[lane].setdefault(manifest, "")
                self.files[lane][manifest] += f"{hashlib.sha256(data).hexdigest()}  {name}\n"

    def names(self, lane=None):
        if lane is None:
            return set(self.files) - {None} | set(self.files[None])
        return set(self.files[lane]) | set(self.payload[lane])

    def set_metadata(self):
        self.files[None]["candidate.json"] = json.dumps(self.metadata)

    def read_small(self, lane, name):
        return self.files[lane][name]

    def digest(self, lane, name):
        return hashlib.sha256(self.payload[lane][name]).hexdigest()


class CandidateTests(unittest.TestCase):
    def setUp(self):
        self.source = MemorySource()

    def check(self, source=None):
        return candidate.check(source or self.source, COMMIT)

    def test_exact_inventory_not_release_approval(self):
        result = self.check()
        packages = result["verified_packages"]
        self.assertEqual(len(packages), 40)
        self.assertEqual(set(packages["DicodePing-5.1.4-tv-universal.apk"]),
                         {"lane", "role", "arch", "manifest", "sha256"})
        self.assertEqual(packages["DicodePing-5.1.4-routeros-arm64.tar"]["arch"], "arm64")
        self.assertIn("DicodePing-5.1.4-linux-x64.AppImage.zsync", packages)
        self.assertNotIn("DicodePing-5.1.4-android9-optimized-arm64-v8a.apk", packages)
        self.assertFalse(result["release_ready"])

    def test_missing_required_artifact(self):
        del self.source.payload["android-main"]["DicodePing-5.1.4-tv-universal.apk"]
        with self.assertRaisesRegex(ValueError, "missing"):
            self.check()

    def test_unqualified_edition_cannot_sneak_in(self):
        self.source.payload["android-main"]["DicodePing-5.1.4-android9-optimized-arm64-v8a.apk"] = b"no"
        with self.assertRaisesRegex(ValueError, "unexpected"):
            self.check()

    def test_prerelease_wrong_version_mixed_commit_and_wrong_lane(self):
        for mutation in [
            {"channel": "prerelease"}, {"version": "5.1.3"},
            {"source_sha": "34" * 20}, {"lanes": {}},
        ]:
            with self.subTest(mutation=mutation):
                self.source.metadata.update(mutation)
                self.source.set_metadata()
                with self.assertRaisesRegex(ValueError, "mismatch"):
                    self.check()
                self.source = MemorySource()

    def test_wrong_version_file(self):
        files = self.source.payload["android-main"]
        files["DicodePing-5.1.3-universal.apk"] = files.pop("DicodePing-5.1.4-universal.apk")
        with self.assertRaisesRegex(ValueError, "unexpected"):
            self.check()

    def test_duplicate_json_keys(self):
        self.source.files[None]["candidate.json"] = '{"version":"5.1.4","version":"5.1.4"}'
        with self.assertRaisesRegex(ValueError, "duplicate metadata"):
            self.check()

    def test_duplicate_misassigned_or_path_checksum_entries(self):
        for mutation, error in [
            (lambda line: line, "duplicate checksum"),
            (lambda line: line.replace("DicodePing-5.1.4-universal.apk", "another.apk"), "unexpected"),
            (lambda line: line.replace("DicodePing-5.1.4-universal.apk", "../another.apk"), "invalid checksum"),
        ]:
            with self.subTest(error=error):
                rows = self.source.files["android-main"]["SHA256SUMS-android.txt"]
                first = rows.splitlines()[0] + "\n"
                self.source.files["android-main"]["SHA256SUMS-android.txt"] += mutation(first)
                with self.assertRaisesRegex(ValueError, error):
                    self.check()
                self.source = MemorySource()

    def test_hash_mismatch(self):
        self.source.payload["android-main"]["DicodePing-5.1.4-tv-universal.apk"] = b"other APK"
        with self.assertRaisesRegex(ValueError, "hash mismatch"):
            self.check()

    def test_file_backed_normalized_layout_and_symlink(self):
        with tempfile.TemporaryDirectory() as work:
            folder = Path(work)
            (folder / "candidate.json").write_text(self.source.read_small(None, "candidate.json"))
            for lane in self.source.lanes:
                dst = folder / lane
                dst.mkdir()
                for name, data in self.source.payload[lane].items():
                    (dst / name).write_bytes(data)
                for name, rows in self.source.files[lane].items():
                    (dst / name).write_text(rows)
            self.assertEqual(len(self.check(candidate.DirectorySource(folder))["verified_packages"]), 40)
            apk = folder / "android-main" / "DicodePing-5.1.4-universal.apk"
            apk.unlink()
            apk.symlink_to(folder / "candidate.json")
            with self.assertRaisesRegex(ValueError, "regular nonempty"):
                self.check(candidate.DirectorySource(folder))


if __name__ == "__main__":
    unittest.main()
