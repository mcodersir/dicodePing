import hashlib
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from release_asset_policy_5196 import MANIFESTS, PACKAGES, WEBSITE, VERSION, read_checksums, require_website, verify_local, verify_draft

SCRIPTS = Path(__file__).resolve().parent


class ReleaseAssetContractTest(unittest.TestCase):
    def setUp(self):
        self.tmp = Path(self.enterContext(tempfile.TemporaryDirectory()))
        self.root = self.tmp / "artifacts"
        self.root.mkdir()
        for name in PACKAGES:
            (self.root / name).write_bytes(name.encode())
        for manifest, files in MANIFESTS.items():
            (self.root / manifest).write_text(''.join(f'{self.digest(name)}  {name}\n' for name in sorted(files)))
        self.page = self.tmp / "index.html"
        self.page.write_text(''.join(f'<a data-asset="{name.removeprefix("DicodePing-5.1.96-")}" href="https://github.com/mcodersir/dicodePing/releases/download/v{VERSION}/{name}"></a>' for name in sorted(WEBSITE)))
        self.release = {"tag_name": f"v{VERSION}", "draft": True, "prerelease": False,
            "assets": [{"name": name, "size": (self.root / name).stat().st_size, "digest": "sha256:" + self.digest(name), "state": "uploaded"} for name in sorted(PACKAGES | MANIFESTS.keys())]}

    def digest(self, name):
        return hashlib.sha256((self.root / name).read_bytes()).hexdigest()

    def test_exact_contract_and_actual_staging_entry_point(self):
        require_website(self.page)
        checksums = read_checksums(self.root)
        verify_local(self.root, checksums)
        verify_draft(self.release, self.root, checksums)
        subprocess.run([sys.executable, str(SCRIPTS / "stage-release-assets.py"), str(self.root), str(self.page), VERSION], cwd=self.tmp, check=True)
        self.assertEqual(len(list((self.tmp / "release-assets").iterdir())), 69)
        metadata = self.tmp / "release.json"
        metadata.write_text(json.dumps(self.release))
        subprocess.run([sys.executable, str(SCRIPTS / "verify-release-draft-5196.py"), str(metadata), str(self.root), str(self.page)], check=True)

    def test_legacy_missing_packages_and_unknown_files_fail(self):
        legacy = self.root / "DicodePing-5.1.96-windows-legacy-x86-portable.zip"
        legacy.unlink()
        with self.assertRaises(ValueError):
            verify_local(self.root, read_checksums(self.root))
        legacy.write_bytes(legacy.name.encode())
        (self.root / "unexpected.txt").write_text("no")
        with self.assertRaises(ValueError):
            verify_local(self.root, read_checksums(self.root))

    def test_swapped_manifests_duplicate_checksums_and_checksum_mismatch_fail(self):
        manifest = self.root / "SHA256SUMS-windows-legacy.txt"
        original = manifest.read_text()
        manifest.write_text(original + original)
        with self.assertRaises(ValueError):
            read_checksums(self.root)
        manifest.write_text(original)
        package = next(iter(PACKAGES))
        (self.root / package).write_bytes(b"corrupt")
        with self.assertRaises(ValueError):
            verify_local(self.root, read_checksums(self.root))

    def test_website_or_uploaded_assets_cannot_be_substituted(self):
        original = self.page.read_text()
        self.page.write_text(original.replace("windows-legacy-x86-portable.zip", "fake.zip"))
        with self.assertRaises(ValueError):
            require_website(self.page)
        checksums = read_checksums(self.root)
        original_digest = self.release["assets"][0]["digest"]
        self.release["assets"][0]["digest"] = "sha256:" + "0" * 64
        with self.assertRaises(ValueError):
            verify_draft(self.release, self.root, checksums)
        self.release["assets"][0]["digest"] = original_digest
        self.release["assets"].append(self.release["assets"][0])
        with self.assertRaises(ValueError):
            verify_draft(self.release, self.root, checksums)

if __name__ == "__main__":
    unittest.main()

