// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using GameSystems.Minimap;
    using GameSystems.Special;
    using GameSystems.Team;
    using NUnit.Framework;
    using State;
    using global::Pal3.Battle;

    public sealed class SaveEditorDraftTests
    {
        private static SaveEditorDraft Create()
        {
            var save = new GameSaveSnapshot { City = "q01", Scene = "1" };
            save.Progress[0] = new PlayerProgressManager.ActorProgress { Level = 1 };
            save.Formation[0] = 0;
            save.Formation[1] = 1;
            save.Actors[0] = new SavedSceneActor { Active = true, X = 12, Y = 5, Z = 8, Layer = 0, Facing = 60 };
            save.Actors[5] = new SavedSceneActor { Active = true };
            return new SaveEditorDraft(save, null);
        }

        [Test]
        public void ClearingLocaleOnlyPoisonAndUndoKeepTheRoleFlagIndependent()
        {
            var draft = Create();
            var actor = draft.Actor(0);
            actor.SetFieldPoison(ActorCombatStateType.PoisonEarth);
            actor.NativeRolePoison = PlayerProgressManager.NoNativePoison;
            actor.FieldPoisonCounter = 17;
            draft.Change("Clear", () => draft.Actor(0).SetFieldPoison(null));
            Assert.That(draft.Preview(0).FieldPoison, Is.Null);
            Assert.That(draft.Preview(0).NativeRolePoison, Is.Null);
            draft.Undo();
            Assert.That(draft.Preview(0).FieldPoison, Is.EqualTo(ActorCombatStateType.PoisonEarth));
            Assert.That(draft.Preview(0).FieldPoisonCounter, Is.EqualTo(17));
            Assert.That(draft.Preview(0).RolePoison, Is.Null);
        }

        [TestCase(0)]
        [TestCase(2)]
        public void EditingTreasureQuantityKeepsTheIndependentCounter(int remaining)
        {
            var draft = Create();
            draft.SetQuantity(6119, 1);
            draft.Battle.TreasureUses[6119] = remaining;
            draft.Change("Remove", () => draft.SetQuantity(6119, 0));
            Assert.That(draft.Save.Items.ContainsKey(6119), Is.False);
            Assert.That(draft.Battle.TreasureUses[6119], Is.EqualTo(remaining));
            draft.Change("Recover", () => draft.SetQuantity(6119, 1));
            Assert.That(draft.TreasureUses(6119), Is.EqualTo(remaining));
            draft.Undo();
            Assert.That(draft.Save.Items.ContainsKey(6119), Is.False);
            Assert.That(draft.TreasureUses(6119), Is.EqualTo(remaining));
        }

        [Test]
        public void ReacquiringInTheEditorAppendsAndUndoRestoresThePriorOrder()
        {
            var draft = Create();
            draft.SetQuantity(6203, 1);
            draft.SetQuantity(6201, 1);
            draft.SetQuantity(6202, 1);
            draft.Change("Reacquire", () =>
            {
                draft.SetQuantity(6203, 0);
                draft.SetQuantity(6203, 2);
            });
            Assert.That(draft.Save.Items.Keys, Is.EqualTo(new[] { 6201, 6202, 6203 }));
            draft.Undo();
            Assert.That(draft.Save.Items.Keys, Is.EqualTo(new[] { 6203, 6201, 6202 }));
        }

        [Test]
        public void LearnForgetAndUndoPreserveOriginalSpellSlotAndUpdateBothTables()
        {
            var draft = Create();
            var spell = new SkillInfo { Type = SkillType.DamageMagic, CumulativeUseThresholds = new byte[] { 0, 5, 15, 30 } };
            draft.Actor(0).BattleSkills[301] = new BattleSkill { Id = 301, NativeMagicGroup = 3, NativeMagicSlot = 2 };
            draft.Change("Learn", () => draft.SetSkill(0, 301, spell, 16));
            Assert.That(draft.Actor(0).BattleSkills[301].Level, Is.EqualTo(3));
            draft.Change("Forget", () => draft.SetSkill(0, 301, spell, -1));
            Assert.That(draft.Actor(0).SkillUses.ContainsKey(301), Is.False);
            Assert.That(draft.Actor(0).BattleSkills[301].Mastered, Is.False);
            Assert.That(draft.Actor(0).BattleSkills[301].NativeMagicSlot, Is.EqualTo(2));
            draft.Undo();
            var restored = draft.Actor(0).BattleSkills[301];
            Assert.That(restored.Mastered, Is.True);
            Assert.That(restored.NativeMagicGroup, Is.EqualTo(3));
            Assert.That(restored.Uses, Is.EqualTo(draft.Actor(0).SkillUses[301]));
            draft.SetSkill(0, 301, spell, 0);
            Assert.That(draft.Actor(0).BattleSkills[301].Level, Is.EqualTo(1));
            var technique = new SkillInfo { Type = SkillType.Technique };
            draft.MasterSkill(0, 4101, technique);
            Assert.That(SaveEditorDraft.NeedsMastery(draft.Actor(0), 4101, technique), Is.False);
            Assert.That(draft.Actor(0).BattleSkills[4101].Level, Is.EqualTo(4));
#if PAL3
            Assert.That(draft.Actor(0).SkillUses[4101], Is.EqualTo(255));
#elif PAL3A
            Assert.That(draft.Actor(0).SkillUses[4101], Is.EqualTo(65535));
#endif
            draft.SetSkill(0, 4101, technique, 2);
            Assert.That(SaveEditorDraft.NeedsMastery(draft.Actor(0), 4101, technique), Is.True);
            Assert.That(draft.Actor(0).BattleSkills[4101].Level, Is.EqualTo(4));
            draft.SetSkill(0, 4101, new SkillInfo { Type = SkillType.Technique }, 2, 1);
            Assert.That(draft.Actor(0).BattleSkills[4101].Level, Is.EqualTo(1));
        }

        [Test]
        public void RejoiningAnotherSlotAndUndoPreserveInactivePositions()
        {
            var draft = Create();
            draft.Change("Leave", () => draft.SetPosition(1, -1));
            Assert.That(draft.Save.InactiveFormation[1], Is.EqualTo(1));
            draft.Change("Join", () => draft.SetPosition(1, 3));
            Assert.That(draft.Save.Formation[1], Is.EqualTo(3));
            Assert.That(draft.Save.InactiveFormation?.ContainsKey(1) ?? false, Is.False);
            draft.Undo();
            Assert.That(draft.Save.InactiveFormation[1], Is.EqualTo(1));
            Assert.That(draft.Save.Formation.ContainsKey(1), Is.False);
            draft.Undo();
            Assert.That(draft.Save.InactiveFormation, Is.Null);
            Assert.That(draft.Save.Formation[1], Is.EqualTo(1));
        }

        [Test]
        public void UndoAndFailedBatchRestoreFormationInventoryPetAndOptionalSections()
        {
            var draft = Create();
            draft.Change("Swap", () =>
            {
                draft.SetPosition(1, 0);
                draft.SetPetMode(0);
                draft.SetQuantity(6119, 1);
                Assert.That(draft.TreasureUses(6119), Is.EqualTo(3));
                draft.Battle.TreasureUses[6119] = 0;
                draft.Special.JusticeBookEnabled = true;
            });
            Assert.That(draft.Save.Formation[0], Is.EqualTo(1));
            Assert.That(draft.TreasureUses(6119), Is.Zero);
            Assert.That(draft.Save.Actors[5].Active, Is.False);
            Assert.Throws<InvalidOperationException>(() => draft.Change("Invalid", () =>
            {
                draft.SetQuantity(6119, 0);
                draft.SetPosition(0, -1);
            }));
            Assert.That(draft.Save.Items[6119], Is.EqualTo(1));
            draft.Undo();
            Assert.That(draft.Save.Formation[0], Is.Zero);
            Assert.That(draft.Save.Actors[5].Active, Is.True);
            Assert.That(draft.Save.PetFollowing, Is.Null);
            Assert.That(draft.Save.Battle, Is.Null);
            Assert.That(draft.Save.Special, Is.Null);
            Assert.That(draft.Save.Items, Is.Empty);
            Assert.That(draft.Changes, Is.Empty);
        }

        [TestCase(0, 1)]
        [TestCase(1, 0)]
        [TestCase(2, 0)]
        [TestCase(3, 0)]
        [TestCase(4, 0)]
        public void LoweringLevelRespectsEditedBaseAttributeMinimum(int index, int minimum)
        {
            // A positive equipment bonus must not hide a base HP of zero.
            var armor = new GameItemInfo
            {
                Type = ItemType.Cloth,
                ApplicableActors = new HashSet<PlayerActorId> { (PlayerActorId)0 },
                AttributeImpacts = new Dictionary<ActorAttributeType, AttributeImpact>
                {
                    [ActorAttributeType.Hp] = new() { Type = AttributeImpactType.Absolute, Value = 10 }
                }
            };
            using var players = new PlayerProgressManager(new Dictionary<int, CombatActorInfo>
            {
                [ActorConstants.MainActorCombatActorIdMap[(PlayerActorId)0]] = new() { Level = 1 }
            }, new Dictionary<int, GameItemInfo> { [7] = armor }, null);
            var draft = new SaveEditorDraft(Create().Save, players);
            draft.SetEquipment(0, EquipmentSlot.Clothing, 7);
            draft.SetLevel(0, 100);
            draft.Actor(0).BaseAttributeAdjustments = new int[12];
            int targetBase = players.GetBaseAttributes(0, 1)[index];
            draft.Actor(0).BaseAttributeAdjustments[index] = minimum - 1 - targetBase;
            Assert.That(draft.Maximum(0)[index], Is.GreaterThanOrEqualTo(minimum));
            Assert.Throws<InvalidOperationException>(() => draft.Change("Lower level", () => draft.SetLevel(0, 1)));
            Assert.That(draft.Preview(0).Level, Is.EqualTo(100));
            Assert.That(draft.Changes, Is.Empty);

            draft.Actor(0).BaseAttributeAdjustments[index] = minimum - targetBase;
            draft.Change("Lower level", () => draft.SetLevel(0, 1));
            Assert.That(draft.Maximum(0)[index], Is.EqualTo(minimum + (index == 0 ? 10 : 0)));
            Assert.That(draft.Preview(0).Level, Is.EqualTo(1));
            draft.Undo();
            Assert.That(draft.Preview(0).Level, Is.EqualTo(100));
        }

        [Test]
        public void StrategyTogglesCannotCreateAnAutomaticActorWithNoAttack()
        {
            var draft = Create();
            for (int initial = 0; initial < 64; initial++)
            {
                for (int bit = 0; bit < 6; bit++)
                {
                    draft.Battle.AiProfiles[0] = initial;
                    draft.ToggleStrategy(0, bit);
                    Assert.That(draft.Battle.AiProfiles[0] & 33, Is.Not.EqualTo(32));
                }
            }
            draft.Battle.AiProfiles[0] = 0;
            draft.ToggleStrategy(0, 5);
            Assert.That(draft.Battle.AiProfiles[0], Is.EqualTo(33));
            draft.ToggleStrategy(0, 0);
            Assert.That(draft.Battle.AiProfiles[0], Is.Zero);
        }

#if PAL3
        [Test]
        public void SwordHistoryKeepsTheFirstSideAndUndoRestoresIt()
        {
            var draft = Create();
            draft.SetSwordFace(1, true);
            draft.SetSwordFace(0, true);
            draft.SetSwordFace(8, true);
            draft.SetSwordFace(9, true);
            Assert.That(draft.Special.SwordCompletionHistory, Is.EqualTo(6 | (5 << 12)));
            Assert.That(draft.Special.IsValid(), Is.True);
            draft.Change("Remove face", () => draft.SetSwordFace(1, false));
            Assert.That(draft.Special.SwordCompletionHistory, Is.EqualTo(5 << 12));
            draft.Undo();
            Assert.That(draft.Special.SwordCompletionHistory, Is.EqualTo(6 | (5 << 12)));
            draft.Special.SwordCompletionHistory = 5 << 3;
            Assert.That(draft.Special.IsValid(), Is.False);
        }

        [Test]
        public void LastSwordFacePreservesTheNinthPowerTierAndUndo()
        {
            var draft = Create();
            for (int i = 0; i < 10; i++)
                draft.Change("Face", () => draft.SetSwordFace(i, true));
            Assert.That(draft.Special.PurifiedFaces, Is.EqualTo(1023));
            var sword = draft.Battle.MagicSword.Capture();
            Assert.That(sword.PurificationCount, Is.EqualTo(9));
            Assert.That(BattleMagicSwordRules.SkillPower(sword, 2224, 100, BattleSide.Enemy, out _), Is.EqualTo(550));
            draft.Undo();
            Assert.That(draft.Special.PurifiedFaces, Is.EqualTo(511));
            Assert.That(draft.Battle.MagicSword.PurificationCount, Is.EqualTo(9));
        }
#elif PAL3A
        [Test]
        public void TitleGroupsCountersAndDerivedAwardsShareOneUndoStep()
        {
            var draft = Create();
            var rules = TitleAchievementRules.Parse(string.Concat(Enumerable.Repeat("$3&", 37)));
            draft.SetTitleCounter(9, 3, rules);
            draft.SetTitle(14, true);
            Assert.That(draft.Save.Titles.MainFlags, Is.EqualTo(0x3FF00UL));
            Assert.That(draft.Save.Items[6610], Is.EqualTo(1));
            Assert.That(draft.Save.Items[6611], Is.EqualTo(1));
            draft.Change("Complete", () => draft.SetTitle(18, true));
            Assert.That(TitleAchievementRules.HasTitle(draft.Save.Titles, 33), Is.True);
            Assert.That(draft.Save.Items.ContainsKey(TitleAchievementRules.ItemForTitle(33)), Is.True);
            draft.Undo();
            Assert.That(draft.Save.Titles.MainFlags, Is.EqualTo(0x3FF00UL));
            Assert.That(draft.Save.Items.Count, Is.EqualTo(2));
            draft.SetQuantity(6610, 0);
            Assert.That(draft.Save.Titles.Counters[9], Is.Zero);
            draft.SetTitle(9, true, raw: true);
            Assert.That(TitleAchievementRules.HasTitle(draft.Save.Titles, 8), Is.False);
            Assert.That(draft.Save.Items.ContainsKey(6610), Is.False);
        }

        [Test]
        public void CollectionAwardIncludesBonusOnlyOnFirstGrantAndRawEditsAreIndependent()
        {
            var draft = Create();
            draft.SetQuantity(6621, 1);
            Assert.That(draft.Save.Items[8159], Is.EqualTo(1));
            Assert.That(draft.Save.Titles.LatestTitleIndex, Is.EqualTo(44));
            draft.SetQuantity(8159, 0);
            draft.SetQuantity(6621, 2);
            draft.SetTitle(9, true, raw: true);
            Assert.That(draft.Save.Titles.LatestTitleIndex, Is.EqualTo(44));
            Assert.That(draft.Save.Items.ContainsKey(8159), Is.False);
            draft.SetTitle(44, false);
            draft.SetQuantity(8159, 5);
            draft.SetTitle(44, true);
            Assert.That(draft.Save.Items[8159], Is.EqualTo(5));
        }

        [Test]
        public void RegisteringAnotherComboKeepsAnImportedAwardAndPaddingBits()
        {
            var draft = Create();
            draft.SetTitle(29, true);
            draft.Save.Titles.CombinedAttackFlags = 0xC00000FF;
            draft.SetCombinedAttack(8, true);
            Assert.That(draft.Save.Titles.CombinedAttackFlags, Is.EqualTo(0xC00001FF));
            Assert.That(TitleAchievementRules.HasTitle(draft.Save.Titles, 29), Is.True);
            Assert.That(draft.Save.Items[6630], Is.EqualTo(1));
            draft.SetCombinedAttack(8, false);
            Assert.That(draft.Save.Titles.CombinedAttackFlags, Is.EqualTo(0xC00000FF));
            Assert.That(draft.Save.Items.ContainsKey(6630), Is.False);
        }

        [Test]
        public void TenthComboGrantsAwardAndCanBeEarnedAgain()
        {
            var draft = Create();
            for (int i = 0; i < 10; i++)
                draft.Change("Combo", () => draft.SetCombinedAttack(i, true));
            Assert.That(TitleAchievementRules.HasTitle(draft.Save.Titles, 29), Is.True);
            Assert.That(draft.Save.Items[6630], Is.EqualTo(1));
            draft.Undo();
            Assert.That(draft.Save.Items.ContainsKey(6630), Is.False);
            Assert.That(TitleAchievementRules.RecordCombinedAttack(draft.Save.Titles, 9), Is.EqualTo(6630));
            draft.SetTitle(29, false);
            Assert.That(TitleAchievementRules.RecordCombinedAttack(draft.Save.Titles, 9), Is.EqualTo(6630));
        }

        [Test]
        public void GhostHuntUsesTheSameCompletionFallbackAsLoading()
        {
            var fallback = GameSystems.MiniGames.GhostHuntingMiniGame.ResolveProgress(null, true);
            Assert.That(fallback.LastWonLevel, Is.EqualTo(4));
            Assert.That(fallback.PrizeClaimed, Is.True);
            var saved = new GameSystems.MiniGames.GhostHuntProgress { LastWonLevel = 1, PrizeClaimed = false };
            var resolved = GameSystems.MiniGames.GhostHuntingMiniGame.ResolveProgress(saved, true);
            Assert.That(resolved.LastWonLevel, Is.EqualTo(1));
            Assert.That(resolved.PrizeClaimed, Is.True);
            Assert.That(saved.PrizeClaimed, Is.False);
        }
#endif

        [Test]
        public void MinimapChangesKeepOtherScenesAndUndoRestoresIndividualPixels()
        {
            var draft = Create();
            var map = new MinimapExplorationState { CurrentScene = "q01/1" };
            map.VisitedScenes.Add("q01/2");
            map.GetLayer(0, 8, 8, false).Reveal(2, 3, 0);
            draft.Save.Minimap = map;
            draft.Change("Reveal", () => draft.SetCurrentMapRevealed(true));
            Assert.That(draft.Save.Minimap.VisitedScenes, Does.Contain("q01/2"));
            Assert.That(draft.Save.Minimap.GetLayer(0, 8, 8, draft.Save.Minimap.VisitedScenes.Contains("q01/1")).IsRevealed(6, 7), Is.True);
            draft.Change("Reset", () => draft.SetCurrentMapRevealed(false));
            Assert.That(draft.Save.Minimap.Layers, Is.Empty);
            Assert.That(draft.Save.Minimap.VisitedScenes, Is.EquivalentTo(new[] { "q01/2" }));
            draft.Undo();
            Assert.That(draft.Save.Minimap.VisitedScenes, Does.Contain("q01/1"));
            draft.Undo();
            var restored = draft.Save.Minimap.Layers.Single();
            Assert.That(restored.IsRevealed(2, 3), Is.True);
            Assert.That(restored.IsRevealed(6, 7), Is.False);
        }

        [Test]
        public void HistoryIsBoundedAndRetainsEarlierEdits()
        {
            var draft = Create();
            foreach (int n in Enumerable.Range(1, 22))
                draft.Change(n.ToString(), () => draft.Save.Money = n);
            while (draft.CanUndo)
                draft.Undo();
            Assert.That(draft.Save.Money, Is.EqualTo(2));
            Assert.That(draft.Changes.Count, Is.EqualTo(2));
        }
    }
}
