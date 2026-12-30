"""Release policies for primary Android APKs and historical optional editions."""
APP_ABIS = ("arm64-v8a", "armeabi-v7a", "x86_64", "x86")
PRIMARY_REQUIRED = frozenset({
    "libmmkv.so", "libgojni.so", "libhev-socks5-tunnel.so", "libhevsockstun.so", "libdicodefox.so", "libsingbox.so",
})
BUNDLED_519_ALL = PRIMARY_REQUIRED | {"libusque.so"}
BUNDLED_519_AETHER = frozenset({"libaether.so", "liblyrebird.so", "libpsiphon-tunnel-core.so"})
PRIMARY_OPTIONAL = frozenset({"libaether.so", "liblyrebird.so", "libpsiphon-tunnel-core.so"})
LEGACY_TRIAL_OPTIONAL = PRIMARY_OPTIONAL | {"libsingbox.so"}
OWNED_WARP_NATIVE = "libdicode_fox_owned_entry.so"


def is_optional_entry(name: str, *, primary: bool, version: str | None = None) -> bool:
    if version and version >= "5.1.9":
        return False
    parts = name.split("/")
    optional = PRIMARY_OPTIONAL if primary else LEGACY_TRIAL_OPTIONAL
    return (len(parts) == 3 and parts[0] == "lib" and parts[1] in APP_ABIS and
            parts[2] in optional) or name in {
        "assets/psiphon_servers.dat", "assets/psiphon_servers.list",
        "assets/psiphon_servers.sha256", "assets/psiphon_servers.txt",
    } or (name.startswith("assets/psiphon_servers.") and "/" not in name[7:])


STABLE_514 = "5.1.4"
STABLE_514_CODE = 55_100_400
STABLE_515 = "5.1.5"
STABLE_515_CODE = 55_100_500
STABLE_519 = "5.1.9"
STABLE_519_CODE = 55_100_900
STABLE_5191 = "5.1.91"
STABLE_5191_CODE = 55_109_100
STABLE_5192 = "5.1.92"
STABLE_5192_CODE = 55_109_200
STABLE_5193 = "5.1.93"
STABLE_5193_CODE = 55_109_300
STABLE_5194 = "5.1.94"
STABLE_5194_CODE = 55_109_400
STABLE_5195 = "5.1.95"
STABLE_5195_CODE = 55_109_500
STABLE_5196 = "5.1.96"
STABLE_5196_CODE = 55_109_600
STABLE_5197 = "5.1.97"
STABLE_5197_CODE = 55_109_700
STABLE_CODES = {
    STABLE_514: STABLE_514_CODE,
    STABLE_515: STABLE_515_CODE,
    STABLE_519: STABLE_519_CODE,
    STABLE_5191: STABLE_5191_CODE,
    STABLE_5192: STABLE_5192_CODE,
    STABLE_5193: STABLE_5193_CODE,
    STABLE_5194: STABLE_5194_CODE,
    STABLE_5195: STABLE_5195_CODE,
    STABLE_5196: STABLE_5196_CODE,
    STABLE_5197: STABLE_5197_CODE,
}


def stable_514_main_assets(version: str) -> frozenset[str]:
    return frozenset(f"DicodePing-{version}-{variant}.apk" for variant in (
        "universal", *APP_ABIS, "tv-universal", "tv-arm64-v8a", "tv-armeabi-v7a",
    ))


def validate_primary_target(version: str, code: int, primary: bool, *, complete_matrix: bool) -> None:
    if primary and version not in ("5.1.3", *STABLE_CODES):
        raise ValueError("Primary optimized APKs are supported only for 5.1.3, 5.1.4, 5.1.5, 5.1.9, 5.1.91, 5.1.92, 5.1.93, 5.1.94, 5.1.95, 5.1.96, and 5.1.97")
    if version in STABLE_CODES and (code != STABLE_CODES[version] or not primary or not complete_matrix):
        raise ValueError(f"{version} requires code {STABLE_CODES[version]} and all eight primary phone/TV APKs")


def validate_stable_514_payload(asset: str, badging: str, entries, version: str | None = None) -> None:
    # Main stable scope only. The Android 9 and owned Fox WARP packages need separate proofs.
    target = version or next((v for v in STABLE_CODES if asset.startswith(f"DicodePing-{v}-")), STABLE_515)
    if target not in STABLE_CODES:
        raise ValueError(f"Unsupported stable main APK version: {target}")
    code = STABLE_CODES[target]
    prefix = f"DicodePing-{target}-"
    application = "ir.dicode.ping.tv" if asset.startswith(prefix + "tv-") else "ir.dicode.ping.fdroid"
    lines = [line.strip() for line in badging.splitlines()]
    manifest = [line.split()[1:4] for line in lines if line.startswith("package:")]
    if (asset not in stable_514_main_assets(target) or manifest != [[
        f"name='{application}'", f"versionCode='{code}'", f"versionName='{target}'",
    ]] or any(" split='" in line for line in lines if line.startswith("package:"))):
        raise ValueError(f"{target} main APK has the wrong identity or is a split")
    # AAPT2 renamed sdkVersion to minSdkVersion. Accept either spelling,
    # but still require a single declaration of exact API 29.
    mins = [line.partition(":")[2] for line in lines if line.startswith(("sdkVersion:", "minSdkVersion:"))]
    targets = [line for line in lines if line.startswith("targetSdkVersion:")]
    if mins != ["'29'"] or targets != ["targetSdkVersion:'36'"]:
        raise ValueError(f"{target} main APK requires SDK 29 minimum and SDK 36 target")
    if any(n.rsplit("/", 1)[-1] == OWNED_WARP_NATIVE or
           n.startswith("assets/dicode/fox-owned-entry/") for n in entries):
        raise ValueError(f"Owned Fox WARP is not qualified for {target} main APKs")
