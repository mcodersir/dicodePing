#!/usr/bin/env python3
"""Check that optional desktop assets each contain one core and are checksummed."""

import hashlib
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from zipfile import ZipFile


SCRIPT = Path(__file__).with_name("package-optional-cores.py")
CORES = {"aether": "aether", "sing_box": "sing-box", "mihomo": "mihomo"}


class OptionalCorePackaging(unittest.TestCase):
    def test_platform_packages(self):
        for platform, extension in (("linux-x64", ""), ("windows-x64", ".exe")):
            with self.subTest(platform=platform), tempfile.TemporaryDirectory() as work:
                root = Path(work)
                dist = root / "dist"
                dist.mkdir()
                names = CORES | {"fox": "dicode-fox", "xray": "xray"}
                for folder, executable in names.items():
                    binary = root / f"publish/bin/{folder}/{executable}{extension}"
                    binary.parent.mkdir(parents=True)
                    binary.write_text(folder, encoding="utf-8")
                    binary.chmod(0o755)
                nested = root / "publish/bin/aether/pt/helper.txt"
                nested.parent.mkdir()
                nested.write_text("Aether support file", encoding="utf-8")
                subprocess.run([sys.executable, str(SCRIPT.resolve()), "--platform", platform, "--version", "5.1.2"], cwd=work, check=True)

                prefix = f"DicodePing-5.1.2-{platform}"
                def entries(suffix):
                    with ZipFile(dist / f"{prefix}-{suffix}.zip") as archive:
                        return set(archive.namelist())

                for folder, slug in CORES.items():
                    expected = {f"{folder}/{slug}{extension}"}
                    if folder == "aether":
                        expected.add("aether/pt/helper.txt")
                    self.assertSetEqual(entries(f"optional-{slug}"), expected)
                self.assertEqual({name.split("/")[0] for name in entries("optional-cores")}, set(CORES))
                self.assertEqual(entries("optimized"), {f"bin/fox/dicode-fox{extension}", f"bin/xray/xray{extension}"})

                manifest = (dist / f"SHA256SUMS-{platform}.txt").read_text(encoding="utf-8")
                manifest_rows = dict(reversed(row.split("  ", 1)) for row in manifest.splitlines())
                self.assertEqual(len(manifest_rows), 5)
                for file, digest in manifest_rows.items():
                    self.assertEqual(hashlib.sha256((dist / file).read_bytes()).hexdigest(), digest)


if __name__ == "__main__":
    unittest.main()
