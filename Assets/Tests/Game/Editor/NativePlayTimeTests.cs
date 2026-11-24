// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Buffers.Binary;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;
    using Engine.Services;
    using NUnit.Framework;
    using State;

    public sealed class NativePlayTimeTests
    {
        private string _root;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), $"pal3-playtime-test-{Guid.NewGuid():N}");
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }

        [Test]
        public void TrackerTicksRestoresResetsAndNeverResetsMonotonicWorldClock()
        {
            var clock = GameTimeProvider.Instance;
            Func<bool> previousPause = clock.PauseRequested;
            try
            {
                clock.PauseRequested = () => false;
                clock.Tick(2.5f);
                double worldClockBefore = clock.TimeSinceStartup;
                Assert.That(worldClockBefore, Is.GreaterThanOrEqualTo(2.5d));

                var tracker = new PlayTimeTracker();
                Assert.That(tracker.TotalSeconds, Is.EqualTo(0d));

                tracker.Tick(1.25f, isActivePlay: true);
                tracker.Tick(3.5f, isActivePlay: false);
                tracker.Tick(0f, isActivePlay: true);
                tracker.Tick(-5f, isActivePlay: true);
                tracker.Tick(float.NaN, isActivePlay: true);
                tracker.Tick(float.PositiveInfinity, isActivePlay: true);
                Assert.That(tracker.TotalSeconds, Is.EqualTo(1.25d).Within(1e-6));

                tracker.Restore(3723.75d);
                Assert.That(tracker.TotalSeconds, Is.EqualTo(3723.75d));
                Assert.That(clock.TimeSinceStartup, Is.EqualTo(worldClockBefore));

                tracker.Reset();
                Assert.That(tracker.TotalSeconds, Is.EqualTo(0d));
                Assert.That(clock.TimeSinceStartup, Is.EqualTo(worldClockBefore));

                tracker.Restore(-10d);
                Assert.That(tracker.TotalSeconds, Is.EqualTo(0d));
                tracker.Restore(double.NaN);
                Assert.That(tracker.TotalSeconds, Is.EqualTo(0d));
                tracker.Restore(double.PositiveInfinity);
                Assert.That(tracker.TotalSeconds, Is.EqualTo(0d));

                clock.Tick(1f);
                Assert.That(clock.TimeSinceStartup, Is.GreaterThan(worldClockBefore));
            }
            finally
            {
                clock.PauseRequested = previousPause;
            }
        }

        [TestCase(0d, "00:00:00")]
        [TestCase(59.9d, "00:00:59")]
        [TestCase(60d, "00:01:00")]
        [TestCase(3661.8d, "01:01:01")]
        [TestCase(359999.9d, "99:59:59")]
        [TestCase(360000d, "100:00:00")]
        [TestCase(445506.4d, "123:45:06")]
        [TestCase(-5d, "00:00:00")]
        [TestCase(double.NaN, "00:00:00")]
        [TestCase(double.PositiveInfinity, "00:00:00")]
        public void FormatMatchesOriginalHoursMinutesSecondsLayout(double seconds, string expected)
        {
            Assert.That(PlayTimeTracker.Format(seconds), Is.EqualTo(expected));
        }

        [Test]
        public void ActivePlayCountsGameplayCutsceneCombatAndOverlayMiniGamesOnly()
        {
            Assert.That(PlayTimeTracker.ShouldCount(
                GameState.Gameplay,
                isDebugging: false,
                hasActiveScene: true,
                isInInitView: false,
                isMainMenuOpen: false,
                isWorldMapVisible: false,
                isRestoring: false,
                hasActiveMiniGame: false,
                isWorldClockPaused: false), Is.True);

            Assert.That(PlayTimeTracker.ShouldCount(
                GameState.Cutscene,
                isDebugging: false,
                hasActiveScene: true,
                isInInitView: false,
                isMainMenuOpen: false,
                isWorldMapVisible: false,
                isRestoring: false,
                hasActiveMiniGame: false,
                isWorldClockPaused: false), Is.True);

            Assert.That(PlayTimeTracker.ShouldCount(
                GameState.Combat,
                isDebugging: false,
                hasActiveScene: true,
                isInInitView: false,
                isMainMenuOpen: false,
                isWorldMapVisible: false,
                isRestoring: false,
                hasActiveMiniGame: false,
                isWorldClockPaused: false), Is.True);

            // Overlay minigames hosted by MiniGameHost enter UI state and pause the world clock to freeze scripts.
            Assert.That(PlayTimeTracker.ShouldCount(
                GameState.UI,
                isDebugging: false,
                hasActiveScene: true,
                isInInitView: false,
                isMainMenuOpen: false,
                isWorldMapVisible: false,
                isRestoring: false,
                hasActiveMiniGame: true,
                isWorldClockPaused: true), Is.True);
        }

        [Test]
        public void TitleMenusWorldMapPausedDebugVideoRestoreAndNoSceneAreExcluded()
        {
            // Title / InitView (even while title camera orbit keeps the world clock running).
            Assert.That(PlayTimeTracker.ShouldCount(
                GameState.Gameplay,
                isDebugging: false,
                hasActiveScene: true,
                isInInitView: true,
                isMainMenuOpen: false,
                isWorldMapVisible: false,
                isRestoring: false,
                hasActiveMiniGame: false,
                isWorldClockPaused: false), Is.False);

            // No loaded scene.
            Assert.That(PlayTimeTracker.ShouldCount(
                GameState.Gameplay,
                isDebugging: false,
                hasActiveScene: false,
                isInInitView: false,
                isMainMenuOpen: false,
                isWorldMapVisible: false,
                isRestoring: false,
                hasActiveMiniGame: false,
                isWorldClockPaused: false), Is.False);

            // In-game main or service menu open.
            Assert.That(PlayTimeTracker.ShouldCount(
                GameState.UI,
                isDebugging: false,
                hasActiveScene: true,
                isInInitView: false,
                isMainMenuOpen: true,
                isWorldMapVisible: false,
                isRestoring: false,
                hasActiveMiniGame: false,
                isWorldClockPaused: true), Is.False);

            // World map visible.
            Assert.That(PlayTimeTracker.ShouldCount(
                GameState.UI,
                isDebugging: false,
                hasActiveScene: true,
                isInInitView: false,
                isMainMenuOpen: false,
                isWorldMapVisible: true,
                isRestoring: false,
                hasActiveMiniGame: false,
                isWorldClockPaused: true), Is.False);

            // Debug console open during gameplay or overlay minigame.
            Assert.That(PlayTimeTracker.ShouldCount(
                GameState.Gameplay,
                isDebugging: true,
                hasActiveScene: true,
                isInInitView: false,
                isMainMenuOpen: false,
                isWorldMapVisible: false,
                isRestoring: false,
                hasActiveMiniGame: false,
                isWorldClockPaused: false), Is.False);

            Assert.That(PlayTimeTracker.ShouldCount(
                GameState.UI,
                isDebugging: true,
                hasActiveScene: true,
                isInInitView: false,
                isMainMenuOpen: false,
                isWorldMapVisible: false,
                isRestoring: false,
                hasActiveMiniGame: true,
                isWorldClockPaused: true), Is.False);

            Assert.That(PlayTimeTracker.ShouldCount(
                GameState.Debug,
                isDebugging: false,
                hasActiveScene: true,
                isInInitView: false,
                isMainMenuOpen: false,
                isWorldMapVisible: false,
                isRestoring: false,
                hasActiveMiniGame: false,
                isWorldClockPaused: false), Is.False);

            // Plain UI state without an active minigame.
            Assert.That(PlayTimeTracker.ShouldCount(
                GameState.UI,
                isDebugging: false,
                hasActiveScene: true,
                isInInitView: false,
                isMainMenuOpen: false,
                isWorldMapVisible: false,
                isRestoring: false,
                hasActiveMiniGame: false,
                isWorldClockPaused: false), Is.False);

            // Video playback (matches original BinkVideo::DoModal + SkipTime semantics).
            Assert.That(PlayTimeTracker.ShouldCount(
                GameState.VideoPlaying,
                isDebugging: false,
                hasActiveScene: true,
                isInInitView: false,
                isMainMenuOpen: false,
                isWorldMapVisible: false,
                isRestoring: false,
                hasActiveMiniGame: false,
                isWorldClockPaused: false), Is.False);

            // Save restoration in progress.
            Assert.That(PlayTimeTracker.ShouldCount(
                GameState.Cutscene,
                isDebugging: false,
                hasActiveScene: true,
                isInInitView: false,
                isMainMenuOpen: false,
                isWorldMapVisible: false,
                isRestoring: true,
                hasActiveMiniGame: false,
                isWorldClockPaused: false), Is.False);

            // World clock paused outside an overlay minigame.
            Assert.That(PlayTimeTracker.ShouldCount(
                GameState.Gameplay,
                isDebugging: false,
                hasActiveScene: true,
                isInInitView: false,
                isMainMenuOpen: false,
                isWorldMapVisible: false,
                isRestoring: false,
                hasActiveMiniGame: false,
                isWorldClockPaused: true), Is.False);
        }

        [Test]
        public void SnapshotPersistsPlayTimeBackwardsCompatiblyAndRecoversBackupWhenInvalid()
        {
            Assert.That(GameSaveSnapshot.CurrentVersion, Is.EqualTo(2));

            var store = new SaveSlotStore(_root);
            var first = new GameSaveSnapshot
            {
                City = "m01",
                Scene = "2",
                Money = 100,
                PlayTimeSeconds = 4567.25d,
            };
            Assert.That(store.Write(1, first, IsValidSnapshot), Is.True);

            var (restored, recoveredBackup) = new SaveSlotStore(_root).Read(1, IsValidSnapshot);
            Assert.That(recoveredBackup, Is.False);
            Assert.That(restored.PlayTimeSeconds, Is.EqualTo(4567.25d));

            // Simulate a newer save whose primary has an invalid negative playtime -> falls back to backup.
            var second = new GameSaveSnapshot
            {
                City = "m01",
                Scene = "2",
                Money = 200,
                PlayTimeSeconds = 5000d,
            };
            Assert.That(store.Write(1, second, IsValidSnapshot), Is.True);

            string primaryPath = store.GetSlotPath(1);
            string primaryJson = File.ReadAllText(primaryPath).Split('\n', 2)[1];
            string negativeJson = primaryJson.Replace("\"PlayTimeSeconds\": 5000.0", "\"PlayTimeSeconds\": -12.5");
            Assert.That(negativeJson, Is.Not.EqualTo(primaryJson));
            File.WriteAllText(primaryPath, WrapChecksum(negativeJson));

            var fallback = new SaveSlotStore(_root).Read(1, IsValidSnapshot);
            Assert.That(fallback.RecoveredBackup, Is.True);
            Assert.That(fallback.Snapshot.PlayTimeSeconds, Is.EqualTo(4567.25d));

            // Simulate a pre-existing v2 save file that omits PlayTimeSeconds completely -> defaults to 0.
            string legacyJson = RemoveJsonPropertyLine(primaryJson, "\"PlayTimeSeconds\":");
            Assert.That(legacyJson, Does.Not.Contain("PlayTimeSeconds"));
            string slotTwoPath = store.GetSlotPath(2);
            File.WriteAllText(slotTwoPath, WrapChecksum(legacyJson));

            var legacy = new SaveSlotStore(_root).Read(2, IsValidSnapshot);
            Assert.That(legacy.RecoveredBackup, Is.False);
            Assert.That(legacy.Snapshot, Is.Not.Null);
            Assert.That(legacy.Snapshot.PlayTimeSeconds, Is.EqualTo(0d));
        }

        [Test]
        public void OriginalSaveHeaderReadsVariantPlayTimeOffsetTypeAndUnit()
        {
#if PAL3
            const int headerSize = 0xDC;
            byte[] header = new byte[headerSize];
            // Exact bytes from original PAL3 pal00.arc @ 0x48 (IEEE-754 float: 974.9968872070312s).
            header[0x48] = 0xCD;
            header[0x49] = 0xBF;
            header[0x4A] = 0x73;
            header[0x4B] = 0x44;
            Assert.That(OriginalSaveImporter.ReadHeaderPlayTimeSeconds(header), Is.EqualTo(974.9968872070312d).Within(1e-4));

            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(0x48), BitConverter.SingleToInt32Bits(366100.5f));
            Assert.That(OriginalSaveImporter.ReadHeaderPlayTimeSeconds(header), Is.EqualTo(366100.5d).Within(1e-2));

            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(0x48), BitConverter.SingleToInt32Bits(-10f));
            Assert.That(OriginalSaveImporter.ReadHeaderPlayTimeSeconds(header), Is.EqualTo(0d));

            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(0x48), BitConverter.SingleToInt32Bits(float.NaN));
            Assert.That(OriginalSaveImporter.ReadHeaderPlayTimeSeconds(header), Is.EqualTo(0d));

            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(0x48), BitConverter.SingleToInt32Bits(float.PositiveInfinity));
            Assert.That(OriginalSaveImporter.ReadHeaderPlayTimeSeconds(header), Is.EqualTo(0d));
