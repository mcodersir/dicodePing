#!/usr/bin/env python3
"""Check package-manager upgrade/data retention on an isolated Android emulator.

Both APKs use the runner's disposable debug signer. This is not a test of the
production signer, the Android installer UI, or an upgrade on a real phone.
"""
import argparse
from pathlib import Path
import re
import shlex
import subprocess
import time

PACKAGE = "ir.dicode.ping.fdroid"
ACTIVITY = PACKAGE + "/com.v2ray.ang.ui.main.MainActivity"
BASELINE_VERSION_NAME = "5.1.2"
BASELINE_VERSION_CODE = 55100200
MARKER = "dicode-513-debug-upgrade-fixture"
MARKER_PATH = "files/dicode-513-upgrade-fixture"


def adb(*args, expected=True):
    result = subprocess.run(
        ("adb", *map(str, args)), text=True, capture_output=True, timeout=120
    )
    if expected and result.returncode:
        raise RuntimeError(f"ADB command failed: {args[0]}\n{result.stdout}{result.stderr}")
    return result


def require_emulator():
    devices = [
        line.split()
        for line in adb("devices").stdout.splitlines()[1:]
        if line.strip()
    ]
    if (
        len(devices) != 1
        or len(devices[0]) < 2
        or devices[0][1] != "device"
        or not re.fullmatch(r"emulator-\d+", devices[0][0])
        or not any(
            adb("shell", "getprop", prop).stdout.strip() == "1"
            for prop in ("ro.kernel.qemu", "ro.boot.qemu")
        )
    ):
        raise RuntimeError("Only one isolated Android emulator may be attached")


def version_matches(name, code):
    info = adb("shell", "dumpsys", "package", PACKAGE).stdout
    if not re.search(rf"\bversionCode={code}\b", info) or not re.search(
        rf"(?m)^\s*versionName={re.escape(name)}\s*$", info
    ):
        raise RuntimeError(f"Expected version {name} and code {code}")


def launch():
    result = adb("shell", "am", "start", "-W", "-n", ACTIVITY)
    if "Status: ok" not in result.stdout:
        raise RuntimeError(f"Activity did not start: {result.stdout}")
    time.sleep(2)
    if not adb("shell", "pidof", PACKAGE).stdout.strip():
        raise RuntimeError("The app process did not stay alive")


def app_shell(command):
    return adb("shell", shlex.join(("run-as", PACKAGE, "sh", "-c", command)))


def require_fixture():
    if app_shell(f"cat {MARKER_PATH}").stdout.strip() != MARKER:
        raise RuntimeError("The app-private data fixture did not survive")


def verify(baseline, candidate, wrong_signer, candidate_version_name, candidate_version_code):
    if candidate_version_code <= BASELINE_VERSION_CODE:
        raise ValueError("The candidate version code must be newer than the baseline")
    for apk in (baseline, candidate, wrong_signer):
        if not apk.is_file():
            raise FileNotFoundError(apk)
    require_emulator()
    adb("uninstall", PACKAGE, expected=False)
    try:
        adb("install", "--no-streaming", str(candidate))
        version_matches(candidate_version_name, candidate_version_code)
        launch()
        print("PASS fresh development APK install and startup", flush=True)

        adb("uninstall", PACKAGE)
        adb("install", "--no-streaming", str(baseline))
        version_matches(BASELINE_VERSION_NAME, BASELINE_VERSION_CODE)
        launch()
        adb("shell", "am", "force-stop", PACKAGE)
        app_shell(f"mkdir -p files && printf %s {MARKER} > {MARKER_PATH}")
        require_fixture()

        mismatch = adb("install", "--no-streaming", "-r", str(wrong_signer), expected=False)
        if mismatch.returncode == 0 or "INSTALL_FAILED_UPDATE_INCOMPATIBLE" not in (
            mismatch.stdout + mismatch.stderr
        ):
            raise RuntimeError("Android did not explicitly reject the wrong signer")
        version_matches(BASELINE_VERSION_NAME, BASELINE_VERSION_CODE)
        require_fixture()
        print("PASS wrong-signer update rejected without losing existing app data", flush=True)

        adb("install", "--no-streaming", "-r", str(candidate))
        version_matches(candidate_version_name, candidate_version_code)
        require_fixture()
        launch()
        adb("shell", "am", "force-stop", PACKAGE)
        require_fixture()
        print(f"PASS {BASELINE_VERSION_NAME} -> {candidate_version_name} in-place upgrade retains app data", flush=True)

        rejected = adb("install", "--no-streaming", "-r", str(baseline), expected=False)
        if rejected.returncode == 0 or "INSTALL_FAILED_VERSION_DOWNGRADE" not in (
            rejected.stdout + rejected.stderr
        ):
            raise RuntimeError("Android did not explicitly reject the downgrade")
        version_matches(candidate_version_name, candidate_version_code)
        require_fixture()
        print("PASS downgrade rejected without replacing the app or losing data", flush=True)
    finally:
        adb("uninstall", PACKAGE, expected=False)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--baseline", required=True, type=Path)
    parser.add_argument("--candidate", required=True, type=Path)
    parser.add_argument("--wrong-signer", required=True, type=Path)
    parser.add_argument("--candidate-version-name", default="5.1.3-dev")
    parser.add_argument("--candidate-version-code", type=int, default=55100300)
    args = parser.parse_args()
    verify(args.baseline, args.candidate, args.wrong_signer, args.candidate_version_name, args.candidate_version_code)
