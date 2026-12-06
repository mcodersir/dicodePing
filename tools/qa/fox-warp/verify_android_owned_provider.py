"""Static compatibility contract for the dormant ARM64 Android provider."""
import argparse
import hashlib
import pathlib
import re
import struct
import subprocess

from verify_elf_alignment import verify_elf

API = 28
PT_DYNAMIC, PT_INTERP, PT_NOTE = 2, 3, 4
DF_1_PIE = 0x08000000
DT_FLAGS_1, DT_TEXTREL = 0x6FFF_FFFB, 22
ALLOWED_NEEDED = {"libc.so", "libdl.so", "liblog.so", "libm.so", "libandroid.so", "libz.so"}


def round4(n):
    return (n + 3) & ~3


def platform_note(data):
    apis = set()
    offset = 0
    while offset < len(data):
        if len(data) - offset < 12:
            if any(data[offset:]):
                raise ValueError("truncated PT_NOTE")
            break
        namesz, descsz, kind = struct.unpack_from("<III", data, offset)
        start = offset + 12
        descriptor = start + round4(namesz)
        end = descriptor + round4(descsz)
        if end > len(data):
            raise ValueError("truncated note descriptor")
        if kind == 1 and data[start:start + namesz] == b"Android\0" and descsz >= 4:
            apis.add(struct.unpack_from("<I", data, descriptor)[0])
        offset = end
    return apis


def check_elf(data):
    if len(data) < 64 or data[:6] != b"\x7fELF\x02\x01":
        raise ValueError("expected a 64-bit little-endian ELF")
    if struct.unpack_from("<HH", data, 16) != (3, 183):
        raise ValueError("expected ET_DYN/AArch64")
    offset = struct.unpack_from("<Q", data, 32)[0]
    entry_size, count = struct.unpack_from("<HH", data, 54)
    if entry_size != 56 or not count or offset + count * entry_size > len(data):
        raise ValueError("invalid ELF64 program headers")
    verify_elf(data, "arm64-v8a", "Fox-owned provider")
    interp = []
    apis = set()
    flags = []
    for i in range(count):
        kind, _, start, _, _, size, _, _ = struct.unpack_from("<IIQQQQQQ", data, offset + i * entry_size)
        if start + size > len(data):
            raise ValueError("truncated ELF segment")
        segment = data[start:start + size]
        if kind == PT_INTERP:
            interp.append(segment)
        elif kind == PT_NOTE:
            apis.update(platform_note(segment))
        elif kind == PT_DYNAMIC:
            if len(segment) % 16:
                raise ValueError("invalid ELF64 dynamic section")
            for tag, value in struct.iter_unpack("<QQ", segment):
                if tag == 0:
                    break
                if tag == DT_TEXTREL:
                    raise ValueError("Android provider has text relocations")
                if tag == DT_FLAGS_1:
                    flags.append(value)
    if interp != [b"/system/bin/linker64\0"]:
        raise ValueError("not a dynamic Android ARM64 executable")
    if apis != {API}:
        raise ValueError(f"expected only Android API {API} note, got {sorted(apis)}")
    if len(flags) != 1 or not flags[0] & DF_1_PIE:
        raise ValueError("PIE is not explicitly declared")


def readelf(exe, flag, path):
    return subprocess.check_output([exe, "-W", flag, str(path)], text=True, timeout=30)


def needed_libraries(dynamic):
    libraries = set(re.findall(r"\(NEEDED\).*?\[([^\]]+)\]", dynamic))
    if re.search(r"\((?:RPATH|RUNPATH)\)", dynamic):
        raise ValueError("external library search path in provider")
    if "libc++_shared.so" in libraries:
        raise ValueError("provider requires a separately packaged libc++_shared.so")
    if not libraries or not libraries <= ALLOWED_NEEDED:
        raise ValueError(f"unexpected Android libraries: {sorted(libraries - ALLOWED_NEEDED)}")
    return libraries


def dyn_symbols(table, *, imports):
    result = set()
    for line in table.splitlines():
        # llvm-readelf -W --dyn-syms: N: Value Size Type Bind Vis Ndx Name
        fields = line.split()
        if len(fields) < 8 or not re.fullmatch(r"\d+:", fields[0]):
            continue
        bind, index, label = fields[4], fields[6], fields[7]
        if imports and (index != "UND" or bind not in ("GLOBAL", "UNIQUE")):
            continue
        if not imports and (index == "UND" or bind not in ("GLOBAL", "WEAK", "UNIQUE")):
            continue
        name, _, version = label.partition("@")
        result.add((name, version.lstrip("@")))
    return result


def require_symbols(imports, exports):
    names = {name for name, _ in exports}
    missing = {name + ("@" + version if version else "") for name, version in imports
               if (version and (name, version) not in exports) or (not version and name not in names)}
    if missing:
        raise ValueError("symbols unavailable in Android API 28 stubs: " + ", ".join(sorted(missing)))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("provider", type=pathlib.Path)
    parser.add_argument("llvm_root", type=pathlib.Path)
    args = parser.parse_args()
    data = args.provider.read_bytes()
    check_elf(data)
    executable = str(args.llvm_root / "bin" / "llvm-readelf")
    imports = dyn_symbols(readelf(executable, "--dyn-syms", args.provider), imports=True)
    if not imports:
        raise ValueError("native provider did not expose a dynamic import table")
    dependencies = needed_libraries(readelf(executable, "--dynamic", args.provider))
    exports = set()
    for library in dependencies:
        stub = args.llvm_root / "sysroot" / "usr" / "lib" / "aarch64-linux-android" / str(API) / library
        exports.update(dyn_symbols(readelf(executable, "--dyn-syms", stub), imports=False))
    require_symbols(imports, exports)
    print(f"PASS ARM64 Android {API} PIE: 16 KB LOAD alignment, {len(imports)} strong imports validated")
    print("Provider SHA-256:", hashlib.sha256(data).hexdigest())


if __name__ == "__main__":
    main()