#elif PAL3A
            const int headerSize = 0xE0;
            byte[] header = new byte[headerSize];
            // Exact bytes from original PAL3A pal3a00.arc @ 0x48 (IEEE-754 double: 4288.4907665754645s).
            header[0x48] = 0x97;
            header[0x49] = 0xD7;
            header[0x4A] = 0xE0;
            header[0x4B] = 0xA2;
            header[0x4C] = 0x7D;
            header[0x4D] = 0xC0;
            header[0x4E] = 0xB0;
            header[0x4F] = 0x40;
            Assert.That(OriginalSaveImporter.ReadHeaderPlayTimeSeconds(header), Is.EqualTo(4288.4907665754645d).Within(1e-9));

            BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(0x48), BitConverter.DoubleToInt64Bits(366100.75d));
            Assert.That(OriginalSaveImporter.ReadHeaderPlayTimeSeconds(header), Is.EqualTo(366100.75d));

            BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(0x48), BitConverter.DoubleToInt64Bits(-10d));
            Assert.That(OriginalSaveImporter.ReadHeaderPlayTimeSeconds(header), Is.EqualTo(0d));

            BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(0x48), BitConverter.DoubleToInt64Bits(double.NaN));
            Assert.That(OriginalSaveImporter.ReadHeaderPlayTimeSeconds(header), Is.EqualTo(0d));

            BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(0x48), BitConverter.DoubleToInt64Bits(double.PositiveInfinity));
            Assert.That(OriginalSaveImporter.ReadHeaderPlayTimeSeconds(header), Is.EqualTo(0d));
#endif
            Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.ReadHeaderPlayTimeSeconds(new byte[0x48]));
        }

        private static bool IsValidSnapshot(GameSaveSnapshot snapshot)
        {
            return snapshot != null &&
                snapshot.Game == GameSaveSnapshot.CurrentGame &&
                snapshot.Version == GameSaveSnapshot.CurrentVersion &&
                PlayTimeTracker.IsValid(snapshot.PlayTimeSeconds);
        }

        private static string WrapChecksum(string json)
        {
            using var sha256 = SHA256.Create();
            string digest = BitConverter.ToString(sha256.ComputeHash(Encoding.UTF8.GetBytes(json))).Replace("-", string.Empty);
            return $"PAL3SAVE {digest}\n{json}";
        }

        private static string RemoveJsonPropertyLine(string json, string propertyToken)
        {
            var lines = json.Split('\n');
            var builder = new StringBuilder(json.Length);
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Contains(propertyToken, StringComparison.Ordinal))
                {
                    continue;
                }

                if (builder.Length > 0)
                {
                    builder.Append('\n');
                }

                builder.Append(lines[i]);
            }

            return builder.ToString();
        }
    }
}
