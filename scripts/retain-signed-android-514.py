#!/usr/bin/env python3
"""Retain sealed signed Android 5.1.4 outputs, after protected upgrade proof."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import runpy
import tempfile
import zipfile

HOME = Path(__file__).resolve().parent
S = runpy.run_path(str(HOME / "sign-android-stable-514.py"))
T = runpy.run_path(str(HOME / "seal-android-signing-handoff-514.py"))
NAMES = sorted(S["NAMES"])
SUMS = "SHA256SUMS-android.txt"
CAPS = {**{n: S["MAX_APK"] for n in NAMES}, SUMS: 8192}


def claims(folder, *, source, receipt, run, attempt):
    S["require"](re.fullmatch(r"[a-f0-9]{40}", source)
                 and S["HEX64"].fullmatch(receipt) and run > 0 and attempt > 0,
                 "bad exact-source, receipt or runner identity")
    S["require"](folder.resolve(strict=True) == folder and folder.is_dir()
                 and {p.name for p in folder.iterdir()} == set(CAPS), "wrong signed Android matrix")
    checksums = folder / SUMS
    S["file_info"](checksums, CAPS[SUMS])
    digests = {}
    for name in NAMES:
        p = folder / name
        S["file_info"](p, CAPS[name])
        digests[name] = S["digest"](p)
    S["require"](checksums.read_bytes() ==
                 "".join(f"{digest}  {name}\n" for name, digest in digests.items()).encode("ascii"),
                 "signed Android package digests differ from signer checksums")
    return {"scope": "sealed-signed-android-514", "source_sha": source, "run_id": run,
            "run_attempt": attempt, "unsigned_receipt_sha256": receipt, "official_cert_sha256": S["CERT"],
            "files": {**digests, SUMS: S["digest"](checksums)}}


def wrap(args, work):
    manifest = claims(args.signed, source=args.source_sha, receipt=args.receipt_sha256,
                      run=args.run_id, attempt=args.run_attempt)
    raw = json.dumps(manifest, sort_keys=True, separators=(",", ":"), ensure_ascii=True).encode("ascii")
    archive, sealed = work / "signed.zip", work / "signed.cms"
    with zipfile.ZipFile(archive, "x", compression=zipfile.ZIP_STORED) as z:
        z.writestr("signed-receipt.json", raw)
        for name in sorted(CAPS):
            z.write(args.signed / name, name)
    T["tool"]("cms", "-encrypt", "-aes-256-gcm", "-binary", "-stream", "-outform", "DER",
              "-in", archive, "-out", sealed, "-recip", args.recipient, *T["OAEP"])
    S["file_info"](sealed, T["MAX_ARCHIVE"])
    T["new_output"](args.output)
    os.link(sealed, args.output)
    print("Signed Android release handoff receipt SHA-256:", hashlib.sha256(raw).hexdigest())


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("signed", "recipient", "output"):
        parser.add_argument("--" + name, type=lambda s: Path(s).absolute(), required=True)
    for name in ("source-sha", "receipt-sha256", "recipient-sha256"):
        parser.add_argument("--" + name, required=True)
    for name in ("run-id", "run-attempt"):
        parser.add_argument("--" + name, type=int, required=True)
    args = parser.parse_args()
    try:
        # Never inherit the APK signing passwords; this step needs a public cert only.
        S["require"](not any(k.startswith("DICODE_KEY") for k in os.environ),
                     "release signing credentials are forbidden in retention")
        os.umask(0o077)
        T["new_output"](args.output)
        T["certificate"](args.recipient, args.recipient_sha256)
        with tempfile.TemporaryDirectory(prefix=".android514-signed-handoff-", dir=args.output.parent) as tmp:
            wrap(args, Path(tmp))
    except (OSError, ValueError, zipfile.BadZipFile, T["subprocess"].CalledProcessError):
        parser.exit(1, "Signed Android release handoff rejected; no published output.\n")


if __name__ == "__main__":
    main()
