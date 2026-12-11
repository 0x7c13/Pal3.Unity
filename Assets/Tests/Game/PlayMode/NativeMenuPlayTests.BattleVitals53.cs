// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using System.IO;
    using BattleEditor;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Data;
    using Dev;
    using GameSystems.Battle;
    using GameSystems.Team;
    using NUnit.Framework;
    using Script;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;
    using Model = global::Pal3.Battle;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator BattleVitalDisplayFormalOverlayUsesUiClockAndReusesPanelsAcrossBattleHosts()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var states = Get<GameStateManager>();
            var manager = Get<BattleManager>();
            var progress = Get<PlayerProgressManager>();
            var team = Get<TeamManager>();
            bool previousCombat = settings.IsTurnBasedCombatEnabled;
            bool previousAuto = settings.IsAutomaticCombatEnabled;
            var savedProgress = progress.CaptureProgress();
            var savedBattleProgress = manager.Progress.Capture();
            IReadOnlyList<PlayerActorId> initialTeam = team.GetActorsInTeam().ToList();
            Dictionary<PlayerActorId, ElementPosition> savedPositions = initialTeam.ToDictionary(x => x, team.GetFormationPosition);
            try
            {
                settings.IsTurnBasedCombatEnabled = true;
                settings.IsAutomaticCombatEnabled = false;
                settings.MusicVolume = settings.SfxVolume = 0f;
                PrepareRuntimeBattleField(states);
                ClearTeamMembers(team);
                team.AddActor(PlayerActorId.JingTian);
                Pal3.Instance.Execute(new ActorSetAttributeToFullCommand(0, (int)ActorAttributeType.Hp));
                var enemy = Get<GameResourceProvider>().GetCombatActorInfos().Values
                    .Where(x => x.Type != CombatActorType.MainActor && !string.IsNullOrEmpty(x.ModelId) && !x.ModelId.StartsWith("b", StringComparison.OrdinalIgnoreCase) && x.Id != 7366)
                    .OrderBy(x => x.Id).First();
                manager.VitalDisplay.Clear();
                Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemy.Id, 0, 0, 0, 0, 0));
                MuteRuntimeBattleAudio(manager);
                Model.BattleSession session = manager.Session;
                Assert.That(session, Is.Not.Null);
                session.SetAutomatic(Model.BattleSide.Ally, false);
                session.SetAutomatic(Model.BattleSide.Enemy, false);
                var overlay = (BattleGameOverlay)Field(manager, "_overlay");
                var hud = (BattleHudView)Field(overlay, "_hud");
                var state = (BattleHudVitalDisplay)Field(hud, "_vitalDisplay");
                Assert.That(state, Is.SameAs(manager.VitalDisplay));
                Model.BattleActorSnapshot ally = session.Actors.First(x => x.Side == Model.BattleSide.Ally);
                Assert.That(state.Get(ally.Id, 0).Pixels, Is.Zero, "The isolated first host must exercise its real zero-to-target ramp.");
                var gateSamples = new List<string>();
                string Gates()
                {
                    var shown = state.Get(ally.Id, 0);
                    var current = session.Actors.FirstOrDefault(x => x.Id == ally.Id);
                    return $"frame={Time.frameCount} focus={Application.isFocused} runBg={Application.runInBackground} active={overlay.gameObject.activeInHierarchy} enabled={overlay.isActiveAndEnabled} " +
                        $"present={manager.CanPresent} input={manager.CanAcceptInput} state={states.GetCurrentState()} debug={states.IsDebugging} " +
                        $"status={session.Status} modal={session.IsModalPresentation} variant={session.Variant} " +
                        $"hp={current?.Hp}/{current?.MaxHp} pixels={shown?.Pixels} target={shown?.Target} max={shown?.Maximum} " +
                        $"displayVisible={Field(state, "_visible")} ownerMatches={ReferenceEquals(Field(state, "_owner"), session)} " +
                        $"overlayManagerMatches={ReferenceEquals(Field(overlay, "_manager"), manager)} dt={Time.unscaledDeltaTime} timeScale={Time.timeScale}";
                }
                gateSamples.Add("before: " + Gates());
                double deadline = Time.realtimeSinceStartupAsDouble + 8;
                int observedFrames = 0;
                while (Math.Abs(state.Get(ally.Id, 0).Pixels - state.Get(ally.Id, 0).Target) > .0001f && Time.realtimeSinceStartupAsDouble < deadline)
                {
                    yield return null;
                    if (++observedFrames % 60 == 0)
                        gateSamples.Add(Gates());
                }
                gateSamples.Add("after: " + Gates());
                string diagnostics = string.Join("\n", gateSamples);
                string output = Environment.GetEnvironmentVariable("PAL3_TEST_ARTIFACTS");
                if (!string.IsNullOrEmpty(output))
                {
                    Directory.CreateDirectory(output);
                    File.WriteAllText(Path.Combine(output, "PAL3-53-overlay-gates.txt"), diagnostics);
                }
                NativeVitalProgress hp = state.Get(ally.Id, 0);
                Assert.That(hp.Pixels, Is.EqualTo(hp.Target).Within(.0001f), "Actual enabled overlay Update must advance its HUD without an IMGUI repaint.\n" + diagnostics);
                Assert.That(hp.Target, Is.EqualTo(76f).Within(.0001f));
                var liveActors = (IDictionary)Field(session, "_byId");
                SetFormationTestControllerReady(session, liveActors, ally.Id);
                session.Step();
                Assert.That(session.WaitingActor, Is.EqualTo(ally.Id));
                float waitingGauge = session.Actors.First(x => x.Id == ally.Id).Gauge;
                object live = liveActors[ally.Id];
                live.GetType().GetField("Hp", Members).SetValue(live, Math.Max(1, ally.MaxHp / 4));
                float originalPixels = hp.Pixels;
                float elapsed = 0;
                for (int i = 0; i < 5 && hp.Pixels == originalPixels; i++)
                {
                    yield return null;
                    elapsed += Time.unscaledDeltaTime;
                }
                Assert.That(session.Actors.First(x => x.Id == ally.Id).Hp, Is.EqualTo(Math.Max(1, ally.MaxHp / 4)));
                Assert.That(hp.Pixels, Is.LessThan(originalPixels));
                Assert.That(hp.Value, Is.GreaterThan(Math.Max(1, ally.MaxHp / 4)), "Display must lag the already committed logical value.");
                Assert.That(originalPixels - hp.Pixels, Is.LessThanOrEqualTo(108f * elapsed + .01f));
                Assert.That(session.WaitingActor, Is.EqualTo(ally.Id), "UI movement must continue while an ally still owns input.");
                Assert.That(session.Actors.First(x => x.Id == ally.Id).Gauge, Is.EqualTo(waitingGauge), "Do not require stage ticks to freeze; the waiting ATB gauge is the independent domain.");
                float frozen = hp.Pixels;
                Call(overlay, "OnApplicationPause", true);
                yield return null;
                Assert.That(hp.Pixels, Is.EqualTo(frozen), "The real host pause gate stops display updates.");
                Call(overlay, "OnApplicationPause", false);
                hud.AdvanceVitalDisplay(session, 100f, true);
                Assert.That(hp.Pixels, Is.EqualTo(frozen), "Resume must discard an OS-suspend delta before any new display step.");
                Call(overlay, "OnApplicationFocus", false);
                Call(overlay, "OnApplicationFocus", true);
                hud.AdvanceVitalDisplay(session, 100f, true);
                Assert.That(hp.Pixels, Is.EqualTo(frozen), "A focus event without an intervening Update must also discard the gap.");

                BattleGameOverlay firstOverlay = overlay;
                Call(Get<BattleCoordinator>(), "CancelActiveBattle", true, false);
                Assert.That(state.Get(ally.Id, 0), Is.Null, "Exited host must release its session/actor references.");
                float retained = hp.Pixels;
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
                Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemy.Id, 0, 0, 0, 0, 0));
                MuteRuntimeBattleAudio(manager);
                var nextSession = manager.Session;
                Assert.That(nextSession, Is.Not.Null.And.Not.SameAs(session));
                nextSession.SetAutomatic(Model.BattleSide.Ally, false);
                nextSession.SetAutomatic(Model.BattleSide.Enemy, false);
                var nextOverlay = (BattleGameOverlay)Field(manager, "_overlay");
                var nextHud = (BattleHudView)Field(nextOverlay, "_hud");
                string nextAlly = nextSession.Actors.First(x => x.Side == Model.BattleSide.Ally).Id;
                Assert.That(nextOverlay, Is.Not.SameAs(firstOverlay));
                Assert.That(Field(nextHud, "_vitalDisplay"), Is.SameAs(state));
                Assert.That(state.Get(nextAlly, 0).Pixels, Is.EqualTo(retained), "The actual second battle host must retain the native panel pixels.");
                nextHud.AdvanceVitalDisplay(nextSession, 0f, true);
                Assert.That(Field(state, "_visible"), Is.True);
                // Old GameObject destruction is deferred until frame end. Its
                // events and eventual OnDestroy must not steal the new owner.
                Call(firstOverlay, "OnApplicationPause", true);
                Call(firstOverlay, "OnApplicationFocus", false);
                Call(firstOverlay, "OnDisable");
                Assert.That(Field(state, "_owner"), Is.SameAs(nextSession));
                Assert.That(Field(state, "_visible"), Is.True, "Old host events must not suspend the replacement host's display.");
                yield return null;
                Assert.That(firstOverlay == null, Is.True, "The first host must really have completed its deferred destruction.");
                Assert.That(Field(state, "_owner"), Is.SameAs(nextSession));
                Assert.That(state.Get(nextAlly, 0), Is.Not.Null);
                Get<BattleCoordinator>().Execute(new ResetGameStateCommand());
                Assert.That(manager.Session, Is.Null);
                Assert.That(((IList)Field(state, "_panels")).Count, Is.Zero, "Actual ResetGameState must clear retained native panels.");
                Assert.That(Field(state, "_owner"), Is.Null);
            }
            finally
            {
                Call(Get<BattleCoordinator>(), "CancelActiveBattle", true, false);
                manager.ExitBattle();
                Call(Get<ScriptManager>(), "ClearScripts");
                Get<MainMenu>().HideMenu();
                RestoreTeamState(team, initialTeam, savedPositions);
                progress.RestoreProgress(savedProgress);
                manager.Progress.Restore(savedBattleProgress, recalculateAttributes: false);
                settings.IsTurnBasedCombatEnabled = previousCombat;
                settings.IsAutomaticCombatEnabled = previousAuto;
                settings.MusicVolume = settings.SfxVolume = 0f;
                states.TryGoToState(GameState.Gameplay);
                AudioListener.pause = true;
                AudioListener.volume = 0f;
            }
        }
    }
}
#endif
