// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using Core.Utilities;
    using Engine.Utilities;
    using NUnit.Framework;
    using Settings;
    using State;
    using UnityEngine;

    public sealed class GlobalProgressTests
    {
        [Test]
        public void MovieFlagsSurviveSettingsResetAndSettingsRecreation()
        {
            var store = new InMemoryKeyValueStore();
            using var settings = new GameSettings(store);
            settings.Progress.MarkMovie(@"movie\1A.webm");
            settings.Progress.MarkMovie("end1");
            settings.ResetSettings();
            using var recreated = new GameSettings(store);
            Assert.That(recreated.Progress.IsMovieUnlocked("1a"), Is.True);
            Assert.That(recreated.Progress.IsMovieUnlocked("END1.bik"), Is.True);
            Assert.That(recreated.Progress.IsMovieUnlocked("2E"), Is.False);
        }

        [Test]
        public void ActualPreferenceBackendKeepsTheFlagAcrossStoreInstancesAndSeparatesGames()
        {
            string game = "RecordsTest" + Guid.NewGuid().ToString("N");
            string key = "Progress." + game + ".Movie.1A";
            try
            {
                var progress = new GlobalProgress(new PlayerPrefsStore(), game);
                progress.MarkMovie("1a");
                Assert.That(new GlobalProgress(new PlayerPrefsStore(), game).IsMovieUnlocked("1A"), Is.True);
                Assert.That(new GlobalProgress(new PlayerPrefsStore(), game + "A").IsMovieUnlocked("1A"), Is.False);
            }
            finally
            {
                PlayerPrefs.DeleteKey(key);
                PlayerPrefs.Save();
            }
        }

        [Test]
        public void NativeOpeningAliasesUseOnePal3SlotButRemainDistinctForPal3A()
        {
            var store = new InMemoryKeyValueStore();
            var pal3 = new GlobalProgress(store, "PAL3");
            var pal3a = new GlobalProgress(store, "PAL3A");
            pal3.MarkMovie("Pal3op");
            Assert.That(pal3.IsMovieUnlocked("001"), Is.True);
            Assert.That(pal3a.IsMovieUnlocked("001"), Is.False);
            pal3a.MarkMovie("PAL3OP");
            Assert.That(pal3a.IsMovieUnlocked("001"), Is.False);
            Assert.That(pal3.IsMovieUnlocked(null), Is.False);
            Assert.That(pal3.IsMovieUnlocked(""), Is.False);
        }

#if PAL3A
        [Test]
        public void GhostLastWinSurvivesSettingsResetAndRecreationWithoutBecomingHighestWin()
        {
            var store = new InMemoryKeyValueStore();
            using var settings = new GameSettings(store);
            Assert.That(settings.Progress.GhostStartingLevel, Is.Zero);
            settings.Progress.RecordGhostWin(4);
            Assert.That(settings.Progress.GhostStartingLevel, Is.EqualTo(1));
            settings.Progress.RecordGhostWin(1);
            settings.ResetSettings();
            using var recreated = new GameSettings(store);
            Assert.That(recreated.Progress.GhostStartingLevel, Is.EqualTo(2));
        }

        [TestCase(0, 1)]
        [TestCase(1, 2)]
        [TestCase(2, 3)]
        [TestCase(3, 4)]
        [TestCase(4, 1)]
        public void GhostStartingLevelFollowsTheNativeLastWinMapping(int lastWin, int expectedStart)
        {
            var store = new InMemoryKeyValueStore();
            var progress = new GlobalProgress(store);
            progress.RecordGhostWin(lastWin);
            Assert.That(progress.GhostStartingLevel, Is.EqualTo(expectedStart));
            Assert.That(new GlobalProgress(store).GhostStartingLevel, Is.EqualTo(expectedStart));
        }

        [TestCase(-1)]
        [TestCase(5)]
        public void InvalidGhostWinDoesNotPublishARecord(int level)
        {
            var store = new InMemoryKeyValueStore();
            var progress = new GlobalProgress(store);
            Assert.Throws<ArgumentOutOfRangeException>(() => progress.RecordGhostWin(level));
            Assert.That(progress.GhostStartingLevel, Is.Zero);
            Assert.That(store.TryGet("Progress.PAL3A.GhostHunt.LEVEL", out int _), Is.False);
        }

        [Test]
        public void ActualPreferenceBackendRetainsGhostLevelAndSeparatesGames()
        {
            string game = "GhostRecordsTest" + Guid.NewGuid().ToString("N");
            string key = "Progress." + game + ".GhostHunt.LEVEL";
            try
            {
                var progress = new GlobalProgress(new PlayerPrefsStore(), game);
                progress.RecordGhostWin(3);
                Assert.That(new GlobalProgress(new PlayerPrefsStore(), game).GhostStartingLevel, Is.EqualTo(4));
                Assert.That(new GlobalProgress(new PlayerPrefsStore(), game + "Other").GhostStartingLevel, Is.Zero);
            }
            finally
            {
                PlayerPrefs.DeleteKey(key);
                PlayerPrefs.Save();
            }
        }
#endif
    }
}
