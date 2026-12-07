// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.IO;
    using System.Linq;
    using System.Text;
    using Core.Utilities;
    using Engine.Utilities;
    using NUnit.Framework;
    using State;

    public sealed class OriginalUnlockRecordsTests
    {
        private static string MoviePath => @"SOFTWARE\SOFTSTAR\" + GameSaveSnapshot.CurrentGame + "_MOVIE";

        private static string Export(string lines) => "Windows Registry Editor Version 5.00\r\n[HKEY_LOCAL_MACHINE\\" + MoviePath + "]\r\n" + lines;

        [Test]
        public void WindowsDwordsRetainUnsignedBitsAndUseTheNativeSlotOrder()
        {
            var records = OriginalUnlockRecords.Read(Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(
                Export("\"MOVIE_A\"=dword:ffffffff\r\n\"MOVIE_B\"=dword:ffffffff"))).ToArray());
#if PAL3
            Assert.That(records.Movies.Count, Is.EqualTo(52));
            Assert.That(records.Movies[0], Is.EqualTo("001"));
            Assert.That(records.Movies[31], Is.EqualTo("13I3"));
            Assert.That(records.Movies[32], Is.EqualTo("13J"));
#elif PAL3A
            Assert.That(records.Movies.Count, Is.EqualTo(30));
            Assert.That(records.Movies[0], Is.EqualTo("PAL3A"));
#endif
            Assert.That(records.Movies.Last(), Is.EqualTo("END"));
        }

        [Test]
        public void PatchTextSupportsBomCommentsWhitespaceAndMergesWithoutRevokingLocalFlags()
        {
            string text = "\ufeff; PAL3patch registry backup\n# another comment\n// comment\n" + MoviePath + "   MOVIE_A   00000002\n";
#if PAL3
            text += @"SOFTWARE\SOFTSTAR\PAL3_S_GAME S_GAME_B 00000001";
#endif
            var records = OriginalUnlockRecords.Read(Encoding.UTF8.GetBytes(text));
            var store = new InMemoryKeyValueStore();
            var progress = new GlobalProgress(store);
            progress.MarkMovie("ExistingRecord");
            var result = progress.ImportOriginal(records);
            Assert.That(result.Movies, Is.EqualTo(1));
            Assert.That(progress.IsMovieUnlocked("1C"),
#if PAL3
                Is.False);
            Assert.That(progress.IsMovieUnlocked("1A"), Is.True);
            Assert.That(result.MiniGames, Is.EqualTo(1));
            Assert.That(progress.IsMiniGameUnlocked(TitleMiniGame.Appraisal), Is.True);
#elif PAL3A
                Is.True);
            Assert.That(result.MiniGames, Is.Zero);
