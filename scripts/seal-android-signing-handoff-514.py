#!/usr/bin/env python3
"""Seal or open nine exact unsigned Android inputs; never sign or publish."""
import argparse
import hashlib
import os
from pathlib import Path
import runpy
import shutil
import stat
import subprocess
import tempfile
import zipfile

S = runpy.run_path(str(Path(__file__).with_name("sign-android-stable-514.py")))
NAMES = S["NAMES"]
MAX_APK = S["MAX_APK"]
CAPS = {**{name: MAX_APK for name in NAMES}, "receipt.json": 65536}
MAX_ARCHIVE = sum(CAPS.values()) + 8 * 1024 * 1024
OAEP = ("-keyopt", "rsa_padding_mode:oaep", "-keyopt", "rsa_oaep_md:sha256",
        "-keyopt", "rsa_mgf1_md:sha256")


def require(ok, msg):
    if not ok:
        raise ValueError(msg)


def tool(*args):
    env = {k: os.environ[k] for k in ("PATH", "LC_ALL", "LANG") if k in os.environ}
    return subprocess.run(["openssl", *args], env=env, check=True, capture_output=True).stdout


def new_output(path):
    require(not path.exists() and not path.is_symlink() and path.parent.is_dir(),
            "a new output in an existing directory is required")


def certificate(path, expected):
    S["file_info"](path, 8192)
    der = tool("x509", "-in", path, "-outform", "DER")
    require(hashlib.sha256(der).hexdigest() == expected, "transport recipient pin mismatch")


def compare_file(path, name, receipt):
    S["file_info"](path, CAPS[name])
    require(S["digest"](path) == receipt["apks"][name], "APK content differs from independent receipt")


def seal(a, work):
    receipt = S["load_receipt"](a.receipt, a.receipt_sha256, a.source_sha)
    require(a.inputs.is_dir() and not a.inputs.is_symlink()
            and {x.name for x in a.inputs.iterdir()} == set(NAMES), "invalid unsigned input set")
    archive, sealed = work / "inputs.zip", work / "sealed.cms"
    with zipfile.ZipFile(archive, "x", compression=zipfile.ZIP_STORED) as z:
        z.write(a.receipt, "receipt.json")
        for name in sorted(NAMES):
            source = a.inputs / name
            compare_file(source, name, receipt)
            z.write(source, name)
    tool("cms", "-encrypt", "-aes-256-gcm", "-binary", "-stream", "-outform", "DER",
         "-in", archive, "-out", sealed, "-recip", a.recipient, *OAEP)
    S["file_info"](sealed, MAX_ARCHIVE)
    new_output(a.output)
    os.link(sealed, a.output)


def extract(archive, dest, receipt_pin, source_sha):
    with zipfile.ZipFile(archive) as z:
        entries = z.infolist()
        require(len(entries) == len(CAPS) and {e.filename for e in entries} == set(CAPS),
                "unexpected or duplicate handoff entries")
        for e in entries:
            require(e.filename == e.orig_filename and not stat.S_ISLNK(e.external_attr >> 16)
                    and not e.flag_bits & 1 and e.compress_type == zipfile.ZIP_STORED
                    and e.compress_size == e.file_size and 0 < e.file_size <= CAPS[e.filename],
                    "invalid handoff entry")
        dest.mkdir()
        (dest / "apks").mkdir()
        with z.open("receipt.json") as src, (dest / "receipt.json").open("xb") as dst:
            shutil.copyfileobj(src, dst, 1024 * 1024)
        receipt = S["load_receipt"](dest / "receipt.json", receipt_pin, source_sha)
        for name in sorted(NAMES):
            target = dest / "apks" / name
            with z.open(name) as src, target.open("xb") as dst:
                shutil.copyfileobj(src, dst, 1024 * 1024)
            compare_file(target, name, receipt)


def unseal(a, work):
    S["file_info"](a.sealed, MAX_ARCHIVE)
    S["file_info"](a.identity_file, 16384)
    archive, verified = work / "decoded.zip", work / "reviewed"
    # Never inspect or make output available unless authentication succeeds.
    tool("cms", "-decrypt", "-binary", "-inform", "DER", "-in", a.sealed,
         "-out", archive, "-recip", a.recipient, "-inkey", a.identity_file)
    S["file_info"](archive, MAX_ARCHIVE)
    extract(archive, verified, a.receipt_sha256, a.source_sha)
    new_output(a.output)
    verified.rename(a.output)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    steps = parser.add_subparsers(dest="action", required=True)
    for action, paths in (("seal", ("inputs", "receipt")), ("unseal", ("sealed", "identity-file"))):
        command = steps.add_parser(action)
        for field in ("recipient", "output", *paths):
            command.add_argument("--" + field, type=lambda s: Path(s).absolute(), required=True)
        for field in ("recipient-sha256", "receipt-sha256", "source-sha"):
            command.add_argument("--" + field, required=True)
    a = parser.parse_args()
    try:
        os.umask(0o077)
        new_output(a.output)
        certificate(a.recipient, a.recipient_sha256)
        with tempfile.TemporaryDirectory(prefix=".android514-handoff-", dir=a.output.parent) as temp:
            (seal if a.action == "seal" else unseal)(a, Path(temp))
    except subprocess.CalledProcessError:
        parser.exit(1, "Sealed Android handoff stopped: transport operation rejected.\n")
    except (OSError, ValueError, zipfile.BadZipFile) as exc:
        parser.exit(1, f"Sealed Android handoff stopped: {exc}.\n")
    print("PASS exact reviewed unsigned handoff; not signed or published.")


if __name__ == "__main__":
    main()
