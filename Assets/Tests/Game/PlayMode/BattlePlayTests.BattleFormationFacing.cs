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
    using BattleEditor;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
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
    using UnityEngine.UIElements;
    using Model = global::Pal3.Battle;

    public sealed partial class BattlePlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FormationMoveAndSwapRestoreFacingTowardEnemyFormationOnRealBattleStage()
        {
#if !UNITY_EDITOR
            Assert.Ignore("Requires the editor battle test harness.");
            yield break;
#else
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var states = Get<GameStateManager>();
            var coordinator = Get<BattleCoordinator>();
            var manager = Get<BattleManager>();
            var progress = Get<PlayerProgressManager>();
            var resources = Get<GameResourceProvider>();
            var teamManager = Get<TeamManager>();

            bool previousCombat = settings.IsTurnBasedCombatEnabled;
            Dictionary<int, PlayerProgressManager.ActorProgress> savedProgress = progress.CaptureProgress();
            IReadOnlyList<PlayerActorId> initialTeam = teamManager.GetActorsInTeam().ToList();
            Dictionary<PlayerActorId, ElementPosition> savedPositions = initialTeam
                .ToDictionary(actor => actor, actor => teamManager.GetFormationPosition(actor));

            settings.MusicVolume = 0f;
            settings.SfxVolume = 0f;
            settings.IsTurnBasedCombatEnabled = true;

            BattlePreview preview = null;
            bool previousLimitToRefreshRate = true;

            try
            {
                PrepareRuntimeBattleField(states);

#if PAL3
                const PlayerActorId primaryActor = PlayerActorId.JingTian;
                const PlayerActorId secondaryActor = PlayerActorId.XueJian;
#elif PAL3A
                const PlayerActorId primaryActor = PlayerActorId.NanGongHuang;
                const PlayerActorId secondaryActor = PlayerActorId.WenHui;
#endif
                ClearTeamMembers(teamManager);
                teamManager.AddActor(primaryActor);
                Assert.That(teamManager.TrySetFormationPosition(primaryActor, ElementPosition.AllyWind), Is.True);
                teamManager.AddActor(secondaryActor);
                Assert.That(teamManager.TrySetFormationPosition(secondaryActor, ElementPosition.AllyCenter), Is.True);

                Pal3.Instance.Execute(new ActorSetAttributeToFullCommand((int)primaryActor, (int)ActorAttributeType.Hp));
                Pal3.Instance.Execute(new ActorSetAttributeToFullCommand((int)primaryActor, (int)ActorAttributeType.Sp));
                Pal3.Instance.Execute(new ActorSetAttributeToFullCommand((int)primaryActor, (int)ActorAttributeType.Mp));
                Pal3.Instance.Execute(new ActorSetAttributeToFullCommand((int)secondaryActor, (int)ActorAttributeType.Hp));
                Pal3.Instance.Execute(new ActorSetAttributeToFullCommand((int)secondaryActor, (int)ActorAttributeType.Sp));
                Pal3.Instance.Execute(new ActorSetAttributeToFullCommand((int)secondaryActor, (int)ActorAttributeType.Mp));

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

                Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemyInfo.Id, 0, 0, 0, 0, 0));
                Assert.That(coordinator.HasActiveBattle, Is.True);
                Assert.That(manager.Session, Is.Not.Null);
                MuteRuntimeBattleAudio(manager);

                Model.BattleSession session = manager.Session;
                session.SetAutomatic(Model.BattleSide.Ally, false);
                session.SetAutomatic(Model.BattleSide.Enemy, false);

                string primaryId = session.Actors
                    .First(actor => actor.Side == Model.BattleSide.Ally &&
                        BattleData.PlayerIdentity(actor.ActorId) == (int)primaryActor).Id;
                string secondaryId = session.Actors
                    .First(actor => actor.Side == Model.BattleSide.Ally &&
                        BattleData.PlayerIdentity(actor.ActorId) == (int)secondaryActor).Id;
                string enemyId = session.Actors
                    .First(actor => actor.Side == Model.BattleSide.Enemy && actor.ActorId == enemyInfo.Id).Id;

                var liveById = (IDictionary)Field(session, "_byId");
                SetFormationTestControllerReady(session, liveById, primaryId);

                var overlay = (BattleGameOverlay)Field(manager, "_overlay");
                var hud = (BattleHudView)Field(overlay, "_hud");
                preview = (BattlePreview)Field(manager, "_view");
                var animations = (BattleAnimationCatalog)Field(manager, "_animations");
                Assert.That(overlay, Is.Not.Null);
                Assert.That(hud, Is.Not.Null);
                Assert.That(preview, Is.Not.Null);
                Assert.That(animations, Is.Not.Null);

                previousLimitToRefreshRate = preview.View.LimitToDisplayRefreshRate;
                preview.View.LimitToDisplayRefreshRate = false;

                Assert.That(session.WaitingActor, Is.EqualTo(primaryId));
                yield return null;
                Call(overlay, "LateUpdate");
                if (!Application.isFocused)
                    hud.SetInputFocus(true);

                void RefreshFormation()
                {
                    // Closing formation starts camera list 7. Let it return from the ally close-up.
                    for (int step = 0; step < 500 && preview.Camera?.Controller.IsRunning == true; step++)
                        session.Step();
                    Assert.That(preview.Camera?.Controller.IsRunning, Is.False);
                    preview.ApplyBattle(session, animations);
                    Call(overlay, "LateUpdate");
                    var scene = (Image)Field(Field(hud, "_sheet"), "_scene");
                    Assert.That(scene.panel, Is.Not.Null);
                    Assert.That(scene.image is RenderTexture target && target.IsCreated(), Is.True);
                    AssertActorOnScreen(preview, hud, enemyId);
                }

                RefreshFormation();

                float expectedFacing = Model.BattleFacingRules.Initial(Model.BattleSide.Ally);
                Model.BattleActorSnapshot initialPrimary = session.Actors.Single(actor => actor.Id == primaryId);
                Model.BattleActorSnapshot initialSecondary = session.Actors.Single(actor => actor.Id == secondaryId);
                Rect settledViewport = ((BattleHudViewport)Field(hud, "_viewport")).Viewport;

                // Pick an empty destination slot whose move from primary AND swap with secondary both travel
                // well away from 45 deg, preferring slots cleanly framed inside the settled real battle viewport.
                Model.BattleSlot[] allSlots =
                {
                    Model.BattleSlot.Water,
                    Model.BattleSlot.Fire,
                    Model.BattleSlot.Wind,
                    Model.BattleSlot.Thunder,
                    Model.BattleSlot.Earth,
                    Model.BattleSlot.Center,
                };
                Model.BattleSlot[] candidateSlots = allSlots
                    .Where(slot => slot != initialPrimary.Slot && slot != initialSecondary.Slot)
                    .ToArray();
                Model.BattleSlot[] angledCandidates = candidateSlots
                    .Where(slot => MinHeadingDeltaFromFacing(initialPrimary.Home, initialSecondary.Home,
                        animations.FormationHome(primaryId, slot), expectedFacing) >= 20f)
                    .ToArray();
                Model.BattleSlot singleDestination = (angledCandidates.Length > 0 ? angledCandidates : candidateSlots)
                    .OrderByDescending(slot => SlotViewportClearanceScore(preview, settledViewport, animations.FormationHome(primaryId, slot)))
                    .ThenByDescending(slot => MinHeadingDeltaFromFacing(initialPrimary.Home, initialSecondary.Home,
                        animations.FormationHome(primaryId, slot), expectedFacing))
                    .First();

                // 1. Real single-actor formation move: must turn along travel direction while moving,
                // then naturally restore initial facing (45 deg) toward enemy formation on arrival.
                Assert.That(session.BeginFormation(primaryId), Is.True);
                Assert.That(session.SwapFormation(primaryId, singleDestination), Is.True);

                bool sawSingleTravelHeading = false;
                for (int step = 0; step < 240; step++)
                {
                    session.Step();
                    Model.BattleActorSnapshot moving = session.Actors.Single(actor => actor.Id == primaryId);
                    if (moving.Movement != null && Mathf.Abs(Mathf.DeltaAngle(moving.FacingDegrees, expectedFacing)) > 5f)
                        sawSingleTravelHeading = true;
                    if (moving.Movement == null)
                        break;
                }

                Assert.That(sawSingleTravelHeading, Is.True,
                    "Single-actor formation move must turn toward its travel vector while moving.");

                Model.BattleActorSnapshot afterSingle = session.Actors.Single(actor => actor.Id == primaryId);
                Assert.That(afterSingle.Movement, Is.Null);
                Assert.That(afterSingle.Slot, Is.EqualTo(singleDestination));
                Assert.That(Model.BattleMovement.Distance(afterSingle.Position, afterSingle.Home), Is.LessThan(0.01));
                Assert.That(afterSingle.FacingDegrees, Is.EqualTo(expectedFacing));

                Assert.That(session.EndFormation(primaryId), Is.True);
                for (int step = 0; step < 3; step++)
                    session.Step();
                afterSingle = session.Actors.Single(actor => actor.Id == primaryId);
                Model.BattleActorSnapshot secondaryDuringSingle = session.Actors.Single(actor => actor.Id == secondaryId);
                Assert.That(afterSingle.Pose, Is.EqualTo(Model.BattlePose.Idle));
                Assert.That(afterSingle.FacingDegrees, Is.EqualTo(expectedFacing));

                RefreshFormation();
                AssertRenderedActorAtSlotFacingEnemy(preview, hud, afterSingle, expectedFacing);
                AssertRenderedActorAtSlotFacingEnemy(preview, hud, secondaryDuringSingle, expectedFacing);

                // 2. Real two-actor formation swap (Run + Fly on PAL3 and Run + Run on PAL3A):
                // both actors turn along their travel headings while moving and restore facing (45 deg) on arrival.
                Model.BattleSlot secondaryInitialSlot = initialSecondary.Slot;
                SetFormationTestControllerReady(session, liveById, primaryId);
                Assert.That(session.BeginFormation(primaryId), Is.True);
                Assert.That(session.SwapFormation(primaryId, secondaryInitialSlot), Is.True);

                bool sawPrimarySwapTravel = false;
                bool sawSecondarySwapTravel = false;
                for (int step = 0; step < 240; step++)
                {
                    session.Step();
                    Model.BattleActorSnapshot primaryNow = session.Actors.Single(actor => actor.Id == primaryId);
                    Model.BattleActorSnapshot secondaryNow = session.Actors.Single(actor => actor.Id == secondaryId);
                    if (primaryNow.Movement != null && Mathf.Abs(Mathf.DeltaAngle(primaryNow.FacingDegrees, expectedFacing)) > 5f)
                        sawPrimarySwapTravel = true;
                    if (secondaryNow.Movement != null && Mathf.Abs(Mathf.DeltaAngle(secondaryNow.FacingDegrees, expectedFacing)) > 5f)
                        sawSecondarySwapTravel = true;
                    if (primaryNow.Movement == null && secondaryNow.Movement == null)
                        break;
                }

                Assert.That(sawPrimarySwapTravel, Is.True,
                    "Primary actor must face its travel heading during two-actor formation swap.");
                Assert.That(sawSecondarySwapTravel, Is.True,
                    "Secondary actor must face its travel heading during two-actor formation swap.");

                Model.BattleActorSnapshot primaryAfterSwap = session.Actors.Single(actor => actor.Id == primaryId);
                Model.BattleActorSnapshot secondaryAfterSwap = session.Actors.Single(actor => actor.Id == secondaryId);
                Assert.That((primaryAfterSwap.Slot, secondaryAfterSwap.Slot),
                    Is.EqualTo((secondaryInitialSlot, singleDestination)));
                Assert.That(primaryAfterSwap.Movement, Is.Null);
                Assert.That(secondaryAfterSwap.Movement, Is.Null);
                Assert.That(Model.BattleMovement.Distance(primaryAfterSwap.Position, primaryAfterSwap.Home), Is.LessThan(0.01));
                Assert.That(Model.BattleMovement.Distance(secondaryAfterSwap.Position, secondaryAfterSwap.Home), Is.LessThan(0.01));
                Assert.That(primaryAfterSwap.FacingDegrees, Is.EqualTo(expectedFacing));
                Assert.That(secondaryAfterSwap.FacingDegrees, Is.EqualTo(expectedFacing));

                Assert.That(session.EndFormation(primaryId), Is.True);
                for (int step = 0; step < 3; step++)
                    session.Step();
                primaryAfterSwap = session.Actors.Single(actor => actor.Id == primaryId);
                secondaryAfterSwap = session.Actors.Single(actor => actor.Id == secondaryId);
                Assert.That(primaryAfterSwap.FacingDegrees, Is.EqualTo(expectedFacing));
                Assert.That(secondaryAfterSwap.FacingDegrees, Is.EqualTo(expectedFacing));

                RefreshFormation();
                AssertRenderedActorAtSlotFacingEnemy(preview, hud, primaryAfterSwap, expectedFacing);
                AssertRenderedActorAtSlotFacingEnemy(preview, hud, secondaryAfterSwap, expectedFacing);

                // 3. Real mid-move EndFormation (ReturnHome stage): closing panel mid-move still finishes facing 45 deg.
                Model.BattleSlot returnDestination = allSlots
                    .Where(slot => slot != primaryAfterSwap.Slot && slot != secondaryAfterSwap.Slot)
                    .OrderByDescending(slot => Model.BattleMovement.Distance(primaryAfterSwap.Home, animations.FormationHome(primaryId, slot)))
                    .First();
                SetFormationTestControllerReady(session, liveById, primaryId);
                Assert.That(session.BeginFormation(primaryId), Is.True);
                Assert.That(session.SwapFormation(primaryId, returnDestination), Is.True);
                for (int step = 0; step < 3; step++)
                    session.Step();
                Model.BattleActorSnapshot midMove = session.Actors.Single(actor => actor.Id == primaryId);
                Assert.That(midMove.Movement, Is.Not.Null);
                Assert.That(Model.BattleMovement.Distance(midMove.Position, midMove.Home), Is.GreaterThan(13.0));
                Assert.That(session.EndFormation(primaryId), Is.True);
                for (int step = 0; step < 240 && session.Actors.Single(actor => actor.Id == primaryId).Movement != null; step++)
                    session.Step();
                Model.BattleActorSnapshot afterReturnHome = session.Actors.Single(actor => actor.Id == primaryId);
                Assert.That(afterReturnHome.Movement, Is.Null);
                Assert.That(afterReturnHome.Slot, Is.EqualTo(returnDestination));
                Assert.That(Model.BattleMovement.Distance(afterReturnHome.Position, afterReturnHome.Home), Is.LessThan(0.01));
                Assert.That(afterReturnHome.FacingDegrees, Is.EqualTo(expectedFacing));

                RefreshFormation();
                AssertRenderedActorAtSlotFacingEnemy(preview, hud, afterReturnHome, expectedFacing);
                yield return null;
            }
            finally
            {
                if (preview?.View != null)
                    preview.View.LimitToDisplayRefreshRate = previousLimitToRefreshRate;
                Call(coordinator, "CancelActiveBattle", true, false);
                manager.ExitBattle();
                Call(Get<ScriptManager>(), "ClearScripts");
                Get<MainMenu>().HideMenu();
                RestoreTeamState(teamManager, initialTeam, savedPositions);
                progress.RestoreProgress(savedProgress);
                settings.IsTurnBasedCombatEnabled = previousCombat;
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
        private static void SetFormationTestControllerReady(
            Model.BattleSession session,
            IDictionary liveById,
            string controllerId)
        {
            foreach (Model.BattleActorSnapshot actor in session.Actors)
            {
                object live = liveById[actor.Id];
                bool isController = actor.Id == controllerId;
                live.GetType().GetField("Gauge", Members).SetValue(live, isController ? Model.BattleSession.FullGauge : 0);
                live.GetType().GetField("CastGauge", Members).SetValue(live, 0);
                live.GetType().GetField("Ready", Members).SetValue(live, isController);
                live.GetType().GetField("Rounds", Members).SetValue(live, 0);
                live.GetType().GetField("ProcessedRounds", Members).SetValue(live, 0);
            }
        }

        private static float MinHeadingDeltaFromFacing(
            Model.BattleMovementPoint primaryHome,
            Model.BattleMovementPoint secondaryHome,
            Model.BattleMovementPoint candidateHome,
            float expectedFacing)
        {
            float d1 = Mathf.Abs(Mathf.DeltaAngle(Model.BattleMovement.FacingBetween(primaryHome, candidateHome), expectedFacing));
            float d2 = Mathf.Abs(Mathf.DeltaAngle(Model.BattleMovement.FacingBetween(candidateHome, secondaryHome), expectedFacing));
            float d3 = Mathf.Abs(Mathf.DeltaAngle(Model.BattleMovement.FacingBetween(secondaryHome, candidateHome), expectedFacing));
            return Mathf.Min(d1, Mathf.Min(d2, d3));
        }

        private static float SlotViewportClearanceScore(BattlePreview preview, Rect viewport, Model.BattleMovementPoint slotHome)
        {
            Vector3 world = BattleAnimationCatalog.UnityPosition(slotHome) + Vector3.up * 0.9f;
            if (!preview.View.Project(world, viewport, out Vector2 pt))
                return -10000f;

            float left = pt.x - viewport.xMin;
            float right = viewport.xMax - pt.x;
            float top = pt.y - viewport.yMin;
            float bottom = viewport.yMax - pt.y;
            float edgeMargin = Mathf.Min(Mathf.Min(left, right), Mathf.Min(top, bottom));

            // Penalize spots overlapping the bottom-left party status HUD strip.
            if (pt.x < viewport.xMin + viewport.width * 0.48f && pt.y > viewport.yMin + viewport.height * 0.72f)
                edgeMargin -= 120f;

            return edgeMargin;
        }

        private static void AssertRenderedActorAtSlotFacingEnemy(
            BattlePreview preview,
            BattleHudView hud,
            Model.BattleActorSnapshot snapshot,
            float expectedFacingDegrees)
        {
            var actorViews = (IDictionary)Field(preview, "_actors");
            object view = actorViews[snapshot.Id];
            Assert.That(view, Is.Not.Null, $"Expected rendered ActorView for {snapshot.Id}.");
            var actorObject = (GameObject)Field(view, "Object");
            Assert.That(actorObject, Is.Not.Null, $"Expected rendered GameObject for {snapshot.Id}.");

            Vector3 expectedPosition = BattleAnimationCatalog.UnityPosition(snapshot.Home);
            Quaternion expectedRotation = Quaternion.Euler(0f, -expectedFacingDegrees, 0f);
            Assert.That(Vector3.Distance(actorObject.transform.position, expectedPosition), Is.LessThan(0.02f),
                $"Rendered 3D actor {snapshot.Id} must stand at new formation slot {snapshot.Slot}.");
            Assert.That(Quaternion.Angle(actorObject.transform.rotation, expectedRotation), Is.LessThan(0.01f),
                $"Rendered 3D actor {snapshot.Id} at slot {snapshot.Slot} must face enemy formation ({expectedFacingDegrees} deg), not travel heading.");

            AssertActorOnScreen(preview, hud, snapshot.Id);
        }

        private static void AssertActorOnScreen(BattlePreview preview, BattleHudView hud, string actorId)
        {
            Rect viewport = ((BattleHudViewport)Field(hud, "_viewport")).Viewport;
            Assert.That(preview.TryActorSelectionPoint(actorId, viewport, out Vector2 point), Is.True, actorId);
            Assert.That(viewport.Contains(point), Is.True, $"{actorId} at {point} outside {viewport}");
        }
#endif
    }
}
