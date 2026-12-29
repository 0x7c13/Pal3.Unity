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
    using UnityEngine.UIElements;
    using BattleEditor;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Data;
    using UI;
    using GameSystems.Battle;
    using GameSystems.Team;
    using NUnit.Framework;
    using Script;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;
    using Model = global::Pal3.Battle;

    public sealed partial class BattlePlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator BattleToolkitVitalsFollowHealthAndReleasePanelsAcrossBattleHosts()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var states = Get<GameStateManager>();
            var manager = Get<BattleManager>();
            var progress = Get<PlayerProgressManager>();
            var team = Get<TeamManager>();
            bool previousCombat = settings.IsTurnBasedCombatEnabled;
            var savedProgress = progress.CaptureProgress();
            var savedBattleProgress = manager.Progress.Capture();
            IReadOnlyList<PlayerActorId> initialTeam = team.GetActorsInTeam().ToList();
            Dictionary<PlayerActorId, ElementPosition> savedPositions = initialTeam.ToDictionary(x => x, team.GetFormationPosition);
            try
            {
                settings.IsTurnBasedCombatEnabled = true;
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
                Assert.That(hud.ToolkitActive, Is.True);
                var ally = session.Actors.First(x => x.Side == Model.BattleSide.Ally);
                var canvas = (VisualElement)Field(Field(hud, "_sheet"), "_canvas");

                VisualElement FindVital(VisualElement panel, string type) =>
                    panel.childCount == 0 ? null : panel[0].Children().FirstOrDefault(child => child.GetType().Name == type);

                double deadline = Time.realtimeSinceStartupAsDouble + 8;
                while (FindVital(canvas, "VitalBar") == null && Time.realtimeSinceStartupAsDouble < deadline)
                    yield return null;
                Assert.That(canvas.panel, Is.Not.Null);
                var hp = FindVital(canvas, "VitalBar");
                Assert.That(hp, Is.Not.Null);
                Assert.That(Field(hp, "_actor"), Is.EqualTo(ally.Id));
                Assert.That(Field(hp, "_slot"), Is.EqualTo(0));
                Assert.That(Field(hp, "_fill"), Is.EqualTo(1f));
                Assert.That(Field(FindVital(canvas, "VitalDigits"), "Value"), Is.EqualTo(ally.Hp));
                var liveActors = (IDictionary)Field(session, "_byId");
                SetFormationTestControllerReady(session, liveActors, ally.Id);
                session.Step();
                Assert.That(session.WaitingActor, Is.EqualTo(ally.Id));
                float waitingGauge = session.Actors.First(x => x.Id == ally.Id).Gauge;
                object live = liveActors[ally.Id];
                int damaged = Math.Max(1, ally.MaxHp / 4);
                live.GetType().GetField("Hp", Members).SetValue(live, damaged);
                Call(session, "MarkStateChanged");
                float ratio = damaged / (float)ally.MaxHp;
                deadline = Time.realtimeSinceStartupAsDouble + 2;
                while ((float)Field(hp, "_front") != ratio && Time.realtimeSinceStartupAsDouble < deadline)
                    yield return null;
                Assert.That(Field(FindVital(canvas, "VitalDigits"), "Value"), Is.EqualTo(damaged));
                Assert.That(Field(hp, "_fill"), Is.EqualTo(ratio).Within(.0001f));
                Assert.That(Field(hp, "_front"), Is.EqualTo(ratio).Within(.0001f));
                Assert.That(session.WaitingActor, Is.EqualTo(ally.Id));
                Assert.That(session.Actors.First(x => x.Id == ally.Id).Gauge, Is.EqualTo(waitingGauge));

                BattleGameOverlay firstOverlay = overlay;
                Call(Get<BattleCoordinator>(), "CancelActiveBattle", true, false);
                Assert.That(canvas.panel, Is.Null);
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
                Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemy.Id, 0, 0, 0, 0, 0));
                MuteRuntimeBattleAudio(manager);
                var nextSession = manager.Session;
                Assert.That(nextSession, Is.Not.Null.And.Not.SameAs(session));
                nextSession.SetAutomatic(Model.BattleSide.Ally, false);
                nextSession.SetAutomatic(Model.BattleSide.Enemy, false);
                var nextOverlay = (BattleGameOverlay)Field(manager, "_overlay");
                var nextHud = (BattleHudView)Field(nextOverlay, "_hud");
                Assert.That(nextOverlay, Is.Not.SameAs(firstOverlay));
                var nextCanvas = (VisualElement)Field(Field(nextHud, "_sheet"), "_canvas");
                Assert.That(nextCanvas, Is.Not.SameAs(canvas));
                Call(firstOverlay, "OnApplicationPause", true);
                Call(firstOverlay, "OnApplicationFocus", false);
                Call(firstOverlay, "OnDisable");
                yield return null;
                Assert.That(firstOverlay == null, Is.True);
                Assert.That(nextCanvas.panel, Is.Not.Null);
                Assert.That(manager.Session, Is.SameAs(nextSession));
                Get<BattleCoordinator>().Execute(new ResetGameStateCommand());
                Assert.That(manager.Session, Is.Null);
                Assert.That(nextCanvas.panel, Is.Null);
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
                settings.MusicVolume = settings.SfxVolume = 0f;
                states.TryGoToState(GameState.Gameplay);
                AudioListener.pause = true;
                AudioListener.volume = 0f;
            }
        }
    }
}
#endif
