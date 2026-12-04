"""GitHub read-only approval, provenance and release-byte verification."""
import argparse
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import re
import shutil
import stat
import subprocess
from zipfile import ZipFile

REPO = "mcodersir/dicodePing"
BRANCH = "codex/dev-5.1.3"
TAG = "v5.1.3-rc.1"
SOURCE = "085b4732727f5c6934982b6b7b3b93f4c7575e75"
RUNS = {"primary": (47413955264, ".github/workflows/package-preflight-513.yml"),
        "android9": (47413955206, ".github/workflows/android9-proof-513.yml"),
        "verify": (47413955166, ".github/workflows/ci.yml")}


def need(condition, reason):
    if not condition:
        raise ValueError(reason)


def get_json(path):
    def unique(pairs):
        obj = {}
        for k, v in pairs:
            need(k not in obj, "duplicate JSON key")
            obj[k] = v
        return obj
    return json.loads(path.read_bytes(), object_pairs_hook=unique)


def api(path):
    return json.loads(subprocess.check_output(["gh", "api", f"repos/{REPO}/{path}"]))


def validate_run(data, run, path):
    return (data.get("id") == run and data.get("path") == path and data.get("head_sha") == SOURCE
            and data.get("head_branch") == BRANCH and data.get("event") == "push"
            and data.get("status") == "completed" and data.get("conclusion") == "success"
            and type(data.get("run_attempt")) is int and data["run_attempt"] > 0
            and all(data.get(k, {}).get("full_name") == REPO for k in ("repository", "head_repository")))


def validate_jobs(family, jobs):
    def passed(job):
        return job.get("status") == "completed" and job.get("conclusion") == "success"

    expected = {"primary": {"android", "collect"},
                "verify": {"fox", "desktop-windows-isolated"},
                "android9": {"legacy-apk (arm64-v8a, android/arm64)", "legacy-apk (x86_64, android/amd64)"}}[family]
    for name in expected:
        subset = [j for j in jobs if j.get("name") == name]
        need(len(subset) == 1 and passed(subset[0]), f"required job failed or missing: {name}")
    if family == "primary":
        desktop = [j for j in jobs if j.get("name", "").startswith("desktop (")]
        need(len(desktop) == 8 and all(map(passed, desktop)), "not all 8 desktop jobs passed")


def request_gate(request_path, warp_path, event_path, notes_path=None):
    request = get_json(request_path)
    event = get_json(event_path)
    h = hashlib.sha256(request_path.read_bytes()).hexdigest()
    need(os.environ.get("GITHUB_RUN_ATTEMPT") == "1"
         and event.get("ref") == "refs/heads/codex/prerelease-513-draft"
         and event.get("repository", {}).get("full_name") == REPO
         and f"[publish prerelease v5.1.3-rc.1 sha256:{h}]" in event.get("head_commit", {}).get("message", "").splitlines(),
         "draft request is not the explicitly approved first push")
    need(request.get("source_sha") == SOURCE and request.get("tag") == TAG and request.get("operation") == "verify-draft-then-prerelease",
         "request source/tag/operation mismatch")
    need(notes_path is not None and hashlib.sha256(notes_path.read_bytes()).hexdigest() == request.get("notes_sha256"),
         "release notes digest mismatch")
    approved_warp = request.get("warp_report_sha256")
    need(hashlib.sha256(warp_path.read_bytes()).hexdigest() == approved_warp, "controlled WARP evidence digest mismatch")
    warp = get_json(warp_path)
    need(warp.get("source_sha") == SOURCE and warp.get("result") == "pass"
         and isinstance(warp.get("evidence_id"), str) and bool(warp["evidence_id"].strip()),
         "controlled WARP is not a recorded PASS for this exact source")
    artifacts = request.get("artifacts")
    need(isinstance(artifacts, dict) and set(artifacts) == {"primary", "android9"}
         and all(type(v) is int and v > 0 for v in artifacts.values()) and len(set(artifacts.values())) == 2,
         "two fixed unique artifact IDs are required")
    return artifacts


def archive_entries(files, zip_path, out):
    with ZipFile(zip_path) as z:
        infos = [i for i in z.infolist() if not i.is_dir()]
        pairs = {i.filename: i for i in infos}
        need(len(infos) == len(pairs) and set(pairs) == set(files), "archive entries differed from allowed files")
        for allowed, filename in files.items():
            i = pairs[allowed]
            need(i.file_size > 0 and not stat.S_ISLNK(i.external_attr >> 16), "invalid zip member")
            with z.open(i) as src, (out / filename).open("xb") as dest:
                shutil.copyfileobj(src, dest, length=1024 * 1024)


