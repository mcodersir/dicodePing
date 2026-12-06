#!/usr/bin/env python3
"""Check v3 integrity and upgrade signing identity on APKs downloaded from GitHub."""
import argparse
import os
from pathlib import Path
import re
import subprocess

RELEASE_CERT = "0a483317ee0bd0e2aea48d2be72c30f206d3cceb3f178ea18ca22a17d6cdfcc0"


def verify_signature(apksigner, apk):
    output = subprocess.run(
        [str(apksigner), "verify", "--min-sdk-version", "21", "--max-sdk-version",
         "36", "--verbose", "--print-certs", str(apk)],
        check=True, stdout=subprocess.PIPE, text=True,
    ).stdout
    for scheme in (1, 2, 3):
        if not re.search(rf"^Verified using v{scheme} scheme .*: true$", output, re.M):
            raise ValueError(f"{apk.name}: APK signature scheme v{scheme} didn't verify")
    certs = set(re.findall(r"certificate sha-256 digest: ([0-9a-fA-F]+)", output.lower()))
    if certs != {RELEASE_CERT}:
        raise ValueError(f"{apk.name}: APK does not use exactly the expected release certificate")
    print(f"PASS uploaded APK signature and certificate: {apk.name}", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    parser.add_argument("--apksigner", type=Path)
    parser.add_argument("--count", type=int, default=9)
    args = parser.parse_args()
    tool = args.apksigner or Path(os.environ["ANDROID_HOME"]) / "build-tools/37.0.0/apksigner"
    apks = sorted(args.directory.glob("*.apk"))
    if len(apks) != args.count:
        raise ValueError(f"Expected {args.count} uploaded APKs; found {len(apks)}")
    for apk in apks:
        verify_signature(tool, apk)


if __name__ == "__main__":
    main()
