#!/usr/bin/env python3
"""Offline synthetic fixtures for the count-only evidence gate."""
from contextlib import redirect_stderr
from io import StringIO
import unittest

from detached_python_report import HISTORICAL, VERSION, check_cli_version, check_sarif, evidence_failure


def report(results=()):
    return {
        "version": "2.1.0",
        "runs": [{
            "tool": {"driver": {
                "name": "CodeQL command-line toolchain",
                "organization": "GitHub",
                "version": VERSION,
                "rules": [
                    {"id": rule, "defaultConfiguration": {"enabled": True, "level": "warning"}}
                    for rule in HISTORICAL
                ] + [{
                    "id": "py/synthetic-rule",
                    "properties": {"security-severity": "8.0"},
                }],
            }},
            "results": list(results),
        }],
    }


class DetachedReportTests(unittest.TestCase):
    def test_zero_findings_still_requires_all_historical_queries(self):
        actual = report()
        self.assertEqual(check_sarif(actual, VERSION), ({}, {}, 0, 0))
        actual["runs"][0]["tool"]["driver"]["rules"].pop(0)
        with self.assertRaises(ValueError):
            check_sarif(actual, VERSION)

    def test_disabled_historical_query_is_not_a_pass(self):
        actual = report()
        actual["runs"][0]["tool"]["driver"]["rules"][0]["defaultConfiguration"]["enabled"] = False
        with self.assertRaises(ValueError):
            check_sarif(actual, VERSION)

    def test_counts_only_including_historical_high_and_suppressed(self):
        actual = report([
            {"ruleId": HISTORICAL[0], "message": {"text": "never include me"},
             "suppressions": [{"kind": "inSource"}]},
            {"ruleId": "py/synthetic-rule", "locations": [{"uri": "never-include-me.py"}]},
        ])
        counts, severity, suppressed, flagged = check_sarif(actual, VERSION)
        self.assertEqual(counts, {HISTORICAL[0]: 1, "py/synthetic-rule": 1})
        self.assertEqual(severity, {"sarif-warning": 1, "high": 1})
        self.assertEqual((suppressed, flagged), (1, 2))

    def test_rejects_multiple_runs_and_malformed_rules(self):
        actual = report()
        actual["runs"].append(actual["runs"][0])
        with self.assertRaises(ValueError):
            check_sarif(actual, VERSION)
        actual = report([{"ruleId": "py/valid-looking\n::error::not-a-rule"}])
        with self.assertRaises(ValueError):
            check_sarif(actual, VERSION)

    def test_diagnostics_report_only_fixed_phase_and_gate(self):
        actual = report()
        actual["runs"][0]["tool"]["driver"]["rules"][0]["defaultConfiguration"]["enabled"] = None
        with self.assertRaises(ValueError) as rejected:
            check_sarif(actual, VERSION)
        output = StringIO()
        with redirect_stderr(output):
            self.assertEqual(evidence_failure("sarif", rejected.exception), 2)
            self.assertEqual(evidence_failure("extraction", OSError("never-publish/private.py")), 2)
        self.assertIn("[sarif/sarif-historical-disabled(rule=1,state=invalid-enabled)]", output.getvalue())
        self.assertIn("[extraction/unreadable-or-malformed]", output.getvalue())
        self.assertNotIn("never-publish", output.getvalue())

    def test_consistent_short_driver_name(self):
        actual = report()
        driver = actual["runs"][0]["tool"]["driver"]
        driver["name"] = "CodeQL"
        self.assertEqual(check_sarif(actual, VERSION), ({}, {}, 0, 0))
        driver["name"] = "Not CodeQL"
        with self.assertRaises(ValueError):
            check_sarif(actual, VERSION)

    def test_attests_version_from_pinned_cli(self):
        for version in (VERSION, VERSION + "+release.7"):
            self.assertEqual(check_cli_version({"version": version}), VERSION)
        for version in (None, "2.27.60", VERSION + "-nightly", "never-publish/private.py"):
            with self.subTest(version=version), self.assertRaises(ValueError) as failure:
                check_cli_version({"version": version})
            self.assertNotIn("never-publish", str(failure.exception))

    def test_sarif_accepts_exact_version_or_semantic_version_with_build_metadata(self):
        for versions in ({"semanticVersion": VERSION}, {"version": VERSION + "+release.7"},
                         {"semanticVersion": VERSION, "version": VERSION + "+build-23"}):
            actual = report()
            driver = actual["runs"][0]["tool"]["driver"]
            driver.pop("version")
            driver.update(versions)
            self.assertEqual(check_sarif(actual, check_cli_version({"version": VERSION})), ({}, {}, 0, 0))

    def test_sarif_rejects_unknown_conflicting_prerelease_and_unsafe_versions(self):
        for versions in ({}, {"semanticVersion": VERSION, "version": "2.27.7"},
                         {"semanticVersion": "2.27.7", "version": VERSION}, {"version": None},
                         {"version": VERSION + "-preview"}, {"version": VERSION + "+hidden/path"},
                         {"version": VERSION + "+never-publish\n::error::not-a-version"}):
            actual = report()
            driver = actual["runs"][0]["tool"]["driver"]
            driver.pop("version")
            driver.update(versions)
            with self.subTest(versions=versions), self.assertRaises(ValueError) as failure:
                check_sarif(actual, VERSION)
            self.assertTrue(str(failure.exception).startswith("sarif-tool-version("))
            self.assertNotIn("never-publish", str(failure.exception))

    def test_rejects_wrong_pinned_tool_version(self):
        actual = report()
        actual["runs"][0]["tool"]["driver"]["version"] = "0.0.0"
        with self.assertRaises(ValueError):
            check_sarif(actual, VERSION)


if __name__ == "__main__":
    unittest.main()
