"""Offline process smoke for the built CLI; no private data or remote endpoints."""
import json
from pathlib import Path
import subprocess
import sys
import tempfile


def main():
    binary = Path(sys.argv[1]).resolve(strict=True)
    with tempfile.TemporaryDirectory(prefix="dicode-cli-fixture-") as directory:
        root = Path(directory)
        data = root / "data"
        other = root / "other"
        fixture = root / "profiles.txt"
        fixture.write_text(
            "vless://11111111-2222-4333-8444-555555555555@127.0.0.1:12345"
            "?type=tcp&encryption=none&security=none#CLI-fixture\n",
            encoding="utf-8",
        )

        def invoke(*args, state=data):
            run = subprocess.run(
                ["dotnet", str(binary), *args, "--lang", "en", "--data", str(state)],
                cwd=root, capture_output=True, text=True, timeout=30, check=False,
            )
            if run.returncode:
                raise RuntimeError(f"{args[0]} failed: {run.stderr}")
            return run.stdout.strip()

        version = invoke("--version")
        if not version.startswith("5.1.3"):
            raise AssertionError(f"Incorrect development version: {version}")
        if f"DicodePing CLI {version}" not in invoke("--help"):
            raise AssertionError("Help and --version disagree")
        if json.loads(invoke("profiles")) != []:
            raise AssertionError("Fixture data directory was not empty")
        invoke("import", str(fixture))
        profiles = json.loads(invoke("profiles"))
        if len(profiles) != 1 or profiles[0]["name"] != "CLI-fixture" or not profiles[0]["id"]:
            raise AssertionError("Imported profile was not persisted across processes")
        if json.loads(invoke("profiles", state=other)) != []:
            raise AssertionError("Separate CLI data directories are not isolated")
        print("PASS built CLI help, version, import, independent restart and data isolation")


if __name__ == "__main__":
    main()
