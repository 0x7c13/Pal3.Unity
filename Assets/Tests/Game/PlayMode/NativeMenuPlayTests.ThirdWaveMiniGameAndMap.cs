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
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using GamePlay;
    using GameSystems.MiniGames;
    using GameSystems.WorldMap;
    using NUnit.Framework;
    using Scene;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;
#if PAL3
    using GameSystems.Team;
    using global::Pal3.Game.MiniGames;
    using global::Pal3.MiniGames;
#elif PAL3A
    using Core.DataReader.Scn;
    using global::Pal3.Game.MiniGames;
#endif

    public sealed partial class NativeMenuPlayTests
    {
#if PAL3
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator EncampResumeZeroDeltaPromptToWheelViaRealDriverKeepsSpinningAndSettlesOrdinarily()
        {
            yield return BootAndEnter();
            using var scope = new EncampNativeScope();
            var host = Get<MiniGameHost>();
            var progress = Get<PlayerProgressManager>();
            scope.SetOnlyMember(0);
            scope.Events.Clear();
            scope.Milliseconds = 1000;
            Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
            using var owner = new EncampNativeOwner(0);
            yield return Wait(() => host.Current is { IsReady: true }, "controlled encampment host is ready");
            MiniGameScreen screen = host.Current;
            var driver = screen.Canvas.GetComponent<MiniGameDriver>();
            Assert.That(driver, Is.Not.Null);
            driver.enabled = false;
            try
            {
                EncampRoundState state = EncampNativeSession(screen).State;
                Assert.That(state.Phase, Is.EqualTo(EncampPhase.Instructions));

                yield return null;
                EncampNativePress(EncampNativeButton(screen, "Read encampment instructions"), 730);
                driver.Pump(0.05f, Time.maximumDeltaTime);
                Assert.That(state.Phase, Is.EqualTo(EncampPhase.Prompt));

                driver.Pump(0.05f, Time.maximumDeltaTime); // Arms native 600ms admission timer.
                scope.Milliseconds += 601;
                driver.Pump(0.05f, Time.maximumDeltaTime);
                Assert.That(state.DialogAdmitted, Is.True);

                // Pause, ignore ticks while paused, resume, then confirm prompt before first resumed Pump (0f delta).
                driver.OnApplicationPause(true);
                driver.Pump(5f, Time.maximumDeltaTime);
                Assert.That(state.Phase, Is.EqualTo(EncampPhase.Prompt));

                driver.OnApplicationPause(false);
                yield return null;
                EncampNativePress(EncampNativeButton(screen, "Acknowledge encampment prompt"), 731);
                driver.Pump(8f, Time.maximumDeltaTime);

                Assert.That(state.Phase, Is.EqualTo(EncampPhase.Wheel),
                    "Zero-delta resumed frame entering Wheel must not immediately settle at 0%.");
                Assert.That(state.Speed, Is.Zero);
                Assert.That(state.PointerAngle, Is.Zero);
                Assert.That(state.SettlementCount, Is.Zero);
                Assert.That(scope.Events.Count(entry => entry == "loop.begin:wa033"), Is.EqualTo(1));
                Assert.That(scope.Events.Count(entry => entry == "loop.end:wa033"), Is.Zero);

                // Subsequent positive live step accelerates and rotates normally.
                driver.Pump(0.05f, Time.maximumDeltaTime);
                Assert.That(state.Phase, Is.EqualTo(EncampPhase.Wheel));
                Assert.That(state.Speed, Is.GreaterThan(0f));
                Assert.That(state.PointerAngle, Is.EqualTo(359f));
                Assert.That(state.SettlementCount, Is.Zero);

                for (int step = 0; step < 80 && state.PointerAngle > 150f; step++)
                {
                    driver.Pump(0.05f, Time.maximumDeltaTime);
                }

                Assert.That(state.Phase, Is.EqualTo(EncampPhase.Wheel));
                Assert.That(state.PointerAngle, Is.LessThanOrEqualTo(150f));

                yield return null;
                EncampNativePress(EncampNativeButton(screen, "Stop or continue encampment"), 732);
                for (int step = 0; step < 120 && state.Phase == EncampPhase.Wheel; step++)
                {
                    driver.Pump(0.05f, Time.maximumDeltaTime);
                }

                Assert.That(state.Phase, Is.EqualTo(EncampPhase.Result));
                Assert.That(state.Speed, Is.Zero);
                Assert.That(state.SettlementCount, Is.EqualTo(1));
                Assert.That(EncampRoundState.RecoveryPercent(360f - state.PointerAngle), Is.GreaterThan(0));
                Assert.That(scope.Events.Count(entry => entry == "loop.end:wa033"), Is.EqualTo(1));
                Assert.That(progress.GetCurrentAttributes(0)[0], Is.GreaterThan(1));
            }
            finally
            {
                screen.Dispose();
            }

            AssertQaAudioMuted();
        }
#elif PAL3A
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator GhostFixedTrapTriggersAtZeroClockRetainsTenSecondCooldownAndResetsOnRetry()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            try
            {
                yield return ReadyTitleGhost(round);
                object trap = GhostMechanicsList(round, "_fixed").Cast<object>()
                    .First(value => (int)((ScnObjectInfo)Field(value, "Info")).Type == 57);
                Vector3 contact = GhostMechanicsFixedPoint(round, trap);

                // Cold-start clock at 0 without overriding CompletedAt: fixed trap must trigger immediately.
                GhostMechanicsSet(round, "_absoluteClock", 0d);
                Assert.That((float)Field(trap, "CompletedAt"), Is.EqualTo(GhostHuntRound.FixedTrapReadyTimestamp));
                yield return null;
                GhostFixtureStartAndPark(round, contact);
                GhostMechanicsSet(round, "_position", contact);
                yield return TitleGhostFrame(round, 0f);
                Assert.That((double)Field(round, "_absoluteClock"), Is.Zero);
                Assert.That((bool)Field(trap, "Busy"), Is.True,
                    "Initial fixed trap must trigger immediately when absolute clock is 0.");

                for (int frame = 0; frame < 400 && (bool)Field(trap, "Busy"); frame++)
                {
                    yield return TitleGhostFrame(round, 0.05f);
                }

                Assert.That((bool)Field(trap, "Busy"), Is.False);
                float completedAt = (float)Field(trap, "CompletedAt");
                Assert.That(completedAt, Is.EqualTo((double)Field(round, "_absoluteClock")).Within(0.001));

                // Post-completion 10-second cooldown must still be enforced within the same round.
                GhostMechanicsPark(round, contact);
                GhostMechanicsSet(round, "_position", contact);
                yield return TitleGhostFrame(round, 9.5f);
                Assert.That((bool)Field(trap, "Busy"), Is.False,
                    "Fixed trap must remain on cooldown before 10s have elapsed since completion.");
                yield return TitleGhostFrame(round, 0.6f);
                Assert.That((bool)Field(trap, "Busy"), Is.True,
                    "Fixed trap must trigger again once 10s have elapsed since completion.");

                for (int frame = 0; frame < 400 && (bool)Field(trap, "Busy"); frame++)
                {
                    yield return TitleGhostFrame(round, 0.05f);
                }

                Assert.That((bool)Field(trap, "Busy"), Is.False);
                float secondCompletedAt = (float)Field(trap, "CompletedAt");
                Assert.That(secondCompletedAt, Is.EqualTo((double)Field(round, "_absoluteClock")).Within(0.001));

                // Retrying/restarting the round must restore immediate fixed-trap availability.
                Call(round, "Begin", 0);
                Assert.That((float)Field(trap, "CompletedAt"), Is.EqualTo(GhostHuntRound.FixedTrapReadyTimestamp));
                yield return null;
                GhostFixtureStartAndPark(round, contact);
                GhostMechanicsSet(round, "_position", contact);
                yield return TitleGhostFrame(round, 0.01f);
                Assert.That((double)Field(round, "_absoluteClock") - secondCompletedAt, Is.LessThan(10d));
                Assert.That((bool)Field(trap, "Busy"), Is.True,
                    "Retried round must clear prior fixed-trap completion cooldown.");
            }
            finally
            {
                GhostScreen(round).Dispose();
            }

            Assert.That(Get<MiniGameHost>().Current, Is.Null);
            AssertQaAudioMuted();
        }
