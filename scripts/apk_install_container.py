"""Fail-closed Android install container checks, separate from ELF/code/signature verification."""
import zipfile


def validate_install_container(apk: zipfile.ZipFile) -> None:
    entries = apk.infolist()
    names = [entry.filename for entry in entries]
    if len(set(names)) != len(names):
        raise ValueError("Duplicate APK entries")
    for name in ("AndroidManifest.xml", "resources.arsc"):
        if names.count(name) != 1 or apk.getinfo(name).compress_type != zipfile.ZIP_STORED:
            raise ValueError(f"APK {name} must be present and uncompressed")
    native = [entry for entry in entries if entry.filename.startswith("lib/") and entry.filename.endswith(".so")]
    if not native:
        raise ValueError("APK has no bundled native libraries")
    if any(entry.compress_type != zipfile.ZIP_DEFLATED for entry in native):
        raise ValueError("Native payload must use legacy extraction packaging for executable helpers")
    corrupted = apk.testzip()
    if corrupted:
        raise ValueError(f"Corrupt APK entry: {corrupted}")