#endif
            Assert.That(progress.IsMovieUnlocked("ExistingRecord"), Is.True);
            Assert.That(progress.ImportOriginal(records).Movies, Is.Zero);
            Assert.That(new GlobalProgress(store).IsMovieUnlocked(records.Movies.Single()), Is.True);
        }

        [TestCase("\"MOVIE_A\"=hex:01,00,00,00")]
        [TestCase("\"MOVIE_A\"=dword:123456789")]
        [TestCase("\"MOVIE_A\"=-")]
        [TestCase("\"MOVIE_A\"=dword:xyz")]
        [TestCase("\"MOVIE_A\"")]
        public void InvalidRecognizedValuesRejectTheWholeFile(string invalid) =>
            Assert.Throws<InvalidDataException>(() => OriginalUnlockRecords.Read(Encoding.UTF8.GetBytes(
                Export("\"MOVIE_A\"=dword:1\n" + invalid))));

        [Test]
        public void LegacyAnsiTextDoesNotDiscardRecordsBecauseOfUnrelatedLocalizedText()
        {
            byte[] bytes = Encoding.ASCII.GetBytes("REGEDIT4\n; ").Concat(new byte[] { 0xd6, 0xd0, 0xce, 0xc4 })
                .Concat(Encoding.ASCII.GetBytes("\n[HKEY_LOCAL_MACHINE\\" + MoviePath + "]\n\"MOVIE_A\"=dword:1")).ToArray();
            Assert.That(OriginalUnlockRecords.Read(bytes).Movies.Count, Is.EqualTo(1));
            byte[] declaredUtf8 = Encoding.UTF8.GetPreamble().Concat(bytes).ToArray();
            Assert.Throws<InvalidDataException>(() => OriginalUnlockRecords.Read(declaredUtf8),
                "A declared UTF8 encoding must remain strict.");
        }

        [Test]
        public void OtherGameAndUnrelatedRegistryValuesDoNotBecomeUnlocks()
        {
#if PAL3
            const string other = "PAL3A";
#elif PAL3A
            const string other = "PAL3";
#endif
            string foreign = "SOFTWARE\\SOFTSTAR\\" + other + "_MOVIE MOVIE_A FFFFFFFF";
            Assert.Throws<InvalidDataException>(() => OriginalUnlockRecords.Read(Encoding.UTF8.GetBytes(foreign)));
            var records = OriginalUnlockRecords.Read(Encoding.UTF8.GetBytes(foreign + "\n" +
                MoviePath + " MOVIE_A 00000001\nSOFTWARE\\SOFTSTAR\\" + GameSaveSnapshot.CurrentGame + "_SAVE FINISH 00000001"));
            Assert.That(records.Movies.Count, Is.EqualTo(1));
            Assert.That(records.MiniGames, Is.Zero);
        }

        [Test]
        public void WowRegistryExportsAndDuplicateValuesUseTheLastRecognizedDword()
        {
            string text = Export("\"MOVIE_A\"=dword:ffffffff\n\"MOVIE_A\"=dword:00000001")
                .Replace(@"SOFTWARE\SOFTSTAR", @"SOFTWARE\WOW6432Node\SOFTSTAR");
            Assert.That(OriginalUnlockRecords.Read(Encoding.UTF8.GetBytes(text)).Movies.Count, Is.EqualTo(1));
        }

        [Test]
        public void EmptyAndOversizedAndBinaryDocumentsAreRejected()
        {
            Assert.Throws<InvalidDataException>(() => OriginalUnlockRecords.Read(Array.Empty<byte>()));
            Assert.Throws<InvalidDataException>(() => OriginalUnlockRecords.Read(new byte[OriginalUnlockRecords.MaximumBytes + 1]));
            Assert.Throws<InvalidDataException>(() => OriginalUnlockRecords.Read(Encoding.UTF8.GetBytes(Export("\"MOVIE_A\"=dword:1") + "\0")));
        }

        [Test]
        public void FailedPublicationRestoresPreviouslyMissingAndFalseFlags()
        {
            var store = new FailingCommitStore();
            string key = "Progress." + GameSaveSnapshot.CurrentGame + ".Movie.";
#if PAL3
            string first = key + "001";
#elif PAL3A
            string first = key + "PAL3A";
#endif
            store.Inner.Set(first, false);
            var records = OriginalUnlockRecords.Read(Encoding.UTF8.GetBytes(MoviePath + " MOVIE_A 00000003"));
            var progress = new GlobalProgress(store);
            Assert.Throws<IOException>(() => progress.ImportOriginal(records));
            Assert.That(store.Inner.TryGet(first, out bool value) && !value, Is.True);
            Assert.That(progress.IsMovieUnlocked(records.Movies[1]), Is.False);
            Assert.That(store.Inner.TryGet(key + records.Movies[1], out bool _), Is.False);
            store.Fail = false;
            Assert.That(progress.ImportOriginal(records).Movies, Is.EqualTo(2));
        }

        [Test]
        public void GhostLevelIsRecognizedOnlyForPal3AAndNeverImportsOtherGameplayFields()
        {
            const string ghost = @"SOFTWARE\SOFTSTAR\PAL3A_SUBGAME LEVEL 00000002";
#if PAL3
            Assert.Throws<InvalidDataException>(() => OriginalUnlockRecords.Read(Encoding.UTF8.GetBytes(ghost)));
#elif PAL3A
            var levelOnly = OriginalUnlockRecords.Read(Encoding.UTF8.GetBytes(ghost));
            Assert.That(levelOnly.GhostLevel, Is.EqualTo(2));
            Assert.That(levelOnly.Movies, Is.Empty);
#endif
            var mixed = OriginalUnlockRecords.Read(Encoding.UTF8.GetBytes(ghost + "\n" +
                MoviePath + " MOVIE_A 00000001\nSOFTWARE\\SOFTSTAR\\PAL3A_SAVE FINISH 00000001\n" +
                "SOFTWARE\\SOFTSTAR\\PAL3_S_GAME LEVEL FFFFFFFF"));
            Assert.That(mixed.Movies.Count, Is.EqualTo(1));
            Assert.That(mixed.MiniGames, Is.Zero);
#if PAL3
            Assert.That(mixed.GhostLevel, Is.Null);
#elif PAL3A
            Assert.That(mixed.GhostLevel, Is.EqualTo(2));
#endif
        }