#endif

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator WorldMapManualEntryHonorsControlAndInputLocksWhileScriptViewKeepsContract()
        {
            yield return BootAndEnter();
            var scene = Get<SceneManager>().GetCurrentScene();
            Assert.That(scene, Is.Not.Null);
            Assert.That(scene.GetSceneInfo().SceneType, Is.Not.EqualTo(SceneType.Maze));

            var map = Get<WorldMapManager>();
            var player = Get<PlayerActorManager>();
            var states = Get<GameStateManager>();
            var originalRegions = new Dictionary<int, int>(map.GetRegionEnablementInfo());
            int[] originalNewRegions = ((HashSet<int>)Field(map, "_newRegions")).ToArray();
            bool originalInput = player.IsPlayerInputEnabled();
#if PAL3
            bool originalSwordSkill = Get<GameSystems.Special.CraftingManager>().SwordSkillEnabled;
#endif
            Guid controlLocker = Guid.NewGuid();
            int region = WorldMapDefinition.Regions.First(entry => entry.Texture != null).Id;
            try
            {
                Pal3.Instance.Execute(new WorldMapEnableRegionCommand(region, 2));
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That(player.IsPlayerInputEnabled(), Is.True);
                Assert.That(player.IsPlayerActorControlEnabled(), Is.True);

#if PAL3
                Pal3.Instance.Execute(new FeatureEnableSwordSkillCommand(0));
                Assert.That(map.CanTravelFromCurrentScene(notify: false), Is.False);
                Assert.That(map.TryOpenForPlayer(), Is.False);
                Pal3.Instance.Execute(new ToggleWorldMapRequest());
                Assert.That(map.IsVisible(), Is.False);

                Pal3.Instance.Execute(new FeatureEnableSwordSkillCommand(1));
                Assert.That(map.CanTravelFromCurrentScene(notify: false), Is.True);
#endif

                // Non-maze player control lock blocks player-initiated map entry.
                player.AddControlLocker(controlLocker);
                Assert.That(player.IsPlayerActorControlEnabled(), Is.False);
                Assert.That(player.IsPlayerInputEnabled(), Is.True);
                Assert.That(map.CanTravelFromCurrentScene(notify: false), Is.False);
                Assert.That(map.TryOpenForPlayer(), Is.False);
                Pal3.Instance.Execute(new ToggleWorldMapRequest());
                Assert.That(map.IsVisible(), Is.False);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));

                // Script-forced world map view still opens while player control is locked.
                map.ShowScriptView();
                Assert.That(map.IsVisible(), Is.True);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.UI));
                map.CloseScriptView();
                Assert.That(map.IsVisible(), Is.False);
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);

                player.RemoveControlLocker(controlLocker);
                Assert.That(player.IsPlayerActorControlEnabled(), Is.True);

                // Disabled player input blocks player-initiated map entry.
                Pal3.Instance.Execute(new PlayerEnableInputCommand(0));
                Assert.That(player.IsPlayerInputEnabled(), Is.False);
                Assert.That(player.IsPlayerActorControlEnabled(), Is.True);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene),
                    "Disabling player input also hands state ownership to the cutscene.");
                Assert.That(map.CanTravelFromCurrentScene(notify: false), Is.False);
                Assert.That(map.TryOpenForPlayer(), Is.False);
                Pal3.Instance.Execute(new ToggleWorldMapRequest());
                Assert.That(map.IsVisible(), Is.False);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene));

                // Script-forced world map view still opens while player input is disabled.
                map.ShowScriptView();
                Assert.That(map.IsVisible(), Is.True);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.UI));
                map.CloseScriptView();
                Assert.That(map.IsVisible(), Is.False);
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);

                // Restoring both input and control re-enables manual open and toggle close.
                Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
                Assert.That(player.IsPlayerInputEnabled(), Is.True);
                Assert.That(player.IsPlayerActorControlEnabled(), Is.True);
                Assert.That(map.CanTravelFromCurrentScene(notify: false), Is.True);

                Pal3.Instance.Execute(new ToggleWorldMapRequest());
                Assert.That(map.IsVisible(), Is.True);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.UI));

                Pal3.Instance.Execute(new ToggleWorldMapRequest());
                Assert.That(map.IsVisible(), Is.False);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));

                Assert.That(map.TryOpenForPlayer(), Is.True);
                Assert.That(map.IsVisible(), Is.True);
                map.CloseScriptView();
                Assert.That(map.IsVisible(), Is.False);
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
            }
            finally
            {
                player.RemoveControlLocker(controlLocker);
                Pal3.Instance.Execute(new PlayerEnableInputCommand(originalInput ? 1 : 0));
                map.CloseScriptView();
                map.RestoreRegionEnablement(originalRegions);
                var restoredNewRegions = (HashSet<int>)Field(map, "_newRegions");
                restoredNewRegions.Clear();
                restoredNewRegions.UnionWith(originalNewRegions);
#if PAL3
                Pal3.Instance.Execute(new FeatureEnableSwordSkillCommand(originalSwordSkill ? 1 : 0));
#endif
                states.TryGoToState(GameState.Gameplay);
            }

            AssertQaAudioMuted();
        }
    }
}
