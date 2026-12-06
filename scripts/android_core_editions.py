"""Release policies for primary Android APKs and historical optional editions."""
APP_ABIS = ("arm64-v8a", "armeabi-v7a", "x86_64", "x86")
PRIMARY_REQUIRED = frozenset({
    "libmmkv.so", "libgojni.so", "libhev-socks5-tunnel.so", "libhevsockstun.so", "libdicodefox.so", "libsingbox.so",
})
PRIMARY_OPTIONAL = frozenset({"libaether.so", "liblyrebird.so", "libpsiphon-tunnel-core.so"})
LEGACY_TRIAL_OPTIONAL = PRIMARY_OPTIONAL | {"libsingbox.so"}
OWNED_WARP_NATIVE = "libdicode_fox_owned_entry.so"


def is_optional_entry(name: str, *, primary: bool) -> bool:
    parts = name.split("/")
    optional = PRIMARY_OPTIONAL if primary else LEGACY_TRIAL_OPTIONAL
    return (len(parts) == 3 and parts[0] == "lib" and parts[1] in APP_ABIS and
            parts[2] in optional) or name in {
        "assets/psiphon_servers.dat", "assets/psiphon_servers.list",
        "assets/psiphon_servers.sha256", "assets/psiphon_servers.txt",
    } or (name.startswith("assets/psiphon_servers.") and "/" not in name[7:])


STABLE_514 = "5.1.4"
STABLE_514_CODE = 55_100_400


def stable_514_main_assets(version: str) -> frozenset[str]:
    return frozenset(f"DicodePing-{version}-{variant}.apk" for variant in (
        "universal", *APP_ABIS, "tv-universal", "tv-arm64-v8a", "tv-armeabi-v7a",
    ))


def validate_primary_target(version: str, code: int, primary: bool, *, complete_matrix: bool) -> None:
    if primary and version not in ("5.1.3", STABLE_514):
        raise ValueError("Primary optimized APKs are supported only for 5.1.3 and 5.1.4")
    if version == STABLE_514 and (code != STABLE_514_CODE or not primary or not complete_matrix):
        raise ValueError("5.1.4 requires code 55100400 and all eight primary phone/TV APKs")


def validate_stable_514_payload(asset: str, badging: str, entries) -> None:
    # Main stable scope only. The Android 9 and owned Fox WARP packages need separate proofs.
    prefix = f"DicodePing-{STABLE_514}-"
    application = "ir.dicode.ping.tv" if asset.startswith(prefix + "tv-") else "ir.dicode.ping.fdroid"
    lines = [line.strip() for line in badging.splitlines()]
    manifest = [line.split()[1:4] for line in lines if line.startswith("package:")]
    if (asset not in stable_514_main_assets(STABLE_514) or manifest != [[
        f"name='{application}'", f"versionCode='{STABLE_514_CODE}'", f"versionName='{STABLE_514}'",
    ]] or any(" split='" in line for line in lines if line.startswith("package:"))):
        raise ValueError("5.1.4 main APK has the wrong identity or is a split")
    # AAPT2 renamed sdkVersion to minSdkVersion. Accept either spelling,
    # but still require a single declaration of exact API 29.
    mins = [line.partition(":")[2] for line in lines if line.startswith(("sdkVersion:", "minSdkVersion:"))]
    targets = [line for line in lines if line.startswith("targetSdkVersion:")]
    if mins != ["'29'"] or targets != ["targetSdkVersion:'36'"]:
        raise ValueError("5.1.4 main APK requires SDK 29 minimum and SDK 36 target")
    if any(n.rsplit("/", 1)[-1] == OWNED_WARP_NATIVE or
           n.startswith("assets/dicode/fox-owned-entry/") for n in entries):
        raise ValueError("Owned Fox WARP is not qualified for 5.1.4 main APKs")
