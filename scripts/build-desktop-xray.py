#!/usr/bin/env python3
"""Build the pinned desktop Xray runtime with compatibility for older configurations."""

import argparse
import os
import pathlib
import subprocess
import tempfile

ROOT = pathlib.Path(__file__).resolve().parents[1]
PIN = "be084ade21cd469ae036342107325a631ba23996"
TARGETS = {
    "win-x64": ("windows", "amd64"),
    "win-x86": ("windows", "386"),
    "linux-x64": ("linux", "amd64"),
    "osx-x64": ("darwin", "amd64"),
    "osx-arm64": ("darwin", "arm64"),
}

parser = argparse.ArgumentParser()
parser.add_argument("--rid", required=True, choices=TARGETS)
parser.add_argument("--output", required=True, type=pathlib.Path)
args = parser.parse_args()
target = args.output.resolve()
target.parent.mkdir(parents=True, exist_ok=True)
go_os, go_arch = TARGETS[args.rid]
build_env = {**os.environ, "GOOS": go_os, "GOARCH": go_arch, "CGO_ENABLED": "0", "GOTOOLCHAIN": "local"}
with tempfile.TemporaryDirectory(prefix="dicode-xray-") as directory:
    source = pathlib.Path(directory) / "xray"
    subprocess.run([
        "git", "clone", "--quiet", "--depth", "1", "--branch", "v26.12.15",
        "https://github.com/patterniha/Xray-core.git", str(source),
    ], check=True)
    actual = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=source, text=True).strip()
    if actual != PIN:
        raise RuntimeError(f"Unexpected Xray source commit: {actual}")
    subprocess.run(["git", "apply", str(ROOT / "scripts/patches/xray-legacy-config.patch")], cwd=source, check=True)
    if args.rid == "linux-x64":
        subprocess.run(["go", "test", "-run", "TestDestination", "./common/net"], cwd=source, env=build_env, check=True)
        subprocess.run(["go", "test", "-run", "^TestDicodeLegacyOutbound$", "./infra/conf"], cwd=source, env=build_env, check=True)
    subprocess.run([
        "go", "build", "-mod=readonly", "-trimpath", "-buildvcs=false",
        "-ldflags", f"-X github.com/xtls/xray-core/core.build={PIN[:12]}-dicode -s -w -buildid=",
        "-o", str(target), "./main",
    ], cwd=source, env=build_env, check=True)
