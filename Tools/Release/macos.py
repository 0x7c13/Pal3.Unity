import hashlib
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
DEVELOPER_ID_SHA256 = "4e5b90c26e8f9640e543417bcdfda8e8a63594481f053c84edb3ed0535c2d6db"
ARCHITECTURES = {"arm64", "x86_64"}
MACHO_SIGNATURES = {bytes.fromhex(magic) for magic in
                    ("cffaedfe", "cefaedfe", "feedfacf", "feedface", "cafebabe", "cafebabf", "bebafeca", "bfbafeca")}


def write_plist(path, value):
    path.write_bytes(plistlib.dumps(value))


def macho_files(app):
    for path in app.rglob("*"):
        if path.is_file() and not path.is_symlink():
            with path.open("rb") as binary:
                if binary.read(4) in MACHO_SIGNATURES:
                    yield path


def verify_signature(app, game):
    # Both v0.83 apps accept an Apple Developer ID Application certificate for this team and bundle ID.
    requirement = (f'anchor apple generic and identifier "com.Jackil.{game}" and '
                   'certificate 1[field.1.2.840.113635.100.6.2.6] exists and '
                   'certificate leaf[field.1.2.840.113635.100.6.1.13] exists and '
                   f'certificate leaf[subject.OU] = "{TEAM}"')
    command("codesign", "--verify", "--deep", "--strict", f"-R={requirement}", app)
    signature = subprocess.check_output(["codesign", "-dv", "--verbose=4", app], stderr=subprocess.STDOUT, text=True)
    require(f"Authority={DEVELOPER_ID}" in signature.splitlines() and
            f"TeamIdentifier={TEAM}" in signature.splitlines(), "Unexpected Developer ID signing identity.")


def verify_app(app, game, version):
    info = plistlib.loads((app / "Contents/Info.plist").read_bytes())
    require(info["CFBundleIdentifier"] == f"com.Jackil.{game}" and
            info["CFBundleShortVersionString"] == version and info["CFBundleVersion"] == version,
            "macOS app identity or version mismatch.")
    verify_signature(app, game)
    command("xcrun", "stapler", "validate", app)
    command("spctl", "--assess", "--type", "execute", "--verbose=2", app)
    executable = app / "Contents/MacOS" / info["CFBundleExecutable"]
    require(executable.is_file(), "Missing macOS executable.")
    for path in sorted({executable, *macho_files(app)}):
        architectures = command("lipo", "-archs", path, capture=True).decode().split()
        require(set(architectures) == ARCHITECTURES, f"Not Universal: {path}")


def sign_app(source, work, game):
    certificate = secret_file(work, "developer-id.p12", "MACOS_DEVELOPER_ID_P12_BASE64")
    keychain = work / "signing.keychain-db"
    password = secrets.token_hex(32)
    search_list = shlex.split(command("security", "list-keychains", "-d", "user", capture=True).decode())
    command("security", "create-keychain", "-p", password, keychain)
    try:
        command("security", "set-keychain-settings", "-lut", "7200", keychain)
        command("security", "unlock-keychain", "-p", password, keychain)
        command("security", "list-keychains", "-d", "user", "-s", keychain, *search_list)
        command("security", "import", certificate, "-k", keychain,
                "-P", os.environ["MACOS_DEVELOPER_ID_P12_PASSWORD"], "-T", "/usr/bin/codesign")
        command("security", "set-key-partition-list", "-S", "apple-tool:,apple:,codesign:", "-s", "-k", password,
                keychain, capture=True)
        pem = command("security", "find-certificate", "-c", DEVELOPER_ID, "-p", keychain, capture=True)
        leaf = subprocess.run(["openssl", "x509", "-outform", "DER"], input=pem,
                              stdout=subprocess.PIPE, check=True).stdout
        require(hashlib.sha256(leaf).hexdigest() == DEVELOPER_ID_SHA256, "Unexpected Developer ID certificate fingerprint.")
        identity = hashlib.sha1(leaf).hexdigest().upper()
        identities = command("security", "find-identity", "-v", "-p", "codesigning", keychain, capture=True).decode()
        require(re.search(rf'^\s*\d+\)\s+{identity} "{re.escape(DEVELOPER_ID)}"$', identities, re.M),
                "The Developer ID keychain identity is missing or untrusted.")

        app = work / source.name
        command("ditto", source, app)
        info = plistlib.loads((app / "Contents/Info.plist").read_bytes())
        require(info["CFBundleIdentifier"] == f"com.Jackil.{game}", "Unexpected bundle identifier before signing.")
        executable = app / "Contents/MacOS" / info["CFBundleExecutable"]
        entitlement_path = work / "entitlements.plist"
        write_plist(entitlement_path, {f"com.apple.security.cs.{flag}": True for flag in
                                      ("allow-jit", "allow-unsigned-executable-memory", "disable-library-validation")})
        sign = ("codesign", "--force", "--timestamp", "--options", "runtime", "--keychain", keychain, "--sign", identity)
        for binary in sorted(macho_files(app)):
            if binary != executable:
                command(*sign, binary)
        bundles = (path for path in app.rglob("*") if path.is_dir() and not path.is_symlink() and
                   path.suffix in {".app", ".bundle", ".framework", ".xpc"})
        for bundle in sorted(bundles, key=lambda path: len(path.parts), reverse=True):
            command(*sign, bundle)
        command(*sign, "--entitlements", entitlement_path, app)
        verify_signature(app, game)
        return app
    finally:
        command("security", "list-keychains", "-d", "user", "-s", *search_list)
        command("security", "delete-keychain", keychain)


def notarize(source, work, game):
    for secret in ("APPLE_ASC_KEY_ID", "APPLE_ASC_ISSUER_ID", "MACOS_DEVELOPER_ID_P12_PASSWORD"):
        require(os.getenv(secret), f"Missing GitHub Actions secret: {secret}")
    key = secret_file(work, "AuthKey.p8", "APPLE_ASC_KEY_BASE64")
    auth = (os.environ["APPLE_ASC_KEY_ID"], os.environ["APPLE_ASC_ISSUER_ID"])
    app = sign_app(source, work, game)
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
