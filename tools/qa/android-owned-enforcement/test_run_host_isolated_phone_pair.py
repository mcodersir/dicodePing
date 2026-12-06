from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch

import run_host_isolated_phone_pair as gate


def authorized():
    return {"GITHUB_ACTIONS": "true", "RUNNER_ENVIRONMENT": "github-hosted",
            "GITHUB_REPOSITORY": gate.REPO, "GITHUB_REF": gate.PRODUCER_REF,
            "GITHUB_EVENT_NAME": "push",
            "GITHUB_WORKFLOW_REF": f"{gate.REPO}/{gate.PRODUCER_PATH}@{gate.PRODUCER_REF}",
            "GITHUB_SHA": "b" * 40, "GITHUB_WORKFLOW_SHA": "b" * 40,
            "QA_SOURCE": "a" * 40, "QA_WORKFLOW_SHA": "b" * 40,
            "GITHUB_RUN_ID": "321", "GITHUB_RUN_ATTEMPT": "1",
            "QA_DEBUG_SHA256": "d" * 64, "QA_INSTRUMENTATION_SHA256": "e" * 64,
            "QA_NATIVE_SHA256": "f" * 64, "QA_PROVENANCE_SHA256": "1" * 64}


class OwnedPairHostTest(unittest.TestCase):
    def test_explicit_opt_in_and_exact_same_job_source_without_any_token(self):
        with self.assertRaises(SystemExit):
            gate.parse_args(["--sdk", "/local"])
        self.assertTrue(gate.parse_args(["--sdk", "/local",
                        "--i-confirm-two-disposable-staging-avds"]).i_confirm_two_disposable_staging_avds)
        gate.admission(authorized())
        for field in ("GITHUB_RUN_ID", "GITHUB_WORKFLOW_REF", "GITHUB_WORKFLOW_SHA", "QA_SOURCE",
                      "GITHUB_REF", "QA_NATIVE_SHA256", "QA_PROVENANCE_SHA256"):
            env = authorized()
            env.pop(field)
            with self.subTest(field=field), self.assertRaises(ValueError):
                gate.admission(env)
        with self.assertRaises(ValueError):
            gate.admission(dict(authorized(), GITHUB_EVENT_NAME="pull_request"))

    def test_missing_kvm_or_sdk_avd_fails_before_network_provisioning(self):
        with self.assertRaisesRegex(ValueError, "KVM"):
            gate.check_host(Path("/missing-sdk"), Path("/missing-jdk"), kvm=Path("/not-a-kvm-device"))
        with patch.object(gate.os, "access", return_value=True), \
             patch.object(gate.shutil, "which", return_value="/system-tool"), \
             patch.object(Path, "is_file", lambda path: path.name != "system.img"):
            with self.assertRaisesRegex(ValueError, "system.img"):
                gate.check_host(Path("/missing-sdk"), Path("/missing-jdk"), kvm=Path("/dev/null"))

    def test_shell_guard_parses_late_positional_arguments_without_booting(self):
        script = gate.HERE / "host_phone_namespace.sh"
        with tempfile.TemporaryDirectory() as work:
            folder = Path(work)
            (folder / "avds").mkdir()
            for kind in ("lockdown", "split"):
                sandbox = folder / f"{kind}-home"
                sandbox.mkdir()
                args = ["bash", str(script), "intentional-unknown-mode", "net:[123]", "1000", "1000",
                        work, work, str(folder / "avds"), work, work, str(sandbox), kind, "a" * 64]
                proc = subprocess.run(args, capture_output=True, text=True, timeout=5)
                self.assertEqual(1, proc.returncode)
                self.assertIn("unknown mode", proc.stderr)
                for index, value in ((-1, "11"), (-2, "10")):
                    changed = list(args)
                    changed[index] = value
                    proc = subprocess.run(changed, capture_output=True, text=True, timeout=5)
                    self.assertEqual(1, proc.returncode)
                    self.assertIn("argument shape", proc.stderr)

    def test_manifest_runner_and_target_are_exact_direct_same_node_values(self):
        fixture = (
            "N: android=http://schemas.android.com/apk/res/android (line=1)\n"
            "  E: manifest (line=1)\n"
            "      E: application (line=3)\n"
            "      E: instrumentation (line=4)\n"
            f'        A: http://schemas.android.com/apk/res/android:name(0x01010003)="{gate.TEST_RUNNER}"'
            f' (Raw: "{gate.TEST_RUNNER}")\n'
            f'        A: http://schemas.android.com/apk/res/android:targetPackage(0x01010021)="{gate.APP}"\n'
        )
        gate.verify_instrumentation_xmltree(fixture)
        node = "      E: instrumentation (line=4)\n"
        for changed in (
            fixture.replace(gate.APP, "ir.dicode.bad"),
            fixture.replace(gate.TEST_RUNNER, "ir.dicode.BadRunner"),
            fixture.replace(node, "        E: instrumentation (line=4)\n"),
            fixture.replace(node, node + node),
            fixture.replace("targetPackage(0x01010021)", "targetPackage(0x01010003)"),
            fixture.replace(node, "      E: uses-permission (line=4)\n"),
            fixture + fixture.splitlines()[-1] + "\n",
        ):
            with self.subTest(xmltree=changed), self.assertRaises(ValueError):
                gate.verify_instrumentation_xmltree(changed)

    def test_exact_workflow_commit_has_only_the_candidate_source_as_parent(self):
        pins = gate.admission(authorized())
        gate.check_lineage(" ".join(["b" * 40, "a" * 40]), pins)
        for line in ("b" * 40, " ".join(["b" * 40, "f" * 40]), " ".join(["b" * 40, "a" * 40, "f" * 40])):
            with self.subTest(line=line), self.assertRaises(ValueError):
                gate.check_lineage(line, pins)

    def test_manifest_binds_exact_same_run_attempt_local_bytes_and_signer(self):
        pins = gate.admission(authorized())
        entries = {"debug.apk": {"sha256": pins["QA_DEBUG_SHA256"], "size": 20},
                   "instrumentation.apk": {"sha256": pins["QA_INSTRUMENTATION_SHA256"], "size": 12},
                   "native-inputs.sha256": {"sha256": pins["QA_NATIVE_SHA256"], "size": 9}}
        report = {"schema": 1, "purpose": gate.PURPOSE, "source_sha": pins["QA_SOURCE"],
                  "source_tree": "c" * 40, "source_ref": gate.SOURCE_REF,
                  "workflow_sha": pins["QA_WORKFLOW_SHA"], "workflow_ref": gate.PRODUCER_REF,
                  "workflow_path": gate.PRODUCER_PATH, "event": "push", "repository": gate.REPO, "run_id": 321,
                  "run_attempt": 1, "abi": "x86_64", "app_id": gate.APP, "instrumentation_id": gate.TEST,
                  "runner": gate.TEST_RUNNER, "signer_sha256": "a" * 64, "artifacts": entries}
        self.assertEqual("a" * 64, gate.check_manifest(report, pins, "c" * 40, entries))
        for override in ({"run_attempt": 2}, {"run_id": 322}, {"source_sha": "f" * 40},
                         {"workflow_sha": "f" * 40}, {"abi": "arm64-v8a"}, {"artifacts": {}}):
            with self.subTest(override=override), self.assertRaises(ValueError):
                gate.check_manifest(dict(report, **override), pins, "c" * 40, entries)
        with self.assertRaises(ValueError):
            gate.load_manifest(b'{"run_id":1,"run_id":2}')

    def test_owned_regular_file_only_and_sha_verified_bytes(self):
        with tempfile.TemporaryDirectory() as work:
            folder = Path(work)
            data = folder / "debug.apk"
            data.write_bytes(b"fixture")
            expected = gate.hashlib.sha256(b"fixture").hexdigest()
            self.assertEqual({"size": 7, "sha256": expected}, gate.copy_regular(
                data, folder / "copied.apk", expected, 128))
            self.assertEqual(b"fixture", (folder / "copied.apk").read_bytes())
            symlink = folder / "link"
            symlink.symlink_to(data)
            with self.assertRaises(ValueError):
                gate.copy_regular(symlink, folder / "not-copied", expected, 128)
            with self.assertRaises(ValueError):
                gate.copy_regular(data, folder / "wrong-digest", "a" * 64, 128)


if __name__ == "__main__":
    unittest.main()
