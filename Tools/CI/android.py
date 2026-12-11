#!/usr/bin/env python3
# Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
# See LICENSE file in the project root for license information.

"""Prepare and verify Android Mono PR builds without changing release settings."""

import argparse
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import zipfile


def mono_settings(text):
    backend = re.compile(r"(^  scriptingBackend:\n)((?:    [^\n]*\n)*)", re.M)
    matches = list(backend.finditer(text))
    if len(matches) != 1:
        raise ValueError("Expected exactly one scriptingBackend mapping")
    entries, count = re.subn(r"^    Android: [0-9]+$", "    Android: 0", matches[0][2], flags=re.M)
    if count != 1:
        raise ValueError("Expected exactly one Android scripting backend")
    text = text[:matches[0].start(2)] + entries + text[matches[0].end(2):]
    text, count = re.subn(r"^  AndroidTargetArchitectures: [0-9]+$",
                          "  AndroidTargetArchitectures: 1", text, flags=re.M)
    if count != 1:
        raise ValueError("Expected exactly one AndroidTargetArchitectures setting")
    return text


def prepare():
    path = Path("ProjectSettings/ProjectSettings.asset")
    raw = path.read_bytes()
    newline = "\r\n" if b"\r\n" in raw else "\n"
    text = raw.decode("utf-8-sig").replace("\r\n", "\n")
    result = mono_settings(text).replace("\n", newline)
    prefix = b"\xef\xbb\xbf" if raw.startswith(b"\xef\xbb\xbf") else b""
    path.write_bytes(prefix + result.encode("utf-8"))
    print("Android PR build: Mono / ARMv7. Release configuration is applied separately by ContinuousReleaseBuild.")


def ensure_space(minimum_gib=40):
    workspace = Path(os.getenv("GITHUB_WORKSPACE", "."))
    minimum = minimum_gib * 1024**3

    def free():
        value = shutil.disk_usage(workspace).free
        print(f"Available build disk: {value / 1024**3:.1f} GiB (required: {minimum_gib} GiB)", flush=True)
        return value

    if free() >= minimum:
        print("Skipping disk cleanup: sufficient space.")
        return
    if sys.platform != "linux" or os.getenv("GITHUB_ACTIONS") != "true":
        raise RuntimeError("Automatic disk cleanup is limited to Linux GitHub Actions runners")
    # Android builds run inside the Unity image; these host SDKs are not used.
    for path in ("/usr/share/dotnet", "/opt/ghc", "/opt/hostedtoolcache/CodeQL", "/usr/local/lib/android/sdk"):
        subprocess.run(["sudo", "rm", "-rf", "--", path], check=True)
        if free() >= minimum:
            return
    raise RuntimeError("Not enough disk space for the Unity Android image and build cache")


def verify(path):
    with zipfile.ZipFile(path) as apk:
        names = set(apk.namelist())
    native = {name for name in names if re.fullmatch(r"lib/[^/]+/[^/]+\.so", name)}
    architectures = {name.split("/")[1] for name in native}
    if architectures != {"armeabi-v7a"}:
        raise ValueError(f"Mono PR APK must contain only ARMv7 libraries, found: {sorted(architectures)}")
    required = {"lib/armeabi-v7a/libunity.so", "lib/armeabi-v7a/libmonobdwgc-2.0.so"}
    if not required <= names or any(name.endswith("/libil2cpp.so") for name in names):
        raise ValueError("Expected a Mono APK with libunity and Mono runtime, without libil2cpp")
    print(f"Verified Mono / ARMv7 APK: {path}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("prepare")
    space = commands.add_parser("ensure-space")
    space.add_argument("--minimum-gib", type=int, default=40)
    apk = commands.add_parser("verify")
    apk.add_argument("apk", type=Path)
    args = parser.parse_args()
    if args.command == "prepare":
        prepare()
    elif args.command == "ensure-space":
        if args.minimum_gib <= 0:
            parser.error("minimum-gib must be positive")
        ensure_space(args.minimum_gib)
    elif args.command == "verify":
        verify(args.apk)


if __name__ == "__main__":
    main()
