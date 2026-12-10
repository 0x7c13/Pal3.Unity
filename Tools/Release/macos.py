from datetime import datetime, timezone
import os
from pathlib import Path
import plistlib
import re
import secrets
import shlex
import shutil
import subprocess
import tempfile

from package import check_content, command, require, secret_file


TEAM = "4997CKN8MT"
DEVELOPER_ID = f"Developer ID Application: JIAQI LIU ({TEAM})"
ARCHITECTURES = {"arm64", "x86_64"}
MACHO_SIGNATURES = {bytes.fromhex(magic) for magic in
                    ("cffaedfe", "cefaedfe", "feedfacf", "feedface", "cafebabe", "cafebabf", "bebafeca", "bfbafeca")}


def write_plist(path, value):
    path.write_bytes(plistlib.dumps(value))


def verify_app(app, game, version):
    info = plistlib.loads((app / "Contents/Info.plist").read_bytes())
    require(info["CFBundleIdentifier"] == f"com.Jackil.{game}" and
            info["CFBundleShortVersionString"] == version and info["CFBundleVersion"] == version,
            "macOS app identity or version mismatch.")
    command("codesign", "--verify", "--deep", "--strict", app)
    signature = subprocess.check_output(["codesign", "-dv", "--verbose=4", app], stderr=subprocess.STDOUT, text=True)
    require(f"Authority={DEVELOPER_ID}" in signature.splitlines() and
            f"TeamIdentifier={TEAM}" in signature.splitlines(), "Unexpected Developer ID signing identity.")
    command("xcrun", "stapler", "validate", app)
    command("spctl", "--assess", "--type", "execute", "--verbose=2", app)
    executable = app / "Contents/MacOS" / info["CFBundleExecutable"]
    require(executable.is_file(), "Missing macOS executable.")
    for path in app.rglob("*"):
        if path.is_file():
            with path.open("rb") as binary:
                magic = binary.read(4)
            if path == executable or magic in MACHO_SIGNATURES:
                architectures = command("lipo", "-archs", path, capture=True).decode().split()
                require(set(architectures) == ARCHITECTURES, f"Not Universal: {path}")


def notarize(source, work, game):
    for secret in ("APPLE_ASC_KEY_ID", "APPLE_ASC_ISSUER_ID", "MACOS_DEVELOPMENT_P12_PASSWORD"):
        require(os.getenv(secret), f"Missing GitHub Actions secret: {secret}")
    key = secret_file(work, "AuthKey.p8", "APPLE_ASC_KEY_BASE64")
    auth = (os.environ["APPLE_ASC_KEY_ID"], os.environ["APPLE_ASC_ISSUER_ID"])
    certificate = secret_file(work, "development.p12", "MACOS_DEVELOPMENT_P12_BASE64")
    keychain = work / "signing.keychain-db"
    password = secrets.token_hex(32)
    search_list = shlex.split(command("security", "list-keychains", "-d", "user", capture=True).decode())
    command("security", "create-keychain", "-p", password, keychain)
    try:
        command("security", "set-keychain-settings", "-lut", "7200", keychain)
        command("security", "unlock-keychain", "-p", password, keychain)
        command("security", "list-keychains", "-d", "user", "-s", keychain, *search_list)
        command("security", "import", certificate, "-k", keychain,
                "-P", os.environ["MACOS_DEVELOPMENT_P12_PASSWORD"], "-T", "/usr/bin/codesign")
        command("security", "set-key-partition-list", "-S", "apple-tool:,apple:,codesign:", "-s", "-k", password, keychain)
        identities = command("security", "find-identity", "-v", "-p", "codesigning", keychain, capture=True).decode()
        development = re.findall(r'^\s*\d+\)\s+([A-Fa-f0-9]{40}) "(Apple Development: [^"]+)"$', identities, re.M)
        require(len(development) == 1, "The archive requires one valid Apple Development signing identity.")
        identity, identity_name = development[0]

        archive = work / f"{game}.xcarchive"
        app = archive / "Products/Applications" / source.name
        app.parent.mkdir(parents=True)
        command("ditto", source, app)
        entitlement_path = work / "entitlements.plist"
        write_plist(entitlement_path, {f"com.apple.security.cs.{flag}": True for flag in
                                      ("allow-jit", "allow-unsigned-executable-memory", "disable-library-validation")})
        command("codesign", "--force", "--deep", "--options", "runtime", "--entitlements", entitlement_path,
                "--keychain", keychain, "--sign", identity, app)

        info = plistlib.loads((app / "Contents/Info.plist").read_bytes())
        write_plist(archive / "Info.plist", {
            "ArchiveVersion": 2,
            "CreationDate": datetime.now(timezone.utc).replace(tzinfo=None),
            "Name": game,
            "SchemeName": game,
            "ApplicationProperties": {
                "ApplicationPath": f"Applications/{app.name}", "Architectures": sorted(ARCHITECTURES),
                "CFBundleIdentifier": info["CFBundleIdentifier"], "CFBundleVersion": info["CFBundleVersion"],
                "CFBundleShortVersionString": info["CFBundleShortVersionString"],
                "SigningIdentity": identity_name, "Team": TEAM,
            },
        })
        options = work / "export.plist"
        write_plist(options, {"method": "developer-id", "destination": "export", "teamID": TEAM,
                              "signingStyle": "automatic"})
        exported = work / "exported"
        command("xcodebuild", "-exportArchive", "-archivePath", archive, "-exportPath", exported,
                "-exportOptionsPlist", options, "-allowProvisioningUpdates", "-authenticationKeyPath", key,
                "-authenticationKeyID", auth[0], "-authenticationKeyIssuerID", auth[1])
    finally:
        command("security", "list-keychains", "-d", "user", "-s", *search_list)
        command("security", "delete-keychain", keychain)

    app = exported / source.name
    submission = work / "submission.zip"
    command("ditto", "-c", "-k", "--keepParent", app, submission)
    result_path = work / "notary.plist"
    with result_path.open("wb") as result:
        subprocess.run(["xcrun", "notarytool", "submit", submission, "--key", key, "--key-id", auth[0],
                        "--issuer", auth[1], "--wait", "--timeout", "1h", "--output-format", "plist"],
                       stdout=result, check=True)
    result = plistlib.loads(result_path.read_bytes())
    print(f"Apple notarization: {result['status']} (submission {result['id']})", flush=True)
    require(result["status"] == "Accepted", "Apple notarization did not accept the app.")
    command("xcrun", "stapler", "staple", app)
    return app


def package_macos(source, destination, game, version):
    with tempfile.TemporaryDirectory(prefix="pal3-macos-", dir=os.getenv("RUNNER_TEMP")) as directory:
        work = Path(directory)
        app = notarize(source, work, game)
        stage = work / destination.stem
        stage.mkdir()
        command("ditto", app, stage / app.name)
        shutil.copyfile("LICENSE", stage / "LICENSE")
        check_content(path.relative_to(stage).as_posix() for path in stage.rglob("*"))
        command("ditto", "-c", "-k", "--sequesterRsrc", "--keepParent", stage, destination)
        # Verify the delivered app after extracting its bundle metadata.
        extracted = work / "roundtrip"
        command("ditto", "-x", "-k", destination, extracted)
        verify_app(extracted / stage.name / app.name, game, version)
