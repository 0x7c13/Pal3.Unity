// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using Core.Command.SceCommands;
    using Data;
    using GamePlay;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using Newtonsoft.Json;
    using NUnit.Framework;
    using Scene;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class SavePlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator UserOriginalArchivesRestorePublishAndReloadEveryOrdinaryCheckpoint()
        {
            yield return BootAndEnter();
            string folder = Path.GetFullPath(Path.Combine(Get<GameResourceProvider>().DataRoot,
                "..", "..", "others", "游戏存档", GameSaveSnapshot.CurrentGame, "save"));
            if (!Directory.Exists(folder))
                Assert.Ignore("The user's local original archives are required.");
            string[] paths = Directory.GetFiles(folder, "*.arc").OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
#if PAL3A
                .Where(path => !string.Equals(Path.GetFileName(path), "pal3a98.arc", StringComparison.OrdinalIgnoreCase))
#endif
                .ToArray();
            Assert.That(paths, Is.Not.Empty);
            // Earlier import tests may have published some of the same archives.
            // Exercise publication, not the duplicate-import shortcut, and restore prior slots.
            using var importFiles = new OriginalDocumentsFixture();
            var saves = Get<SaveManager>();
            var inventory = Get<InventoryManager>();
            var store = (SaveSlotStore)Field(saves, "_slots");
            foreach (string path in paths)
            {
                string name = Path.GetFileName(path);
                Debug.Log("User original archive restore begin: " + name);
                GameSaveSnapshot source = OriginalSaveImporter.Read(File.ReadAllBytes(path),
                    Get<GameResourceProvider>(), Get<PlayerProgressManager>());
                Assert.That((bool)Call(saves, "ValidateSnapshot", source), Is.True, name);
                string digits = new string(Path.GetFileNameWithoutExtension(path).Reverse().TakeWhile(char.IsDigit).Reverse().ToArray());
                int originalSlot = int.Parse(digits, CultureInfo.InvariantCulture);
                byte[] picture = File.ReadAllBytes(Path.Combine(folder, $"PAL3_{originalSlot:0000}.JPG"));
                int slot = Enumerable.Range(1, 97).First(index => !saves.SaveSlotExists(index));
                Assert.That(saves.TryImportOriginalSave(path, () => { }), Is.True, name);
                yield return Wait(() => !saves.IsRestoring, name + " original import");
                Assert.That(saves.SaveSlotExists(slot), Is.True, name + " must publish after successful restore");
                GameSaveSnapshot published = store.Read(slot, _ => true).Snapshot;
                Assert.That(published, Is.Not.Null, name);
                Assert.That(published.Screenshot, Is.EqualTo(picture), name);
                Assert.That(published.Money, Is.EqualTo(source.Money), name);
                Assert.That(published.Items, Is.EquivalentTo(source.Items), name);
                Assert.That(JsonConvert.SerializeObject(published.Minimap),
                    Is.EqualTo(JsonConvert.SerializeObject(source.Minimap)), name);
                AssertUserOriginalArchiveWorld(source, name);

                // A failed load can recover the current world. Change a real
                // field first, so recovering that world cannot pass as a reload.
                int delta = source.Money == int.MaxValue ? -1 : 1;
                inventory.Execute(new InventoryAddMoneyCommand(delta));
                Assert.That(inventory.GetTotalMoney(), Is.Not.EqualTo(source.Money), name);
                Assert.That(saves.TryLoadSlot(slot, saves.GetSlotCardData(slot).Revision, () => { }, out bool changed), Is.True, name);
                Assert.That(changed, Is.False, name);
                yield return Wait(() => !saves.IsRestoring, name + " imported slot reload");
                AssertUserOriginalArchiveWorld(source, name);
                Assert.That(saves.GetSlotCardData(slot).Screenshot, Is.EqualTo(picture), name);
                Debug.Log("User original archive restore complete: " + name);
            }
        }

        private static void AssertUserOriginalArchiveWorld(GameSaveSnapshot source, string name)
        {
            var scenes = Get<SceneManager>();
            Assert.That(scenes.CurrentSceneAddress, Is.EqualTo((source.City, source.Scene)), name);
            Assert.That(Get<PlayerActorManager>().GetPlayerActorId(), Is.EqualTo(source.Player), name);
            Assert.That(scenes.GetCurrentScene().GetActorGameEntity(source.Player), Is.Not.Null, name);
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(source.Money), name);
            Assert.That(Get<InventoryManager>().GetAllItems(), Is.EquivalentTo(source.Items), name);
#if PAL3
            Assert.That(JsonConvert.SerializeObject(Get<GameSystems.Special.PawnshopManager>().Capture()),
                Is.EqualTo(JsonConvert.SerializeObject(source.Pawnshop)), name + " pawnshop");
#elif PAL3A
            if (source.City == "q05" && source.Scene == "q05")
            {
                foreach (byte id in new byte[] { 11, 12 })
                {
                    var model = scenes.GetCurrentScene().GetSceneObject(id).GetCvdModelRenderer();
                    Assert.That(model, Is.Not.Null, name + " _n07 door " + id);
                    var textures = (IDictionary)Field(model, "_textureCache");
                    Assert.That(textures.Keys, Is.EquivalentTo(new[] { "chuang.tga" }), name);
                    MeshFilter[] meshes = model.GameEntity.GetComponentsInChildren<MeshFilter>();
                    Assert.That(meshes.Length, Is.EqualTo(2), name);
                    Assert.That(meshes.Sum(mesh => mesh.sharedMesh.triangles.Length), Is.EqualTo(60), name);
                }
            }
#endif
            var progress = Get<PlayerProgressManager>();
            foreach (int actor in source.Formation.Keys)
                Assert.That(progress.GetLevel(actor), Is.EqualTo(source.Progress[actor].Level), name + " actor " + actor);
        }
    }
}
