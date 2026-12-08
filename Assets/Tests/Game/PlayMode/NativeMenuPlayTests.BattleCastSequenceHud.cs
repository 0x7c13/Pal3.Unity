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
    using System.Reflection;
    using BattleEditor;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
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
        public IEnumerator CastingPortraitStaysInSecondSlotDuringDodgeAndHurtOnRealBattleHud()
        {
#if !UNITY_EDITOR
            Assert.Ignore("Requires Unity Editor detached IMGUI harness for batchmode PlayMode HUD readback.");
            yield break;
#else
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var states = Get<GameStateManager>();
            var coordinator = Get<BattleCoordinator>();
            var manager = Get<BattleManager>();
            var progress = Get<PlayerProgressManager>();
            var resources = Get<GameResourceProvider>();

            bool previousCombat = settings.IsTurnBasedCombatEnabled;
            bool previousAuto = settings.IsAutomaticCombatEnabled;
            Dictionary<int, PlayerProgressManager.ActorProgress> savedProgress = progress.CaptureProgress();

            settings.MusicVolume = 0f;
            settings.SfxVolume = 0f;
            settings.IsTurnBasedCombatEnabled = true;
            settings.IsAutomaticCombatEnabled = false;

            try
            {
                PrepareRuntimeBattleField(states);
                IDictionary<int, CombatActorInfo> actorsInfo = resources.GetCombatActorInfos();
                IDictionary<int, SkillInfo> skillsInfo = resources.GetSkillInfos();

                CombatActorInfo enemyInfo = actorsInfo.Values
                    .Where(info => info.Type != CombatActorType.MainActor &&
                        !string.IsNullOrEmpty(info.ModelId) &&
                        !info.ModelId.StartsWith("b", StringComparison.OrdinalIgnoreCase) &&
                        info.Id != 7366 &&
                        skillsInfo.TryGetValue((int)info.NormalAttackModeId, out SkillInfo mode) &&
                        mode.TargetRangeType is TargetRangeType.FirstPartySingle or TargetRangeType.EnemyPartySingle &&
                        mode.CombatStateImpactTypes.Count == 0 &&
                        mode.SpecialSkillId == 0)
                    .OrderBy(info => info.Id)
                    .First();

#if PAL3
                const PlayerActorId primaryActor = PlayerActorId.JingTian;
#elif PAL3A
                const PlayerActorId primaryActor = PlayerActorId.NanGongHuang;
#endif
                SkillInfo magicSkill = skillsInfo.Values
                    .Where(skill => skill.Type == SkillType.DamageMagic &&
                        skill.ElementAttributes.Count == 1 &&
                        skill.ApplicableActors.Contains(primaryActor) &&
                        skill.TargetRangeType is TargetRangeType.EnemyPartySingle or TargetRangeType.EnemyPartyAll &&
                        skill.SpecialSkillId == 0 &&
                        skill.SpecialConsumeType < 0 &&
                        skill.SpConsumeValue == 0)
                    .OrderBy(skill => skill.MpConsumeValue)
                    .ThenBy(skill => skill.Id)
                    .First();

                Pal3.Instance.Execute(new ActorAddSkillCommand((int)primaryActor, (int)magicSkill.Id));
                Pal3.Instance.Execute(new ActorSetAttributeToFullCommand((int)primaryActor, (int)ActorAttributeType.Hp));
                Pal3.Instance.Execute(new ActorSetAttributeToFullCommand((int)primaryActor, (int)ActorAttributeType.Sp));
                Pal3.Instance.Execute(new ActorSetAttributeToFullCommand((int)primaryActor, (int)ActorAttributeType.Mp));

                Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemyInfo.Id, 0, 0, 0, 0, 0));
                Assert.That(coordinator.HasActiveBattle, Is.True);
                Assert.That(manager.Session, Is.Not.Null);
                MuteRuntimeBattleAudio(manager);

                Model.BattleSession session = manager.Session;
                session.SetAutomatic(Model.BattleSide.Ally, false);
                session.SetAutomatic(Model.BattleSide.Enemy, false);

                string primaryActorBattleId = session.Actors
                    .First(actor => actor.Side == Model.BattleSide.Ally &&
                        BattleData.PlayerIdentity(actor.ActorId) == (int)primaryActor).Id;
                string enemyId = session.Actors
                    .First(actor => actor.Side == Model.BattleSide.Enemy && actor.ActorId == enemyInfo.Id).Id;

                var liveById = (IDictionary)Field(session, "_byId");
                object primaryLive = liveById[primaryActorBattleId];
                object enemyLive = liveById[enemyId];

                int[] primaryAttributes = (int[])Field(primaryLive, "Attributes");
                int[] enemyAttributes = (int[])Field(enemyLive, "Attributes");
                int requiredMp = Math.Max(primaryAttributes[2], magicSkill.MpConsumeValue * 4 + 100);
                primaryAttributes[0] = Math.Max(primaryAttributes[0], 500);
                primaryAttributes[2] = requiredMp;
                primaryAttributes[4] = 9999; // High defense guarantees enemy physical MISS -> Dodging during cast.
                primaryAttributes[5] = 1; // Slow natural casting speed so Dodge and Hurt land in mid second slot.
                primaryLive.GetType().GetField("Hp", Members).SetValue(primaryLive, primaryAttributes[0]);
                primaryLive.GetType().GetField("Mp", Members).SetValue(primaryLive, requiredMp);

                enemyAttributes[0] = Math.Max(enemyAttributes[0], 3000);
                enemyAttributes[3] = 1;
                enemyAttributes[5] = 1;
                enemyLive.GetType().GetField("Hp", Members).SetValue(enemyLive, enemyAttributes[0]);

                var primarySkills = (List<Model.BattleSkill>)Field(primaryLive, "Skills");
                Model.BattleSkill liveMagic = primarySkills.FirstOrDefault(skill => skill.Id == (int)magicSkill.Id);
                Assert.That(liveMagic, Is.Not.Null, $"Primary actor must have skill {magicSkill.Id} in session.");
                liveMagic.Level = 1;
                liveMagic.Mastered = true;

                // Park all other actors at gauge 0 so only primary and enemy drive the deterministic cast timeline.
                foreach (Model.BattleActorSnapshot actor in session.Actors)
                {
                    object live = liveById[actor.Id];
                    live.GetType().GetField("Gauge", Members).SetValue(live, actor.Id == primaryActorBattleId ? Model.BattleSession.FullGauge : 0);
                    live.GetType().GetField("Ready", Members).SetValue(live, actor.Id == primaryActorBattleId);
                    live.GetType().GetField("Rounds", Members).SetValue(live, 0);
                    live.GetType().GetField("ProcessedRounds", Members).SetValue(live, 0);
                }

                var overlay = (BattleGameOverlay)Field(manager, "_overlay");
                var hud = (BattleHudView)Field(overlay, "_hud");
                var preview = (BattlePreview)Field(manager, "_view");
                var animations = (BattleAnimationCatalog)Field(manager, "_animations");
                Assert.That(overlay, Is.Not.Null);
                Assert.That(hud, Is.Not.Null);
                Assert.That(preview, Is.Not.Null);
                Assert.That(animations, Is.Not.Null);

                Vector2 screenSize = new(Screen.width, Screen.height);
                using var gui = new RuntimePersistentGuiHarness(() =>
                {
                    if (overlay != null && overlay.enabled)
                        Call(overlay, "OnGUI");
                });

                // Settle one live Unity frame while primary holds manual control (gauges paused).
                Assert.That(session.WaitingActor, Is.EqualTo(primaryActorBattleId));
                yield return null;
                Call(overlay, "LateUpdate");
                gui.Paint(screenSize);
                if (!Application.isFocused)
                    hud.SetInputFocus(true);

                // Start proficiency-1 magic cast and confirm zero second slot immediately after submit.
                Assert.That(session.Submit(new Model.BattleCommand(primaryActorBattleId, Model.BattleAction.Skill, enemyId, (int)magicSkill.Id)), Is.True);
                Model.BattleActorSnapshot castStart = session.Actors.Single(actor => actor.Id == primaryActorBattleId);
                Assert.That((castStart.Gauge, castStart.CastGauge, castStart.CastSlotActive),
                    Is.EqualTo((Model.BattleSession.FullGauge, 0, true)));

                // Advance cast to ~20% of slot 2 before launching enemy attack so MISS/Dodging and Hurt both land in mid slot 2.
                for (int step = 0; step < 120 && session.Actors.Single(actor => actor.Id == primaryActorBattleId).CastGauge < Model.BattleSession.FullCastGauge / 5; step++)
                {
                    session.Step();
                }

                // Launch enemy physical attack that will MISS (Dodging) without interrupting casting.
                enemyLive.GetType().GetField("Gauge", Members).SetValue(enemyLive, Model.BattleSession.FullGauge);
                enemyLive.GetType().GetField("Ready", Members).SetValue(enemyLive, true);
                enemyLive.GetType().GetField("Rounds", Members).SetValue(enemyLive, 0);
                enemyLive.GetType().GetField("ProcessedRounds", Members).SetValue(enemyLive, 0);
                Assert.That(session.Submit(new Model.BattleCommand(enemyId, Model.BattleAction.Attack, primaryActorBattleId)), Is.True);

                int dodgeStepCount = 0;
                for (int step = 0; step < 160; step++)
                {
                    session.Step();
                    Model.BattleActorSnapshot current = session.Actors.Single(actor => actor.Id == primaryActorBattleId);
                    Assert.That(current.CastSlotActive, Is.True, "Missed enemy attack must not interrupt casting or drop slot 2.");
                    if (current.Pose == Model.BattlePose.Dodging)
                    {
                        dodgeStepCount++;
                        break;
                    }
                }

                Assert.That(dodgeStepCount, Is.GreaterThan(0), "Expected real enemy physical MISS to enter BattlePose.Dodging during casting.");
                Assert.That(session.Events.Any(entry => entry.Kind == Model.BattleEventKind.Miss && entry.Target == primaryActorBattleId), Is.True);
                Assert.That(session.Events.Any(entry => entry.Kind is Model.BattleEventKind.Cancelled or Model.BattleEventKind.Interrupted &&
                    entry.Source == primaryActorBattleId), Is.False, "Normal MISS must not be disguised as an interrupt.");

                // 1. Capture real post-fix HUD screenshot during Casting + Dodging (second-slot portrait verification).
                Model.BattleActorSnapshot dodgingSnapshot = session.Actors.Single(actor => actor.Id == primaryActorBattleId);
                Assert.That(dodgingSnapshot.Pose, Is.EqualTo(Model.BattlePose.Dodging));
                Assert.That(dodgingSnapshot.CastSlotActive, Is.True);
                Assert.That(dodgingSnapshot.Gauge, Is.EqualTo(Model.BattleSession.FullGauge));
                Assert.That(dodgingSnapshot.CastGauge, Is.GreaterThan(0).And.LessThan(Model.BattleSession.FullCastGauge));

                preview.ApplyBattle(session, animations);
                Call(overlay, "LateUpdate");
                AssertCastSequencePortraitInSecondSlotOnRealHud(
                    gui, screenSize, session, hud, primaryLive, primaryActorBattleId,
                    captureName: "C05-cast-sequence-dodging");

                // Wait for Dodging body to recover back to Casting while CastSlotActive remains true.
                for (int step = 0; step < 80 && session.Actors.Single(actor => actor.Id == primaryActorBattleId).Pose != Model.BattlePose.Casting; step++)
                {
                    session.Step();
                    Assert.That(session.Actors.Single(actor => actor.Id == primaryActorBattleId).CastSlotActive, Is.True);
                }

                Assert.That(session.Actors.Single(actor => actor.Id == primaryActorBattleId).Pose, Is.EqualTo(Model.BattlePose.Casting));

                // 2. Trigger non-interrupting Hurt during continued casting and capture real post-fix HUD screenshot.
                MethodInfo changeHp = typeof(Model.BattleSession).GetMethod("ChangeHp", Members);
                Assert.That(changeHp, Is.Not.Null);
                changeHp.Invoke(session, new object[] { primaryLive, -1, enemyLive, 0L, "non-interrupting hurt during cast", true, false, false });

                int hurtStepCount = 0;
                for (int step = 0; step < 60; step++)
                {
                    session.Step();
                    Model.BattleActorSnapshot current = session.Actors.Single(actor => actor.Id == primaryActorBattleId);
                    Assert.That(current.CastSlotActive, Is.True, "Non-interrupting Hurt must keep casting in slot 2.");
                    if (current.Pose == Model.BattlePose.Hurt)
                    {
                        hurtStepCount++;
                        break;
                    }
                }

                Assert.That(hurtStepCount, Is.GreaterThan(0), "Expected non-interrupting hit to enter BattlePose.Hurt during casting.");
                Model.BattleActorSnapshot hurtSnapshot = session.Actors.Single(actor => actor.Id == primaryActorBattleId);
                Assert.That(hurtSnapshot.Pose, Is.EqualTo(Model.BattlePose.Hurt));
                Assert.That(hurtSnapshot.CastSlotActive, Is.True);
                Assert.That(hurtSnapshot.CastGauge, Is.GreaterThan(0).And.LessThan(Model.BattleSession.FullCastGauge));

                preview.ApplyBattle(session, animations);
                Call(overlay, "LateUpdate");
                AssertCastSequencePortraitInSecondSlotOnRealHud(
                    gui, screenSize, session, hud, primaryLive, primaryActorBattleId,
                    captureName: "C05-cast-sequence-hurt");

                // 3. Advance to full second slot, then spell release (出手): verify CastSlotActive true -> false transition.
                for (int step = 0; step < 300 && session.Actors.Single(actor => actor.Id == primaryActorBattleId).CastGauge < Model.BattleSession.FullCastGauge; step++)
                {
                    if (session.WaitingActor is { } waiting)
                        session.Submit(waiting, Model.BattleAction.Defend);
                    session.Step();
                }

                Model.BattleActorSnapshot fullSlot = session.Actors.Single(actor => actor.Id == primaryActorBattleId);
                Assert.That((fullSlot.Gauge, fullSlot.CastGauge, fullSlot.CastSlotActive),
                    Is.EqualTo((0, Model.BattleSession.FullCastGauge, true)));

                session.Step();
                Model.BattleActorSnapshot releasing = session.Actors.Single(actor => actor.Id == primaryActorBattleId);
                Assert.That((releasing.Gauge, releasing.CastSlotActive), Is.EqualTo((0, false)));
                preview.ApplyBattle(session, animations);
                Call(overlay, "LateUpdate");
                gui.Paint(screenSize);
                AssertSequencePortraitRectMatchesLayout(hud, releasing, expectSecondSlot: false);

                // 4. Advance until the spell and enemy hurt recovery finish, then verify a real physical interrupt returns portrait to slot 1 pullback.
                for (int step = 0; step < 400; step++)
                {
                    Model.BattleActorSnapshot allyNow = session.Actors.Single(actor => actor.Id == primaryActorBattleId);
                    Model.BattleActorSnapshot enemyNow = session.Actors.Single(actor => actor.Id == enemyId);
                    if (allyNow.CurrentAction == null && enemyNow.CurrentAction == null &&
                        allyNow.Pose is Model.BattlePose.Idle or Model.BattlePose.Guard &&
                        enemyNow.Pose is Model.BattlePose.Idle or Model.BattlePose.Guard)
                    {
                        break;
                    }

                    if (session.WaitingActor is { } waiting)
                        session.Submit(waiting, Model.BattleAction.Defend);
                    session.Step();
                }

                Assert.That(session.Status, Is.EqualTo(Model.BattleSessionStatus.Running));
                primaryAttributes[0] = Math.Max(primaryAttributes[0], 5000);
                primaryAttributes[4] = 1;
                primaryLive.GetType().GetField("Hp", Members).SetValue(primaryLive, primaryAttributes[0]);
                primaryLive.GetType().GetField("Guard", Members).SetValue(primaryLive, false);
                enemyAttributes[3] = 999; // Guaranteed physical damage > 0 without killing 5000-HP ally.
                enemyAttributes[5] = 100; // Prevent speed-based ally dodge during real interrupt verification.
                enemyLive.GetType().GetField("Guard", Members).SetValue(enemyLive, false);
                primaryLive.GetType().GetField("Gauge", Members).SetValue(primaryLive, Model.BattleSession.FullGauge);
                primaryLive.GetType().GetField("Ready", Members).SetValue(primaryLive, true);
                primaryLive.GetType().GetField("Rounds", Members).SetValue(primaryLive, 0);
                primaryLive.GetType().GetField("ProcessedRounds", Members).SetValue(primaryLive, 0);
                enemyLive.GetType().GetField("Gauge", Members).SetValue(enemyLive, Model.BattleSession.FullGauge);
                enemyLive.GetType().GetField("Ready", Members).SetValue(enemyLive, true);
                enemyLive.GetType().GetField("Rounds", Members).SetValue(enemyLive, 0);
                enemyLive.GetType().GetField("ProcessedRounds", Members).SetValue(enemyLive, 0);

                Assert.That(session.Submit(new Model.BattleCommand(primaryActorBattleId, Model.BattleAction.Skill, enemyId, (int)magicSkill.Id)), Is.True);
                Assert.That(session.Submit(new Model.BattleCommand(enemyId, Model.BattleAction.Attack, primaryActorBattleId)), Is.True);

                for (int step = 0; step < 160 && session.Actors.Single(actor => actor.Id == primaryActorBattleId).CastSlotActive; step++)
                {
                    session.Step();
                }

                Model.BattleActorSnapshot interrupted = session.Actors.Single(actor => actor.Id == primaryActorBattleId);
                Assert.That(interrupted.CastSlotActive, Is.False, "Real physical damage hit must interrupt casting.");
                Assert.That(interrupted.CastGauge, Is.Zero);
                Assert.That(interrupted.Gauge, Is.EqualTo(Model.BattleSession.FullGauge / 2));
                Assert.That(session.Events.Any(entry => entry.Kind == Model.BattleEventKind.Cancelled && entry.Source == primaryActorBattleId), Is.True);

                preview.ApplyBattle(session, animations);
                Call(overlay, "LateUpdate");
                gui.Paint(screenSize);
                AssertSequencePortraitRectMatchesLayout(hud, interrupted, expectSecondSlot: false);
                yield return null;
            }
            finally
            {
                Call(coordinator, "CancelActiveBattle", true, false);
                manager.ExitBattle();
                Call(Get<ScriptManager>(), "ClearScripts");
                Get<MainMenu>().HideMenu();
                progress.RestoreProgress(savedProgress);
                settings.IsTurnBasedCombatEnabled = previousCombat;
                settings.IsAutomaticCombatEnabled = previousAuto;
                settings.MusicVolume = 0f;
                settings.SfxVolume = 0f;
                states.TryGoToState(GameState.Gameplay);
                AudioListener.pause = true;
                AudioListener.volume = 0f;
            }

            AssertQaAudioMuted();
