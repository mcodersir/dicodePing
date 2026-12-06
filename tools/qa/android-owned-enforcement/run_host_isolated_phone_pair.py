#!/usr/bin/env python3
"""Stage and run two owned API36 QA legs only on a GitHub-hosted disposable runner."""

import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import stat
import subprocess
import sys
import tempfile
import urllib.request
from zipfile import ZipFile

REPO = "mcodersir/dicodePing"
PRODUCER_BRANCH = "qa/android-owned-apks-514"
PRODUCER_PATH = ".github/workflows/android-owned-test-apks-514.yml"
PURPOSE = "android-owned-enforcement-debug-pair-514"
TEST_RUNNER = "androidx.test.runner.AndroidJUnitRunner"
APP = "ir.dicode.ping.fdroid"
TEST = APP + ".test"
SOURCE_REF = "refs/heads/codex/dev-5.1.4"
SDK_IMAGE = Path("system-images/android-36/google_apis/x86_64")
HERE = Path(__file__).resolve().parent
DATA = ("debug.apk", "instrumentation.apk", "native-inputs.sha256")
MAX_ARCHIVE = 512 << 20


def require(condition, reason):
    if not condition:
        raise ValueError(reason)


def parse_args(argv=None):
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--i-confirm-two-disposable-staging-avds", action="store_true", required=True)
    cli.add_argument("--sdk", type=Path, required=True)
    return cli.parse_args(argv)


def admission(env):
    require(env.get("GITHUB_ACTIONS") == "true" and env.get("RUNNER_ENVIRONMENT") == "github-hosted" and
            env.get("GITHUB_REPOSITORY") == REPO and env.get("GITHUB_REF") == SOURCE_REF,
            "only the exact development ref on an owned GitHub-hosted runner is allowed")
    require(bool(env.get("GH_TOKEN")), "built-in read-only workflow token missing")
    pins = {}
    for key in ("QA_SOURCE", "QA_WORKFLOW_SHA"):
        value = env.get(key, "")
        require(re.fullmatch(r"[a-f0-9]{40}", value) is not None, "malformed exact commit pin")
        pins[key] = value
    require(env.get("GITHUB_SHA") == pins["QA_SOURCE"], "runner checkout source not selected")
    for key in ("GITHUB_REPOSITORY_ID", "QA_RUN_ID", "QA_RUN_ATTEMPT", "QA_ARTIFACT_ID"):
        value = env.get(key, "")
        require(re.fullmatch(r"[1-9][0-9]{0,18}", value) is not None, "malformed artifact/run id")
        pins[key] = int(value)
    for key in ("QA_ARTIFACT_SHA256", "QA_DEBUG_SHA256", "QA_INSTRUMENTATION_SHA256"):
        value = env.get(key, "")
        require(re.fullmatch(r"[a-f0-9]{64}", value) is not None, "independent SHA-256 pin missing")
        pins[key] = value
    return pins


def check_host(sdk, java, kvm=Path("/dev/kvm")):
    require(kvm.exists() and stat.S_ISCHR(kvm.stat().st_mode) and os.access(kvm, os.R_OK | os.W_OK),
            "KVM appliance missing or not permitted; no software fallback")
    for name in ("sudo", "unshare", "ip", "setpriv", "timeout", "ss"):
        require(shutil.which(name) is not None, f"required isolation utility missing: {name}")
    for path in (sdk / "platforms/android-35/android.jar", sdk / SDK_IMAGE / "system.img",
                 sdk / SDK_IMAGE / "userdata.img", sdk / SDK_IMAGE / "source.properties"):
        require(path.is_file(), f"required SDK/AVD file missing: {path.name}")
    for path in (sdk / "emulator/emulator", sdk / "platform-tools/adb", sdk / "build-tools/35.0.0/aapt2",
                 sdk / "build-tools/35.0.0/apksigner", sdk / "build-tools/35.0.0/d8",
                 sdk / "build-tools/35.0.0/zipalign", java / "bin/java", java / "bin/javac", java / "bin/keytool"):
        require(path.is_file() and os.access(path, os.X_OK), f"preinstalled SDK/JDK tool missing: {path.name}")


