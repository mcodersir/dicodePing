#!/usr/bin/env python3
"""Check exact GitHub Actions provenance before decrypting Android 5.1.4 inputs."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import stat
import tempfile
import zipfile

REPO = "mcodersir/dicodePing"
PRODUCER = ".github/workflows/fox-warp-android-release-shape-514.yml"
SEALED = "android-5.1.4-unsigned.cms"
MAX_BYTES = 5 * 1024**3


def check(ok, err):
    if not ok:
        raise ValueError(err)


def regular(path, cap):
    info = path.lstat()
    check(stat.S_ISREG(info.st_mode) and info.st_nlink == 1 and 0 < info.st_size <= cap,
          "expected a private, bounded regular file")
    return info


def unique(pairs):
    out = {}
    for key, value in pairs:
        check(key not in out, "duplicate GitHub metadata field")
        out[key] = value
    return out


def json_file(path):
    regular(path, 1024 * 1024)
    return json.loads(path.read_bytes(), object_pairs_hook=unique)


def verify_metadata(run, artifact, args):
    source, branch = args.source_sha, "codex/dev-5.1.4"
    project = run.get("repository") or {}
    head_project = run.get("head_repository") or {}
    check(project.get("full_name") == REPO == head_project.get("full_name"),
          "wrong source repository or a fork")
    repo_id = project.get("id")
    check(type(repo_id) is int and repo_id > 0 and repo_id == head_project.get("id"), "wrong repository ID")
    check((run.get("id"), run.get("run_attempt"), run.get("event"), run.get("head_sha"),
           run.get("head_branch"), run.get("path"), run.get("status"), run.get("conclusion")) ==
          (args.run_id, args.attempt, "workflow_dispatch", source, branch, PRODUCER, "completed", "success"),
          "wrong source run, workflow, attempt or conclusion")
    check((artifact.get("id"), artifact.get("name"), artifact.get("expired"), artifact.get("digest")) ==
          (args.artifact_id, f"android-514-sealed-{args.run_id}-{args.attempt}", False,
           "sha256:" + args.archive_sha256), "wrong or expired encrypted artifact")
    upstream = artifact.get("workflow_run") or {}
    check((upstream.get("id"), upstream.get("repository_id"), upstream.get("head_repository_id"),
           upstream.get("head_sha"), upstream.get("head_branch")) == (args.run_id, repo_id, repo_id, source, branch),
          "artifact does not originate from the admitted source")
    size = artifact.get("size_in_bytes")
    check(type(size) is int and 0 < size <= MAX_BYTES, "invalid encrypted artifact length")
    return size


def extract_exact(args, size):
    check(regular(args.archive, MAX_BYTES).st_size == size, "downloaded archive size differs")
    with args.archive.open("rb") as stream:
        check(hashlib.file_digest(stream, "sha256").hexdigest() == args.archive_sha256, "archive checksum mismatch")
    check(not args.output.exists() and not args.output.is_symlink(), "new output required")
    with zipfile.ZipFile(args.archive) as z:
        entries = z.infolist()
        check(len(entries) == 1, "archive must contain exactly one encrypted file")
        e = entries[0]
        check(e.filename == e.orig_filename == SEALED and not e.is_dir()
              and not stat.S_ISLNK(e.external_attr >> 16) and not e.flag_bits & 1
              and e.compress_type in (zipfile.ZIP_STORED, zipfile.ZIP_DEFLATED)
              and 0 < e.file_size <= MAX_BYTES and e.file_size <= e.compress_size * 2,
              "archive has a missing, oversized or unexpected encrypted file")
        os.umask(0o077)
        with tempfile.TemporaryDirectory(prefix=".android514-admission-", dir=args.output.parent) as tmp:
            out = Path(tmp) / SEALED
            with z.open(e) as src, out.open("xb") as dst:
                shutil.copyfileobj(src, dst, 1024 * 1024)
            os.link(out, args.output)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for key in ("run-info", "artifact-info", "archive", "output"):
        parser.add_argument("--" + key, type=Path, required=True)
    for key in ("run-id", "attempt", "artifact-id"):
        parser.add_argument("--" + key, type=int, required=True)
    for key in ("source-sha", "archive-sha256"):
        parser.add_argument("--" + key, required=True)
    args = parser.parse_args()
    try:
        check(args.run_id > 0 and args.artifact_id > 0 and args.attempt > 0
              and re.fullmatch(r"[a-f0-9]{40}", args.source_sha)
              and re.fullmatch(r"[a-f0-9]{64}", args.archive_sha256), "invalid independent pins")
        size = verify_metadata(json_file(args.run_info), json_file(args.artifact_info), args)
        extract_exact(args, size)
    except (ValueError, OSError, TypeError, AttributeError, zipfile.BadZipFile) as exc:
        parser.exit(1, f"Android signing artifact rejected: {exc}.\n")
    print("PASS reviewed run provenance and encrypted archive; signing has not run.")


if __name__ == "__main__":
    main()
