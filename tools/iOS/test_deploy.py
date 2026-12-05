# Copyright (c) 2026, Jiaqi (0x7c13) Liu. See LICENSE in the project root.
import contextlib
import json
from pathlib import Path
import plistlib
import tempfile
import unittest
from unittest.mock import patch

import deploy


class DeploymentTests(unittest.TestCase):
    def setUp(self):
        workspace = deploy.REPO.parent / "workspace"
        workspace.mkdir(exist_ok=True)
        self.temp = tempfile.TemporaryDirectory(prefix="ios-deploy-test-", dir=workspace)
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)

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
                     "ProjectSettings/ProjectSettings.asset", "Assets/StreamingAssets/original.cpk"]:
            path = repo / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(name)
        snapshot = deploy.source_manifest(repo)
        self.assertNotIn("Assets/StreamingAssets/original.cpk", snapshot)
        cache = self.root / "cache"
        cache.mkdir()
        logs = self.root / "logs"
        logs.mkdir()
        with patch.object(deploy, "ensure_project_idle"), patch.object(deploy, "say"):
            runner = deploy.Runner(logs)
            for _ in range(2):
                project = deploy.sync_project(repo, cache, runner, snapshot)
                self.assertTrue((project / deploy.HELPER).exists())
                self.assertFalse((project / "Assets/StreamingAssets/original.cpk").exists())
                self.assertEqual((project / "Assets/Editor/ProjectHelper.cs").read_text(),
                                 (repo / "Assets/Editor/ProjectHelper.cs").read_text())
        deploy.verify_source(repo, snapshot)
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
        report = {"apps": {"PAL3": app}}
        calls = []
        runner = deploy.Runner(self.root)
        before = {"Saves/1.json": 10, "原版存档/01.arc": 20}
        installed = [{app["bundle"]: {"version": "0.80", "bundleVersion": "15"}},
                     {app["bundle"]: {"version": "0.80", "bundleVersion": "16"}}]
        with contextlib.ExitStack() as stack:
            stack.enter_context(patch.object(runner, "run"))
            stack.enter_context(patch.object(deploy, "wait_device"))
            stack.enter_context(patch.object(deploy, "installed_apps", side_effect=installed))
            stack.enter_context(patch.object(deploy, "documents", side_effect=[before, dict(before)]))
            stack.enter_context(patch.object(deploy, "devicectl", side_effect=lambda *a: calls.append(a) or {}))
            stack.enter_context(patch.object(deploy, "say"))
            deploy.install_apps(report, ["PAL3"], {"id": "phone"}, runner)
        self.assertEqual(len(calls), 1)
        self.assertEqual(calls[0][:3], ("device", "install", "app"))
        self.assertEqual(calls[0][-1], app["path"])
        self.assertFalse(json.loads((self.root / "installation.json").read_text())[0]["appsLaunched"])

    def test_changed_cached_executable_is_rejected_before_install(self):
        app = self.app()
        (Path(app["path"]) / "PAL3").write_bytes(b"replaced")
        with patch.object(deploy, "devicectl") as commands:
            with self.assertRaises(deploy.DeployError):
                deploy.install_apps({"apps": {"PAL3": app}}, ["PAL3"], {"id": "phone"}, deploy.Runner(self.root))
            commands.assert_not_called()


if __name__ == "__main__":
    unittest.main()
