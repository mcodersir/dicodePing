#!/usr/bin/env python3
"""Run the 5.1.4 development Lint gate; release Lint is not configured here."""

from collections import Counter
from pathlib import Path
import re
import subprocess
import xml.etree.ElementTree as ET


VARIANTS = ("FdroidDebug", "PlaystoreDebug", "TvDebug")
REPORTS = tuple(f"lint-results-{v[0].lower()}{v[1:]}.xml" for v in VARIANTS)
ISSUE_ID = re.compile(r"[A-Za-z][A-Za-z0-9_]*")
SEVERITIES = {"Fatal", "Error", "Warning", "Hint", "Information", "Informational", "Ignore"}
BLOCKING_SEVERITIES = {"Fatal", "Error"}


def read_report(path: Path) -> list[ET.Element]:
    root = ET.parse(path).getroot()
    if (
        root.tag != "issues"
        or not re.fullmatch(r"[1-9][0-9]*", root.get("format", ""))
        or not root.get("by", "").startswith("lint ")
    ):
        raise ValueError("not an Android Lint issues report")
    issues = list(root)
    if any(
        item.tag != "issue"
        or not ISSUE_ID.fullmatch(item.get("id", ""))
        or item.get("severity") not in SEVERITIES
        for item in issues
    ):
        raise ValueError("invalid Android Lint issue")
    return issues


def log_locations(issues, root, android, tracked, reported):
    # Only paths of tracked source files; never log report snippets, values or dependency locations.
    for issue in issues:
        issue_id, severity = issue.get("id"), issue.get("severity")
        if issue_id in {"MissingTranslation", "Untranslatable", "UnusedResources", "TypographyDashes"}:
            continue
        if severity not in BLOCKING_SEVERITIES | {"Warning"}:
            continue
        location = issue.find("location")
        if location is None:
            continue
        file = Path(location.get("file", ""))
        line = location.get("line", "0")
        if not re.fullmatch(r"[0-9]{1,6}", line):
            continue
        for directory in (root, android, android / "app"):
            try:
                relative = (directory / file).resolve().relative_to(root).as_posix()
            except ValueError:
                continue
            if relative not in tracked or not re.fullmatch(r"[A-Za-z0-9_./-]+", relative):
                continue
            key = (severity, issue_id, relative, line)
            if key not in reported:
                print(f"{severity} {issue_id}: {relative}:{line}")
                reported.add(key)
            break


def run(root: Path, tracked: set[str]) -> int:
    scripts = root / "scripts"
    android = root / "apps" / "android"
    reports = android / "app" / "build" / "reports"
    for filename in REPORTS:
        # Never accept a report left by an earlier invocation, including one whose task failed.
        (reports / filename).unlink(missing_ok=True)
    completed = subprocess.run(
        [
            "./gradlew",
            "--init-script", str(scripts / "android-development-lint.init.gradle"),
            *(f"lint{variant}" for variant in VARIANTS),
            "--continue", "--no-daemon",
            "-PdicodeVersion=5.1.91-dev", "-PdicodeDebugVersionCode=501091",
        ],
        cwd=android,
        check=False,
    )
    failed = completed.returncode != 0
    if failed:
        print(f"Android development Lint Gradle failed (exit {completed.returncode}).")
    reported = set()
    for filename in REPORTS:
        try:
            issues = read_report(reports / filename)
        except (OSError, ValueError, ET.ParseError) as error:
            print(f"{filename}: missing or invalid Lint report ({type(error).__name__}).")
            failed = True
            continue
        counts = Counter((issue.get("severity"), issue.get("id")) for issue in issues)
        print(f"{filename}: {len(issues)} issues")
        for (severity, issue_id), count in sorted(counts.items()):
            print(f"{severity} {issue_id}: {count}")
        translation_warnings = counts["Warning", "MissingTranslation"]
        print(f"Advisory MissingTranslation findings ({filename}): {translation_warnings}")
        if any(
            severity in BLOCKING_SEVERITIES
            or issue_id == "LintError"
            or (issue_id == "MissingTranslation" and severity != "Warning")
            for severity, issue_id in counts
        ):
            failed = True
        log_locations(issues, root, android, tracked, reported)
    return 1 if failed else 0


if __name__ == "__main__":
    root = Path(__file__).resolve().parents[1]
    tracked = set(subprocess.check_output(
        ["git", "ls-files", "-z", "--", "apps/android"], cwd=root,
    ).decode().split("\0"))
    raise SystemExit(run(root, tracked))
