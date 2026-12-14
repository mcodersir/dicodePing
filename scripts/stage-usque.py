#!/usr/bin/env python3
"""Stage checksum-verified Diniboy1123/usque WARP MASQUE binaries for Desktop & Android."""
import argparse
import hashlib
import json
import os
import pathlib
import platform
import shutil
import subprocess
import tempfile
import urllib.request
import zipfile
from verify_elf_alignment import verify_elf

ROOT = pathlib.Path(__file__).resolve().parents[1]
PINS_PATH = ROOT / os.environ.get("DICODE_RUNTIME_PINS", "scripts/runtime-pins-5.1.9.json")


def stage_desktop(usque_pins: dict, rid: str, output: pathlib.Path) -> None:
    asset = usque_pins["assets"][rid]
    with tempfile.TemporaryDirectory() as directory:
        work = pathlib.Path(directory)
        archive = work / asset["name"]
        urllib.request.urlretrieve(asset["url"], archive)
        if hashlib.sha256(archive.read_bytes()).hexdigest() != asset["sha256"]:
            raise RuntimeError(f"usque checksum mismatch: {asset['name']}")
        extracted = work / "unpacked"
        with zipfile.ZipFile(archive) as bundle:
            bundle.extractall(extracted)
        exe_name = "usque.exe" if rid.startswith("win-") else "usque"
        source = next(extracted.rglob(exe_name), None)
        if source is None:
            raise RuntimeError(f"usque binary missing in {asset['name']}")
        output.mkdir(parents=True, exist_ok=True)
        target = output / exe_name
        shutil.copy2(source, target)
        target.chmod(0o755)
        (output / "runtime-versions.json").write_text(
            json.dumps(
                {
                    "version": usque_pins["version"],
                    "source_commit": usque_pins["source_commit"],
                    "asset_sha256": asset["sha256"],
                    "sha256": hashlib.sha256(target.read_bytes()).hexdigest(),
                },
                indent=2,
            )
            + "\n",
            encoding="utf-8",
        )
        print("Verified and staged usque:", rid, target)


def stage_android(usque_pins: dict, output: pathlib.Path, android_api: int, abis_filter: set[str] | None = None) -> None:
    source = ROOT / "native-upstream-usque"
    if not source.exists():
        subprocess.run(["git", "init", "-q", str(source)], check=True)
    subprocess.run(
        ["git", "-C", str(source), "fetch", "--depth", "1", "https://github.com/Diniboy1123/usque.git", usque_pins["source_commit"]],
        check=True,
    )
    subprocess.run(["git", "-C", str(source), "checkout", "--detach", "FETCH_HEAD"], check=True)
    if subprocess.check_output(["git", "-C", str(source), "rev-parse", "HEAD"], text=True).strip() != usque_pins["source_commit"]:
        raise RuntimeError("usque source commit mismatch")
    ndk = pathlib.Path(os.environ.get("NDK_HOME") or pathlib.Path(os.environ["ANDROID_HOME"]) / "ndk/29.0.14206865")
    host = "darwin-x86_64" if platform.system() == "Darwin" else "linux-x86_64"
    abis = [
        ("arm64-v8a", "arm64", "aarch64-linux-android"),
        ("armeabi-v7a", "arm", "armv7a-linux-androideabi"),
        ("x86_64", "amd64", "x86_64-linux-android"),
        ("x86", "386", "i686-linux-android"),
    ]
    for rid, arch, triple in abis:
        if abis_filter and rid not in abis_filter:
            continue
        target = (output / rid / "libusque.so").resolve()
        target.parent.mkdir(parents=True, exist_ok=True)
        env = os.environ.copy()
        env.update(
            GOOS="android",
            GOARCH=arch,
            CGO_ENABLED="1",
            GOARM="7",
            GOTOOLCHAIN=usque_pins.get("go", "go1.27.5"),
            CC=str(ndk / "toolchains/llvm/prebuilt" / host / "bin" / f"{triple}{android_api}-clang"),
        )
        subprocess.run(
            [
                "go",
                "build",
                "-mod=readonly",
                "-trimpath",
                "-buildmode=pie",
                f"-ldflags=-s -w -buildid= -extldflags=-Wl,-z,max-page-size=16384",
                "-o",
                str(target),
                ".",
            ],
            cwd=source,
            env=env,
            check=True,
        )
        verify_elf(target.read_bytes(), rid, str(target))
        target.chmod(0o755)
        print("Built 16 KB Android usque:", rid)


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--rid", choices=["win-x64", "win-x86", "linux-x64", "osx-x64", "osx-arm64"])
    parser.add_argument("--android", action="store_true")
    parser.add_argument("--android-api", type=int, default=29)
    parser.add_argument("--abis", nargs="+", choices=["arm64-v8a", "armeabi-v7a", "x86_64", "x86"])
    parser.add_argument("--output", type=pathlib.Path, required=True)
    args = parser.parse_args()
    if not args.android and not args.rid:
        parser.error("--rid or --android is required")
    pins = json.loads(PINS_PATH.read_text(encoding="utf-8"))["usque"]
    if args.android:
        stage_android(pins, args.output, args.android_api, set(args.abis) if args.abis else None)
    else:
        stage_desktop(pins, args.rid, args.output)


if __name__ == "__main__":
    main()
