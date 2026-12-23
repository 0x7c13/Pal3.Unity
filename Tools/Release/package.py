import argparse
import base64
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import re
import struct
import subprocess
import tempfile
import zipfile


GAMES = ("PAL3", "PAL3A")
PLATFORMS = ("Windows_x64", "Windows_arm64", "Linux_x86_x64", "macOS_universal", "Android")
SETTINGS = Path("ProjectSettings/ProjectSettings.asset")
ANDROID_ALIAS = "pal3-distribution"
ANDROID_CERTIFICATE = "73a51e5211f29834e6ae7e093cf0c9f583339a47d6cb9e2ca14d1f1a0c1abec9"
PRIVATE_EXTENSIONS = {".cpk", ".bik", ".webm"}
DEBUG_EXTENSIONS = {".pdb", ".mdb"}


def require(condition, message):
    if not condition:
        raise SystemExit(message)


def sha256(path):
    digest = hashlib.sha256()
    with path.open("rb") as content:
        while chunk := content.read(1024 * 1024):
            digest.update(chunk)
    return digest.hexdigest()


def command(*args, capture=False):
    try:
        return subprocess.run(args, stdout=subprocess.PIPE if capture else None, check=True).stdout
    except subprocess.CalledProcessError as error:
        raise SystemExit(f"{Path(args[0]).name} failed with exit code {error.returncode}.") from None


def secret_file(directory, name, secret):
    encoded = os.getenv(secret)
    require(encoded, f"Missing GitHub Actions secret: {secret}")
    path = directory / name
    path.touch(mode=0o600, exist_ok=False)
    path.write_bytes(base64.b64decode(encoded, validate=True))
    return path


def parse_version(version):
    match = re.fullmatch(r"(0|[1-9][0-9]*)\.(0|[1-9][0-9]?)(?:\.([1-9][0-9]{0,2}))?", version)
    return tuple(int(part or 0) for part in match.groups()) if match else None


def version_code(version, published_tags=()):
    parsed = parse_version(version)
    require(parsed, "Version must use MAJOR.MINOR or MAJOR.MINOR.PATCH, for example 0.84 or 0.84.1.")
    for release in published_tags:
        tag = release["tagName"]
        previous = parse_version(tag.removeprefix("v"))
        require(previous is None or previous < parsed, f"Release {version} must be newer than published {tag}.")
    major, minor, patch = parsed
    code = major * 100_000 + minor * 1_000 + patch
    baseline = int(re.search(r"^  AndroidBundleVersionCode: (\d+)$", SETTINGS.read_text(), re.M)[1])
    require(baseline <= code <= 2_100_000_000, f"Android versionCode must be at least {baseline} and at most 2100000000.")
    return code


def check_builtin_packs(game, root=Path("Mods")):
    folder = root / game
    index = json.loads((folder / "index.json").read_text(encoding="utf-8"))
    files = {path.name for path in folder.glob("*.pal3pack")}
    require(isinstance(index, dict) and index and files == {f"{key}.pal3pack" for key in index},
            f"{folder}: package files do not match the index.")
    checksums = []
    for key, info in index.items():
        path = folder / f"{key}.pal3pack"
        digest = sha256(path)
        require(info["hash"] == digest, f"{path}: SHA-256 differs from the index.")
        checksums.append(f"{digest}  {path.name}")
        with zipfile.ZipFile(path) as archive:
            manifest = json.loads(archive.read("manifest.json"))
        require(manifest["id"] == key and manifest["games"] == [game] and info["universal"] is False,
                f"{path}: expected {key} for {game} only.")
        entries = [{"target": entry["target"], "mode": entry.get("mode", "replace")}
                   for entry in manifest["entries"]]
        metadata = ("version", "title", "description")
        require(all(manifest[field] == info[field] for field in metadata) and entries == info["entries"],
                f"{path}: metadata or entries differ from the index.")
        print(f"{game} {key} {info['version']} {digest}")
    require(checksums == (folder / "SHA256SUMS").read_text(encoding="utf-8").splitlines(),
            f"{folder}: SHA256SUMS differs from the package set.")


