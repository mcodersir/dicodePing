#!/usr/bin/env python3
"""Offline checks for exact public upgrade-baseline mapping. Never downloads or installs."""
import copy
import hashlib
import importlib.util
import json
from pathlib import Path
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import patch


HERE = Path(__file__).resolve().parent
SPEC = importlib.util.spec_from_file_location("upgrade_baselines", HERE / "stage-android-upgrade-baselines.py")
STAGER = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(STAGER)


class UpgradeBaselinesTest(unittest.TestCase):
    def config(self, version):
        return json.loads((HERE / f"android-upgrade-baselines-{version}.json").read_text())

    def test_explicit_rc_baseline_does_not_change_legacy_set(self):
        older = STAGER.baseline_map(self.config("5.1.3"))
        newer = STAGER.baseline_map(self.config("5.1.4"), "5.1.4")
        self.assertEqual(older, {label: newer[label] for label in older})
        self.assertEqual(set(newer) - set(older), {"5.1.3-arm64-v8a", "5.1.3-primary-universal"})
        self.assertTrue(all(newer[label]["release_tag"] == "v5.1.3-rc.1" for label in set(newer) - set(older)))
        with self.assertRaises(ValueError):
            STAGER.baseline_map(self.config("5.1.4"), "5.1.3")

    def test_wrong_tags_and_asset_names_are_rejected(self):
        original = self.config("5.1.4")
        for value in ("v5.1.3", "v5.1.3-rc.2", "v5.1.3-rc.1/other"):
            with self.subTest(value=value):
                config = copy.deepcopy(original)
                config["baselines"][-1]["release_tag"] = value
                with self.assertRaises(ValueError):
                    STAGER.baseline_map(config, "5.1.4")
        config = copy.deepcopy(original)
        config["baselines"][-1]["asset"] = "DicodePing-5.1.3-android-optimized-universal.apk"
        with self.assertRaises(ValueError):
            STAGER.baseline_map(config, "5.1.4")

    def test_exact_rc_uses_https_and_retains_only_an_older_verified_apk(self):
        config = self.config("5.1.4")
        approved = STAGER.baseline_map(config, "5.1.4")["5.1.3-arm64-v8a"]
        synthetic = b"test APK stub, never install"
        entry = dict(approved, size=len(synthetic), sha256=hashlib.sha256(synthetic).hexdigest())
        cert = config["signer_sha256"]
        self.assertEqual(STAGER.CANDIDATE_CODES["5.1.4"], 55100400)

        for code, allowed in ((55100300, True), (55100200, False), (55100400, False)):
            with self.subTest(code=code), tempfile.TemporaryDirectory() as work:
                out = Path(work)

                def run(argv, **kwargs):
                    if argv[0] == "curl":
                        self.assertEqual(argv[-1], "https://github.com/mcodersir/dicodePing/releases/download/"
                                                    "v5.1.3-rc.1/" + entry["asset"])
                        for flag in ("--proto", "--proto-redir"):
                            self.assertEqual(argv[argv.index(flag) + 1], "=https")
                        Path(argv[argv.index("--output") + 1]).write_bytes(synthetic)
                        return SimpleNamespace(stdout="")
                    if Path(argv[0]).name == "apksigner":
                        return SimpleNamespace(stdout=f"Number of signers: 1\nSigner #1 certificate SHA-256 digest: {cert}\n")
                    if Path(argv[0]).name == "aapt2":
                        return SimpleNamespace(stdout=("package: name='ir.dicode.ping.fdroid' "
                                                       f"versionCode='{code}' versionName='5.1.3'\n"))
                    raise AssertionError(argv[0])

                with patch.object(STAGER.subprocess, "run", side_effect=run):
                    if allowed:
                        STAGER.fetch_verified(entry, config, out, out, 55100400)
                        self.assertEqual((out / (entry["label"] + ".apk")).read_bytes(), synthetic)
                    else:
                        with self.assertRaises(ValueError):
                            STAGER.fetch_verified(entry, config, out, out, 55100400)
                        self.assertEqual(list(out.iterdir()), [])


if __name__ == "__main__":
    unittest.main()
