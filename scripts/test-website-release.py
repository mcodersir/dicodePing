#!/usr/bin/env python3
import copy
import importlib.util
import pathlib
import re
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[1]
SPEC = importlib.util.spec_from_file_location("website_release", ROOT / "scripts/verify-website-release.py")
CHECK = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(CHECK)


class WebsiteReleaseTest(unittest.TestCase):
    def setUp(self):
        self.html = (ROOT / "web/index.html").read_text(encoding="utf-8")
        self.tag = "v5.1.97"
        self.release = dict(tag_name=self.tag, draft=False, prerelease=False, assets=[
            dict(name=f"DicodePing-5.1.97-{suffix}", size=100,
                 browser_download_url=f"https://github.com/mcodersir/dicodePing/releases/download/v5.1.97/DicodePing-5.1.97-{suffix}")
            for suffix in re.findall(r'data-asset="([^"]+)"', self.html)
        ])

    def test_complete_release(self):
        CHECK.verify(self.release, self.tag, self.html)

    def test_page_uses_only_packages_in_the_planned_inventory(self):
        spec = importlib.util.spec_from_file_location("candidate", ROOT / "scripts/stage-release-candidate-514.py")
        candidate = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(candidate)
        expected = {
            name.replace("DicodePing-5.1.4-", "DicodePing-5.1.97-")
            for lane in candidate.inventory().values()
            for name in lane["packages"]
        }
        expected.update({
            "DicodePing-5.1.97-windows-x86-portable.zip",
            "DicodePing-5.1.97-windows-x86-installer.exe",
            "DicodePing-5.1.97-windows-x86-optional-cores.zip",
            "DicodePing-5.1.97-windows-x86-cli.zip",
            "DicodePing-5.1.97-windows-legacy-x86-portable.zip",
            "DicodePing-5.1.97-windows-legacy-x64-portable.zip",
            "DicodePing-5.1.97-android9-optimized-arm64-v8a.apk",
            "DicodePing-5.1.97-android9-optimized-armeabi-v7a.apk",
        })
        listed = {asset["name"] for asset in self.release["assets"]}
        self.assertTrue(listed <= expected, sorted(listed - expected))
        self.assertIn("DicodePing-5.1.97-universal.apk", listed)
        self.assertIn("DicodePing-5.1.97-android9-optimized-arm64-v8a.apk", listed)
        self.assertIn("DicodePing-5.1.97-android9-optimized-armeabi-v7a.apk", listed)
        self.assertIn("DicodePing-5.1.97-windows-x86-portable.zip", listed)
        self.assertIn("DicodePing-5.1.97-windows-legacy-x86-portable.zip", listed)
        self.assertIn("DicodePing-5.1.97-windows-legacy-x64-portable.zip", listed)
        self.assertEqual(len(listed), 36)
        self.assertNotIn("5.1.95", self.html)
        self.assertNotIn("DicodePing-5.1.97-android-optimized-universal.apk", listed)
        self.assertIn('class="button primary asset" data-asset="arm64-v8a.apk"', self.html)
        self.assertIn('data-asset="universal.apk"', self.html)
        self.assertNotIn("5.1.96", self.html)
        self.assertNotIn("v5.1.96/", self.html)
        self.assertNotIn("5.1.94", self.html)
        self.assertNotIn("v5.1.94/", self.html)
        self.assertNotIn("5.1.93", self.html)
        self.assertNotIn("v5.1.93/", self.html)
        self.assertNotIn("5.1.92", self.html)
        self.assertNotIn("v5.1.92/", self.html)
        self.assertNotIn("5.1.91", self.html)
        self.assertNotIn("v5.1.91/", self.html)
        self.assertNotIn("5.1.9\"", self.html)
        self.assertNotIn("v5.1.9/", self.html)
        self.assertNotIn("5.1.5", self.html)
        self.assertNotIn("5.1.2", self.html)

    def test_release_notes_use_blue_badges_for_exact_download_page_assets(self):
        notes = (ROOT / "docs/RELEASE-5.1.97.md").read_text(encoding="utf-8")
        badges = re.findall(r'\[!\[[^\]]+\]\((https://img\.shields\.io/[^)]+)\)\]\((https://github\.com/mcodersir/dicodePing/releases/download/v5\.1\.97/[^)]+)\)', notes)
        self.assertEqual(len(badges), 36)
        self.assertEqual(set(url for _, url in badges), {asset["browser_download_url"] for asset in self.release["assets"]})
        self.assertTrue(all("-2563EB?style=for-the-badge" in badge for badge, _ in badges))
        self.assertIn("Android 7", notes)
        self.assertIn("Windows Legacy", notes)

    def test_incomplete_or_unpublished_release(self):
        for name, mutate in [
            ("missing package", lambda r: r["assets"].pop()),
            ("draft", lambda r: r.update(draft=True)),
            ("prerelease", lambda r: r.update(prerelease=True)),
            ("wrong tag", lambda r: r.update(tag_name="v5.0.0")),
            ("empty package", lambda r: r["assets"][0].update(size=0)),
            ("wrong URL", lambda r: r["assets"][0].update(browser_download_url="https://example.test/a"))
        ]:
            with self.subTest(name=name):
                release = copy.deepcopy(self.release)
                mutate(release)
                with self.assertRaises(ValueError):
                    CHECK.verify(release, self.tag, self.html)

    def test_stale_page(self):
        with self.assertRaises(ValueError):
            CHECK.verify(self.release, self.tag, self.html.replace("/v5.1.97/", "/v5.0.0/"))


if __name__ == "__main__":
    unittest.main()