def prepare(game):
    text = SETTINGS.read_text(encoding="utf-8")
    require(re.search(r"^  productName: PAL3$", text, re.M), "Release checkout must be committed as PAL3.")
    if game == "PAL3A":
        icons = [Path(f"Assets/Settings/AppIcons/game-icon-{variant}.png.meta") for variant in GAMES]
        pal3_icon, pal3a_icon = [re.search(r"^guid: (\w+)$", icon.read_text(encoding="utf-8-sig"), re.M)[1]
                                for icon in icons]
        text = re.sub(r"\bPAL3\b", "PAL3A", text).replace(pal3_icon, pal3a_icon)
        SETTINGS.write_text(text, encoding="utf-8")


def check_content(names):
    for name in names:
        path = PurePosixPath(name)
        require(path.suffix.lower() not in PRIVATE_EXTENSIONS | DEBUG_EXTENSIONS and
                "StreamingAssets" not in path.parts and "BackUpThisFolder" not in name,
                f"Unexpected file in release: {name}")


def package_android(source, archive, game, version, work):
    for secret in ("ANDROID_STORE_PASSWORD", "ANDROID_KEY_PASSWORD"):
        require(os.getenv(secret), f"Missing GitHub Actions secret: {secret}")
    tools = Path(os.environ["ANDROID_HOME"]) / "build-tools" / "36.0.0"
    keystore = secret_file(work, "release.jks", "ANDROID_KEYSTORE_BASE64")
    certificate = command("keytool", "-exportcert", "-alias", ANDROID_ALIAS, "-keystore", keystore,
                          "-storepass:env", "ANDROID_STORE_PASSWORD", capture=True)
    require(hashlib.sha256(certificate).hexdigest() == ANDROID_CERTIFICATE, "Android keystore certificate mismatch.")

    aligned = work / "aligned.apk"
    signed = work / archive.with_suffix(".apk").name
    command(tools / "zipalign", "-f", "-P", "16", "4", source, aligned)
    command(tools / "apksigner", "sign", "--ks", keystore, "--ks-key-alias", ANDROID_ALIAS,
            "--ks-pass", "env:ANDROID_STORE_PASSWORD", "--key-pass", "env:ANDROID_KEY_PASSWORD",
            "--out", signed, aligned)
    signature = command(tools / "apksigner", "verify", "--print-certs", signed, capture=True).decode()
    digests = re.findall(r"^Signer #\d+ certificate SHA-256 digest: ([a-fA-F0-9]+)$", signature, re.M)
    require([digest.lower() for digest in digests] == [ANDROID_CERTIFICATE], "Final APK signing identity mismatch.")
    command(tools / "zipalign", "-c", "-P", "16", "4", signed)

    badging = command(tools / "aapt", "dump", "badging", signed, capture=True).decode()
    package = re.search(r"^package: name='([^']+)' versionCode='([^']+)' versionName='([^']+)'", badging, re.M)
    require(package and package.groups() == (f"com.Jackil.{game}", str(version_code(version)), version),
            "Final APK has the wrong application ID or version.")
    require("application-debuggable" not in badging, "Debuggable Android package.")

    with zipfile.ZipFile(signed) as apk:
        names = apk.namelist()
        check_content(names)
        libraries = {name for name in names if re.fullmatch(r"lib/[^/]+/[^/]+\.so", name)}
        expected = {"armeabi-v7a", "arm64-v8a"}
        require({name.split("/")[1] for name in libraries} == expected, "Expected exactly ARMv7 and ARM64.")
        for abi in expected:
            for lib in ("libunity.so", "libil2cpp.so"):
                require(f"lib/{abi}/{lib}" in libraries, f"Missing {abi}/{lib}.")

    with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as release:
        release.write(signed, signed.name)
        release.write("LICENSE")
        release.writestr("安装说明.txt", f"{game} {version}\n\n解压后安装 {signed.name}，支持 ARMv7 和 ARM64。\n"
                         "首次启动时请选择对应作品的原版数据目录，本包不含原版游戏数据。\n")
    with zipfile.ZipFile(archive) as release, release.open(signed.name) as packaged_apk:
        require(hashlib.file_digest(packaged_apk, "sha256").hexdigest() == sha256(signed), "APK changed in ZIP.")


def machine_type(path):
    with path.open("rb") as binary:
        header = binary.read(64)
        if header.startswith(b"MZ"):
            binary.seek(struct.unpack_from("<I", header, 0x3C)[0])
            require(binary.read(4) == b"PE\0\0", f"Invalid PE header: {path}")
            return struct.unpack("<H", binary.read(2))[0]
        require(header.startswith(b"\x7fELF\x02\x01"), f"Expected a 64-bit little-endian ELF: {path}")
        return struct.unpack_from("<H", header, 18)[0]


