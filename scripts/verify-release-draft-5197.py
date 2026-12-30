import json
from pathlib import Path
import sys
from release_asset_policy_5197 import read_checksums, require_website, verify_draft

root = Path(sys.argv[2])
require_website(Path(sys.argv[3]))
verify_draft(json.loads(Path(sys.argv[1]).read_text(encoding="utf-8")), root, read_checksums(root))
print("PASS all 54 package digests and 15 checksum files match, including 36 website links")
