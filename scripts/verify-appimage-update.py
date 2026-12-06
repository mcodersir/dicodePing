#!/usr/bin/env python3
"""Check embedded AppImage update information and its matching zsync control file."""

import hashlib
import pathlib
import subprocess
import sys

image = pathlib.Path(sys.argv[1]).resolve()
control = image.with_name(image.name + ".zsync")
embedded = subprocess.check_output([str(image), "--appimage-updateinformation"], text=True).strip()
expected = "gh-releases-zsync|mcodersir|dicodePing|latest|DicodePing-*-linux-x64.AppImage.zsync"
if embedded != expected:
    raise ValueError(f"Unexpected embedded update information: {embedded!r}")

with control.open("rb") as file:
    headers = {}
    while True:
        line = file.readline(8192)
        if line in (b"\n", b"\r\n"):
            break
        if not line or len(line) == 8192:
            raise ValueError("Invalid zsync control header")
        name, _, value = line.decode("ascii").partition(":")
        headers[name] = value.strip()
    if not file.read(1):
        raise ValueError("zsync block checksums are missing")

if headers.get("Filename") != image.name or headers.get("URL") != image.name:
    raise ValueError("The zsync control file points to the wrong package")
if int(headers.get("Length", "0")) != image.stat().st_size:
    raise ValueError("The zsync package length does not match the AppImage")
with image.open("rb") as file:
    digest = hashlib.file_digest(file, "sha1").hexdigest()
if headers.get("SHA-1", "").lower() != digest:
    raise ValueError("The zsync package SHA-1 does not match the AppImage")
print("Verified AppImage update information and matching zsync control file.")