def package_desktop(source, archive, game, platform):
    if platform == "Linux_x86_x64":
        expected = 62
        binaries = (f"{game}.x86_64", "UnityPlayer.so", "GameAssembly.so")
        require(os.access(source / binaries[0], os.X_OK), "The Linux player must be executable.")
    else:
        expected = 0xAA64 if platform == "Windows_arm64" else 0x8664
        binaries = (f"{game}.exe", "UnityPlayer.dll", "GameAssembly.dll")

    data = source / f"{game}_Data"
    metadata = data / "il2cpp_data/Metadata/global-metadata.dat"
    require(metadata.is_file() and metadata.stat().st_size > 0, f"Missing IL2CPP metadata for {platform}.")
    require(not (source / "MonoBleedingEdge").exists() and not (data / "Managed/Pal3.Game.dll").exists(),
            f"Unexpected Mono player files for {platform}.")
    for binary in binaries:
        require((source / binary).is_file(), f"Missing {platform} binary: {binary}.")
        require(machine_type(source / binary) == expected, f"Wrong {platform} architecture in {binary}.")
    with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as release:
        release.write("LICENSE", f"{archive.stem}/LICENSE")
        for path in sorted(source.rglob("*")):
            relative = path.relative_to(source)
            if relative == Path("LICENSE"):
                continue
            if any("BackUpThisFolder" in part or "BurstDebugInformation" in part for part in relative.parts):
                continue
            if path.is_file() and path.suffix.lower() not in DEBUG_EXTENSIONS:
                check_content((relative.as_posix(),))
                release.write(path, f"{archive.stem}/{relative.as_posix()}")


def package(args):
    archive = Path("release-packages") / f"{args.game}_v{args.version}_{args.platform}.zip"
    archive.parent.mkdir(exist_ok=True)
    if args.platform == "Android":
        with tempfile.TemporaryDirectory(prefix="pal3-android-", dir=os.getenv("RUNNER_TEMP")) as temp:
            package_android(args.player / f"{args.game}.apk", archive, args.game, args.version, Path(temp))
    elif args.platform == "macOS_universal":
        from macos import package_macos

        app = args.player / f"{args.game}.app"
        require((app / "Contents/Frameworks/GameAssembly.dylib").is_file() and
                (app / "Contents/Resources/Data/il2cpp_data/Metadata/global-metadata.dat").is_file(),
                "Missing macOS IL2CPP player files.")
        package_macos(app, archive, args.game, args.version)
    else:
        package_desktop(args.player, archive, args.game, args.platform)

    with zipfile.ZipFile(archive) as release:
        require(release.testzip() is None, f"Bad ZIP: {archive}")
        check_content(release.namelist())


def checksums(directory, version):
    expected = {f"{game}_v{version}_{platform}.zip" for game in GAMES for platform in PLATFORMS}
    actual = {path.name for path in directory.glob("*.zip")}
    require(expected == actual, f"Unexpected release assets. Missing: {expected - actual}. Extra: {actual - expected}.")
    lines = [f"{sha256(directory / name)}  {name}\n" for name in sorted(expected)]
    (directory / "SHA256SUMS.txt").write_text("".join(lines), encoding="ascii", newline="\n")


def main():
    parser = argparse.ArgumentParser()
    sub = parser.add_subparsers(dest="command", required=True)
    version = sub.add_parser("version-code")
    version.add_argument("version")
    version.add_argument("--published-tags", type=json.loads, default=[])
    sub.add_parser("check-packs")
    sub.add_parser("prepare").add_argument("game", choices=GAMES)
    pack = sub.add_parser("package")
    pack.add_argument("game", choices=GAMES)
    pack.add_argument("platform", choices=PLATFORMS)
    pack.add_argument("version")
    pack.add_argument("player", type=Path)
    sums = sub.add_parser("checksums")
    sums.add_argument("directory", type=Path)
    sums.add_argument("version")
    args = parser.parse_args()

    if args.command == "check-packs":
        for game in GAMES:
            check_builtin_packs(game)
    elif args.command == "prepare":
        prepare(args.game)
    elif args.command == "version-code":
        print(version_code(args.version, args.published_tags))
    else:
        version_code(args.version)
        if args.command == "checksums":
            checksums(args.directory, args.version)
        else:
            package(args)


if __name__ == "__main__":
    main()
