#!/usr/bin/env python3
"""Stage only byte-pinned, officially signed APKs for disposable Android upgrade testing."""
import argparse
import concurrent.futures
import hashlib
import json
import os
import pathlib
import re
import subprocess

ROOT = pathlib.Path(__file__).resolve().parents[1]
HEX = re.compile(r"[0-9a-f]{64}")
LEGACY_ANDROID9_EDITION = "android9-optimized-arm64-v8a"
LEGACY_ANDROID9_LABEL = "5.1.3-" + LEGACY_ANDROID9_EDITION
LABEL = re.compile(r"5\.[01]\.[0-9]-(arm64-v8a|optimized|full-universal|primary-universal|android9-optimized-arm64-v8a)")
VERS = re.compile(r"5\.[01]\.[0-9]")
APKS = {
    "arm64-v8a": "arm64-v8a",
    "optimized": "android-optimized-universal",
    "full-universal": "universal",
    "primary-universal": "universal",
    LEGACY_ANDROID9_EDITION: LEGACY_ANDROID9_EDITION,
}
CANDIDATE_CODES = {"5.1.3": 55100300, "5.1.4": 55100400, "5.1.5": 55100500}


def baseline_map(config, candidate="5.1.3"):
    if candidate not in CANDIDATE_CODES:
        raise ValueError("unapproved candidate version")
    if (config.get("repository") != "mcodersir/dicodePing" or
        config.get("package") != "ir.dicode.ping.fdroid" or
        not HEX.fullmatch(config.get("signer_sha256", ""))):
        raise ValueError("unapproved baseline application or signer")
    selection = {}
    for entry in config.get("baselines", []):
        label, version = entry["label"], entry["version"]
        match = LABEL.fullmatch(label)
        if not match or label in selection or not VERS.fullmatch(version) or not label.startswith(version + "-"):
            raise ValueError("invalid or duplicate upgrade fixture label")
        release_tag = entry.get("release_tag", f"v{version}")
        if (version == "5.1.3" and (candidate not in ("5.1.4", "5.1.5") or release_tag != "v5.1.3-rc.1"
                                       or match[1] not in ("arm64-v8a", "primary-universal", LEGACY_ANDROID9_EDITION))) or (
            version != "5.1.3" and (release_tag != f"v{version}" or match[1] in ("primary-universal", LEGACY_ANDROID9_EDITION))
        ):
            raise ValueError("unapproved release tag for the upgrade baseline")
        if (entry["asset"] != f"DicodePing-{version}-{APKS[match[1]]}.apk" or
            not HEX.fullmatch(entry["sha256"]) or not 1 <= entry["size"] <= 300_000_000):
            raise ValueError("unapproved baseline asset name, digest, or length")
        selection[label] = entry
    return selection



SIGNER_CERT = re.compile(
    r"(?:Signer #[1-9][0-9]* |V(?:1(?:\.0)?|2(?:\.0)?|3(?:\.[012])?) Signer(?: #[1-9][0-9]*)?: )"
    r"certificate SHA-256 digest: ([0-9a-fA-F]{64})"
)


def has_expected_signer(report, expected):
    counts = re.findall(r"^Number of signers: ([0-9]+)$", report, re.M)
    if counts != ["1"] or not HEX.fullmatch(expected):
        return False
    digests = []
    for line in report.splitlines():
        # Public-key digests are not certificate digests. Unknown certificate
        # output is rejected rather than ignored to avoid accepting contenders.
        if "certificate SHA-256 digest:" not in line:
            continue
        cert = SIGNER_CERT.fullmatch(line)
        if not cert:
            return False
        digests.append(cert[1].lower())
    return bool(digests) and set(digests) == {expected}

