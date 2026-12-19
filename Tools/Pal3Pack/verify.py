# ------------------------------------------------------------------------
#  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
#  See LICENSE file in the project root for license information.
# ------------------------------------------------------------------------
"""Validate PAL3Pack v1 JSON documents or the manifests of .pal3pack files."""
import argparse
import json
from pathlib import Path
import zipfile

from jsonschema import Draft202012Validator, ValidationError


def unique_fields(pairs):
    fields = {}
    for key, value in pairs:
        if key in fields:
            raise ValueError(f"Duplicate field: {key}")
        fields[key] = value
    return fields


def read_document(path):
    if path.suffix.lower() != ".pal3pack":
        return json.loads(path.read_text(encoding="utf-8-sig"), object_pairs_hook=unique_fields)
    with zipfile.ZipFile(path) as archive:
        with archive.open("manifest.json") as stream:
            data = stream.read(1024 * 1024 + 1)
    if len(data) > 1024 * 1024:
        raise ValueError("manifest.json exceeds 1 MiB")
    doc = json.loads(data.decode("utf-8-sig"), object_pairs_hook=unique_fields)
    if not isinstance(doc, dict) or "formatVersion" not in doc:
        raise ValueError("Expected a package manifest")
    return doc


def check_scene_files(doc):
    deferred = set()
    hashes = doc.get("sha256", {})
    for selector in doc.get("load", {}).get("scene", []):
        matches = {path for path in hashes if (path.startswith(selector) if selector.endswith("/") else path == selector)}
        if not matches or "manifest.json" in matches:
            raise ValueError(f"Invalid or unmatched scene resource: {selector}")
        deferred.update(matches)
    for entry in doc["entries"]:
        path = entry.get("source", "")
        if path.endswith("/"):
            path += entry["target"].rsplit("/", 1)[-1] + ".json"
        if path in deferred:
            raise ValueError(f"Scene resource cannot be an entry source: {path}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("files", nargs="+", type=Path)
    args = parser.parse_args()
    schema = json.loads(Path(__file__).with_name("schema.json").read_text(encoding="utf-8"))
    Draft202012Validator.check_schema(schema)
    validator = Draft202012Validator(schema)
    for path in args.files:
        try:
            doc = read_document(path)
            validator.validate(doc)
            if "formatVersion" in doc:
                if "id" not in doc or "entries" not in doc:
                    raise ValueError("Expected a package manifest")
                check_scene_files(doc)
                if doc["id"] in doc.get("requires", []):
                    raise ValueError("A package cannot require itself")
            else:
                rows = doc["items"] if "items" in doc else doc["packs"]
                if len({row["id"] for row in rows}) != len(rows):
                    raise ValueError("Duplicate package ID")
        except (OSError, KeyError, ValueError, zipfile.BadZipFile, ValidationError, RuntimeError) as error:
            parser.error(f"{path}: {error}")
        print(f"{path}: OK")


if __name__ == "__main__":
    main()