def check_run(run, artifact, commit, pins):
    for key in ("repository", "head_repository"):
        repo = run.get(key) or {}
        require(repo.get("id") == pins["GITHUB_REPOSITORY_ID"] and repo.get("full_name") == REPO,
                "producer repository differs")
    expect = {"id": pins["QA_RUN_ID"], "run_attempt": pins["QA_RUN_ATTEMPT"], "path": PRODUCER_PATH,
              "head_branch": PRODUCER_BRANCH, "head_sha": pins["QA_WORKFLOW_SHA"],
              "event": "push", "status": "completed", "conclusion": "success"}
    require(all(run.get(k) == v for k, v in expect.items()), "producer run/attempt/branch/workflow differs")
    require(commit.get("sha") == pins["QA_WORKFLOW_SHA"] and
            [p.get("sha") for p in (commit.get("parents") or [])] == [pins["QA_SOURCE"]],
            "producer workflow commit must be a direct child of the source")
    origin = artifact.get("workflow_run") or {}
    require(artifact.get("id") == pins["QA_ARTIFACT_ID"] and artifact.get("name") == PURPOSE and
            artifact.get("expired") is False and artifact.get("digest") == "sha256:" + pins["QA_ARTIFACT_SHA256"] and
            type(artifact.get("size_in_bytes")) is int and 0 < artifact["size_in_bytes"] <= MAX_ARCHIVE and
            origin.get("id") == pins["QA_RUN_ID"] and origin.get("head_branch") == PRODUCER_BRANCH and
            origin.get("head_sha") == pins["QA_WORKFLOW_SHA"] and
            origin.get("head_repository_id") == pins["GITHUB_REPOSITORY_ID"] and
            origin.get("repository_id") == pins["GITHUB_REPOSITORY_ID"],
            "immutable archive origin/digest differs")


def verify_archive(archive, pins, tree):
    members = archive.infolist()
    require(len(members) == 4 and {m.filename for m in members} == {*DATA, "provenance.json"} and
            all(0 < m.file_size <= MAX_ARCHIVE and not m.is_dir() and not (m.flag_bits & 1) for m in members) and
            sum(m.file_size for m in members) <= MAX_ARCHIVE and
            archive.getinfo("provenance.json").file_size <= (16 << 10) and
            archive.getinfo("native-inputs.sha256").file_size <= (128 << 10),
            "archive shape, size or members invalid")
    import check_dispatch_provenance as shared
    report = shared.strict_json(archive.read("provenance.json"))
    entries = {}
    for filename in DATA:
        with archive.open(filename) as stream:
            entries[filename] = {"sha256": hashlib.file_digest(stream, "sha256").hexdigest(),
                                 "size": archive.getinfo(filename).file_size}
    expected = {"schema": 1, "purpose": PURPOSE, "source_sha": pins["QA_SOURCE"], "source_tree": tree,
                "source_ref": SOURCE_REF, "workflow_sha": pins["QA_WORKFLOW_SHA"],
                "workflow_ref": "refs/heads/" + PRODUCER_BRANCH, "workflow_path": PRODUCER_PATH, "event": "push",
                "repository": REPO, "run_id": pins["QA_RUN_ID"], "run_attempt": pins["QA_RUN_ATTEMPT"],
                "abi": "x86_64", "app_id": APP, "instrumentation_id": TEST, "runner": TEST_RUNNER,
                "signer_sha256": report.get("signer_sha256"), "artifacts": entries}
    require(type(report.get("schema")) is int and type(report.get("run_id")) is int and
            type(report.get("run_attempt")) is int and report == expected and
            re.fullmatch(r"[a-f0-9]{64}", report.get("signer_sha256") or "") is not None and
            entries["debug.apk"]["sha256"] == pins["QA_DEBUG_SHA256"] and
            entries["instrumentation.apk"]["sha256"] == pins["QA_INSTRUMENTATION_SHA256"],
            "archive producer manifest or independent APK hashes differ")
    return report["signer_sha256"]


def run(*command):
    return subprocess.check_output(list(map(str, command)), stderr=subprocess.STDOUT, text=True, timeout=30)


def verify_actual_apks(sdk, target, signer):
    tools = sdk / "build-tools/35.0.0"
    for filename, app_id in (("debug.apk", APP), ("instrumentation.apk", TEST)):
        apk = target / filename
        certs = run(tools / "apksigner", "verify", "--print-certs", apk)
        digests = re.findall(r"(?m)^Signer #\d+ certificate SHA-256 digest: ([a-f0-9]{64})$", certs)
        require(digests == [signer], "APK signer differs")
        badging = run(tools / "aapt2", "dump", "badging", apk)
        require(badging.startswith(f"package: name='{app_id}' ") and "application-debuggable" in badging.splitlines(),
                "unexpected package or non-debug APK")
        if filename == "debug.apk":
            require(re.search(r"(?m)^native-code:.*'x86_64'", badging) is not None,
                    "x86_64 app payload missing")
        else:
            require(f"instrumentation: name='{TEST_RUNNER}'" in badging and f"targetPackage='{APP}'" in badging,
                    "test APK has a different target or Android instrumentation runner")


