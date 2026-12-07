// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.IO;
    using Core.Utilities;
    using NUnit.Framework;
    using Settings;
    using State;

    public sealed class TitleReplayTests
    {
        [Test]
        public void MiniGameUnlocksPersistAcrossSettingsAndMergeWithoutRelocking()
        {
            var store = new InMemoryKeyValueStore();
            using var settings = new GameSettings(store);
            Assert.That(settings.Progress.MiniGameUnlockMask, Is.Zero);
            settings.Progress.UnlockMiniGame(TitleMiniGame.Appraisal);
            settings.ResetSettings();
            var reloaded = new GlobalProgress(store);
            Assert.That(reloaded.MiniGameUnlockMask, Is.EqualTo(2));
            reloaded.MergeMiniGames(5);
            reloaded.MergeMiniGames(0);
            Assert.That(reloaded.MiniGameUnlockMask, Is.EqualTo(7));
            Assert.That(new GlobalProgress(store, "PAL3A").MiniGameUnlockMask, Is.Zero);
            Assert.Throws<ArgumentOutOfRangeException>(() => reloaded.MergeMiniGames(8));
            Assert.Throws<ArgumentOutOfRangeException>(() => reloaded.UnlockMiniGame((TitleMiniGame)4));
        }

        [Test]
        public void OriginalArchiveFlagsUseTheThreeBoolBytesBeforeSwordState()
        {
            var misc = new byte[0x128];
            misc[0x48] = misc[0x4C] = 1;
            Assert.That(OriginalSaveImporter.ReadOriginalTitleMiniGames(misc), Is.Zero);
            misc[0x49] = 1;
            misc[0x4B] = 1;
            Assert.That(OriginalSaveImporter.ReadOriginalTitleMiniGames(misc), Is.EqualTo(5));
            misc[0x4A] = 1;
            Assert.That(OriginalSaveImporter.ReadOriginalTitleMiniGames(misc), Is.EqualTo(7));
            Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.ReadOriginalTitleMiniGames(new byte[0x4B]));
        }
    }
}
#endif
