#!/usr/bin/env python3
"""Offline checks for exact public upgrade-baseline mapping. Never downloads or installs."""
import copy
import hashlib
import importlib.util
import json
import os
import sys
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
        self.assertEqual(set(newer) - set(older), {"5.1.3-arm64-v8a", "5.1.3-primary-universal", STAGER.LEGACY_ANDROID9_LABEL})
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

    def test_legacy_label_is_pinned_to_exact_rc_asset(self):
        config = self.config("5.1.4")
        entry = STAGER.baseline_map(config, "5.1.4")[STAGER.LEGACY_ANDROID9_LABEL]
        self.assertEqual(entry, {
            "label": "5.1.3-android9-optimized-arm64-v8a",
            "version": "5.1.3", "release_tag": "v5.1.3-rc.1",
            "asset": "DicodePing-5.1.3-android9-optimized-arm64-v8a.apk",
            "sha256": "45b5276775dc76c1394dd145b5e8f39af8906197cc6521a35a290f05d7620d9b",
            "size": 65760458,
        })
        other = dict(entry, version="5.1.2", release_tag="v5.1.2",
                     label=entry["label"].replace("5.1.3", "5.1.2"),
                     asset=entry["asset"].replace("5.1.3", "5.1.2"))
        with self.assertRaises(ValueError):
            STAGER.baseline_map(dict(config, baselines=[other]), "5.1.4")

    def test_legacy_fixture_staging_checks_api_abi_and_standalone_identity(self):
        config = self.config("5.1.4")
        approved = STAGER.baseline_map(config, "5.1.4")[STAGER.LEGACY_ANDROID9_LABEL]
        synthetic = b"Android 9 baseline stub"
        entry = dict(approved, size=len(synthetic), sha256=hashlib.sha256(synthetic).hexdigest())
        package = "package: name='ir.dicode.ping.fdroid' versionCode='55100300' versionName='5.1.3'"
        native = "native-code: 'arm64-v8a'"
        options = (
            (package, "sdkVersion:'28'", native, True),
            (package, "minSdkVersion:'28'", native, True),
            (package, "minSdkVersion:'29'", native, False),
            (package, "", native, False),
            (package, "sdkVersion:'28'\nminSdkVersion:'28'", native, False),
            (package, "minSdkVersion:'28'", "native-code: 'arm64-v8a' 'x86_64'", False),
            (package, "minSdkVersion:'28'", "", False),
            (package + " split='base'", "minSdkVersion:'28'", native, False),
            (package, "minSdkVersion:'28'", native + "\napplication-debuggable", False),
        )
        for identity, sdk, abi, allowed in options:
            with self.subTest(sdk=sdk, abi=abi, identity=identity), tempfile.TemporaryDirectory() as work:
                out = Path(work)

                def run(argv, **kwargs):
                    if argv[0] == "curl":
                        self.assertEqual(argv[-1], "https://github.com/mcodersir/dicodePing/releases/download/"
                                                    "v5.1.3-rc.1/" + approved["asset"])
                        Path(argv[argv.index("--output") + 1]).write_bytes(synthetic)
                        return SimpleNamespace(stdout="")
                    if Path(argv[0]).name == "apksigner":
                        self.assertEqual(argv[argv.index("--min-sdk-version") + 1], "28")
                        return SimpleNamespace(stdout="Number of signers: 1\nSigner #1 certificate SHA-256 digest: "
                                                       + config["signer_sha256"] + "\n")
                    if Path(argv[0]).name == "aapt2":
                        return SimpleNamespace(stdout="\n".join((identity, sdk, abi)))
                    raise AssertionError(argv[0])

                with patch.object(STAGER.subprocess, "run", side_effect=run):
                    if allowed:
                        STAGER.fetch_verified(entry, config, out, out, 55100400)
                        self.assertEqual((out / (entry["label"] + ".apk")).read_bytes(), synthetic)
                    else:
                        with self.assertRaisesRegex(ValueError, "Android 9 baseline"):
                            STAGER.fetch_verified(entry, config, out, out, 55100400)
                        self.assertEqual(list(out.iterdir()), [])

    def test_default_staging_does_not_mix_the_legacy_fixture_into_main_matrix(self):
        for labels in ([], [STAGER.LEGACY_ANDROID9_LABEL]):
            with self.subTest(labels=labels), tempfile.TemporaryDirectory() as work:
                args = ["stage-android-upgrade-baselines.py", "--out", work, "--candidate-version", "5.1.4", *labels]
                with patch.object(STAGER, "ROOT", HERE.parent), patch.object(sys, "argv", args), \
                     patch.dict(os.environ, {"ANDROID_HOME": work}), patch.object(STAGER, "fetch_verified") as fetch:
                    STAGER.main()
                staged = [call.args[0]["label"] for call in fetch.call_args_list]
                if labels:
                    self.assertEqual(staged, labels)
                else:
                    self.assertEqual(set(staged), set(STAGER.baseline_map(self.config("5.1.4"), "5.1.4"))
                                     - {STAGER.LEGACY_ANDROID9_LABEL})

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