def clone_clean_avds(root):
    avd = root / "avds"
    avd.mkdir()
    # Whitelisted clone of a local SDK-image config only: never copy userdata, snapshots or external disks.
    template = {"avd.ini.encoding": "UTF-8", "target": "android-36",
        "image.sysdir.1": SDK_IMAGE.as_posix() + "/", "tag.id": "google_apis", "tag.display": "Google APIs",
        "abi.type": "x86_64", "hw.cpu.arch": "x86_64", "hw.cpu.ncore": "2",
        "hw.lcd.height": "2400", "hw.lcd.width": "1080", "hw.lcd.density": "420",
        "hw.ramSize": "4096", "hw.gpu.enabled": "yes", "hw.gpu.mode": "swiftshader_indirect",
        "hw.sdCard": "no", "hw.camera.back": "none", "hw.camera.front": "none", "PlayStore.enabled": "false"}
    for kind in ("split", "lockdown"):
        name = f"dicode-owned-{kind}-514"
        disk = avd / (name + ".avd")
        disk.mkdir()
        (disk / "config.ini").write_text("".join(f"{key}={value}\n" for key, value in
            dict(template, AvdId=name).items()), encoding="utf-8")
        (avd / (name + ".ini")).write_text(f"avd.ini.encoding=UTF-8\npath={disk}\ntarget=android-36\n", encoding="utf-8")
    return avd


def main():
    args = parse_args()
    try:
        require(os.getuid() != 0, "do not run the outer orchestration as root")
        pins = admission(os.environ)
        sdk = args.sdk.resolve(strict=True)
        java = Path(os.environ["JAVA_HOME"]).resolve(strict=True)
        check_host(sdk, java)
        workspace = Path(run("git", "rev-parse", "--show-toplevel").strip())
        require(run("git", "rev-parse", "HEAD").strip() == pins["QA_SOURCE"], "checkout SHA differs")
        tree = run("git", "rev-parse", "HEAD^{tree}").strip()
        require(re.fullmatch(r"[a-f0-9]{40}", tree) is not None, "malformed checkout tree")
        import check_dispatch_provenance as shared
        import verify_receipts
        opener = urllib.request.build_opener(shared.NoRedirect())
        bearer = os.environ["GH_TOKEN"]
        run_receipt = shared.api_json(opener, f"/actions/runs/{pins['QA_RUN_ID']}/attempts/{pins['QA_RUN_ATTEMPT']}", bearer)
        archive_receipt = shared.api_json(opener, f"/actions/artifacts/{pins['QA_ARTIFACT_ID']}", bearer)
        workflow = shared.api_json(opener, f"/git/commits/{pins['QA_WORKFLOW_SHA']}", bearer)
        check_run(run_receipt, archive_receipt, workflow, pins)
        with tempfile.TemporaryDirectory(prefix="android-owned-pair-", dir=os.environ["RUNNER_TEMP"]) as folder:
            root = Path(folder)
            archive_file = root / "pinned.zip"
            shared.download(opener, pins["QA_ARTIFACT_ID"], bearer, archive_file, pins["QA_ARTIFACT_SHA256"])
            with ZipFile(archive_file) as archive:
                signer = verify_archive(archive, pins, tree)
                for name in ("debug.apk", "instrumentation.apk"):
                    with archive.open(name) as source, (root / name).open("xb") as target:
                        shutil.copyfileobj(source, target)
            verify_actual_apks(sdk, root, signer)
            avd = clone_clean_avds(root)
            host_ns = os.readlink("/proc/self/ns/net")
            for kind in ("split", "lockdown"):
                sandbox = root / (kind + "-home")
                sandbox.mkdir()
                subprocess.run(
                    ["timeout", "--signal=TERM", "--kill-after=20s", "20m", "sudo", "-n", "--", "unshare",
                     "--net", "--", "bash", str(HERE / "host_phone_namespace.sh"), "namespace",
                     host_ns, str(os.getuid()), str(os.getgid()), str(sdk), str(java), str(avd), str(workspace),
                     str(root), str(sandbox), kind, pins["QA_DEBUG_SHA256"]],
                    check=True, stdin=subprocess.DEVNULL,
                    env={"PATH": "/usr/sbin:/usr/bin:/bin", "LANG": "C", "HOME": str(sandbox)},
                )
            verify_receipts.parse_split(verify_receipts.read_log(root / "split.log"))
            verify_receipts.parse_lockdown(verify_receipts.read_log(root / "lockdown.log"))
            print(f"Exact owned QA source: {pins['QA_SOURCE']} (tree {tree})")
            print(f"Immutable debug and instrumentation: {pins['QA_DEBUG_SHA256']} {pins['QA_INSTRUMENTATION_SHA256']}")
            print(f"Staging artifact: {pins['QA_ARTIFACT_ID']} from {pins['QA_RUN_ID']}/{pins['QA_RUN_ATTEMPT']}")
            print(f"PASS exact API36 split UID assignment: {verify_receipts.SPLIT_CLASS}.{verify_receipts.SPLIT_METHOD}")
            print(verify_receipts.LOCKDOWN_PROOF)
            print(verify_receipts.LOCKDOWN_CLEANUP)
        return 0
    except Exception as error:
        # Never print the API body/headers, archive redirect or raw unowned emulator logs.
        print(f"NOT VERIFIED: isolated Android enforcement gate stopped ({type(error).__name__}).", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
