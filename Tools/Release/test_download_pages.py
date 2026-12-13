from pathlib import Path
import re
import tempfile
import unittest
import xml.etree.ElementTree as ET

from download_pages import generate, RELEASES
from package import GAMES, PLATFORMS


ROOT = Path(__file__).resolve().parents[2]
SITE = "https://0x7c13.github.io/Pal3.Unity/"


def release(tag):
    names = [f"{game}_{tag}_{platform}.zip" for game in GAMES for platform in PLATFORMS]
    return {
        "tag_name": tag, "draft": False, "prerelease": False,
        "assets": [
            {"name": name, "state": "uploaded", "size": 123,
             "browser_download_url": f"{RELEASES}/download/{tag}/{name}"}
            for name in names + ["SHA256SUMS.txt"]
        ],
    }


class DownloadPagesTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.site = Path(temp.name) / "site"

    def test_readme_links_follow_the_release(self):
        for tag in ("v0.87", "v0.88.1", "v1.0"):
            output = self.site / tag
            generate(release(tag), output, tag)
            for readme, lang, label in (("README.md", "zh", "下载"), ("README.en-US.md", "en", "Download")):
                text = (ROOT / readme).read_text(encoding="utf-8").split("## Release Status\n")[1].split("\n## ")[0]
                self.assertIn(f"]({SITE}SHA256SUMS.html)", text)
                self.assertIn(f'{RELEASES}/download/{tag}/SHA256SUMS.txt"', (output / "SHA256SUMS.html").read_text())
                svg = output / f"download-{lang}.svg"
                self.assertEqual(ET.parse(svg).findtext("{http://www.w3.org/2000/svg}title"), f"{label} {tag}")
                links = re.findall(r"\[!\[.*?\]\(([^)]+)\)\]\(([^)]+)\)", text)
                expected = [(game, platform) for game in GAMES for platform in PLATFORMS]
                self.assertEqual(len(links), len(expected))
                for (image, link), (game, platform) in zip(links, expected):
                    page = f"{game}_{platform}.html"
                    self.assertEqual((image, link), (SITE + svg.name, SITE + page))
                    html = (output / page).read_text()
                    url = f"{RELEASES}/download/{tag}/{game}_{tag}_{platform}.zip"
                    self.assertIn(f'content="0;url={url}"', html)
                    self.assertIn(f'href="{url}"', html)

    def test_reject_unpublished_or_stale_release(self):
        for change in ({"draft": True}, {"prerelease": True}, {"tag_name": "v0.87-beta"}):
            with self.assertRaises(SystemExit):
                generate(dict(release("v0.87"), **change), self.site)
        with self.assertRaises(SystemExit):
            generate(release("v0.87"), self.site, "v0.88")
        self.assertFalse(self.site.exists())

    def test_reject_incomplete_or_misdirected_assets_before_writing(self):
        for change in ({"size": 0}, {"state": "new"}, {"browser_download_url": "https://example.org/file"}):
            data = release("v0.87")
            data["assets"][0].update(change)
            with self.assertRaises(SystemExit):
                generate(data, self.site)
        for index in (0, -1):
            data = release("v0.87")
            data["assets"].pop(index)
            with self.assertRaises(SystemExit):
                generate(data, self.site)
        self.assertFalse(self.site.exists())
