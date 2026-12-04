"""The 5.1.3 primary Android APK keeps engines needed by normal profiles."""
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
