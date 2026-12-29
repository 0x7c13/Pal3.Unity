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
    using Command.Extensions;
    using Core.Command.SceCommands;
    using GameSystems.Inventory;
    using GameSystems.Special;
    using GameSystems.Task;
    using GameSystems.MiniGames;
    using global::Pal3.Game.MiniGames;
    using global::Pal3.MiniGames;
    using NUnit.Framework;
    using Settings;
    using Scene;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class GhostPlayTests : PlayTestBase
    {
        private static GhostHuntResultFlow GhostResult(GhostHuntRound round) => (GhostHuntResultFlow)Field(round, "_result");

        private static void FinishTitleGhostFixture(GhostHuntRound round, bool won)
        {
            // A controlled outcome exercises the real result/record flow;
            // this does not claim a naturally played five-tier victory.
            Call(round, "Next");
            Assert.That((bool)Field(round, "_editing"), Is.False);
            Call(round, "Finish", won);
        }

        private static IEnumerator CompleteTitleGhostFixture(GhostHuntRound round)
        {
            FinishTitleGhostFixture(round, true);
            yield return TitleGhostFrame(round, GhostHuntResultFlow.VictoryCameraSeconds);
            Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.AwaitConfirmation));
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.ResultInformation));
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.AllClearInformation));
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            Assert.That(Get<MiniGameHost>().Current, Is.Null);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleGhostVictoryCameraAndThreeFreshConfirmationsSeparateCashTitleAndTask()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            var inventory = Get<InventoryManager>();
            var titles = Get<TitleAchievementManager>();
            var tasks = Get<TaskManager>();
            GhostHuntRound round = OpenTitleGhost(4);
            yield return ReadyTitleGhost(round);
            int money = inventory.GetTotalMoney();
            int prize = inventory.GetQuantity(6617);
            FinishTitleGhostFixture(round, true);
            Assert.That(Get<GameSettings>().Progress.GhostStartingLevel, Is.EqualTo(1), "The native LEVEL record is written at victory, before cash confirmation.");
            var simultaneous = new MiniGameInput { Cancel = true, Primary = true, AnyPressed = true };
            for (int second = 0; second < 4; second++)
            {
                yield return TitleGhostFrame(round, 1f, simultaneous);
                Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.VictoryCamera));
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(money));
                Assert.That(inventory.GetQuantity(6617), Is.EqualTo(prize));
                Assert.That(TitleAchievementRules.HasTitle(titles.Capture(), 27), Is.False);
                Assert.That(tasks.GetOpenedTaskIds(), Does.Contain("041"));
            }
            yield return TitleGhostFrame(round, 1f);
            Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.AwaitConfirmation));
            Assert.That(GhostResult(round).CameraFraction, Is.EqualTo(1f));
            yield return TitleGhostFrame(round, input: simultaneous);
            Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.ResultInformation), "Cancel, Primary and AnyPressed in one frame must not confirm two information pages.");
            int reward = GhostResult(round).Reward;
            Assert.That(reward, Is.Positive);
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(money + reward));
            Assert.That(inventory.GetQuantity(6617), Is.EqualTo(prize));
            Assert.That(tasks.GetOpenedTaskIds(), Does.Contain("041"));
            yield return TitleGhostFrame(round, input: new MiniGameInput { Cancel = true, AnyPressed = true });
            Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.AllClearInformation), "Escape advances result information.");
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(money + reward));
            Assert.That(TitleAchievementRules.HasTitle(titles.Capture(), 27), Is.False);
            Assert.That(tasks.GetCompletedTaskIds(), Does.Not.Contain("041"));
            yield return TitleGhostFrame(round, input: new MiniGameInput { Cancel = true, AnyPressed = true });
            Assert.That(Get<MiniGameHost>().Current, Is.Null);
            Assert.That(TitleAchievementRules.HasTitle(titles.Capture(), 27), Is.True);
            Assert.That(inventory.GetQuantity(6617), Is.EqualTo(prize + 1));
            Assert.That(tasks.GetCompletedTaskIds(), Does.Contain("041"));
            Assert.That(tasks.GetOpenedTaskIds(), Does.Not.Contain("041"));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleGhostClaimedPrizeAndExistingItemDoNotReplaceBit27AndRepeatsStillCompleteTask()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            var game = Get<GhostHuntingMiniGame>();
            var inventory = Get<InventoryManager>();
            var tasks = Get<TaskManager>();
            game.Restore(new GhostHuntProgress { LastWonLevel = 4, PrizeClaimed = true }, taskCompleted: true);
            Assert.That(inventory.TryAdd(6617, 1), Is.True);
            int before = inventory.GetQuantity(6617);
            Assert.That(TitleAchievementRules.HasTitle(Get<TitleAchievementManager>().Capture(), 27), Is.False);
            GhostHuntRound round = OpenTitleGhost(4);
            yield return ReadyTitleGhost(round);
            yield return CompleteTitleGhostFixture(round);
            Assert.That(inventory.GetQuantity(6617), Is.EqualTo(before + 1));
            Assert.That(TitleAchievementRules.HasTitle(Get<TitleAchievementManager>().Capture(), 27), Is.True);
            Pal3.Instance.Execute(new TaskOpenCommand("041"));
            Assert.That(tasks.GetOpenedTaskIds(), Does.Contain("041"));
            round = OpenTitleGhost(4);
            yield return ReadyTitleGhost(round);
            yield return CompleteTitleGhostFixture(round);
            Assert.That(inventory.GetQuantity(6617), Is.EqualTo(before + 1), "Repeated all-clear must not duplicate a title item.");
            Assert.That(tasks.GetOpenedTaskIds(), Does.Not.Contain("041"), "Task completion still executes when the title was already owned.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleGhostResetMakesOldRoundButtonsAndPreparedAllClearCallbackInert()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(4);
            yield return ReadyTitleGhost(round);
            FinishTitleGhostFixture(round, true);
            yield return TitleGhostFrame(round, GhostHuntResultFlow.VictoryCameraSeconds);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.AllClearInformation));
            MiniGameScreen screen = GhostScreen(round);
            var oldButton = (UnityEngine.UIElements.VisualElement)Field(round, "_use");
            var prepared = (Action)Field(round, "_completeAllClear");
            Assert.That(prepared, Is.Not.Null, "The formal context must install a generation-bound all-clear callback.");
            Pal3.Instance.Execute(new ResetGameStateCommand());
            Assert.That(Get<MiniGameHost>().Current, Is.Null);
            var titles = Get<TitleAchievementManager>();
            var replacement = new TitleAchievementProgress { LatestTitleIndex = 7 };
            titles.Restore(replacement);
            int money = Get<InventoryManager>().GetTotalMoney();
            Assert.That(oldButton.panel, Is.Null);
            screen.Primary?.Invoke();
            screen.Cancel?.Invoke();
            screen.Advance(10f, new MiniGameInput { Primary = true, Cancel = true, AnyPressed = true });
            Call(round, "Finish", true);
            prepared();
            AssertTitleState(titles.Capture(), replacement);
            Assert.That(Get<InventoryManager>().GetQuantity(6617), Is.Zero);
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(money));
            Assert.That(Get<TaskManager>().GetCompletedTaskIds(), Does.Not.Contain("041"));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleGhostGlobalLevelSurvivesResetAndActualOlderSlotRestore()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            using var slots = new TitleSaveSlotScope();
            var game = Get<GhostHuntingMiniGame>();
            var saves = Get<SaveManager>();
            game.Restore(new GhostHuntProgress { LastWonLevel = 0 }, taskCompleted: false);
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            GhostHuntRound round = OpenTitleGhost(3);
            yield return ReadyTitleGhost(round);
            FinishTitleGhostFixture(round, true);
            Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.VictoryCamera));
            Assert.That(Get<GameSettings>().Progress.GhostStartingLevel, Is.EqualTo(4));
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(100000), "LEVEL is published before paying cash.");
            GhostScreen(round).Dispose();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            Assert.That(game.Capture().LastWonLevel, Is.EqualTo(-1));
            Assert.That(Get<GameSettings>().Progress.GhostStartingLevel, Is.EqualTo(4));
            var card = saves.GetSlotCardData(99);
            Assert.That(saves.TryLoadSlot(99, card.Revision, () => { }, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring, "restore an actual older ghost slot");
            Assert.That(game.Capture().LastWonLevel, Is.EqualTo(0));
            Assert.That(Get<GameSettings>().Progress.GhostStartingLevel, Is.EqualTo(4), "Slot-local LastWonLevel must not roll back the global native LEVEL record.");
            round = OpenTitleGhost();
            yield return ReadyTitleGhost(round);
            Assert.That((int)Field(round, "_level"), Is.EqualTo(4), "The actual entry reads GlobalProgress, not the older slot's local round.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleGhostEditingExitRequiresConfirmationAndRefundsTrapsButNotProps()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            var inventory = Get<InventoryManager>();
            int money = inventory.GetTotalMoney();
            int props = inventory.GetQuantity(6702);
            var map = (Tilemap)Field(round, "_map");
            Vector3 anchor = ((IEnumerable<Vector2Int>)Field(round, "_free"))
                .Select(tile => map.GetWorldPosition(tile, 0))
                .First(position => (bool)Call(round, "PlacementAllowed", position));
            round.GetType().GetField("_position", Members).SetValue(round, anchor);
            Call(round, "Primary");
            Assert.That((int)Field(round, "_trapSpend"), Is.EqualTo(350), "Place a real original-resource trap.");
            // TOUCH1 has a second confirmation. Complete it before exercising
            // the exit dialog for finished placements; Cancel during that step
            // cancels the individual preview instead of opening this dialog.
            Vector3 trigger = ((IEnumerable<Vector2Int>)Field(round, "_free"))
                .Select(tile => map.GetWorldPosition(tile, 0))
                .First(position => (bool)Call(round, "PlacementAllowed", position));
            round.GetType().GetField("_position", Members).SetValue(round, trigger);
            Call(round, "Primary");
            Assert.That(Field(round, "_placingTrap"), Is.Null);
            Assert.That((int)Field(round, "_trapSpend"), Is.EqualTo(350));
            yield return TitleGhostFrame(round, input: new MiniGameInput { Toggle = true });
            yield return TitleGhostFrame(round, input: new MiniGameInput { Next = true });
            yield return TitleGhostFrame(round, input: new MiniGameInput { Buy = true });
            Assert.That((int)Field(round, "_propSpend"), Is.EqualTo(200));
            Assert.That(inventory.GetQuantity(6702), Is.EqualTo(props + 1));
            yield return TitleGhostFrame(round, input: new MiniGameInput { Cancel = true });
            Assert.That((bool)Field(round, "_confirmEditingExit"), Is.True, "The opening Cancel must not dismiss its own confirmation in the same frame.");
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(money - 550));
            yield return TitleGhostFrame(round, input: new MiniGameInput { Cancel = true });
            Assert.That((bool)Field(round, "_confirmEditingExit"), Is.True, "An early Cancel cannot consume the 600 ms choice window.");
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            Assert.That((bool)Field(round, "_confirmEditingExit"), Is.True, "An early Yes cannot refund or leave.");
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(money - 550));
            yield return ArmTitleGhostChoice(round);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Cancel = true });
            Assert.That((bool)Field(round, "_confirmEditingExit"), Is.False);
            Assert.That(GhostScreen(round).IsOpen, Is.True);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Cancel = true });
            Assert.That((bool)Field(round, "_confirmEditingExit"), Is.True);
            yield return ArmTitleGhostChoice(round);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            Assert.That(Get<MiniGameHost>().Current, Is.Null);
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(money - 200));
            Assert.That(inventory.GetQuantity(6702), Is.EqualTo(props + 1));
            Assert.That(TitleAchievementRules.HasTitle(Get<TitleAchievementManager>().Capture(), 27), Is.False);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleGhostFailureCancelLatchesOneFrameAndRetryNeedsAnExplicitChoice()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(2);
            yield return ReadyTitleGhost(round);
            Call(round, "Next");
            yield return TitleGhostFrame(round, input: new MiniGameInput { Cancel = true, AnyPressed = true });
            Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.RetryChoice),
                "Native failure opens RetryChoice immediately; the same Cancel must not also choose No.");
            Assert.That(Get<MiniGameHost>().Current, Is.SameAs(GhostScreen(round)));
            yield return TitleGhostFrame(round, input: new MiniGameInput { AnyPressed = true, Next = true, Direction = Vector2.up });
            Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.RetryChoice), "Arbitrary keys and directions cannot choose Yes.");
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.RetryChoice), "An early Yes must wait for the native choice gate.");
            yield return TitleGhostFrame(round, input: new MiniGameInput { Cancel = true });
            Assert.That(Get<MiniGameHost>().Current, Is.SameAs(GhostScreen(round)), "An early Cancel cannot leave RetryChoice.");
            yield return ArmTitleGhostChoice(round);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            Assert.That((bool)Field(round, "_editing"), Is.True);
            Assert.That((int)Field(round, "_level"), Is.EqualTo(2));
            Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.Playing));
            yield return TitleGhostFrame(round);
            Call(round, "Next");
            Call(round, "Finish", false);
            Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.RetryChoice));
            Assert.That(Get<MiniGameHost>().Current, Is.SameAs(GhostScreen(round)));
            yield return ArmTitleGhostChoice(round);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Alternate = true });
            Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.RetryChoice),
                "Tab/gamepad X is not the native dialog's No action, even after the choice is ready.");
            Assert.That(Get<MiniGameHost>().Current, Is.SameAs(GhostScreen(round)));
            yield return TitleGhostFrame(round, input: new MiniGameInput { Cancel = true });
            Assert.That(Get<MiniGameHost>().Current, Is.Null);
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(100000));
            Assert.That(Get<GameSettings>().Progress.GhostStartingLevel, Is.Zero);
            Assert.That(Get<TaskManager>().GetCompletedTaskIds(), Does.Not.Contain("041"));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleGhostLowerWinSeparatesCashFromExplicitContinueAndLeaveChoices()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            FinishTitleGhostFixture(round, true);
            yield return TitleGhostFrame(round, GhostHuntResultFlow.VictoryCameraSeconds);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            int money = Get<InventoryManager>().GetTotalMoney();
            Assert.That(money, Is.EqualTo(100000 + GhostResult(round).Reward));
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.ContinueChoice));
            yield return TitleGhostFrame(round, input: new MiniGameInput { AnyPressed = true, Previous = true });
            Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.ContinueChoice));
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.ContinueChoice), "An early Yes cannot start the next level.");
            yield return TitleGhostFrame(round, input: new MiniGameInput { Cancel = true });
            Assert.That(Get<MiniGameHost>().Current, Is.SameAs(GhostScreen(round)), "An early Cancel cannot leave ContinueChoice.");
            yield return ArmTitleGhostChoice(round);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            Assert.That((int)Field(round, "_level"), Is.EqualTo(1));
            Assert.That((bool)Field(round, "_editing"), Is.True);
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(money));
            Assert.That(TitleAchievementRules.HasTitle(Get<TitleAchievementManager>().Capture(), 27), Is.False);
            yield return TitleGhostFrame(round);
            Call(round, "Next");
            Call(round, "Finish", true);
            yield return TitleGhostFrame(round, GhostHuntResultFlow.VictoryCameraSeconds);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.ContinueChoice));
            yield return ArmTitleGhostChoice(round);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Cancel = true });
            Assert.That(Get<MiniGameHost>().Current, Is.Null);
            Assert.That(Get<GameSettings>().Progress.GhostStartingLevel, Is.EqualTo(2));
            Assert.That(Get<TaskManager>().GetCompletedTaskIds(), Does.Not.Contain("041"));
        }
    }
}
#endif
