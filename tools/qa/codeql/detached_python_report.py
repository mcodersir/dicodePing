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


class EvidenceCheckError(ValueError):
    """Fixed diagnostic identified by the validator, never by scan data."""


def require(condition, code):
    if not condition:
        raise EvidenceCheckError(code)


def read_json(path):
    require(0 < path.stat().st_size <= LIMIT, "size")
    return json.loads(path.read_bytes())


def check_queries(paths, bundle):
    require(isinstance(paths, list) and paths, "query-list")
    seen = set()
    for name in paths:
        require(isinstance(name, str), "query-type")
        path = Path(name).resolve(strict=True)
        require(path.suffix == ".ql" and path.is_relative_to(bundle), "query-path")
        require(path not in seen, "query-duplicate")
        seen.add(path)
    ids = set()
    for path in seen:
        with path.open(encoding="utf-8") as query:
            header = query.read(16384).split("*/", 1)[0]
        ids.update(re.findall(r"^\s*\*\s*@id\s+(py/[a-z0-9_./-]+)\s*$", header, re.M))
    require(set(HISTORICAL) <= ids, "query-history")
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
                and finalized.read(matching[0]) == source, "source-sentinel")
        count = sum(entry.filename.endswith(".py") for entry in names)
    require(count > 0, "source-coverage")
    return count


def check_sarif(doc):
    require(isinstance(doc, dict) and doc.get("version") == "2.1.0", "sarif-version")
    runs = doc.get("runs")
    require(isinstance(runs, list) and len(runs) == 1, "sarif-runs")
    run = runs[0]
    driver = run["tool"]["driver"]
    require(driver.get("name") in ("CodeQL command-line toolchain", "CodeQL"), "sarif-tool-name")
    require(driver.get("organization") == "GitHub", "sarif-tool-org")
    require(driver.get("version") == VERSION, "sarif-tool-version")
    raw_rules = driver["rules"]
    require(isinstance(raw_rules, list) and raw_rules, "sarif-rules")
    rules = {rule["id"]: rule for rule in raw_rules}
    require(len(rules) == len(raw_rules), "sarif-duplicate")
    for rule_id in HISTORICAL:
        require(rule_id in rules, "sarif-historical-missing")
        require(rules[rule_id].get("defaultConfiguration", {}).get("enabled") is True,
                "sarif-historical-disabled")
    results = run["results"]
    require(isinstance(results, list), "sarif-results")
    counts = Counter()
    severity = Counter()
    suppressed = 0
    flagged = 0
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
        counts[rule_id] += 1
        severity[bucket] += 1
        suppressed += bool(result.get("suppressions"))
        if rule_id in HISTORICAL or bucket in ("critical", "high"):
            flagged += 1
    return counts, severity, suppressed, flagged


def evidence_failure(phase, error):
    # All codes come from fixed checks above. Don't emit dynamic paths,
    # JSON values, exception repr, source, or SARIF even for malformed evidence.
    code = str(error) if isinstance(error, EvidenceCheckError) else "unreadable-or-malformed"
    print(f"Invalid detached CodeQL evidence [{phase}/{code}]; raw diagnostics are not published.",
          file=sys.stderr)
    return 2


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--bundle", type=Path, required=True)
    parser.add_argument("--source-root", type=Path, required=True)
    parser.add_argument("--source-archive", type=Path, required=True)
    parser.add_argument("--queries", type=Path, required=True)
    parser.add_argument("--sarif", type=Path, required=True)
    args = parser.parse_args()
    phase = "resolve"
    try:
        queries = check_queries(read_json(args.queries), args.bundle.resolve(strict=True))
        phase = "extraction"
        sources = check_source_archive(args.source_archive, args.source_root)
        phase = "sarif"
        counts, severity, suppressed, flagged = check_sarif(read_json(args.sarif))
    except (OSError, ValueError, KeyError, TypeError, AttributeError, zipfile.BadZipFile) as error:
        return evidence_failure(phase, error)
    print(f"CodeQL {VERSION}; bundled queries={queries}; finalized Python archive entries={sources}")
    print(f"Findings={sum(counts.values())}; marked suppressed={suppressed}; release-review findings={flagged}")
    for label, count in sorted(severity.items()):
        print(f"Severity {label}: {count}")
    for rule_id in sorted(set(counts) | set(HISTORICAL)):
        print(f"Rule {rule_id}: {counts[rule_id]}")
    return int(bool(flagged))


if __name__ == "__main__":
    sys.exit(main())
