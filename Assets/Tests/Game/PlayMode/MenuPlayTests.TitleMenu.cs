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
    using System.Linq;
    using Core.Contract.Enums;
    using Data;
    using GameSystems.Favor;
    using GameSystems.Inventory;
    using GameSystems.Special;
    using GameSystems.Team;
    using NUnit.Framework;
    using Scene;
    using Script;
    using State;
    using UI;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using global::Pal3.Battle;
    using global::Pal3.ResourceBrowser;

    public sealed partial class MenuPlayTests : PlayTestBase
    {
        private static void AssertLatestTitle(int item)
        {
            var page = Field(Get<MainMenu>(), "_party");
            var status = ((UI.Party.PartyMenu)Field(page, "_menu")).FieldStatus;
            Assert.That(status, Does.Contain(Get<Data.GameResourceProvider>().GetGameItemInfos()[item].Name));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleMenuEvaluatesOnlyWhenStatusActivatesAndRetainsItsLatestTitleAcrossSaveRestore()
        {
            yield return BootAndEnter();
            using var scope = new TitleSaveSlotScope();
            var menu = Get<MainMenu>();
            var titles = Get<TitleAchievementManager>();
            var inventory = Get<InventoryManager>();
            titles.Restore(null);
            menu.ShowMenu();
            Assert.That(TitleAchievementRules.HasTitle(titles.Capture(), 40), Is.False);
            inventory.RestoreInventory(9999999, inventory.GetAllItems().ToDictionary(item => item.Key, item => item.Value));
            menu.ShowPartyStatus(1);
            Assert.That(TitleAchievementRules.HasTitle(titles.Capture(), 40), Is.False, "Changing focused actor is not ACTIVE(true).");
            var focusedContent = Field(menu, "_party");
            Pal3.Instance.Execute(new Core.Command.SceCommands.GameSwitchRenderingStateCommand(4));
            Assert.That(Field(menu, "_party"), Is.SameAs(focusedContent), "The hotkey-opened party frame is already active too.");
            Assert.That(TitleAchievementRules.HasTitle(titles.Capture(), 40), Is.False);
            yield return null;
            menu.ShowInventory();
            Assert.That(TitleAchievementRules.HasTitle(titles.Capture(), 40), Is.False);
            menu.ShowPartyStatus();
            Assert.That(TitleAchievementRules.HasTitle(titles.Capture(), 40), Is.True);
            Assert.That(inventory.GetQuantity(6613), Is.EqualTo(1));
            AssertLatestTitle(6613);
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
            Assert.That(inventory.TryTake(6613, 1), Is.True);
            menu.HideMenu();
            menu.ShowMenu();
            AssertLatestTitle(6613);
            Assert.That(inventory.GetQuantity(6613), Is.Zero, "Opening the menu never regrants an earned title.");
            menu.HideMenu();
            var saves = Get<SaveManager>();
            var card = saves.GetSlotCardData(99);
            Assert.That(saves.TryLoadSlot(99, card.Revision, () => { }, out _), Is.True);
            yield return Wait(() => !saves.IsRestoring, "latest title restore");
            menu.ShowMenu();
            Assert.That(titles.Capture().LatestTitleIndex, Is.EqualTo(40));
            AssertLatestTitle(6613);
            Assert.That(inventory.GetQuantity(6613), Is.EqualTo(1));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleMenuScriptPartyFrameAlsoEvaluatesItsActualStatusActivation()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var titles = Get<TitleAchievementManager>();
            var inventory = Get<InventoryManager>();
            titles.Restore(null);
            inventory.RestoreInventory(9999999, new Dictionary<int, int>());
            Pal3.Instance.Execute(new Core.Command.SceCommands.GameSwitchRenderingStateCommand(4));
            Assert.That(menu.IsServiceMenuOpen, Is.True);
            Assert.That(menu.HasToolbarSession, Is.True);
            Assert.That(TitleAchievementRules.HasTitle(titles.Capture(), 40), Is.True);
            Assert.That(inventory.GetQuantity(6613), Is.EqualTo(1));
            AssertLatestTitle(6613);
            Get<FavorManager>().RestoreFavor(new Dictionary<int, int> { [1] = 71, [2] = 71 });
            object content = Field(menu, "_party");
            Pal3.Instance.Execute(new Core.Command.SceCommands.GameSwitchRenderingStateCommand(4));
            Assert.That(Field(menu, "_party"), Is.SameAs(content));
            Assert.That(TitleAchievementRules.HasTitle(titles.Capture(), 41), Is.False, "Native repeated frame4 does not reactivate Status.");
            menu.ShowInventory();
            content = Field(menu, "_party");
            Pal3.Instance.Execute(new Core.Command.SceCommands.GameSwitchRenderingStateCommand(4));
            Assert.That(Field(menu, "_party"), Is.SameAs(content));
            Assert.That(content, Is.TypeOf<UI.Party.InventoryScreen>());
            menu.HideMenu();
            Pal3.Instance.Execute(new Core.Command.SceCommands.GameSwitchRenderingStateCommand(4));
            Assert.That(TitleAchievementRules.HasTitle(titles.Capture(), 41), Is.True);
            Assert.That(inventory.GetQuantity(6614), Is.EqualTo(1));
            menu.HideMenu();
            yield return null;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleMenuCollectsRealBaseBonusesAllFiveLoadoutsRecipesAndNativeSpellTiersThenActivatesTheStatue()
        {
            yield return BootAndEnter();
            var resources = Get<GameResourceProvider>();
            var inventory = Get<InventoryManager>();
            var actors = Get<PlayerProgressManager>();
            var favor = Get<FavorManager>();
            var crafting = Get<CraftingManager>();
            for (int actor = 0; actor < 5; actor++)
                actors.GetLevel(actor);
            var progress = actors.CaptureProgress();
            foreach (var pair in progress)
            {
                pair.Value.Level = 99;
                pair.Value.BaseAttributeAdjustments = new int[12];
                int[] basic = actors.GetBaseAttributes(pair.Key, 99);
                for (int vital = 0; vital < 3; vital++)
                {
                    pair.Value.BaseAttributeAdjustments[vital] = 999 - basic[vital];
                    pair.Value.AttributeOverrides[vital] = 1;
                }
            }
            var allSkills = resources.GetSkillInfos();
            int[] required = allSkills.Where(pair => (int)pair.Value.Type != 0 &&
                pair.Value.ElementAttributes.Count == 1 && !pair.Value.ElementAttributes.Contains(ObjectElementType.Water) &&
                pair.Value.ApplicableActors.Contains((PlayerActorId)0)).Select(pair => pair.Key).ToArray();
            Assert.That(required.Length, Is.EqualTo(20), "Validate against the installed GDB.");
            foreach (int id in required)
            {
                progress[0].SkillUses[id] = 0;
                progress[0].BattleSkills[id] = new BattleSkill { Id = id, Level = 4, Mastered = true };
            }
            actors.RestoreProgress(progress);
            favor.RestoreFavor(new Dictionary<int, int> { [1] = 71, [2] = 71, [3] = 40, [4] = 40 });
            var special = new SpecialGameplayState
            {
                KnownBlueprints = Enumerable.Range(6301, 40).ToHashSet(),
                CraftedBlueprints = Enumerable.Range(6301, 39).ToHashSet(),
            };
            var items = resources.GetGameItemInfos();
            var bag = items.Where(pair => (int)pair.Value.Type is not (4 or 5 or 6 or 12 or 13))
                .ToDictionary(pair => pair.Key, _ => 1);
            for (int actor = 0; actor < 5; actor++)
            {
                for (int slot = 0; slot < 6; slot++)
                    bag.Remove(actors.GetEquipment(actor, (EquipmentSlot)slot));
            }
            inventory.RestoreInventory(9999999, bag);
            var before = inventory.GetAllItems().ToArray();
            var collector = new TitleAchievementCollector(items, allSkills);
            var facts = collector.Capture(inventory, actors, favor, special.CraftedBlueprints, 360000);
            Assert.That(facts.BaseVitals.SelectMany(values => values), Is.All.EqualTo(999));
            Assert.That(facts.NativeFavor, Is.EqualTo(new[] { 91, 91, 60, 60 }));
            Assert.That(facts.CollectedItemKinds, Is.EqualTo(facts.CollectibleItemKinds));
            Assert.That(inventory.GetAllItems(), Is.EqualTo(before), "Temporarily borrowed equipment must not mutate the real bag.");
            Assert.That(facts.AllCrafted, Is.False);
            Assert.That(facts.MasteredSpells, Is.EqualTo(20));
            progress[0].BattleSkills[306].Level = 3;
            actors.RestoreProgress(progress);
            Assert.That(collector.Capture(inventory, actors, favor, special.CraftedBlueprints, 0).MasteredSpells, Is.Zero,
                "The first fire spell's displayed tier3 is native tier2 and stops the prefix.");
            progress[0].BattleSkills[306].Level = 4;
            actors.RestoreProgress(progress);
            special.CraftedBlueprints.Add(6340);
            crafting.Restore(special);
            var titles = Get<TitleAchievementManager>();
            titles.Restore(new TitleAchievementProgress { MainFlags = ((1UL << 28) - 2) | (1UL << 29) | (1UL << 43) });
            var time = (PlayTimeTracker)Field(Get<SaveManager>(), "_playTime");
            time.Restore(360000);
            Get<MainMenu>().ShowMenu();
            Assert.That(titles.IsGoldenStatueActive, Is.True);
            Assert.That(titles.Capture().LatestTitleIndex, Is.EqualTo(37));
            Assert.That(inventory.GetQuantity(6638), Is.EqualTo(1));
            AssertLatestTitle(6638);
            Get<MainMenu>().HideMenu();
            var scene = Get<SceneManager>().LoadScene("q01", "q01");
            Call(Get<ScriptManager>(), "ClearScripts");
            Assert.That(scene.GetSceneObject(163).IsActivated, Is.True);
            yield return null;
        }
    }
}
#endif
