"""Exact identity checks for install/replace evidence on a disposable Android emulator."""

import hashlib
import re


class InstallEvidenceError(ValueError):
    """The device did not prove the expected installed APK identity."""


def parse_app_version(output, package):
    sections = list(re.finditer(r"(?m)^[ \t]*Package \[([^\]\r\n]+)\][^\r\n]*:\s*$", output))
    selected = [index for index, row in enumerate(sections) if row[1] == package]
    if len(selected) != 1:
        raise InstallEvidenceError("missing or ambiguous exact package in dumpsys")
    index = selected[0]
    end = sections[index + 1].start() if index + 1 < len(sections) else len(output)
    body = output[sections[index].end():end]
    codes = re.findall(r"(?m)^[ \t]*versionCode=([1-9][0-9]*)(?=[ \t\r\n]|$)", body)
    names = re.findall(r"(?m)^[ \t]*versionName=([^ \t\r\n]+)[ \t]*\r?$", body)
    if len(codes) != 1 or len(names) != 1:
        raise InstallEvidenceError("missing or ambiguous application version")
    return int(codes[0]), names[0]


def parse_app_uid(output, package):
    matches = [
        row[2] for line in output.splitlines()
        if (row := re.fullmatch(r"package:([A-Za-z0-9._]+) uid:([1-9][0-9]*)", line)) and row[1] == package
    ]
    if len(matches) != 1 or not 10000 <= int(matches[0]) < 100000:
        raise InstallEvidenceError("missing or ambiguous primary-user app UID")
    return int(matches[0])


def parse_apk_path(output):
    rows = output.splitlines()
    if len(rows) != 1 or not (row := re.fullmatch(r"package:(/data/app/(?:[A-Za-z0-9_~.+=-]+/)+base\.apk)", rows[0])):
        raise InstallEvidenceError("expected exactly one standalone user APK")
    path = row[1]
    if any(segment in {".", ".."} for segment in path.split("/")):
        raise InstallEvidenceError("unexpected installed APK path")
    return path


def parse_remote_hash(output, path):
    row = re.fullmatch(r"([0-9a-f]{64})[ \t]+\*?" + re.escape(path) + r"\r?\n?", output)
    if not row:
        raise InstallEvidenceError("missing or ambiguous installed APK SHA-256")
    return row[1]


def verify_identity(adb, package, apk, *, expected_version=None, prior_uid=None):
    """Require the installed APK to match exact bytes, requested version and prior UID."""
    def query(*args):
        result = adb(*args)
        if result.returncode:
            raise InstallEvidenceError("could not read installed package identity")
        return result.stdout

    uid = parse_app_uid(query("shell", "pm", "list", "packages", "--user", "0", "-U", package), package)
    if prior_uid is not None and prior_uid != uid:
        raise InstallEvidenceError("app UID changed during replacement")
    path = parse_apk_path(query("shell", "pm", "path", "--user", "0", package))
    with apk.open("rb") as stream:
        expected = hashlib.file_digest(stream, "sha256").hexdigest()
    if parse_remote_hash(query("shell", "sha256sum", path), path) != expected:
        raise InstallEvidenceError("installed APK bytes differ from verified input")
    if expected_version is not None:
        actual = parse_app_version(query("shell", "dumpsys", "package", package), package)
        if actual != expected_version:
            raise InstallEvidenceError("installed APK version code/name differ from expected release")
    return uid
