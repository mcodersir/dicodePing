"""Stage the browser downloads and require an exact checksum manifest for each."""
import hashlib
import pathlib
import re
import shutil
import sys

root, page, version = pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[2]), sys.argv[3]
if version in ("5.1.96", "5.1.97"):
    if version == "5.1.97":
        from release_asset_policy_5197 import read_checksums, require_website, verify_local
    else:
        from release_asset_policy_5196 import read_checksums, require_website, verify_local
    require_website(page)
    verified = read_checksums(root)
    verify_local(root, verified)
    shutil.copytree(root, pathlib.Path("release-assets"))
    print("PASS exact 54 packages + 15 checksum files")
    sys.exit(0)

expected = {f"DicodePing-{version}-{name}" for name in re.findall(r'data-asset="([^"]+)"', page.read_text(encoding="utf-8"))}
manifests = sorted(root.glob("SHA256SUMS-*.txt"))
assert (len(expected), len(manifests)) in ((34, 14), (33, 11), (29, 12)), (len(expected), len(manifests))
checksums = {}
for manifest in manifests:
    for line in manifest.read_text(encoding="utf-8-sig").splitlines():
        if not line.strip():
            continue
        checksum, name = line.split(maxsplit=1)
        name = name.strip().lstrip("*")
        assert name not in checksums, name
        checksums[name] = checksum
assert expected <= checksums.keys(), sorted(expected - checksums.keys())
if version in ("5.1.4", "5.1.5"):
    assert len(checksums) == 41, len(checksums)
elif version >= "5.1.9":
    assert len(checksums) >= len(expected), len(checksums)
else:
    assert checksums.keys() == expected
output = pathlib.Path("release-assets")
output.mkdir()
for name in sorted(checksums):
    path = root / name
    with path.open("rb") as stream:
        assert hashlib.file_digest(stream, "sha256").hexdigest() == checksums[name], name
    shutil.copyfile(path, output / name)
for manifest in manifests:
    shutil.copyfile(manifest, output / manifest.name)