def prepare(args):
    approved = request_gate(args.request, args.warp, args.event, args.notes)
    spec = importlib.util.spec_from_file_location("collector", args.collector)
    c = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(c)
    attempts = {}
    for family, (run, workflow) in RUNS.items():
        data = api(f"actions/runs/{run}")
        need(validate_run(data, run, workflow), f"{family} run failed, is pending, or has wrong provenance")
        attempt = attempts[family] = data["run_attempt"]
        jobs = api(f"actions/runs/{run}/attempts/{attempt}/jobs?per_page=100")
        need(jobs["total_count"] == len(jobs["jobs"]), "truncated jobs data")
        validate_jobs(family, jobs["jobs"])
    args.out.mkdir(exist_ok=False)
    rows = []
    for family, groups in (("primary", c.PRIMARY_GROUPS), ("android9", ("android9-arm64",))):
        run, attempt = RUNS[family][0], attempts[family]
        want_artifact = (f"dicodeping-5.1.3-rc.1-candidate-{attempt}" if family == "primary"
                         else f"rc513-android9-arm64-proof-{attempt}")
        allowed = api(f"actions/runs/{run}/artifacts?name={want_artifact}")
        matches = [a for a in allowed["artifacts"] if a.get("id") == approved[family] and a.get("name") == want_artifact]
        need(len(matches) == 1 and allowed["total_count"] == 1 and not matches[0].get("expired", True),
             "approved artifact ID/name missing or expired")
        a = matches[0]
        need(bool(re.fullmatch(r"sha256:[a-f0-9]{64}", a.get("digest") or "")), "artifact digest unavailable")
        folders = args.out.parent / f"ci-{family}"
        folders.mkdir()
        archive = args.out.parent / f"ci-{family}.zip"
        with archive.open("xb") as dest:
            subprocess.run(["gh", "api", f"repos/{REPO}/actions/artifacts/{a['id']}/zip"], stdout=dest, check=True)
        with archive.open("rb") as src:
            need(a["digest"] == "sha256:" + hashlib.file_digest(src, "sha256").hexdigest(), "artifact zip digest differs")
        roles = {name: role for group in groups for name, role in c.roles(group).items()}
        names = {*roles, c.MANIFEST} | ({"SHA256SUMS.txt"} if family == "primary" else set())
        prefix = "" if family == "primary" else "android9-arm64/"
        archive_entries({prefix + name: name for name in names}, archive, folders)
        archive.unlink()
        manifest = get_json(folders / c.MANIFEST)
        provenance = c.provenance(SOURCE, str(run), str(attempt))
        need(all(manifest.get(k) == v for k, v in provenance.items()), "artifact manifest provenance differs")
        actual = [c.record(folders / name, role) for name, role in sorted(roles.items())]
        need(manifest.get("assets") == actual, "artifact manifest size, digest or roles differ")
        if family == "primary":
            need((folders / "SHA256SUMS.txt").read_bytes() == checksums(actual), "primary checksum list differs")
        for r in actual:
            shutil.move(folders / r["name"], args.out / r["name"])
        rows.extend(actual)
    need(len(rows) == len({r["name"] for r in rows}) == 42, "wrong final package count")
    (args.out / "SHA256SUMS.txt").write_bytes(checksums(sorted(rows, key=lambda x: x["name"])))
    rows.append(c.record(args.out / "SHA256SUMS.txt", "checksums"))
    (args.out / "upload-proof.json").write_text(json.dumps({"source": SOURCE, "tag": TAG, "assets": rows}, sort_keys=True))


def checksums(rows):
    return "".join(f"{r['sha256']}  {r['name']}\n" for r in rows).encode("ascii")


def validate_payload(directory, draft=None, published=False):
    proof = get_json(directory / "upload-proof.json")
    rows = proof["assets"]
    by_name = {r["name"]: r for r in rows}
    need(proof.get("source") == SOURCE and proof.get("tag") == TAG and len(rows) == len(by_name) == 43
         and {p.name for p in directory.iterdir()} == {*by_name, "upload-proof.json"}, "unexpected upload proof")
    for name, row in by_name.items():
        need(name == "SHA256SUMS.txt" or bool(re.fullmatch(r"DicodePing-5\.1\.3-[a-zA-Z0-9._-]+", name)), "unsafe name")
        file = directory / name
        need(file.is_file() and not file.is_symlink() and file.stat().st_size == row["bytes"], "unexpected local size")
        with file.open("rb") as stream:
            need(hashlib.file_digest(stream, "sha256").hexdigest() == row["sha256"], "unexpected local digest")
    if draft is not None:
        need(draft.get("draft") is (not published) and draft.get("prerelease") is True and draft.get("tag_name") == TAG
             and draft.get("target_commitish") == SOURCE, "wrong draft tag, state or source")
        need(len(draft.get("assets", [])) == 43, "wrong draft inventory size")
        for asset in draft["assets"]:
            name = asset.get("name")
            row = by_name.pop(name, None)
            need(row is not None and asset.get("state") == "uploaded" and type(asset.get("size")) is int
                 and asset["size"] == row["bytes"] and asset.get("digest") == f"sha256:{row['sha256']}",
                 f"uploaded asset not exact: {name}")
        need(not by_name, "missing expected draft files")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=("prepare", "check"))
    for name in ("out", "collector", "request", "warp", "event", "draft", "notes"):
        parser.add_argument("--" + name, type=Path, required=name == "out")
    parser.add_argument("--published", action="store_true")
    args = parser.parse_args()
    try:
        if args.mode == "prepare":
            need(all(getattr(args, name) for name in ("collector", "request", "warp", "event")), "missing evidence inputs")
            prepare(args)
        else:
            validate_payload(args.out, get_json(args.draft) if args.draft else None, args.published)
    except (ValueError, KeyError, TypeError, OSError, subprocess.SubprocessError) as error:
        parser.exit(1, f"FAIL: {error}\n")


if __name__ == "__main__":
    main()
