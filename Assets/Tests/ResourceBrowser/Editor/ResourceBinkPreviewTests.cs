// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.ResourceBrowser.Tests
{
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using Core.DataReader.Bink;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.SceneManagement;

    public sealed class ResourceBinkPreviewTests
    {
        private sealed class TrackedStream : MemoryStream
        {
            public bool Closed;

            protected override void Dispose(bool disposing)
            {
                Closed = true;
                base.Dispose(disposing);
            }
        }

        private static string FindData(string variant)
        {
            for (var directory = new DirectoryInfo(Application.dataPath); directory != null; directory = directory.Parent)
            {
                string path = Path.Combine(directory.FullName, "Game Data", variant);
                if (Directory.Exists(path))
                    return path;
            }
            Assert.Ignore("Original local game data is unavailable.");
            return null;
        }

        [TestCase("PAL3", "LOGO.bik")]
        [TestCase("PAL3A", "Pal3a.bik")]
        public void OriginalBinkPreviewsPlayPauseReplayAndReleaseWithoutDirtyingScenes(string variant, string name)
        {
            Scene scene = SceneManager.GetActiveScene();
            bool dirty = scene.isDirty;
            using var catalog = ResourceCatalog.Load(FindData(variant), 936, variant);
            ResourceEntry entry = catalog.Entries.First(e => e.Name.Equals(name, System.StringComparison.OrdinalIgnoreCase));
            using var preview = new ResourceBinkPreview(() => catalog.FileSystem.OpenRead(entry.Path), volume: 0);
            preview.Tick();
            Assert.That(preview.Error, Is.Null);
            Assert.That(preview.Ready, Is.True);
            Assert.That(preview.IsPlaying, Is.False, "Selecting a video must not autoplay audio.");
            var player = preview.Player;
            RenderTexture texture = preview.Texture;
            Assert.That(texture.width, Is.EqualTo(player.VideoWidth));
            Assert.That(texture.height, Is.EqualTo(player.VideoHeight));
            Assert.That(texture.IsCreated(), Is.True);
            player.Advance(1);
            Assert.That(player.TimeSeconds, Is.Zero);
            preview.SetPlaying(true);
            for (int i = 0; i < 30; i++)
                player.Advance(1.0 / 30);
            Assert.That(player.TimeSeconds, Is.GreaterThan(0.5));
            preview.SetPlaying(false);
            double paused = player.TimeSeconds;
            player.Advance(1);
            Assert.That(player.TimeSeconds, Is.EqualTo(paused));
            preview.Restart();
            Assert.That(player.TimeSeconds, Is.Zero);
            Assert.That(player.IsPaused, Is.True);
            preview.Dispose();
            Assert.That(player == null, Is.True);
            Assert.That(texture == null, Is.True);
            Assert.That(SceneManager.GetActiveScene(), Is.EqualTo(scene));
            Assert.That(scene.isDirty, Is.EqualTo(dirty));
        }

        [Test]
        public void LargeArchivedBinkStreamsWithoutTheExtractionLimitOrTemporaryFiles()
        {
            using var catalog = ResourceCatalog.Load(FindData("PAL3A"), 936, "PAL3A");
            ResourceEntry entry = catalog.Entries.First(e => e.Extension == ".bik" && catalog.GetSizes(e).length > ResourceCatalog.PreviewByteLimit);
            using var preview = new ResourceMediaPreview(catalog, entry);
            preview.Tick();
            Assert.That(preview.Error, Is.Null);
            Assert.That(preview.Ready, Is.True);
            Assert.That(preview.TemporaryDirectory, Is.Null);
            Assert.That(preview.Video, Is.Null, "Native Bink must not create a Unity URL VideoPlayer.");
        }

        [Test]
        public void InvalidBinkHeaderClosesItsInputAndReportsAnError()
        {
            var stream = new TrackedStream();
            using var preview = new ResourceBinkPreview(() => stream, volume: 0);
            Assert.DoesNotThrow(preview.Tick);
            Assert.That(preview.Error, Is.Not.Null.And.Not.Empty);
            Assert.That(preview.Ready, Is.False);
            Assert.That(stream.Closed, Is.True);
        }

        [Test]
        public void PreviewAndReplayPreserveTheEditorsActiveRenderTarget()
        {
            using var catalog = ResourceCatalog.Load(FindData("PAL3"), 936, "PAL3");
            ResourceEntry entry = catalog.Entries.First(e => e.Name.Equals("LOGO.bik", System.StringComparison.OrdinalIgnoreCase));
            RenderTexture previous = RenderTexture.active;
            var sentinel = new RenderTexture(8, 8, 0);
            sentinel.Create();
            try
            {
                RenderTexture.active = sentinel;
                using var preview = new ResourceBinkPreview(() => catalog.FileSystem.OpenRead(entry.Path), volume: 0);
                preview.Tick();
                Assert.That(preview.Error, Is.Null);
                Assert.That(RenderTexture.active, Is.SameAs(sentinel));
                preview.Restart();
                Assert.That(RenderTexture.active, Is.SameAs(sentinel));
                preview.Dispose();
                Assert.That(RenderTexture.active, Is.SameAs(sentinel));
            }
            finally
            {
                RenderTexture.active = previous;
                sentinel.Release();
                UnityEngine.Object.DestroyImmediate(sentinel);
            }
        }

        [Test]
        public void ReplayOpenFailureIsReportedAndRequestsOneFinalRepaint()
        {
            using var catalog = ResourceCatalog.Load(FindData("PAL3"), 936, "PAL3");
            ResourceEntry entry = catalog.Entries.First(e => e.Name.Equals("LOGO.bik", System.StringComparison.OrdinalIgnoreCase));
            using var media = new ResourceMediaPreview(catalog, entry);
            var field = typeof(ResourceMediaPreview).GetField("_bink", BindingFlags.Instance | BindingFlags.NonPublic);
            ((ResourceBinkPreview)field.GetValue(media)).Dispose();
            int opens = 0;
            var bink = new ResourceBinkPreview(() => ++opens == 1
                ? catalog.FileSystem.OpenRead(entry.Path)
                : throw new IOException("Controlled replay open failure"), volume: 0);
            field.SetValue(media, bink);
            media.Tick();
            media.Tick();
            Assert.That(media.Tick(), Is.False, "Paused video must be idle before the replay failure.");
            Assert.DoesNotThrow(bink.Restart);
            Assert.That(media.Tick(), Is.True, "The new error must request a repaint even when playback was idle.");
            Assert.That(media.Error, Does.Contain("Controlled replay open failure"));
            Assert.That(media.Tick(), Is.False);
        }

        [Test]
        public void OriginalOpeningMatteIsRemovedWithoutCroppingLaterPictureContent()
        {
            using var catalog = ResourceCatalog.Load(FindData("PAL3"), 936, "PAL3");
            ResourceEntry entry = catalog.Entries.First(e => e.Name.Equals("Pal3op.bik", System.StringComparison.OrdinalIgnoreCase));
            using Stream stream = catalog.FileSystem.OpenRead(entry.Path);
            BinkContentBounds bounds = BinkVideoLayout.DetectContentBounds(stream);
            Assert.That(stream.Position, Is.Zero);
            Assert.That(bounds.X, Is.Zero);
            Assert.That(bounds.Y, Is.EqualTo(60));
            Assert.That(bounds.Width, Is.EqualTo(640));
            Assert.That(bounds.Height, Is.EqualTo(360));
            using var player = new BinkMediaPlayer(stream);
            bool foundLaterContent = false;
            while (player.DecodeNextFrame())
            {
                foundLaterContent |= BinkVideoLayout.HasVisiblePixelsOutside(player.Video, bounds, false);
                if (player.CurrentFrameIndex == 339)
                    Assert.That(BinkVideoLayout.HasVisiblePixelsOutside(player.Video, bounds, false), Is.False,
                        "A near-black compression pixel on the matte edge must not restore the original bars.");
            }
            TestContext.Out.WriteLine("Later content outside initial matte: " + foundLaterContent);
            // Verify the guard with an actual decoded frame, even if this original stays letterboxed.
            var tooTight = new BinkContentBounds(0, 200, 640, 40);
            stream.Position = 0;
            using var second = new BinkMediaPlayer(stream, leaveOpen: true);
            for (int frame = 0; frame < 90; frame++)
                second.DecodeNextFrame();
            Assert.That(BinkVideoLayout.HasVisiblePixelsOutside(second.Video, tooTight, false), Is.True);
        }
    }
}
