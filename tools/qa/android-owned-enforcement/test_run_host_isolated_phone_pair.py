import io
import json
from pathlib import Path
import unittest
from unittest.mock import patch
from zipfile import ZipFile

import run_host_isolated_phone_pair as gate


def authorized():
    return {"GITHUB_ACTIONS": "true", "RUNNER_ENVIRONMENT": "github-hosted",
            "GITHUB_REPOSITORY": gate.REPO, "GITHUB_REF": gate.SOURCE_REF,
            "GITHUB_SHA": "a" * 40, "QA_SOURCE": "a" * 40, "QA_WORKFLOW_SHA": "b" * 40,
            "GITHUB_REPOSITORY_ID": "123", "QA_RUN_ID": "321", "QA_RUN_ATTEMPT": "1",
            "QA_ARTIFACT_ID": "555", "QA_ARTIFACT_SHA256": "c" * 64, "QA_DEBUG_SHA256": "d" * 64,
            "QA_INSTRUMENTATION_SHA256": "e" * 64, "GH_TOKEN": "fixture-only"}


class OwnedPairHostTest(unittest.TestCase):
    def test_explicit_opt_in_and_exact_authorized_source(self):
        with self.assertRaises(SystemExit):
            gate.parse_args(["--sdk", "/local"])
        self.assertTrue(gate.parse_args(["--sdk", "/local",
                        "--i-confirm-two-disposable-staging-avds"]).i_confirm_two_disposable_staging_avds)
        gate.admission(authorized())
        for field in ("GH_TOKEN", "GITHUB_ACTIONS", "QA_SOURCE", "GITHUB_REF", "QA_ARTIFACT_SHA256"):
            env = authorized()
            env.pop(field)
            with self.subTest(field=field), self.assertRaises(ValueError):
                gate.admission(env)

    def test_missing_kvm_or_sdk_avd_fails_before_network_provisioning(self):
        with self.assertRaisesRegex(ValueError, "KVM"):
            gate.check_host(Path("/missing-sdk"), Path("/missing-jdk"), kvm=Path("/not-a-kvm-device"))
        with patch.object(gate.os, "access", return_value=True), \
             patch.object(gate.shutil, "which", return_value="/system-tool"), \
             patch.object(Path, "is_file", lambda path: path.name != "system.img"):
            with self.assertRaisesRegex(ValueError, "system.img"):
                gate.check_host(Path("/missing-sdk"), Path("/missing-jdk"), kvm=Path("/dev/null"))

    def test_staging_producer_requires_exact_artifact_attempt_and_direct_source_parent(self):
        pins = gate.admission(authorized())
        repo = {"id": 123, "full_name": gate.REPO}
        run = {"id": 321, "run_attempt": 1, "path": gate.PRODUCER_PATH, "head_branch": gate.PRODUCER_BRANCH,
               "head_sha": "b" * 40, "event": "push", "status": "completed", "conclusion": "success",
               "repository": repo, "head_repository": repo}
        artifact = {"id": 555, "name": gate.PURPOSE, "expired": False, "digest": "sha256:" + "c" * 64,
                    "size_in_bytes": 100, "workflow_run": {"id": 321, "head_branch": gate.PRODUCER_BRANCH,
                    "head_sha": "b" * 40, "repository_id": 123, "head_repository_id": 123}}
        commit = {"sha": "b" * 40, "parents": [{"sha": "a" * 40}]}
        gate.check_run(run, artifact, commit, pins)
        for override in ({"run_attempt": 2}, {"event": "pull_request"}, {"head_branch": "main"}):
            with self.subTest(override=override), self.assertRaises(ValueError):
                gate.check_run(dict(run, **override), artifact, commit, pins)
        with self.assertRaises(ValueError):
            gate.check_run(run, {"id": 555}, commit, pins)
        with self.assertRaises(ValueError):
            gate.check_run(run, artifact, dict(commit, parents=[{"sha": "f" * 40}]), pins)

    def test_unrecognized_archive_fails_before_accepting_a_provenance_record(self):
        output = io.BytesIO()
        with ZipFile(output, "w") as archive:
            archive.writestr("provenance.json", json.dumps({"source": "a" * 40}))
            archive.writestr("malicious-path", "fixture")
        with ZipFile(output) as archive, self.assertRaises(ValueError):
            gate.verify_archive(archive, gate.admission(authorized()), "c" * 40)


if __name__ == "__main__":
    unittest.main()
