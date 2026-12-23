// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Actor;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using Data;
    using Dev;
    using GamePlay;
    using GameSystems.Battle;
    using GameSystems.Inventory;
    using GameSystems.Minimap;
    using GameSystems.Special;
    using GameSystems.Team;
    using NUnit.Framework;
    using Scene;
    using Script;
    using State;
    using TMPro;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
#if PAL3A
    using BattleEditor;
    using global::Pal3.Battle;
#endif

    public sealed partial class NativeMenuPlayTests
    {
#if PAL3A
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FeedbackShushanGardenCountsGiftedSeedsAcrossSceneChanges()
        {
            yield return BootAndEnter();
            var crafting = Get<GameSystems.Special.CraftingManager>();
            var previous = crafting.Capture();
            try
            {
                var state = new GameSystems.Special.SpecialGameplayState();
                state.KnownBlueprints.UnionWith(new[] { 6301, 6311, 6320, 6321 });
                state.CraftedBlueprints.Add(6320);
                crafting.Restore(state);
                foreach (string room in new[] { "q", "qty", "qy", "qt", "qs", "ql", "qh" })
                {
                    var scene = ObjectMovementLoad("q02", room);
                    for (int id = 60; id <= 69; id++)
                        Assert.That(scene.GetSceneObject(id).IsActivated, Is.EqualTo(id is 60 or 61), $"{room}/{id}");
                }
                crafting.Restore(null);
                var empty = ObjectMovementLoad("q02", "q");
                empty.RestoreObjectState(60);
                Assert.That(empty.GetSceneObject(60).IsActivated, Is.False);
            }
            finally
            {
                crafting.Restore(previous);
            }
            AssertQaAudioMuted();
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator RecipeSelectionKeepsThePressedRowInPlace()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
#if PAL3
            var recipe = CraftingRules.ReadRecipes(Get<GameResourceProvider>().GetGameItemInfos()).OrderBy(r => r.Id).ToArray()[^5];
            var inventory = Get<InventoryManager>();
            inventory.RestoreInventory(0, recipe.Materials.ToDictionary(m => m.Key, m => m.Value * 2));
            Pal3.Instance.Execute(new UIShowSmeltingMenuCommand(0));
            yield return null;
            ButtonFor("冶炼").onClick.Invoke();
#elif PAL3A
            UnlockCrafting();
            var crafting = Get<CraftingManager>();
            var recipe = crafting.GetRecipesForEntry(false)[^5];
            Get<TeamManager>().AddActor((PlayerActorId)recipe.Actor);
            Get<InventoryManager>().TryAdd(recipe.Blueprint, 1);
            Assert.That(menu.TryOpenServiceMenu(() => crafting.ShowCrafting(0, () => menu.CloseServiceMenu()), false), Is.True);
#endif
            yield return null;
            ScrollRect List() => View().Scrolls.Single(s => s.name == "Craft list");
            Button Recipe() => List().content.GetComponentsInChildren<Button>()[^5];
            // Leave the top ten pixels of the third recipe outside the viewport.
            List().content.anchoredPosition = Vector2.up * 84f;
            yield return null;
            yield return Activate(List().content.GetComponentsInChildren<Button>()[2], "touch");
            Assert.That(List().content.anchoredPosition.y, Is.EqualTo(84f).Within(.5f));
            List().verticalNormalizedPosition = 0f;
            yield return null;
            // Changing maker in PAL3A can resize the list to fit a different dialogue box.
            yield return Activate(Recipe(), "touch");
            Assert.That(List().verticalNormalizedPosition, Is.LessThan(.01f));
            float y = Recipe().transform.position.y;
            yield return Activate(Recipe(), "mouse");
            Assert.That(Recipe().transform.position.y, Is.EqualTo(y).Within(1f));
#if PAL3
            yield return Activate(ButtonFor("开始冶炼"), "touch");
            Assert.That(inventory.GetQuantity(recipe.Product), Is.EqualTo(1));
            Assert.That(Recipe().transform.position.y, Is.EqualTo(y).Within(1f));
#elif PAL3A
            var blueprint = Get<GameResourceProvider>().GetGameItemInfos()[recipe.Blueprint];
            yield return Activate(ButtonFor("赠予" + blueprint.Name), "touch");
            yield return Activate(ButtonFor("不行"), "touch");
            Assert.That(Recipe().transform.position.y, Is.EqualTo(y).Within(1f));
#endif
            // Browsing other recipes should not be undone by the action panel.
            List().verticalNormalizedPosition = 1f;
            yield return null;
#if PAL3
            yield return Activate(ButtonFor("开始冶炼"), "touch");
            Assert.That(inventory.GetQuantity(recipe.Product), Is.EqualTo(2));
#elif PAL3A
            yield return Activate(ButtonFor("赠予" + blueprint.Name), "touch");
            yield return Activate(ButtonFor("不行"), "touch");
#endif
            Assert.That(List().content.anchoredPosition.y, Is.EqualTo(0f).Within(.5f));
            menu.CloseServiceMenu();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SecondWaveMinimapRestorePreservesUnvisitedMazeBitsetAndAvoidsActorInitOrEntryReveal()
        {
            yield return BootAndEnter();
            var saves = Get<SaveManager>();
            var map = Get<MinimapManager>();
            var scenes = Get<SceneManager>();
            var scripts = Get<ScriptManager>();
            var gameState = Get<GameStateManager>();
            bool previousAutoSave = saves.IsAutoSaveEnabled;
            GameSaveSnapshot original = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            try
            {
                map.Execute(new ResetGameStateCommand());
                GameScene scene = scenes.LoadScene("m03", "1");
                Call(scripts, "ClearScripts");
                gameState.TryGoToState(GameState.Gameplay);
                Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
                Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));

                var tilemap = scene.GetTilemap();
                var layer = tilemap.GetLayer(0);
                Assert.That(scene.GetSceneInfo().SceneType, Is.EqualTo(SceneType.Maze));

                Vector2Int initTile = tilemap.GetTilePosition(NpcInfoFactory.ActorInitPosition, 0);
                Assert.That(initTile.x, Is.InRange(0, layer.Width - 1));
                Assert.That(initTile.y, Is.InRange(0, layer.Height - 1));

                bool IsFar(Vector2Int a, Vector2Int b) =>
                    Mathf.Abs(a.x - b.x) > 48 || Mathf.Abs(a.y - b.y) > 48;

                Vector2Int FindWalkableTile(params Vector2Int[] avoid)
                {
                    for (int index = 0; index < layer.Tiles.Length; index++)
                    {
                        if (!layer.Tiles[index].IsWalkable())
                            continue;
                        var candidate = new Vector2Int(index % layer.Width, index / layer.Width);
                        if (avoid.All(other => IsFar(candidate, other)))
                            return candidate;
                    }

                    Assert.Fail("Unable to locate distinct walkable maze tile in m03/1.");
                    return default;
                }

                Vector2Int savedTile = FindWalkableTile(initTile);
                Vector2Int preExploredTile = FindWalkableTile(initTile, savedTile);
                Vector2Int actorZeroTile = FindWalkableTile(initTile, savedTile, preExploredTile);
                Vector2Int unexploredTile = FindWalkableTile(initTile, savedTile, preExploredTile, actorZeroTile);

                Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, actorZeroTile.x, actorZeroTile.y));
                Pal3.Instance.Execute(new ActorActivateCommand(1, 1));
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(1, 0));
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(1, savedTile.x, savedTile.y));
                Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(1));

                GameSaveSnapshot snapshot = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
                Assert.That(snapshot.Player, Is.EqualTo(1));

                var exactMinimap = new MinimapExplorationState
                {
                    CurrentScene = MinimapExplorationState.SceneKey("m03", "1"),
                };
                MinimapLayerExploration exactLayer0 = exactMinimap.GetLayer(0, layer.Width, layer.Height, revealAll: false);
                exactLayer0.Reveal(preExploredTile.x, preExploredTile.y, radius: 0);
                snapshot.Minimap = exactMinimap;
                Assert.That((bool)Call(saves, "ValidateSnapshot", snapshot), Is.True);

                bool restored = false;
                Call(saves, "RestoreWithRecovery", snapshot, (Action)(() => { }),
                    (Action)(() => restored = true), (Func<GameSaveSnapshot>)null, false);
                yield return Wait(() => !saves.IsRestoring, "Unvisited maze RestoreWithRecovery completes.");

                Assert.That(restored, Is.True);
                Assert.That(Get<PlayerActorManager>().GetPlayerActorId(), Is.EqualTo(1));

                MinimapExplorationState after = map.Capture();
                Assert.That(after.VisitedScenes.Contains(MinimapExplorationState.SceneKey("m03", "1")), Is.False);
                Assert.That(after.Layers[0].IsRevealed(preExploredTile.x, preExploredTile.y), Is.True,
                    "Exact pre-explored cell from the saved bitset must be preserved.");
                Assert.That(after.Layers[0].IsRevealed(savedTile.x, savedTile.y), Is.True,
                    "Legitimate final saved leader location must be revealed.");
                Assert.That(after.Layers[0].IsRevealed(initTile.x, initTile.y), Is.False,
                    "Transient ActorInitPosition must never be permanently explored during restore.");
                Assert.That(after.Layers[0].IsRevealed(actorZeroTile.x, actorZeroTile.y), Is.False,
                    "Non-leader actor 0 position must not be revealed when saved leader is actor 1.");
                Assert.That(after.Layers[0].IsRevealed(unexploredTile.x, unexploredTile.y), Is.False,
                    "Unexplored distant cells must remain shrouded.");

                // Verify normal exploration remains active after restore.
                map.Execute(new PlayerActorTilePositionUpdatedNotification(unexploredTile.x, unexploredTile.y, 0, false));
                Assert.That(map.Capture().Layers[0].IsRevealed(unexploredTile.x, unexploredTile.y), Is.True,
                    "Normal walking exploration must remain enabled after restore.");

                exactMinimap.VisitedScenes.Add(exactMinimap.CurrentScene);
                map.Restore(exactMinimap);
