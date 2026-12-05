#!/usr/bin/env python3
"""Offline synthetic fixtures for the count-only evidence gate."""
import unittest

from detached_python_report import HISTORICAL, VERSION, check_sarif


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
        self.assertEqual(check_sarif(actual), ({}, {}, 0, 0))
        actual["runs"][0]["tool"]["driver"]["rules"].pop(0)
        with self.assertRaises(ValueError):
            check_sarif(actual)

    def test_disabled_historical_query_is_not_a_pass(self):
        actual = report()
        actual["runs"][0]["tool"]["driver"]["rules"][0]["defaultConfiguration"]["enabled"] = False
        with self.assertRaises(ValueError):
            check_sarif(actual)

    def test_counts_only_including_historical_high_and_suppressed(self):
        actual = report([
            {"ruleId": HISTORICAL[0], "message": {"text": "never include me"},
             "suppressions": [{"kind": "inSource"}]},
            {"ruleId": "py/synthetic-rule", "locations": [{"uri": "never-include-me.py"}]},
        ])
        counts, severity, suppressed, flagged = check_sarif(actual)
        self.assertEqual(counts, {HISTORICAL[0]: 1, "py/synthetic-rule": 1})
        self.assertEqual(severity, {"sarif-warning": 1, "high": 1})
        self.assertEqual((suppressed, flagged), (1, 2))

    def test_rejects_multiple_runs_and_malformed_rules(self):
        actual = report()
        actual["runs"].append(actual["runs"][0])
        with self.assertRaises(ValueError):
            check_sarif(actual)
        actual = report([{"ruleId": "py/valid-looking\n::error::not-a-rule"}])
        with self.assertRaises(ValueError):
            check_sarif(actual)

    def test_rejects_wrong_pinned_tool_version(self):
        actual = report()
        actual["runs"][0]["tool"]["driver"]["version"] = "0.0.0"
        with self.assertRaises(ValueError):
            check_sarif(actual)


if __name__ == "__main__":
    unittest.main()
