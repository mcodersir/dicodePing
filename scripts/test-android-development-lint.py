#!/usr/bin/env python3
from contextlib import redirect_stdout
import io
import json
from pathlib import Path
import runpy
import shlex
import sys
from tempfile import TemporaryDirectory
import unittest


SCRIPT = Path(__file__).with_name("android-development-lint.py")
MODULE = runpy.run_path(str(SCRIPT))
REPORTS = MODULE["REPORTS"]
RUN = MODULE["run"]


def report(issue="", severity="Warning"):
    findings = f'<issue id="{issue}" severity="{severity}" />' if issue else ""
    return f'<issues format="6" by="lint 9.5.3">{findings}</issues>'


class DevelopmentLintTest(unittest.TestCase):
    def execute(self, payloads, code=0, stale=None):
        with TemporaryDirectory() as tmp:
            root = Path(tmp)
            android = root / "apps" / "android"
            lint_dir = android / "app" / "build" / "reports"
            lint_dir.mkdir(parents=True)
            if stale:
                (lint_dir / stale).write_text(report())
            fixture = android / "fixture.py"
            fixture.write_text(
                "import json, pathlib, sys\n"
                "assert sys.argv[1] == '--init-script'\n"
                "assert sys.argv[2].endswith('/scripts/android-development-lint.init.gradle')\n"
                "assert sys.argv[3:6] == ['lintFdroidDebug','lintPlaystoreDebug','lintTvDebug']\n"
                "assert '--continue' in sys.argv\n"
                f"for k,v in json.loads({json.dumps(payloads)!r}).items():\n"
                "    (pathlib.Path('app/build/reports') / k).write_text(v)\n"
                f"sys.exit({code})\n"
            )
            gradlew = android / "gradlew"
            gradlew.write_text(f"#!/bin/sh\nexec {shlex.quote(sys.executable)} fixture.py \"$@\"\n")
            gradlew.chmod(0o700)
            output = io.StringIO()
            with redirect_stdout(output):
                status = RUN(root, set())
            return status, output.getvalue()

    def test_advisory_counted_per_distribution(self):
        payloads = {filename: report("MissingTranslation") for filename in REPORTS}
        code, output = self.execute(payloads)
        self.assertEqual(0, code)
        for filename in REPORTS:
            self.assertIn(f"Advisory MissingTranslation findings ({filename}): 1", output)

    def test_clean_reports(self):
        code, output = self.execute({filename: report() for filename in REPORTS})
        self.assertEqual(0, code)
        self.assertEqual(3, output.count("Advisory MissingTranslation findings"))

    def test_unrelated_warning_stays_visible(self):
        code, output = self.execute({filename: report("Untranslatable") for filename in REPORTS})
        self.assertEqual(0, code)
        self.assertEqual(3, output.count("Warning Untranslatable: 1"))

    def test_other_errors_remain_blocking(self):
        for issue, severity in (
            ("StartActivityAndCollapseDeprecated", "Error"),
            ("NewApi", "Fatal"),
            ("MissingTranslation", "Error"),
            ("LintError", "Warning"),
        ):
            with self.subTest(issue=issue):
                payloads = {filename: report() for filename in REPORTS}
                payloads[REPORTS[0]] = report(issue, severity)
                code, output = self.execute(payloads)
                self.assertEqual(1, code)
                self.assertIn(f"{severity} {issue}: 1", output)

    def test_gradle_infrastructure_failure_even_with_all_reports(self):
        payloads = {filename: report("MissingTranslation") for filename in REPORTS}
        code, output = self.execute(payloads, code=7)
        self.assertEqual(1, code)
        self.assertIn("Gradle failed (exit 7)", output)

    def test_stale_report_does_not_count_as_current(self):
        payloads = {filename: report() for filename in REPORTS[1:]}
        code, output = self.execute(payloads, stale=REPORTS[0])
        self.assertEqual(1, code)
        self.assertIn(f"{REPORTS[0]}: missing or invalid Lint report", output)

    def test_malformed_reports_fail(self):
        for xml in (
            "<issues",
            "<root/>",
            '<issues format="6" by="lint 9.5.3"><issue id="NewApi" /></issues>',
            '<issues format="6" by="lint 9.5.3"><surprise/></issues>',
        ):
            with self.subTest(xml=xml):
                payloads = {filename: report() for filename in REPORTS}
                payloads[REPORTS[1]] = xml
                self.assertEqual(1, self.execute(payloads)[0])


if __name__ == "__main__":
    unittest.main()
