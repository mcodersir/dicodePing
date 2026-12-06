#!/usr/bin/env python3
"""Verify detached Android CodeQL evidence without emitting locations or SARIF."""
import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path
import re
import sys
from urllib.parse import unquote, urlsplit
import xml.etree.ElementTree as ET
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


FIXTURE_RULE = "java/android/debuggable-attribute-enabled"
FIXTURE_PATH = "tools/apk-install-probe/AndroidManifest.xml"
FIXTURE_SHA256 = "cee9f8be172fe79ef62ed62d892d9fa56020a5dbaa9bd264eb5ec82dff1b6030"


def reviewed_installer_fixture(source_root, archive_path):
    root = source_root.resolve(strict=True)
    path = root / FIXTURE_PATH
    try:
        if path.resolve(strict=True) != path:
            return False
        with path.open("rb") as source:
            data = source.read(4096)
        if hashlib.sha256(data).hexdigest() != FIXTURE_SHA256:
            return False
        with zipfile.ZipFile(archive_path) as archive:
            exact_paths = {FIXTURE_PATH, path.as_posix().lstrip("/"), path.as_posix()}
            # Require the manifest the scanner archived to match the checkout.
            # Ambiguous aliases/duplicates are not qualified.
            matches = [item for item in archive.infolist() if not item.is_dir()
                       and (item.filename.lstrip("/") == FIXTURE_PATH
                            or item.filename.endswith("/" + FIXTURE_PATH))]
            if (len(matches) != 1 or matches[0].filename not in exact_paths
                    or matches[0].file_size != len(data) or archive.read(matches[0]) != data):
                return False
        manifest = ET.fromstring(data)
    except (OSError, RuntimeError, ET.ParseError, zipfile.BadZipFile):
        return False
    apps = manifest.findall("application")
    return (manifest.tag == "manifest" and manifest.get("package") == "ir.dicode.installprobe"
            and len(apps) == 1
            and apps[0].get("{http://schemas.android.com/apk/res/android}debuggable") == "true")


def exact_fixture_location(result, run, rule_index):
    # Attribute only the one observed source-root finding, not generated
    # manifests, alternative URIs, related paths, or any ambiguity in SARIF.
    if any(field in result for field in ("suppressions", "codeFlows", "stacks",
                                        "graphs", "graphTraversals", "relatedLocations", "fixes")):
        return False
    if run.get("originalUriBaseIds", {}) != {}:
        return False
    if "ruleIndex" in result and (type(result["ruleIndex"]) is not int
                                  or result["ruleIndex"] != rule_index):
        return False
    if "rule" in result and result["rule"] != {"id": FIXTURE_RULE, "index": rule_index}:
        return False
    locations = result.get("locations")
    if not isinstance(locations, list) or len(locations) != 1:
        return False
    location = locations[0]
    if not isinstance(location, dict) or set(location) != {"physicalLocation"}:
        return False
    physical = location["physicalLocation"]
    if not isinstance(physical, dict) or set(physical) != {"artifactLocation", "region"}:
        return False
    region = physical["region"]
    if not isinstance(region, dict) or type(region.get("startLine")) is not int or region["startLine"] != 4:
        return False
    if "endLine" in region and (type(region["endLine"]) is not int or region["endLine"] != 4):
        return False
    direct = {"uri": FIXTURE_PATH, "uriBaseId": "%SRCROOT%"}
    artifact = physical["artifactLocation"]
    if artifact == direct:
        return True
    if not isinstance(artifact, dict) or set(artifact) != set(direct) | {"index"}:
        return False
    index = artifact["index"]
    artifacts = run.get("artifacts", [])
    if type(index) is not int or not 0 <= index < len(artifacts) or artifact != dict(direct, index=index):
        return False
    entry = artifacts[index]
    if not isinstance(entry, dict) or "parentIndex" in entry:
        return False
    return entry.get("location") in (direct, artifact)


def check_sarif(report, cli_version, source_root=None, archive_path=None):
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
    count = flagged = suppressed = fixture_candidates = 0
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
        if (rule_id == FIXTURE_RULE and bucket == "high" and numeric == 7.2 and level == "warning"
                and rule.get("defaultConfiguration", {}).get("enabled") is True
                and exact_fixture_location(result, run, list(rules).index(FIXTURE_RULE))):
            fixture_candidates += 1
    fixture_count = int(fixture_candidates == 1 and source_root is not None
                        and archive_path is not None and reviewed_installer_fixture(source_root, archive_path))
    return kotlin, count, flagged - fixture_count, suppressed, severity, fixture_count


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
        kotlin, count, flagged, suppressed, severity, fixtures = check_sarif(
            read_json(args.sarif), version, args.source_root, args.source_archive)
    except (OSError, ValueError, KeyError, TypeError, AttributeError, zipfile.BadZipFile) as error:
        return evidence_failure(phase, error)
    print(f"CodeQL {version}; bundled queries={queries}; extracted Android Kotlin files={kotlin}")
    print(f"Findings={sum(severity.values())}; marked suppressed={suppressed}; release-review findings={flagged}")
    for label, amount in sorted(severity.items()):
        print(f"Severity {label}: {amount}")
    print(f"Rule {RULE}: {count}")
    print(f"Known non-shipping installer test fixture findings={fixtures}")
    return int(bool(flagged))


if __name__ == "__main__":
    sys.exit(main())
