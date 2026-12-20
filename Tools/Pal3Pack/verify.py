# ------------------------------------------------------------------------
#  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
#  See LICENSE file in the project root for license information.
# ------------------------------------------------------------------------
"""Validate PAL3Pack v1 documents and the resources referenced by packaged manifests."""
import argparse
import hashlib
import json
from pathlib import Path
import unicodedata
import zipfile
import zlib

from jsonschema import Draft202012Validator, ValidationError


MIB = 1024 * 1024


def unique_fields(pairs):
    fields = {}
    for key, value in pairs:
        if key in fields:
            raise ValueError(f"Duplicate field: {key}")
        fields[key] = value
    return fields


def check_depth(value, depth=1):
    # Match JsonTextReader.MaxDepth. Only containers count, including the root.
    if not isinstance(value, (dict, list)):
        return
    if depth > 32:
        raise ValueError("JSON nesting exceeds 32 levels")
    children = value.values() if isinstance(value, dict) else value
    for child in children:
        check_depth(child, depth + 1)


def document(data):
    doc = json.loads(data.decode("utf-8-sig"), object_pairs_hook=unique_fields)
    if not isinstance(doc, dict):
        raise ValueError("Expected a JSON object")
    check_depth(doc)
    return doc


def check_package_fields(package):
    if any(int(part) > 2147483647 for part in package["version"].split(".")):
        raise ValueError("Version component exceeds Int32")
    for field, limit in (("title", 80), ("name", 80), ("description", 240)):
        if len(package.get(field, "").strip().encode("utf-16-le")) > limit * 2:
            raise ValueError(f"{field} exceeds {limit} UTF-16 units")


def check_manifest(doc, archive=None):
    if type(doc["formatVersion"]) is not int:
        raise ValueError("Expected an integer formatVersion")
    check_package_fields(doc)
    if doc["id"] in doc.get("requires", []):
        raise ValueError("A package cannot require itself")

    hashes = doc.get("sha256", {})
    # Loose manifests have only the hash table. A ZIP must match actual files,
    # including every file selected by a directory prefix.
    names = hashes.keys() if archive is None else {f.filename for f in archive.infolist() if not f.is_dir()}
    deferred = set()
    for selector in doc.get("load", {}).get("scene", []):
        matches = {name for name in names if (name.startswith(selector) if selector.endswith("/") else name == selector)}
        if not matches or "manifest.json" in matches or not matches.issubset(hashes):
            raise ValueError(f"Invalid or unmatched scene resource: {selector}")
        deferred.update(matches)

    sources = set()
    for entry in doc["entries"]:
        for filters in entry.get("scope", {}).values():
            for scope in filters:
                if "game" in scope and scope["game"] not in doc["games"]:
                    raise ValueError("Scope targets a game outside the package")
                if "layer" in scope and type(scope["layer"]) is not int:
                    raise ValueError("Expected an integer NAV layer")
        if "source" in entry:
            path = entry["source"]
            if path.endswith("/"):
                path += entry["target"].rsplit("/", 1)[-1] + ".json"
            if path in deferred or path == "manifest.json" or ("sha256" in doc and path not in hashes):
                raise ValueError(f"Invalid entry source: {path}")
            sources.add(path)
    if archive is None:
        return

    eager_size = scene_size = 0
    for file in archive.infolist():
        if file.filename in deferred:
            if file.file_size > 2 * MIB:
                raise ValueError(f"Scene resource exceeds 2 MiB: {file.filename}")
            scene_size += file.file_size
        else:
            eager_size += file.file_size
    if eager_size > 16 * MIB or scene_size > 96 * MIB:
        raise ValueError("Uncompressed package exceeds resource budget")
    for name in sources | hashes.keys():
        if name not in names:
            raise ValueError(f"Missing file: {name}")
        if name in sources and not 0 < archive.getinfo(name).file_size <= MIB:
            raise ValueError(f"Invalid source size: {name}")
        data = archive.read(name)
        if name in hashes and hashlib.sha256(data).hexdigest() != hashes[name]:
            raise ValueError(f"Digest mismatch: {name}")
        if name in sources:
            document(data)


def read_manifest(archive):
    if len(archive.infolist()) > 256:
        raise ValueError("Too many archive entries")
    seen = set()
    for file in archive.infolist():
        path = file.filename
        if file.compress_type not in (zipfile.ZIP_STORED, zipfile.ZIP_DEFLATED):
            raise ValueError(f"Unsupported ZIP compression for {path}. Use Store or Deflate")
        name = path[:-1] if file.is_dir() else path
        key = unicodedata.normalize("NFC", name).casefold()
        if (key in seen or len(path.encode("utf-16-le")) > 512 or ":" in path or "\\" in path
                or any(unicodedata.category(c) == "Cc" for c in path)
                or any(part in ("", ".", "..") for part in name.split("/"))
                or (file.external_attr >> 16) & 0xf000 == 0xa000 or file.file_size > 16 * MIB):
            raise ValueError(f"Invalid archive entry: {path}")
        seen.add(key)
    if archive.getinfo("manifest.json").file_size > MIB:
        raise ValueError("manifest.json exceeds 1 MiB")
    doc = document(archive.read("manifest.json"))
    if "formatVersion" not in doc:
        raise ValueError("Expected a package manifest")
    return doc


def create_validator():
    schema = json.loads(Path(__file__).with_name("schema.json").read_text(encoding="utf-8"))
    Draft202012Validator.check_schema(schema)
    return Draft202012Validator(schema)


def verify(path, validator):
    if path.suffix.lower() == ".pal3pack":
        if path.stat().st_size > 64 * MIB:
            raise ValueError("Package exceeds 64 MiB")
        with zipfile.ZipFile(path) as archive:
            doc = read_manifest(archive)
            validator.validate(doc)
            check_manifest(doc, archive)
        return

    doc = document(path.read_bytes())
    validator.validate(doc)
    if "formatVersion" in doc:
        check_manifest(doc)
    else:
        rows = doc["items"] if "items" in doc else doc["packs"]
        if len({row["id"] for row in rows}) != len(rows):
            raise ValueError("Duplicate package ID")
        for item in doc.get("items", []):
            check_package_fields(item)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("files", nargs="+", type=Path)
    args = parser.parse_args()
    validator = create_validator()
    for path in args.files:
        try:
            verify(path, validator)
        except ValidationError as error:
            parser.error(f"{path}: {error.message[:300]}")
        except (OSError, KeyError, ValueError, zipfile.BadZipFile, zlib.error, RuntimeError) as error:
            parser.error(f"{path}: {error}")
        print(f"{path}: OK")


if __name__ == "__main__":
    main()
