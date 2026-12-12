#!/usr/bin/env python3
# Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
# See LICENSE file in the project root for license information.

"""Small, dependency-free cache diagnostics for hosted CI jobs."""

import json
import os
from pathlib import Path
import re
import stat
import sys
import time


IMPORT_PATHS = (
    "Library/DataStore", "Library/Artifacts", "Library/ArtifactDB", "Library/SourceAssetDB",
    "Library/PackageCache", "Library/ScriptAssemblies",
)

IMPORT_EXCLUDES = (
    "Library/DataStore/uds.lock", "Library/DataStore/uds.db-lock", "Library/DataStore/Temp",
)


def editor_version():
    text = Path("ProjectSettings/ProjectVersion.txt").read_text(encoding="utf-8")
    match = re.search(r"^m_EditorVersion: ([0-9]+\.[0-9]+\.[0-9]+[a-z][0-9]+)$", text, re.M)
    if not match:
        raise ValueError("Missing or invalid Unity editor version")
    return match[1]


def editor_root():
    return Path("/Applications/Unity/Hub/Editor") / editor_version()


def editor_valid(root):
    executable = root / "Unity.app/Contents/MacOS/Unity"
    universal = root / "PlaybackEngines/MacStandaloneSupport/Variations/macos_x64arm64_player_nondevelopment_il2cpp"
    if not executable.is_file() or not os.access(executable, os.X_OK) or not universal.is_dir():
        return False
    # Incomplete or unreadable installations must not bypass GameCI installation.
    def unreadable(error):
        raise error

    try:
        for directory, _, files in os.walk(root, onerror=unreadable):
            if not os.access(directory, os.R_OK | os.X_OK):
                return False
            for name in files:
                path = Path(directory) / name
                # Cache archives store links themselves; optional dangling links are not unreadable files.
                if not path.is_symlink() and not os.access(path, os.R_OK):
                    return False
    except OSError:
        return False
    return True


def directory_bytes(root, excludes=()):
    excluded = {Path(name) for name in excludes}
    total = 0
    if root in excluded or not root.exists():
        return 0
    if root.is_file():
        return root.stat().st_size
    for directory, children, files in os.walk(root):
        children[:] = [name for name in children if Path(directory) / name not in excluded]
        for name in files:
            path = Path(directory) / name
            if path in excluded:
                continue
            try:
                info = path.lstat()
                if stat.S_ISREG(info.st_mode):
                    total += info.st_size
            except OSError:
                pass
    return total


def state_file():
    return Path(os.environ["RUNNER_TEMP"]) / "pal3-cache-timings.json"


def mark(label):
    path = state_file()
    data = json.loads(path.read_text()) if path.exists() else []
    data.append({"label": label, "time": time.time()})
    path.write_text(json.dumps(data), encoding="utf-8")


def cache_status(outcome, exact, matched):
    if outcome != "success":
        return outcome or "not run"
    if exact == "true":
        return "exact hit"
    return "prefix hit" if matched else "miss"


def report():
    lines = ["### Cache and build timings", "", "| Cache | Restore result | Save result |", "| --- | --- | --- |"]
    for kind in ("LIBRARY", "EDITOR", "INSTALLERS", "NUGET"):
        prefix = "CACHE_" + kind + "_"
        if prefix + "OUTCOME" in os.environ:
            status = cache_status(os.getenv(prefix + "OUTCOME"), os.getenv(prefix + "EXACT"),
                                  os.getenv(prefix + "MATCHED"))
            if kind == "EDITOR" and os.getenv("CACHE_EDITOR_VALID") == "false" and status == "exact hit":
                status = "exact hit discarded (incomplete installation)"
            lines.append(f"| {kind.lower()} | {status} | {os.getenv(prefix + 'SAVE') or 'not run'} |")
    lines.extend(["", "| Phase | Seconds |", "| --- | ---: |"])
    path = state_file()
    stages = json.loads(path.read_text()) if path.exists() else []
    stages.append({"label": "end", "time": time.time()})
    for start, end in zip(stages, stages[1:]):
        lines.append(f"| {start['label']} | {max(0, end['time'] - start['time']):.1f} |")
    for label, variable in (("Windows installer preparation", "INSTALLER_PREP_SECONDS"),
                            ("Windows editor installation", "EDITOR_INSTALL_SECONDS")):
        if os.getenv(variable):
            lines.append(f"| {label} (within Unity phase) | {float(os.environ[variable]):.1f} |")
    if os.getenv("CACHE_LIBRARY_SCOPE") == "full":
        size = directory_bytes(Path("Library"))
        lines.extend(["", f"Full Library cache on disk: **{size / 1024**2:.1f} MiB**."])
    elif "CACHE_LIBRARY_OUTCOME" in os.environ:
        size = sum(directory_bytes(Path(name), IMPORT_EXCLUDES) for name in IMPORT_PATHS)
        lines.extend(["", f"Import cache subset on disk: **{size / 1024**2:.1f} MiB**."])
    if "CACHE_NUGET_OUTCOME" in os.environ:
        size = directory_bytes(Path.home() / ".nuget/packages")
        lines.extend(["", f"NuGet packages on disk: **{size / 1024**2:.1f} MiB**."])
    if sys.platform == "darwin" and editor_root().exists():
        lines.append(f"Unity installation on disk: **{directory_bytes(editor_root()) / 1024**2:.1f} MiB**.")
    if os.getenv("INSTALLER_BYTES"):
        lines.append(f"Unity installers before cleanup: **{int(os.environ['INSTALLER_BYTES']) / 1024**2:.1f} MiB**.")
    lines.extend(["", "Sizes are uncompressed; cache upload/restore overhead and eviction affect net savings.",
                  "The Unity phase includes GameCI image pull/editor setup, activation and build when applicable."])
    with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf-8") as summary:
        summary.write("\n".join(lines) + "\n")


def main():
    command = sys.argv[1]
    if command == "context":
        with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
            output.write(f"unity_version={editor_version()}\n")
    elif command == "check-editor":
        valid = editor_valid(editor_root())
        with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
            output.write(f"valid={str(valid).lower()}\n")
        sys.exit(0 if valid else 1)
    elif command == "mark":
        mark(sys.argv[2])
    elif command == "report":
        report()
    else:
        raise ValueError(f"Unknown command: {command}")


if __name__ == "__main__":
    main()
