#!/usr/bin/env python3
"""Reject a download-site deployment until every linked package is published."""
from html.parser import HTMLParser
import json
import pathlib
import re
import sys


class AssetLinkParser(HTMLParser):
    def __init__(self):
        super().__init__()
        self.links = {}

    def handle_starttag(self, tag, attrs):
        ids = [value for key, value in attrs if key == "data-asset"]
        if not ids:
            return
        urls = [value for key, value in attrs if key == "href"]
        if (tag != "a" or len(ids) != 1 or len(urls) != 1 or not ids[0] or not urls[0]
            or not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9._-]{0,80}", ids[0]) or ids[0] in self.links):
            raise ValueError("Malformed or duplicate package link")
        self.links[ids[0]] = urls[0]


def verify(release, tag, html):
    if not re.fullmatch(r"v[0-9]+\.[0-9]+\.[0-9]+", tag):
        raise ValueError("Expected a stable version tag")
    if release.get("tag_name") != tag or release.get("draft") is not False or release.get("prerelease") is not False:
        raise ValueError("Release is not publicly stable")

    parser = AssetLinkParser()
    parser.feed(html)
    parser.close()
    if len(parser.links) < 16:
        raise ValueError("Download page must list at least 16 distinct packages")

    version = tag[1:]
    base = f"https://github.com/mcodersir/dicodePing/releases/download/{tag}/"
    assets = {}
    for asset in release.get("assets", []):
        name = asset["name"]
        if name in assets:
            raise ValueError(f"Duplicate published asset: {name}")
        assets[name] = asset
    for suffix, href in parser.links.items():
        name = f"DicodePing-{version}-{suffix}"
        asset = assets.get(name, {})
        end_url = base + name
        size = asset.get("size", 0)
        if (type(size) is not int or size <= 0 or asset.get("state", "uploaded") != "uploaded"
            or asset.get("browser_download_url") != end_url):
            raise ValueError(f"Missing published package: {name}")
        if href != end_url:
            raise ValueError(f"Wrong download target for package: {name}")


if __name__ == "__main__":
    root = pathlib.Path(__file__).resolve().parents[1]
    verify(json.loads(pathlib.Path(sys.argv[1]).read_text()), sys.argv[2], (root / "web/index.html").read_text())
    print("PASS all download links point to published stable packages")
