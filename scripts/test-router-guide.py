#!/usr/bin/env python3
"""Verify the current public RouterOS guide against locally staged scripts."""
import html.parser
import pathlib
import re
import unittest
import urllib.parse

ROOT = pathlib.Path(__file__).resolve().parents[1]
GUIDE = ROOT / "web/routeros.html"


class GuideParser(html.parser.HTMLParser):
    def __init__(self):
        super().__init__(convert_charrefs=True)
        self.ids = []
        self.links = []

    def handle_starttag(self, tag, attrs):
        attrs = dict(attrs)
        if "id" in attrs:
            self.ids.append(attrs["id"])
        if tag == "a" and "href" in attrs:
            self.links.append(attrs["href"])


class RouterGuideTests(unittest.TestCase):
    def setUp(self):
        self.html = GUIDE.read_text(encoding="utf-8")
        self.parser = GuideParser()
        self.parser.feed(self.html)

    def test_navigation_and_install_scripts(self):
        required = {"requirements", "winbox", "manual", "login", "upgrade",
                    "tune-route", "ssl-fix", "troubleshooting", "cisco"}
        self.assertEqual(len(self.parser.ids), len(set(self.parser.ids)))
        self.assertTrue(required.issubset(self.parser.ids))
        for link in self.parser.links:
            path = urllib.parse.urlsplit(link)
            if link.startswith("#"):
                self.assertIn(path.fragment, self.parser.ids, link)
            if path.path.endswith(".rsc") and not path.netloc:
                self.assertTrue((GUIDE.parent / path.path).is_file(), link)
        match = re.search(r'download/v([\d.]+)/DicodePing-[\d.]+-routeros-x86_64\.tar', self.html)
        self.assertIsNotNone(match)
        version = match.group(1)
        for suffix in ("WinBox.rsc", "WinBox-Upgrade.rsc"):
            name = f"DicodePing-{version}-{suffix}"
            self.assertIn(name, self.parser.links)
            self.assertIn(f"/import file-name={name} verbose=yes dry-run", self.html)
            script = (GUIDE.parent / name).read_text(encoding="utf-8")
            self.assertNotRegex(script, r'(?m)^\s*:local storage .*#')

    def test_actual_routeros_lifecycle_and_data_guard(self):
        scripts = [GUIDE.parent / name for name in self.parser.links
                   if re.fullmatch(r"DicodePing-\d+\.\d+\.\d+-WinBox(?:-Upgrade)?\.rsc", name)
                   and (GUIDE.parent / name).is_file()]
        # Only the current release scripts, not historical archive links, are used by both imports.
        scripts = [path for path in scripts if f"/import file-name={path.name} verbose=yes dry-run" in self.html]
        self.assertEqual(len(scripts), 2)
        for path in scripts:
            script = path.read_text(encoding="utf-8")
            self.assertNotRegex(script, r"/container/get\s+\$\w+\s+status")
            self.assertIn("and stopped=yes", script)
            self.assertIn("and running=yes", script)
            self.assertIn("start-on-boot=yes", script)
            self.assertLess(script.index("/ip/dns/get servers"), script.index("/container/add"))
            self.assertIn("/ip/dns/get dynamic-servers", script)
            if "Upgrade" in path.name:
                self.assertIn('name=$dataFileName and type="directory"', script)
                self.assertLess(script.index("Existing /data directory cannot be verified"), script.index("/container/remove"))
    def test_prerequisites_manual_and_health_checks(self):
        self.assertIn('lang="fa" dir="rtl"', self.html)
        self.assertGreater(sum("\u0600" <= ch <= "\u06ff" for ch in self.html), 300)
        self.assertNotIn("\ufffd", self.html)
        for command in ("/system/resource/print", "/system/package/print", "/system/device-mode/print",
                        "/disk/print", "/ip/dns/print", "/interface/veth/add", "/container/mounts/add",
                        "/container/add", "/container/print detail", "start-on-boot=yes",
                        "dicode-router login", "dicode-router status", "dicode-router monitor --probe",
                        "dicode-router import-routes"):
            self.assertIn(command, self.html)
        self.assertNotIn("dry-run=yes", self.html)
        self.assertNotIn("action=dst-nat to-addresses=172.30.91.2", self.html)


if __name__ == "__main__":
    unittest.main()