#endif
        }

#if UNITY_EDITOR
        private static Rect AssertSequencePortraitRectMatchesLayout(
            BattleHudView hud,
            Model.BattleActorSnapshot actor,
            bool expectSecondSlot)
        {
            var viewport = (BattleHudViewport)Field(hud, "_viewport");
            var layout = (BattleHudLayout)Field(hud, "_layout");
            var controls = (List<(string Id, Rect Rect)>)Field(hud, "_hitControls");

            Rect actualRect = controls.Single(control => control.Id == "inspect:" + actor.Id && control.Rect.y < 100f).Rect;
            float extraWidth = viewport.CanvasSize.x - 800f;
            Vector2 expectedPoint = layout.AttackPortrait(actor);
            expectedPoint.x += extraWidth;
            Assert.That(actualRect.position, Is.EqualTo(expectedPoint),
                $"Sequence portrait rect for {actor.Id} must match AttackPortrait(actor) (CastSlotActive={actor.CastSlotActive}, Pose={actor.Pose}, Gauge={actor.Gauge}, CastGauge={actor.CastGauge}).");

            if (expectSecondSlot)
            {
                Vector2 wrongSlot1Point = layout.AttackPortrait(actor.Gauge, actor.CastGauge, false);
                wrongSlot1Point.x += extraWidth;
                Assert.That(actualRect.x - wrongSlot1Point.x, Is.GreaterThan(10f),
                    $"Second-slot portrait for {actor.Id} must sit strictly right of the first-slot position during {actor.Pose}.");
            }

            return actualRect;
        }

        private static void AssertCastSequencePortraitInSecondSlotOnRealHud(
            RuntimePersistentGuiHarness gui,
            Vector2 screenSize,
            Model.BattleSession session,
            BattleHudView hud,
            object liveActor,
            string actorId,
            string captureName)
        {
            gui.Paint(screenSize);
            Model.BattleActorSnapshot actor = session.Actors.Single(entry => entry.Id == actorId);
            Rect secondSlotRect = AssertSequencePortraitRectMatchesLayout(hud, actor, expectSecondSlot: true);
            var viewport = (BattleHudViewport)Field(hud, "_viewport");

            Color32[] withPortrait = ReadHudPixels(gui, out int width, out int height, captureName);
            Assert.That(withPortrait.Select(c => (c.r, c.g, c.b)).Distinct().Take(65).Count(), Is.GreaterThan(64),
                "Real PlayMode battle HUD frame must contain the rendered 3D battlefield and HUD.");

            // In-memory baseline only (no file saved): hide the actor's sequence portrait on the exact same frozen 3D frame.
            FieldInfo escapedField = liveActor.GetType().GetField("Escaped", Members);
            Color32[] withoutPortrait;
            try
            {
                escapedField.SetValue(liveActor, true);
                gui.Paint(screenSize);
                withoutPortrait = ReadHudPixels(gui, out int baseWidth, out int baseHeight, captureName: null);
                Assert.That((baseWidth, baseHeight), Is.EqualTo((width, height)));
            }
            finally
            {
                escapedField.SetValue(liveActor, false);
                gui.Paint(screenSize);
            }

            int changed = CountChangedPixels(withPortrait, withoutPortrait, width, height, viewport, secondSlotRect);
            Assert.That(changed, Is.GreaterThanOrEqualTo(30),
                $"Expected casting actor {actorId} portrait to visibly render inside second-slot rect {secondSlotRect} during {actor.Pose} (changed={changed}).");
        }
#endif
    }
}
