"""Generate the README download badges and redirects from one public GitHub release."""

import json
from pathlib import Path
import sys

from package import GAMES, PLATFORMS, parse_version, require


RELEASES = "https://github.com/0x7c13/Pal3.Unity/releases"


def redirect(url, label):
    return f"""<!doctype html>
<html lang="en">
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta http-equiv="refresh" content="0;url={url}">
<title>{label}</title>
<p><a href="{url}">{label}</a></p>
<p><a href="{RELEASES}">All releases</a></p>
</html>
"""


def badge(label, tag):
    left = 33 if label == "下载" else 65
    right = 10 + 7 * len(tag)
    width = left + right
    return f"""<svg xmlns="http://www.w3.org/2000/svg" width="{width}" height="20" role="img">
  <title>{label} {tag}</title>
  <clipPath id="corners"><rect width="{width}" height="20" rx="3"/></clipPath>
  <g clip-path="url(#corners)">
    <rect width="{width}" height="20" fill="#555"/>
    <rect x="{left}" width="{right}" height="20" fill="#238636"/>
  </g>
  <g fill="white" font-family="Verdana, sans-serif" font-size="11" text-anchor="middle">
    <text x="{left / 2}" y="14">{label}</text>
    <text x="{left + right / 2}" y="14">{tag}</text>
  </g>
</svg>
"""


def generate(release, output, expected_tag=None):
    tag = release["tag_name"]
    require(not release["draft"] and not release["prerelease"], "Expected a public stable release.")
    require(tag.startswith("v") and parse_version(tag[1:]), f"Unsupported tag: {tag}")
    require(not expected_tag or tag == expected_tag, f"Expected latest release {expected_tag}, got {tag}.")

    files = {f"{game}_{platform}.html": f"{game}_{tag}_{platform}.zip"
             for game in GAMES for platform in PLATFORMS}
    files["SHA256SUMS.html"] = "SHA256SUMS.txt"
    assets = {asset["name"]: asset for asset in release["assets"]}
    require(len(assets) == len(release["assets"]), "Duplicate release asset.")
    pages = {"index.html": redirect(f"{RELEASES}/tag/{tag}", f"Pal3.Unity {tag}")}
    for page, name in files.items():
        asset = assets.get(name)
        require(asset and asset["state"] == "uploaded" and asset["size"] > 0, f"Missing or incomplete {name}.")
        url = f"{RELEASES}/download/{tag}/{name}"
        require(asset["browser_download_url"] == url, f"Unexpected download URL for {name}.")
        pages[page] = redirect(url, name)

    pages["download-zh.svg"] = badge("下载", tag)
    pages["download-en.svg"] = badge("Download", tag)
    output.mkdir(parents=True, exist_ok=False)
    for name, content in pages.items():
        (output / name).write_text(content, encoding="utf-8")


if __name__ == "__main__":
    generate(json.load(sys.stdin), Path(sys.argv[1]), sys.argv[2] if len(sys.argv) > 2 else None)