#if PAL3A
        [TestCase("FFFFFFFF", 0)]
        [TestCase("00000000", 1)]
        [TestCase("00000001", 2)]
        [TestCase("00000002", 3)]
        [TestCase("00000003", 4)]
        [TestCase("00000004", 1)]
        public void GhostPatchLevelUsesSignedDwordAndNativeStartingRules(string value, int startingLevel)
        {
            var records = OriginalUnlockRecords.Read(Encoding.UTF8.GetBytes(
                @"SOFTWARE\SOFTSTAR\PAL3A_SUBGAME LEVEL " + value));
            var store = new InMemoryKeyValueStore();
            var progress = new GlobalProgress(store);
            var result = progress.ImportOriginal(records);
            Assert.That(result.Movies, Is.Zero);
            Assert.That(result.MiniGames, Is.Zero);
            Assert.That(progress.GhostStartingLevel, Is.EqualTo(startingLevel));
            Assert.That(store.TryGet("Progress.PAL3A.GhostHunt.LEVEL", out int saved), Is.True);
            Assert.That(saved, Is.EqualTo(records.GhostLevel));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void GhostWindowsExportSupportsUnicodeAndWowAliases(bool bigEndian)
        {
            var encoding = new UnicodeEncoding(bigEndian, true, true);
            string text = "Windows Registry Editor Version 5.00\r\n" +
                "[HKEY_LOCAL_MACHINE\\SOFTWARE\\WOW6432Node\\SOFTSTAR\\PAL3A_SUBGAME]\r\n" +
                "\"LEVEL\"=dword:00000004\r\n\"level\"=dword:ffffffff";
            var records = OriginalUnlockRecords.Read(encoding.GetPreamble().Concat(encoding.GetBytes(text)).ToArray());
            Assert.That(records.GhostLevel, Is.EqualTo(-1));
        }

        [Test]
        public void GhostRegedit4AnsiExportAcceptsLocalizedCommentsAndZeroLevel()
        {
            byte[] bytes = Encoding.ASCII.GetBytes("REGEDIT4\n; ").Concat(new byte[] { 0xd6, 0xd0, 0xce, 0xc4 })
                .Concat(Encoding.ASCII.GetBytes("\n[HKEY_LOCAL_MACHINE\\SOFTWARE\\SOFTSTAR\\PAL3A_SUBGAME]\n\"LEVEL\"=dword:0")).ToArray();
            var records = OriginalUnlockRecords.Read(bytes);
            Assert.That(records.GhostLevel, Is.Zero);
            Assert.That(records.Movies, Is.Empty);
        }

        [TestCase("00000005")]
        [TestCase("FFFFFFFE")]
        [TestCase("80000000")]
        [TestCase("-1")]
        [TestCase("100000000")]
        public void InvalidGhostLevelRejectsTheCompleteFileBeforeMoviePublication(string value)
        {
            var store = new InMemoryKeyValueStore();
            var progress = new GlobalProgress(store);
            progress.RecordGhostWin(3);
            string text = MoviePath + " MOVIE_A 00000001\n" +
                @"SOFTWARE\SOFTSTAR\PAL3A_SUBGAME LEVEL " + value;
            Assert.Throws<InvalidDataException>(() => progress.ImportOriginal(
                OriginalUnlockRecords.Read(Encoding.UTF8.GetBytes(text))));
            Assert.That(progress.GhostStartingLevel, Is.EqualTo(4));
            Assert.That(progress.IsMovieUnlocked("PAL3A"), Is.False);
        }

        [TestCase(0, 1)]
        [TestCase(-1, 0)]
        public void ExplicitGhostLevelImportCanLowerLastWinWhileMovieFlagsOnlyMerge(int level, int startingLevel)
        {
            var store = new FailingCommitStore { Fail = false };
            var progress = new GlobalProgress(store);
            progress.RecordGhostWin(4);
            progress.MarkMovie("ExistingRecord");
            var records = OriginalUnlockRecords.Read(Encoding.UTF8.GetBytes(
                MoviePath + " MOVIE_A 00000001\n" + @"SOFTWARE\SOFTSTAR\PAL3A_SUBGAME LEVEL " + unchecked((uint)level).ToString("X8")));
            int commits = store.Commits;
            var result = progress.ImportOriginal(records);
            Assert.That(result.Movies, Is.EqualTo(1));
            Assert.That(result.MiniGames, Is.Zero);
            Assert.That(progress.GhostStartingLevel, Is.EqualTo(startingLevel));
            Assert.That(progress.IsMovieUnlocked("ExistingRecord"), Is.True);
            Assert.That(store.Commits, Is.EqualTo(commits + 1), "Movie and LEVEL publish as one transaction.");
            progress.ImportOriginal(records);
            Assert.That(store.Commits, Is.EqualTo(commits + 1), "An unchanged import needs no publication.");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FailedGhostPublicationRestoresExistingOrMissingLevelAndMovieKeys(bool hadLevel)
        {
            const string levelKey = "Progress.PAL3A.GhostHunt.LEVEL";
            const string movieKey = "Progress.PAL3A.Movie.PAL3A";
            var store = new FailingCommitStore();
            if (hadLevel)
                store.Inner.Set(levelKey, 3);
            store.Inner.Set(movieKey, false);
            var records = OriginalUnlockRecords.Read(Encoding.UTF8.GetBytes(
                MoviePath + " MOVIE_A 00000003\n" + @"SOFTWARE\SOFTSTAR\PAL3A_SUBGAME LEVEL 00000000"));
            var progress = new GlobalProgress(store);
            Assert.Throws<IOException>(() => progress.ImportOriginal(records));
            Assert.That(store.Inner.TryGet(levelKey, out int level), Is.EqualTo(hadLevel));
            if (hadLevel)
                Assert.That(level, Is.EqualTo(3));
            Assert.That(store.Inner.TryGet(movieKey, out bool movie), Is.True);
            Assert.That(movie, Is.False);
            Assert.That(store.Inner.TryGet("Progress.PAL3A.Movie.1C", out bool _), Is.False);
            store.Fail = false;
            Assert.That(progress.ImportOriginal(records).Movies, Is.EqualTo(2));
            Assert.That(progress.GhostStartingLevel, Is.EqualTo(1));
        }
#endif

        private sealed class FailingCommitStore : ITransactionalKeyValueStore
        {
            internal readonly InMemoryKeyValueStore Inner = new();
            internal bool Fail = true;
            internal int Commits;

            public void Set<T>(string key, T value) => Inner.Set(key, value);

            public bool TryGet<T>(string key, out T value) => Inner.TryGet(key, out value);

            public void DeleteKey(string key) => Inner.DeleteKey(key);

            public void Commit()
            {
                Commits++;
                if (Fail)
                    throw new IOException("Simulated publication failure");
                Inner.Commit();
            }
        }
    }
}
