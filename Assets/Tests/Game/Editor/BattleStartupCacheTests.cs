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
    using Core.DataReader.Mv3;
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

        [Test, Category("LocalGameData")]
        public void PreparedNumberGlyphsMatchTheOriginalFontAndSurvivePreviewChanges()
        {
            using var cache = new BattleStartupCache(DataRoot(), 936, CancellationToken.None);
            cache.Completion.GetAwaiter().GetResult();
            using BattleData data = cache.TakeData();
            var font = new BattleNumberFont(data.Bytes(BattleData.NumberFontPath));
            foreach (char character in "0123456789-MISS 蛊蠱文钱錢")
            {
                byte[] glyph = data.PreparedNumberGlyph(character);
                Assert.That(glyph, Is.EqualTo(font.GlyphAlpha(character)));
                glyph[0] ^= 255;
                Assert.That(data.PreparedNumberGlyph(character), Is.EqualTo(font.GlyphAlpha(character)));
            }
            Assert.That(data.PreparedNumberGlyph('A'), Is.Null);
            data.Dispose();
            Assert.Throws<ObjectDisposedException>(() => data.PreparedNumberGlyph('0'));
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
                checkedTextures++;
            }

            Assert.That(checkedTextures, Is.GreaterThan(0));
            data.PrepareEnvironments(new[] { path });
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
