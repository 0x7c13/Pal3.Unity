// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Buffers.Binary;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Command.Extensions;
    using UI;
    using GameSystems.Special;
    using NUnit.Framework;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class TitleSaveSlotScope : IDisposable
        {
            private readonly string _directory = Path.Combine(Application.persistentDataPath, "Saves", "PAL3A");
            private readonly Dictionary<string, byte[]> _files;

            internal TitleSaveSlotScope()
            {
                Assert.That(Application.companyName, Does.StartWith("Pal3 Native Menus QA"));
                Directory.CreateDirectory(_directory);
                _files = Directory.GetFiles(_directory, "slot_99.save*").ToDictionary(path => path, File.ReadAllBytes);
                foreach (string path in _files.Keys)
                    File.Delete(path);
            }

            public void Dispose()
            {
                Get<MainMenu>().HideMenu();
                foreach (string path in Directory.GetFiles(_directory, "slot_99.save*"))
                    File.Delete(path);
                foreach (var file in _files)
                    File.WriteAllBytes(file.Key, file.Value);
            }
        }

        private static TitleAchievementProgress ImportedTitleState()
        {
            var misc = new byte[0x3FE];
            misc[0x284] = 0x10;
            BinaryPrimitives.WriteUInt64LittleEndian(misc.AsSpan(0x2E8), 0xA123456789ABCDEFUL);
            BinaryPrimitives.WriteUInt32LittleEndian(misc.AsSpan(0x2F0), 0xF00003FF);
            for (int i = 0; i < 28; i++)
                BinaryPrimitives.WriteInt32LittleEndian(misc.AsSpan(0x2F4 + i * 4), i * 17 - 3);
            BinaryPrimitives.WriteInt32LittleEndian(misc.AsSpan(0x364), 37);
            return OriginalSaveImporter.ReadOriginalTitleProgress(misc);
        }

        private static void AssertTitleState(TitleAchievementProgress actual, TitleAchievementProgress expected)
        {
            Assert.That(actual, Is.Not.Null);
            Assert.That(actual.MainFlags, Is.EqualTo(expected.MainFlags));
            Assert.That(actual.CombinedAttackFlags, Is.EqualTo(expected.CombinedAttackFlags));
            Assert.That(actual.Counters, Is.EqualTo(expected.Counters));
            Assert.That(actual.LatestTitleIndex, Is.EqualTo(expected.LatestTitleIndex));
            Assert.That(actual.GoldenStatue, Is.EqualTo(expected.GoldenStatue));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleStateImportedRawFieldsSurviveActualNormalSaveRestoreAndGameReset()
        {
            yield return BootAndEnter();
            using var scope = new TitleSaveSlotScope();
            var titles = Get<TitleAchievementManager>();
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            TitleAchievementProgress imported = ImportedTitleState();
            titles.Restore(imported);
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            AssertTitleState(slots.Read(99, save => (bool)Call(saves, "ValidateSnapshot", save)).Snapshot.Titles, imported);
            titles.Restore(null);
            SaveManager.SaveSlotCardData card = saves.GetSlotCardData(99);
            Assert.That(saves.TryLoadSlot(99, card.Revision, () => { }, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring, "title-state normal slot restore");
            AssertTitleState(titles.Capture(), imported);
            Pal3.Instance.Execute(new ResetGameStateCommand());
            AssertTitleState(titles.Capture(), new TitleAchievementProgress { GoldenStatue = imported.GoldenStatue });
        }

    }
}
#endif
