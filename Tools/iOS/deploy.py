#!/usr/bin/env python3
# Copyright (c) 2026, Jiaqi (0x7c13) Liu. See LICENSE in the project root.
"""Build and update the two iOS apps without editing the source project."""

import argparse
import contextlib
from datetime import datetime, timezone
import fcntl
import hashlib
import json
import os
from pathlib import Path
import plistlib
import re
import shlex
import shutil
import subprocess
import sys
import time


REPO = Path(__file__).resolve().parents[2]
DEFAULT_CACHE = REPO.parent / "workspace" / "Deployment" / "auto-ios"
HELPER = Path("Assets/Editor/Pal3LocalIosDeploy.cs")
VARIANTS = ("PAL3", "PAL3A")
PROJECT_FOLDERS = ("Assets", "Packages", "ProjectSettings", "Mods")
GENERATED_PACKS = Path("Assets/Resources/Pal3Packs")


class DeployError(RuntimeError):
    pass


def say(message):
    print(message, flush=True)


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8"))


def write_json(path, value):
    temporary = path.with_suffix(path.suffix + ".tmp")
    temporary.write_text(json.dumps(value, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    temporary.replace(path)


def digest(path):
    with path.open("rb") as stream:
        h = hashlib.sha256()
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            h.update(chunk)
        return h.hexdigest()


def settings(repo):
    text = (repo / "ProjectSettings/ProjectSettings.asset").read_text(encoding="utf-8-sig")

    def scalar(name):
        match = re.search(r"^  " + re.escape(name) + r":[ \t]*([^\r\n]*)", text, re.MULTILINE)
        if not match:
            raise DeployError("ProjectSettings 缺少 " + name)
        return match.group(1).strip().strip("\"'")

    identifiers = re.search(r"^  applicationIdentifier:\s*\n((?:    [^\n]*\n)+)", text, re.MULTILINE)
    match = re.search(r"^    iPhone:\s*(\S+)", identifiers.group(1), re.MULTILINE) if identifiers else None
    if not match or not re.search(r"\.PAL3A?$", match.group(1)):
        raise DeployError("无法识别当前 iOS bundle ID（应以 .PAL3 或 .PAL3A 结尾）。")
    return scalar("bundleVersion"), scalar("appleDeveloperTeamID"), match.group(1).rsplit(".", 1)[0]


def source_manifest(repo):
    """Include local shader/assets as well as uncommitted code; exclude original game data."""
    result = {}
    for folder in PROJECT_FOLDERS:
        for path in sorted((repo / folder).rglob("*")):
            rel = path.relative_to(repo)
            if ".DS_Store" in rel.parts or "StreamingAssets" in rel.parts:
                continue
            if rel == GENERATED_PACKS or GENERATED_PACKS in rel.parents or rel == GENERATED_PACKS.with_suffix(".meta"):
                continue
            if path.is_symlink():
                raise DeployError("构建输入包含符号链接，请先改为本地文件：" + str(path))
            if path.is_file():
                result[str(rel)] = digest(path)
    return result


def verify_source(repo, expected):
    if source_manifest(repo) != expected:
        raise DeployError("构建期间主工程文件发生变化，已停止；请保存修改后重新运行。")


def devicectl(*args):
    command = ["xcrun", "devicectl", *map(str, args), "--json-output", "-", "--quiet"]
    result = subprocess.run(command, capture_output=True, text=True)
    if result.returncode:
        raise DeployError(result.stderr.strip() or result.stdout.strip() or "devicectl 执行失败")
    data = json.loads(result.stdout)
    if data.get("info", {}).get("outcome") != "success":
        raise DeployError("devicectl 未返回 success。")
    return data["result"]


def connected_devices(data):
    result = []
    for device in data.get("devices", []):
        props = device.get("properties", {})
        # Xcode's new dictionaries omit some fields still supplied by the legacy ones.
        hardware = dict(device.get("hardwareProperties", {}))
        hardware.update(props.get("hardware", {}))
        connection = dict(device.get("connectionProperties", {}))
        connection.update(props.get("connection", {}))
        state = dict(device.get("deviceProperties", {}))
        state.update(props.get("state", {}))
        if hardware.get("reality") != "physical" or hardware.get("platform") != "iOS":
            continue
        if connection.get("state", connection.get("tunnelState")) != "connected":
            continue
        result.append({"id": hardware.get("udid") or device["identifier"],
                       "coreId": device["identifier"], "name": state.get("name", "iPhone")})
    return result


def choose_device(devices, requested=None):
    if requested:
        return next((d for d in devices if requested in (d["id"], d["coreId"], d["name"])), None)
    if len(devices) > 1:
        names = ", ".join(d["name"] + " (" + d["id"] + ")" for d in devices)
        raise DeployError("连接了多台设备，请用 --device 指定：" + names)
    return devices[0] if devices else None


def wait_device(requested=None, check=False):
    announced = False
    while True:
        device = choose_device(connected_devices(devicectl("list", "devices")), requested)
        if device:
            return device
        if check:
            raise DeployError("未检测到可用手机，请连接 USB、解锁并信任此电脑。")
        if not announced:
            say("等待手机连接，请解锁并信任此电脑；连接后会自动继续（Ctrl+C 退出）。")
            announced = True
        time.sleep(5)


def installed_apps(device):
    return {a["bundleIdentifier"]: a for a in
            devicectl("device", "info", "apps", "--device", device,
                      "--include-default-apps", "--search", "PAL3").get("apps", [])}


def next_build_number(last, apps):
    numbers = [int(last)]
    for app in apps.values():
        value = str(app.get("bundleVersion", "0"))
        if not re.fullmatch(r"\d+(?:\.\d+){0,2}", value):
            raise DeployError("无法递增已安装构建号：" + value)
        numbers.append(int(value.split(".")[0]))
    return str(max(numbers) + 1)


def documents(device, bundle):
    data = devicectl("device", "info", "files", "--device", device, "--domain-type",
                     "appDataContainer", "--domain-identifier", bundle, "--subdirectory", "Documents")
    files = data.get("files")
    if not isinstance(files, list):
        raise DeployError("无法读取应用 Documents 文件列表：" + bundle)
    return {f["relativePath"]: f["metadata"]["size"] for f in files
            if not f["resources"]["isDirectory"]}


def verify_documents(before, after):
    changed = [name for name, size in before.items() if after.get(name) != size]
    if changed:
        raise DeployError("安装后有文件缺失或大小变化，已停止后续安装：" + ", ".join(changed[:12]))


def prevent_downgrade(existing, app):
    def parts(value):
        if value is None or not re.fullmatch(r"\d+(?:\.\d+){0,2}", str(value)):
            raise DeployError("无法比较版本：" + str(value))
        values = tuple(int(x) for x in str(value).split("."))
        return values + (0,) * (3 - len(values))

    old_version, new_version = parts(existing.get("version")), parts(app.get("version"))
    if old_version > new_version or (old_version == new_version and
                                   parts(existing.get("bundleVersion")) > parts(app.get("build"))):
        raise DeployError("手机版本比缓存安装包新，请重新运行完整构建。")


@contextlib.contextmanager
def cache_lock(cache):
    cache.mkdir(parents=True, exist_ok=True)
    with (cache / "deploy.lock").open("a+") as lock:
        try:
            fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except BlockingIOError:
            raise DeployError("已有更新脚本正在使用该构建缓存。")
        yield


def ensure_project_idle(project):
    rows = subprocess.check_output(["ps", "-axo", "pid=,command="], text=True)
    for row in rows.splitlines():
        try:
            pid, command = row.strip().split(None, 1)
        except ValueError:
            continue
        # ps prints argv without shell quoting, including paths with spaces.
        # Read comm separately rather than reconstructing the executable with shlex.
        if not re.search(r"(?i)(?:^|\s)-projectpath\s+", command):
            continue
        try:
            executable = subprocess.check_output(["ps", "-p", pid, "-o", "comm="],
                                                 text=True, stderr=subprocess.DEVNULL).strip()
        except subprocess.CalledProcessError:
            # A process may exit after the initial snapshot.
            continue
        if Path(executable).name != "Unity":
            continue
        for match in re.finditer(r"(?i)(?:^|\s)-projectpath\s+", command):
            argument = command[match.end():]
            expected = str(project)
            if (argument == expected or argument.startswith(expected + " ") or
                    argument.startswith(expected + "\t")):
                raise DeployError(f"独立构建工程已被 Unity 占用（PID {pid}），请先关闭该工程。")
            try:
                first = shlex.split(argument)[0]
            except (ValueError, IndexError):
                continue
            if Path(first).resolve() == project:
                raise DeployError(f"独立构建工程已被 Unity 占用（PID {pid}），请先关闭该工程。")


class Runner:
    def __init__(self, run_dir):
        self.run_dir = run_dir
        self.steps = []

    def run(self, label, argv, env=None):
        log_path = self.run_dir / (label + ".log")
        say(label + " …")
        with log_path.open("w") as log:
            result = subprocess.run(list(map(str, argv)), stdout=log, stderr=subprocess.STDOUT, env=env)
        self.steps.append({"step": label, "exit": result.returncode, "log": str(log_path)})
        write_json(self.run_dir / "steps.json", self.steps)
        if result.returncode:
            raise DeployError(f"{label} 失败（{result.returncode}），日志：{log_path}")


def sync_project(repo, cache, runner, expected):
    project = cache / "UnityProject"
    marker = cache / "owner.json"
    owner = {"sourceProject": str(repo), "cacheFormat": 1}
    if marker.exists():
        if read_json(marker) != owner:
            raise DeployError("缓存不属于当前工程：" + str(cache))
    elif project.exists():
        raise DeployError("拒绝覆盖没有本工具标记的目录：" + str(project))
    else:
        write_json(marker, owner)
    project.mkdir(exist_ok=True)
    ensure_project_idle(project)
    if (repo / HELPER).exists():
        raise DeployError("主工程与工具的临时构建脚本重名：" + str(HELPER))
    for folder in PROJECT_FOLDERS:
        # Hide generated Resources on the sender only, so --delete also clears stale cached variants.
        generated = ["--filter=H /Resources/Pal3Packs", "--filter=H /Resources/Pal3Packs.meta"] if folder == "Assets" else []
        runner.run("sync-" + folder, ["rsync", "-a", "--checksum", "--delete", "--exclude=.DS_Store",
                                     "--exclude=/StreamingAssets", *generated, str(repo / folder) + "/",
                                     str(project / folder) + "/"])
    verify_source(repo, expected)
    if source_manifest(project) != expected:
        raise DeployError("独立工程与主工程的构建输入不一致。")
    helper = project / HELPER
    helper.parent.mkdir(exist_ok=True)
    shutil.copyfile(Path(__file__).with_name("LocalIosDeployment.cs.template"), helper)
    # StreamingAssets is intentionally empty; original data stays in the phone's Documents.
    streaming = project / "Assets/StreamingAssets"
    if streaming.is_symlink() or streaming.exists() and any(streaming.iterdir()):
        raise DeployError("独立工程 StreamingAssets 不为空，拒绝意外打包原版数据。")
    return project


def unity_run(runner, unity, project, label, method, env=None, ios=False):
    ensure_project_idle(project)
    args = [unity, "-batchmode", "-nographics", "-noaudio", "-quit", "-projectPath", project]
    if ios:
        args += ["-buildTarget", "iOS"]
    args += ["-executeMethod", method, "-logFile", runner.run_dir / (label + "-editor.log")]
    runner.run(label, args, env)


def signing_team(app):
    result = subprocess.run(["codesign", "--display", "--verbose=2", str(app)], capture_output=True, text=True)
    output = "\n".join(part for part in (result.stderr, result.stdout) if part)
    if result.returncode:
        raise DeployError(output.strip() or f"无法读取安装包签名信息：{app}")
    if re.search(r"(?m)^Signature=adhoc$", output) or re.search(r"(?m)^CodeDirectory\b.*\badhoc\b", output):
        raise DeployError("安装包为 ad-hoc 签名，拒绝安装。")
    matches = re.findall(r"(?m)^TeamIdentifier=(.*)$", output)
    if len(matches) != 1:
        raise DeployError("安装包缺少有效的 Apple 签名团队。")
    team = matches[0].strip()
    if team == "not set" or not re.fullmatch(r"[A-Z0-9]{10}", team):
        raise DeployError("安装包未绑定有效的 Apple 签名团队：" + (team or "空"))
    return team


def verify_app_signature(app, expected_team, runner, label):
    if not expected_team or not re.fullmatch(r"[A-Z0-9]{10}", expected_team):
        raise DeployError("目标 Apple 签名团队无效：" + str(expected_team))
    runner.run(label, ["codesign", "--verify", "--deep", "--strict", app])
    actual_team = signing_team(app)
    if actual_team != expected_team:
        raise DeployError(f"安装包实际签名团队（{actual_team}）与请求团队（{expected_team}）不符，请重新构建。")
    return actual_team


def verify_app(app, bundle, version, build):
    with (app / "Info.plist").open("rb") as stream:
        info = plistlib.load(stream)
    actual = (info.get("CFBundleIdentifier"), info.get("CFBundleShortVersionString"), info.get("CFBundleVersion"))
    if actual != (bundle, version, build):
        raise DeployError("安装包身份或版本不符：" + repr(actual))
    return {"path": str(app), "bundle": bundle, "version": version, "build": build,
            "executableSha256": digest(app / info["CFBundleExecutable"])}


def build_apps(repo, cache, runner, unity, team, variants, device):
    version, _, prefix = settings(repo)
    apps_on_device = installed_apps(device["id"])
    counter = cache / "build-number.json"
    build = next_build_number(read_json(counter)["last"] if counter.exists() else 0,
                              {k: v for k, v in apps_on_device.items() if k in [prefix + "." + x for x in VARIANTS]})
    write_json(counter, {"last": int(build)})
    expected = source_manifest(repo)
    write_json(runner.run_dir / "source-snapshot.json", expected)
    project = sync_project(repo, cache, runner, expected)
    report = {"sourceProject": str(repo), "version": version, "build": build, "team": team,
              "sourceSnapshotSha256": hashlib.sha256(json.dumps(expected, sort_keys=True).encode()).hexdigest(),
              "device": device["id"], "apps": {}, "status": "building"}
    write_json(runner.run_dir / "build.json", report)
    success = False
    try:
        for variant in variants:
            verify_source(repo, expected)
            method = "Editor.GameVariantSwitcher.SwitchToPal3" + ("A" if variant == "PAL3A" else "")
            unity_run(runner, unity, project, variant + "-switch", method)
            bundle = prefix + "." + variant
            output = cache / "Xcode" / variant
            env = dict(os.environ, PAL3_IOS_VARIANT=variant, PAL3_IOS_BUNDLE_ID=bundle,
                       PAL3_IOS_VERSION=version, PAL3_IOS_BUILD_NUMBER=build, PAL3_IOS_TEAM=team,
                       PAL3_IOS_XCODE_OUTPUT=str(output))
            receipt = project / "build/Pal3Packs" / (variant + ".json")
            receipt.unlink(missing_ok=True)
            unity_run(runner, unity, project, variant + "-export", "Pal3.LocalDeployment.IosExport.Export", env, ios=True)
            if not receipt.is_file() or digest(receipt) != expected.get(f"Mods/{variant}/index.json"):
                raise DeployError(f"{variant} 导出缺少有效的内置插件校验结果。")
            runner.run(variant + "-xcode", ["xcrun", "xcodebuild", "-project", output / "Unity-iPhone.xcodeproj",
                       "-scheme", "Unity-iPhone", "-configuration", "Release", "-destination", "generic/platform=iOS",
                       "-derivedDataPath", cache / "DerivedData" / variant, "-jobs", "6",
                       "-allowProvisioningUpdates", "-allowProvisioningDeviceRegistration",
                       "DEVELOPMENT_TEAM=" + team, "CODE_SIGN_STYLE=Automatic", "build"])
            app = cache / "DerivedData" / variant / "Build/Products/Release-iphoneos" / (variant + ".app")
            verified_team = verify_app_signature(app, team, runner, variant + "-signature")
            verify_source(repo, expected)
            app_receipt = verify_app(app, bundle, version, build)
            app_receipt["team"] = verified_team
            report["apps"][variant] = app_receipt
            write_json(runner.run_dir / "build.json", report)
        success = True
    finally:
        try:
            unity_run(runner, unity, project, "restore-PAL3", "Editor.GameVariantSwitcher.SwitchToPal3")
        except (DeployError, KeyboardInterrupt):
            if success:
                raise
            say("独立工程恢复失败，主工程未修改；详见本轮日志。")
    verify_source(repo, expected)
    report["status"] = "built"
    write_json(runner.run_dir / "build.json", report)
    write_json(cache / "latest-build.json", {"report": str(runner.run_dir / "build.json")})
    return report


def install_apps(report, variants, device, runner, expected_team):
    if not expected_team or not re.fullmatch(r"[A-Z0-9]{10}", expected_team):
        raise DeployError("目标 Apple 签名团队无效：" + str(expected_team))
    report_team = report.get("team")
    if report_team is not None and report_team != expected_team:
        raise DeployError(f"缓存构建记录的签名团队（{report_team}）与请求团队（{expected_team}）不符，请重新构建。")
    verified_apps = []
    for variant in variants:
        if variant not in report["apps"]:
            raise DeployError("上次构建不包含 " + variant)
        app = report["apps"][variant]
        app_team = app.get("team")
        if app_team is not None and app_team != expected_team:
            raise DeployError(f"{variant} 缓存记录的签名团队（{app_team}）与请求团队（{expected_team}）不符，请重新构建。")
        path = Path(app["path"])
        verified = verify_app(path, app["bundle"], app["version"], app["build"])
        if verified["executableSha256"] != app["executableSha256"]:
            raise DeployError("缓存安装包已被后续构建替换，请重新构建。")
        actual_team = verify_app_signature(path, expected_team, runner, variant + "-verify-before-install")
        verified_apps.append((variant, app, path, actual_team))

    results = []
    for variant, app, path, actual_team in verified_apps:
        wait_device(device["id"])
        existing = installed_apps(device["id"])
        if app["bundle"] in existing:
            prevent_downgrade(existing[app["bundle"]], app)
            try:
                before = documents(device["id"], app["bundle"])
            except DeployError as error:
                raise DeployError(
                    f"手机上已安装 {app['bundle']}，但无法在安装前访问其 Documents 容器"
                    f"（例如 TestFlight/App Store 非开发签名安装），已拒绝覆盖安装：{error}") from error
        else:
            before = {}
        write_json(runner.run_dir / (variant + "-documents-before.json"), before)
        say(f"覆盖安装 {variant} {app['version']} ({app['build']})，签名团队 {actual_team} …")
        installed = devicectl("device", "install", "app", "--device", device["id"], str(path))
        write_json(runner.run_dir / (variant + "-install.json"), installed)
        wait_device(device["id"])
        after = documents(device["id"], app["bundle"])
        write_json(runner.run_dir / (variant + "-documents-after.json"), after)
        verify_documents(before, after)
        actual = installed_apps(device["id"]).get(app["bundle"], {})
        if (actual.get("version"), actual.get("bundleVersion")) != (app["version"], app["build"]):
            raise DeployError(variant + " 安装后的版本未匹配。")
        results.append({"variant": variant, "version": app["version"], "build": app["build"],
                        "team": actual_team, "existingDocumentPathsAndSizesPreserved": True,
                        "beforeFiles": len(before), "afterFiles": len(after), "appsLaunched": False})
        write_json(runner.run_dir / "installation.json", results)
        say(variant + " 已更新，原有 Documents 文件名和大小核对通过。")


def main(argv=None):
    parser = argparse.ArgumentParser(description="编译并覆盖更新手机上的仙三/外传，保留数据且不自动启动。")
    parser.add_argument("--variant", choices=VARIANTS, help="只更新指定作品；默认两作")
    parser.add_argument("--device", help="指定手机 UDID、CoreDevice ID 或名称")
    parser.add_argument("--team", help="覆盖 ProjectSettings 的 Apple 签名团队")
    parser.add_argument("--unity", type=Path, help="Unity 可执行文件路径")
    parser.add_argument("--cache", type=Path, default=DEFAULT_CACHE, help="独立缓存目录")
    parser.add_argument("--check", action="store_true", help="只检查环境/连接，不编译、不安装")
    modes = parser.add_mutually_exclusive_group()
    modes.add_argument("--build-only", action="store_true", help="仅编译签名，不安装")
    modes.add_argument("--install-only", action="store_true", help="复用上次成功构建，仅安装")
    args = parser.parse_args(argv)
    if sys.platform != "darwin":
        raise DeployError("此脚本需要 macOS、Xcode 和 Unity iOS Build Support。")
    version, configured_team, _ = settings(REPO)
    team = args.team or configured_team
    if not re.fullmatch(r"[A-Z0-9]{10}", team):
        raise DeployError("请先在 Unity/Xcode 配置签名团队，或使用 --team TEAMID。")
    version_match = re.search(r"^m_EditorVersion:\s*(\S+)",
                              (REPO / "ProjectSettings/ProjectVersion.txt").read_text(), re.MULTILINE)
    if not version_match:
        raise DeployError("ProjectVersion.txt 缺少 m_EditorVersion。")
    editor_version = version_match.group(1)
    unity = (args.unity or Path("/Applications/Unity/Hub/Editor") / editor_version / "Unity.app/Contents/MacOS/Unity").resolve()
    if not args.install_only and not unity.is_file():
        raise DeployError("未找到 Unity：" + str(unity))
    if not args.install_only and not (unity.parents[3] / "PlaybackEngines/iOSSupport").is_dir():
        raise DeployError("请在 Unity Hub 为此版本安装 iOS Build Support。")
    device = wait_device(args.device, check=args.check)
    say(f"设备：{device['name']} ({device['id']})；Unity {editor_version}；版本 {version}；团队 {team}")
    if args.check:
        installed_apps(device["id"])
        say("环境及手机连接检查通过（未编译、未安装）。")
        return 0
    cache = args.cache.expanduser().resolve()
    if cache == REPO or REPO in cache.parents:
        raise DeployError("缓存必须放在主工程之外（默认使用相邻 workspace）。")
    with cache_lock(cache):
        stamp = datetime.now(timezone.utc).strftime("%Y%m%dT%H%M%S-%fZ")
        run_dir = cache / "runs" / stamp
        run_dir.mkdir(parents=True)
        runner = Runner(run_dir)
        say("本轮日志：" + str(run_dir))
        try:
            variants = [args.variant] if args.variant else list(VARIANTS)
            if args.install_only:
                report = read_json(Path(read_json(cache / "latest-build.json")["report"]))
                if report["status"] != "built" or report.get("sourceProject") != str(REPO):
                    raise DeployError("没有成功完成的构建。")
                if not args.variant:
                    variants = list(report["apps"])
            else:
                report = build_apps(REPO, cache, runner, unity, team, variants, device)
            if not args.build_only:
                install_apps(report, variants, device, runner, team)
            write_json(run_dir / "result.json", {"success": True, "installed": not args.build_only,
                                                "version": report["version"], "build": report["build"],
                                                "team": team})
            say("完成。" + ("手机数据已保留，游戏未自动启动。" if not args.build_only else "仅完成构建，未安装。"))
        except BaseException as error:
            write_json(run_dir / "result.json", {"success": False, "error": str(error)})
            raise
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except (DeployError, OSError, ValueError, KeyError) as error:
        say("失败：" + str(error))
        say("修正问题后可重新运行；已构建成功而安装中断时，可使用 --install-only。")
        sys.exit(1)
    except KeyboardInterrupt:
        say("已中断；未卸载应用或清理手机数据。")
        sys.exit(130)
