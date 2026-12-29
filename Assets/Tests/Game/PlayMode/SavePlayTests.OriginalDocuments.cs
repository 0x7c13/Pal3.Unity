// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Security.Cryptography;
    using System.Threading;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Data;
    using UI;
    using GamePlay;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using Newtonsoft.Json;
    using NUnit.Framework;
    using Scene;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class SavePlayTests : PlayTestBase
    {
#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalDocumentsPreserveEditedMedicineAndIgnoreUnusableBagReferences()
        {
            yield return BootAndEnter();
            using var fixture = new OriginalDocumentsFixture();
            byte[] archive = File.ReadAllBytes(fixture.Stage(OriginalDocumentsArc).Single());
            var resources = Get<GameResourceProvider>();
            var progress = Get<PlayerProgressManager>();
            GameSaveSnapshot ReadArchive() => OriginalSaveImporter.Read(archive, resources, progress);

            const int canopy = 8145;
            int accessory = BitConverter.ToInt32(archive, 0x9C) + 0x20 + 0x354 + 3 * 12;
            int recipes = BitConverter.ToInt32(archive, 0xAC) + 0x21;
            var original = ReadArchive();
            Assert.That(original.Items[canopy], Is.EqualTo(1));
            BitConverter.GetBytes(canopy).CopyTo(archive, accessory);
            Assert.Throws<InvalidDataException>(() => ReadArchive());

            Array.Clear(archive, accessory + 4, 4);
            Array.Clear(archive, accessory + 16, 4);
            for (int i = 0; i < 8; i++)
                archive[recipes + i] = 1;
            var imported = ReadArchive();
            var gear = imported.Progress[0].Equipment;
            Assert.That(gear[(int)EquipmentSlot.Accessory1], Is.Zero);
            Assert.That(gear[(int)EquipmentSlot.Accessory2], Is.EqualTo(original.Progress[0].Equipment[(int)EquipmentSlot.Accessory2]));
            Assert.That(imported.Items, Is.EquivalentTo(original.Items));
            Assert.That(imported.Special.Compose[0].Count, Is.EqualTo(8));
            Assert.That(imported.Special.IsValid(), Is.True);

            BitConverter.GetBytes(83006).CopyTo(archive, accessory);
            Assert.Throws<InvalidDataException>(() => ReadArchive());
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalDocumentsKeepZhenwuBootsOnJingtianAndRejectOtherWearers()
        {
            yield return BootAndEnter();
            using var fixture = new OriginalDocumentsFixture();
            byte[] archive = File.ReadAllBytes(fixture.Stage(OriginalDocumentsArc).Single());
            var resources = Get<GameResourceProvider>();
            var progress = Get<PlayerProgressManager>();
            GameSaveSnapshot ReadArchive() => OriginalSaveImporter.Read(archive, resources, progress);
            const int boots = 83006;
            int shoeOffset = BitConverter.ToInt32(archive, 0x9C) + 0x20 + 0x354 + 2 * 12;
            GameSaveSnapshot original = ReadArchive();
            Assert.That(original.Items[boots], Is.EqualTo(1));
            Assert.That(progress.CanEquip(0, EquipmentSlot.Shoes, boots), Is.True);
            BitConverter.GetBytes(boots).CopyTo(archive, shoeOffset);
            GameSaveSnapshot imported = ReadArchive();
            Assert.That(imported.Progress[0].Equipment[(int)EquipmentSlot.Shoes], Is.EqualTo(boots));
            Assert.That(imported.Items[boots], Is.EqualTo(original.Items[boots]));

            // The next player record belongs to Xuejian, whose user flag is zero.
            byte[] other = (byte[])archive.Clone();
            BitConverter.GetBytes(boots).CopyTo(other, shoeOffset + 0x580);
            Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.Read(other, resources, progress));
            BitConverter.GetBytes(6603).CopyTo(archive, shoeOffset);
            Assert.Throws<InvalidDataException>(() => ReadArchive());
            BitConverter.GetBytes(int.MaxValue).CopyTo(archive, shoeOffset);
            Assert.Throws<InvalidDataException>(() => ReadArchive());
        }
#endif

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalDocumentsRenamedRemakeSaveIsNotANativeCompletion()
        {
            using var poses = new GhostEntryProcessIsolation();
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var fixture = new OriginalDocumentsFixture();
            var saves = Get<SaveManager>();
            Assert.That(saves.SaveGameStateToSlot(1), Is.True);
            var store = (SaveSlotStore)Field(saves, "_slots");
            byte[] bytes = File.ReadAllBytes(store.GetSlotPath(1));
            Assert.That(saves.TryDeleteSlot(1, saves.GetSlotCardData(1).Revision, out _), Is.True);
            var archive = new OriginalArchiveBytes { Name = "PAL3A98.ARC", Data = bytes };
            var import = saves.ImportOriginalFolderAsync(new[] { archive }, saves.OriginalImportGeneration, () => true);
            yield return Wait(() => import.IsCompleted, "ordinary remake save with a native filename");
            Assert.That(import.Result.Error, Is.Null);
            Assert.That(import.Result.Imported, Is.EqualTo(1));
            Assert.That(saves.SaveSlotExists(1), Is.True);
            Assert.That(saves.SaveSlotExists(SaveManager.CompletionSaveSlotIndex), Is.False);
            yield return EditorTask(saves.OpenEditorDocumentAsync(bytes, null, archive.Name, () => true));
            AssertQaAudioMuted();
        }

#endif

#if PAL3
        private const string OriginalDocumentsArc = "others/游戏存档/PAL3/save/pal26.arc";
#elif PAL3A
        private const string OriginalDocumentsArc = "others/游戏存档/PAL3A/save/pal3a04.arc";
#endif
    }
}
