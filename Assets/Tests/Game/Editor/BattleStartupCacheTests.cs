// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using Battle;
    using Battle.Presentation;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Cpk;
    using Core.DataReader.Mv3;
    using Core.DataReader.Scn;
    using Core.FileSystem;
    using Game.Command.Extensions;
    using BattleEditor;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Game.Data;
    using GameSystems.Battle;
    using ResourceBrowser;
    using NUnit.Framework;

    public sealed class BattleStartupCacheTests
    {
        private static string DataRoot()
        {
            string root = Environment.GetEnvironmentVariable(BattleData.Variant + "_TEST_DATA_ROOT");
            if (!Directory.Exists(root))
                Assert.Ignore("Original local data unavailable.");
            return root;
        }

        [Test, Category("LocalGameData")]
        public void FailedCrossCityPreloadReleasesOldArchiveAndAllowsRetry()
        {
            string source = Directory.EnumerateFiles(Path.Combine(DataRoot(), "scene"))
                .Single(path => string.Equals(Path.GetFileName(path), "m03.cpk", StringComparison.OrdinalIgnoreCase));
            string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var hash = new Crc32Hash();
                hash.Init();
                var files = new CpkFileSystem(root, hash, 936);
                foreach (string name in new[] { "old.cpk", "new.cpk" })
                {
                    File.Copy(source, Path.Combine(root, name));
                    files.Mount(name, 936);
                }
                using var cache = new FileSystemCacheManager(files);
                var old = new ScnSceneInfo { CityName = "old", SceneName = "1" };
                var next = new ScnSceneInfo { CityName = "new", SceneName = "1" };
                cache.Execute(new ScenePreLoadingNotification(old));
                File.Delete(Path.Combine(root, "new.cpk"));
                bool left = false;
                Assert.Throws<FileNotFoundException>(() => cache.PreloadWhileLeaving(next, () => left = true));
                Assert.That(left, Is.True);

                // If the old archive or its city marker survived, both loads would silently succeed.
                string oldFile = Path.Combine(root, "old.cpk");
                File.Delete(oldFile);
                Assert.Throws<FileNotFoundException>(() => cache.Execute(new ScenePreLoadingNotification(old)));
                File.Copy(source, oldFile);
                cache.Execute(new ScenePreLoadingNotification(old));
                Assert.Throws<InvalidOperationException>(() => cache.PreloadWhileLeaving(next,
                    () => throw new InvalidOperationException("Preserve the teardown failure.")));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Test, Category("LocalGameData")]
        public void SessionWarmupUsesOnlyLocalCombatStateAndObservesCancellation()
        {
            using var data = BattleData.OpenRuntime(DataRoot(), 936);
            var token = new CancellationToken(canceled: true);
            Assert.Throws<OperationCanceledException>(() => data.TryPrepareSessionWarmup(token));
            data.PrepareCommonData(default);
            Assert.That(System.Threading.Tasks.Task.Run(() => data.TryPrepareSessionWarmup(default)).GetAwaiter().GetResult(), Is.True);
            int count = data.PreparedAnimationCount;
            var warmup = data.TakeSessionWarmup();
            Assert.That(warmup, Is.Not.Null);
            Assert.That(data.TakeSessionWarmup(), Is.Null);
            Assert.That(System.Threading.Tasks.Task.Run(warmup).GetAwaiter().GetResult(), Is.Not.Null);
            Assert.That(data.TryPrepareSessionWarmup(default), Is.True);
            Assert.That(data.PreparedAnimationCount, Is.EqualTo(count));
            Assert.That(data.EnvironmentData, Is.Null);

            // A fast scene change may retire the owner while the job is queued.
            var queued = data.TakeSessionWarmup();
            data.Dispose();
            Assert.That(System.Threading.Tasks.Task.Run(queued).GetAwaiter().GetResult(), Is.Not.Null);
        }

        [Test, Category("LocalGameData")]
        public void ReusingCameraDefinitionsKeepsPlaybackLocalToEachBattle()
        {
            using var data = BattleData.OpenRuntime(DataRoot(), 936);
            var first = new BattleCameraDirector(data, default, _ => default, null);
            Assert.That(first.StartList(0), Is.True);
            first.Advance(0.02, 0.02);
            var second = new BattleCameraDirector(data, default, _ => default, null);
            Assert.That(second.Controller.IsRunning, Is.False);
            Assert.That(second.Controller.ScaledTime, Is.Zero);
            Assert.That(second.StartList(0), Is.True);
            first.StopList();
            Assert.That(second.Controller.IsRunning, Is.True);
            second.Advance(0.02, 0.02);
            Assert.That(second.Controller.Pose, Is.EqualTo(first.Controller.Pose));
            data.Dispose();
            Assert.Throws<ObjectDisposedException>(() => new BattleCameraDirector(data, default, _ => default, null));
        }

        [Test, Category("LocalGameData")]
        public void PreparedDataTransfersOnceAndOutlivesItsStartupOwner()
        {
            string root = DataRoot();
            long before = GC.GetTotalMemory(true);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            using var cache = new BattleStartupCache(root, 936, CancellationToken.None);
            Assert.That(cache.Completion.Wait(TimeSpan.FromSeconds(30)), Is.True);
            watch.Stop();
            using BattleData data = cache.TakeData();
            long retained = GC.GetTotalMemory(true) - before;
            TestContext.WriteLine($"startup={watch.Elapsed.TotalMilliseconds:F2}ms metadata={data.PreparedAnimationCount} managedDelta={retained}B");
            Assert.That(data.PreparedAnimationCount, Is.GreaterThan(0));
            var definitions = data.CommonDefinitions;
            Assert.That(definitions.Skills.Count, Is.GreaterThan(0));
            Assert.That(data.CommonDefinitions, Is.SameAs(definitions));
            Assert.That(data.EffectLinkers, Is.SameAs(data.EffectLinkers));
            cache.Dispose();
            Assert.That(data.EffectDefinitions.EffectDefinitions.Length, Is.GreaterThan(0));
            Assert.Throws<ObjectDisposedException>(() => cache.TakeData());
        }

        [Test, Category("LocalGameData")]
        public void LineupTexturesBelongToBattleDataAcrossEnvironmentChanges()
        {
            using var cache = new BattleStartupCache(DataRoot(), 936, CancellationToken.None);
            Assert.That(cache.Completion.Wait(TimeSpan.FromSeconds(30)), Is.True);
            using BattleData data = cache.TakeData();
            Assert.That(data.Lineup.Texture, Is.Null);
            Assert.That(data.LineupCenter.Texture, Is.Null);
            data.Lineup.Upload();
            data.LineupCenter.Upload();
            var main = data.Lineup.Texture;
            var center = data.LineupCenter.Texture;
            Assert.That((main.width, main.height), Is.EqualTo((1024, 1024)));
            Assert.That((center.width, center.height), Is.EqualTo((64, 64)));
            Assert.That(main.isReadable || center.isReadable, Is.False);
            data.ClearEnvironments();
            Assert.That(data.Lineup.Texture, Is.SameAs(main));
            Assert.That(data.LineupCenter.Texture, Is.SameAs(center));
            data.Dispose();
            Assert.That(main == null && center == null, Is.True);
        }

        [Test, Category("LocalGameData")]
        public void CancelledStartupStopsBeforeLoadingTheNextModelOrPublishingItsMetadata()
        {
            string root = DataRoot();
            using var source = new CancellationTokenSource();
            using var data = BattleData.OpenRuntime(root, 936);
            var actor = new BattleParticipant { ActorId = 101 };
            string path = data.ActionPath(actor, ActorConstants.ActionToNameMap[ActorActionType.BeAttack]);
            source.Cancel();
            var token = source.Token;
            Assert.Throws<OperationCanceledException>(() => BattleData.OpenRuntime(root, 936, token));
            Assert.Throws<OperationCanceledException>(() => data.ActorModel(path, true, token));
            Assert.Throws<OperationCanceledException>(() => new Mv3MetadataReader().Read(Array.Empty<byte>(), 936, token));
            Assert.Throws<OperationCanceledException>(() => data.PrepareCommonData(token));
            Assert.That(data.PreparedAnimationCount, Is.Zero);
            Assert.That(data.ActorModel(path, true).Meshes, Is.Not.Empty);
        }

        [TestCase(ActorActionType.BeAttack)]
        [TestCase(ActorActionType.Win)]
        [Category("LocalGameData")]
        public void PartyActionsShareGeometryAcrossBattlesAndBothLightingModes(ActorActionType actionType)
        {
            using var cache = new BattleStartupCache(DataRoot(), 936, CancellationToken.None);
            cache.Completion.GetAwaiter().GetResult();
            using BattleData data = cache.TakeData();
            int prepared = 0;
            string action = ActorConstants.ActionToNameMap[actionType];
            foreach (var info in data.Database.CombatActorInfos.Values)
            {
                if (info.Type != CombatActorType.MainActor)
                    continue;
                var actor = new BattleParticipant { ActorId = checked((int)info.Id) };
                string folder = FileConstants.GetActorFolderVirtualPath(data.Model(actor));
                if (data.Resources.Find(folder + data.Model(actor) + ".ini") == null ||
                    !data.TryActionPath(actor, action, out string path))
                    continue;

                Mv3File model = data.ActorModel(path, includeNativeNormals: false);
                Assert.That(data.ActorModel(path.ToUpperInvariant().Replace('\\', '/'), includeNativeNormals: true), Is.SameAs(model));
                Mv3File original = data.Read(path, new Mv3FileReader(includeNativeNormals: true));
                Assert.That(data.GetAnimationMetadata(path).TotalGameBoxTicks, Is.EqualTo(original.TotalGameBoxTicks));
                Assert.That(model.Meshes.Length, Is.EqualTo(original.Meshes.Length));
                for (int i = 0; i < model.Meshes.Length; i++)
                {
                    Mv3Mesh mesh = model.Meshes[i];
                    Assert.That(mesh.GameBoxTriangles, Is.EqualTo(original.Meshes[i].GameBoxTriangles));
                    Assert.That(mesh.NormalIndices, Is.EqualTo(original.Meshes[i].NormalIndices));
                    Assert.That(mesh.KeyFrames.Length, Is.EqualTo(original.Meshes[i].KeyFrames.Length));
                    for (int k = 0; k < mesh.KeyFrames.Length; k++)
                    {
                        Assert.That(mesh.KeyFrames[k].NativeNormals, Is.EqualTo(original.Meshes[i].KeyFrames[k].NativeNormals));
                        Mv3Positions positions = mesh.KeyFrames[k].Positions;
                        var actual = new Core.Primitives.GameBoxVector3[positions.Length];
                        for (int vertex = 0; vertex < actual.Length; vertex++)
                            actual[vertex] = positions[vertex];
                        Assert.That(actual, Is.EqualTo(original.Meshes[i].KeyFrames[k].GameBoxVertices));
                    }
                }
                string idle = data.ActionPath(actor, data.IdleAction(actor));
                Assert.That(data.ActorModel(idle, false), Is.Not.SameAs(data.ActorModel(idle, false)));
                TestContext.WriteLine($"Actor {actor.ActorId} reuses {path}");
                prepared++;
            }
            TestContext.WriteLine($"Prepared {actionType} models: {prepared}");
            Assert.That(prepared, Is.GreaterThanOrEqualTo(4));
            data.Dispose();
            Assert.Throws<ObjectDisposedException>(() => data.ActorModel("disposed", false));
        }

        [Test]
        public void FloatingTextUsesOneSharedResourceAcrossPreviews()
        {
            int scenes = UnityEditor.SceneManagement.EditorSceneManager.previewSceneCount;
            BattlePreview.WarmUp();
            Assert.That(UnityEditor.SceneManagement.EditorSceneManager.previewSceneCount, Is.EqualTo(scenes));
            var loaded = UnityEngine.Resources.FindObjectsOfTypeAll<UnityEngine.Texture2D>();
            var atlas = UnityEngine.Resources.Load<UnityEngine.Texture2D>(BattleNumberAtlas.Path);
            Assert.That(loaded, Does.Contain(atlas));
            Assert.That(atlas, Is.Not.Null);
            Assert.That(atlas.width, Is.EqualTo(BattleNumberAtlas.Width));
            Assert.That(atlas.height, Is.EqualTo(BattleNumberAtlas.Height));
            Assert.That(atlas.isReadable, Is.False);
        }

        [Test, Category("LocalGameData")]
        public void RetiredStartupDisposesDataReturnedByAnInFlightWorker()
        {
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            BattleData prepared = null;
            string root = DataRoot();
            using var cache = new BattleStartupCache(_ =>
            {
                prepared = new BattleData(root, 936);
                entered.Set();
                release.Wait();
                return prepared;
            }, CancellationToken.None);
            try
            {
                Assert.That(entered.Wait(TimeSpan.FromSeconds(30)), Is.True);
                cache.Dispose();
            }
            finally
            {
                release.Set();
            }
            Assert.Catch<OperationCanceledException>(() => cache.Completion.GetAwaiter().GetResult());
            Assert.Throws<ObjectDisposedException>(() => _ = prepared.EffectDefinitions);
        }

        [Test, Category("LocalGameData")]
        public void EncounterPosesAreScopedToOneMazeAndShareTheNativeAnimationTimings()
        {
#if PAL3
            const int monster = 7375;
            const string scene = "Z08";
#elif PAL3A
            const int monster = 7326;
            const string scene = "M03A";
#endif
            using var data = BattleData.OpenRuntime(DataRoot(), 936);
            var actor = new BattleParticipant { ActorId = monster };
            string path = data.ActionPath(actor, data.IdleAction(actor));
            var original = new BattleAnimationMetadata(data.ActorModel(path, true));
            // Feed the optional metadata reader an existing non-MV3 file. The
            // already decoded opening pose must still be published.
            var actions = data.Actions(actor);
            int optional = Array.FindIndex(actions, action => !string.Equals(action.ActionName,
                data.IdleAction(actor), StringComparison.OrdinalIgnoreCase));
            Assert.That(optional, Is.GreaterThanOrEqualTo(0));
            actions[optional].ActionFileName = data.Model(actor) + ".ini";
            string[] fields = { BattleData.EnvironmentPath(scene) };
            data.PrepareEnvironments(fields, new[] { -1, monster });
            Assert.That(SpinWait.SpinUntil(() => data.PreparedIdleCount > 0, TimeSpan.FromSeconds(10)), Is.True);
            var prepared = data.ActorModel(path, false);
            Assert.That(data.ActorModel(path.ToUpperInvariant().Replace('\\', '/'), true), Is.SameAs(prepared));
            var metadata = data.GetAnimationMetadata(path);
            Assert.That(metadata.TotalGameBoxTicks, Is.EqualTo(original.TotalGameBoxTicks));
            Assert.That(metadata.MinimumZ, Is.EqualTo(original.MinimumZ));
            Assert.That(metadata.MaximumZ, Is.EqualTo(original.MaximumZ));
            Assert.That(metadata.AnimationEvents.Count, Is.EqualTo(original.AnimationEvents.Count));
            data.PrepareEnvironments(fields, new[] { monster }, includeNativeNormals: false);
            Assert.That(SpinWait.SpinUntil(() => data.PreparedIdleCount > 0, TimeSpan.FromSeconds(10)), Is.True);
            var toon = data.ActorModel(path, false);
            Assert.That(data.ActorModel(path, false), Is.SameAs(toon));
            Assert.That(data.ActorModel(path, true), Is.Not.SameAs(toon));
            data.PrepareEnvironments(fields);
            Assert.That(data.PreparedIdleCount, Is.Zero);
            Assert.That(data.ActorModel(path, true), Is.Not.SameAs(prepared));
            data.PrepareEnvironments(fields, new[] { monster });
            data.ClearEnvironments();
            Assert.That(data.PreparedIdleCount, Is.Zero);
        }

        [Test, Category("LocalGameData")]
        public void MazePreparationPreservesTexturePixelsAndExpiresOnSceneChange()
        {
            using var data = BattleData.OpenRuntime(DataRoot(), 936);
#if PAL3
            const string scene = "Z16";
#elif PAL3A
            const string scene = "M01A";
#endif
            string path = BattleData.EnvironmentPath(scene);
            data.PrepareEnvironments(new[] { path });
            Assert.That(SpinWait.SpinUntil(() => data.EnvironmentData != null, TimeSpan.FromSeconds(10)), Is.True);
            var prepared = data.EnvironmentData;
            Assert.That(prepared.PixelBytes, Is.InRange(1, 16 * 1024 * 1024));
            Assert.That(prepared.FindModel("unrelated.pol"), Is.Null);
            var model = prepared.FindModel(path.ToLowerInvariant());
            Assert.That(model, Is.Not.Null);
            int checkedTextures = 0;
            ITexture2D borrowed = null;
            string borrowedPath = null;
            for (int i = 0; i < 512; i++)
                prepared.WarmTextures();
            var names = model.Meshes.SelectMany(mesh => mesh.Textures)
                .SelectMany(texture => texture.Material.TextureFileNames).Where(name => !string.IsNullOrEmpty(name))
                .Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (string name in names)
            {
                string original = ResourceModelPreview.CombinePath(ResourceModelPreview.DirectoryOf(path), name);
                ResourceEntry entry = data.Resources.Find(Path.ChangeExtension(original, ".dds")) ?? data.Resources.Find(original);
                if (entry == null || !prepared.TryGetTexture(entry.Path, out var cached))
                    continue;

                byte[] bytes = ResourceImageData.Prepare(entry.Extension, data.Resources.Read(entry));
                using ITextureDataSource source = new TextureLoaderFactory().GetTextureLoader(entry.Extension).Load(bytes, out bool alpha);
                var expected = new byte[source.Width * source.Height * 4];
                source.CopyMipToRgba32(0, expected);
                Assert.That(cached.Alpha, Is.EqualTo(alpha));
                Assert.That(cached.Pixels.IsFullyOpaque, Is.EqualTo(source.IsFullyOpaque));
                Assert.That(cached.Pixels.GetMipData(0).AsSpan().SequenceEqual(expected), Is.True, entry.Path);
                if (borrowed == null && prepared.TakeTexture(entry.Path) is { } texture)
                {
                    borrowed = texture;
                    borrowedPath = entry.Path;
                    Assert.That(prepared.TakeTexture(entry.Path), Is.Null);
                    Assert.That(prepared.ReturnTexture(entry.Path, texture), Is.True);
                    Assert.That(prepared.TakeTexture(entry.Path), Is.SameAs(texture));
                }
                checkedTextures++;
            }

            Assert.That(checkedTextures, Is.GreaterThan(0));
            Assert.That(borrowed, Is.Not.Null);
            data.PrepareEnvironments(new[] { path });
            var native = (UnityEngine.Texture2D)borrowed.NativeObject;
            Assert.That(native != null, Is.True);
            Assert.That(prepared.ReturnTexture(borrowedPath, borrowed), Is.False);
            UnityEngine.Object.DestroyImmediate(native);
            data.ClearEnvironments();
            Assert.That(data.EnvironmentData, Is.Null);
            data.PrepareEnvironments(new[] { "missing.pol" });
            Assert.That(SpinWait.SpinUntil(() => data.EnvironmentData != null, TimeSpan.FromSeconds(10)), Is.True);
            Assert.That(data.EnvironmentData.FindModel(path), Is.Null);
            Assert.That(data.EnvironmentData.PixelBytes, Is.Zero);
        }

        [Test]
        public void PreparedPixelsSurviveUploadAndBorrowedBuffersStillGetAnIndependentReader()
        {
            byte[] bytes = { 10, 20, 30, 40 };
            using var borrowed = new Rgba32TextureDataSource(1, 1, bytes);
            var reader = borrowed.CreatePixelReader();
            borrowed.Dispose();
            bytes[0] = 50;
            Assert.That(reader.GetPixel(0, 0).r, Is.EqualTo(10));

            using var owned = Rgba32TextureDataSource.TakeOwnership(1, 1, bytes, true);
            ITexture2D texture = PreparedEnvironment.UploadTexture(owned);
            try
            {
                owned.Dispose();
                Assert.That(((UnityEngine.Texture2D)texture.NativeObject).isReadable, Is.False);
                Assert.That(texture.GetPixel(0, 0), Is.EqualTo((50 / 255f, 20 / 255f, 30 / 255f, 40 / 255f)));
            }
            finally
            {
                texture.Destroy();
            }
        }

        [Test]
        public void WorkerFailureIsReportedAndCannotPublishPartialData()
        {
            using var cache = new BattleStartupCache(_ => throw new InvalidDataException("invalid startup table"), CancellationToken.None);
            Assert.Throws<InvalidDataException>(() => cache.Completion.GetAwaiter().GetResult());
            Assert.Throws<InvalidDataException>(() => cache.TakeData());
        }
    }
}
