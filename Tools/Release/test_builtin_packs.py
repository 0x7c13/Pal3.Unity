# ------------------------------------------------------------------------
# Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
# See LICENSE file in the project root for license information.
# ------------------------------------------------------------------------
import hashlib
import json
from pathlib import Path
import tempfile
import unittest
import zipfile

from package import check_builtin_packs


class BuiltinPackTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.folder = self.root / "PAL3"
        self.folder.mkdir()
        self.pack = self.folder / "base-wildlife.pal3pack"
        self.entry = {"target": "scene:/current/wildlife", "mode": "replace"}
        self.manifest = {"id": "base-wildlife", "games": ["PAL3"], "version": "1.0.0",
                         "title": "飞羽游鳞", "description": "飞鸟、蝴蝶和游鱼",
                         "entries": [dict(self.entry, source="pal3.json")]}

    def write_library(self, **overrides):
        with zipfile.ZipFile(self.pack, "w") as archive:
            archive.writestr("manifest.json", json.dumps(self.manifest))
            archive.writestr("pal3.json", "{}")
        digest = hashlib.sha256(self.pack.read_bytes()).hexdigest()
        info = dict(hash=digest, version="1.0.0", universal=False, entries=[self.entry],
                    title="飞羽游鳞", description="飞鸟、蝴蝶和游鱼")
        info.update(overrides)
        (self.folder / "index.json").write_text(json.dumps({self.pack.stem: info}))
        (self.folder / "SHA256SUMS").write_text(f"{digest}  {self.pack.name}\n")

    def test_matching_library_and_unindexed_file(self):
        self.write_library()
        check_builtin_packs("PAL3", self.root)
        (self.folder / "obsolete.pal3pack").touch()
        with self.assertRaisesRegex(SystemExit, "package files"):
            check_builtin_packs("PAL3", self.root)

    def test_wrong_game_with_matching_hashes(self):
        self.manifest["games"] = ["PAL3A"]
        self.write_library()
        with self.assertRaisesRegex(SystemExit, "PAL3 only"):
            check_builtin_packs("PAL3", self.root)

    def test_stale_index(self):
        for field, value in (("hash", "0" * 64), ("version", "1.0.1"), ("title", "Old name"),
                             ("description", ""), ("entries", []), ("universal", True)):
            with self.subTest(field=field):
                self.write_library(**{field: value})
                with self.assertRaises(SystemExit):
                    check_builtin_packs("PAL3", self.root)

    def test_missing_checksum(self):
        self.write_library()
        (self.folder / "SHA256SUMS").write_text("")
        with self.assertRaisesRegex(SystemExit, "SHA256SUMS"):
            check_builtin_packs("PAL3", self.root)
