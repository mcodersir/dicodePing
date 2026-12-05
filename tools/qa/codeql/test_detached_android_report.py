#!/usr/bin/env python3
"""Offline synthetic fixtures for the Android CodeQL evidence gate."""
import io
from pathlib import Path
import unittest
from unittest.mock import patch
import zipfile

from detached_android_report import COVERAGE, RULE, SENTINEL, check_sarif, project_path, source_archive

VERSION = "2.27.6"


def report():
    return {
        "version": "2.1.0",
        "runs": [{
            "tool": {"driver": {
                "name": "CodeQL", "organization": "GitHub", "semanticVersion": VERSION,
                "rules": [{
                    "id": RULE, "defaultConfiguration": {"enabled": True, "level": "warning"}
                }],
            }},
            "artifacts": [{"location": {"uri": "file:///build/source/" + SENTINEL}}],
            "invocations": [{"executionSuccessful": True, "toolExecutionNotifications": [{
                "level": "none", "descriptor": {"id": COVERAGE},
                "locations": [{"physicalLocation": {"artifactLocation": {"index": 0}}}],
            }]}],
            "results": [],
        }],
    }


class AndroidEvidenceTests(unittest.TestCase):
    def test_clean_report_requires_actual_kotlin_coverage(self):
        actual = report()
        self.assertEqual(check_sarif(actual, VERSION), (1, 0, 0, 0, {}))
        actual["runs"][0]["artifacts"][0]["location"]["uri"] = SENTINEL.replace(".kt", ".java")
        with self.assertRaisesRegex(ValueError, "coverage-kotlin-sentinel"):
            check_sarif(actual, VERSION)

    def test_expected_coverage_is_not_actual_extraction(self):
        actual = report()
        actual["runs"][0]["invocations"][0]["toolExecutionNotifications"][0]["descriptor"]["id"] = \
            "cli/expected-extracted-files/kotlin"
        with self.assertRaisesRegex(ValueError, "coverage-kotlin-sentinel"):
            check_sarif(actual, VERSION)

    def test_historical_query_must_be_enabled(self):
        actual = report()
        actual["runs"][0]["tool"]["driver"]["rules"][0]["defaultConfiguration"]["enabled"] = False
        with self.assertRaisesRegex(ValueError, "sarif-historical-disabled"):
            check_sarif(actual, VERSION)

    def test_counts_historical_and_suppressed_without_exposing_location(self):
        actual = report()
        actual["runs"][0]["results"] = [{
            "ruleId": RULE, "suppressions": [{"kind": "inSource"}],
            "message": {"text": "never output this"},
            "locations": [{"physicalLocation": {"artifactLocation": {"uri": "private/source.kt"}}}],
        }]
        self.assertEqual(check_sarif(actual, VERSION), (1, 1, 1, 1, {"sarif-warning": 1}))

    def test_coverage_sentinel_must_match_archived_bytes(self):
        for archived in (b"exact", b"wrong"):
            archive = io.BytesIO()
            with zipfile.ZipFile(archive, "w") as data:
                data.writestr("build/source/" + SENTINEL, archived)
            archive.seek(0)
            with patch.object(Path, "read_bytes", return_value=b"exact"):
                if archived == b"exact":
                    source_archive(archive, Path("synthetic"))
                else:
                    with self.assertRaisesRegex(ValueError, "source-sentinel"):
                        source_archive(archive, Path("synthetic"))

    def test_paths_reject_other_projects_and_network_schemes(self):
        self.assertIsNone(project_path("file://untrusted/" + SENTINEL))
        self.assertIsNone(project_path("https://untrusted/" + SENTINEL))
        self.assertIsNone(project_path("example/unrelated.kt"))
        self.assertEqual(project_path("file:///warm%20checkout/" + SENTINEL), SENTINEL)


if __name__ == "__main__":
    unittest.main()
