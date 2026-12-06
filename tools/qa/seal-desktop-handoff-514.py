#!/usr/bin/env python3
"""Seal exact desktop/CLI package bytes for a reviewed 5.1.4 manual handoff."""
import argparse
import base64
import hashlib
import json
import os
from pathlib import Path
import re
import runpy
import stat
import subprocess
import tempfile
import zipfile

ROOT = Path(__file__).resolve().parents[2]
WORKFLOW = ".github/workflows/desktop-sealed-input-514.yml"
CANDIDATE = "660afcfd9ce0890128884099aabaf68aef8ea228"
REPO = "mcodersir/dicodePing"
REF = "refs/heads/codex/dev-5.1.4"
LANES = ("windows-x64", "linux-x64", "macos-x64", "macos-arm64")
HEX40 = re.compile(r"[0-9a-f]{40}")
HEX64 = re.compile(r"[0-9a-f]{64}")
NUMBER = re.compile(r"[1-9][0-9]{0,17}")
GIB = 1024**3


def require(condition, message):
    if not condition:
        raise ValueError(message)


def tool(*command):
    env = {k: os.environ[k] for k in ("PATH", "SystemRoot", "WINDIR", "LANG", "LC_ALL") if k in os.environ}
    return subprocess.run(command, env=env, check=True, capture_output=True).stdout


def scope(source, source_root):
    allowed = {
        "RUNNER_ENVIRONMENT": "github-hosted",
        "GITHUB_REPOSITORY": REPO,
        "GITHUB_REF": REF,
        "GITHUB_WORKFLOW_REF": f"{REPO}/{WORKFLOW}@{REF}",
        "GITHUB_EVENT_NAME": "workflow_dispatch",
        "REVIEWED_SOURCE_SHA": source,
    }
    require(source == CANDIDATE and all(os.environ.get(k) == v for k, v in allowed.items()),
            "reviewed exact manual build only")
    for name in os.environ:
        require(not name.startswith(("DICODE_KEY", "ANDROID_KEYSTORE", "ANDROID_KEY_", "TRANSPORT_KEY")),
                "secret signing or transport identity forbidden in the build")
    run, attempt = (os.environ.get(k, "") for k in ("GITHUB_RUN_ID", "GITHUB_RUN_ATTEMPT"))
    require(NUMBER.fullmatch(run) and NUMBER.fullmatch(attempt), "exact hosted run identity required")
    tooling = os.environ.get("GITHUB_SHA", "")
    require(HEX40.fullmatch(tooling) and ROOT.name == "tooling"
            and tool("git", "-C", str(ROOT), "rev-parse", "HEAD").decode().strip() == tooling,
            "reviewed tooling checkout mismatch")
    require(source_root.resolve(strict=True) == ROOT.parent / "application"
            and not source_root.is_symlink()
            and tool("git", "-C", str(source_root), "rev-parse", "HEAD").decode().strip() == source,
            "source checkout mismatch")
    tree = tool("git", "-C", str(source_root), "rev-parse", "HEAD^{tree}").decode().strip()
    require(HEX40.fullmatch(tree), "source tree identity missing")
    temp = Path(os.environ["RUNNER_TEMP"]).resolve(strict=True)
    require(temp.is_dir(), "invalid hosted runner temporary directory")
    return temp, int(run), int(attempt), tree, tooling


def regular(path, cap):
    info = path.lstat()
    require(stat.S_ISREG(info.st_mode) and info.st_nlink == 1 and 0 < info.st_size <= cap,
            f"invalid staged package file: {path.name}")
    return info


def collect(dist, lane):
    inv = runpy.run_path(str(ROOT / "scripts/stage-release-candidate-514.py"))
    names = inv["inventory"]()[lane]["packages"]
    manifests = {entry["manifest"] for entry in names.values()}
    require(dist.is_dir() and not dist.is_symlink(), "invalid staging folder")
    stage = {p.name for p in dist.iterdir()}
    # macOS package-desktop.py keeps its verified .app build in this non-output directory.
    if lane.startswith("macos") and "app-bundle" in stage:
        transient = dist / "app-bundle"
        require(transient.is_dir() and not transient.is_symlink(), "unexpected macOS staging entry")
        stage.remove("app-bundle")
    require(stage == set(names) | manifests, "unexpected or missing desktop/CLI package files")
    digest_rows, manifest_rows = {}, {}
    for manifest in sorted(manifests):
        path = dist / manifest
        regular(path, 64 * 1024)
        blob = path.read_bytes()
        manifest_rows[manifest] = {"size": len(blob), "sha256": hashlib.sha256(blob).hexdigest()}
        found = set()
        for row in blob.decode("utf-8-sig").splitlines():
            match = inv["DIGEST_ROW"].fullmatch(row)
            require(match is not None, "malformed package checksum row")
            digest, name = match.groups()
            require(name in names and names[name]["manifest"] == manifest and name not in digest_rows,
                    "unexpected, misplaced or duplicate package checksum row")
            found.add(name)
            digest_rows[name] = {**names[name], "sha256": digest}
        require(found == {n for n, data in names.items() if data["manifest"] == manifest},
                "incomplete package checksum inventory")
    for name, row in digest_rows.items():
        row["size"] = regular(dist / name, 2 * GIB).st_size
    require(sum(row["size"] for row in digest_rows.values()) <= 5 * GIB, "desktop lane exceeds its size bound")
    return digest_rows, manifest_rows


