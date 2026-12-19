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
    using Core.Contract.Constants;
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

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator WorldMapLishushanAndCapitalBlockManualDepartureButKeepScriptViewAndOtherTowns()
        {
            yield return BootAndEnter();
            var map = Get<WorldMapManager>();
            Pal3.Instance.Execute(new WorldMapEnableRegionCommand(0, 2));
            Pal3.Instance.Execute(new WorldMapEnableRegionCommand(6, 1));
            Pal3.Instance.Execute(new WorldMapEnableRegionCommand(9, 1));

            void CheckBlocked(string city, string room, string message)
            {
                SceneStorageLoad(city, room);
                Assert.That(map.CanTravelFromCurrentScene(out bool restricted, notify: false), Is.False, room);
                Assert.That(restricted, Is.True, room);
                Pal3.Instance.Execute(new ToggleWorldMapRequest());
                Assert.That(map.IsVisible(), Is.False, room);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay), room);
                var native = Field(Get<UI.InformationManager>(), "_nativeInformation");
                var note = (TMPro.TextMeshProUGUI)Field(native, "_noteText");
                Assert.That(note.text, Is.EqualTo(message), room);
            }

            foreach (string room in new[] { "wb", "wn", "wnn02", "n", "ny" })
            {
                CheckBlocked("q04", room, "里蜀山不能御剑飞行");
            }

            foreach (string room in new[] { "q06", "q06y", "n01" })
            {
                CheckBlocked("q06", room, "京城不能御剑飞行");
            }

            CheckBlocked("q11", "q11", "此处不能御剑飞行");
            map.ShowScriptView();
            Assert.That(map.IsVisible(), Is.True);
            map.CloseScriptView();
            Assert.That(map.IsVisible(), Is.False);

            SceneStorageLoad("q03", "q03");
            Assert.That(map.TryOpenForPlayer(), Is.True);
            Assert.That(map.GetRegionEnablementInfo()[6], Is.EqualTo(1));
            Assert.That(map.GetRegionEnablementInfo()[9], Is.EqualTo(1));
            Pal3.Instance.Execute(new ToggleWorldMapRequest());
            Assert.That(map.IsVisible(), Is.False);
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator WorldMapHonorsNightScenesAndTemporaryStoryExitLocks()
        {
            yield return BootAndEnter();
            var map = Get<WorldMapManager>();
            var globals = Get<Script.IUserVariableStore<ushort, int>>();
            Pal3.Instance.Execute(new WorldMapEnableRegionCommand(0, 2));

            foreach (var (city, day, night, indoor) in new[]
            {
                ("q02", "y", "hy", "qn01y"),
                ("q07", "q07", "q07y", "n01y"),
                ("q10", "q10", "q10y", "n01y")
            })
            {
                foreach (string nightRoom in new[] { night, indoor })
                {
                    SceneStorageLoad(city, nightRoom);
                    Assert.That(map.TryOpenForPlayer(), Is.False, nightRoom);
                }

                SceneStorageLoad(city, day);
                Assert.That(map.TryOpenForPlayer(), Is.True, city);
                Pal3.Instance.Execute(new ToggleWorldMapRequest());
            }

            SceneStorageLoad("q02", "yy");
            Assert.That(map.TryOpenForPlayer(), Is.False);

            SceneStorageLoad("q02", "qn03");
            foreach (var (start, end) in new[] { (20900, 21200), (60400, 61100), (71500, 71600), (100400, 100700) })
            {
                globals.Set(ScriptConstants.MainStoryVariableId, start);
                Assert.That(map.CanTravelFromCurrentScene(notify: false), Is.False, start.ToString());
                globals.Set(ScriptConstants.MainStoryVariableId, end);
                Assert.That(map.CanTravelFromCurrentScene(notify: false), Is.True, end.ToString());
            }

            foreach (var (city, start, end) in new[] { ("q03", 30700, 30900), ("q05", 50600, 60100), ("q08", 90700, 91000) })
            {
                SceneStorageLoad(city, city);
                foreach (int story in new[] { start - 1, start, start + 100, end - 1, end })
                {
                    globals.Set(ScriptConstants.MainStoryVariableId, story);
                    bool allowed = story < start || story >= end;
                    Assert.That(map.CanTravelFromCurrentScene(out bool restricted, notify: false), Is.EqualTo(allowed), story.ToString());
                    Assert.That(restricted, Is.EqualTo(!allowed));
                }
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator WorldMapFirstShushanDepartureUnlocksOnlyAfterWenHuiDialogue()
        {
            yield return BootAndEnter();
            var map = Get<WorldMapManager>();
            var globals = Get<Script.IUserVariableStore<ushort, int>>();
            SceneStorageLoad("q02", "hh");
            var regions = map.GetRegionEnablementInfo();
            regions.Clear();

            globals.Set(ScriptConstants.MainStoryVariableId, 30100);
            Assert.That(map.TryOpenForPlayer(), Is.False);
            Assert.That(regions, Is.Empty);

            globals.Set(ScriptConstants.MainStoryVariableId, 30101);
            Assert.That(map.CanTravelFromCurrentScene(notify: false), Is.True);
            Assert.That(regions, Is.Empty);
            Assert.That(map.TryOpenForPlayer(), Is.True);
            Assert.That(regions.Keys, Is.EquivalentTo(new[] { 0, 1, 2, 4 }));
            Assert.That(regions.Values, Is.All.EqualTo(2));
            Pal3.Instance.Execute(new ToggleWorldMapRequest());
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator WorldMapManualDepartureFollowsTownExitScriptsWithoutMutatingQueries()
        {
            yield return BootAndEnter();
            var map = Get<WorldMapManager>();
            var globals = Get<Script.IUserVariableStore<ushort, int>>();
            var regions = map.GetRegionEnablementInfo();
            Pal3.Instance.Execute(new WorldMapEnableRegionCommand(2, 2));
            Pal3.Instance.Execute(new WorldMapEnableRegionCommand(14, 0));

            SceneStorageLoad("q10", "q10");
            globals.Set(ScriptConstants.MainStoryVariableId, 140300);
            Assert.That(map.CanTravelFromCurrentScene(notify: false), Is.True);
            Assert.That(regions[14], Is.Zero);
            Assert.That(map.TryOpenForPlayer(), Is.True);
            Assert.That(regions[14], Is.EqualTo(2));
            Pal3.Instance.Execute(new ToggleWorldMapRequest());

            SceneStorageLoad("q02", "qn03");
            globals.Set(ScriptConstants.MainStoryVariableId, 60700);
            Assert.That(map.TryOpenForPlayer(), Is.False);
            globals.Set(ScriptConstants.MainStoryVariableId, 61100);
            Assert.That(map.TryOpenForPlayer(), Is.True);
            foreach (int region in new[] { 0, 1, 2, 4 })
            {
                Assert.That(regions[region], Is.EqualTo(2));
            }
            Pal3.Instance.Execute(new ToggleWorldMapRequest());

            SceneStorageLoad("q02", "q");
            globals.Set(ScriptConstants.MainStoryVariableId, 180500);
            Assert.That(map.TryOpenForPlayer(), Is.True);
            Assert.That(regions[0], Is.Zero);
            Assert.That(regions[1], Is.Zero);
            Pal3.Instance.Execute(new ToggleWorldMapRequest());
            globals.Set(ScriptConstants.MainStoryVariableId, 180600);
            Assert.That(map.TryOpenForPlayer(), Is.True);
            Assert.That(regions[0], Is.EqualTo(2));
            Assert.That(regions[1], Is.EqualTo(2));
            Pal3.Instance.Execute(new ToggleWorldMapRequest());

            SceneStorageLoad("q05", "q05");
            globals.Set(ScriptConstants.MainStoryVariableId, 60100);
            Assert.That(map.CanTravelFromCurrentScene(notify: false), Is.True);
            Assert.That(regions[0], Is.EqualTo(2));
            Assert.That(map.TryOpenForPlayer(), Is.True);
            Assert.That(regions[0], Is.Zero);
            Assert.That(regions[1], Is.Zero);
            Pal3.Instance.Execute(new ToggleWorldMapRequest());
        }
#endif

        [UnityTest, Category("LocalGameData"), Timeout(240000)]
        public IEnumerator WorldMapMazeArrivalsAllowReturnOnlyAtUnlockedLandings()
        {
            yield return BootAndEnter();
            var map = Get<WorldMapManager>();
            var scripts = Get<Script.ScriptManager>();
            var globals = Get<Script.IUserVariableStore<ushort, int>>();
#if PAL3
            // First arrival at 150900 starts the mandatory reunion in M25.
            globals.Set(ScriptConstants.MainStoryVariableId, 151100);
            Pal3.Instance.Execute(new FeatureEnableSwordSkillCommand(1));
            int[] destinations = { 23, 30, 3, 4, 5, 8, 12, 14, 16, 17, 18, 24, 29, 32, 33 };
#elif PAL3A
            globals.Set(ScriptConstants.MainStoryVariableId, 61100);
            int[] destinations = { 1, 4, 8 };
#endif
            foreach (int region in destinations)
            {
                string city = WorldMapDefinition.Regions[region].City;
                Pal3.Instance.Execute(new WorldMapEnableRegionCommand(region, 2));
                Assert.That(scripts.AddScript((uint)(100 + region), true), Is.True);
                yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, city);
                var scene = Get<SceneManager>().GetCurrentScene();
                Assert.That(scene.GetSceneInfo().IsCity(city), Is.True, city);
                var movement = scene.GetActorGameEntity(Get<PlayerActorManager>().GetPlayerActorId())
                    .GetComponent<Actor.Controllers.ActorMovementController>();
                Vector2Int tile = movement.GetTilePosition();
                string landing = $"{city}/{scene.GetSceneInfo().SceneName} layer {movement.GetCurrentLayerIndex()} {tile}";
                TestContext.WriteLine(landing);
                var info = scene.GetSceneInfo();
                int floor = movement.GetCurrentLayerIndex();
                Assert.That(WorldMapDefinition.IsMazeLanding(region, info, floor, tile + Vector2Int.right * 3), Is.True, landing);
                Assert.That(WorldMapDefinition.IsMazeLanding(region, info, floor, tile + Vector2Int.right * 4), Is.False, landing);
                Assert.That(WorldMapDefinition.IsMazeLanding(region, info, 1 - floor, tile), Is.False, landing);
                info.SceneName = "2";
                Assert.That(WorldMapDefinition.IsMazeLanding(region, info, floor, tile), Is.False, landing);
                Assert.That(map.CanTravelFromCurrentScene(out bool restricted, notify: false), Is.True, landing);
                Assert.That(restricted, Is.False, landing);
                Pal3.Instance.Execute(new WorldMapEnableRegionCommand(region, 1));
                Assert.That(map.CanTravelFromCurrentScene(notify: false), Is.False, landing);
                Pal3.Instance.Execute(new WorldMapEnableRegionCommand(region, 2));
#if PAL3
                if (region is 4 or 14 or 33)
                {
                    globals.Set(ScriptConstants.MainStoryVariableId, region == 33 ? 150900 : 110899);
                    Assert.That(map.CanTravelFromCurrentScene(notify: false), Is.False, landing);
                    globals.Set(ScriptConstants.MainStoryVariableId, 151100);
                }
#elif PAL3A
                if (region == 8)
                {
                    globals.Set(ScriptConstants.MainStoryVariableId, 60099);
                    Assert.That(map.CanTravelFromCurrentScene(notify: false), Is.False);
                    globals.Set(ScriptConstants.MainStoryVariableId, 60100);
                    Assert.That(map.CanTravelFromCurrentScene(notify: false), Is.True);
                }
#endif
                var layer = scene.GetTilemap().GetLayer(movement.GetCurrentLayerIndex());
                int other = Array.FindIndex(layer.Tiles, t => t.DistanceToNearestObstacle > 1);
                Assert.That(other, Is.GreaterThanOrEqualTo(0));
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(Get<PlayerActorManager>().GetPlayerActorId(),
                    other % layer.Width, other / layer.Width));
                Assert.That(Vector2Int.Distance(tile, movement.GetTilePosition()), Is.GreaterThan(3f), landing);
                Assert.That(map.CanTravelFromCurrentScene(notify: false), Is.False, landing);
            }
        }

#if PAL3
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator SwordFlightReturnsToShushanAfterChangqingJoinsIncludingRestoredMazeSave()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            var globals = Get<Script.IUserVariableStore<ushort, int>>();
            globals.Set(ScriptConstants.MainStoryVariableId, 150200);
            Get<TeamManager>().AddActor(PlayerActorId.ChangQing);
            var scripts = Get<Script.ScriptManager>();
            var map = Get<WorldMapManager>();
            Pal3.Instance.Execute(new FeatureEnableSwordSkillCommand(1));
            Pal3.Instance.Execute(new FeatureEnableSwordPurifyingCommand(1));
            Pal3.Instance.Execute(new WorldMapEnableRegionCommand(28, 2));
            foreach (int region in new[] { 23, 30 })
            {
                Pal3.Instance.Execute(new WorldMapEnableRegionCommand(region, 2));
                Assert.That(scripts.AddScript((uint)(100 + region), true), Is.True);
                yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "maze arrival");
                if (region == 30)
                {
                    Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
                    yield return ObjectMovementRestore99();
                }
                Pal3.Instance.Execute(new FeatureEnableSwordSkillCommand(0));
                Assert.That(map.TryOpenForPlayer(), Is.False);
                Pal3.Instance.Execute(new FeatureEnableSwordSkillCommand(1));
                var menu = Get<Dev.MainMenu>();
                menu.ShowMenu();
                Call(menu, "ShowNativeSpecial", UI.NativeMenus.NativeMenuPage.Sword);
                yield return null;
                var flight = View().Content.GetComponentsInChildren<UnityEngine.UI.Button>()
                    .Single(button => button.name == "御剑飞行");
                Assert.That(flight.interactable, Is.True, WorldMapDefinition.Regions[region].City);
                yield return Activate(flight, "touch");
                Assert.That(map.IsVisible(), Is.True);
                Call(map, "Arrive", 28);
                yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "return to Shushan");
                Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("Q08", "Q08p"), Is.True);
                Assert.That(globals.Get(ScriptConstants.MainStoryVariableId), Is.EqualTo(150200));
            }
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
