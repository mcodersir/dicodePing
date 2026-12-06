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

REPO = "mcodersir/dicodePing"
PRODUCER_BRANCH = "qa/android-owned-apks-514"
PRODUCER_PATH = ".github/workflows/android-owned-test-apks-514.yml"
PURPOSE = "android-owned-enforcement-debug-pair-514"
TEST_RUNNER = "androidx.test.runner.AndroidJUnitRunner"
APP = "ir.dicode.ping.fdroid"
TEST = APP + ".test"
SOURCE_REF = "refs/heads/codex/dev-5.1.4"
PRODUCER_REF = "refs/heads/" + PRODUCER_BRANCH
STAGED = Path("owned-test-apks-514/artifact")
SDK_IMAGE = Path("system-images/android-36/google_apis/x86_64")
HERE = Path(__file__).resolve().parent
DATA = ("debug.apk", "instrumentation.apk", "native-inputs.sha256")
MAX_PAIR_BYTES = 512 << 20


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
            env.get("GITHUB_REPOSITORY") == REPO and env.get("GITHUB_REF") == PRODUCER_REF and
            env.get("GITHUB_WORKFLOW_REF") == f"{REPO}/{PRODUCER_PATH}@{PRODUCER_REF}" and
            env.get("GITHUB_EVENT_NAME") == "push",
            "only the exact same-job GitHub-hosted staging producer is allowed")
    pins = {}
    for key in ("QA_SOURCE", "QA_WORKFLOW_SHA"):
        value = env.get(key, "")
        require(re.fullmatch(r"[a-f0-9]{40}", value) is not None, "malformed exact commit pin")
        pins[key] = value
    require(env.get("GITHUB_SHA") == pins["QA_WORKFLOW_SHA"] and
            env.get("GITHUB_WORKFLOW_SHA") == pins["QA_WORKFLOW_SHA"] and
            pins["QA_WORKFLOW_SHA"] != pins["QA_SOURCE"],
            "workflow/source pins do not match this producing job")
    for key in ("GITHUB_RUN_ID", "GITHUB_RUN_ATTEMPT"):
        value = env.get(key, "")
        require(re.fullmatch(r"[1-9][0-9]{0,18}", value) is not None, "malformed producing run identity")
        pins[key] = int(value)
    for key in ("QA_DEBUG_SHA256", "QA_INSTRUMENTATION_SHA256", "QA_NATIVE_SHA256", "QA_PROVENANCE_SHA256"):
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


def check_lineage(parents, pins):
    require(parents.split() == [pins["QA_WORKFLOW_SHA"], pins["QA_SOURCE"]],
            "producer workflow commit must be a direct child of the reviewed source")


def owned(stage):
    info = stage.lstat()
    require(stat.S_ISDIR(info.st_mode) and info.st_uid == os.getuid() and not info.st_mode & 0o022,
            "stage directory must be a real current-runner-owned directory")


def file_identity(info):
    return info.st_dev, info.st_ino, info.st_mode, info.st_uid, info.st_nlink, info.st_size, info.st_ctime_ns, info.st_mtime_ns


def copy_regular(source, destination, expected, limit):
    def trusted(info):
        return (stat.S_ISREG(info.st_mode) and info.st_uid == os.getuid() and not info.st_mode & 0o022 and
                info.st_nlink == 1 and 0 < info.st_size <= limit)
    before = source.lstat()
    require(trusted(before), "staged input must be a bounded regular file owned by this runner")
    digest = hashlib.sha256()
    size = 0
    # Open a stable regular-file snapshot. Never follow symlinks or allow FIFO input.
    fd = os.open(source, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK)
    with os.fdopen(fd, "rb") as stream, destination.open("xb") as target:
        opened = os.fstat(stream.fileno())
        require(trusted(opened) and file_identity(opened) == file_identity(before), "staged input changed before read")
        while chunk := stream.read(1 << 20):
            size += len(chunk)
            require(size <= limit, "staged file exceeded bound")
            digest.update(chunk)
            target.write(chunk)
        require(file_identity(os.fstat(stream.fileno())) == file_identity(opened) and size == opened.st_size,
                "staged input changed during read")
    require(digest.hexdigest() == expected, "independent staged digest differs")
    return {"size": size, "sha256": digest.hexdigest()}


def load_manifest(data):
    def unique(items):
        decoded = {}
        for key, value in items:
            require(key not in decoded, "duplicate provenance key")
            decoded[key] = value
        return decoded
    report = json.loads(data, object_pairs_hook=unique)
    require(type(report) is dict, "malformed provenance record")
    return report


