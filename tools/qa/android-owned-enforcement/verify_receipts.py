#!/usr/bin/env python3
"""Verify two captured owned-emulator result formats; does not launch or authenticate a run."""

import argparse
from pathlib import Path
import re

SPLIT_CLASS = "com.v2ray.ang.core.SplitTunnelOwnedVpn514Test"
SPLIT_METHOD = "allowlistAppliesToItsExactVpnAndLeavesNoReceiptAfterStopOrFailedReplacement"
LOCKDOWN_PROOF = "PASS isolated Android OS lockdown: owned host reachable before and after, zero accepts while absent VPN was locked down"
LOCKDOWN_CLEANUP = "PASS fixture policy, device owner, and both test APK installations removed"
MAX_LOG_BYTES = 1 << 20


def parse_split(raw: str) -> None:
    """Match the exact test, its start and pass, and the sole successful terminal code."""
    blocks = []
    fields = {}
    terminal = []
    for line in raw.splitlines():
        if line.startswith("INSTRUMENTATION_STATUS: "):
            key, eq, value = line.removeprefix("INSTRUMENTATION_STATUS: ").partition("=")
            if not eq:
                raise ValueError("Malformed Android instrumentation status")
            if key in ("class", "test", "current", "numtests"):
                if key in fields:
                    raise ValueError("Duplicate Android instrumentation field")
                fields[key] = value
        elif line.startswith("INSTRUMENTATION_STATUS_CODE: "):
            if terminal:
                raise ValueError("Android instrumentation status followed the terminal code")
            blocks.append((line.removeprefix("INSTRUMENTATION_STATUS_CODE: "), fields))
            fields = {}
        elif line.startswith("INSTRUMENTATION_CODE: "):
            terminal.append(line.removeprefix("INSTRUMENTATION_CODE: "))
        elif line.startswith(("INSTRUMENTATION_FAILED", "INSTRUMENTATION_ABORTED")):
            raise ValueError("Android instrumentation failed or was aborted")

    expected = {"class": SPLIT_CLASS, "test": SPLIT_METHOD, "current": "1", "numtests": "1"}
    if fields or terminal != ["-1"] or blocks != [("1", expected), ("0", expected)]:
        raise ValueError("The exact split UID-assignment case did not start and pass exactly once")


def parse_lockdown(raw: str) -> None:
    lines = [line for line in raw.splitlines() if line]
    if lines != [LOCKDOWN_PROOF, LOCKDOWN_CLEANUP]:
        raise ValueError("Expected both the absent-VPN lockdown receipt and verified cleanup")


def read_log(path: Path) -> str:
    with path.open("rb") as stream:
        raw = stream.read(MAX_LOG_BYTES + 1)
    if len(raw) > MAX_LOG_BYTES:
        raise ValueError("Receipt exceeds the bounded text size")
    return raw.decode("utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", required=True, help="exact frozen source commit from the trusted runner")
    parser.add_argument("--split", required=True, type=Path)
    parser.add_argument("--lockdown", required=True, type=Path)
    args = parser.parse_args()
    if not re.fullmatch(r"[a-f0-9]{40}", args.source):
        parser.error("--source must be an exact lower-case Git commit SHA")
    try:
        parse_split(read_log(args.split))
        parse_lockdown(read_log(args.lockdown))
    except (OSError, ValueError) as error:
        parser.exit(1, f"NOT VERIFIED: {error}\n")
    print(f"Receipt shape verified for supplied source {args.source}: split UID assignment and Android absent-VPN IPv4 lockdown")
    print("Source, artifact, emulator isolation, command exit and teardown provenance must be verified separately")


if __name__ == "__main__":
    main()
