# Copyright (c) 2026, Jiaqi (0x7c13) Liu. See LICENSE in the project root.
import contextlib
import json
from pathlib import Path
import plistlib
import shutil
import tempfile
import unittest
from unittest.mock import patch

import deploy


class DeploymentTests(unittest.TestCase):
    def setUp(self):
        workspace = deploy.REPO.parent / "workspace"
        self.temp = tempfile.TemporaryDirectory(prefix="ios-deploy-test-", dir=workspace if workspace.is_dir() else None)
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)

    @unittest.skipUnless(shutil.which("rsync"), "rsync is required for the sync integration check")
    def test_sync_excludes_absolute_and_relative_streaming_asset_links(self):
        for relative in (False, True):
            with self.subTest(relative=relative):
                source = self.root / ("relative-source" if relative else "absolute-source")
                for folder in deploy.PROJECT_FOLDERS:
                    (source / folder).mkdir(parents=True)
                    (source / folder / "input.txt").write_text(folder)
                data = self.root / ("relative-data" if relative else "absolute-data")
                data.mkdir()
                (data / "private-game-data.bin").write_bytes(b"original-data-must-stay-out")
                link = source / "Assets/StreamingAssets"
                link.symlink_to(Path("../..") / data.name if relative else data, target_is_directory=True)
                cache = self.root / ("relative-cache" if relative else "absolute-cache")
                cache.mkdir()
                with patch.object(deploy, "ensure_project_idle"):
                    project = deploy.sync_project(source, cache, deploy.Runner(self.root), deploy.source_manifest(source))
                self.assertFalse((project / "Assets/StreamingAssets").exists())
                self.assertFalse((project / "Assets/StreamingAssets").is_symlink())
                self.assertTrue(link.is_symlink())
                self.assertEqual((data / "private-game-data.bin").read_bytes(), b"original-data-must-stay-out")

    def app(self):
        app = self.root / "App with spaces.app"
        app.mkdir()
        with (app / "Info.plist").open("wb") as stream:
            plistlib.dump({"CFBundleIdentifier": "com.Jackil.PAL3", "CFBundleShortVersionString": "0.80",
                          "CFBundleVersion": "16", "CFBundleExecutable": "PAL3"}, stream)
        (app / "PAL3").write_bytes(b"signed-executable-fixture")
        return deploy.verify_app(app, "com.Jackil.PAL3", "0.80", "16")

    def test_device_selection_uses_connected_physical_ios_only(self):
        good = {"identifier": "core", "properties": {"hardware": {"reality": "physical", "platform": "iOS", "udid": "udid"},
                "connection": {"state": "connected"}, "state": {"name": "Phone"}}}
        stale = {"identifier": "stale", "hardwareProperties": {"reality": "physical", "platform": "iOS"},
                 "connectionProperties": {"tunnelState": "unavailable"}}
        devices = deploy.connected_devices({"devices": [stale, good]})
        self.assertEqual(deploy.choose_device(devices)["id"], "udid")
        self.assertEqual(deploy.choose_device(devices, "core")["id"], "udid")
        self.assertIsNone(deploy.choose_device(devices, "another"))
        with self.assertRaises(deploy.DeployError):
            deploy.choose_device(devices + [{"name": "second", "id": "two", "coreId": "two"}])

    def test_build_number_uses_phone_and_previous_runs(self):
        self.assertEqual(deploy.next_build_number(4, {"one": {"bundleVersion": "15"}}), "16")
        self.assertEqual(deploy.next_build_number(19, {"one": {"bundleVersion": "15"}}), "20")
        self.assertEqual(deploy.next_build_number(0, {"one": {"bundleVersion": "16.2.3"}}), "17")
        with self.assertRaises(deploy.DeployError):
            deploy.next_build_number(0, {"one": {"bundleVersion": "bad"}})

    def test_xcode27_mixed_schema_keeps_legacy_physical_reality(self):
        device = {"identifier": "core", "hardwareProperties": {"reality": "physical", "platform": "iOS"},
                  "properties": {"hardware": {"platform": "iOS", "udid": "phone"},
                                 "connection": {"state": "connected"}, "state": {"name": "Phone"}}}
        self.assertEqual(deploy.connected_devices({"devices": [device]})[0]["id"], "phone")

    def test_preservation_detects_removed_or_changed_documents(self):
        before = {"Saves/1.json": 80, "原版存档/01.arc": 123}
        deploy.verify_documents(before, dict(before, other=5))
        for after in [{"Saves/1.json": 80}, dict(before, **{"原版存档/01.arc": 124})]:
            with self.assertRaises(deploy.DeployError):
                deploy.verify_documents(before, after)

    def test_no_downgrade_of_version_or_build(self):
        app = {"version": "0.80", "build": "16"}
        deploy.prevent_downgrade({"version": "0.80", "bundleVersion": "15"}, app)
        for existing in [{"version": "0.81", "bundleVersion": "1"},
                         {"version": "0.80", "bundleVersion": "17"}]:
            with self.assertRaises(deploy.DeployError):
                deploy.prevent_downgrade(existing, app)

    def test_source_snapshot_and_repeat_sync_preserve_main(self):
        repo = self.root / "source with spaces"
        for name in ["Assets/Scripts/New.cs", "Assets/Editor/ProjectHelper.cs", "Packages/manifest.json",
                     "ProjectSettings/ProjectSettings.asset", "Assets/StreamingAssets/original.cpk",
                     "Mods/PAL3/example.pal3pack", "Mods/PAL3A/index.json",
                     "Assets/Resources/Pal3Packs/PAL3.json", "Assets/Resources/Pal3Packs.meta"]:
            path = repo / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(name)
        snapshot = deploy.source_manifest(repo)
        self.assertNotIn("Assets/StreamingAssets/original.cpk", snapshot)
        self.assertNotIn("Assets/Resources/Pal3Packs/PAL3.json", snapshot)
        self.assertNotIn("Assets/Resources/Pal3Packs.meta", snapshot)
        self.assertIn("Mods/PAL3/example.pal3pack", snapshot)
        self.assertIn("Mods/PAL3A/index.json", snapshot)
        cache = self.root / "cache"
        cache.mkdir()
        logs = self.root / "logs"
        logs.mkdir()
        with patch.object(deploy, "ensure_project_idle"), patch.object(deploy, "say"):
            runner = deploy.Runner(logs)
            for _ in range(2):
                project = deploy.sync_project(repo, cache, runner, snapshot)
                self.assertTrue((project / deploy.HELPER).exists())
                self.assertEqual((project / "Mods/PAL3/example.pal3pack").read_text(), "Mods/PAL3/example.pal3pack")
                self.assertTrue((project / "Mods/PAL3A/index.json").is_file())
                generated = project / "Assets/Resources/Pal3Packs"
                self.assertFalse(generated.exists())
                self.assertFalse(generated.with_suffix(".meta").exists())
                generated.mkdir(parents=True)
                (generated / "stale.bytes").write_bytes(b"stale")
                generated.with_suffix(".meta").write_text("generated")
                self.assertFalse((project / "Assets/StreamingAssets/original.cpk").exists())
                self.assertEqual((project / "Assets/Editor/ProjectHelper.cs").read_text(),
                                 (repo / "Assets/Editor/ProjectHelper.cs").read_text())
        deploy.verify_source(repo, snapshot)
        package = repo / "Mods/PAL3/example.pal3pack"
        package.write_bytes(b"changed")
        with self.assertRaises(deploy.DeployError):
            deploy.verify_source(repo, snapshot)
        package.write_text("Mods/PAL3/example.pal3pack")
        (repo / "Assets/Scripts/New.cs").write_text("changed while building")
        with self.assertRaises(deploy.DeployError):
            deploy.verify_source(repo, snapshot)

    def test_busy_project_with_spaces_is_rejected_before_sync(self):
        project = self.root / "cache with spaces" / "UnityProject"
        for executable in ["/Applications/Unity/Unity.app/Contents/MacOS/Unity",
                           "/Applications/Unity Editors/Unity.app/Contents/MacOS/Unity"]:
            command = f"42 {executable} -batchmode -projectPath {project} -quit\n"
            with patch.object(deploy.subprocess, "check_output", side_effect=[command, executable + "\n"]):
                with self.assertRaises(deploy.DeployError):
                    deploy.ensure_project_idle(project)
        command = f"42 /Applications/Unity -projectPath {project}-other -quit\n"
        with patch.object(deploy.subprocess, "check_output", side_effect=[command, "/Applications/Unity\n"]):
            deploy.ensure_project_idle(project)

    def test_process_exiting_during_idle_check_is_ignored(self):
        command = f"42 /Applications/Unity -projectPath {self.root} -quit\n"
        exited = deploy.subprocess.CalledProcessError(1, "ps")
        with patch.object(deploy.subprocess, "check_output", side_effect=[command, exited]):
            deploy.ensure_project_idle(self.root)

    def test_lock_prevents_two_builds_and_releases(self):
        cache = self.root / "cache"
        with deploy.cache_lock(cache):
            with self.assertRaises(deploy.DeployError):
                with deploy.cache_lock(cache):
                    pass
        with deploy.cache_lock(cache):
            pass

    def test_install_is_in_place_and_never_launches_or_uninstalls(self):
        app = self.app()
        app["team"] = "4997CKN8MT"
        report = {"team": "4997CKN8MT", "apps": {"PAL3": app}}
        events = []
        runner = deploy.Runner(self.root)
        before = {"Saves/1.json": 10, "原版存档/01.arc": 20}
        installed = [{app["bundle"]: {"version": "0.80", "bundleVersion": "15"}},
                     {app["bundle"]: {"version": "0.80", "bundleVersion": "16"}}]
        docs = [before, dict(before)]
        with contextlib.ExitStack() as stack:
            stack.enter_context(patch.object(runner, "run", side_effect=lambda label, argv, env=None: events.append(("run", label, argv))))
            stack.enter_context(patch.object(deploy, "signing_team", side_effect=lambda p: events.append(("signing_team", str(p))) or "4997CKN8MT"))
            stack.enter_context(patch.object(deploy, "wait_device", side_effect=lambda dev: events.append(("wait_device", dev))))
            stack.enter_context(patch.object(deploy, "installed_apps", side_effect=lambda dev: events.append(("installed_apps", dev)) or installed.pop(0)))
            stack.enter_context(patch.object(deploy, "documents", side_effect=lambda dev, bundle: events.append(("documents", bundle)) or docs.pop(0)))
            stack.enter_context(patch.object(deploy, "devicectl", side_effect=lambda *a: events.append(("devicectl", a)) or {}))
            stack.enter_context(patch.object(deploy, "say"))
            deploy.install_apps(report, ["PAL3"], {"id": "phone"}, runner, "4997CKN8MT")
        devicectl_calls = [e[1] for e in events if e[0] == "devicectl"]
        self.assertEqual(len(devicectl_calls), 1)
        self.assertEqual(devicectl_calls[0][:3], ("device", "install", "app"))
        self.assertEqual(devicectl_calls[0][-1], app["path"])
        self.assertEqual([e[0] for e in events], [
            "run", "signing_team", "wait_device", "installed_apps", "documents",
            "devicectl", "wait_device", "documents", "installed_apps",
        ])
        installation = json.loads((self.root / "installation.json").read_text())[0]
        self.assertFalse(installation["appsLaunched"])
        self.assertEqual(installation["team"], "4997CKN8MT")

    def test_changed_cached_executable_is_rejected_before_install(self):
        app = self.app()
        (Path(app["path"]) / "PAL3").write_bytes(b"replaced")
        with patch.object(deploy, "devicectl") as commands:
            with self.assertRaises(deploy.DeployError):
                deploy.install_apps({"apps": {"PAL3": app}}, ["PAL3"], {"id": "phone"}, deploy.Runner(self.root), "4997CKN8MT")
            commands.assert_not_called()

    def test_installed_apps_passes_include_default_apps_flag(self):
        tf_app = {"bundleIdentifier": "com.Jackil.PAL3", "version": "0.80", "bundleVersion": "15"}
        with patch.object(deploy, "devicectl", return_value={"apps": [tf_app]}) as commands:
            apps = deploy.installed_apps("phone-udid")
        commands.assert_called_once_with(
            "device", "info", "apps", "--device", "phone-udid", "--include-default-apps", "--search", "PAL3"
        )
        self.assertEqual(apps, {"com.Jackil.PAL3": tf_app})

    def test_signing_team_parses_team_and_rejects_unsigned_and_adhoc(self):
        app = Path(self.app()["path"])

        def completed(rc=0, stderr="", stdout=""):
            return deploy.subprocess.CompletedProcess(["codesign"], rc, stdout=stdout, stderr=stderr)

        valid_out = "Executable=PAL3\nCodeDirectory v=20400 size=1 flags=0x0(none)\nTeamIdentifier=4997CKN8MT\n"
        with patch.object(deploy.subprocess, "run", return_value=completed(0, stderr=valid_out)):
            self.assertEqual(deploy.signing_team(app), "4997CKN8MT")

        bad_outputs = [
            completed(1, stderr="code object is not signed at all\n"),
            completed(0, stderr="Signature=adhoc\nTeamIdentifier=not set\n"),
            completed(0, stderr="CodeDirectory v=20400 flags=0x2(adhoc)\nTeamIdentifier=4997CKN8MT\n"),
            completed(0, stderr="TeamIdentifier=not set\n"),
            completed(0, stderr="TeamIdentifier=BAD\n"),
            completed(0, stderr="Identifier=com.Jackil.PAL3\n"),
        ]
        for proc in bad_outputs:
            with patch.object(deploy.subprocess, "run", return_value=proc):
                with self.assertRaises(deploy.DeployError):
                    deploy.signing_team(app)

    def test_install_checks_actual_codesign_team_not_cached_metadata_alone(self):
        app = self.app()
        app["team"] = "4997CKN8MT"
        report = {"team": "4997CKN8MT", "apps": {"PAL3": app}}
        runner = deploy.Runner(self.root)
        mismatched = deploy.subprocess.CompletedProcess(
            ["codesign"], 0, stdout="", stderr="CodeDirectory v=20400 flags=0x0(none)\nTeamIdentifier=OTHR123456\n"
        )
        with contextlib.ExitStack() as stack:
            stack.enter_context(patch.object(runner, "run"))
            stack.enter_context(patch.object(deploy.subprocess, "run", return_value=mismatched))
            commands = stack.enter_context(patch.object(deploy, "devicectl"))
            with self.assertRaises(deploy.DeployError) as ctx:
                deploy.install_apps(report, ["PAL3"], {"id": "phone"}, runner, "4997CKN8MT")
        self.assertIn("OTHR123456", str(ctx.exception))
        self.assertIn("4997CKN8MT", str(ctx.exception))
        commands.assert_not_called()

    def test_install_rejects_adhoc_cached_app_before_install(self):
        app = self.app()
        runner = deploy.Runner(self.root)
        adhoc = deploy.subprocess.CompletedProcess(
            ["codesign"], 0, stdout="", stderr="Signature=adhoc\nTeamIdentifier=not set\n"
        )
        with contextlib.ExitStack() as stack:
            stack.enter_context(patch.object(runner, "run"))
            stack.enter_context(patch.object(deploy.subprocess, "run", return_value=adhoc))
            commands = stack.enter_context(patch.object(deploy, "devicectl"))
            with self.assertRaises(deploy.DeployError):
                deploy.install_apps({"apps": {"PAL3": app}}, ["PAL3"], {"id": "phone"}, runner, "4997CKN8MT")
        commands.assert_not_called()

    def test_old_receipt_without_team_works_only_when_actual_team_matches(self):
        app = self.app()
        old_report = {"apps": {"PAL3": app}}
        runner = deploy.Runner(self.root)
        matched = deploy.subprocess.CompletedProcess(
            ["codesign"], 0, stdout="", stderr="CodeDirectory v=20400 flags=0x0(none)\nTeamIdentifier=4997CKN8MT\n"
        )
        with contextlib.ExitStack() as stack:
            stack.enter_context(patch.object(runner, "run"))
            stack.enter_context(patch.object(deploy.subprocess, "run", return_value=matched))
            stack.enter_context(patch.object(deploy, "wait_device"))
            stack.enter_context(patch.object(deploy, "installed_apps", side_effect=[
                {}, {app["bundle"]: {"version": "0.80", "bundleVersion": "16"}}
            ]))
            stack.enter_context(patch.object(deploy, "documents", return_value={}))
            stack.enter_context(patch.object(deploy, "devicectl", return_value={}))
            stack.enter_context(patch.object(deploy, "say"))
            deploy.install_apps(old_report, ["PAL3"], {"id": "phone"}, runner, "4997CKN8MT")
        self.assertEqual(json.loads((self.root / "installation.json").read_text())[0]["team"], "4997CKN8MT")

        mismatched = deploy.subprocess.CompletedProcess(
            ["codesign"], 0, stdout="", stderr="CodeDirectory v=20400 flags=0x0(none)\nTeamIdentifier=OTHR123456\n"
        )
        with contextlib.ExitStack() as stack:
            stack.enter_context(patch.object(runner, "run"))
            stack.enter_context(patch.object(deploy.subprocess, "run", return_value=mismatched))
            commands = stack.enter_context(patch.object(deploy, "devicectl"))
            with self.assertRaises(deploy.DeployError):
                deploy.install_apps(old_report, ["PAL3"], {"id": "phone"}, runner, "4997CKN8MT")
        commands.assert_not_called()

    def test_main_install_only_team_mismatch_stops_prior_to_install(self):
        cache = self.root / "cache"
        cache.mkdir()
        app = self.app()
        app["team"] = "4997CKN8MT"
        build_report = cache / "build.json"
        deploy.write_json(build_report, {
            "sourceProject": str(deploy.REPO),
            "version": "0.80",
            "build": "16",
            "team": "4997CKN8MT",
            "status": "built",
            "apps": {"PAL3": app},
        })
        deploy.write_json(cache / "latest-build.json", {"report": str(build_report)})
        messages = []
        with contextlib.ExitStack() as stack:
            stack.enter_context(patch.object(deploy, "wait_device", return_value={"id": "phone", "name": "Phone"}))
            commands = stack.enter_context(patch.object(deploy, "devicectl"))
            stack.enter_context(patch.object(deploy, "say", side_effect=messages.append))
            with self.assertRaises(deploy.DeployError) as ctx:
                deploy.main(["--install-only", "--team", "OTHR123456", "--cache", str(cache)])
        commands.assert_not_called()
        self.assertIn("4997CKN8MT", str(ctx.exception))
        self.assertIn("OTHR123456", str(ctx.exception))
        self.assertFalse(any("覆盖安装" in m for m in messages))
        result_files = list((cache / "runs").glob("*/result.json"))
        self.assertEqual(len(result_files), 1)
        self.assertFalse(json.loads(result_files[0].read_text())["success"])

    def test_build_apps_records_verified_team_in_receipt(self):
        self.check_export(write_receipt=True)

    def test_export_must_not_reuse_a_stale_pack_receipt(self):
        self.check_export(write_receipt=False)

    def check_export(self, write_receipt):
        repo = self.root / "repo"
        (repo / "ProjectSettings").mkdir(parents=True)
        (repo / "Assets").mkdir()
        (repo / "Packages").mkdir()
        (repo / "ProjectSettings/ProjectSettings.asset").write_text(
            "  bundleVersion: 0.80\n  appleDeveloperTeamID: 4997CKN8MT\n"
            "  applicationIdentifier:\n    iPhone: com.Jackil.PAL3\n",
            encoding="utf-8",
        )
        cache = self.root / "cache"
        logs = self.root / "logs"
        cache.mkdir()
        logs.mkdir()
        index = repo / "Mods/PAL3/index.json"
        index.parent.mkdir(parents=True)
        index.write_text('{"example":{}}')
        receipt = cache / "UnityProject/build/Pal3Packs/PAL3.json"
        receipt.parent.mkdir(parents=True)
        shutil.copyfile(index, receipt)

        def fake_unity(runner, unity, project, label, *args, **kwargs):
            if label == "PAL3-export":
                self.assertFalse(receipt.exists())
                if write_receipt:
                    shutil.copyfile(index, receipt)

        runner = deploy.Runner(logs)
        built_app = cache / "DerivedData/PAL3/Build/Products/Release-iphoneos/PAL3.app"

        def fake_run(label, argv, env=None):
            if label == "PAL3-xcode":
                built_app.mkdir(parents=True, exist_ok=True)
                with (built_app / "Info.plist").open("wb") as stream:
                    plistlib.dump({"CFBundleIdentifier": "com.Jackil.PAL3", "CFBundleShortVersionString": "0.80",
                                   "CFBundleVersion": "1", "CFBundleExecutable": "PAL3"}, stream)
                (built_app / "PAL3").write_bytes(b"built-fixture")

        with contextlib.ExitStack() as stack:
            stack.enter_context(patch.object(deploy, "installed_apps", return_value={}))
            stack.enter_context(patch.object(deploy, "sync_project", return_value=cache / "UnityProject"))
            stack.enter_context(patch.object(deploy, "unity_run", side_effect=fake_unity))
            commands = stack.enter_context(patch.object(runner, "run", side_effect=fake_run))
            stack.enter_context(patch.object(deploy, "signing_team", return_value="4997CKN8MT"))
            stack.enter_context(patch.object(deploy, "say"))
            args = (repo, cache, runner, Path("/usr/bin/true"), "4997CKN8MT", ["PAL3"], {"id": "phone"})
            if not write_receipt:
                with self.assertRaisesRegex(deploy.DeployError, "内置插件"):
                    deploy.build_apps(*args)
                commands.assert_not_called()
                return
            report = deploy.build_apps(*args)
        self.assertEqual(report["team"], "4997CKN8MT")
        self.assertEqual(report["apps"]["PAL3"]["team"], "4997CKN8MT")
        saved = json.loads((logs / "build.json").read_text())
        self.assertEqual(saved["team"], "4997CKN8MT")
        self.assertEqual(saved["apps"]["PAL3"]["team"], "4997CKN8MT")

    def test_preflight_fails_closed_when_existing_app_container_is_inaccessible(self):
        app = self.app()
        app["team"] = "4997CKN8MT"
        report = {"team": "4997CKN8MT", "apps": {"PAL3": app}}
        runner = deploy.Runner(self.root)
        calls = []

        def fake_devicectl(*args):
            calls.append(args)
            if args[:3] == ("device", "info", "apps"):
                return {"apps": [{"bundleIdentifier": app["bundle"], "version": "0.80", "bundleVersion": "15"}]}
            if args[:3] == ("device", "info", "files"):
                raise deploy.DeployError("The app data container is not accessible")
            raise AssertionError("install must not run when container preflight fails: " + repr(args))

        with contextlib.ExitStack() as stack:
            stack.enter_context(patch.object(runner, "run"))
            stack.enter_context(patch.object(deploy, "signing_team", return_value="4997CKN8MT"))
            stack.enter_context(patch.object(deploy, "wait_device"))
            stack.enter_context(patch.object(deploy, "devicectl", side_effect=fake_devicectl))
            stack.enter_context(patch.object(deploy, "say"))
            with self.assertRaises(deploy.DeployError) as ctx:
                deploy.install_apps(report, ["PAL3"], {"id": "phone"}, runner, "4997CKN8MT")
        self.assertIn("Documents", str(ctx.exception))
        self.assertEqual([c[:3] for c in calls], [("device", "info", "apps"), ("device", "info", "files")])
        self.assertIn("--include-default-apps", calls[0])

    def test_preflight_blocks_downgrade_before_documents_or_install(self):
        app = self.app()
        app["team"] = "4997CKN8MT"
        report = {"team": "4997CKN8MT", "apps": {"PAL3": app}}
        runner = deploy.Runner(self.root)
        calls = []

        def fake_devicectl(*args):
            calls.append(args)
            if args[:3] == ("device", "info", "apps"):
                return {"apps": [{"bundleIdentifier": app["bundle"], "version": "0.81", "bundleVersion": "1"}]}
            raise AssertionError("must stop at prevent_downgrade before files/install: " + repr(args))

        with contextlib.ExitStack() as stack:
            stack.enter_context(patch.object(runner, "run"))
            stack.enter_context(patch.object(deploy, "signing_team", return_value="4997CKN8MT"))
            stack.enter_context(patch.object(deploy, "wait_device"))
            stack.enter_context(patch.object(deploy, "devicectl", side_effect=fake_devicectl))
            stack.enter_context(patch.object(deploy, "say"))
            with self.assertRaises(deploy.DeployError):
                deploy.install_apps(report, ["PAL3"], {"id": "phone"}, runner, "4997CKN8MT")
        self.assertEqual([c[:3] for c in calls], [("device", "info", "apps")])
        self.assertIn("--include-default-apps", calls[0])


if __name__ == "__main__":
    unittest.main()
