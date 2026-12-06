
import io
import struct
import unittest
import zipfile

from verify_installer_probe_absent import check_badging, check_descriptors, class_count, dex_members

class EvidenceTests(unittest.TestCase):
    def test_badging(self):
        clean = "package: name='ir.dicode.ping.fdroid' versionName='5.1.4'\napplication-label:'DicodePing'\n"
        check_badging(clean, "ir.dicode.ping.fdroid")
        for value in (clean + "application-debuggable\n",
                      clean.replace("versionName", "split='x86' versionName"),
                      clean + clean, clean.replace("ir.dicode.ping.fdroid", "ir.dicode.installprobe"),
                      "application-label:'DicodePing'\n"):
            with self.subTest(value=value), self.assertRaises(ValueError):
                check_badging(value, "ir.dicode.ping.fdroid")

    def test_descriptors(self):
        product = b"  Class descriptor  : 'Lir/dicode/ping/App;'\n"
        fixture = b"  Class descriptor  : 'Lir/dicode/installprobe/Launcher$Files;'\n"
        check_descriptors([product], 1)
        for lines in ([], [product, product], [fixture], [b"Class descriptor: text\n"]):
            with self.subTest(lines=lines), self.assertRaises(ValueError):
                check_descriptors(lines, 1)

    def test_multidex(self):
        def members(names):
            target = io.BytesIO()
            with zipfile.ZipFile(target, "w") as archive:
                for name in names:
                    archive.writestr(name, bytes(144))
            with zipfile.ZipFile(target) as archive:
                return [item.filename for item in dex_members(archive)]
        self.assertEqual(members(["classes2.dex", "classes.dex"]), ["classes.dex", "classes2.dex"])
        for names in (["classes2.dex"], ["classes.dex", "classes3.dex"],
                      ["classes.dex", "assets/qa.dex"], ["AndroidManifest.xml"]):
            with self.subTest(names=names), self.assertRaises(ValueError):
                members(names)

    def test_dex_header(self):
        header = bytearray(112)
        header[:8] = b"dex\n039\x00"
        struct.pack_into("<III", header, 32, 144, 112, 0x12345678)
        struct.pack_into("<II", header, 96, 1, 112)
        self.assertEqual(class_count(header, 144), 1)
        with self.assertRaises(ValueError):
            class_count(header, 143)
        struct.pack_into("<II", header, 96, 1, 113)
        with self.assertRaises(ValueError):
            class_count(header, 144)

unittest.main()
