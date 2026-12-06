# 5.1.4 candidate inventory (read-only QA, not release approval)

`python3 scripts/stage-release-candidate-514.py --inventory` describes **40** package names produced by the current QA recipes: four desktop/CLI lanes, one canonical Android phone/TV lane, and two RouterOS architecture lanes. Source labels point to the existing QA recipes, not to validated workflow provenance. This checker has no upload, sign, publish, network, or Pages capability. Passing always returns `release_ready: false`.

To check files, an authorized caller must first gather the actual outputs with the original per-lane checksum manifests into a new frozen directory, leaving each normalized lane in the inventory under its own subdirectory. Do not copy temporary signed-key material, test logs, build directories, disposable signer files, or anything else. This repo's QA workflows intentionally do not export release candidates. The tool does not dispatch them or claim that a given directory came from them.

In the root, provide one `candidate.json` with precisely these keys:

- `version`: `5.1.4`, `channel`: `stable-candidate` (an unpublished QA classification, not a Release status).
- `source_sha`: one complete lower-case Git commit SHA.
- `lanes`: each inventory lane name mapped to an object containing the same `source_sha` and that lane's exact `workflow` path from `--inventory`.

Run `python3 scripts/stage-release-candidate-514.py --input <frozen-directory> --source-sha <exact-commit>`. The CLI only emits a JSON receipt to stdout. It rejects missing/extra lanes, missing/extra or wrong-version files, mixed metadata/source labels, malformed/duplicate checksum entries, symlinks/hardlinks, and byte mismatches. Manifest rows follow the usual sha256sum text format. Metadata and checksums are caller labels; success proves consistency, not build authenticity, architecture contents, or the cert. Production requires independent CI provenance and existing format/signer checks. Do not pass an untrusted concurrently writable directory.

Official Android 9 ARM64, separate Android optional Aether APKs, and real WARP provider inputs are **outside this QA matrix**; their absence must not imply approval to omit them from a final release. The receipt is not a shipping inventory, desktop signature check, or Android official-signer upgrade claim. Use the existing exact stable tag/SHA Pages verification only after release publication with a separately reviewed final inventory.

Run the fixture suite with `python3 scripts/test-stage-release-candidate-514.py`.
