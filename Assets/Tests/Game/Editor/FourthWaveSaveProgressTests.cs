// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
#if PAL3
    using System.Buffers.Binary;
#endif
    using System.IO;
#if PAL3
    using System.Reflection;
#endif
    using System.Text;
    using Core.Utilities;
    using NUnit.Framework;
    using State;
    using UnityEngine;
#if PAL3
    using BattleModel = global::Pal3.Battle;
#endif

    public sealed class FourthWaveSaveProgressTests
    {
        private static string MoviePath => @"SOFTWARE\SOFTSTAR\" + GameSaveSnapshot.CurrentGame + "_MOVIE";

        public enum StorageFailureKind
        {
            PlayerPrefs,
            Io,
            Unauthorized,
        }

        private static Exception CreateStorageFailure(StorageFailureKind kind) => kind switch
        {
            StorageFailureKind.PlayerPrefs => new PlayerPrefsException("Simulated PlayerPrefs storage failure"),
            StorageFailureKind.Io => new IOException("Simulated IO storage failure"),
            StorageFailureKind.Unauthorized => new UnauthorizedAccessException("Simulated unauthorized storage failure"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

#if PAL3
        private delegate void MiscReader(ReadOnlySpan<byte> data, GameSaveSnapshot snapshot);

        private static MiscReader ReadOriginalMisc => (MiscReader)typeof(OriginalSaveImporter)
            .GetMethod("ReadMisc", BindingFlags.Static | BindingFlags.NonPublic)
            .CreateDelegate(typeof(MiscReader));

        [TestCase(0, BattleModel.BattleSwordPurificationElement.Water, 7)]
        [TestCase(1, BattleModel.BattleSwordPurificationElement.Fire, 8)]
        [TestCase(2, BattleModel.BattleSwordPurificationElement.Thunder, 10)]
        [TestCase(3, BattleModel.BattleSwordPurificationElement.Wind, 9)]
        [TestCase(4, BattleModel.BattleSwordPurificationElement.Earth, 11)]
        [TestCase(5, BattleModel.BattleSwordPurificationElement.None, -1)]
        public void OriginalMiscMagicSwordElementUsesUiOrderForAllFiveElementsAndNone(
            int rawPurgeNum,
            BattleModel.BattleSwordPurificationElement expectedElement,
            int expectedGdbAttribute)
        {
            byte[] misc = new byte[0x128];
            BinaryPrimitives.WriteInt32LittleEndian(misc.AsSpan(0x1C), 2);
            BinaryPrimitives.WriteInt32LittleEndian(misc.AsSpan(0x54), 75);
            BinaryPrimitives.WriteInt32LittleEndian(misc.AsSpan(0x124), rawPurgeNum);

            var snapshot = new GameSaveSnapshot
            {
                Battle = new SavedBattleProgress(),
            };

            ReadOriginalMisc(misc, snapshot);

            Assert.That(snapshot.Battle.IsValid(), Is.True);
            Assert.That(snapshot.Battle.MagicSword.SelectedElement, Is.EqualTo(expectedElement));
            Assert.That(BattleModel.BattleMagicSwordRules.SelectedAttribute(snapshot.Battle.MagicSword.SelectedElement),
                Is.EqualTo(expectedGdbAttribute));

            BattleModel.BattleMagicSwordSnapshot captured = snapshot.Battle.MagicSword.Capture();
            Assert.That(BattleModel.BattleMagicSwordRules.EquipmentAttributeBonus(captured, 3), Is.EqualTo(75));
            for (int attribute = 7; attribute <= 11; attribute++)
            {
                int expectedBonus = attribute == expectedGdbAttribute ? 1 : 0;
                Assert.That(BattleModel.BattleMagicSwordRules.EquipmentAttributeBonus(captured, attribute),
                    Is.EqualTo(expectedBonus), $"attribute {attribute}");
            }
        }

        [TestCase(2, BattleModel.BattleSwordPurificationElement.Thunder, 10, (1 << 4) | (1 << 5))]
        [TestCase(3, BattleModel.BattleSwordPurificationElement.Wind, 9, (1 << 6) | (1 << 7))]
        public void OriginalMiscPurifiedFacesAndSelectedElementAlignWithoutSwappingThunderAndWind(
            int uiElementIndex,
            BattleModel.BattleSwordPurificationElement expectedElement,
            int expectedGdbAttribute,
            int expectedFaceMask)
        {
            byte[] misc = new byte[0x128];
            misc[0x0C + uiElementIndex] = 1;
            misc[0x0C + 5 + uiElementIndex] = 1;
            misc[0x16 + uiElementIndex] = 1;
            BinaryPrimitives.WriteInt32LittleEndian(misc.AsSpan(0x1C), 2);
            BinaryPrimitives.WriteInt32LittleEndian(misc.AsSpan(0x54), 60);
            BinaryPrimitives.WriteInt32LittleEndian(misc.AsSpan(0x124), uiElementIndex);

            var snapshot = new GameSaveSnapshot
            {
                Battle = new SavedBattleProgress(),
            };

            ReadOriginalMisc(misc, snapshot);

            Assert.That(snapshot.Special.PurifiedFaces, Is.EqualTo(expectedFaceMask));
            Assert.That(snapshot.Battle.MagicSword.SelectedElement, Is.EqualTo(expectedElement));
            Assert.That((int)snapshot.Battle.MagicSword.SelectedElement, Is.EqualTo(uiElementIndex));
            Assert.That(BattleModel.BattleMagicSwordRules.EquipmentAttributeBonus(
                snapshot.Battle.MagicSword.Capture(), expectedGdbAttribute), Is.EqualTo(1));
        }

        [TestCase(-1)]
        [TestCase(6)]
        [TestCase(int.MinValue)]
        [TestCase(int.MaxValue)]
        public void OriginalMiscRejectsOutOfRangeMagicSwordElements(int invalidPurgeNum)
        {
            byte[] misc = new byte[0x128];
            BinaryPrimitives.WriteInt32LittleEndian(misc.AsSpan(0x124), invalidPurgeNum);

            var snapshot = new GameSaveSnapshot
            {
                Battle = new SavedBattleProgress(),
            };

            Assert.Throws<InvalidDataException>(() => ReadOriginalMisc(misc, snapshot));
        }
#endif

        [TestCase(StorageFailureKind.PlayerPrefs, true)]
        [TestCase(StorageFailureKind.PlayerPrefs, false)]
        [TestCase(StorageFailureKind.Io, true)]
        [TestCase(StorageFailureKind.Io, false)]
        [TestCase(StorageFailureKind.Unauthorized, true)]
        [TestCase(StorageFailureKind.Unauthorized, false)]
        public void MarkMoviePreservesInMemorySessionStateAndRetriesAfterSetOrCommitStorageFailure(
            StorageFailureKind failureKind,
            bool failAtSet)
        {
            var store = new FaultInjectingStore();
            if (failAtSet)
            {
                store.SetFailure = _ => CreateStorageFailure(failureKind);
            }
            else
            {
                store.CommitFailure = () => CreateStorageFailure(failureKind);
            }

            var progress = new GlobalProgress(store);
            Assert.DoesNotThrow(() => progress.MarkMovie("1A"));
            Assert.That(progress.IsMovieUnlocked("1A"), Is.True);
            Assert.That(progress.IsMovieUnlocked("1a"), Is.True);
            Assert.That(store.SetAttempts, Is.EqualTo(1));
            Assert.That(store.CommitAttempts, Is.EqualTo(failAtSet ? 0 : 1));
            if (failAtSet)
            {
                Assert.That(new GlobalProgress(store.Inner).IsMovieUnlocked("1A"), Is.False);
            }

            // Re-marking the same movie while still dirty must retry once storage recovers.
            store.SetFailure = null;
            store.CommitFailure = null;
            int commitsBeforeRetry = store.CommitAttempts;
            Assert.DoesNotThrow(() => progress.MarkMovie("1A"));
            Assert.That(store.CommitAttempts, Is.EqualTo(commitsBeforeRetry + 1));
            Assert.That(new GlobalProgress(store.Inner).IsMovieUnlocked("1A"), Is.True);

            // Once committed, repeated calls are no-ops with zero extra commits.
            int commitsAfterRetry = store.CommitAttempts;
            progress.MarkMovie("1A");
            Assert.That(store.CommitAttempts, Is.EqualTo(commitsAfterRetry));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void MarkMovieDoesNotSwallowProgrammerExceptionsAndPreservesEarlierDirtyProgress(bool failAtSet)
        {
            var store = new FaultInjectingStore
            {
                SetFailure = _ => new PlayerPrefsException("Initial quota error"),
            };

            var progress = new GlobalProgress(store);
            progress.MarkMovie("1A");
            Assert.That(progress.IsMovieUnlocked("1A"), Is.True);

            store.SetFailure = failAtSet ? _ => new InvalidOperationException("Simulated programmer bug") : null;
            store.CommitFailure = failAtSet ? null : () => new NotSupportedException("Simulated programmer bug");

            if (failAtSet)
            {
                Assert.Throws<InvalidOperationException>(() => progress.MarkMovie("1B"));
                Assert.That(progress.IsMovieUnlocked("1B"), Is.False);
            }
            else
            {
                Assert.Throws<NotSupportedException>(() => progress.MarkMovie("1B"));
            }

            Assert.That(progress.IsMovieUnlocked("1A"), Is.True);

            store.SetFailure = null;
            store.CommitFailure = null;
            progress.MarkMovie("1C");
            var reloaded = new GlobalProgress(store.Inner);
            Assert.That(reloaded.IsMovieUnlocked("1A"), Is.True);
            Assert.That(reloaded.IsMovieUnlocked("1C"), Is.True);
        }

#if PAL3
        [TestCase(StorageFailureKind.PlayerPrefs, true)]
        [TestCase(StorageFailureKind.PlayerPrefs, false)]
        [TestCase(StorageFailureKind.Io, true)]
        [TestCase(StorageFailureKind.Io, false)]
        [TestCase(StorageFailureKind.Unauthorized, true)]
        [TestCase(StorageFailureKind.Unauthorized, false)]
        public void Pal3MiniGamePublicationPreservesAllUnlockedBitsAndFlushesDirtyStateOnRetry(
            StorageFailureKind failureKind,
            bool failAtSet)
        {
            var store = new FaultInjectingStore();
            if (failAtSet)
            {
                store.SetFailure = _ => CreateStorageFailure(failureKind);
            }
            else
            {
                store.CommitFailure = () => CreateStorageFailure(failureKind);
            }

            var progress = new GlobalProgress(store);
            Assert.DoesNotThrow(() => progress.UnlockMiniGame(TitleMiniGame.Wolf));
            Assert.That(progress.IsMiniGameUnlocked(TitleMiniGame.Wolf), Is.True);
            Assert.That(progress.MiniGameUnlockMask, Is.EqualTo(1));

            // Merging multiple new bits when the very first Set throws must keep every bit in session memory.
            Assert.DoesNotThrow(() => progress.MergeMiniGames(6));
            Assert.That(progress.IsMiniGameUnlocked(TitleMiniGame.Appraisal), Is.True);
            Assert.That(progress.IsMiniGameUnlocked(TitleMiniGame.Ski), Is.True);
            Assert.That(progress.MiniGameUnlockMask, Is.EqualTo(7));
            Assert.DoesNotThrow(() => progress.MarkMovie("1A"));
            Assert.That(progress.IsMovieUnlocked("1A"), Is.True);

            if (failAtSet)
            {
                Assert.That(new GlobalProgress(store.Inner).MiniGameUnlockMask, Is.Zero);
                Assert.That(new GlobalProgress(store.Inner).IsMovieUnlocked("1A"), Is.False);
            }

            // Storage recovers: retrying via MergeMiniGames(0) persists all dirty minigames and movies together.
            store.SetFailure = null;
            store.CommitFailure = null;
            int commitsBeforeRetry = store.CommitAttempts;
            progress.MergeMiniGames(0);
            Assert.That(store.CommitAttempts, Is.EqualTo(commitsBeforeRetry + 1));

            var reloaded = new GlobalProgress(store.Inner);
            Assert.That(reloaded.MiniGameUnlockMask, Is.EqualTo(7));
            Assert.That(reloaded.IsMovieUnlocked("1A"), Is.True);

            int commitsAfterRetry = store.CommitAttempts;
            progress.MergeMiniGames(7);
            progress.UnlockMiniGame(TitleMiniGame.Appraisal);
            Assert.That(store.CommitAttempts, Is.EqualTo(commitsAfterRetry));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Pal3MiniGamePublicationDoesNotSwallowProgrammerExceptionsAndKeepsArgumentValidation(bool failAtSet)
        {
            var store = new FaultInjectingStore
            {
                SetFailure = _ => new PlayerPrefsException("Initial quota error"),
            };

            var progress = new GlobalProgress(store);
            progress.UnlockMiniGame(TitleMiniGame.Wolf);

            Assert.Throws<ArgumentOutOfRangeException>(() => progress.UnlockMiniGame((TitleMiniGame)4));
            Assert.Throws<ArgumentOutOfRangeException>(() => progress.MergeMiniGames(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => progress.MergeMiniGames(8));

            store.SetFailure = failAtSet ? _ => new InvalidOperationException("Simulated Set bug") : null;
            store.CommitFailure = failAtSet ? null : () => new InvalidOperationException("Simulated Commit bug");

            Assert.Throws<InvalidOperationException>(() => progress.MergeMiniGames(6));
            Assert.That(progress.IsMiniGameUnlocked(TitleMiniGame.Wolf), Is.True);
            if (failAtSet)
            {
                Assert.That(progress.IsMiniGameUnlocked(TitleMiniGame.Appraisal), Is.False);
                Assert.That(progress.IsMiniGameUnlocked(TitleMiniGame.Ski), Is.False);
            }
        }
#elif PAL3A
        [TestCase(StorageFailureKind.PlayerPrefs, true)]
        [TestCase(StorageFailureKind.PlayerPrefs, false)]
        [TestCase(StorageFailureKind.Io, true)]
        [TestCase(StorageFailureKind.Io, false)]
        [TestCase(StorageFailureKind.Unauthorized, true)]
        [TestCase(StorageFailureKind.Unauthorized, false)]
        public void Pal3AGhostWinPreservesLatestSessionProgressAcrossSetAndCommitFailuresAndRetries(
            StorageFailureKind failureKind,
            bool failAtSet)
        {
            var store = new FaultInjectingStore();
            store.Inner.Set("Progress.PAL3A.GhostHunt.LEVEL", 1);

            if (failAtSet)
            {
                store.SetFailure = _ => CreateStorageFailure(failureKind);
            }
            else
            {
                store.CommitFailure = () => CreateStorageFailure(failureKind);
            }

            var progress = new GlobalProgress(store);
            Assert.That(progress.GhostStartingLevel, Is.EqualTo(2));

            Assert.DoesNotThrow(() => progress.RecordGhostWin(3));
            Assert.That(progress.GhostStartingLevel, Is.EqualTo(4));

            Assert.DoesNotThrow(() => progress.RecordGhostWin(4));
            Assert.That(progress.GhostStartingLevel, Is.EqualTo(1));

            // Returning to the store's previous value while dirty must still update the session state.
            Assert.DoesNotThrow(() => progress.RecordGhostWin(1));
            Assert.That(progress.GhostStartingLevel, Is.EqualTo(2));

            Assert.DoesNotThrow(() => progress.RecordGhostWin(4));
            Assert.DoesNotThrow(() => progress.MarkMovie("1C"));
            Assert.That(progress.GhostStartingLevel, Is.EqualTo(1));
            Assert.That(progress.IsMovieUnlocked("1C"), Is.True);

            // Storage recovers: retrying with the same level flushes both the latest ghost win and dirty movie.
            store.SetFailure = null;
            store.CommitFailure = null;
            int commitsBeforeRetry = store.CommitAttempts;
            progress.RecordGhostWin(4);
            Assert.That(store.CommitAttempts, Is.EqualTo(commitsBeforeRetry + 1));

            var reloaded = new GlobalProgress(store.Inner);
            Assert.That(reloaded.GhostStartingLevel, Is.EqualTo(1));
            Assert.That(reloaded.IsMovieUnlocked("1C"), Is.True);

            int commitsAfterRetry = store.CommitAttempts;
            progress.RecordGhostWin(4);
            Assert.That(store.CommitAttempts, Is.EqualTo(commitsAfterRetry));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Pal3AGhostWinDoesNotSwallowProgrammerExceptionsAndKeepsArgumentValidation(bool failAtSet)
        {
            var store = new FaultInjectingStore
            {
                SetFailure = _ => new PlayerPrefsException("Initial quota error"),
            };

            var progress = new GlobalProgress(store);
            progress.RecordGhostWin(2);
            Assert.That(progress.GhostStartingLevel, Is.EqualTo(3));

            Assert.Throws<ArgumentOutOfRangeException>(() => progress.RecordGhostWin(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => progress.RecordGhostWin(5));

            store.SetFailure = failAtSet ? _ => new InvalidOperationException("Simulated Set bug") : null;
            store.CommitFailure = failAtSet ? null : () => new InvalidOperationException("Simulated Commit bug");

            Assert.Throws<InvalidOperationException>(() => progress.RecordGhostWin(4));
            Assert.That(progress.GhostStartingLevel, Is.EqualTo(3));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Pal3ASetGameFinishedPropagatesPlayerPrefsExceptionAndRollsBackOnlyWrittenState(bool failAtSet)
        {
            var store = new FaultInjectingStore
            {
                SetFailure = failAtSet ? _ => new PlayerPrefsException("Simulated Set quota failure") : null,
                CommitFailure = failAtSet ? null : () => new PlayerPrefsException("Simulated Commit quota failure"),
            };

            var progress = new GlobalProgress(store);
            Assert.Throws<PlayerPrefsException>(() => progress.SetGameFinished(true));
            Assert.That(progress.HasFinished, Is.False);
            Assert.That(store.Inner.TryGet("Progress.PAL3A.FINISH", out bool _), Is.False);

            // Rollback Set failure after Commit failure must not mask the primary exception.
            store.Inner.Set("Progress.PAL3A.FINISH", false);
            int setCalls = 0;
            store.SetFailure = _ => ++setCalls >= 2 ? new PlayerPrefsException("Rollback Set failed") : null;
            store.CommitFailure = () => new IOException("Primary Commit failed");
            Assert.Throws<IOException>(() => progress.SetGameFinished(true));
        }
#endif

        [TestCase(true)]
        [TestCase(false)]
        public void ImportOriginalRollsBackOnPlayerPrefsFailureWithoutLosingDirtySessionProgressAndFlushesOnRecovery(
            bool failAtSet)
        {
            var store = new FaultInjectingStore
            {
                SetFailure = _ => new PlayerPrefsException("Initial session write failure"),
            };

            var progress = new GlobalProgress(store);
            progress.MarkMovie("ExistingSession");
#if PAL3
            progress.UnlockMiniGame(TitleMiniGame.Wolf);
#elif PAL3A
            progress.RecordGhostWin(4);
#endif

            string text = MoviePath + " MOVIE_A 00000003\n";
#if PAL3
            text += @"SOFTWARE\SOFTSTAR\PAL3_S_GAME S_GAME_B 00000001";
#elif PAL3A
            text += @"SOFTWARE\SOFTSTAR\PAL3A_SUBGAME LEVEL 00000001";
#endif
            OriginalUnlockRecords records = OriginalUnlockRecords.Read(Encoding.UTF8.GetBytes(text));

            string firstMovieKey = "Progress." + GameSaveSnapshot.CurrentGame + ".Movie." + records.Movies[0];
            string secondMovieKey = "Progress." + GameSaveSnapshot.CurrentGame + ".Movie." + records.Movies[1];
            store.Inner.Set(firstMovieKey, false);

            if (failAtSet)
            {
                // Succeed on first key, throw PlayerPrefsException on second key to exercise partial Set rollback.
                store.SetFailure = key => key == secondMovieKey
                    ? new PlayerPrefsException("Second key Set failed")
                    : null;
                store.CommitFailure = null;
            }
            else
            {
                store.SetFailure = null;
                store.CommitFailure = () => new PlayerPrefsException("Import Commit failed");
            }

            Assert.Throws<PlayerPrefsException>(() => progress.ImportOriginal(records));
            Assert.That(store.Inner.TryGet(firstMovieKey, out bool restoredFirst) && !restoredFirst, Is.True);
            Assert.That(store.Inner.TryGet(secondMovieKey, out bool _), Is.False);
            Assert.That(progress.IsMovieUnlocked(records.Movies[0]), Is.False);
            Assert.That(progress.IsMovieUnlocked(records.Movies[1]), Is.False);
            Assert.That(progress.IsMovieUnlocked("ExistingSession"), Is.True);
#if PAL3
            Assert.That(progress.IsMiniGameUnlocked(TitleMiniGame.Wolf), Is.True);
            Assert.That(progress.IsMiniGameUnlocked(TitleMiniGame.Appraisal), Is.False);
#elif PAL3A
            Assert.That(progress.GhostStartingLevel, Is.EqualTo(1));
#endif

            // Once storage recovers, explicit import succeeds, applies imported state, and flushes prior dirty items.
            store.SetFailure = null;
            store.CommitFailure = null;
            var result = progress.ImportOriginal(records);
            Assert.That(result.Movies, Is.EqualTo(2));

            var reloaded = new GlobalProgress(store.Inner);
            Assert.That(reloaded.IsMovieUnlocked("ExistingSession"), Is.True);
            Assert.That(reloaded.IsMovieUnlocked(records.Movies[0]), Is.True);
            Assert.That(reloaded.IsMovieUnlocked(records.Movies[1]), Is.True);
#if PAL3
            Assert.That(result.MiniGames, Is.EqualTo(1));
            Assert.That(reloaded.IsMiniGameUnlocked(TitleMiniGame.Wolf), Is.True);
            Assert.That(reloaded.IsMiniGameUnlocked(TitleMiniGame.Appraisal), Is.True);
#elif PAL3A
            Assert.That(result.MiniGames, Is.Zero);
            Assert.That(progress.GhostStartingLevel, Is.EqualTo(2));
            Assert.That(reloaded.GhostStartingLevel, Is.EqualTo(2));
#endif
        }

        [Test]
        public void ImportOriginalRollbackStorageFailureDoesNotMaskPrimaryExceptionOrDropDirtySessionProgress()
        {
            var store = new FaultInjectingStore
            {
                SetFailure = _ => new PlayerPrefsException("Initial session write failure"),
            };

            var progress = new GlobalProgress(store);
            progress.MarkMovie("SessionOnly");

            OriginalUnlockRecords records = OriginalUnlockRecords.Read(
                Encoding.UTF8.GetBytes(MoviePath + " MOVIE_A 00000003"));
            string firstMovieKey = "Progress." + GameSaveSnapshot.CurrentGame + ".Movie." + records.Movies[0];
            string secondMovieKey = "Progress." + GameSaveSnapshot.CurrentGame + ".Movie." + records.Movies[1];
            store.Inner.Set(firstMovieKey, false);

            int firstKeySets = 0;
            store.SetFailure = key =>
            {
                if (key == firstMovieKey)
                {
                    return ++firstKeySets >= 2
                        ? new PlayerPrefsException("Rollback Set failed")
                        : null;
                }

                if (key == secondMovieKey)
                {
                    return new IOException("Primary second-key Set failed");
                }

                return null;
            };

            Assert.Throws<IOException>(() => progress.ImportOriginal(records));
            Assert.That(progress.IsMovieUnlocked("SessionOnly"), Is.True);
        }

#if PAL3A
        [TestCase(false)]
        [TestCase(true)]
        public void ImportingTheSameUncommittedGhostLevelMustCommitOrRetainItsRetry(bool storageStillUnavailable)
        {
            var store = new FaultInjectingStore
            {
                CommitFailure = () => new PlayerPrefsException("Storage unavailable"),
            };
            var progress = new GlobalProgress(store);
            progress.RecordGhostWin(4);
            Assert.That(store.CommitAttempts, Is.EqualTo(1));
            var records = OriginalUnlockRecords.Read(Encoding.UTF8.GetBytes(
                @"SOFTWARE\SOFTSTAR\PAL3A_SUBGAME LEVEL 00000004"));

            if (storageStillUnavailable)
            {
                Assert.Throws<PlayerPrefsException>(() => progress.ImportOriginal(records));
                Assert.That(store.CommitAttempts, Is.EqualTo(2));
                store.CommitFailure = null;
                progress.RecordGhostWin(4);
                Assert.That(store.CommitAttempts, Is.EqualTo(3), "Failed import must retain the pending win for retry.");
            }
            else
            {
                store.CommitFailure = null;
                Assert.DoesNotThrow(() => progress.ImportOriginal(records));
                Assert.That(store.CommitAttempts, Is.EqualTo(2), "A cached value is not proof of a successful commit.");
            }

            int committed = store.CommitAttempts;
            progress.RecordGhostWin(4);
            Assert.That(store.CommitAttempts, Is.EqualTo(committed), "Successful persistence clears the retry marker.");
            Assert.That(progress.GhostStartingLevel, Is.EqualTo(1));
        }
#endif

        private sealed class FaultInjectingStore : ITransactionalKeyValueStore
        {
            internal readonly InMemoryKeyValueStore Inner = new();
            internal Func<string, Exception> SetFailure;
            internal Func<Exception> CommitFailure;
            internal int SetAttempts;
            internal int CommitAttempts;

            public void Set<T>(string key, T value)
            {
                SetAttempts++;
                Exception failure = SetFailure?.Invoke(key);
                if (failure != null)
                {
                    throw failure;
                }

                Inner.Set(key, value);
            }

            public bool TryGet<T>(string key, out T value) => Inner.TryGet(key, out value);

            public void DeleteKey(string key) => Inner.DeleteKey(key);

            public void Commit()
            {
                CommitAttempts++;
                Exception failure = CommitFailure?.Invoke();
                if (failure != null)
                {
                    throw failure;
                }

                Inner.Commit();
            }
        }
    }
}
