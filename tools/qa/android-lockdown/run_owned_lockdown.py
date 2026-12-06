#!/usr/bin/env python3
"""Prove only the Android OS's absent-tunnel policy on an explicitly disposable emulator."""

import argparse
import hashlib
from pathlib import Path
import re
import secrets
import socket
import socketserver
import subprocess
import tempfile
import threading
import time
from zipfile import ZipFile

FIXTURE = "ir.dicode.fixture.lockdown"
VPN = "ir.dicode.ping.fdroid"
ADMIN = FIXTURE + "/.FixtureAdmin"
RUNNER = FIXTURE + "/.LockdownProbe"
SOURCE = Path(__file__).resolve().parent


def run(*cmd, timeout=30, check=True):
    return subprocess.run(
        list(map(str, cmd)), text=True, stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT, timeout=timeout, check=check,
    ).stdout.replace("\r\n", "\n").strip()


def require(condition, reason):
    if not condition:
        raise RuntimeError(reason)


def build_fixture(sdk, build_tools, tmp):
    tools = sdk / "build-tools" / build_tools
    android = sdk / "platforms" / "android-35" / "android.jar"
    require(android.is_file(), "Install Android SDK platform 35")
    for tool in ("aapt2", "d8", "zipalign", "apksigner"):
        require((tools / tool).is_file(), f"Missing pinned build-tools executable: {tool}")
    classes, dex = tmp / "classes", tmp / "dex"
    classes.mkdir()
    dex.mkdir()
    inputs = sorted((SOURCE / "src").rglob("*.java"))
    run("javac", "--release", "8", "-classpath", android, "-d", classes, *inputs)
    run(tools / "d8", "--min-api", "29", "--lib", android, "--output", dex,
        *sorted(classes.rglob("*.class")))
    resources, unsigned, aligned = (tmp / name for name in ("resources.zip", "unsigned.apk", "aligned.apk"))
    run(tools / "aapt2", "compile", "--dir", SOURCE / "res", "-o", resources)
    run(tools / "aapt2", "link", "-I", android, "--manifest", SOURCE / "AndroidManifest.xml",
        "-o", unsigned, resources)
    with ZipFile(unsigned, "a") as apk:
        apk.write(dex / "classes.dex", "classes.dex")
    run(tools / "zipalign", "-f", "4", unsigned, aligned)
    password = secrets.token_hex(16)
    key, output = tmp / "test-only.p12", tmp / "owned-lockdown-fixture.apk"
    run("keytool", "-genkeypair", "-alias", "fixture", "-keyalg", "RSA", "-keysize", "2048",
        "-validity", "1", "-dname", "CN=Disposable emulator QA", "-storetype", "PKCS12",
        "-keystore", key, "-storepass", password, "-keypass", password)
    run(tools / "apksigner", "sign", "--ks", key, "--ks-pass", "pass:" + password,
        "--ks-key-alias", "fixture", "--out", output, aligned)
    run(tools / "apksigner", "verify", output)
    return output, tools / "aapt2"


class OwnedEndpoint(socketserver.TCPServer):
    def __init__(self):
        self.guard = threading.Lock()
        self.accepts = 0
        self.successes = 0
        self.challenge = secrets.token_hex(16)
        super().__init__(("127.0.0.1", 0), ChallengeHandler)

    def counters(self):
        with self.guard:
            return self.accepts, self.successes


class ChallengeHandler(socketserver.BaseRequestHandler):
    def handle(self):
        server = self.server
        with server.guard:
            server.accepts += 1
        self.request.settimeout(2)
        expected = server.challenge.encode("ascii")
        try:
            with self.request.makefile("rb") as stream:
                answer = stream.read(len(expected))
                if answer == expected:
                    self.request.sendall(expected)
                    with server.guard:
                        server.successes += 1
        except (OSError, socket.timeout):
            # A bad/partial connection is still counted as an accept.
            return


