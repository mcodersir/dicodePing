import struct
import unittest

from verify_android_owned_provider import (
    check_elf, dyn_symbols, needed_libraries, require_symbols,
)


def fake_elf(*, api=28, page=16384, machine=183, pie=0x08000000, loader=b"/system/bin/linker64\0"):
    elf = bytearray(512)
    elf[:6] = b"\x7fELF\x02\x01"
    struct.pack_into("<HH", elf, 16, 3, machine)
    struct.pack_into("<Q", elf, 32, 64)
    struct.pack_into("<HH", elf, 54, 56, 4)
    for i, (kind, addr, size, align) in enumerate(((1, 0, len(elf), page),
            (3, 300, len(loader), 1), (4, 336, 24, 4), (2, 376, 32, 8))):
        struct.pack_into("<IIQQQQQQ", elf, 64+i*56, kind, 5, addr, addr, addr, size, size, align)
    elf[300:300+len(loader)] = loader
    struct.pack_into("<III8sI", elf, 336, 8, 4, 1, b"Android\0", api)
    struct.pack_into("<QQQQ", elf, 376, 0x6FFF_FFFB, pie, 0, 0)
    return bytes(elf)


class ProviderProofTest(unittest.TestCase):
    def test_strict_elf_requirements(self):
        check_elf(fake_elf())
        for wrong in ({"api": 29}, {"page": 4096}, {"machine": 62}, {"pie": 0},
                      {"loader": b'/lib/ld-linux.so\0'}):
            with self.subTest(wrong=wrong), self.assertRaises(ValueError):
                check_elf(fake_elf(**wrong))

    def test_import_versions_and_allowed_sonames(self):
        imports = dyn_symbols("1: 0 0 FUNC GLOBAL DEFAULT UND recvmsg@LIBC (2)\n"
                              "2: 0 0 FUNC WEAK DEFAULT UND weak_later@LIBC_Q (4)", imports=True)
        self.assertEqual(imports, {("recvmsg", "LIBC")})
        exports = dyn_symbols("2: 140 16 FUNC GLOBAL DEFAULT 10 recvmsg@@LIBC", imports=False)
        require_symbols(imports, exports)
        with self.assertRaises(ValueError):
            require_symbols({("recvmsg", "LIBC_Q")}, exports)
        self.assertEqual(needed_libraries("0x1 (NEEDED) Shared library: [libc.so]"), {"libc.so"})
        for dynamic in ("0x1 (NEEDED) Shared library: [libc++_shared.so]",
                        "0x1 (NEEDED) Shared library: [libc.so]\n0x1 (RUNPATH) [/mnt]"):
            with self.assertRaises(ValueError):
                needed_libraries(dynamic)


if __name__ == "__main__":
    unittest.main()
