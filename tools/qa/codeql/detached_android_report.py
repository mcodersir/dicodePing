#!/usr/bin/env python3
"""Verify detached Android CodeQL evidence without emitting locations or SARIF."""
import argparse
from collections import Counter
import json
from pathlib import Path
import re
import sys
from urllib.parse import unquote, urlsplit
import zipfile

from detached_python_report import (
    check_cli_version, check_sarif_driver_version,
    evidence_failure, read_json, require,
)

RULE = "java/android/implicit-pendingintents"
COVERAGE = "java/diagnostics/successfully-extracted-files"
RULE_ID = re.compile(r"java/[a-z0-9_][a-z0-9_./-]{0,126}\Z")
MAIN = "apps/android/app/src/main/"
SENTINEL = MAIN + "java/com/v2ray/ang/ui/modules/ModulesActivity.kt"


def check_queries(paths, bundle):
    require(isinstance(paths, list) and paths, "query-list")
    seen = set()
    matched = 0
    for name in paths:
        require(isinstance(name, str), "query-type")
        path = Path(name).resolve(strict=True)
        require(path.suffix == ".ql" and path.is_relative_to(bundle), "query-path")
        require(path not in seen, "query-duplicate")
        seen.add(path)
        with path.open(encoding="utf-8") as query:
            header = query.read(16384).split("*/", 1)[0]
        if re.search(r"^\s*\*\s*@id\s+" + RULE + r"\s*$", header, re.M):
            matched += 1
    require(matched == 1, "query-history")
    return len(seen)


def project_path(uri):
    if not isinstance(uri, str):
        return None
    parts = urlsplit(uri)
    if parts.scheme not in ("", "file") or parts.netloc:
        return None
    path = unquote(parts.path).replace("\\", "/").lstrip("/")
    if path.startswith(MAIN):
        return path
    prefix, found, suffix = path.partition("/" + MAIN)
    if prefix and found:
        return MAIN + suffix
    return None


def source_archive(archive, source_root):
    with zipfile.ZipFile(archive) as finalized:
        matches = [item for item in finalized.infolist()
                   if not item.is_dir() and project_path(item.filename) == SENTINEL]
        expected = (source_root / SENTINEL).read_bytes()
        require(len(matches) == 1 and matches[0].file_size == len(expected)
                and finalized.read(matches[0]) == expected, "source-sentinel")


def location_path(location, artifacts):
    artifact = location.get("physicalLocation", {}).get("artifactLocation", {})
    uri = artifact.get("uri")
    if uri is None and type(artifact.get("index")) is int:
        index = artifact["index"]
        require(0 <= index < len(artifacts), "coverage-artifact-index")
        uri = artifacts[index].get("location", {}).get("uri")
    return project_path(uri)


def kotlin_coverage(run):
    artifacts = run.get("artifacts", [])
    require(isinstance(artifacts, list), "coverage-artifacts")
    invocations = run.get("invocations", [])
    require(isinstance(invocations, list) and invocations, "coverage-invocation")
    require(all(i.get("executionSuccessful", True) is True for i in invocations),
            "coverage-execution")
    extracted = set()
    for invocation in invocations:
        for key in ("toolExecutionNotifications", "toolConfigurationNotifications"):
            notices = invocation.get(key, [])
            require(isinstance(notices, list), "coverage-notifications")
            for notice in notices:
                if notice.get("descriptor", {}).get("id") != COVERAGE:
                    continue
                require(notice.get("level", "none") in ("none", "note"), "coverage-level")
                locations = notice.get("locations", [])
                require(isinstance(locations, list), "coverage-locations")
                for location in locations:
                    name = location_path(location, artifacts)
                    if name and name.endswith(".kt"):
                        extracted.add(name)
    # This is extractor-reported Kotlin, not merely an expected Kotlin count
    # or a successful Java archive. Demand the same project's tracked sentinel.
    require(SENTINEL in extracted, "coverage-kotlin-sentinel")
    return len(extracted)


def check_sarif(report, cli_version):
    require(isinstance(report, dict) and report.get("version") == "2.1.0", "sarif-version")
    runs = report.get("runs")
    require(isinstance(runs, list) and len(runs) == 1, "sarif-runs")
    run = runs[0]
    driver = run["tool"]["driver"]
    require(driver.get("name") in ("CodeQL command-line toolchain", "CodeQL")
            and driver.get("organization") == "GitHub", "sarif-tool")
    check_sarif_driver_version(driver, cli_version)
    entries = driver["rules"]
    require(isinstance(entries, list) and entries, "sarif-rules")
    rules = {rule["id"]: rule for rule in entries}
    require(len(entries) == len(rules) and RULE in rules, "sarif-historical-rule")
    require(rules[RULE].get("defaultConfiguration", {}).get("enabled") is True,
            "sarif-historical-disabled")
    kotlin = kotlin_coverage(run)
    results = run.get("results")
    require(isinstance(results, list), "sarif-results")
    severity = Counter()
    count = flagged = suppressed = 0
    for result in results:
        rule_id = result["ruleId"]
        require(isinstance(rule_id, str) and RULE_ID.fullmatch(rule_id)
                and rule_id in rules, "result-rule")
        rule = rules[rule_id]
        level = result.get("level", rule.get("defaultConfiguration", {}).get("level", "warning"))
        require(level in ("none", "note", "warning", "error"), "result-level")
        score = rule.get("properties", {}).get("security-severity")
        if score is not None:
            numeric = float(score)
            require(0 <= numeric <= 10, "result-severity")
            bucket = ("critical" if numeric >= 9 else "high" if numeric >= 7
                      else "medium" if numeric >= 4 else "low")
        else:
            bucket = "sarif-" + level
        severity[bucket] += 1
        count += rule_id == RULE
        suppressed += bool(result.get("suppressions"))
        flagged += rule_id == RULE or bucket in ("critical", "high")
    return kotlin, count, flagged, suppressed, severity


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("bundle", "source-root", "source-archive", "queries", "cli-version", "sarif"):
        parser.add_argument("--" + arg, type=Path, required=True)
    args = parser.parse_args()
    phase = "cli-version"
    try:
        version = check_cli_version(read_json(args.cli_version))
        phase = "resolve"
        queries = check_queries(read_json(args.queries), args.bundle.resolve(strict=True))
        phase = "extraction"
        source_archive(args.source_archive, args.source_root)
        phase = "sarif"
        kotlin, count, flagged, suppressed, severity = check_sarif(read_json(args.sarif), version)
    except (OSError, ValueError, KeyError, TypeError, AttributeError, zipfile.BadZipFile) as error:
        return evidence_failure(phase, error)
    print(f"CodeQL {version}; bundled queries={queries}; extracted Android Kotlin files={kotlin}")
    print(f"Findings={sum(severity.values())}; marked suppressed={suppressed}; release-review findings={flagged}")
    for label, amount in sorted(severity.items()):
        print(f"Severity {label}: {amount}")
    print(f"Rule {RULE}: {count}")
    return int(bool(flagged))


if __name__ == "__main__":
    sys.exit(main())