#if PAL3A
                var baseTexture = (Texture2D)((Engine.Core.Abstraction.ITexture2D[])Field(map, "_miniMapTextures"))[0].NativeObject;
                Assert.That(baseTexture.GetPixel(0, 0).a, Is.Zero,
                    "The unexplored map border must remain hidden even if the room was visited.");
#endif
                map.Execute(new PlayerActorTilePositionUpdatedNotification(unexploredTile.x, unexploredTile.y, 0, false));
                var revisited = map.Capture().Layers[0];
                Assert.That(revisited.IsRevealed(preExploredTile.x, preExploredTile.y), Is.True);
                Assert.That(revisited.IsRevealed(actorZeroTile.x, actorZeroTile.y), Is.False);
#if PAL3
                Assert.That(revisited.Bits, Is.EqualTo(exactLayer0.Bits));
#elif PAL3A
                Assert.That(revisited.IsRevealed(unexploredTile.x, unexploredTile.y), Is.True);
#endif
            }
            finally
            {
                if (saves.IsRestoring)
                    saves.Execute(new ResetGameStateCommand());
                Call(scripts, "ClearScripts");
                Call(saves, "RestoreProgressState", original);
                saves.IsAutoSaveEnabled = previousAutoSave;
            }
        }

#if PAL3A
        private sealed class SecondWaveBattleCatalog : IBattleCatalog
        {
            public AttackTiming Attack(string source, string target) => new(0, 10, new[] { 5 });

            public int GuardEntry(string actor) => 2;

            public int Hurt(string actor) => 2;

            public int SpImpact(string actor) => 8;

            public int Priority(string actor) => 0;

            public int DamageDivisor(string actor) => 1;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SecondWavePal3AFailedLoadRecoveryPreservesGoldenStatueAndExactNativePoseProof()
        {
            yield return BootAndEnter();
            var saves = Get<SaveManager>();
            var scenes = Get<SceneManager>();
            var scripts = Get<ScriptManager>();
            var titles = Get<TitleAchievementManager>();
            NativePlayerEntryPose[] originalPoses = NativeMainActorPoseState.Process.CaptureForIsolation();
            TitleAchievementProgress originalTitles = titles.Capture();
            GameSaveSnapshot original = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            bool previousAutoSave = saves.IsAutoSaveEnabled;
            try
            {
                SceneStorageLoad("q01", "q01");

                var activeTitles = new TitleAchievementProgress { GoldenStatue = 0x10 };
                activeTitles.Counters[1] = 7;
                titles.Restore(activeTitles);

                var expectedPose0 = new NativePlayerEntryPose(null, 450f, false);
                var expectedPose1 = new NativePlayerEntryPose(12.5f, null, false);
                var expectedPose2 = new NativePlayerEntryPose(3.25f, -135f, true);
                NativeMainActorPoseState.Process.ApplyNativeFramePose(0, expectedPose0);
                NativeMainActorPoseState.Process.ApplyNativeFramePose(1, expectedPose1);
                NativeMainActorPoseState.Process.ApplyNativeFramePose(2, expectedPose2);

                Assert.That((bool)Call(saves, "CanCaptureSnapshot"), Is.True);
                GameSaveSnapshot primary = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
                Assert.That((bool)Call(saves, "ValidateSnapshot", primary), Is.True,
                    "In-game pre-load checkpoint in q01/q01 must be valid so failed-load recovery rolls back to it.");
                primary.Titles = new TitleAchievementProgress { GoldenStatue = 0x00 };
                primary.Titles.Counters[1] = 99;
                primary.City = "missing_qa_primary";

                GameSaveSnapshot backup = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
                backup.Titles = new TitleAchievementProgress { GoldenStatue = 0x00 };
                backup.Titles.Counters[1] = 88;
                backup.City = "missing_qa_backup";

                int backupInvocations = 0;
                GameSaveSnapshot ReadFailingBackup()
                {
                    backupInvocations++;
                    Assert.That(titles.Capture().GoldenStatue, Is.EqualTo(0x10),
                        "Failed primary must roll back GoldenStatue before backup runs.");
                    AssertExactPose(0, expectedPose0);
                    AssertExactPose(1, expectedPose1);
                    AssertExactPose(2, expectedPose2);
                    // Also mutate process pose right before returning the failing backup.
                    NativeMainActorPoseState.Process.SetLogicalY(0, 99f);
                    NativeMainActorPoseState.Process.SetNativeYaw(0, 15f, compatible: true);
                    return backup;
                }

                Call(saves, "RestoreWithRecovery", primary, (Action)(() => { }),
                    (Action)(() => Assert.Fail("Failed primary must not invoke onRestored.")),
                    (Func<GameSaveSnapshot>)ReadFailingBackup, false);
                yield return Wait(() => !saves.IsRestoring, "In-game rollback to previous finishes.");

                Assert.That(backupInvocations, Is.EqualTo(1));
                Assert.That(scenes.GetCurrentScene(), Is.Not.Null);
                Assert.That(scenes.GetCurrentScene().GetSceneInfo().Is("q01", "q01"), Is.True);
                Assert.That(scenes.GetCurrentScene().GetSceneObject(163).IsActivated, Is.True);
                Assert.That(titles.IsGoldenStatueActive, Is.True);
                Assert.That(titles.Capture().GoldenStatue, Is.EqualTo(0x10));
                Assert.That(titles.Capture().Counters[1], Is.EqualTo(7));
                AssertExactPose(0, expectedPose0);
                AssertExactPose(1, expectedPose1);
                AssertExactPose(2, expectedPose2);

                // Title-screen load failure (previous == null) must also roll back GoldenStatue and poses.
                Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
                Assert.That((bool)Call(saves, "CanCaptureSnapshot"), Is.False);
                titles.Restore(new TitleAchievementProgress { GoldenStatue = 0x00 });
                NativeMainActorPoseState.Process.ApplyNativeFramePose(0, expectedPose0);
                NativeMainActorPoseState.Process.ApplyNativeFramePose(1, expectedPose1);

                primary.Titles = new TitleAchievementProgress { GoldenStatue = 0x10 };
                Call(saves, "RestoreWithRecovery", primary, (Action)(() => { }),
                    (Action)(() => Assert.Fail("Title failure must not invoke onRestored.")),
                    (Func<GameSaveSnapshot>)null, false);
                yield return Wait(() => !saves.IsRestoring && Get<MainMenu>().IsInInitView,
                    "Title-screen load failure returns to title.");

                Assert.That(titles.IsGoldenStatueActive, Is.False);
                Assert.That(titles.Capture().GoldenStatue, Is.Zero);
                AssertExactPose(0, expectedPose0);
                AssertExactPose(1, expectedPose1);

                // Non-inherited new game after failed load must not see leaked GoldenStatue in q01/q01.
                Pal3.Instance.Execute(new ResetGameStateCommand());
                Assert.That(titles.IsGoldenStatueActive, Is.False);
                GameScene newGameQ01 = scenes.LoadScene("q01", "q01");
                Call(scripts, "ClearScripts");
                Assert.That(newGameQ01.GetSceneObject(163).IsActivated, Is.False);
            }
            finally
            {
                if (saves.IsRestoring)
                    saves.Execute(new ResetGameStateCommand());
                Call(scripts, "ClearScripts");
                Call(saves, "RestoreProgressState", original);
                titles.Restore(originalTitles);
                NativeMainActorPoseState.Process.RestoreForIsolation(originalPoses);
                saves.IsAutoSaveEnabled = previousAutoSave;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SecondWavePal3ARareChestBattleBeforeDeadlineFlushesStatsSkillsAndBlocksStaleHeal()
        {
            yield return BootAndEnter();
            var resources = Get<GameResourceProvider>();
            var progress = Get<PlayerProgressManager>();
            var battle = Get<BattleManager>().Progress;
            var team = Get<TeamManager>();
            Dictionary<int, PlayerProgressManager.ActorProgress> originalProgress = progress.CaptureProgress();
            Dictionary<int, int> originalFormation = team.GetActorsInTeam()
                .ToDictionary(actor => (int)actor, actor => (int)team.GetFormationPosition(actor));
            try
            {
                KeyValuePair<int, SkillInfo> unlocked = resources.GetSkillInfos()
                    .Where(pair => pair.Key > 0 &&
                        pair.Value.Type == SkillType.Technique &&
                        pair.Value.LearningActorLevel > 1 &&
                        pair.Value.ApplicableActors?.Contains((PlayerActorId)0) == true)
                    .OrderBy(pair => pair.Value.LearningActorLevel)
                    .First();
                int targetLevel = unlocked.Value.LearningActorLevel;
                int unlockedSkillId = unlocked.Key;

                team.RestoreFormation(new Dictionary<int, int> { [0] = 0, [1] = 1 });
                Pal3.Instance.Execute(new PlayerSetProgressCommand(0, targetLevel - 1, progress.GetEquipment(0, EquipmentSlot.Weapon)));
                var beforeMap = progress.CaptureProgress();
                int targetExperience = (int)Call(progress, "MinimumExperience", targetLevel);
                beforeMap[0].Experience = Math.Max(0, targetExperience - 1);
                progress.RestoreProgress(beforeMap);

                int[] oldMax = progress.GetMaximumAttributes(0);
                Pal3.Instance.Execute(new ActorSetAttributeValueCommand(0, (int)ActorAttributeType.Hp, 10));
                Pal3.Instance.Execute(new ActorSetAttributeValueCommand(0, (int)ActorAttributeType.Sp, 5));
                Pal3.Instance.Execute(new ActorSetAttributeValueCommand(0, (int)ActorAttributeType.Mp, 8));

                var award = progress.AwardRareChestExperience(0);
                Assert.That(award.Level, Is.GreaterThanOrEqualTo(targetLevel));
                Assert.That(award.PendingLevel, Is.Not.Null);
                Assert.That(progress.GetMaximumAttributes(0), Is.EqualTo(oldMax));
                Assert.That(progress.GetCurrentAttributes(0)[0], Is.EqualTo(10));
                Assert.That(progress.GetSkills(0).Select(skill => skill.Id), Has.No.Member(unlockedSkillId));

                using BattleData battleData = new(resources.DataRoot, resources.Codepage);
                uint validEnemyId = resources.GetCombatActorInfos().Values
                    .Where(info => info.SpecialActionId == 0 &&
                        battleData.CombatRosterDenial((int)info.Id, BattleSide.Enemy) == null &&
                        BattleAnimationCatalog.IsBasicEnemy(battleData, (int)info.Id) &&
                        string.IsNullOrEmpty(BattlePhysicalAttackModes.UnsupportedReason(
                            BattleData.Variant, checked((int)info.NormalAttackModeId))))
                    .Select(info => info.Id)
                    .First(id =>
                    {
                        BattleParticipant candidate = battleData.CreateParticipant((int)id, BattleSide.Enemy, BattleSlot.Water);
                        try
                        {
                            return battleData.TryActionPath(candidate, battleData.IdleAction(candidate), out _);
                        }
                        catch (Exception)
                        {
                            return false;
                        }
                    });
                var context = new BattleContext
                {
                    PlayerActorId = 0,
                    BattleSceneName = battleData.Scenes[0],
                    EnemyIds = new[] { validEnemyId, 0u, 0u, 0u, 0u, 0u },
                };

                BattleScenario scenario = battle.CreateScenario(battleData, context, toon: false);
                BattleParticipant ally = scenario.Participants.Single(participant => participant.InstanceId == "party:0");

                Assert.That(ally.Level, Is.EqualTo(award.Level));
                Assert.That(ally.Attributes[0], Is.EqualTo(progress.GetMaximumAttributes(0)[0]));
                Assert.That(ally.Vitals[0], Is.EqualTo(ally.Attributes[0]),
                    "Entering battle before 3.6s must flush the rare-chest refill atomically.");
                Assert.That(ally.Skills.Any(skill => skill.Id == unlockedSkillId), Is.True,
                    "Entering battle before 3.6s must include newly unlocked level-up techniques.");

                // Simulate ally 0 knocked out during battle while ally 1 finishes the fight.
                ally.Vitals = new[] { 0, 0, 0 };
                foreach (BattleParticipant enemy in scenario.Participants.Where(participant => participant.Side == BattleSide.Enemy))
                {
                    enemy.AttributeSource = BattleAttributeSource.ExplicitEffective;
                    enemy.Vitals = new[] { 0, 0, 0 };
                }

                BattleSetup setup = battleData.Capture(scenario, forBattle: true);
                BattleDefinitions definitions = BattleDefinitionCompiler.Build(battleData, setup);
                var session = new BattleSession(setup, new SecondWaveBattleCatalog(), definitions: definitions);
                Assert.That(session.Result.Status, Is.EqualTo(BattleSessionStatus.Completed));
                Assert.That(session.Result.Winner, Is.EqualTo(BattleSide.Ally));
                Assert.That(session.Result.Actors.Single(actor => actor.Id == "party:0").Hp, Is.EqualTo(1),
                    "Native PAL3A victory settlement revives a knocked-out ally to 1 HP rather than full HP.");
                battle.Settle(session);

                Assert.That(progress.GetCurrentAttributes(0).Take(3), Is.EqualTo(new[] { 1, 0, 0 }));
                Assert.That(progress.ApplyRareChestLevel(award.PendingLevel), Is.Empty);
                Assert.That(progress.GetCurrentAttributes(0).Take(3), Is.EqualTo(new[] { 1, 0, 0 }),
                    "Late 3.6s rare-chest callback must never heal post-battle vitals.");
                Assert.That(progress.GetSkills(0).Select(skill => skill.Id), Has.Member(unlockedSkillId));
            }
            finally
            {
                team.RestoreFormation(originalFormation);
                progress.RestoreProgress(originalProgress);
            }
        }

        private static void AssertExactPose(int actorId, NativePlayerEntryPose expected)
        {
            NativePlayerEntryPose actual = NativeMainActorPoseState.Process.Read(actorId);
            Assert.That(actual.LogicalYGB.HasValue, Is.EqualTo(expected.LogicalYGB.HasValue));
            if (expected.LogicalYGB.HasValue)
            {
                Assert.That(BitConverter.SingleToInt32Bits(actual.LogicalYGB.Value),
                    Is.EqualTo(BitConverter.SingleToInt32Bits(expected.LogicalYGB.Value)));
            }

            Assert.That(actual.NativeYawDegrees.HasValue, Is.EqualTo(expected.NativeYawDegrees.HasValue));
            if (expected.NativeYawDegrees.HasValue)
            {
                Assert.That(BitConverter.SingleToInt32Bits(actual.NativeYawDegrees.Value),
                    Is.EqualTo(BitConverter.SingleToInt32Bits(expected.NativeYawDegrees.Value)));
            }

            Assert.That(actual.CompatibleHeading, Is.EqualTo(expected.CompatibleHeading));
        }
#elif PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator SecondWavePal3PortableCraftingAndNpcSmeltingEnforceSeparateEntriesAndLabels()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var crafting = Get<CraftingManager>();
            var inventory = Get<InventoryManager>();
            var resources = Get<GameResourceProvider>();
            SpecialGameplayState originalSpecial = crafting.Capture();
            int originalMoney = inventory.GetTotalMoney();
            Dictionary<int, int> originalItems = inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value);
            try
            {
                CraftingRecipe smelting = CraftingRules.ReadRecipes(resources.GetGameItemInfos()).First();
                int corpseId = smelting.Id;
                int oreId = smelting.Materials.Keys.Single(id => id != corpseId);

                crafting.Restore(new SpecialGameplayState
                {
                    Compose = new Dictionary<int, Dictionary<int, int>>
                    {
                        [0] = new Dictionary<int, int> { [6202] = 0 },
                    },
                });
                inventory.RestoreInventory(originalMoney, new Dictionary<int, int>
                {
                    [6201] = 4,
                    [corpseId] = 2,
                    [oreId] = 2,
                });

                // Portable menu entry must expose only learned medicine, never NPC smelting.
                menu.ShowMenu();
                using var sounds = new OperationFeedbackSoundProbe();
                ButtonFor("物品").onClick.Invoke();
                sounds.ExpectOnce("wa001");
                ButtonFor("合成制作").onClick.Invoke();
                sounds.ExpectOnce("wa001");
                yield return null;

                string[] portableLabels = View().Content.GetComponentsInChildren<NativeMenuControl>()
                    .Select(control => control.Label).ToArray();
                string[] portableTexts = View().Content.GetComponentsInChildren<TextMeshProUGUI>()
                    .Select(text => text.text).ToArray();
                Assert.That(portableTexts, Does.Contain("药品合成"));
                Assert.That(portableLabels, Does.Contain("可制药"));
                Assert.That(portableLabels, Does.Not.Contain("冶炼"));
                Assert.That(portableLabels, Does.Not.Contain("可冶炼"));
                Assert.That(portableLabels, Does.Contain("开始制药"));
                Assert.That(portableLabels, Does.Not.Contain("开始冶炼"));
                Assert.That(crafting.TryCraftForEntry(smelting, isSmeltingEntry: false, () => 0, out _, out _), Is.False);
                Assert.That(inventory.GetQuantity(corpseId), Is.EqualTo(2));
                Assert.That(inventory.GetQuantity(oreId), Is.EqualTo(2));
                Assert.That(inventory.GetQuantity(smelting.Product), Is.Zero);
                ButtonFor("物品").onClick.Invoke();
                sounds.ExpectOnce("wa001");
                Assert.That(View().Title, Is.EqualTo("物品"));
                menu.HideMenu();
                yield return null;
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);

                // NPC blacksmith opcode 146 entry must expose only smelting recipes and reject medicine.
                Pal3.Instance.Execute(new UIShowSmeltingMenuCommand(0));
                yield return null;
                ButtonFor("冶炼").onClick.Invoke();
                yield return null;

                string[] smeltingLabels = View().Content.GetComponentsInChildren<NativeMenuControl>()
                    .Select(control => control.Label).ToArray();
                string[] smeltingTexts = View().Content.GetComponentsInChildren<TextMeshProUGUI>()
                    .Select(text => text.text).ToArray();
                Assert.That(smeltingTexts, Does.Contain("铁匠冶炼"));
                Assert.That(smeltingLabels, Does.Contain("可冶炼"));
                Assert.That(smeltingLabels, Does.Not.Contain("制药"));
                Assert.That(smeltingLabels, Does.Not.Contain("可制药"));
                Assert.That(smeltingLabels, Does.Contain("开始冶炼"));
                Assert.That(smeltingLabels, Does.Not.Contain("开始制药"));

                ButtonFor("可冶炼").onClick.Invoke();
                yield return null;
                sounds.Commands.Clear();
                ButtonFor("开始冶炼").onClick.Invoke();
                sounds.ExpectOnce("wa026");
                yield return null;

                // The preview can go stale between displaying the recipe and committing it.
                Assert.That(inventory.TryTake(oreId, 1), Is.True);
                ButtonFor("开始冶炼").onClick.Invoke();
                sounds.ExpectOnce("wa004");
                Assert.That(inventory.TryAdd(oreId, 1), Is.True);

                Assert.That(inventory.GetQuantity(corpseId), Is.EqualTo(1));
                Assert.That(inventory.GetQuantity(oreId), Is.EqualTo(1));
                Assert.That(inventory.GetQuantity(smelting.Product), Is.EqualTo(1));

                menu.CloseServiceMenu();
                yield return null;

                // After closing NPC smelting, stale backend smelting invocation must be rejected.
                Assert.That(crafting.TryCraftForEntry(smelting, isSmeltingEntry: true, () => 0, out _, out _), Is.False);
                Assert.That(inventory.GetQuantity(corpseId), Is.EqualTo(1));
                Assert.That(inventory.GetQuantity(oreId), Is.EqualTo(1));
                Assert.That(inventory.GetQuantity(smelting.Product), Is.EqualTo(1));
            }
            finally
            {
                if (menu.IsServiceMenuOpen)
                    menu.CloseServiceMenu();
                else if (menu.IsOpen)
                    menu.HideMenu();
                crafting.Restore(originalSpecial);
                inventory.RestoreInventory(originalMoney, originalItems);
            }
        }
#endif
    }
}
