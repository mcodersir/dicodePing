import io
import unittest
import zipfile
from apk_install_container import validate_install_container


class ApkContainerTest(unittest.TestCase):
    def package(self, manifest=zipfile.ZIP_STORED, resources=zipfile.ZIP_STORED, native=zipfile.ZIP_DEFLATED):
        stream = io.BytesIO()
        with zipfile.ZipFile(stream, "w") as archive:
            archive.writestr("AndroidManifest.xml", b"manifest", compress_type=manifest)
            archive.writestr("resources.arsc", b"resources", compress_type=resources)
            if native is not None:
                archive.writestr("lib/arm64-v8a/libdicodefox.so", b"native fixture", compress_type=native)
        return zipfile.ZipFile(stream)

    def test_accepts_extracted_native_packaging(self):
        with self.package() as archive:
            validate_install_container(archive)

    def test_rejects_compressed_manifest_or_resources(self):
        for options in ({"manifest":zipfile.ZIP_DEFLATED}, {"resources":zipfile.ZIP_DEFLATED}):
            with self.package(**options) as archive, self.assertRaises(ValueError):
                validate_install_container(archive)

    def test_rejects_missing_or_non_extracted_native_payload(self):
        for option in (None, zipfile.ZIP_STORED):
            with self.package(native=option) as archive, self.assertRaises(ValueError):
                validate_install_container(archive)

if __name__ == "__main__":
    unittest.main()
