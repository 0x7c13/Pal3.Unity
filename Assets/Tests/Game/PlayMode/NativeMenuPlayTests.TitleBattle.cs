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
    using BattleEditor;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader;
    using Core.DataReader.Sce;
    using Data;
    using Dev;
    using GameSystems.Battle;
    using GameSystems.Inventory;
    using GameSystems.Special;
    using GameSystems.Team;
    using NUnit.Framework;
    using Scene;
    using Script;
    using Script.Patcher;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;
    using Model = global::Pal3.Battle;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator SpiritCaptureHidesUsesButAdvancesTheEndingCounterAcrossSettlementAndRestore()
        {
            yield return BootAndEnter();
            using var scope = new TitleBattleScope();
            using var files = new SceneStorageSlotScope();
            uint enemy = PrepareTitleBattleScene();
            const int capture = Model.BattlePal3ARules.SpiritCaptureSkill;
            var manager = Get<BattleManager>();
            var coordinator = Get<BattleCoordinator>();
            var actors = Get<PlayerProgressManager>();
            actors.Execute(new PlayerSetProgressCommand(0, 44, actors.GetEquipment(0, EquipmentSlot.Weapon)));
            actors.Execute(new ActorAddSkillCommand(0, capture));
            actors.Execute(new ActorAddSkillCommand(0, 4101));
            Assert.That(actors.TrySetSkillUses(0, 4101, 7), Is.True);
            actors.Execute(new ActorSetAttributeToFullCommand(0, (int)ActorAttributeType.Sp));
            var beforeActors = actors.CaptureProgress();
            var before = manager.Progress.Capture();
            before.SpiritWheelUseCount = 359;
            manager.Progress.Restore(before);
            AssertSpiritCaptureBranch(359, 2005);

            var menu = Get<MainMenu>();
            menu.ShowMenu();
            menu.ShowNativeSkills(PlayerActorId.NanGongHuang, selected: capture);
            Assert.That(NativeLabel("SkillDetailMastery"), Is.EqualTo("熟练等级：Lv.1\n熟练度：固定"));
            Assert.That(NamedRow("SkillRow " + capture).transform.Find("Uses"), Is.Null);
            var other = NamedRow("SkillRow 4101");
            Assert.That(other.transform.Find("Uses"), Is.Not.Null);
            other.onClick.Invoke();
            Assert.That(NativeLabel("SkillDetailMastery"), Does.Contain("使用 7 次"));
            menu.HideMenu();

            bool enabled = coordinator.ScriptState.NanGongHuangAbilitiesEnabled;
            coordinator.Execute(new NanGongHuangEnableCombatAbilitiesCommand(1));
            Model.BattleSession session;
            try
            {
                session = EnterTitleBattle(enemy);
            }
            finally
            {
                coordinator.ScriptState.NanGongHuangAbilitiesEnabled = enabled;
            }
            WaitForPrimaryRepeatController(session);
            var steal = new Model.BattleCommand("party:0", Model.BattleAction.Skill, "enemy:0", 4101);
            Assert.That(session.CanSubmit(steal), Is.Null);
            Assert.That(session.Submit(steal), Is.True);
            WaitForPrimaryRepeatController(session);
            var command = new Model.BattleCommand("party:0", Model.BattleAction.Skill, "enemy:0", capture);
            Assert.That(session.CanSubmit(command), Is.Null);
            Assert.That(session.Submit(command), Is.True);
            Assert.That(session.Pal3AState.SpiritWheelUseCount, Is.EqualTo(359));
            WaitForPrimaryRepeatController(session);
            Assert.That(session.Pal3AState.SpiritWheelUseCount, Is.EqualTo(360));
            Call(session, "End", Model.BattleSessionStatus.Completed, Model.BattleSide.Ally, "capture settlement");
            manager.SettleProgress();
            Call(coordinator, "CancelActiveBattle", true, false);
            SceneStorageLoad("q01", "n04");
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
            // Reset both counters so the assertions cannot pass using live post-battle values.
            actors.RestoreProgress(beforeActors);
            manager.Progress.Restore(before);
            Assert.That(actors.GetSkills(0).Single(skill => skill.Id == 4101).Uses, Is.EqualTo(7));
            yield return ObjectMovementRestore99();
            AssertSpiritCaptureBranch(360, 2004);
            Assert.That(actors.GetSkills(0).Single(skill => skill.Id == 4101).Uses, Is.EqualTo(8));
        }

        private static void AssertSpiritCaptureBranch(int expectedUses, int expectedScript)
        {
            // Run the installed M19/2002 comparison and jump. Stop before launching the ending.
            var file = Get<GameResourceProvider>().GetGameResourceFile<SceFile>(FileConstants.GetSceneSceFileVirtualPath("m19"));
            var variables = (UserVariableManager)Get<IUserVariableStore<ushort, int>>();
            using var runner = PalScriptRunner.Create(file, PalScriptType.Scene, 2002, variables,
                Get<ISceCommandParser>(), Get<IPalScriptPatcher>(), "m19.sce");
            var reader = (IBinaryReader)Field(runner, "_scriptDataReader");
            const int queryOffset = 14591;
            Assert.That(BitConverter.ToUInt16(file.ScriptBlocks[2002].ScriptData, queryOffset), Is.EqualTo(182));
            reader.Seek(queryOffset, System.IO.SeekOrigin.Begin);
            int branch = 0;
            runner.OnCommandExecutionRequested += (_, command) =>
            {
                if (command is ScriptExecuteCommand call)
                {
                    branch = call.ScriptId;
                    reader.Seek(0, System.IO.SeekOrigin.End);
                    return;
                }

                variables.ExecuteInScope(runner.Variables, command, Pal3.Instance.Execute);
            };
            runner.Update(0f);
            Assert.That(runner.Variables.Get(0), Is.EqualTo(expectedUses));
            Assert.That(branch, Is.EqualTo(expectedScript));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator StoryDefeatKeepsPreBattleChargesButCommitsWheelUses()
        {
            yield return BootAndEnter();
            using var scope = new TitleBattleScope();
            uint enemy = PrepareTitleBattleScene();
            var manager = Get<BattleManager>();
            var before = manager.Progress.Capture();
            before.SpiritCharges = new[] { 3, 2, 1, 0, 0 };
            before.SpiritWheelUseCount = 399;
            manager.Progress.Restore(before);
            Pal3.Instance.Execute(new CombatSetNoGameOverWhenLoseCommand());
            var session = EnterTitleBattle(enemy);
            var empty = new Model.BattleSpiritWheel();
            typeof(Model.BattleSession).GetField("_spiritWheel", Members).SetValue(session, empty.Capture());
            typeof(Model.BattleSession).GetField("_spiritWheelUseCount", Members).SetValue(session, 400);
            Call(session, "End", Model.BattleSessionStatus.Completed, Model.BattleSide.Enemy, "story defeat");
            Assert.That(session.Result.GameOver, Is.False);
            Assert.That(session.Result.Pal3A.SpiritWheel.Charges, Is.All.Zero);
            manager.SettleProgress();
            var after = manager.Progress.Capture();
            Assert.That(after.SpiritCharges, Is.EqualTo(new[] { 3, 2, 1, 0, 0 }));
            Assert.That(after.SpiritWheelUseCount, Is.EqualTo(400));
        }

        private sealed class TitleBattleScope : IDisposable
        {
            private readonly Action _restore;

            internal TitleBattleScope()
            {
                var titles = Get<TitleAchievementManager>();
                var inventory = Get<InventoryManager>();
                var actors = Get<PlayerProgressManager>();
                var manager = Get<BattleManager>();
                var settings = Get<GameSettings>();
                var titleState = titles.Capture();
                var actorState = actors.CaptureProgress();
                var battleState = manager.Progress.Capture();
                var items = inventory.GetAllItems().ToDictionary(item => item.Key, item => item.Value);
                int money = inventory.GetTotalMoney();
                bool enabled = settings.IsTurnBasedCombatEnabled;
                settings.MusicVolume = 0f;
                settings.SfxVolume = 0f;
                settings.IsTurnBasedCombatEnabled = true;
                _restore = () =>
                {
                    Call(Get<BattleCoordinator>(), "CancelActiveBattle", true, false);
                    manager.ExitBattle();
                    Call(Get<ScriptManager>(), "ClearScripts");
                    Get<MainMenu>().HideMenu();
                    actors.RestoreProgress(actorState);
                    manager.Progress.Restore(battleState);
                    inventory.RestoreInventory(money, items);
                    titles.Restore(titleState);
                    settings.IsTurnBasedCombatEnabled = enabled;
                    settings.MusicVolume = 0f;
                    settings.SfxVolume = 0f;
                    Get<GameStateManager>().TryGoToState(GameState.Gameplay);
                    // Ordinary QA stays muted after restoring the test's product settings.
                    AudioListener.pause = true;
                    AudioListener.volume = 0f;
                };
            }

            public void Dispose() => _restore();
        }

        private static uint PrepareTitleBattleScene()
        {
            GameScene scene = Get<SceneManager>().LoadScene("m01", "1");
            Call(Get<ScriptManager>(), "ClearScripts");
            Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
            var nav = scene.GetTilemap().GetLayer(0);
            int tile = Array.FindIndex(nav.Tiles, item => item.IsWalkable());
            Assert.That(tile, Is.GreaterThanOrEqualTo(0));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, tile % nav.Width, tile / nav.Width));
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            Get<MainMenu>().HideMenu();
            Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
            // Use an installed enemy with enough health to observe an earned
            // title before ending the encounter. No database records are edited.
            var enemy = Get<GameResourceProvider>().GetCombatActorInfos().Values
                .Where(info => info.Type != CombatActorType.MainActor && !string.IsNullOrEmpty(info.ModelId) &&
                    info.NormalAttackModeId != 0 && info.AttributeValues[ActorAttributeType.Hp] >= 5000)
                .OrderBy(info => info.AttributeValues[ActorAttributeType.Hp]).ThenBy(info => info.Id).First();
            Debug.Log($"Title battle QA uses installed actor {enemy.Id}, HP {enemy.AttributeValues[ActorAttributeType.Hp]}.");
            return enemy.Id;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator InterruptedBattleReleasesSceneResumeOwnershipWhenTheDestinationLoadFails()
        {
            yield return BootAndEnter();
            using var scope = new TitleBattleScope();
            uint enemy = PrepareTitleBattleScene();
            EnterTitleBattle(enemy);
            var battles = Get<BattleCoordinator>();
            var scenes = Get<SceneManager>();
            var states = Get<GameStateManager>();
            var previous = scenes.GetCurrentScene();
            Guid locker = (Guid)Field(battles, "_sceneResumeLocker");
            using var fault = new GhostFramePostLoadFailure("q09", "b");
            GhostFrameCaptureOnlyExpectedFailure(() => scenes.LoadScene("q09", "b"),
                leaf => ReferenceEquals(leaf, fault.Failure));
            Assert.That(fault.Count, Is.EqualTo(1));
            Assert.That(fault.HadActualScene, Is.True);
            Assert.That(scenes.GetCurrentScene(), Is.Not.SameAs(previous));
            Assert.That(battles.HasActiveBattle, Is.False);
            Assert.That(battles.IsWaitingForDestinationScene, Is.False, "A completed failed load no longer owns a pending destination.");
            Assert.That(((IEnumerable<Guid>)Field(states, "_gamePlayStateLockers")).Contains(locker), Is.False);
            Assert.That(Get<ScriptManager>().SuspendUpdates?.Invoke(), Is.Not.True, "Failure must not retain the battle's script suspension.");
            Assert.That(states.TryGoToState(GameState.Gameplay), Is.True, "Recovery can explicitly resume a valid retained scene.");
            AssertQaAudioMuted();
        }

        private static TitleAchievementProgress PrepareTitleBattleThresholds(params int[] indexes)
        {
            var titles = Get<TitleAchievementManager>();
            var rules = (TitleAchievementRules)Field(titles, "_rules");
            var state = new TitleAchievementProgress();
            foreach (int index in indexes)
                state.Counters[index] = rules.EventThreshold(index) - 1;
            titles.Restore(state);
            return state;
        }

        private static Model.BattleSession EnterTitleBattle(uint enemy)
        {
            Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemy, 0, 0, 0, 0, 0));
            var manager = Get<BattleManager>();
            Assert.That(Get<BattleCoordinator>().HasActiveBattle, Is.True);
            Assert.That(manager.Session, Is.Not.Null, "The real coordinator must install a battle session.");
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Combat));
            var preview = (BattlePreview)Field(manager, "_view");
            preview.Audio.PlaybackEnabled = false;
            preview.Effects.AudioPlaybackEnabled = false;
            AudioListener.pause = true;
            AudioListener.volume = 0f;
            manager.Session.SetAutomatic(Model.BattleSide.Enemy, false);
            manager.Session.SetAutomatic(Model.BattleSide.Ally, false);
            return manager.Session;
        }

        private static void SubmitTitleBattleAction(Model.BattleSession session)
        {
            string waiting = session.WaitingActor;
            if (waiting == null)
                return;
            var command = waiting == "party:0"
                ? new Model.BattleCommand(waiting, Model.BattleAction.Attack, "enemy:0")
                : new Model.BattleCommand(waiting, Model.BattleAction.Defend);
            if (session.CanSubmit(command) == null)
                Assert.That(session.Submit(command), Is.True);
        }

        private static IEnumerator DriveTitleBattleUntil(Model.BattleSession session, Func<bool> completed, string reason)
        {
            var manager = Get<BattleManager>();
            for (int frame = 0; frame < 1200 && !completed(); frame++)
            {
                Assert.That(manager.Session, Is.SameAs(session), reason + ": formal session ended early");
                Assert.That(session.Status, Is.Not.EqualTo(Model.BattleSessionStatus.Faulted), session.Result?.Reason);
                SubmitTitleBattleAction(session);
                manager.Update(.25f);
                if (frame % 4 == 0)
                    yield return null;
            }
            Assert.That(completed(), Is.True, reason);
        }

        private static int TitleBattleItemCount(IEnumerable<Model.BattleItemSnapshot> items, int id) =>
            items.Where(item => item.Id == id).Sum(item => item.Count);

        private static void WeakenTitleBattleEnemy(Model.BattleSession session)
        {
            // Controlled encounter fixture: retain the installed actor/model,
            // but lower its live HP and defence so the real attack can end it.
            var liveActors = (IDictionary)Field(session, "_byId");
            object target = liveActors["enemy:0"];
            target.GetType().GetField("Hp", Members).SetValue(target, 1);
            ((int[])Field(target, "Attributes"))[(int)ActorAttributeType.Defense] = 0;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleBattleInstalledCombinedAttacksUseIds501Through510()
        {
            yield return BootAndEnter();
            var combos = Get<GameResourceProvider>().GetComboSkillInfos();
            var installed = combos.Where(item => item.Value.Id is >= 501 and <= 510)
                .OrderBy(item => item.Value.Id).ToArray();
            Assert.That(installed.Select(item => item.Key), Is.EqualTo(Enumerable.Range(501, 10)));
            Assert.That(installed.Select(item => item.Value.Id), Is.EqualTo(Enumerable.Range(501, 10).Select(id => (uint)id)));
            foreach (var item in installed)
            {
                Assert.That(item.Key, Is.EqualTo((int)item.Value.Id));
                Debug.Log($"Installed PAL3A combined attack Id={item.Value.Id}, SkillId={item.Value.SkillId}, Name={item.Value.Name}");
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator EquipmentThrowVictorySettlesOneBagCopyAndKeepsTheEquippedWeapon()
        {
            yield return BootAndEnter();
            using var scope = new TitleBattleScope();
            uint enemy = PrepareTitleBattleScene();
            var inventory = Get<InventoryManager>();
            var actors = Get<PlayerProgressManager>();
            var manager = Get<BattleManager>();
            int weapon = actors.GetEquipment(0, EquipmentSlot.Weapon);
            const int sword = 82101;
            Assert.That(weapon, Is.EqualTo(sword), "The equipped sword and its bag copy must have the same ID.");
            int before = inventory.GetQuantity(sword);
            Pal3.Instance.Execute(new InventoryAddItemCommand(sword, 1));

            Model.BattleSession session = EnterTitleBattle(enemy);
            WaitForPrimaryRepeatController(session);
            WeakenTitleBattleEnemy(session);
            Assert.That(TitleBattleItemCount(session.Inventory, sword), Is.EqualTo(before + 1));
            var command = new Model.BattleCommand("party:0", Model.BattleAction.Item, "enemy:0", sword);
            Assert.That(session.CanSubmit(command), Is.Null);
            Assert.That(session.Submit(command), Is.True);
            long throwId = session.Events.Last(entry => entry.Kind == Model.BattleEventKind.Command && entry.Source == "party:0").ActionId;
            yield return DriveTitleBattleUntil(session, () => session.Result != null, "win by throwing a wooden sword");
            Assert.That(session.Events.Any(entry => entry.Kind == Model.BattleEventKind.Death &&
                entry.Target == "enemy:0" && entry.ActionId == throwId), Is.True);
            Assert.That(session.Result.Winner, Is.EqualTo(Model.BattleSide.Ally));
            Assert.That(TitleBattleItemCount(session.Result.Items, sword), Is.EqualTo(before));
            Assert.That(inventory.GetQuantity(sword), Is.EqualTo(before + 1));
            manager.SettleProgress();
            manager.SettleProgress();
            Assert.That(inventory.GetQuantity(sword), Is.EqualTo(before));
            Assert.That(actors.GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(weapon));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleBattleFormalAttackAndVictoryDeliverOnceToSessionResultAndInventory()
        {
            yield return BootAndEnter();
            using var scope = new TitleBattleScope();
            uint enemy = PrepareTitleBattleScene();
            var titles = Get<TitleAchievementManager>();
            var inventory = Get<InventoryManager>();
            var manager = Get<BattleManager>();
            PrepareTitleBattleThresholds(8, 18);
            int attackItem = TitleAchievementRules.ItemForTitle(8);
            int victoryItem = TitleAchievementRules.ItemForTitle(18);
            int attackBefore = inventory.GetQuantity(attackItem);
            int victoryBefore = inventory.GetQuantity(victoryItem);
            Model.BattleSession session = EnterTitleBattle(enemy);
            WeakenTitleBattleEnemy(session);
            yield return DriveTitleBattleUntil(session, () => session.Result != null, "finish a real attack and victory");
            Assert.That(session.Result.Status, Is.EqualTo(Model.BattleSessionStatus.Completed));
            Assert.That(session.Result.Winner, Is.EqualTo(Model.BattleSide.Ally));
            Assert.That(session.Events.Any(item => item.Kind == Model.BattleEventKind.Command &&
                item.Source == "party:0"), Is.True);
            Assert.That(TitleAchievementRules.HasTitle(titles.Capture(), 8), Is.True);
            Assert.That(TitleAchievementRules.HasTitle(titles.Capture(), 18), Is.True);
            foreach (int item in new[] { attackItem, victoryItem })
            {
                int before = item == attackItem ? attackBefore : victoryBefore;
                Assert.That(session.ProgressAwards.Where(award => award.ItemId == item).Sum(award => award.ActualCount), Is.EqualTo(1));
                Assert.That(TitleBattleItemCount(session.Inventory, item), Is.EqualTo(before + 1));
                Assert.That(TitleBattleItemCount(session.Result.Items, item), Is.EqualTo(before + 1));
                Assert.That(inventory.GetQuantity(item), Is.EqualTo(before), "The formal inventory is delivered at settlement.");
            }
            manager.SettleProgress();
            manager.SettleProgress();
            Assert.That(inventory.GetQuantity(attackItem), Is.EqualTo(attackBefore + 1));
            Assert.That(inventory.GetQuantity(victoryItem), Is.EqualTo(victoryBefore + 1));
            for (int frame = 0; frame < 300 && manager.Session != null; frame++)
            {
                while (manager.SkipResultStep())
                {
                }
                manager.Update(.25f);
                if (frame % 4 == 0)
                    yield return null;
            }
            Assert.That(manager.Session, Is.Null, "The coordinator must finish and release the formal battle.");
            Assert.That(Get<BattleCoordinator>().HasActiveBattle, Is.False);
            Assert.That(inventory.GetQuantity(attackItem), Is.EqualTo(attackBefore + 1));
            Assert.That(inventory.GetQuantity(victoryItem), Is.EqualTo(victoryBefore + 1));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleBattleOrdinaryAbortPreservesEarnedReceiptOnce()
        {
            yield return BootAndEnter();
            using var scope = new TitleBattleScope();
            uint enemy = PrepareTitleBattleScene();
            PrepareTitleBattleThresholds(8);
            int item = TitleAchievementRules.ItemForTitle(8);
            var inventory = Get<InventoryManager>();
            int before = inventory.GetQuantity(item);
            var manager = Get<BattleManager>();
            Model.BattleSession session = EnterTitleBattle(enemy);
            yield return DriveTitleBattleUntil(session, () => session.ProgressAwards.Any(award => award.ItemId == item), "earn the attack title before cancellation");
            Assert.That(session.Status, Is.EqualTo(Model.BattleSessionStatus.Running));
            Assert.That(inventory.GetQuantity(item), Is.EqualTo(before));
            Assert.That(TitleBattleItemCount(session.Inventory, item), Is.EqualTo(before + 1));
            session.Abort("ordinary QA cancellation");
            manager.Update(.25f);
            Assert.That(manager.Session, Is.Null);
            Assert.That(TitleAchievementRules.HasTitle(Get<TitleAchievementManager>().Capture(), 8), Is.True);
            Assert.That(inventory.GetQuantity(item), Is.EqualTo(before + 1));
            manager.ExitBattle();
            Assert.That(inventory.GetQuantity(item), Is.EqualTo(before + 1), "A second cleanup must not redeliver the receipt.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleBattleSettlementFailureAfterInventoryCommitDoesNotRedeliverOnExit()
        {
            yield return BootAndEnter();
            using var scope = new TitleBattleScope();
            uint enemy = PrepareTitleBattleScene();
            PrepareTitleBattleThresholds(8);
            int item = TitleAchievementRules.ItemForTitle(8);
            var inventory = Get<InventoryManager>();
            int before = inventory.GetQuantity(item);
            var manager = Get<BattleManager>();
            Model.BattleSession session = EnterTitleBattle(enemy);
            WeakenTitleBattleEnemy(session);
            yield return DriveTitleBattleUntil(session, () => session.Result != null, "complete the settlement fault-injection fixture");
            Assert.That(session.Result.Status, Is.EqualTo(Model.BattleSessionStatus.Completed));
            Assert.That(session.Result.Winner, Is.EqualTo(Model.BattleSide.Ally));
            Assert.That(TitleBattleItemCount(session.Result.Items, item), Is.EqualTo(before + 1));
            var state = session.Result.Pal3A;
            var property = session.Result.GetType().GetProperty("Pal3A", Members);
            try
            {
                // The native wheel is read after inventory is committed. This
                // deliberately invalid result injects a failure at that boundary.
                property.SetValue(session.Result, null);
                Assert.Throws<NullReferenceException>(() => manager.SettleProgress());
            }
            finally
            {
                property.SetValue(session.Result, state);
            }
            Assert.That(inventory.GetQuantity(item), Is.EqualTo(before + 1));
            manager.ExitBattle();
            Assert.That(inventory.GetQuantity(item), Is.EqualTo(before + 1),
                "An exception after commit must not make detach deliver the title item twice.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleBattleResetAndReturnToTitleDiscardUnsettledReceiptsAndStaleCallbacks()
        {
            foreach (bool returnToTitle in new[] { false, true })
            {
                yield return BootAndEnter();
                using var scope = new TitleBattleScope();
                uint enemy = PrepareTitleBattleScene();
                PrepareTitleBattleThresholds(8);
                int item = TitleAchievementRules.ItemForTitle(8);
                var inventory = Get<InventoryManager>();
                Model.BattleSession session = EnterTitleBattle(enemy);
                yield return DriveTitleBattleUntil(session, () => session.ProgressAwards.Any(award => award.ItemId == item), "prepare an unsettled title receipt");
                Assert.That(session.Status, Is.EqualTo(Model.BattleSessionStatus.Running));
                if (returnToTitle)
                    Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
                else
                    Pal3.Instance.Execute(new ResetGameStateCommand());
                Assert.That(Get<BattleManager>().Session, Is.Null);
                Assert.That(Get<BattleCoordinator>().HasActiveBattle, Is.False);
                Assert.That(inventory.GetQuantity(item), Is.Zero, "The pre-dispatch discard must beat unordered reset listeners.");
                var titles = Get<TitleAchievementManager>();
                Assert.That(titles.Capture().MainFlags, Is.Zero);
                var replacement = new TitleAchievementProgress();
                replacement.Counters[18] = 17;
                titles.Restore(replacement);
                session.Abort("stale session after replacing the whole progress state");
                AssertTitleState(titles.Capture(), replacement);
                Assert.That(inventory.GetQuantity(item), Is.Zero);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleBattleSkippedEncounterAndDetachedReplayCannotMutateLiveTitles()
        {
            yield return BootAndEnter();
            using var scope = new TitleBattleScope();
            uint enemy = PrepareTitleBattleScene();
            TitleAchievementProgress state = PrepareTitleBattleThresholds(8, 18, 20, 21);
            var settings = Get<GameSettings>();
            var inventory = Get<InventoryManager>();
            var itemsBefore = inventory.GetAllItems().ToArray();
            settings.IsTurnBasedCombatEnabled = false;
            Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemy, 0, 0, 0, 0, 0));
            Assert.That(Get<BattleManager>().Session, Is.Null);
            Assert.That(Get<BattleCoordinator>().HasActiveBattle, Is.False);
            AssertTitleState(Get<TitleAchievementManager>().Capture(), state);
            Assert.That(inventory.GetAllItems(), Is.EqualTo(itemsBefore));
            settings.IsTurnBasedCombatEnabled = true;
            Model.BattleSession formal = EnterTitleBattle(enemy);
            var setup = new Model.BattleSetup((Model.BattleScenario)Field(formal, "_scenario"));
            var catalog = (Model.IBattleCatalog)Field(Get<BattleManager>(), "_animations");
            var standalone = new Model.BattleSession(setup, catalog, definitions: formal.Definitions);
            standalone.SetAutomatic(Model.BattleSide.Enemy, false);
            standalone.SetAutomatic(Model.BattleSide.Ally, false);
            bool HasAttack() => standalone.Events.Any(item => item.Source == "party:0" &&
                item.Kind is Model.BattleEventKind.Hit or Model.BattleEventKind.Miss);
            for (int tick = 0; tick < 15000 && !HasAttack(); tick++)
            {
                SubmitTitleBattleAction(standalone);
                standalone.Step();
            }
            Assert.That(HasAttack(), Is.True, "Exercise a real installed actor's attack without a live title binding.");
            standalone.Abort("detached replay QA");
            Model.BattleSession replay = Model.BattleReplay.Recreate(setup, catalog, standalone);
            Assert.That(replay.Status, Is.EqualTo(standalone.Status));
            Assert.That(replay.ProgressAwards, Is.Empty);
            AssertTitleState(Get<TitleAchievementManager>().Capture(), state);
            Assert.That(inventory.GetAllItems(), Is.EqualTo(itemsBefore));
            formal.Abort("release formal encounter after detached replay QA");
            Get<BattleManager>().Update(.25f);
        }
    }
}
#endif