def execute(args, fixture, aapt):
    def adb(*cmd, **kwargs):
        return run("adb", "-s", args.serial, *cmd, **kwargs)

    def shell(*cmd, **kwargs):
        return adb("shell", *cmd, **kwargs)

    def owners():
        return shell("dpm", "list-owners")

    def installed(package):
        reply = shell("pm", "path", package, check=False)
        require(not reply or reply.startswith("package:"), "Could not read exact installed-package state")
        return reply.startswith("package:")

    listed = run("adb", "devices").splitlines()[1:]
    require([line.split() for line in listed if line.strip()] == [[args.serial, "device"]],
        "Exactly one explicit, online emulator must be attached")
    require(shell("getprop", "ro.kernel.qemu") == "1", "Target does not identify as an emulator")
    require(shell("getprop", "sys.boot_completed") == "1", "Emulator is not fully booted")
    require(shell("am", "get-current-user") == "0", "Only the fresh primary Android user is supported")
    require(re.findall(r"UserInfo\{(\d+):", shell("pm", "list", "users")) == ["0"],
        "Additional Android users or profiles are not allowed")
    require(int(shell("getprop", "ro.build.version.sdk")) >= 35, "Use a fresh API 35+ emulator")
    avd = [line for line in adb("emu", "avd", "name").splitlines() if line != "OK"]
    require(avd == [args.avd], "Selected emulator does not match the explicitly named disposable AVD")
    require(owners().lower() == "no owners", "Existing device/profile ownership must not be changed")
    account_report = shell("dumpsys", "account")
    require(re.findall(r"(?m)^\s*Accounts:\s*(\d+)\s*$", account_report) == ["0"],
        "Target must have exactly the fresh empty user account state")
    for package in (FIXTURE, VPN):
        require(not installed(package), "Existing app installation or data is not allowed")

    badging = run(aapt, "dump", "badging", args.debug_apk)
    require(f"package: name='{VPN}' " in badging and
        "application-debuggable" in badging.splitlines(), "Use the exact F-Droid debug package, never a production APK")

    with OwnedEndpoint() as endpoint:
        thread = threading.Thread(target=endpoint.serve_forever, daemon=True)
        thread.start()
        instrumentation = lambda phase: shell(  # all values are fixed or independently validated
            "am", "instrument", "-w", "-e", "isolated", "yes", "-e", "phase", phase, "-e", "port",
            endpoint.server_address[1], "-e", "challenge", endpoint.challenge, RUNNER,
        )

        def phase(name):
            output = instrumentation(name)
            lines = output.splitlines()
            require(f"INSTRUMENTATION_RESULT: result=PASS {name}" in lines and
                "INSTRUMENTATION_CODE: -1" in lines, f"Fixture phase {name} did not pass: {output}")

        installed_by_this_run = []
        attempted_owner = False
        teardown = []
        try:
            # Track attempted installs so teardown can clean even if the adb client dies mid-reply.
            for package, artifact in ((FIXTURE, fixture), (VPN, args.debug_apk)):
                installed_by_this_run.append(package)
                require(adb("install", "-t", artifact).endswith("Success"), f"Install failed for {package}")
            attempted_owner = True
            shell("dpm", "set-device-owner", "--user", "0", ADMIN)
            require(FIXTURE in owners(), "Fixture did not become the device owner")

            phase("baseline")
            time.sleep(0.2)
            require(endpoint.counters() == (1, 1), "Baseline did not reach the owned host exactly once")
            phase("enroll")
            shell("am", "force-stop", VPN)
            def absent_daemon():
                output = shell("pidof", VPN, VPN + ":daemon", check=False)
                require(not output, "DicodePing process still present; absent-tunnel phase is inconclusive")
            absent_daemon()
            phase("blocked")
            absent_daemon()
            time.sleep(0.4)
            require(endpoint.counters() == (1, 1), "Host accepted a connection during the lockdown leg")
            phase("clear")
            phase("restored")
            time.sleep(0.2)
            require(endpoint.counters() == (2, 2), "Clearing lockdown did not restore the owned host route")
        finally:
            # Never touch another owner even if the command returned an ambiguous failure.
            if attempted_owner:
                try:
                    owner_state = owners()
                    if FIXTURE in owner_state:
                        try:
                            phase("clear")
                        except Exception as error:
                            teardown.append(f"Could not verify clearing fixture policy: {error}")
                        shell("dpm", "remove-active-admin", "--user", "0", ADMIN)
                    require(owners().lower() == "no owners", "Could not verify removal of fixture ownership")
                except Exception as error:
                    teardown.append(str(error))
            for package in reversed(installed_by_this_run):
                try:
                    if installed(package):
                        adb("uninstall", package)
                    require(not installed(package), f"Could not verify teardown of {package}")
                except Exception as error:
                    teardown.append(str(error))
            endpoint.shutdown()
            thread.join(3)
            require(not teardown, "Teardown not verified. Stop and discard this disposable AVD. " + "; ".join(teardown))

    print("PASS isolated Android OS lockdown: owned host reachable before and after, zero accepts while absent VPN was locked down")
    print("PASS fixture policy, device owner, and both test APK installations removed")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--i-confirm-disposable-empty-avd", required=True, action="store_true")
    parser.add_argument("--serial", required=True)
    parser.add_argument("--avd", required=True)
    parser.add_argument("--sdk", type=Path, required=True)
    parser.add_argument("--build-tools", default="35.0.0")
    parser.add_argument("--debug-apk", type=Path, required=True)
    parser.add_argument("--sha256", required=True)
    args = parser.parse_args()
    require(re.fullmatch(r"emulator-\d+", args.serial) is not None, "Refusing a non-emulator device serial")
    require(re.fullmatch(r"[a-zA-Z0-9._-]+", args.avd) is not None, "Invalid AVD name")
    require(re.fullmatch(r"\d+\.\d+\.\d+", args.build_tools) is not None, "Use a pinned SDK build-tools version")
    require(re.fullmatch(r"[0-9a-f]{64}", args.sha256) is not None, "Expected APK SHA-256 is required")
    with args.debug_apk.open("rb") as candidate:
        require(hashlib.file_digest(candidate, "sha256").hexdigest() == args.sha256, "APK digest mismatch")
    with tempfile.TemporaryDirectory(prefix="android-lockdown-owned-") as directory:
        fixture, aapt = build_fixture(args.sdk, args.build_tools, Path(directory))
        execute(args, fixture, aapt)


if __name__ == "__main__":
    main()