def check_manifest(report, pins, tree, entries):
    expected = {"schema": 1, "purpose": PURPOSE, "source_sha": pins["QA_SOURCE"], "source_tree": tree,
                "source_ref": SOURCE_REF, "workflow_sha": pins["QA_WORKFLOW_SHA"], "workflow_ref": PRODUCER_REF,
                "workflow_path": PRODUCER_PATH, "event": "push", "repository": REPO, "run_id": pins["GITHUB_RUN_ID"],
                "run_attempt": pins["GITHUB_RUN_ATTEMPT"], "abi": "x86_64", "app_id": APP,
                "instrumentation_id": TEST, "runner": TEST_RUNNER,
                "signer_sha256": report.get("signer_sha256"), "artifacts": entries}
    require(type(report.get("schema")) is int and type(report.get("run_id")) is int and
            type(report.get("run_attempt")) is int and report == expected and
            type(report.get("signer_sha256")) is str and
            re.fullmatch(r"[a-f0-9]{64}", report["signer_sha256"]) is not None,
            "same-job producer manifest differs from the verified pins")
    return report["signer_sha256"]


def stage_pair(runner_temp, destination, pins, tree):
    stage = runner_temp / STAGED
    for directory in (runner_temp, stage.parent, stage):
        owned(directory)
    require({path.name for path in stage.iterdir()} == {*DATA, "provenance.json"},
            "expected exactly four same-job staged files")
    limits = {"debug.apk": MAX_PAIR_BYTES, "instrumentation.apk": MAX_PAIR_BYTES,
              "native-inputs.sha256": 128 << 10, "provenance.json": 16 << 10}
    names = {"debug.apk": "QA_DEBUG_SHA256", "instrumentation.apk": "QA_INSTRUMENTATION_SHA256",
             "native-inputs.sha256": "QA_NATIVE_SHA256", "provenance.json": "QA_PROVENANCE_SHA256"}
    meta = {
        file: copy_regular(stage / file, destination / file, pins[key], limits[file])
        for file, key in names.items()
    }
    require(sum(entry["size"] for entry in meta.values()) <= MAX_PAIR_BYTES, "staged pair exceeded bound")
    report = load_manifest((destination / "provenance.json").read_bytes())
    return check_manifest(report, pins, tree, {file: meta[file] for file in DATA})


def run(*command):
    return subprocess.check_output(list(map(str, command)), stderr=subprocess.STDOUT, text=True, timeout=30)


def verify_instrumentation_xmltree(xmltree):
    """Check one direct manifest instrumentation node; badging omits this node."""
    elements = []
    matches = []
    for line in xmltree.splitlines():
        element = re.fullmatch(r"( *)E: ([^ ]+)(?: \(line=[0-9]+\))?", line)
        if element:
            indent = len(element[1])
            while elements and elements[-1][0] >= indent:
                elements.pop()
            node = (indent, element[2], [])
            if [entry[1] for entry in elements] == ["manifest"] and element[2] == "instrumentation":
                matches.append(node[2])
            elements.append(node)
            continue
        if elements and (attr := re.fullmatch(r"( *)A: (.*)", line)) and len(attr[1]) > elements[-1][0]:
            elements[-1][2].append(attr[2])
    require(len(matches) == 1, "test APK must have one direct manifest instrumentation node")
    for name, resource, expected in (("name", "01010003", TEST_RUNNER),
                                      ("targetPackage", "01010021", APP)):
        prefix = rf"(?:http://schemas\.android\.com/apk/res/android:|android:){name}\(0x{resource}\)="
        candidates = [entry for entry in matches[0] if re.match(prefix, entry)]
        value = re.escape(expected)
        require(len(candidates) == 1 and
                re.fullmatch(prefix + rf'"{value}"(?: \(Raw: "{value}"\))?', candidates[0]),
                "test APK has a different target or Android instrumentation runner")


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
            verify_instrumentation_xmltree(run(tools / "aapt2", "dump", "xmltree", apk,
                                               "--file", "AndroidManifest.xml"))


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
        require(HERE == workspace / "tools/qa/android-owned-enforcement", "unexpected runner source location")
        subprocess.run(["git", "diff", "--quiet", "HEAD", "--"], check=True, timeout=30)
        check_lineage(run("git", "rev-list", "--parents", "--max-count=1", pins["QA_WORKFLOW_SHA"]), pins)
        import verify_receipts
        runner_temp = Path(os.environ["RUNNER_TEMP"]).resolve(strict=True)
        with tempfile.TemporaryDirectory(prefix="android-owned-pair-", dir=runner_temp) as folder:
            root = Path(folder)
            signer = stage_pair(runner_temp, root, pins, tree)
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
            print(f"Local staging provenance: {pins['QA_WORKFLOW_SHA']} run {pins['GITHUB_RUN_ID']}/{pins['GITHUB_RUN_ATTEMPT']}")
            print(f"PASS exact API36 split UID assignment: {verify_receipts.SPLIT_CLASS}.{verify_receipts.SPLIT_METHOD}")
            print(verify_receipts.LOCKDOWN_PROOF)
            print(verify_receipts.LOCKDOWN_CLEANUP)
        return 0
    except Exception as error:
        # Never print raw emulator logs or private build contents.
        print(f"NOT VERIFIED: isolated Android enforcement gate stopped ({type(error).__name__}).", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
