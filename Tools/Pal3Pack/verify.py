# ------------------------------------------------------------------------
#  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
#  See LICENSE file in the project root for license information.
# ------------------------------------------------------------------------
"""Validate the v1 examples and optionally export an offline demo catalog."""
import argparse
from hashlib import sha256
import io
import json
from pathlib import Path
import zipfile

from jsonschema import Draft202012Validator


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path)
    args = parser.parse_args()
    root = Path(__file__).resolve().parent
    schema = json.loads((root / "schema.json").read_text(encoding="utf-8"))
    Draft202012Validator.check_schema(schema)
    validator = Draft202012Validator(schema)
    docs = {}
    for path in (root / "examples").glob("*.json"):
        docs[path.stem] = json.loads(path.read_text(encoding="utf-8"))
        validator.validate(docs[path.stem])

    for document in (docs["catalog"]["items"], docs["profile"]["packs"]):
        if len({item["id"] for item in document}) != len(document):
            raise ValueError("Duplicate package ID")

    sparse = docs["sparse"]
    grass = sparse["entries"][0]
    invalid = [
        dict(sparse, games=["unknown"]),
        dict(sparse, title=" "),
        dict(sparse, title="<b>shop</b>"),
        dict(sparse, description="a\nb"),
        dict(sparse, description="x" * 241),
        dict(sparse, entries=[grass] * 129),
        dict(sparse, entries=[dict(grass, options={})]),
        dict(sparse, entries=[dict(grass, scope={"include": [{"platform": "ios"}]})]),
        dict(sparse, entries=[dict(grass, scope={"exclude": [{"layer": 256}]})]),
        dict(sparse, entries=[dict(grass, scope={"include": [{"city": "*"}]})]),
        dict(sparse, entries=[dict(grass, scope={"include": [{"sceneType": "town"}]})]),
        dict(sparse, entries=[dict(grass, scope={"include": [{"city": "q01"}] * 257})]),
        dict(sparse, id="profile.json"),
        dict(sparse, id="invalid..id"),
        dict(sparse, version="1.00.1"),
        dict(sparse, requires=["duplicate", "duplicate"]),
        dict(sparse, entries=[dict(grass, mode="disable")]),
        dict(sparse, entries=[dict(grass, source="other.json")]),
        dict(sparse, entries=[dict(grass, scope={"include": [{"scene": "1"}]})]),
    ]
    for case in invalid:
        if validator.is_valid(case):
            raise ValueError(f"Expected invalid manifest {case}")

    catalog, profile = docs["catalog"], docs["profile"]
    archives = {}
    prices = {}
    for item in catalog["items"]:
        manifest = docs[Path(item["url"]).stem]
        if any(manifest[k] != item[k] for k in ("id", "version", "games")):
            raise ValueError(item["id"])
        data = io.BytesIO()
        with zipfile.ZipFile(data, "w") as archive:
            archive.writestr(zipfile.ZipInfo("manifest.json"), json.dumps(manifest))
        archives[item["url"]] = data.getvalue()
        item["sha256"] = sha256(data.getvalue()).hexdigest()
        prices[item["id"]] = manifest["entries"][0]["value"]["price"]

    # Both demo packs merge the same price field at global scope.
    order = profile["packs"]
    enabled = [row["id"] for row in order if row["enabled"]]
    both = [row["id"] for row in order]
    actual = [prices[ids[-1]] for ids in (enabled, both, both[::-1])]
    if actual != [75, 50, 75]:
        raise ValueError(actual)
    print(f"{len(docs)} valid documents, {len(invalid)} rejected cases. Initial, enabled, reversed: {actual}")

    if args.output:
        args.output.mkdir(parents=True, exist_ok=False)
        for name, data in archives.items():
            (args.output / name).write_bytes(data)
        for name in ("catalog", "profile"):
            (args.output / (name + ".json")).write_text(
                json.dumps(docs[name], indent=2, ensure_ascii=False) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()
