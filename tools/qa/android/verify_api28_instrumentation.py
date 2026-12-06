"""Verify the exact fixture cases from a fresh AndroidJUnitRunner raw receipt."""
from pathlib import Path
import re
import sys

CLASS = "com.v2ray.ang.core.FoxNativeTest"
TESTS = (
    "api28ConnectionOwnerLookupReturnsUnknownWithoutPlatformCall",
    "nativeXrayBridgeMovesAnHttpRequestThroughTheSocksEndpoint",
    "normalVlessVpnStartsPassesTrafficAndSurvivesASecondSession",
)


def verify(lines):
    state = {}
    seen = {}
    end_codes = []
    for line in lines:
        if line.startswith("INSTRUMENTATION_STATUS: "):
            key, _, value = line.removeprefix("INSTRUMENTATION_STATUS: ").partition("=")
            if key in {"class", "test"}:
                if key in state:
                    raise ValueError("Duplicate fixture identity field.")
                state[key] = value
        elif match := re.fullmatch(r"INSTRUMENTATION_STATUS_CODE: (-?[0-9]+)", line):
            code = int(match[1])
            name = state.get("test")
            if end_codes or state.get("class") != CLASS or name not in TESTS:
                raise ValueError("Unexpected Android 9 fixture identity.")
            expected = 0 if code == 1 else 1
            if code not in {0, 1} or seen.get(name, 0) != expected:
                raise ValueError(f"Android 9 fixture failed or repeated: {name}")
            seen[name] = expected + 1
            state.clear()
        elif match := re.fullmatch(r"INSTRUMENTATION_CODE: (-?[0-9]+)", line):
            end_codes.append(int(match[1]))
        elif line.startswith(("INSTRUMENTATION_FAILED:", "INSTRUMENTATION_ABORTED:", "INSTRUMENTATION_RESULT: shortMsg=")):
            raise ValueError("Android 9 instrumentation aborted.")
    if state or end_codes != [-1] or seen != {name: 2 for name in TESTS}:
        raise ValueError("Android 9 instrumentation is missing exact fresh passing receipts.")


if __name__ == "__main__":
    if sys.argv[1:] == ["--cases"]:
        print(",".join(f"{CLASS}#{name}" for name in TESTS))
        sys.exit(0)
    if len(sys.argv) != 2:
        sys.exit("Expected the raw instrumentation receipt.")
    path = Path(sys.argv[1])
    if not 0 < path.stat().st_size <= 1024 * 1024:
        sys.exit("Android 9 instrumentation receipt is empty or oversized.")
    try:
        verify(path.read_text(encoding="utf-8").splitlines())
    except (ValueError, UnicodeError) as error:
        sys.exit(str(error))
    for name in TESTS:
        print(f"PASS Android 9: {name}")
