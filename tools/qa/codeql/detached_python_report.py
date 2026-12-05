#!/usr/bin/env python3
"""Verify detached Python CodeQL evidence without emitting SARIF or locations."""
import argparse
from collections import Counter
import json
from pathlib import Path
import re
import sys
import zipfile

VERSION = "2.27.6"
HISTORICAL = (
    "py/clear-text-logging-sensitive-data",
    "py/insecure-protocol",
    "py/overly-large-range",
)
RULE_ID = re.compile(r"py/[a-z0-9_][a-z0-9_.\-/]{0,126}\Z")
LIMIT = 64 * 1024 * 1024


def require(condition, label):
    if not condition:
        raise ValueError(label)


def read_json(path):
    require(0 < path.stat().st_size <= LIMIT, "missing or oversized evidence")
    return json.loads(path.read_bytes())


def check_queries(paths, bundle):
    require(isinstance(paths, list) and paths, "suite did not resolve")
    seen = set()
    for name in paths:
        require(isinstance(name, str), "invalid resolved query")
        path = Path(name).resolve(strict=True)
        require(path.suffix == ".ql" and path.is_relative_to(bundle), "external or invalid query")
        require(path not in seen, "duplicate suite query")
        seen.add(path)
    ids = set()
    for path in seen:
        with path.open(encoding="utf-8") as query:
            header = query.read(16384).split("*/", 1)[0]
        ids.update(re.findall(r"^\s*\*\s*@id\s+(py/[a-z0-9_./-]+)\s*$", header, re.M))
    require(set(HISTORICAL) <= ids, "a historical rule is absent from the bundled suite")
    return len(seen)


def check_source_archive(archive, source_root):
    # The finalized CodeQL source archive must include real project Python code,
    # not merely tool libraries. Match a tracked sentinel byte-for-byte.
    sentinel = "apps/router/dicode-router.py"
    source = (source_root / sentinel).read_bytes()
    with zipfile.ZipFile(archive) as finalized:
        names = [entry for entry in finalized.infolist() if not entry.is_dir()]
        matching = [entry for entry in names if entry.filename.lstrip("/").endswith("/" + sentinel)
                    or entry.filename == sentinel]
        require(len(matching) == 1 and matching[0].file_size == len(source)
                and finalized.read(matching[0]) == source, "finalized database lacks exact project source")
        count = sum(entry.filename.endswith(".py") for entry in names)
    require(count > 0, "no Python entries in the finalized source archive")
    return count


def check_sarif(doc):
    require(isinstance(doc, dict) and doc.get("version") == "2.1.0", "invalid SARIF version")
    runs = doc.get("runs")
    require(isinstance(runs, list) and len(runs) == 1, "expected one SARIF run")
    run = runs[0]
    driver = run["tool"]["driver"]
    require(driver["name"] == "CodeQL command-line toolchain"
            and driver["organization"] == "GitHub" and driver["version"] == VERSION,
            "unexpected CodeQL driver")
    raw_rules = driver["rules"]
    require(isinstance(raw_rules, list) and raw_rules, "missing SARIF rules")
    rules = {rule["id"]: rule for rule in raw_rules}
    require(len(rules) == len(raw_rules), "duplicate SARIF rules")
    for rule_id in HISTORICAL:
        require(rules.get(rule_id, {}).get("defaultConfiguration", {}).get("enabled") is True,
                "a historical rule was not enabled in the analyzed run")
    results = run["results"]
    require(isinstance(results, list), "missing SARIF results array")
    counts = Counter()
    severity = Counter()
    suppressed = 0
    flagged = 0
    for result in results:
        rule_id = result["ruleId"]
        require(isinstance(rule_id, str) and RULE_ID.fullmatch(rule_id)
                and rule_id in rules, "unexpected result rule")
        rule = rules[rule_id]
        level = result.get("level", rule.get("defaultConfiguration", {}).get("level", "warning"))
        require(level in ("none", "note", "warning", "error"), "unexpected SARIF level")
        score = rule.get("properties", {}).get("security-severity")
        if score is not None:
            numeric = float(score)
            require(0 <= numeric <= 10, "invalid security severity")
            bucket = ("critical" if numeric >= 9 else "high" if numeric >= 7
                      else "medium" if numeric >= 4 else "low")
        else:
            bucket = "sarif-" + level
        counts[rule_id] += 1
        severity[bucket] += 1
        suppressed += bool(result.get("suppressions"))
        if rule_id in HISTORICAL or bucket in ("critical", "high"):
            flagged += 1
    return counts, severity, suppressed, flagged


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--bundle", type=Path, required=True)
    parser.add_argument("--source-root", type=Path, required=True)
    parser.add_argument("--source-archive", type=Path, required=True)
    parser.add_argument("--queries", type=Path, required=True)
    parser.add_argument("--sarif", type=Path, required=True)
    args = parser.parse_args()
    try:
        queries = check_queries(read_json(args.queries), args.bundle.resolve(strict=True))
        sources = check_source_archive(args.source_archive, args.source_root)
        counts, severity, suppressed, flagged = check_sarif(read_json(args.sarif))
    except (OSError, ValueError, KeyError, TypeError, AttributeError, zipfile.BadZipFile):
        # Exception messages from data may contain arbitrary text or file paths.
        print("Invalid detached CodeQL evidence; raw diagnostics retained only in disposable storage.", file=sys.stderr)
        return 2
    print(f"CodeQL {VERSION}; bundled queries={queries}; finalized Python archive entries={sources}")
    print(f"Findings={sum(counts.values())}; marked suppressed={suppressed}; release-review findings={flagged}")
    for label, count in sorted(severity.items()):
        print(f"Severity {label}: {count}")
    for rule_id in sorted(set(counts) | set(HISTORICAL)):
        print(f"Rule {rule_id}: {counts[rule_id]}")
    return int(bool(flagged))


if __name__ == "__main__":
    sys.exit(main())
