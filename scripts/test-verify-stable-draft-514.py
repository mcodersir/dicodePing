#!/usr/bin/env python3
"""Offline tests; never call apksigner or access a real release."""
import hashlib
import importlib.util
import json
from pathlib import Path
import tempfile
import unittest

if "guard" not in globals():
    SPEC = importlib.util.spec_from_file_location("draft_guard",
                Path(__file__).with_name("verify-stable-draft-514.py"))
    guard = importlib.util.module_from_spec(SPEC)
    SPEC.loader.exec_module(guard)
    inventory = guard.sibling("stage-release-candidate-514.py").inventory()

COMMIT = "12" * 20


class StableDraftTests(unittest.TestCase):
    def setUp(self):
        required, self.optional = guard.allowed_inventory(inventory)
        self.bytes = {name: name.encode() for name in required if name != guard.CHECKSUMS}
        self.bytes[guard.CHECKSUMS] = "".join(
            f"{hashlib.sha256(data).hexdigest()}  {name}\n"
            for name, data in self.bytes.items()
        ).encode()
        self.document = {"repository": "mcodersir/dicodePing", "source_sha": COMMIT,
                         "tag": "v5.1.4", "prerelease": False, "assets": []}
        for name, (role, arch) in required.items():
            data = self.bytes[name]
            self.document["assets"].append({
                "name": name, "role": role, "arch": arch,
                "size": len(data), "sha256": hashlib.sha256(data).hexdigest(),
            })

    def reviewed(self, *, digest=None, source=COMMIT):
        data = json.dumps(self.document).encode()
        return guard.reviewed_inventory(data, digest or hashlib.sha256(data).hexdigest(), source, inventory)

    def draft(self, rows):
        return {"id": 13, "url": "https://api.github.com/repos/mcodersir/dicodePing/releases/13", "tag_name": "v5.1.4", "target_commitish": COMMIT, "draft": True,
                "prerelease": False, "assets": [
                    {"name": name, "size": row["size"], "state": "uploaded",
                     "digest": "sha256:" + row["sha256"],
                     "browser_download_url": guard.BASE + name}
                    for name, row in rows.items()
                ]}

    def test_exact_metadata(self):
        rows = self.reviewed()
        self.assertIn("DicodePing-5.1.4-android9-optimized-arm64-v8a.apk", rows)
        guard.verify_draft(self.draft(rows), rows, COMMIT)

    def test_wrong_approval_digest_or_sha(self):
        with self.assertRaisesRegex(ValueError, "reviewed SHA"):
            self.reviewed(digest="0" * 64)
        with self.assertRaisesRegex(ValueError, "exact stable release"):
            self.reviewed(source="45" * 20)

    def test_draft_intent_and_source(self):
        rows = self.reviewed()
        for change in ({"tag_name": "v5.1.3"}, {"target_commitish": "main"}, {"draft": False},
                       {"prerelease": True}, {"url": "https://api.github.com/repos/other/repo/releases/13"}):
            with self.subTest(change=change):
                with self.assertRaisesRegex(ValueError, "exact stable draft"):
                    guard.verify_draft({**self.draft(rows), **change}, rows, COMMIT)

    def test_stale_name_wrong_role_or_copy(self):
        clean = self.document["assets"][0].copy()
        for change in ({"name": "../credential"}, {"arch": "x86"}, {"role": "unsupported"},
                       {"name": clean["name"].replace("5.1.4", "5.1.3")}):
            self.document["assets"][0] = {**clean, **change}
            with self.assertRaisesRegex(ValueError, "unrecognized"):
                self.reviewed()

    def test_wrong_or_missing_draft_assets(self):
        rows = self.reviewed()
        for key, value in (("digest", "sha256:" + "0" * 64), ("size", 0), ("state", "new"),
                           ("browser_download_url", "https://example.invalid/")):
            draft = self.draft(rows)
            draft["assets"][0][key] = value
            with self.assertRaisesRegex(ValueError, "does not match"):
                guard.verify_draft(draft, rows, COMMIT)
        draft = self.draft(rows)
        draft["assets"].pop()
        with self.assertRaisesRegex(ValueError, "every approved asset"):
            guard.verify_draft(draft, rows, COMMIT)

    def test_mandatory_legacy_and_full_optional_group(self):
        name = "DicodePing-5.1.4-android9-optimized-arm64-v8a.apk"
        legacy = next(row for row in self.document["assets"] if row["name"] == name)
        self.document["assets"].remove(legacy)
        with self.assertRaisesRegex(ValueError, "missing reviewed"):
            self.reviewed()
        self.document["assets"].append(legacy)
        name, (role, arch) = next(iter(self.optional.items()))
        self.document["assets"].append({"name": name, "role": role, "arch": arch,
                                        "size": 1, "sha256": "0" * 64})
        with self.assertRaisesRegex(ValueError, "complete ABI group"):
            self.reviewed()

    def test_duplicate_json_and_draft_asset(self):
        with self.assertRaisesRegex(ValueError, "duplicate JSON"):
            guard.load_object('{"tag":1,"tag":2}')
        rows = self.reviewed()
        draft = self.draft(rows)
        draft["assets"].append(draft["assets"][0].copy())
        with self.assertRaisesRegex(ValueError, "duplicate"):
            guard.verify_draft(draft, rows, COMMIT)

    def test_local_bytes_and_no_extra_files(self):
        rows = self.reviewed()
        with tempfile.TemporaryDirectory() as work:
            folder = Path(work)
            for name, data in self.bytes.items():
                (folder / name).write_bytes(data)
            guard.verify_files(folder, rows)
            extra = folder / "test-signing-key-not-allowed.jks"
            extra.write_bytes(b"fixture")
            with self.assertRaisesRegex(ValueError, "local asset filenames"):
                guard.verify_files(folder, rows)
            extra.unlink()
            target = folder / next(iter(rows))
            target.write_bytes(b"x" * target.stat().st_size)
            with self.assertRaisesRegex(ValueError, "local asset hash mismatch"):
                guard.verify_files(folder, rows)


if __name__ == "__main__":
    unittest.main()
