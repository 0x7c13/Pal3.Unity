# ------------------------------------------------------------------------
#  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
#  See LICENSE file in the project root for license information.
# ------------------------------------------------------------------------
import hashlib
import json
from pathlib import Path
import tempfile
import unittest
import zipfile

from jsonschema import ValidationError

from verify import create_validator, verify


class PackageValidationTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.validator = create_validator()

    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.path = Path(temp.name) / "test.pal3pack"
        self.entry = {"target": "scene:/current/probe", "value": {}}
        self.doc = dict(formatVersion=1, id="test", version="1.0.0", games=["PAL3"], entries=[self.entry])

    def check(self, files=None):
        with zipfile.ZipFile(self.path, "w") as archive:
            archive.writestr("manifest.json", json.dumps(self.doc))
            for path, data in (files or {}).items():
                archive.writestr(path, data)
        verify(self.path, self.validator)

    def test_format_version_cannot_select_another_document_kind(self):
        for extra in ({"items": []}, {"game": "PAL3", "packs": []}):
            with self.subTest(extra=extra):
                self.validator.validate(extra)
                doc = dict(self.doc, formatVersion=2, **extra)
                with self.assertRaises(ValidationError):
                    self.validator.validate(doc)

    def test_version_components_are_int32(self):
        self.doc["version"] = "0.0.2147483647"
        self.check()
        for version in ("2147483648.0.0", "1.2147483648.0", "1.0.2147483648"):
            self.doc["version"] = version
            with self.subTest(version=version), self.assertRaises(ValueError):
                self.check()

    def test_include_and_exclude_must_target_declared_games(self):
        for key in ("include", "exclude"):
            self.entry["scope"] = {key: [{"game": "PAL3A"}]}
            with self.subTest(key=key), self.assertRaises(ValueError):
                self.check()
        self.doc["games"].append("PAL3A")
        self.check()

    def test_source_must_be_a_separate_eager_json_object(self):
        del self.entry["value"]
        self.entry["source"] = "manifest.json"
        with self.assertRaises(ValidationError):
            self.check()
        self.entry["source"] = "rules/"
        with self.assertRaises(ValueError):
            self.check()
        with self.assertRaises(ValueError):
            self.check({"rules/probe.json": b"[]"})
        self.check({"rules/probe.json": b"{}"})
        self.doc.update(load={"scene": ["rules/"]}, sha256={"rules/probe.json": hashlib.sha256(b"{}").hexdigest()})
        with self.assertRaises(ValueError):
            self.check({"rules/probe.json": b"{}"})

    def test_scene_resources_checked_against_archive(self):
        data = b"tile"
        self.doc["sha256"] = {"maps/a": hashlib.sha256(data).hexdigest()}
        for selector in ("maps/", "maps/a"):
            self.doc["load"] = {"scene": [selector]}
            with self.subTest(selector=selector), self.assertRaises(ValueError):
                self.check()
            self.check({"maps/a": data})
        with self.assertRaises(ValueError):
            self.check({"maps/a": b"changed"})
        self.doc["load"] = {"scene": ["maps/"]}
        with self.assertRaises(ValueError):
            self.check({"maps/a": data, "maps/b": data})

    def test_scene_file_size_budget(self):
        data = bytes(2 * 1024 * 1024 + 1)
        self.doc.update(load={"scene": ["maps/"]}, sha256={"maps/a": hashlib.sha256(data).hexdigest()})
        with self.assertRaises(ValueError):
            self.check({"maps/a": data})


if __name__ == "__main__":
    unittest.main()
