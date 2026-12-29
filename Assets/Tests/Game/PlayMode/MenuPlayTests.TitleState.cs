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

    public sealed partial class MenuPlayTests : PlayTestBase
    {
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
