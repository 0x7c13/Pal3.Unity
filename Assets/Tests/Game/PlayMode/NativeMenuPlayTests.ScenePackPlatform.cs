// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if UNITY_EDITOR
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.IO;
    using System.IO.Compression;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Dev;
    using Engine.Services;
    using Newtonsoft.Json.Linq;
    using Scene.Details;
    using Settings;
    using PlayerPrefs = UnityEngine.PlayerPrefs;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using NUnit.Framework;

    public sealed partial class NativeMenuPlayTests
    {
        private static readonly SceneCapability Probe = new("scene:/current/probe", true, (pack, rule, source, data, read) => { });

        private static readonly SceneCatalog TestCatalog = new(new[] { Probe });

        [Test]
        public void ScenePackCatalogRejectsAmbiguityAndUnregisteredTargets()
        {
            Assert.Throws<ArgumentException>(() => new SceneCatalog(new[] { Probe, Probe }));
            Assert.Throws<NotSupportedException>(() => ScenePack.Catalog.Resolve(Probe.Target));
            Assert.IsFalse(Probe.Supports("add"));
            Assert.IsFalse(Probe.Supports("merge"));
        }

        private static byte[] ProbePackage(string id, int version = 1, string requires = null, JObject scope = null, string mode = null,
            string description = "仅用于验证插件管理页面", string title = null)
        {
            var entry = new JObject { ["target"] = Probe.Target, ["value"] = new JObject() };
            if (mode != null)
            {
                entry["mode"] = mode;
            }
            if (mode == "disable")
            {
                entry.Remove("value");
            }
            if (scope != null)
            {
                entry["scope"] = scope;
            }
            var manifest = new JObject
            {
                ["formatVersion"] = 1,
                ["id"] = id,
                ["title"] = title ?? "测试插件 " + id,
                ["description"] = description,
                ["games"] = new JArray("PAL3", "PAL3A"),
                ["version"] = $"1.0.{version}",
                ["entries"] = new JArray(entry)
            };
            if (requires != null)
            {
                manifest["requires"] = new JArray(requires);
            }
            using var data = new MemoryStream();
            using (var zip = new ZipArchive(data, ZipArchiveMode.Create, true))
            {
                using var writer = new StreamWriter(zip.CreateEntry("manifest.json").Open());
                writer.Write(manifest.ToString());
            }
            return data.ToArray();
        }

        [Test]
        public void ScenePackScopePrecedesUserOrderAndDependenciesDoNotReorderPacks()
        {
            string root = Path.Combine(UnityEngine.Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var store = new ScenePackStore(root, TestCatalog);
                var map = new Core.DataReader.Scn.ScnSceneInfo { CityName = "Q01", SceneName = "A" };
                string Winner(int layer) => new ScenePackPlan(map, 2, store.Active()).Get(Probe.Target, layer).Pack.Target.Id;
                var local = store.Install(ProbePackage("local", requires: "base", scope: new JObject
                {
                    ["include"] = new JArray(new JObject { ["city"] = "q01", ["scene"] = "a" }),
                    ["exclude"] = new JArray(new JObject { ["layer"] = 1 })
                }));
                var region = store.Install(ProbePackage("region", scope: new JObject
                {
                    ["include"] = new JArray(new JObject { ["city"] = "q01" })
                }));
                store.Install(ProbePackage("global"));
                Assert.AreEqual("region", Winner(0));
                var dependency = store.Install(ProbePackage("base"));
                CollectionAssert.AreEqual(new[] { "local", "region", "global", "base" }, store.Active().Select(pack => pack.Target.Id));
                Assert.AreEqual("local", Winner(0));
                Assert.AreEqual("region", Winner(1));
                store.SetEnabled(dependency.Target, false);
                Assert.AreEqual("region", Winner(0));
                store.SetEnabled(dependency.Target, true);
                Assert.AreEqual("local", Winner(0));
                map.CityName = "Q02";
                Assert.AreEqual("base", Winner(0));
                store.MoveBefore(dependency.Target, local.Target);
                Assert.AreEqual("global", Winner(0));
                store.Install(ProbePackage("base", 2, requires: "local"));
                CollectionAssert.AreEqual(new[] { region.Target.Id, "global" }, store.Active().Select(pack => pack.Target.Id));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        private static ScenePackBundle ProbeBundle(string root, byte[] bytes, Action read = null, byte[] resource = null)
        {
            using var zip = new ZipArchive(new MemoryStream(bytes));
            using var reader = new StreamReader(zip.GetEntry("manifest.json").Open());
            var manifest = JObject.Parse(reader.ReadToEnd());
            string hash = ScenePack.Digest(bytes);
            var index = new JObject
            {
                [(string)manifest["id"]] = new JObject
                {
                    ["hash"] = hash,
                    ["title"] = manifest["title"],
                    ["description"] = manifest["description"],
                    ["version"] = manifest["version"],
                    ["universal"] = true,
                    ["entries"] = manifest["entries"]
                }
            };
            return new ScenePackBundle(root, System.Text.Encoding.UTF8.GetBytes(index.ToString()), key =>
            {
                Assert.AreEqual(hash, key);
                read?.Invoke();
                return resource ?? bytes;
            }, TestCatalog);
        }

        [Test]
        public void ScenePackColdRestoreChecksBuildHashBeforeDecodingAndPublishing()
        {
            string root = Path.Combine(UnityEngine.Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                int calls = 0;
                var handler = new SceneCapability(Probe.Target, true, (pack, rule, source, data, read) => calls++);
                var catalog = new SceneCatalog(new[] { handler });
                var bytes = ProbePackage("official");
                var target = ScenePackTarget.FromDirectory("official");
                var mismatch = ProbeBundle(root, bytes, resource: ProbePackage("official", 2));
                var bad = new ScenePackStore(root, catalog, mismatch);
                Assert.Throws<InvalidDataException>(() => bad.Read(target));
                Assert.Zero(calls);
                Assert.IsFalse(File.Exists(mismatch.PathFor(target.Id)));

                var store = new ScenePackStore(root, catalog, ProbeBundle(root, bytes));
                var restored = store.Read(target);
                Assert.AreSame(restored, store.Read(target));
                Assert.AreEqual(1, calls);
                CollectionAssert.AreEqual(bytes, File.ReadAllBytes(restored.InstalledPath));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator ScenePackStartupStagesEnabledBuiltInsOnTheMainContext()
        {
            string root = Path.Combine(UnityEngine.Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                int mainThread = Environment.CurrentManagedThreadId;
                int readThread = 0;
                int decoded = 0;
                int decoderThread = 0;
                var handler = new SceneCapability(Probe.Target, true, (pack, rule, source, data, read) =>
                {
                    decoderThread = Environment.CurrentManagedThreadId;
                    decoded++;
                });
                var catalog = new SceneCatalog(new[] { handler });
                var bytes = ProbePackage("official");
                var target = ScenePackTarget.FromDirectory("official");
                ScenePackStore store = null;
                Task reentered = null;
                var bundle = ProbeBundle(root, bytes, () =>
                {
                    readThread = Environment.CurrentManagedThreadId;
                    reentered = store.WarmUpAsync(default);
                });
                store = new ScenePackStore(root, catalog, bundle);
                store.SetEnabled(target, false);
                var pending = store.WarmUpAsync(default);
                while (!pending.IsCompleted)
                {
                    yield return null;
                }
                pending.GetAwaiter().GetResult();
                Assert.Zero(readThread);
                Assert.IsFalse(File.Exists(bundle.PathFor(target.Id)));

                store.SetEnabled(target, true);
                using var cancellation = new CancellationTokenSource();
                var retired = store.WarmUpAsync(cancellation.Token);
                cancellation.Cancel();
                _ = store.PreloadAsync(default);
                pending = store.WarmUpAsync(default);
                Assert.AreNotSame(retired, pending);
                Assert.AreSame(pending, store.WarmUpAsync(default));
                while (!pending.IsCompleted)
                {
                    yield return null;
                }
                pending.GetAwaiter().GetResult();
                while (!retired.IsCompleted)
                {
                    yield return null;
                }
                retired.GetAwaiter().GetResult();
                Assert.AreEqual(mainThread, readThread);
                Assert.AreSame(pending, reentered);
                Assert.AreNotEqual(mainThread, decoderThread);
                CollectionAssert.AreEqual(bytes, File.ReadAllBytes(bundle.PathFor(target.Id)));
                Assert.AreEqual(target.Id, store.Active().Single().Target.Id);
                Assert.AreEqual(1, decoded);
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(90000)]
        public IEnumerator ScenePackStartupFinishesBeforeTitleAndReusesTheDecodedPack()
        {
            AssertQaAudioMuted();
            string root = Path.Combine(UnityEngine.Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            var original = ScenePackStore.Current;
            using var restart = new GameRestartScope();
            var options = new[] { nameof(GameSettings.ToonRendering), nameof(GameSettings.ToonSceneDetails) }
                .ToDictionary(key => key, key => PlayerPrefs.GetInt(key, -1));
            var resume = new TaskCompletionSource<bool>();
            int decodes = 0;
            var probe = new SceneCapability(Probe.Target, true, (pack, rule, source, data, read) =>
            {
                if (Interlocked.Increment(ref decodes) == 1)
                    resume.Task.Wait(TimeSpan.FromSeconds(30));
            });
            var bundle = ProbeBundle(root, ProbePackage("startup"));
            var store = new ScenePackStore(root, new SceneCatalog(new[] { probe }), bundle);
            string path = bundle.PathFor("startup");
            try
            {
                ScenePackStore.Current = store;
                foreach (string option in options.Keys)
                    PlayerPrefs.SetInt(option, 1);
                yield return RestartGameThroughNotices();
                var loading = UnityEngine.Object.FindAnyObjectByType<GameResourceInitializer>();
                yield return Wait(() => loading == null || (Volatile.Read(ref decodes) > 0 &&
                    loading.GetComponentsInChildren<TMPro.TextMeshProUGUI>().Any(label => label.text == "正在准备插件...")),
                    "waiting for the last plugin");
                Assert.IsTrue(loading != null, "Startup finished while a plugin was still decoding.");
                Assert.IsFalse(File.Exists(path));
                Assert.IsNull(ServiceLocator.GetExisting<MainMenu>());
                resume.TrySetResult(true);
                yield return Wait(() => ServiceLocator.GetExisting<MainMenu>()?.IsOpen == true, "title after plugin warm-up");
                MuteQaVideoPlayback();
                Assert.IsTrue(File.Exists(path));
                Assert.AreEqual("startup", store.Active().Single().Target.Id);
                Assert.AreEqual(1, decodes);
                AssertQaAudioMuted();
            }
            finally
            {
                // Invalidate the worker before releasing a decode paused by a failed assertion.
                store.DiscardCache();
                resume.TrySetResult(true);
                var initializer = UnityEngine.Object.FindAnyObjectByType<GameResourceInitializer>();
                if (initializer != null)
                    initializer.enabled = false;
                // The shared host would otherwise keep the test's startup graphics settings.
                DestroyGameHost();
                ScenePackStore.Current = original;
                foreach (var option in options)
                {
                    if (option.Value < 0)
                        PlayerPrefs.DeleteKey(option.Key);
                    else
                        PlayerPrefs.SetInt(option.Key, option.Value);
                }
                if (Directory.Exists(root))
                    Directory.Delete(root, true);
            }

            yield return null;
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator ScenePackStartupRejectsBadBytesAndDiscardsRetiredWork()
        {
            string root = Path.Combine(UnityEngine.Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var bytes = ProbePackage("official");
                int decoded = 0;
                var catalog = new SceneCatalog(new[]
                {
                    new SceneCapability(Probe.Target, true, (pack, rule, source, data, read) => decoded++)
                });
                ScenePackStore store = null;
                foreach (string scenario in new[] { "invalid", "pressure", "cancel", "disable" })
                {
                    using var cancellation = new CancellationTokenSource();
                    int reads = 0;
                    var bundle = ProbeBundle(root, bytes, () =>
                    {
                        reads++;
                        if (scenario == "pressure")
                        {
                            store.TrimCache();
                        }
                        if (scenario == "cancel")
                        {
                            cancellation.Cancel();
                        }
                        if (scenario == "disable")
                        {
                            store.SetEnabled(ScenePackTarget.FromDirectory("official"), false);
                        }
                    }, scenario == "invalid" ? ProbePackage("official", 2) : bytes);
                    store = new ScenePackStore(root, catalog, bundle);
                    var pending = store.WarmUpAsync(cancellation.Token);
                    while (!pending.IsCompleted)
                    {
                        yield return null;
                    }
                    pending.GetAwaiter().GetResult();
                    Assert.AreEqual(1, reads, scenario);
                    Assert.Zero(decoded, scenario);
                    Assert.IsFalse(File.Exists(bundle.PathFor("official")), scenario);
                    Assert.IsEmpty(Directory.GetFiles(root, "*.tmp", SearchOption.AllDirectories));
                }
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [TestCase(1)]
        [TestCase(3)]
        public void ScenePackActivationStopsOutstandingPreloadAfterCurrentRevision(int pauseAt)
        {
            string root = Path.Combine(UnityEngine.Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            try
            {
                var setup = new ScenePackStore(root, TestCatalog);
                foreach (string id in new[] { "a", "b", "c", "d" })
                {
                    setup.Install(ProbePackage(id));
                }
                using var busy = new ManualResetEventSlim();
                using var resume = new ManualResetEventSlim();
                int mainThread = Environment.CurrentManagedThreadId;
                int workerCalls = 0;
                int mainCalls = 0;
                var probe = new SceneCapability(Probe.Target, true, (pack, rule, source, data, read) =>
                {
                    if (Environment.CurrentManagedThreadId == mainThread)
                    {
                        mainCalls++;
                    }
                    else if (++workerCalls == pauseAt)
                    {
                        busy.Set();
                        resume.Wait(TimeSpan.FromSeconds(10));
                    }
                });
                var store = new ScenePackStore(root, new SceneCatalog(new[] { probe }));
                var pending = store.PreloadAsync(default);
                try
                {
                    Assert.IsTrue(busy.Wait(TimeSpan.FromSeconds(5)));
                    Assert.AreEqual(4, store.Active().Count());
                    Assert.AreEqual(4 - (pauseAt - 1), mainCalls);
                }
                finally
                {
                    resume.Set();
                    pending.GetAwaiter().GetResult();
                }
                Assert.AreEqual(pauseAt, workerCalls);
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Test]
        public void ScenePackHerbsRequireSingleMeshKits()
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(1);
            writer.Write(1);
            writer.Write("Grass");
            writer.Write(3);
            writer.Write(3);
            writer.Write(new byte[3 * 16]);
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)2);
            var kit = stream.ToArray();

            HerbLibrary Read(byte[] data)
            {
                using var buffer = new MemoryStream();
                using var header = new BinaryWriter(buffer);
                header.Write(1);
                header.Write(data.Length);
                header.Write(data);
                return new HerbLibrary(buffer.ToArray(), Array.Empty<string>());
            }

            CollectionAssert.AreEqual(new[] { 0, 1, 2 }, Read(kit).Models.Kit["Grass"].Indices);
            Assert.Throws<InvalidDataException>(() => Read(kit[..^1]));
            Assert.Throws<InvalidDataException>(() => Read(kit.Concat(new byte[4]).ToArray()));
            kit[0] = 2;
            Assert.Throws<InvalidDataException>(() => Read(kit));
            kit[0] = 1;
            kit[^2] = 3;
            Assert.Throws<InvalidDataException>(() => Read(kit));
        }

        [Test]
        public void ScenePackLodKeepsStableNestedDistanceBands()
        {
            var full = SceneLod.Read(new JArray());
            var coarse = new SceneLod((12, .5f));
            var fine = SceneLod.Read(JArray.Parse("[{'end':12,'keep':0.5},{'end':32,'keep':0.25}]"));
            var seen = new System.Collections.Generic.HashSet<int>();
            for (int i = -64; i < 64; i++)
            {
                var root = new UnityEngine.Vector3(i, 0, i * .125f);
                int end = fine.EndAt(root);
                seen.Add(end);
                Assert.AreEqual(0, full.EndAt(root));
                Assert.AreEqual(end, fine.EndAt(root + UnityEngine.Vector3.up));
                Assert.AreEqual(end == 12 ? 12 : 0, coarse.EndAt(root));
            }
            CollectionAssert.AreEquivalent(new[] { 0, 12, 32 }, seen);
            Assert.Throws<InvalidDataException>(() => new SceneLod((12, .5f), (12, .25f)));
            Assert.Throws<InvalidDataException>(() => new SceneLod((12, .5f), (32, .75f)));
            Assert.Throws<InvalidDataException>(() => new SceneLod((12, float.NaN)));
        }

        [UnityTest]
        public IEnumerator ScenePackRetiresResourcesBeforeFirstActivation()
        {
            var root = new UnityEngine.GameObject("Staged details");
            root.SetActive(false);
            var layer = root.AddComponent<SceneDetailLayer>();
            var mesh = layer.Own(new UnityEngine.Mesh());
            layer.Retire();
            yield return null;
            Assert.IsTrue(root == null);
            Assert.IsTrue(mesh == null);
        }

        [UnityTest]
        public IEnumerator ScenePackPressureReleasesDisabledDetailsButKeepsBattleSuspension()
        {
            var root = new UnityEngine.GameObject("Scene without gameplay");
            root.SetActive(false);
            var details = new UnityEngine.GameObject("Scene Details");
            try
            {
                var scene = root.AddComponent<Scene.GameScene>();
                var layer = details.AddComponent<SceneDetailLayer>();
                var mesh = layer.Own(new UnityEngine.Mesh());
                typeof(Scene.GameScene).GetProperty(nameof(scene.DetailLayer)).SetValue(scene, layer);
                scene.ShowDetails(true);
                scene.SuspendDetails(true);
                Assert.IsFalse(details.activeSelf);
                scene.TrimHiddenDetails();
                scene.SuspendDetails(false);
                Assert.AreSame(layer, scene.DetailLayer);
                Assert.IsTrue(details.activeSelf);

                scene.ShowDetails(false);
                Assert.AreSame(layer, scene.DetailLayer);
                scene.TrimHiddenDetails();
                Assert.IsNull(scene.DetailLayer);
                yield return null;
                yield return null;
                Assert.IsTrue(layer == null);
                Assert.IsTrue(mesh == null);
            }
            finally
            {
                if (details != null)
                {
                    UnityEngine.Object.Destroy(details);
                }
                UnityEngine.Object.Destroy(root);
            }
        }

        [Test]
        public void ScenePackBuiltInsFollowTheClientAndKeepPreferences()
        {
            string root = Path.Combine(UnityEngine.Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var legacy = new ScenePackStore(root, TestCatalog);
                var target = legacy.Install(ProbePackage("official", 99)).Target;
                var other = legacy.Install(ProbePackage("other")).Target;
                legacy.SetEnabled(target, false);
                int reads = 0;
                var betaBytes = ProbePackage("official", 3);
                var beta = new ScenePackStore(root, TestCatalog, ProbeBundle(root, betaBytes, () => reads++));
                Assert.AreEqual(2, beta.Installed().Count);
                Assert.IsFalse(beta.Installed().First().Enabled);
                Assert.AreEqual(3, beta.Inspect(target).Version.Build);
                Assert.Zero(reads);
                Assert.Throws<InvalidOperationException>(() => beta.PrepareImport(betaBytes, ScenePackTarget.Suffix));
                Assert.Throws<InvalidOperationException>(() => beta.Install(ProbePackage("official", 100)));
                Assert.Throws<InvalidOperationException>(() => beta.Uninstall(target));
                var preview = ScenePack.Parse(betaBytes, catalog: TestCatalog);
                Assert.Throws<InvalidOperationException>(() => beta.Active(preview).ToArray());
                beta.MoveBefore(other, target);
                beta.SetEnabled(target, true);
                Assert.Throws<InvalidOperationException>(() => beta.Active(preview).ToArray());
                beta.PreloadAsync(default).GetAwaiter().GetResult();
                Assert.Zero(reads);
                Assert.AreEqual(3, beta.Active().Last().Version.Build);
                Assert.AreEqual(1, reads);
                beta.SetEnabled(target, false);
                var stableBytes = ProbePackage("official", 2);
                var stable = new ScenePackStore(root, TestCatalog, ProbeBundle(root, stableBytes));
                Assert.IsFalse(stable.Installed().Last().Enabled);
                Assert.AreEqual("other", stable.Active().Single().Target.Id);
                stable.SetEnabled(target, true);
                var current = stable.Active().Last();
                Assert.AreEqual(2, current.Version.Build);
                File.WriteAllBytes(current.InstalledPath, betaBytes);
                File.SetLastWriteTimeUtc(current.InstalledPath, DateTime.UtcNow.AddMinutes(-2));
                Assert.AreEqual(2, stable.Read(target).Version.Build);
                CollectionAssert.AreEqual(stableBytes, File.ReadAllBytes(current.InstalledPath));
                var hotfix = ProbePackage("official", 2, requires: "other");
                var updated = new ScenePackStore(root, TestCatalog, ProbeBundle(root, hotfix));
                Assert.AreNotEqual(current.InstalledPath, updated.Read(target).InstalledPath);
                CollectionAssert.AreEqual(new[] { "other" }, updated.Read(target).Requires);
                updated.Uninstall(other);
                Assert.IsFalse(updated.Exists(other));
                Assert.IsTrue(updated.Exists(target));
                var added = new ScenePackStore(root, TestCatalog, ProbeBundle(root, ProbePackage("added")));
                Assert.IsTrue(added.Installed().Single(item => item.Target.Id == "added").Enabled);
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator ScenePackMenuRequiresHandlersAndShowsFivePerPage()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var original = ScenePackStore.Current;
            var settings = Get<Settings.GameSettings>();
            bool wasEnabled = settings.ToonSceneDetails;
            string root = Path.Combine(UnityEngine.Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var size = new UnityEngine.Vector2Int(1280, 720);
            var restoreSize = SetRenderSize(size);
            var resumeRead = new TaskCompletionSource<bool>();
            try
            {
                yield return WaitForRenderSize(size);
                var empty = new ScenePackStore(root, new SceneCatalog(Array.Empty<SceneCapability>()));
                ScenePackStore.Current = empty;
                settings.ToonSceneDetails = false;
                menu.ShowMenu();
                Call(menu, "ShowNativeSettings");
                Assert.IsFalse(View().Selectables.Any(control => control.name == "插件管理"));
                var handler = new SceneCapability(Probe.Target, true, (pack, rule, source, data, read) =>
                {
                    if (pack.Target.Id == "import")
                        resumeRead.Task.Wait(TimeSpan.FromSeconds(10));
                });
                var store = new ScenePackStore(root, new SceneCatalog(new[] { handler }), ProbeBundle(root, ProbePackage("probe-0")));
                ScenePackStore.Current = store;
                const string wrapped = "将原场景的平面花草和蕨叶换成立体植株，并在草地间点缀随风摇曳的野花。";
                string full = string.Concat(Enumerable.Repeat(wrapped, 5));
                store.Install(ProbePackage("probe-1", description: wrapped));
                string longTitle = new string('景', 80);
                store.Install(ProbePackage("probe-2", description: full, title: longTitle));
                store.Install(ProbePackage("probe-3", description: "短简介", title: longTitle));
                store.Install(ProbePackage("probe-4", description: full, title: "短标题"));
                store.Install(ProbePackage("probe-5"));
                Call(menu, "ShowNativeSettings");
                yield return Activate(ButtonFor("插件管理"), "pad");
                AssertVisibleControlsFit(View(), "插件管理");
                int Rows() => View().Selectables.Count(control => control.name.StartsWith("Toggle probe-", StringComparison.Ordinal));
                Assert.AreEqual(5, Rows());
                Assert.AreEqual("测试插件 probe-0", NativeLabel("Pack probe-0"));
                Assert.AreEqual("仅用于验证插件管理页面", NativeLabel("Description probe-0"));
                Assert.AreEqual("内置", NativeLabel("Built-in probe-0"));
                Assert.AreEqual(4, View().Selectables.Count(control => control.name == "卸载"));
                Assert.AreEqual("全局开关：", NativeLabel("Scene pack switch"));
                var summary = View().Content.GetComponentsInChildren<TMPro.TextMeshProUGUI>().Single(label => label.name == "Description probe-1");
                summary.ForceMeshUpdate();
                Assert.AreEqual(2, summary.textInfo.lineCount);
                Assert.IsFalse(summary.isTextTruncated);
                yield return CaptureSettingsNativeFrame(size, "Plugins-Disabled");
                string versionLabel = NativeLabel("Revision probe-2");
                var pack = NamedRow("Pack probe-2");
                yield return Activate(pack, "touch");
                Assert.IsFalse(pack.interactable);
                Assert.AreEqual("插件详情", NativeLabel("Dialog title"));
                Assert.AreEqual(versionLabel, NativeLabel("Pack version"));
                var detail = View().Content.GetComponentsInChildren<TMPro.TextMeshProUGUI>().Single(label => label.name == "Pack description");
                detail.ForceMeshUpdate();
                Assert.AreEqual($"{longTitle}\n\n{full}", detail.text);
                Assert.IsFalse(detail.isTextTruncated);
                var scroll = View().Scrolls.Single();
                Assert.Greater(scroll.content.rect.height, scroll.viewport.rect.height);
                yield return CaptureSettingsNativeFrame(size, "Plugin-Details");
                var pad = Gamepad.current;
                yield return PulseGamepadButton(pad, GamepadButton.DpadUp);
                yield return PulseGamepadButton(pad, GamepadButton.DpadDown);
                Assert.Greater(scroll.content.anchoredPosition.y, 0f);
                yield return PulseGamepadButton(pad, GamepadButton.DpadLeft);
                yield return Activate(ButtonFor("确定"), "pad");
                Assert.AreEqual(NamedRow("Pack probe-2").gameObject, UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject);
                yield return Activate(NamedRow("Pack probe-3"), "touch");
                Assert.AreEqual($"{longTitle}\n\n短简介", NativeLabel("Pack description"));
                yield return Activate(ButtonFor("确定"), "pad");
                yield return Activate(NamedRow("Pack probe-4"), "touch");
                Assert.AreEqual($"短标题\n\n{full}", NativeLabel("Pack description"));
                yield return Activate(ButtonFor("确定"), "pad");
                yield return Activate(ButtonFor("全局开关：已禁用"), "pad");
                Assert.IsTrue(settings.ToonSceneDetails);
                yield return CaptureSettingsNativeFrame(size, "Plugins-Enabled");
                yield return Activate(ButtonFor("下一页"), "mouse");
                Assert.AreEqual(1, Rows());
                yield return Activate(NamedRow("Pack probe-5"), "pad");
                Assert.AreEqual("测试插件 probe-5\n\n仅用于验证插件管理页面", NativeLabel("Pack description"));
                yield return Activate(ButtonFor("确定"), "pad");
                Assert.AreEqual(NamedRow("Pack probe-5").gameObject, UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject);
                yield return Activate(NamedRow("Toggle probe-5"), "pad");
                Assert.IsFalse(store.Installed().Last().Enabled);
                yield return Activate(ButtonFor("全局开关：已启用"), "mouse");
                Assert.IsFalse(settings.ToonSceneDetails);
                Assert.That(NativeLabel("Pack hint"), Does.Contain("已全局禁用插件"));
                yield return Activate(ButtonFor("全局开关：已禁用"), "pad");
                Assert.IsTrue(settings.ToonSceneDetails);
                Assert.AreEqual(5, store.Installed().Count(row => row.Enabled));
                Assert.IsFalse(store.Installed().Last().Enabled);
                yield return Activate(ButtonFor("上一页"), "pad");
                Assert.AreEqual(5, Rows());
                string path = Path.Combine(root, "import.pal3pack");
                File.WriteAllBytes(path, ProbePackage("import"));
                var pending = (Task)Call(menu, "ConfirmScenePackAsync", path);
                Assert.IsNull(View().Back);
                Assert.IsEmpty(View().Selectables);
                yield return NaturalOpeningKey(Key.Escape);
                Assert.AreEqual("导入插件", NativeLabel("Dialog title"));
                resumeRead.SetResult(true);
                yield return Wait(() => pending.IsCompleted, "plugin confirmation");
                pending.GetAwaiter().GetResult();
                yield return Activate(ButtonFor("取消"), "pad");
                Assert.AreEqual(5, Rows());
                Assert.AreEqual(6, store.Installed().Count);

                var retry = (Task)Call(menu, "ConfirmScenePackAsync", path);
                yield return Wait(() => retry.IsCompleted, "plugin retry");
                retry.GetAwaiter().GetResult();
                yield return Activate(ButtonFor("安装"), "pad");
                yield return Wait(() => store.Installed().Count == 7, "plugin installation");
                var imported = store.Installed().Last().Target;
                Assert.AreEqual("import", imported.Id);

                File.WriteAllBytes(path, ProbePackage("import", 2));
                var replace = (Task)Call(menu, "ConfirmScenePackAsync", path);
                yield return Wait(() => replace.IsCompleted, "plugin replacement confirmation");
                replace.GetAwaiter().GetResult();
                Assert.AreEqual(new Version(1, 0, 1), store.Inspect(imported).Version);
                yield return Activate(ButtonFor("替换"), "mouse");
                yield return Wait(() => store.Inspect(imported).Version == new Version(1, 0, 2), "plugin replacement");
                Assert.AreEqual(7, store.Installed().Count);

                // A full middle page puts the bottom row next to two active page buttons.
                for (int i = 7; i <= 10; i++)
                {
                    store.Install(ProbePackage($"probe-{i}"));
                }
                Call(menu, "ShowNativeSettings");
                yield return Activate(ButtonFor("下一页"), "pad");
                var last = NamedRow("Pack probe-9");
                var toggle = NamedRow("Toggle probe-9");
                Assert.AreSame(toggle, last.navigation.selectOnRight);
                Assert.AreSame(last, toggle.navigation.selectOnLeft);
                Assert.AreSame(ButtonFor("上一页"), ButtonFor("导入插件").navigation.selectOnRight);
                Assert.AreSame(ButtonFor("下一页"), ButtonFor("上一页").navigation.selectOnRight);
                yield return Activate(ButtonFor("上一页"), "pad");

                // An upgrade may remove a handler while the installed pack still has readable metadata.
                ScenePackStore.Current = new ScenePackStore(root, ScenePack.Catalog);
                Call(menu, "ShowNativeSettings");
                yield return null;
                Assert.AreEqual("当前版本不支持", NativeLabel("Revision probe-2"));
                yield return Activate(NamedRow("Pack probe-2"), "touch");
                Assert.AreEqual(versionLabel, NativeLabel("Pack version"));
                Assert.AreEqual($"{longTitle}\n\n当前版本不支持\n{full}", NativeLabel("Pack description"));
                yield return Activate(ButtonFor("确定"), "pad");

                ScenePackStore.Current = empty;
                Call(menu, "ShowNativeSettings");
                Assert.AreEqual("画面", NativeLabel("Settings section"));
                Assert.AreEqual(0, Rows());
            }
            finally
            {
                resumeRead.TrySetResult(true);
                ScenePackStore.Current = original;
                settings.ToonSceneDetails = wasEnabled;
                menu.HideMenu();
                restoreSize();
                Directory.Delete(root, true);
            }
        }

        [Test]
        public void ScenePackProfileEditsRestoreLiveObserversWhenRejected()
        {
            string root = Path.Combine(UnityEngine.Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            try
            {
                var store = new ScenePackStore(root, TestCatalog);
                var a = store.Install(ProbePackage("a")).Target;
                var b = store.Install(ProbePackage("b")).Target;
                string Live() => string.Join(",", store.Active().Select(pack => pack.Target.Id + pack.Version.Build));
                string applied = Live();
                int updates = 0;
                store.Changed += () =>
                {
                    applied = Live();
                    updates++;
                };
                store.SetEnabled(a, false);
                store.SetEnabled(a, false);
                Assert.AreEqual(1, updates);
                Assert.AreEqual("b1", applied);
                store.MoveBefore(b, a);
                Assert.AreEqual("b", store.Installed()[0].Target.Id);
                Assert.IsFalse(store.Installed()[1].Enabled);
                store.SetEnabled(a, true);
                Assert.AreEqual("b1,a1", applied);
                store.MoveBefore(b, null);
                Assert.AreEqual("a1,b1", applied);
                var profile = File.ReadAllBytes(store.ProfilePath);
                store.Changed += () => throw new InvalidOperationException("reject");
                void Reject(Action change)
                {
                    Assert.Throws<InvalidOperationException>(() => change());
                    Assert.AreEqual("a1,b1", applied);
                    Assert.AreEqual(applied, Live());
                    CollectionAssert.AreEqual(profile, File.ReadAllBytes(store.ProfilePath));
                }

                Reject(() => store.SetEnabled(a, false));
                Reject(() => store.MoveBefore(b, a));
                Reject(() => store.Install(ProbePackage("a", 2)));
                Reject(() => store.Uninstall(b));
                Reject(() => store.Install(ProbePackage("c")));
                Assert.AreEqual(2, store.Installed().Count);
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ScenePackRejectedRepairLeavesOriginalFileState(bool missing)
        {
            string root = Path.Combine(UnityEngine.Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            try
            {
                var store = new ScenePackStore(root, TestCatalog);
                var target = store.Install(ProbePackage("repair")).Target;
                var bytes = ProbePackage("repair", 2);
                string path = store.Install(bytes).InstalledPath;
                if (missing)
                {
                    File.Delete(path);
                }
                else
                {
                    File.WriteAllBytes(path, new byte[] { 9 });
                }
                var observed = new System.Collections.Generic.List<int>();
                void Reject() => throw new InvalidOperationException("reject repair");
                store.Changed += () => observed.Add(store.Active().SingleOrDefault()?.Version.Build ?? 0);
                store.Changed += Reject;
                Assert.Throws<InvalidOperationException>(() => store.Install(bytes));
                CollectionAssert.AreEqual(new[] { 2, 0 }, observed);
                Assert.AreEqual(!missing, File.Exists(path));
                if (!missing)
                {
                    CollectionAssert.AreEqual(new byte[] { 9 }, File.ReadAllBytes(path));
                }
                Assert.IsEmpty(new ScenePackStore(root, TestCatalog).Active());
                store.Changed -= Reject;
                store.Install(bytes);
                Assert.AreEqual(2, store.Read(target).Version.Build);
                Assert.AreEqual(1, Directory.GetFiles(root, "*.pal3pack", SearchOption.AllDirectories).Length);
                Assert.IsEmpty(Directory.GetFiles(root, "*.tmp", SearchOption.AllDirectories));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Test]
        public void ScenePackAddAfterDisableStartsANewChain()
        {
            var handler = new SceneCapability(Probe.Target, true, Probe.Decode, append: true);
            var catalog = new SceneCatalog(new[] { handler });
            ScenePack Pack(string id, string mode) => ScenePack.Parse(ProbePackage(id, mode: mode), catalog: catalog);
            var packs = new[] { Pack("first", "replace"), Pack("stop", "disable"), Pack("second", "add"), Pack("third", "add") };
            var map = new Core.DataReader.Scn.ScnSceneInfo();
            Assert.IsFalse(new ScenePackPlan(map, 1, packs.Take(2)).HasEffects);
            var plan = new ScenePackPlan(map, 1, packs);
            CollectionAssert.AreEqual(new[] { "second", "third" }, plan.Chain(Probe.Target, 0).Select(w => w.Pack.Target.Id));
        }

        [TestCase("add")]
        [TestCase("merge")]
        public void ScenePackInspectionChecksModeWithoutDecoding(string mode)
        {
            string root = Path.Combine(UnityEngine.Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var handler = new SceneCapability(Probe.Target, true, Probe.Decode, merge: true, append: true);
                var previous = new ScenePackStore(root, new SceneCatalog(new[] { handler }));
                var bytes = ProbePackage("feature", mode: mode);
                var target = previous.Install(bytes).Target;
                var bundled = new ScenePackStore(root, TestCatalog, ProbeBundle(root, bytes));
                Assert.IsFalse(bundled.Inspect(target).Supported);
                var current = new ScenePackStore(root, TestCatalog);
                Assert.IsFalse(current.Inspect(target).Supported);
                Assert.Throws<InvalidDataException>(() => current.Read(target));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Test]
        public void ScenePackUninstallWhilePreloadHasAnOpenRevision()
        {
            string root = Path.Combine(UnityEngine.Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var pack = new ScenePackStore(root, TestCatalog).Install(ProbePackage("loading"));
                using var reading = new System.Threading.ManualResetEventSlim();
                using var resume = new System.Threading.ManualResetEventSlim();
                var handler = new SceneCapability(Probe.Target, true, (p, rule, path, data, read) =>
                {
                    reading.Set();
                    resume.Wait(TimeSpan.FromSeconds(10));
                });
                var store = new ScenePackStore(root, new SceneCatalog(new[] { handler }));
                var task = store.PreloadAsync(default);
                try
                {
                    Assert.IsTrue(reading.Wait(TimeSpan.FromSeconds(5)));
                    store.Uninstall(pack.Target);
                }
                finally
                {
                    resume.Set();
                    task.GetAwaiter().GetResult();
                }
                Assert.IsFalse(File.Exists(pack.InstalledPath));
                Assert.IsNull(store.Read(pack.Target));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Test]
        public void ScenePackPreloadRetainsValidNeighborsOfDamagedPack()
        {
            string root = Path.Combine(UnityEngine.Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            try
            {
                var setup = new ScenePackStore(root, TestCatalog);
                var first = setup.Install(ProbePackage("a"));
                var damaged = setup.Install(ProbePackage("b"));
                var last = setup.Install(ProbePackage("c"));
                File.WriteAllBytes(damaged.InstalledPath, new byte[] { 0 });
                int calls = 0;
                var probe = new SceneCapability(Probe.Target, true, (pack, rule, source, data, read) => calls++);
                var store = new ScenePackStore(root, new SceneCatalog(new[] { probe }));
                store.PreloadAsync(default).GetAwaiter().GetResult();
                Assert.AreEqual(2, calls);
                store.Read(first.Target);
                store.Read(last.Target);
                Assert.AreEqual(2, calls);
                Assert.Throws<InvalidDataException>(() => store.Read(damaged.Target));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Test]
        public void ScenePackInspectionAndReplacementAvoidDecodingOldContent()
        {
            string root = Path.Combine(UnityEngine.Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            try
            {
                var store = new ScenePackStore(root, TestCatalog);
                var target = store.Install(ProbePackage("disabled")).Target;
                store.SetEnabled(target, false);
                int calls = 0;
                var probe = new SceneCapability(Probe.Target, true, (pack, rule, source, data, read) => calls++);
                var other = new ScenePackStore(root, new SceneCatalog(new[] { probe }));
                Assert.AreEqual(1, other.Inspect(target).Version.Build);
                Assert.IsEmpty(other.Active());
                Assert.Zero(calls);
                string empty = "{\"game\":\"" + Constants.GameConstants.AppName + "\",\"packs\":[]}";
                File.WriteAllText(store.ProfilePath, empty);
                var folder = Path.Combine(root, "ScenePacks", Constants.GameConstants.AppName, target.Id);
                File.WriteAllText(Path.Combine(folder, "active"), "broken");
                other.Install(ProbePackage("disabled", 2));
                Assert.AreEqual(empty, File.ReadAllText(store.ProfilePath));
                Assert.IsFalse(other.Installed().Single().Enabled);
                Assert.AreEqual(1, calls);
                Assert.AreEqual(1, Directory.GetFiles(folder, "*.pal3pack").Length);
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Test]
        public void ScenePackModulesAreIsolatedAcrossBuilds()
        {
            int decodes = 0;
            int completions = 0;
            void Complete(ScenePack pack, ScenePackRule[] rules, Func<string, int, byte[]> read, Func<string, bool> exists)
            {
                Assert.AreEqual(1, rules.Length);
                Assert.IsFalse(rules[0].disable);
                completions++;
            }

            SceneCatalog Module(string name) => new(new[]
            {
                new SceneCapability("scene:/current/" + name, false, (pack, rule, path, data, read) =>
                {
                    Assert.AreEqual(5, (int)data["strength"]);
                    decodes++;
                }, finish: Complete),
                Probe
            });

            static byte[] Package(string target, int version)
            {
                using var data = new MemoryStream();
                using (var zip = new ZipArchive(data, ZipArchiveMode.Create, true))
                {
                    using var writer = new StreamWriter(zip.CreateEntry("manifest.json").Open());
                    writer.Write(@"{""formatVersion"":1,""id"":""sample"",""title"":""示例"",""description"":""替换场景内容"",""games"":[""PAL3"",""PAL3A""],""version"":""1.0." + version +
                        @""",""entries"":[{""target"":""scene:/current/" + target +
                        @""",""mode"":""disable""},{""target"":""scene:/current/" + target +
                        @""",""value"":{""strength"":5}},{""target"":""scene:/current/probe"",""value"":{}}]}");
                }
                return data.ToArray();
            }

            string root = Path.Combine(UnityEngine.Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var old = new ScenePackStore(root, Module("one"));
                var next = new ScenePackStore(root, Module("two"));
                var target = old.Install(Package("one", 2)).Target;
                Assert.Throws<NotSupportedException>(() => next.Read(target));
                var info = next.Inspect(target);
                Assert.IsFalse(info.Supported);
                Assert.AreEqual("示例", info.Title);
                Assert.AreEqual("替换场景内容", info.Description);
                next.Install(Package("two", 1));
                Assert.AreEqual(1, next.Read(target).Version.Build);
                Assert.Throws<NotSupportedException>(() => old.Read(target));
                Assert.AreEqual(2, decodes);
                Assert.AreEqual(decodes, completions);
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Test]
        public void ScenePackUnreadableProfilePausesActivationWithoutLosingChoices()
        {
            string root = Path.Combine(UnityEngine.Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            var store = new ScenePackStore(root, TestCatalog);
            try
            {
                var target = store.Install(ProbePackage("test")).Target;
                using (File.Open(store.ProfilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    Assert.IsEmpty(store.Active());
                    Assert.IsFalse(store.Installed(out bool editable).Single().Enabled);
                    Assert.IsFalse(editable);
                }
                Assert.AreEqual(target.Id, store.Active().Single().Target.Id);
                byte[] original = File.ReadAllBytes(store.ProfilePath);
                using (File.Open(store.ProfilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    store.Uninstall(target);
                    Assert.IsFalse(store.Exists(target));
                }
                CollectionAssert.AreEqual(original, File.ReadAllBytes(store.ProfilePath));
                Assert.IsEmpty(store.Active());
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        private static byte[] SceneFilePackage(string path, byte[] bytes, string selector, bool corrupt = false)
        {
            using var data = new MemoryStream();
            using (var zip = new ZipArchive(data, ZipArchiveMode.Create, true))
            {
                var manifest = new JObject
                {
                    ["formatVersion"] = 1,
                    ["id"] = "test",
                    ["version"] = "1.0.0",
                    ["games"] = new JArray("PAL3", "PAL3A"),
                    ["entries"] = new JArray(new JObject { ["target"] = Probe.Target, ["value"] = new JObject() }),
                    ["sha256"] = new JObject { [path] = corrupt ? new string('0', 64) : ScenePack.Digest(bytes) }
                };
                if (selector != null)
                {
                    manifest["load"] = new JObject { ["scene"] = new JArray(selector) };
                }
                using (var stream = zip.CreateEntry(path).Open())
                {
                    stream.Write(bytes, 0, bytes.Length);
                }
                using (var writer = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
                {
                    writer.Write(manifest.ToString());
                }
            }
            return data.ToArray();
        }

        [TestCase(12)]
        [TestCase(14)]
        public void ScenePackRejectsUnsupportedSceneCompressionBeforeReplacement(int method)
        {
            const string path = "tiles/a.bin";
            var tile = new byte[] { 1, 2, 3, 4 };
            byte[] package = SceneFilePackage(path, tile, "tiles/");
            var root = Path.Combine(UnityEngine.Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            try
            {
                var store = new ScenePackStore(root, TestCatalog);
                var original = store.Install(package);
                // ZipArchive writes the tile first and no ZIP comment. Change its compression
                // method in both headers without touching the readable manifest.
                int directory = BitConverter.ToInt32(package, package.Length - 6);
                Assert.AreEqual(0x02014b50, BitConverter.ToInt32(package, directory));
                package[8] = (byte)method;
                package[directory + 10] = (byte)method;
                Assert.Throws<InvalidDataException>(() => store.PrepareImport(package, ScenePackTarget.Suffix));
                var active = new ScenePackStore(root, TestCatalog).Active().Single();
                Assert.AreEqual(original.InstalledPath, active.InstalledPath);
                using var files = new ScenePack.SceneFiles();
                CollectionAssert.AreEqual(tile, files.Read(active, path, tile.Length));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Test]
        public void ScenePackSceneFilesAreDeferredVerifiedAndUnavailableToEagerDecoders()
        {
            const string path = "tiles/a.bin";
            var bytes = new byte[1024 * 1024];
            byte[] Package(string selector, bool corrupt = false) => SceneFilePackage(path, bytes, selector, corrupt);

            var eager = new SceneCapability(Probe.Target, true, (pack, rule, source, value, read) => read(path, bytes.Length));
            var catalog = new SceneCatalog(new[] { eager });
            Assert.Greater(ScenePack.Parse(Package(null), catalog: catalog).ContentBytes, bytes.Length);
            Assert.Throws<InvalidDataException>(() => ScenePack.Parse(Package("tiles/"), catalog: catalog));
            Assert.Throws<InvalidDataException>(() => ScenePack.Parse(Package("tile"), catalog: TestCatalog));
            var root = Path.Combine(UnityEngine.Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            try
            {
                var store = new ScenePackStore(root, TestCatalog);
                byte[] snapshot = Package("tiles/");
                var preview = ScenePack.Parse(snapshot, catalog: TestCatalog);
                Array.Clear(snapshot, 0, snapshot.Length);
                using (var reader = new ScenePack.SceneFiles())
                {
                    var active = store.Active(preview).Single();
                    Assert.IsNull(active.InstalledPath);
                    Assert.Throws<InvalidDataException>(() => reader.Read(active, path, 16));
                    CollectionAssert.AreEqual(bytes, reader.Read(active, path, bytes.Length));
                    var invalid = ScenePack.Parse(Package(path, corrupt: true), catalog: TestCatalog);
                    Assert.Throws<InvalidDataException>(() => reader.Read(invalid, path, bytes.Length));
                    Assert.IsEmpty(store.Installed());
                }
                var pack = store.Install(Package("tiles/"));
                Assert.Less(pack.ContentBytes, 1024);
                using var files = new ScenePack.SceneFiles();
                Assert.IsNull(files.Read(pack, "manifest.json", 1024));
                Assert.Throws<InvalidDataException>(() => files.Read(pack, path, 16));
                Assert.AreEqual(bytes.Length, files.Read(pack, path, bytes.Length).Length);
                var changed = store.Install(Package(path, corrupt: true));
                Assert.Throws<InvalidDataException>(() => files.Read(changed, path, bytes.Length));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Test]
        public void ScenePackBudgetFollowsDeviceAndPressureDiscardsPendingPreloads()
        {
            const int mib = 1024 * 1024;
            var root = Path.Combine(UnityEngine.Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            try
            {
                var setup = new ScenePackStore(root, TestCatalog);
                Assert.AreEqual(24 * mib, setup.CacheBudget);
                Assert.AreEqual(16 * mib, new ScenePackStore(root, TestCatalog, deviceMemoryMiB: 2048).CacheBudget);
                var target = setup.Install(ProbePackage("test")).Target;
                int calls = 0;
                var handler = new SceneCapability(Probe.Target, true, (pack, rule, source, value, read) => calls++);
                var store = new ScenePackStore(root, new SceneCatalog(new[] { handler }), deviceMemoryMiB: 8192);
                Assert.AreEqual(48 * mib, store.CacheBudget);
                store.PreloadAsync(default).GetAwaiter().GetResult();
                Assert.AreEqual(1, calls);
                store.TrimCache();
                Assert.AreEqual(16 * mib, store.CacheBudget);
                var pack = store.Read(target);
                Assert.AreEqual(2, calls);
                Assert.AreSame(pack, store.Read(target));
                store.TrimCache();
                Assert.AreNotSame(pack, store.Active().Single());
                Assert.AreEqual(3, calls);
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        private static byte[] SizedProbePackage(string id, int mebibytes, bool compress)
        {
            using var data = new MemoryStream();
            using (var zip = new ZipArchive(data, ZipArchiveMode.Create, true))
            {
                using (var file = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
                {
                    file.Write(@"{""formatVersion"":1,""id"":""" + id +
                        @""",""games"":[""PAL3"",""PAL3A""],""version"":""1.0.0"",""entries"":[{""target"":""scene:/current/probe"",""mode"":""disable""}]}");
                }
                using var stream = zip.CreateEntry("extra.bin", compress ? CompressionLevel.Fastest : CompressionLevel.NoCompression).Open();
                var buffer = new byte[1024 * 1024];
                for (int i = 0; i < mebibytes; i++)
                {
                    stream.Write(buffer, 0, buffer.Length);
                }
            }
            return data.ToArray();
        }

        [Test]
        public void ScenePackActivationReusesPreloadedPacksBeyondCacheCapacityInProfileOrder()
        {
            string root = Path.Combine(UnityEngine.Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            var setup = new ScenePackStore(root, TestCatalog);
            try
            {
                string[] ids = { "a", "b", "c" };
                foreach (string id in ids)
                {
                    setup.Install(SizedProbePackage(id, 9, true));
                }
                var store = new ScenePackStore(root, TestCatalog);
                store.PreloadAsync(default).GetAwaiter().GetResult();
                var second = store.Read(ScenePackTarget.FromDirectory("b"));
                var third = store.Read(ScenePackTarget.FromDirectory("c"));
                var active = store.Active().ToArray();
                CollectionAssert.AreEqual(ids, active.Select(pack => pack.Target.Id));
                Assert.AreSame(second, active[1]);
                Assert.AreSame(third, active[2]);
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Test]
        public void ScenePackCacheUsesExpandedContentAndChecksRevisionBeforeReuse()
        {
            var root = Path.Combine(UnityEngine.Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            var store = new ScenePackStore(root, TestCatalog);
            try
            {
                var large = store.Install(SizedProbePackage("large", 2, false));
                Assert.AreSame(large, store.Read(large.Target));
                var compressed = store.Install(SizedProbePackage("compressed", 12, true));
                Assert.AreSame(large, store.Read(large.Target));
                store.Install(SizedProbePackage("another", 11, true));
                Assert.AreSame(large, store.Read(large.Target));
                Assert.AreNotSame(compressed, store.Read(compressed.Target));
                File.SetLastWriteTimeUtc(large.InstalledPath, DateTime.UtcNow.AddMinutes(-5));
                Assert.AreNotSame(large, store.Read(large.Target));
                File.WriteAllBytes(large.InstalledPath, new byte[] { 0 });
                Assert.Throws<InvalidDataException>(() => store.Read(large.Target));
                store.Uninstall(large.Target);
                Assert.IsNull(store.Read(large.Target));
            }
            finally
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, true);
                }
            }
        }

        [Test]
        public void ScenePackStagingCanBeDiscardedWithoutPublishingOrNotifying()
        {
            string root = Path.Combine(UnityEngine.Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            try
            {
                var store = new ScenePackStore(root, TestCatalog);
                var current = store.Install(ProbePackage("staged"));
                byte[] profile = File.ReadAllBytes(store.ProfilePath);
                int changes = 0;
                store.Changed += () => changes++;
                var pending = store.PrepareImport(ProbePackage("staged", 2), ScenePackTarget.Suffix);
                string[] Temps() => Directory.GetFiles(root, "*.tmp", SearchOption.AllDirectories);
                using (Task.Run(pending.Stage).GetAwaiter().GetResult())
                {
                    Assert.AreEqual(1, Temps().Length);
                    Assert.AreSame(current, store.Read(current.Target));
                }
                Assert.IsEmpty(Temps());
                using (var changed = pending.Stage())
                {
                    File.Delete(Temps().Single());
                    Assert.Throws<InvalidDataException>(() => changed.Apply());
                }
                Assert.Zero(changes);
                CollectionAssert.AreEqual(profile, File.ReadAllBytes(store.ProfilePath));
                using (var accepted = pending.Stage())
                {
                    var installed = accepted.Apply();
                    Assert.AreSame(installed, store.Read(current.Target));
                    Assert.Throws<ObjectDisposedException>(() => accepted.Apply());
                }
                Assert.AreEqual(1, changes);
                Assert.IsEmpty(Temps());
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Test]
        public void ScenePackDisabledSummaryTracksRevisionAndFileChanges()
        {
            string root = Path.Combine(UnityEngine.Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            try
            {
                var writer = new ScenePackStore(root, TestCatalog);
                var pack = writer.Install(ProbePackage("summary"));
                writer.SetEnabled(pack.Target, false);
                var store = new ScenePackStore(root, TestCatalog);
                var first = store.Inspect(pack.Target);
                Assert.AreSame(first.Version, store.Inspect(pack.Target).Version);
                File.SetLastWriteTimeUtc(pack.InstalledPath, DateTime.UtcNow.AddMinutes(-2));
                Assert.AreNotSame(first.Version, store.Inspect(pack.Target).Version);
                var next = writer.Install(ProbePackage("summary", 2));
                var changed = store.Inspect(pack.Target);
                Assert.AreEqual(2, changed.Version.Build);
                store.TrimCache();
                Assert.AreNotSame(changed.Version, store.Inspect(pack.Target).Version);
                File.WriteAllBytes(next.InstalledPath, new byte[] { 0 });
                Assert.Throws<InvalidDataException>(() => store.Inspect(pack.Target));
                Assert.IsEmpty(store.Active());
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Test]
        public void ScenePackPlatformReplacesOneFileWithoutVersionOrdering()
        {
            byte[] Pack(int version, string target)
            {
                using var data = new MemoryStream();
                using (var zip = new ZipArchive(data, ZipArchiveMode.Create, true))
                {
                    using var file = new StreamWriter(zip.CreateEntry("manifest.json").Open());
                    file.Write(@"{""formatVersion"":1,""id"":""test.scope"",""games"":[""PAL3"",""PAL3A""],""version"":""1.0." + version +
                        @""",""entries"":[{""target"":""scene:/current/" + target +
                        @""",""mode"":""disable"",""scope"":{""include"":[{""city"":""test""}]}}]}");
                }
                return data.ToArray();
            }

            var root = Path.Combine(UnityEngine.Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            var store = new ScenePackStore(root, TestCatalog);
            try
            {
                var v1 = store.Install(Pack(1, "probe"));
                var rule = v1.Rules.entries.Single();
                var map = new Core.DataReader.Scn.ScnSceneInfo { CityName = "test" };
                Assert.GreaterOrEqual(rule.Match(map, 0), 0);
                map.CityName = "other";
                Assert.AreEqual(-1, rule.Match(map, 0));
                var candidate = Pack(2, "probe");
                var pending = store.PrepareImport(candidate, ScenePackTarget.Suffix);
                candidate[0] ^= 1;
                Assert.Throws<InvalidDataException>(() => pending.Stage());
                Assert.AreSame(v1, store.Read(v1.Target));
                var reader = new ScenePackStore(root, TestCatalog);
                reader.PreloadAsync(default).GetAwaiter().GetResult();
                Assert.AreEqual(1, reader.Read(v1.Target).Version.Build);
                var pendingLoad = new ScenePackStore(root, TestCatalog);
                pendingLoad.PreloadAsync(default).GetAwaiter().GetResult();
                var update = store.PrepareImport(Pack(2, "probe"), ScenePackTarget.Suffix);
                using (var staged = update.Stage())
                {
                    staged.Apply();
                }
                Assert.AreEqual(2, pendingLoad.Read(v1.Target).Version.Build);
                Assert.AreEqual(2, reader.Read(v1.Target).Version.Build);
                using (var staged = update.Stage())
                {
                    staged.Apply();
                }
                Assert.Throws<NotSupportedException>(() => store.Install(Pack(3, "unknown")));
                Assert.AreEqual(2, store.Read(v1.Target).Version.Build);
                var directory = Path.Combine(root, "ScenePacks", Constants.GameConstants.AppName, v1.Target.Id);
                Assert.AreEqual(1, Directory.GetFiles(directory, "*.pal3pack").Length);
                var lower = store.Install(Pack(1, "probe"));
                Assert.AreEqual(1, store.Inspect(v1.Target).Version.Build);
                Assert.AreEqual(1, Directory.GetFiles(directory, "*.pal3pack").Length);
                File.WriteAllBytes(lower.InstalledPath, new byte[] { 1 });
                Assert.IsEmpty(new ScenePackStore(root, TestCatalog).Active());
                store.Install(Pack(2, "probe"));
                Assert.AreEqual(2, store.Read(v1.Target).Version.Build);
                store.Uninstall(v1.Target);
                Assert.IsEmpty(store.Active());
            }
            finally
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, true);
                }
            }
        }
    }
}
#endif