def fetch_verified(entry, config, out, tools, candidate_code=55100300):
    version, asset = entry["version"], entry["asset"]
    release_tag = entry.get("release_tag", f"v{version}")
    download = f"https://github.com/mcodersir/dicodePing/releases/download/{release_tag}/{asset}"
    path = out / (entry["label"] + ".apk")
    partial = path.with_suffix(".apk.partial")
    try:
        if path.exists():
            raise ValueError(f"{path.name}: refuse to replace an already staged baseline")
        subprocess.run(["curl", "--fail", "--location", "--proto", "=https", "--proto-redir", "=https",
                        "--retry", "3", "--max-filesize", str(entry["size"]), "--output", str(partial), download],
                       check=True, timeout=360)
        with partial.open("rb") as stream:
            digest = hashlib.file_digest(stream, "sha256").hexdigest()
        if partial.stat().st_size != entry["size"] or digest != entry["sha256"]:
            raise ValueError(f"{asset}: differs from signed-release baseline metadata")
        legacy_android9 = entry["label"] == LEGACY_ANDROID9_LABEL
        signer_command = [str(tools / "apksigner"), "verify", "--verbose", "--print-certs"]
        if legacy_android9:
            signer_command.extend(("--min-sdk-version", "28"))
        cert = subprocess.run([*signer_command, str(partial)], check=True,
                              capture_output=True, text=True, timeout=90).stdout
        if not has_expected_signer(cert, config["signer_sha256"]):
            raise ValueError(f"{asset}: baseline certificate does not match the candidate upgrade signer")
        badging = subprocess.run([str(tools / "aapt2"), "dump", "badging", str(partial)],
                                 check=True, capture_output=True, text=True, timeout=60).stdout
        version_code = re.search(r"^package: name='ir\.dicode\.ping\.fdroid' versionCode='([0-9]+)' versionName='([^']+)'",
                                 badging, re.M)
        if (not version_code or version_code[2] != version or not 1 <= int(version_code[1]) < candidate_code
            or (version == "5.1.3" and int(version_code[1]) != 55100300)):
            raise ValueError(f"{asset}: baseline application ID or version is incompatible")
        if legacy_android9:
            lines = [line.strip() for line in badging.splitlines()]
            sdk = [line.partition(":")[2] for line in lines if line.startswith(("sdkVersion:", "minSdkVersion:"))]
            abi = [line.partition(":")[2].strip() for line in lines if line.startswith("native-code:")]
            package = [line for line in lines if line.startswith("package:")]
            if (sdk != ["'28'"] or abi != ["'arm64-v8a'"] or len(package) != 1
                or re.search(r"\bsplit\s*=", package[0]) or "application-debuggable" in lines):
                raise ValueError(f"{asset}: Android 9 baseline must be a non-debuggable standalone API 28/ARM64 APK")
        partial.rename(path)
        print(f"PASS pinned official upgrade baseline {asset} (versionCode {version_code[1]})", flush=True)
    finally:
        partial.unlink(missing_ok=True)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--out", type=pathlib.Path, default=pathlib.Path("install-check"))
    parser.add_argument("--candidate-version", choices=tuple(CANDIDATE_CODES), default="5.1.3")
    parser.add_argument("labels", nargs="*")
    args = parser.parse_args()
    config = json.loads((ROOT / f"scripts/android-upgrade-baselines-{args.candidate_version}.json").read_text())
    known = baseline_map(config, args.candidate_version)
    # The API 28/ARM64 baseline belongs to a dedicated upgrade lane only.
    labels = args.labels or [label for label in known if label != LEGACY_ANDROID9_LABEL]
    if len(labels) != len(set(labels)) or not set(labels) <= known.keys():
        parser.error("select an exact approved upgrade baseline")
    args.out.mkdir(parents=True, exist_ok=True)
    tools = pathlib.Path(os.environ["ANDROID_HOME"]) / "build-tools" / "37.0.0"
    with concurrent.futures.ThreadPoolExecutor(max_workers=2) as pool:
        list(pool.map(lambda label: fetch_verified(known[label], config, args.out, tools, CANDIDATE_CODES[args.candidate_version]), labels))


if __name__ == "__main__":
    main()