def archive_exact(dist, archive, receipt):
    with zipfile.ZipFile(archive, "x", compression=zipfile.ZIP_STORED) as z:
        z.writestr("receipt.json", json.dumps(receipt, sort_keys=True, separators=(",", ":")) + "\n")
        for name, row in sorted({**receipt["assets"], **receipt["manifests"]}.items()):
            # Hash the same bytes actually written to the archive, not a pre-copy snapshot.
            digest, count = hashlib.sha256(), 0
            with (dist / name).open("rb") as src, z.open(name, "w", force_zip64=True) as dst:
                while data := src.read(1024 * 1024):
                    count += len(data)
                    require(count <= row["size"], "package grew during sealing")
                    digest.update(data)
                    dst.write(data)
            require(count == row["size"] and digest.hexdigest() == row["sha256"],
                    f"packaged data does not match checksum: {name}")


def seal(args):
    temp, run, attempt, tree, tooling = scope(args.source_sha, args.source_root)
    require(args.dist.resolve(strict=True) == args.source_root.resolve(strict=True) / 'dist' and not args.dist.is_symlink(),
            'invalid exact application output directory')
    output = args.output.absolute()
    require(output.parent.resolve(strict=True) == temp and output.name == f"desktop-514-{args.lane}.cms"
            and not output.exists() and not output.is_symlink(), "new canonical ciphertext output required")
    cert_pin = os.environ.get("ANDROID_514_TRANSPORT_CERT_SHA256", "")
    require(HEX64.fullmatch(args.recipient_sha256) and cert_pin == args.recipient_sha256,
            "independently reviewed recipient pin must match repository configuration")
    b64 = os.environ.get("ANDROID_514_TRANSPORT_CERT_B64", "")
    require(0 < len(b64) <= 8192, "public transport certificate missing")
    cert = base64.b64decode(b64, validate=True)
    require(b"PRIVATE KEY" not in cert and cert.count(b"-----BEGIN CERTIFICATE-----") == 1,
            "expected one public transport certificate")
    require(tool("openssl", "version").startswith(b"OpenSSL 3."), "OpenSSL 3 is required for the CMS profile")
    assets, manifests = collect(args.dist, args.lane)
    receipt = {"schema": "dicodeping-desktop-sealed-514.v1", "release_ready": False, "version": "5.1.4",
               "repository": REPO, "workflow": WORKFLOW, "source_sha": args.source_sha, "source_tree": tree,
               "tooling_sha": tooling,
               "lane": args.lane, "run_id": run, "run_attempt": attempt, "recipient_sha256": cert_pin,
               "signature_status": {"windows-x64": "unsigned", "linux-x64": "unsigned",
                                    "macos-x64": "ad-hoc-not-notarized", "macos-arm64": "ad-hoc-not-notarized"}[args.lane],
               "assets": assets, "manifests": manifests}
    os.umask(0o077)
    with tempfile.TemporaryDirectory(prefix="desktop-514-seal-", dir=temp) as directory:
        private = Path(directory)
        recipient, clear, encrypted = (private / name for name in ("recipient.pem", "lane.zip", "lane.cms"))
        recipient.write_bytes(cert)
        der = tool("openssl", "x509", "-in", str(recipient), "-outform", "DER")
        require(hashlib.sha256(der).hexdigest() == cert_pin, "recipient certificate does not match pin")
        archive_exact(args.dist, clear, receipt)
        tool("openssl", "cms", "-encrypt", "-aes-256-gcm", "-binary", "-stream", "-outform", "DER", "-in",
             str(clear), "-out", str(encrypted), "-recip", str(recipient), "-keyopt", "rsa_padding_mode:oaep",
             "-keyopt", "rsa_oaep_md:sha256", "-keyopt", "rsa_mgf1_md:sha256")
        regular(encrypted, 5 * GIB + 32 * 1024**2)
        os.link(encrypted, output)
    return receipt


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dist", type=Path, required=True)
    parser.add_argument("--lane", choices=LANES, required=True)
    parser.add_argument("--source-sha", required=True)
    parser.add_argument("--source-root", type=Path, required=True)
    parser.add_argument("--recipient-sha256", required=True)
    parser.add_argument("--output", type=Path, required=True)
    try:
        receipt = seal(parser.parse_args())
    except subprocess.CalledProcessError:
        parser.exit(1, "Desktop capsule refused: tool rejected source or encryption input.\n")
    except (OSError, ValueError, KeyError) as exc:
        parser.exit(1, f"Desktop capsule refused: {exc}.\n")
    print(f"Sealed {len(receipt['assets'])} exact {receipt['lane']} packages; not published or approved.")


if __name__ == "__main__":
    main()
