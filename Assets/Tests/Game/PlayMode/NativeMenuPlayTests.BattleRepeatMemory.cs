// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Data;
    using GameSystems.Battle;
    using GameSystems.Team;
    using NUnit.Framework;
    using Script;
    using Settings;
    using State;
    using UnityEngine.TestTools;
    using Model = global::Pal3.Battle;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator RepeatKeepsTheAcceptedMagicAcrossRealEncounterExitAndNewGameClearsIt()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var states = Get<GameStateManager>();
            var coordinator = Get<BattleCoordinator>();
            var manager = Get<BattleManager>();
            var progress = Get<PlayerProgressManager>();
            var saved = progress.CaptureProgress();
            bool previousCombat = settings.IsTurnBasedCombatEnabled;
            bool previousAuto = settings.IsAutomaticCombatEnabled;
            settings.IsTurnBasedCombatEnabled = true;
            settings.IsAutomaticCombatEnabled = false;
            try
            {
                uint enemyId = PrepareRuntimeBattleField(states);
#if PAL3
                const PlayerActorId primary = PlayerActorId.JingTian;
#elif PAL3A
                const PlayerActorId primary = PlayerActorId.NanGongHuang;
#endif
                var skill = Get<GameResourceProvider>().GetSkillInfos().Values
                    .Where(s => s.Type == SkillType.DamageMagic && s.ElementAttributes.Count == 1 &&
                        s.ApplicableActors.Contains(primary) && s.TargetRangeType == TargetRangeType.EnemyPartySingle &&
                        s.SpecialSkillId == 0 && s.SpecialConsumeType < 0 && s.SpConsumeValue == 0)
                    .OrderBy(s => s.MpConsumeValue).ThenBy(s => s.Id).First();
                Pal3.Instance.Execute(new ActorAddSkillCommand((int)primary, (int)skill.Id));
                Pal3.Instance.Execute(new ActorSetAttributeToFullCommand((int)primary, (int)ActorAttributeType.Mp));
                var prepared = progress.CaptureProgress();
                prepared[(int)primary].Level = 50;
                progress.RestoreProgress(prepared);
                Pal3.Instance.Execute(new ActorSetAttributeToFullCommand((int)primary, (int)ActorAttributeType.Mp));
                for (int encounter = 0; encounter < 2; encounter++)
                {
                    Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemyId, 0, 0, 0, 0, 0));
                    MuteRuntimeBattleAudio(manager);
                    var session = manager.Session;
                    WaitForPrimaryRepeatController(session, "party:1");
                    Assert.That(session.Submit("party:1", Model.BattleAction.Defend), Is.True);
                    WaitForPrimaryRepeatController(session);
                    Assert.That(session.Submit(new Model.BattleCommand("party:0", Model.BattleAction.Skill, "enemy:0", (int)skill.Id)), Is.True);
                    for (int step = 0; step < 6000 && session.Status == Model.BattleSessionStatus.Running; step++)
                    {
                        if (session.WaitingActor is { } waiting)
                        {
                            if (waiting == "party:0")
                                Assert.That(session.Submit(new Model.BattleCommand(waiting, Model.BattleAction.Skill, "enemy:0", (int)skill.Id)), Is.True);
                            else
                                session.Submit(waiting, Model.BattleAction.Defend);
                        }
                        session.Step();
                    }
                    Assert.That(session.Status, Is.EqualTo(Model.BattleSessionStatus.Completed));
                    Assert.That(session.Result.Winner, Is.EqualTo(Model.BattleSide.Ally));
                    for (int frame = 0; frame < 600 && coordinator.HasActiveBattle; frame++)
                    {
                        manager.Update(1f / 30f);
                        if (manager.Results is { Completed: false })
                            manager.SkipResultStep();
                    }
                    Assert.That(coordinator.HasActiveBattle, Is.False);
                    manager.ExitBattle(); // An idempotent second exit must not erase the last command.
                    Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                    Get<TeamManager>().RemoveActor((PlayerActorId)1);
                    Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemyId, 0, 0, 0, 0, 0));
                    MuteRuntimeBattleAudio(manager);
                    session = manager.Session;
                    WaitForPrimaryRepeatController(session);
                    Assert.That(session.RequestAiRepeat("party:0"), Is.True);
                    Model.BattleInput repeated = session.Inputs.Last(input => input.Kind == Model.BattleInputKind.Command);
                    Assert.That(repeated.Action, Is.EqualTo(Model.BattleAction.Skill));
                    Assert.That(repeated.AbilityId, Is.EqualTo((int)skill.Id));
                    Assert.That(repeated.Target, Is.EqualTo("enemy:0"));
                    Call(coordinator, "CancelActiveBattle", true, false);
                    states.TryGoToState(GameState.Gameplay);
                    Get<TeamManager>().AddActor((PlayerActorId)1);
                    Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemyId, 0, 0, 0, 0, 0));
                    MuteRuntimeBattleAudio(manager);
                    WaitForPrimaryRepeatController(manager.Session, "party:1");
                    Assert.That(manager.Session.RequestAiRepeat("party:1"), Is.True);
                    Assert.That(manager.Session.Inputs.Last(input => input.Kind == Model.BattleInputKind.Command).Action,
                        Is.EqualTo(Model.BattleAction.Defend), "A character absent from an intervening encounter retains its own command.");
                    Call(coordinator, "CancelActiveBattle", true, false);
                    states.TryGoToState(GameState.Gameplay);
                }
                // ResetGameState takes the same battle-progress restore path as a new game.
                Pal3.Instance.Execute(new ResetGameStateCommand());
                uint freshEnemy = PrepareRuntimeBattleField(states);
                Pal3.Instance.Execute(new ActorAddSkillCommand((int)primary, (int)skill.Id));
                Pal3.Instance.Execute(new ActorSetAttributeToFullCommand((int)primary, (int)ActorAttributeType.Mp));
                Pal3.Instance.Execute(new CombatEnterBossFightCommand(freshEnemy, 0, 0, 0, 0, 0));
                MuteRuntimeBattleAudio(manager);
                WaitForPrimaryRepeatController(manager.Session);
                Assert.That(manager.Session.RequestAiRepeat("party:0"), Is.True);
                Assert.That(manager.Session.Inputs.Last(input => input.Kind == Model.BattleInputKind.Command).Action,
                    Is.EqualTo(Model.BattleAction.Attack));
            }
            finally
            {
                Call(coordinator, "CancelActiveBattle", true, false);
                manager.ExitBattle();
                Call(Get<ScriptManager>(), "ClearScripts");
                progress.RestoreProgress(saved);
                settings.IsTurnBasedCombatEnabled = previousCombat;
                settings.IsAutomaticCombatEnabled = previousAuto;
                states.TryGoToState(GameState.Gameplay);
            }
            AssertQaAudioMuted();
        }

        private static void WaitForPrimaryRepeatController(Model.BattleSession session, string controller = "party:0")
        {
            session.SetAutomatic(Model.BattleSide.Ally, false);
            session.SetAutomatic(Model.BattleSide.Enemy, false);
            for (int step = 0; step < 5000 && session.WaitingActor != controller; step++)
            {
                if (session.WaitingActor is { } waiting)
                    session.Submit(waiting, Model.BattleAction.Defend);
                session.Step();
            }
            Assert.That(session.WaitingActor, Is.EqualTo(controller));
        }
    }
}
