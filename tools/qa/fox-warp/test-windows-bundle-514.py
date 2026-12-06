"""Offline v6 bundle reader fixtures, not a Windows or installation test."""
import importlib.util
import pathlib
import struct
import unittest
import zlib

spec = importlib.util.spec_from_file_location(
    "windows_binding", pathlib.Path(__file__).with_name("windows-binding-514.py"))
proof = importlib.util.module_from_spec(spec)
spec.loader.exec_module(proof)
DLL = b"MZ" + b"test" * 100


def fixture(*, compressed=False, entries=(b"ServiceLib.dll",), invalid_range=False):
    packed = zlib.compress(DLL, wbits=-15) if compressed else DLL
    start = 2 + 8 + len(proof.MARKER)
    header = start + len(packed)
    host = b"MZ" + struct.pack("<Q", header) + proof.MARKER + packed
    manifest = struct.pack("<III", 6, 0, len(entries)) + b"\x0ctestbundleid" + bytes(40)
    for entry in entries:
        manifest += struct.pack("<QQQB", header if invalid_range else start, len(DLL),
                                len(packed) if compressed else 0, 1)
        manifest += bytes([len(entry)]) + entry
    return host + manifest


class BundleReaderTests(unittest.TestCase):
    def test_reads_raw_and_deflate(self):
        for compressed in False, True:
            self.assertEqual(DLL, proof.service_lib(fixture(compressed=compressed)))

    def test_rejects_missing_duplicate_wrong_case_and_nested_alias(self):
        for entries in ((b"other.dll",), (b"ServiceLib.dll", b"ServiceLib.dll"),
                        (b"servicelib.dll",), (b"other/ServiceLib.dll",)):
            with self.subTest(entries=entries), self.assertRaises(ValueError):
                proof.service_lib(fixture(entries=entries))

    def test_rejects_bad_range_truncation_and_duplicate_marker(self):
        for data in (fixture(invalid_range=True), fixture()[:-1], fixture() + proof.MARKER,
                     fixture()[2:]):
            with self.subTest(length=len(data)), self.assertRaises(ValueError):
                proof.service_lib(data)


if __name__ == "__main__":
    unittest.main()
