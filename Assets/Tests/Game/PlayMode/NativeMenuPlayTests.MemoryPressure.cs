// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using BattleEditor;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.DataReader.Nav;
    using Core.DataReader.Pol;
    using Core.FileSystem;
    using Data;
    using Engine.Services;
    using GameSystems.Battle;
    using NUnit.Framework;
    using Rendering.Renderer;
    using ResourceBrowser;
    using Scene;
    using Settings;
    using State;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        // BootAndEnter reuses the resource provider. Simulate a fresh session for these
        // tests even if an earlier test has sent an application-wide low-memory warning.
        private sealed class RoomCacheScope : IDisposable
        {
            private readonly RoomTransitionCache _cache = Get<GameResourceProvider>().RoomCache;
            private readonly bool _pressure;
            private readonly bool _retain;

            public RoomCacheScope(bool materialsOnly = false)
            {
                _pressure = (bool)Field(_cache, "_underMemoryPressure");
                _retain = (bool)Field(_cache, "_retainModel");
                Set("_underMemoryPressure", false);
                if (materialsOnly)
                    Set("_retainModel", false);
            }

            public void Dispose()
            {
                _cache.Clear();
                Set("_underMemoryPressure", _pressure);
                Set("_retainModel", _retain);
            }

            private void Set(string name, bool value) => typeof(RoomTransitionCache).GetField(name, Members).SetValue(_cache, value);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ParallelSceneInputsMatchSequentialLoadsAfterCacheRetirement()
        {
            yield return BootAndEnter();
            using var scope = new RoomCacheScope();
            var resources = Get<GameResourceProvider>();
            if (!resources.RoomCache.CanOverlapLoads)
                Assert.Ignore("Parallel scene loading requires a supported Toon device.");
#if PAL3
            const string city = "m18";
#elif PAL3A
            const string city = "m08";
#endif
            var first = SceneStorageLoad(city, "1");
            var info = first.GetSceneInfo();
            string polPath = SceneBase.GetModelPrefix(info) + ".pol";
            string navPath = FileConstants.GetNavFileVirtualPath(info.CityName, info.Model);
            var model = resources.GetGameResourceFile<PolFile>(polPath);
            var navigation = resources.GetGameResourceFile<NavFile>(navPath);
            Assert.IsNull(resources.PrepareSceneFile<PolFile>(polPath));
            Assert.IsNull(resources.PrepareSceneFile<NavFile>(navPath));

            var view = (PolyModelRenderer)Field(first, "_sceneModel");
            var meshes = Geometry(view);
            var pixels = Pixels(view);
            Assert.That(meshes.Length, Is.GreaterThan(32));
            Assert.That(pixels.Length, Is.GreaterThan(32));
            SceneStorageLoad("m02", "1");
            yield return null;

            // A failed or abandoned destination must not replace the live files.
            using (var missing = resources.PrepareSceneFile<PolFile>(polPath + ".missing"))
            {
                Assert.IsNotNull(missing);
                Assert.Throws<System.IO.FileNotFoundException>(() => missing.Publish(resources));
            }
            using (var abandoned = resources.PrepareSceneFile<PolFile>(polPath))
                Assert.IsNotNull(abandoned);
            using (var retry = resources.PrepareSceneFile<PolFile>(polPath))
                Assert.IsNotNull(retry);

            using var serial = new RoomCacheScope(materialsOnly: true);
            Assert.IsNull(resources.PrepareSceneFile<PolFile>(polPath));
            var second = SceneStorageLoad(city, "1");
            var reloaded = (PolyModelRenderer)Field(second, "_sceneModel");
            var otherModel = resources.GetGameResourceFile<PolFile>(polPath);
            var otherNavigation = resources.GetGameResourceFile<NavFile>(navPath);
            Assert.AreNotSame(model, otherModel);
            Assert.AreNotSame(navigation, otherNavigation);
            Assert.AreEqual(GameResourceProvider.SceneDigest(model), GameResourceProvider.SceneDigest(otherModel));
            Assert.AreEqual(GameResourceProvider.SceneDigest(navigation), GameResourceProvider.SceneDigest(otherNavigation));
            CollectionAssert.AreEqual(meshes, Geometry(reloaded));
            CollectionAssert.AreEqual(pixels, Pixels(reloaded));

            static Array Geometry(PolyModelRenderer renderer) =>
                renderer.GetComponentsInChildren<UnityEngine.MeshFilter>(true)
                    .Select(f => (f.name, f.sharedMesh.vertexCount, f.sharedMesh.GetIndexCount(0), f.sharedMesh.bounds))
                    .ToArray();

            static Array Pixels(PolyModelRenderer renderer) =>
                renderer.SourceTextures.OrderBy(p => p.Key, StringComparer.Ordinal)
                    .Select(p => (p.Key, p.Value?.Width, p.Value?.Height, p.Value?.IsFullyOpaque, p.Value?.GetPixel(0, 0)))
                    .ToArray();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneCollectionWaitsForDestroyAndCombinesSameFrameTransitions()
        {
            yield return BootAndEnter();
            var scenes = Get<SceneManager>();
            var camera = Get<global::Pal3.Game.Camera.CameraManager>();
            var curtain = (UnityEngine.UIElements.VisualElement)Field(camera, "_curtainImage");
            var original = curtain.style.backgroundColor.value;
#if PAL3
            const string street = "b";
            const string room = "1n01";
#elif PAL3A
            const string street = "q01";
            const string room = "n04";
#endif
            try
            {
                var previous = SceneStorageLoad("m02", "1");
                yield return null;
                Assert.That(scenes.CollectionPending, Is.False);
                curtain.style.backgroundColor = UnityEngine.Color.clear;
                var intermediate = SceneStorageLoad("q01", street);
                SceneStorageLoad("q01", room);
                Assert.That(previous != null && intermediate != null, Is.True);
                scenes.CollectRetiredScene(covered: true);
                Assert.That(scenes.CollectionPending, Is.True, "Destroy has not finished");
                int before = GC.CollectionCount(0);
                yield return null;
                Assert.That(previous == null && intermediate == null, Is.True);
                Assert.That(scenes.CollectionPending, Is.False);
                Assert.That(GC.CollectionCount(0), Is.GreaterThan(before), "The small room must not cancel the city change");

                curtain.style.backgroundColor = new UnityEngine.Color(0, 0, 0, .5f);
                Assert.That(camera.IsCurtainOpaque, Is.False);
                SceneStorageLoad("q01", street);
                curtain.style.backgroundColor = UnityEngine.Color.black;
                Assert.That(camera.IsCurtainOpaque, Is.True);
                before = GC.CollectionCount(0);
                yield return null;
                Assert.That(scenes.CollectionPending, Is.False);
                Assert.That(GC.CollectionCount(0), Is.GreaterThan(before), "Covered return to the street");

                before = GC.CollectionCount(0);
                scenes.CollectRetiredScene(covered: true);
                Assert.That(GC.CollectionCount(0), Is.EqualTo(before), "A drained request cannot trigger another collection");
            }
            finally
            {
                curtain.style.backgroundColor = original;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator RoomReturnRestoresOnlyTheStaticModelAndReleasesItOnMemoryPressure()
        {
            yield return BootAndEnter();
            var resources = Get<GameResourceProvider>();
            if (!resources.GetMaterialManager().UsesToonRendering || !Engine.Utilities.UnityEngineUtility.IsDesktopDevice())
                Assert.Ignore("Static scene retention requires desktop Toon rendering.");
#if PAL3
            const string street = "b";
            const string room = "1n01";
#elif PAL3A
            const string street = "q01";
            const string room = "n04";
#endif
            using var scope = new RoomCacheScope();
            var first = SceneStorageLoad("q01", street);
            var layer = first.DetailLayer;
            bool expectDetails = layer != null && layer.Snow == null;
            var model = (PolyModelRenderer)Field(first, "_sceneModel");
            var filters = model.GetComponentsInChildren<UnityEngine.MeshFilter>();
            Assert.That(filters, Is.Not.Empty);
            Assert.That(Field(model, "_waterAnimation"), Is.Not.Null);
            SceneStorageLoad("q01", room);
            Assert.That(model.gameObject.activeSelf, Is.False);
            Assert.That(Field(model, "_waterAnimation"), Is.Null);
            yield return null;
            Assert.That(first == null, Is.True);
            if (expectDetails)
            {
                Assert.That(layer != null, Is.True, "The suspended street must retain its detail layer.");
                Assert.That(layer.gameObject.activeSelf, Is.False);
            }
            // Detail packs can replace meshes for the lifetime of the active street.
            // Compare the retained originals at the same point in both room visits.
            var meshes = filters.Select(m => m.sharedMesh).ToArray();
            Assert.That(meshes.All(mesh => mesh != null), Is.True);
            var returned = SceneStorageLoad("q01", street);
            Assert.That(Field(returned, "_sceneModel"), Is.SameAs(model));
            if (expectDetails)
            {
                Assert.That(returned.DetailLayer, Is.SameAs(layer));
                Assert.That(layer.gameObject.activeInHierarchy, Is.True);
            }
            Assert.That(model.gameObject.activeInHierarchy, Is.True);
            Assert.That(model.GetComponentsInChildren<UnityEngine.MeshFilter>(), Is.EqualTo(filters));
            Assert.That(Field(model, "_waterAnimation"), Is.Not.Null);

            SceneStorageLoad("q01", room);
            Assert.That(filters.Select(m => m.sharedMesh), Is.EqualTo(meshes));
            Call(Pal3.Instance, "OnLowMemory");
            yield return null;
            Assert.That(model == null, Is.True);
            Assert.That(layer == null, Is.True);
            Assert.That(meshes.All(mesh => mesh == null), Is.True);
            var rebuilt = SceneStorageLoad("q01", street);
            var replacement = (PolyModelRenderer)Field(rebuilt, "_sceneModel");
            Assert.That(replacement, Is.Not.SameAs(model));
            SceneStorageLoad("q01", room);
            yield return null;
            Assert.That(replacement == null, Is.True, "Memory pressure must prevent immediate re-caching.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator RoomReturnReusesTheActiveStreetDetailLayer()
        {
            yield return BootAndEnter();
            if (!Get<GameResourceProvider>().GetMaterialManager().UsesToonRendering ||
                !Engine.Utilities.UnityEngineUtility.IsDesktopDevice())
                Assert.Ignore("Static scene retention requires desktop Toon rendering.");
#if PAL3
            const string city = "q01";
            const string room = "1n01";
#elif PAL3A
            const string city = "q09";
            const string room = "bn01";
#endif
            using var scope = new RoomCacheScope();
            var settings = Get<GameSettings>();
            bool details = settings.ToonSceneDetails;
            bool snow = settings.ToonSnow;
            try
            {
                settings.ToonSceneDetails = true;
                settings.ToonSnow = false;
                var street = SceneStorageLoad(city, "b");
                var layer = street.DetailLayer;
                Assert.That(layer != null && layer.isActiveAndEnabled, Is.True);
                Assert.That(layer.Snow, Is.Null);

                SceneStorageLoad(city, room);
                yield return null;
                Assert.That(street == null, Is.True);
                Assert.That(layer != null, Is.True);
                Assert.That(layer.gameObject.activeSelf, Is.False);
                Assert.That(SceneStorageLoad(city, "b").DetailLayer, Is.SameAs(layer));
                Assert.That(layer.isActiveAndEnabled, Is.True);

                SceneStorageLoad(city, room);
                Call(Pal3.Instance, "OnLowMemory");
                yield return null;
                Assert.That(layer == null, Is.True);
            }
            finally
            {
                settings.ToonSceneDetails = details;
                settings.ToonSnow = snow;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MemoryPressureRetiresOnlyIdleRoomsAndKeepsTheStreet()
        {
            yield return BootAndEnter();
            using var scope = new RoomCacheScope();
            Get<UI.MainMenu>().HideMenu();
            var provider = Get<GameResourceProvider>();
            var scenes = Get<SceneManager>();
            var cache = (TextureCache)Field(provider, "_textureCache");
            var textures = (IDictionary)Field(cache, "_textureCache");
#if PAL3
            const string city = "q01";
            const string street = "b";
            string[] rooms = { "yn02a", "bn02b", "1n06d", "bn08" };
#elif PAL3A
            const string city = "q02";
            const string street = "h";
            string[] rooms = { "hn01", "qn11", "xn08d", "qn15a" };
#endif
            bool Loaded(string directory) => textures.Keys.Cast<string>().Any(key =>
                TextureProvider.IsWorldTextureInDirectory(key, directory));

            string Visit(string name, bool save = true)
            {
                var info = scenes.LoadScene(city, name, saveCurrentScene: save).GetSceneInfo();
                Call(Get<Script.ScriptManager>(), "ClearScripts");
                string directory = FileConstants.GetGameObjectModelFileVirtualPath(info, string.Empty);
                Assert.IsTrue(Loaded(directory), name);
                return directory;
            }

            string exterior = Visit(street);
            string first = Visit(rooms[0]);
            string second = Visit(rooms[1]);
            Visit(rooms[2]);
            yield return null;
            Assert.IsTrue(Loaded(first));
            Assert.IsTrue(Loaded(second));
            AssertMissingRoomKeepsCurrentScene(city);
            Visit(rooms[0]);
            string current = Visit(rooms[3], save: false);
            cache.TrimUnused();
            Assert.IsTrue(Loaded(first));
            Assert.IsFalse(Loaded(second));
            Assert.IsTrue(Loaded(exterior));
            provider.ReleaseReloadableCaches();
            yield return null;
            Assert.IsFalse(Loaded(first));
            Assert.IsTrue(Loaded(current));
            Assert.AreEqual(second, Visit(rooms[1]));
            Assert.AreEqual(exterior, Visit(street));
        }

        private static void AssertMissingRoomKeepsCurrentScene(string city)
        {
            var manager = Get<SceneManager>();
            var current = manager.GetCurrentScene();
            Assert.Throws<System.IO.FileNotFoundException>(() => manager.LoadScene(city, "missing_room"));
            Assert.That(manager.GetCurrentScene(), Is.SameAs(current));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator RoomCacheDiscardsStreetOnAnotherExitAndFailedLoad()
        {
            yield return BootAndEnter();
            if (!Get<GameResourceProvider>().GetMaterialManager().UsesToonRendering || !Engine.Utilities.UnityEngineUtility.IsDesktopDevice())
                Assert.Ignore("Static scene retention requires desktop Toon rendering.");
#if PAL3
            const string city = "q01";
            const string street = "b";
            const string room = "1n01";
            const string other = "ba";
#elif PAL3A
            const string city = "q06";
            const string street = "q06";
            const string room = "n01";
            const string other = "q06y";
#endif
            using var scope = new RoomCacheScope();
            var model = (PolyModelRenderer)Field(SceneStorageLoad(city, street), "_sceneModel");
            SceneStorageLoad(city, room);
            Assert.That(model.gameObject.activeSelf, Is.False);
            var alternate = (PolyModelRenderer)Field(SceneStorageLoad(city, other), "_sceneModel");
            Assert.That(alternate, Is.Not.SameAs(model));
            yield return null;
            Assert.That(model == null, Is.True);

            SceneStorageLoad(city, room);
            Assert.That(alternate.gameObject.activeSelf, Is.False);
            AssertMissingRoomKeepsCurrentScene(city);
            yield return null;
            Assert.That(alternate == null, Is.True);
            var rebuilt = (PolyModelRenderer)Field(SceneStorageLoad(city, other), "_sceneModel");
            Assert.That(rebuilt, Is.Not.SameAs(alternate));
            Assert.That(rebuilt.gameObject.activeInHierarchy, Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator RoomMaterialPoolsFollowReturnedMaterialsAndShrinkWhenLeavingTheCity()
        {
            yield return BootAndEnter();
            var resources = Get<GameResourceProvider>();
            using var scope = new RoomCacheScope(materialsOnly: true);
#if PAL3
            const string city = "q01";
            const string room = "1n01";
#elif PAL3A
            const string city = "q09";
            const string room = "bn01";
#endif
            var materials = resources.GetMaterialManager();
            var cutout = (ICollection)Field(materials, "_alphaCutoutMaterialPool");
            var blended = (ICollection)Field(materials, "_transparentMaterialPool");
            int Limit(ICollection pool) => (int)pool.GetType().GetProperty("Limit").GetValue(pool);
            int defaultCutout = Limit(cutout);
            int defaultBlended = Limit(blended);
            SceneStorageLoad(city, "b");
            SceneStorageLoad(city, room);
            Assert.That(cutout.Count, Is.GreaterThan(defaultCutout));
            Assert.That(blended.Count, Is.GreaterThan(defaultBlended));
            SceneStorageLoad(city, "b");
            Assert.That(Limit(cutout), Is.EqualTo(defaultCutout));
            Assert.That(Limit(blended), Is.EqualTo(defaultBlended));
            SceneStorageLoad(city, room);
            Assert.That(cutout.Count, Is.GreaterThan(defaultCutout));
            Assert.That(blended.Count, Is.GreaterThan(defaultBlended));
            AssertMissingRoomKeepsCurrentScene(city);
            Assert.That(Limit(cutout), Is.EqualTo(defaultCutout));
            Assert.That(Limit(blended), Is.EqualTo(defaultBlended));
            Assert.That(cutout.Count, Is.LessThanOrEqualTo(defaultCutout));
            Assert.That(blended.Count, Is.LessThanOrEqualTo(defaultBlended));
            SceneStorageLoad(city, "b");
            SceneStorageLoad(city, room);
            SceneStorageLoad("m16", "1");
            Assert.That(cutout.Count, Is.LessThanOrEqualTo(defaultCutout));
            Assert.That(blended.Count, Is.LessThanOrEqualTo(defaultBlended));
            Call(Pal3.Instance, "OnLowMemory");
            Assert.That(cutout.Count, Is.Zero);
            Assert.That(blended.Count, Is.Zero);
        }

        private static MobileResourcePolicy CreateSlowUploadPolicy()
        {
            var policy = new MobileResourcePolicy(3072);
            policy.BeginLoad(0);
            policy.EndLoad(500, 1);
            policy.Sample(2);
            Assert.That(policy.BudgetBytes, Is.EqualTo(32L * 1024 * 1024));
            return policy;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FailedSceneLoadReleasesTemporaryTextureBudget()
        {
            yield return BootAndEnter();
            var resources = Get<GameResourceProvider>();
            var cache = (TextureCache)Field(resources, "_textureCache");
            var policyField = typeof(GameResourceProvider).GetField("_uploadPolicy", Members);
            object previous = policyField.GetValue(resources);
            var policy = CreateSlowUploadPolicy();
            const string key = "temporary-test|world";
            using var probe = new ScenePostLoadProbe();
            try
            {
                policyField.SetValue(resources, policy);
                probe.Callback = _ =>
                {
                    // This texture costs just over the 32 MiB steady-state estimate.
                    var texture = new UnityEngine.Texture2D(2048, 2048, UnityEngine.TextureFormat.Alpha8, false);
                    cache.Add(key, new Engine.Core.Implementation.UnityTexture2D(texture), false);
                    cache.RetireWhere(path => path == key, policy.TransitionBudgetBytes);
                    throw new InvalidOperationException("Controlled post-load failure");
                };
                var error = Assert.Catch(() => Get<SceneManager>().LoadScene("m16", "1"));
                Assert.That(error.GetBaseException().Message, Is.EqualTo("Controlled post-load failure"));
                Assert.That(cache.TryGet(key, out _), Is.False);
            }
            finally
            {
                policyField.SetValue(resources, previous);
                cache.DisposeWhere(path => path == key);
                cache.TrimUnused();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MemoryPressureOutdoorVariantsRetireOnlyThePreviousDirectory() =>
            CheckOutdoorVariants(retainTextures: false);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MemoryPressureOutdoorVariantsRetireTexturesWithinMobileBudget() =>
            CheckOutdoorVariants(retainTextures: true);

        private static IEnumerator CheckOutdoorVariants(bool retainTextures)
        {
            yield return BootAndEnter();
#if PAL3
            const string city = "q01";
            const string first = "b";
            const string second = "d";
            const string interior = "1n01";
#elif PAL3A
            const string city = "q02";
            const string first = "h";
            const string second = "hh";
            const string interior = "hn01";
#endif
            var resources = Get<GameResourceProvider>();
            var files = (IDictionary)Field(resources, "_gameResourceFileCache");
            var cache = (TextureCache)Field(resources, "_textureCache");
            var textures = (IDictionary)Field(cache, "_textureCache");
            var policyField = typeof(GameResourceProvider).GetField("_uploadPolicy", Members);
            object previous = policyField.GetValue(resources);
            try
            {
                var policy = retainTextures ? CreateSlowUploadPolicy() : new MobileResourcePolicy(0);
                policyField.SetValue(resources, policy);
                var info = SceneStorageLoad(city, first).GetSceneInfo();
                var prefix = FileConstants.GetGameObjectModelFileVirtualPath(info, string.Empty);
                bool FromFirst(string key) => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
                bool HasModel() => ((IDictionary)files[typeof(PolFile)]).Keys.Cast<string>().Any(FromFirst);
                bool HasTextures() => textures.Keys.Cast<string>().Any(key => FromFirst(key) && key.EndsWith("|world", StringComparison.Ordinal));

                void AssertStreetActive()
                {
                    cache.TrimUnused();
                    Assert.IsTrue(HasModel());
                    Assert.IsTrue(HasTextures());
                }

                void ExitToOtherStreet()
                {
                    SceneStorageLoad(city, second);
                    Assert.IsFalse(HasModel());
                    // TryGet would pin retired entries again. Observe them before and after trimming.
                    Assert.That(HasTextures(), Is.EqualTo(retainTextures));
                    cache.TrimUnused();
                    Assert.IsFalse(HasTextures());
                }

                AssertStreetActive();
#if PAL3
                SceneStorageLoad(city, "ba");
                AssertStreetActive();
#endif
                ExitToOtherStreet();
                SceneStorageLoad(city, first);
                AssertStreetActive();
                SceneStorageLoad(city, interior);
                AssertStreetActive();
                ExitToOtherStreet();
            }
            finally
            {
                policyField.SetValue(resources, previous);
                cache.TrimUnused();
            }
            yield return null;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MemoryPressureFloorChangeEvictsOnlyTheDepartedModelAndReloadsOnReturn()
        {
            yield return BootAndEnter();
            var resources = Get<GameResourceProvider>();
            var cache = (ITextureCache)Field(resources, "_textureCache");
            var textures = (IDictionary)Field(cache, "_textureCache");
            var files = (IDictionary)Field(resources, "_gameResourceFileCache");
            var first = SceneStorageLoad("m16", "1").GetSceneInfo();
            string directory = FileConstants.GetGameObjectModelFileVirtualPath(first, string.Empty);
            string nav = FileConstants.GetNavFileVirtualPath(first.CityName, first.Model).ToLower();
            bool InDirectory(string key) => key.StartsWith(directory, StringComparison.OrdinalIgnoreCase);
            string key = textures.Keys.Cast<string>().First(path => InDirectory(path) && path.EndsWith("|world", StringComparison.Ordinal));
            Assert.That(cache.TryGet(key, out var original), Is.True);
            Assert.That(((IDictionary)files[typeof(NavFile)]).Contains(nav), Is.True);
            Assert.That(((IDictionary)files[typeof(PolFile)]).Keys.Cast<string>().Any(InDirectory), Is.True);

            SceneStorageLoad("m16", "1");
            Assert.That(cache.TryGet(key, out var reused), Is.True);
            Assert.That(reused.texture, Is.SameAs(original.texture));
            SceneStorageLoad("m16", "2");
            Assert.That(cache.TryGet(key, out _), Is.False);
            Assert.That(original.texture.IsNativeObjectDisposed, Is.True);
            Assert.That(((IDictionary)files[typeof(NavFile)]).Contains(nav), Is.False);
            Assert.That(((IDictionary)files[typeof(PolFile)]).Keys.Cast<string>().Any(InDirectory), Is.False);

            SceneStorageLoad("m16", "1");
            Assert.That(cache.TryGet(key, out var reloaded), Is.True);
            Assert.That(reloaded.texture.IsNativeObjectDisposed, Is.False);
            var archives = Get<ICpkFileSystem>();
            string path = ((IDictionary)files[typeof(PolFile)]).Keys.Cast<string>().First(InDirectory);
            Assert.That(archives.FileExists(path, out string archive), Is.True);
            archives.LoadArchiveIntoMemory(archive);
            object loaded = ((IDictionary)Field(archives, "_cpkArchives"))[archive];
            Assert.That(Field(loaded, "_inMemoryArchiveData"), Is.Not.Null);
            using (var stream = archives.OpenRead(path))
            {
                Call(Pal3.Instance, "OnLowMemory");
                Assert.That(Field(loaded, "_inMemoryArchiveData"), Is.Null);
                Assert.That(files.Contains(typeof(PolFile)), Is.False);
                using var copy = new System.IO.MemoryStream();
                stream.CopyTo(copy);
                Assert.That(copy.ToArray(), Is.EqualTo(archives.ReadAllBytes(path)));
            }
            yield return null;
            Assert.That(reloaded.texture.IsNativeObjectDisposed, Is.False);
            Assert.That(cache.TryGet(key, out _), Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MemoryPressureWhileAnimatedObjectIsHiddenKeepsItsPlaybackModel()
        {
            yield return BootAndEnter();
            using var process = new Native17ProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            var (_, target) = Native17Load(story: true);
            using var pause = new Native17PausedWorld();
            var playback = target.NativeType17Playback;
            Pal3.Instance.Execute(new SceneActivateObjectCommand(target.ObjectInfo.Id, 0));
            Assert.That(target.IsActivated, Is.False);
            Call(Pal3.Instance, "OnLowMemory");
            Pal3.Instance.Execute(new SceneActivateObjectCommand(target.ObjectInfo.Id, 1));
            Assert.That(target.IsActivated, Is.True);
            Assert.That(target.NativeType17Playback, Is.SameAs(playback));
            Assert.That(target.GetCvdModelRenderer().GetCurrentAnimationTime(), Is.EqualTo((float)playback.RootTime));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MemoryPressureReleasesOnlyIdleBattleFields()
        {
            yield return BootAndEnter();
            var data = (BattleData)Field(Get<BattleManager>(), "_data");
#if PAL3
            const string scene = "Z23";
#elif PAL3A
            const string scene = "M01A";
#endif
            string path = BattleData.EnvironmentPath(scene);
            var prepared = PreparedEnvironment.Read(data.Resources, new[] { path }, default);
            var model = prepared.FindModel(path);
            var entry = data.Resources.Find(path);
            try
            {
                var appearance = BattleToonLightingCatalog.ResolveScene(BattleData.Variant, scene);
                // This prepared model belongs only to the test. Simulate a missing map texture.
                var group = model.Meshes.SelectMany(mesh => mesh.Textures).First(t => t.Material.TextureFileNames.Length > 0);
                group.Material.TextureFileNames[0] = "missing_field_texture.tga";

                // A profile reload can change the surface overrides without replacing the POL.
                PolyModelRenderer previous;
                using (var original = new ResourceModelPreview(data.Resources, toon: true) { PreparedEnvironment = prepared })
                {
                    original.ReplaceBattleEnvironment(entry, model, new BattleSceneAppearance(appearance.Lighting));
                    previous = original.Root.GetComponentInChildren<PolyModelRenderer>();
                }
                Assert.That(previous != null, Is.True);

                PolyModelRenderer retained;
                Dictionary<string, bool> dependencies;
                using (var first = new ResourceModelPreview(data.Resources, toon: true) { PreparedEnvironment = prepared })
                {
                    first.ReplaceBattleEnvironment(entry, model, appearance);
                    Assert.That(previous == null, Is.True);
                    dependencies = first.Dependencies;
                    Assert.That(dependencies.Values, Does.Contain(true));
                    Assert.That(dependencies.Any(pair => !pair.Value && pair.Key.EndsWith("missing_field_texture.tga")), Is.True);
                    retained = first.Root.GetComponentInChildren<PolyModelRenderer>();
                    Assert.That(retained != null, Is.True);
                }
                yield return null;
                Assert.That(retained != null, Is.True);
                Assert.That(retained.gameObject.activeInHierarchy, Is.False);
                using (var second = new ResourceModelPreview(data.Resources, toon: true) { PreparedEnvironment = prepared })
                {
                    second.ReplaceBattleEnvironment(entry, model, BattleToonLightingCatalog.ResolveScene(BattleData.Variant, scene));
                    Assert.That(second.Dependencies, Is.EquivalentTo(dependencies));
                    Assert.That(second.Root.GetComponentInChildren<PolyModelRenderer>(), Is.SameAs(retained));
                    prepared.ReleaseTextures();
                    Assert.That(retained.gameObject.activeInHierarchy, Is.True);
                    Assert.That(retained.GetComponentsInChildren<UnityEngine.MeshFilter>().All(m => m.sharedMesh != null), Is.True);
                }
                Assert.That(retained == null, Is.True);
            }
            finally
            {
                prepared.ReleaseTextures();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MemoryPressureDuringBattleKeepsStartupModelsAndAllowsReentry()
        {
            yield return BootAndEnter();
            var manager = Get<BattleManager>();
            var states = Get<GameStateManager>();
            var settings = Get<GameSettings>();
            var coordinator = Get<BattleCoordinator>();
            bool combat = settings.IsTurnBasedCombatEnabled;
            try
            {
                settings.IsTurnBasedCombatEnabled = true;
                uint enemy = PrepareRuntimeBattleField(states);
                var data = (BattleData)Field(manager, "_data");
                var preload = (System.Threading.Tasks.Task)Field(data, "_environment");
                Assert.That(preload, Is.Not.Null);
                Assert.That(preload.Wait(TimeSpan.FromSeconds(10)), Is.True);
                Assert.That(data.EnvironmentData, Is.Not.Null);
                var partyModels = (IDictionary)Field(data, "_partyModels");
                Assert.That(partyModels, Is.Not.Empty);
                var prepared = partyModels.Keys.Cast<string>().ToDictionary(path => path, path => partyModels[path]);
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemy, 0, 0, 0, 0, 0));
                    MuteRuntimeBattleAudio(manager);
                    var session = manager.Session;
                    Assert.That(session, Is.Not.Null);
                    var view = ((BattlePreview)Field(manager, "_view")).View;
                    if (attempt == 0)
                    {
                        Assert.That(view.PreparedEnvironment, Is.SameAs(data.EnvironmentData));
                        Assert.That(view.PreparedEnvironment, Is.Not.Null);
                        Call(Pal3.Instance, "OnLowMemory");
                        Call(Pal3.Instance, "OnLowMemory");
                        Assert.That(Get<SceneManager>().CollectionPending, Is.True);
                        Assert.That(Field(data, "_environment"), Is.Null);
                    }
                    Assert.That(view.PreparedEnvironment, Is.Null);
                    yield return null;
                    Assert.That(manager.Session, Is.SameAs(session));
                    var retained = (IDictionary)Field(Field(manager, "_data"), "_partyModels");
                    foreach (var pair in prepared)
                        Assert.That(retained[pair.Key], Is.SameAs(pair.Value), pair.Key);
                    Call(coordinator, "CancelActiveBattle", true, false);
                    states.TryGoToState(GameState.Gameplay);
                }
            }
            finally
            {
                Call(coordinator, "CancelActiveBattle", true, false);
                manager.ExitBattle();
                settings.IsTurnBasedCombatEnabled = combat;
                states.TryGoToState(GameState.Gameplay);
            }
        }
    }
}
