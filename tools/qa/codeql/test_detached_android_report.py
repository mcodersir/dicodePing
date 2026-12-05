#!/usr/bin/env python3
"""Offline synthetic fixtures for the Android CodeQL evidence gate."""
import copy
import io
from pathlib import Path
import unittest
from unittest.mock import patch
import zipfile

from detached_android_report import (
    COVERAGE, FIXTURE_PATH, FIXTURE_RULE, RULE, SENTINEL, check_sarif, project_path,
    reviewed_installer_fixture, source_archive,
)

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


def fixture_report():
    actual = report()
    run = actual["runs"][0]
    run["tool"]["driver"]["rules"].append({
        "id": FIXTURE_RULE, "properties": {"security-severity": "7.2"},
        "defaultConfiguration": {"enabled": True, "level": "warning"},
    })
    path = {"uri": FIXTURE_PATH, "uriBaseId": "%SRCROOT%", "index": 1}
    run["artifacts"].append({"location": dict(path)})
    run["results"].append({
        "ruleId": FIXTURE_RULE, "ruleIndex": 1, "rule": {"id": FIXTURE_RULE, "index": 1},
        "locations": [{"physicalLocation": {
            "artifactLocation": path, "region": {"startLine": 4, "endColumn": 80},
        }}],
    })
    return actual


class AndroidEvidenceTests(unittest.TestCase):
    def test_clean_report_requires_actual_kotlin_coverage(self):
        actual = report()
        self.assertEqual(check_sarif(actual, VERSION), (1, 0, 0, 0, {}, 0))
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
        self.assertEqual(check_sarif(actual, VERSION), (1, 1, 1, 1, {"sarif-warning": 1}, 0))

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

    @patch("detached_android_report.reviewed_installer_fixture", return_value=True)
    def test_fixture_remains_visible_without_blocking_release(self, reviewed):
        actual = fixture_report()
        self.assertEqual(check_sarif(actual, VERSION, Path("."), Path("archive.zip")), (1, 0, 0, 0, {"high": 1}, 1))
        actual["runs"][0]["results"][0]["locations"][0]["physicalLocation"]["artifactLocation"].pop("index")
        self.assertEqual(check_sarif(actual, VERSION, Path("."), Path("archive.zip")), (1, 0, 0, 0, {"high": 1}, 1))
        reviewed.assert_called_with(Path("."), Path("archive.zip"))
        reviewed.return_value = False
        self.assertEqual(check_sarif(actual, VERSION, Path("."), Path("archive.zip")), (1, 0, 1, 0, {"high": 1}, 0))

    @patch("detached_android_report.reviewed_installer_fixture", return_value=True)
    def test_unrelated_high_and_duplicate_fixture_stay_blocking(self, _):
        actual = fixture_report()
        run = actual["runs"][0]
        real_finding = copy.deepcopy(run["results"][0])
        real_finding["locations"][0]["physicalLocation"]["artifactLocation"]["uri"] = (
            "apps/android/app/src/main/AndroidManifest.xml"
        )
        run["results"].append(real_finding)
        self.assertEqual(check_sarif(actual, VERSION, Path("."), Path("archive.zip")), (1, 0, 1, 0, {"high": 2}, 1))
        run["results"][1] = copy.deepcopy(run["results"][0])
        self.assertEqual(check_sarif(actual, VERSION, Path("."), Path("archive.zip")), (1, 0, 2, 0, {"high": 2}, 0))

    @patch("detached_android_report.reviewed_installer_fixture", return_value=True)
    def test_fixture_path_and_index_ambiguity_stay_blocking(self, _):
        for delta in (
            {"uri": "./" + FIXTURE_PATH}, {"uri": "file:///" + FIXTURE_PATH},
            {"uri": FIXTURE_PATH.replace("/", "%2f")}, {"uriBaseId": ""},
            {"index": 0}, {"index": -1}, {"index": True}, {"extra": "unexpected"},
        ):
            with self.subTest(delta=delta):
                actual = fixture_report()
                actual["runs"][0]["results"][0]["locations"][0]["physicalLocation"][
                    "artifactLocation"].update(delta)
                outcome = check_sarif(actual, VERSION, Path("."), Path("archive.zip"))
                self.assertEqual((outcome[2], outcome[-1]), (1, 0))

    @patch("detached_android_report.reviewed_installer_fixture", return_value=True)
    def test_fixture_trace_and_source_root_overrides_stay_blocking(self, _):
        for field in ("codeFlows", "relatedLocations", "stacks", "suppressions"):
            actual = fixture_report()
            actual["runs"][0]["results"][0][field] = []
            outcome = check_sarif(actual, VERSION, Path("."), Path("archive.zip"))
            self.assertEqual((outcome[2], outcome[-1]), (1, 0))
        actual = fixture_report()
        actual["runs"][0]["originalUriBaseIds"] = {"%SRCROOT%": {"uri": "file:///unexpected/"}}
        outcome = check_sarif(actual, VERSION, Path("."), Path("archive.zip"))
        self.assertEqual((outcome[2], outcome[-1]), (1, 0))

    def test_changed_fixture_bytes_fail_review(self):
        with patch.object(Path, "resolve", autospec=True, side_effect=lambda path, **_: path):
            with patch.object(Path, "open", return_value=io.BytesIO(
                b'<manifest package="ir.dicode.installprobe"><application/></manifest>'
            )):
                self.assertFalse(reviewed_installer_fixture(Path("synthetic"), Path("archive.zip")))

    def test_paths_reject_other_projects_and_network_schemes(self):
        self.assertIsNone(project_path("file://untrusted/" + SENTINEL))
        self.assertIsNone(project_path("https://untrusted/" + SENTINEL))
        self.assertIsNone(project_path("example/unrelated.kt"))
        self.assertEqual(project_path("file:///warm%20checkout/" + SENTINEL), SENTINEL)


if __name__ == "__main__":
    unittest.main()
