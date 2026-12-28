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

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class CompletionSaveScope : IDisposable
        {
            private const string FinishKey = "Progress.PAL3A.FINISH";
            private readonly string _directory = Path.Combine(Application.persistentDataPath, "Saves", "PAL3A");
            private readonly Dictionary<string, byte[]> _files;
            private readonly bool _hadFinish = PlayerPrefs.HasKey(FinishKey);
            private readonly int _finish = PlayerPrefs.GetInt(FinishKey);

            internal string Path98 => Path.Combine(_directory, "slot_98.save");

            internal CompletionSaveScope()
            {
                Assert.That(Application.companyName, Does.StartWith("Pal3 Native Menus QA"));
                Directory.CreateDirectory(_directory);
                _files = Directory.GetFiles(_directory, "slot_98.save*").ToDictionary(path => path, File.ReadAllBytes);
                foreach (string path in _files.Keys)
                    File.Delete(path);
                PlayerPrefs.DeleteKey(FinishKey);
            }

            public void Dispose()
            {
                Get<MainMenu>().CloseServiceMenu();
                foreach (string path in Directory.GetFiles(_directory, "slot_98.save*"))
                    File.Delete(path);
                foreach (var file in _files)
                    File.WriteAllBytes(file.Key, file.Value);
                if (_hadFinish)
                    PlayerPrefs.SetInt(FinishKey, _finish);
                else
                    PlayerPrefs.DeleteKey(FinishKey);
                PlayerPrefs.Save();
            }
        }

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
