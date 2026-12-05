#!/usr/bin/env python3
"""Verify the download-site release guard offline; never deploy or fetch a package."""
import importlib.util
from pathlib import Path
import unittest

HERE = Path(__file__).resolve().parent
SPEC = importlib.util.spec_from_file_location("website_guard", HERE / "verify-website-release.py")
GUARD = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(GUARD)


class WebsiteReleaseGuardTest(unittest.TestCase):
    def setUp(self):
        self.html = (HERE.parent / "web/index.html").read_text()
        parser = GUARD.AssetLinkParser()
        parser.feed(self.html)
        self.links = parser.links
        href = next(iter(self.links.values()))
        self.tag = href.split("/download/", 1)[1].split("/", 1)[0]
        self.release = {"tag_name": self.tag, "draft": False, "prerelease": False, "assets": [
            {"name": url.rsplit("/", 1)[1], "size": 1, "state": "uploaded", "browser_download_url": url}
            for url in self.links.values()
        ]}

    def test_exact_page_and_assets_pass(self):
        GUARD.verify(self.release, self.tag, self.html)

    def test_appimage_package_names_remain_case_sensitive(self):
        for suffix in ("linux-x64.AppImage", "linux-x64.AppImage.zsync"):
            self.assertIn(suffix, self.links)
        broken = self.html.replace('data-asset="linux-x64.AppImage"', 'data-asset="linux-x64.appimage"', 1)
        self.assertNotEqual(broken, self.html)
        with self.assertRaisesRegex(ValueError, "Missing published package"):
            GUARD.verify(self.release, self.tag, broken)

    def test_actual_href_cannot_be_substituted_by_same_url_in_comment(self):
        url = next(iter(self.links.values()))
        swapped = self.html.replace(f'href="{url}"', 'href="https://example.invalid/wrong-package"', 1)
        self.assertNotEqual(swapped, self.html)
        with self.assertRaisesRegex(ValueError, "Wrong download target"):
            GUARD.verify(self.release, self.tag, swapped + f"<!-- {url} -->")

    def test_duplicate_identity_and_unuploaded_asset_fail(self):
        duplicate = dict(self.release, assets=self.release["assets"] + [self.release["assets"][0]])
        with self.assertRaisesRegex(ValueError, "Duplicate"):
            GUARD.verify(duplicate, self.tag, self.html)
        self.release["assets"][0]["state"] = "new"
        with self.assertRaisesRegex(ValueError, "Missing published package"):
            GUARD.verify(self.release, self.tag, self.html)

    def test_draft_and_duplicate_page_links_fail(self):
        with self.assertRaisesRegex(ValueError, "not publicly stable"):
            GUARD.verify(dict(self.release, prerelease=True), self.tag, self.html)
        asset, url = next(iter(self.links.items()))
        with self.assertRaisesRegex(ValueError, "duplicate package link"):
            GUARD.verify(self.release, self.tag, self.html + f'<a data-asset="{asset}" href="{url}">duplicate</a>')


if __name__ == "__main__":
    unittest.main()
