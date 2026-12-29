// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Core.Command.SceCommands;
    using UI;
    using GameSystems.Inventory;
    using NUnit.Framework;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class SavePlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator CompletionSaveLegacyOrdinary98RemainsLoadable()
        {
            yield return BootAndEnter();
            using var scope = new CompletionSaveScope();
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            GameSaveSnapshot legacy = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            Assert.That(legacy.CompletionSave, Is.False);
            Assert.That(slots.Write(98, legacy, snapshot => (bool)Call(saves, "ValidateSnapshot", snapshot)), Is.True);
            Pal3.Instance.Execute(new InventoryAddMoneyCommand(17));
            SaveManager.SaveSlotCardData card = saves.GetSlotCardData(98);
            Assert.That(card.CompletionSave, Is.False);
            Assert.That(saves.TryLoadSlot(98, card.Revision, () => { }, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring, "legacy ordinary slot98 restore");
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(legacy.Money));
            Assert.That(Get<GameSettings>().Progress.HasFinished, Is.False);
        }
    }
}
#endif
