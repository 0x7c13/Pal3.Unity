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
    using Battle.Presentation;
    using BattleEditor;
    using Engine.Core.Abstraction;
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
        public void WorkerFailureIsReportedAndCannotPublishPartialData()
        {
            using var cache = new BattleStartupCache(_ => throw new InvalidDataException("invalid startup table"), CancellationToken.None);
            Assert.Throws<InvalidDataException>(() => cache.Completion.GetAwaiter().GetResult());
            Assert.Throws<InvalidDataException>(() => cache.TakeData());
        }
    }
}
