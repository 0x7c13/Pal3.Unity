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

    def test_scene_compression_must_be_portable(self):
        tile = b"tile"
        self.doc.update(load={"scene": ["maps/"]}, sha256={"maps/a": hashlib.sha256(tile).hexdigest()})
        for method in (zipfile.ZIP_STORED, zipfile.ZIP_DEFLATED, zipfile.ZIP_BZIP2, zipfile.ZIP_LZMA):
            with self.subTest(method=method):
                with zipfile.ZipFile(self.path, "w") as archive:
                    archive.writestr("manifest.json", json.dumps(self.doc))
                    archive.writestr("maps/a", tile, compress_type=method)
                if method in (zipfile.ZIP_STORED, zipfile.ZIP_DEFLATED):
                    verify(self.path, self.validator)
                else:
                    with self.assertRaisesRegex(ValueError, "Unsupported ZIP compression"):
                        verify(self.path, self.validator)

    def test_json_depth_counts_containers_from_each_document_root(self):
        def nested(levels):
            value = 1
            for _ in range(levels - 1):
                value = [value]
            return {"child": value}

        # The manifest object, entries array and entry object consume three levels.
        self.entry["value"] = nested(29)
        self.check()
        self.entry["value"] = nested(30)
        with self.assertRaisesRegex(ValueError, "32 levels"):
            self.check()
        del self.entry["value"]
        self.entry["source"] = "data.json"
        self.check({"data.json": json.dumps(nested(32))})
        with self.assertRaisesRegex(ValueError, "32 levels"):
            self.check({"data.json": json.dumps(nested(33))})

    def test_trailing_newline_is_part_of_the_field(self):
        for field in ("id", "version"):
            with self.subTest(field=field), self.assertRaises(ValidationError):
                self.validator.validate(dict(self.doc, **{field: self.doc[field] + "\n"}))
        self.entry["scope"] = {"include": [{"city": "Q01\n"}]}
        with self.assertRaises(ValidationError):
            self.check()

    def test_current_scene_target_has_one_code_without_restricting_other_namespaces(self):
        for suffix in ("/probe/extra", "/probe\n", "/" + "a" * 33, "/", ""):
            self.entry["target"] = "scene:/current" + suffix
            with self.subTest(suffix=suffix), self.assertRaises(ValidationError):
                self.check()
        for target in ("scene:/current/New_Module-2", "audio:/music/track", "scene:/future/path"):
            self.entry["target"] = target
            self.check()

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
