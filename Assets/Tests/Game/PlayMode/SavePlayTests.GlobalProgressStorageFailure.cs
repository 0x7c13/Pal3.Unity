// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Buffers.Binary;
    using System.Collections;
    using System.IO;
    using System.Reflection;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Utilities;
    using Data;
    using UI;
    using GamePlay;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using NUnit.Framework;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;
    using BattleModel = global::Pal3.Battle;

    public sealed partial class SavePlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator Pal3OriginalBinaryArchiveMagicSwordElementUsesUiOrderWithoutSwappingThunderAndWind()
        {
            yield return BootAndEnter();
            var resources = Get<GameResourceProvider>();
            var progress = Get<PlayerProgressManager>();
            var saves = Get<SaveManager>();

            string archivePath = Path.GetFullPath(Path.Combine(
                resources.DataRoot, "..", "..", "PAL3 Installation", "save", "pal00.arc"));
            if (!File.Exists(archivePath))
            {
                Assert.Ignore("PAL3 original installation archive pal00.arc is required.");
            }

            byte[] original = File.ReadAllBytes(archivePath);
            int miscOffset = BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(0x98 + 20));
            Assert.That(BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(miscOffset + 0x124)), Is.EqualTo(3));

            GameSaveSnapshot unmodified = OriginalSaveImporter.Read(original, resources, progress);
            Assert.That((bool)Call(saves, "ValidateSnapshot", unmodified), Is.True);
            Assert.That(unmodified.Battle.MagicSword.SelectedElement,
                Is.EqualTo(BattleModel.BattleSwordPurificationElement.Wind));
            Assert.That(BattleModel.BattleMagicSwordRules.SelectedAttribute(unmodified.Battle.MagicSword.SelectedElement),
                Is.EqualTo(9));
            Assert.That(BattleModel.BattleMagicSwordRules.EquipmentAttributeBonus(
                unmodified.Battle.MagicSword.Capture(), 9), Is.EqualTo(1));
            Assert.That(BattleModel.BattleMagicSwordRules.EquipmentAttributeBonus(
                unmodified.Battle.MagicSword.Capture(), 10), Is.Zero);

            (int Raw, BattleModel.BattleSwordPurificationElement Element, int Attribute)[] cases =
            {
                (0, BattleModel.BattleSwordPurificationElement.Water, 7),
                (1, BattleModel.BattleSwordPurificationElement.Fire, 8),
                (2, BattleModel.BattleSwordPurificationElement.Thunder, 10),
                (3, BattleModel.BattleSwordPurificationElement.Wind, 9),
                (4, BattleModel.BattleSwordPurificationElement.Earth, 11),
                (5, BattleModel.BattleSwordPurificationElement.None, -1),
            };

            foreach (var entry in cases)
            {
                byte[] candidate = (byte[])original.Clone();
                Array.Clear(candidate, miscOffset + 0x0C, 15);
                if (entry.Raw < 5)
                {
                    candidate[miscOffset + 0x0C + entry.Raw] = 1;
                }

                BinaryPrimitives.WriteInt32LittleEndian(candidate.AsSpan(miscOffset + 0x124), entry.Raw);

                GameSaveSnapshot imported = OriginalSaveImporter.Read(candidate, resources, progress);
                Assert.That((bool)Call(saves, "ValidateSnapshot", imported), Is.True, $"raw {entry.Raw}");
                Assert.That(imported.Battle.MagicSword.SelectedElement, Is.EqualTo(entry.Element), $"raw {entry.Raw}");
                Assert.That(BattleModel.BattleMagicSwordRules.SelectedAttribute(imported.Battle.MagicSword.SelectedElement),
                    Is.EqualTo(entry.Attribute), $"raw {entry.Raw}");

                int expectedFaces = entry.Raw < 5 ? 1 << (entry.Raw * 2) : 0;
                Assert.That(imported.Special.PurifiedFaces, Is.EqualTo(expectedFaces), $"raw {entry.Raw}");

                BattleModel.BattleMagicSwordSnapshot captured = imported.Battle.MagicSword.Capture();
                for (int attribute = 7; attribute <= 11; attribute++)
                {
                    int expectedBonus = attribute == entry.Attribute ? 1 : 0;
                    Assert.That(BattleModel.BattleMagicSwordRules.EquipmentAttributeBonus(captured, attribute),
                        Is.EqualTo(expectedBonus), $"raw {entry.Raw}, attribute {attribute}");
                }
            }

            foreach (int invalid in new[] { -1, 6 })
            {
                byte[] candidate = (byte[])original.Clone();
                BinaryPrimitives.WriteInt32LittleEndian(candidate.AsSpan(miscOffset + 0x124), invalid);
                Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.Read(candidate, resources, progress));
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator Pal3DuplicateImportsRepairTitleUnlocksWithoutChangingStoryFlags()
        {
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var fixture = new OriginalDocumentsFixture();
            var saves = Get<SaveManager>();
            var store = (SaveSlotStore)Field(saves, "_slots");
            var progress = Get<GameSettings>().Progress;
            progress.RestoreStoryMiniGames(1);
            Assert.That(saves.SaveGameStateToSlot(1), Is.True);
            progress.RestoreStoryMiniGames(4);
            Assert.That(saves.SaveGameStateToSlot(2), Is.True);
            progress.RestoreStoryMiniGames(2);
            Assert.That(progress.MiniGameUnlockMask, Is.Zero);

            Assert.That(saves.TryImportOriginalSave(store.GetSlotPath(1), () => Assert.Fail("Duplicate restored the scene.")), Is.True);
            var archive = new OriginalArchiveBytes { Name = "copy.save", Data = File.ReadAllBytes(store.GetSlotPath(2)) };
            var import = saves.ImportOriginalFolderAsync(new[] { archive }, saves.OriginalImportGeneration, () => true);
            yield return Wait(() => import.IsCompleted, "duplicate folder import");
            Assert.That(import.Result.Error, Is.Null);
            Assert.That(import.Result.Duplicates, Is.EqualTo(1));
            Assert.That(import.Result.Imported, Is.Zero);
            Assert.That(progress.MiniGameUnlockMask, Is.EqualTo(5));
            Assert.That(progress.StoryMiniGameUnlockMask, Is.EqualTo(2));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator Pal3RedirectedSlotLoadMergesTitleUnlocksWithoutChangingStoryFlags()
        {
            yield return BootAndEnter();
            using var slotScope = new SceneStorageSlotScope();
            using var preferences = new ReplayPreferences();
            var saves = Get<SaveManager>();
            var progress = Get<GameSettings>().Progress;
            progress.RestoreStoryMiniGames(2);
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            progress.UnlockMiniGame(TitleMiniGame.Ski);
            Assert.That(progress.MiniGameUnlockMask, Is.EqualTo(4));

            using var probe = new ScenePostLoadProbe();
            bool redirected = false;
            probe.Callback = _ =>
            {
                if (redirected)
                    return;
                redirected = true;
                Pal3.Instance.Execute(new SceneLoadCommand("m03", "1"));
            };

            Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision, () => { }, out _), Is.True);
            yield return Wait(() => !saves.IsRestoring, "Redirected slot load completes");
            Assert.That(redirected, Is.True);
            Assert.That(Get<Scene.SceneManager>().GetCurrentScene().GetSceneInfo().Is("m03", "1"), Is.True);
            Assert.That(progress.MiniGameUnlockMask, Is.EqualTo(6));
            Assert.That(progress.StoryMiniGameUnlockMask, Is.EqualTo(2));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator Pal3LoadWithTitleMiniGamesSurvivesPlayerPrefsFailureAtSetAndCommitWithoutMarkingPrimaryRestoreFailed()
        {
            yield return BootAndEnter();
            using var slotScope = new SceneStorageSlotScope();
            using var preferences = new ReplayPreferences();

            var settings = Get<GameSettings>();
            var saves = Get<SaveManager>();
            var inventory = Get<InventoryManager>();
            var menu = Get<MainMenu>();
            var states = Get<GameStateManager>();
            var player = Get<PlayerActorManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");

            settings.Progress.UnlockMiniGame(TitleMiniGame.Wolf);
            settings.Progress.UnlockMiniGame(TitleMiniGame.Ski);
            Assert.That(settings.Progress.MiniGameUnlockMask, Is.EqualTo(5));
            Assert.That(saves.CanSave(), Is.True);

            int savedMoney = inventory.GetTotalMoney();
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            GameSaveSnapshot written = slots.Read(99, _ => true).Snapshot;
            Assert.That(written, Is.Not.Null);
            Assert.That(written.TitleMiniGames, Is.EqualTo(5));

            FieldInfo progressField = typeof(GameSettings).GetField(
                "<Progress>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(progressField, Is.Not.Null);
            GlobalProgress originalProgress = settings.Progress;

            try
            {
                foreach (bool failAtSet in new[] { true, false })
                {
                    var faultStore = new GlobalProgressFaultStore
                    {
                        FailOnSet = failAtSet,
                        FailOnCommit = !failAtSet,
                    };
                    progressField.SetValue(settings, new GlobalProgress(faultStore));

                    // Mutate live money so rolling back to previous state cannot pass as a successful load.
                    inventory.Execute(new InventoryAddMoneyCommand(123));
                    Assert.That(inventory.GetTotalMoney(), Is.EqualTo(savedMoney + 123));
                    Assert.That(settings.Progress.MiniGameUnlockMask, Is.Zero);

                    var card = saves.GetSlotCardData(99);
                    Assert.That(card.Readable, Is.True);
                    Assert.That(saves.TryLoadSlot(99, card.Revision, () => { }, out bool changed), Is.True);
                    Assert.That(changed, Is.False);
                    yield return Wait(() => !saves.IsRestoring,
                        failAtSet ? "load succeeds when GlobalProgress Set throws" : "load succeeds when GlobalProgress Commit throws");

                    Assert.That(inventory.GetTotalMoney(), Is.EqualTo(savedMoney),
                        "Restored save must not be rolled back after preference storage failure.");
                    Assert.That(menu.IsOpen, Is.False);
                    Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                    Assert.That(player.IsPlayerInputEnabled(), Is.True);
                    Assert.That(saves.IsAutoSaveEnabled, Is.True);

                    string failedMarker = slots.GetSlotPath(99) + ".restore-failed";
                    Assert.That(File.Exists(failedMarker), Is.False,
                        "Healthy primary slot must never be marked .restore-failed.");
                    var cardAfterLoad = saves.GetSlotCardData(99);
                    Assert.That(cardAfterLoad.Readable, Is.True);
                    Assert.That(cardAfterLoad.RecoveredBackup, Is.False);

                    Assert.That(failAtSet ? faultStore.SetFailures : faultStore.CommitFailures, Is.GreaterThan(0));
                    Assert.That(settings.Progress.MiniGameUnlockMask, Is.EqualTo(5),
                        "Merged minigame unlocks must remain available in session memory.");

                    // After storage recovers, retrying persists the dirty minigames to the backing store.
                    faultStore.FailOnSet = false;
                    faultStore.FailOnCommit = false;
                    settings.Progress.MergeMiniGames(0);
                    Assert.That(new GlobalProgress(faultStore.Inner).MiniGameUnlockMask, Is.EqualTo(5));
                }

                // Also verify loading from the title screen (previous == null) does not bounce back to title.
                var titleFaultStore = new GlobalProgressFaultStore
                {
                    FailOnSet = true,
                };
                progressField.SetValue(settings, new GlobalProgress(titleFaultStore));
                Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
                yield return null;

                var titleCard = saves.GetSlotCardData(99);
                Assert.That(titleCard.Readable, Is.True);
                Assert.That(saves.TryLoadSlot(99, titleCard.Revision, menu.HideMenu, out bool titleChanged), Is.True);
                Assert.That(titleChanged, Is.False);
                yield return Wait(() => !saves.IsRestoring, "title load succeeds when GlobalProgress Set throws");

                Assert.That(menu.IsOpen, Is.False);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(savedMoney));
                Assert.That(File.Exists(slots.GetSlotPath(99) + ".restore-failed"), Is.False);
                Assert.That(titleFaultStore.SetFailures, Is.GreaterThan(0));
                Assert.That(settings.Progress.MiniGameUnlockMask, Is.EqualTo(5));
            }
            finally
            {
                progressField.SetValue(settings, originalProgress);
            }
        }

        private sealed class GlobalProgressFaultStore : ITransactionalKeyValueStore
        {
            internal readonly InMemoryKeyValueStore Inner = new();
            internal bool FailOnSet;
            internal bool FailOnCommit;
            internal int SetFailures;
            internal int CommitFailures;

            public void Set<T>(string key, T value)
            {
                if (FailOnSet)
                {
                    SetFailures++;
                    throw new PlayerPrefsException("Simulated PlayerPrefs.SetInt failure");
                }

                Inner.Set(key, value);
            }

            public bool TryGet<T>(string key, out T value) => Inner.TryGet(key, out value);

            public void DeleteKey(string key) => Inner.DeleteKey(key);

            public void Commit()
            {
                if (FailOnCommit)
                {
                    CommitFailures++;
                    throw new PlayerPrefsException("Simulated PlayerPrefs.Save failure");
                }

                Inner.Commit();
            }
        }
    }
}
#endif
