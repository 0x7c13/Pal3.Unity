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
    using Core.DataReader.Mv3;
    using Data;
    using Dev;
    using Engine.Extensions;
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
        public IEnumerator FormationMoveAndSwapRestoreFacingTowardEnemyFormationOnRealBattleStage()
        {
#if !UNITY_EDITOR
            Assert.Ignore("Requires Unity Editor detached IMGUI harness for batchmode PlayMode battle readback.");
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
            bool previousAuto = settings.IsAutomaticCombatEnabled;
            Dictionary<int, PlayerProgressManager.ActorProgress> savedProgress = progress.CaptureProgress();
            IReadOnlyList<PlayerActorId> initialTeam = teamManager.GetActorsInTeam().ToList();
            Dictionary<PlayerActorId, ElementPosition> savedPositions = initialTeam
                .ToDictionary(actor => actor, actor => teamManager.GetFormationPosition(actor));

            settings.MusicVolume = 0f;
            settings.SfxVolume = 0f;
            settings.IsTurnBasedCombatEnabled = true;
            settings.IsAutomaticCombatEnabled = false;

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

                Vector2 screenSize = new(Screen.width, Screen.height);
                using var gui = new RuntimePersistentGuiHarness(() =>
                {
                    if (overlay != null && overlay.enabled)
                        Call(overlay, "OnGUI");
                });

                Assert.That(session.WaitingActor, Is.EqualTo(primaryId));
                yield return null;
                Call(overlay, "LateUpdate");
                gui.Paint(screenSize);
                if (!Application.isFocused)
                    hud.SetInputFocus(true);

                // Settle the real opening battle camera sweep (list 0) while manual control holds gauges paused,
                // so the normal battlefield composition is active before formation moves and AFTER captures.
                for (int step = 0; step < 500 && preview.Camera?.Controller.IsRunning == true; step++)
                    session.Step();
                Assert.That(preview.Camera?.Controller.IsRunning, Is.False,
                    "Opening battle camera list 0 must settle to normal battle composition.");
                preview.ApplyBattle(session, animations);
                Call(overlay, "LateUpdate");
                gui.Paint(screenSize);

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

                PrepareFramingForFormationAfterShot(
                    session, preview, animations, overlay, hud, gui, screenSize,
                    allyIds: new[] { primaryId, secondaryId },
                    enemyId: enemyId,
                    captureName: "C09-formation-single-move-after");
                AssertRenderedActorAtSlotFacingEnemy(preview, hud, afterSingle, expectedFacing);
                AssertRenderedActorAtSlotFacingEnemy(preview, hud, secondaryDuringSingle, expectedFacing);
                AssertActorFullBodyVisibleInViewport(preview, hud, enemyId, minEdgeMargin: 2f, requireClearOfBottomLeftHud: false);
                CaptureRealFormationAfterFrame(gui, "C09-formation-single-move-after");

                // Restore real settled battle camera before phase 2 so phase 2 first evaluates real camera composition.
                preview.Camera?.Publish();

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

                PrepareFramingForFormationAfterShot(
                    session, preview, animations, overlay, hud, gui, screenSize,
                    allyIds: new[] { primaryId, secondaryId },
                    enemyId: enemyId,
                    captureName: "C09-formation-swap-after");
                AssertRenderedActorAtSlotFacingEnemy(preview, hud, primaryAfterSwap, expectedFacing);
                AssertRenderedActorAtSlotFacingEnemy(preview, hud, secondaryAfterSwap, expectedFacing);
                AssertActorFullBodyVisibleInViewport(preview, hud, enemyId, minEdgeMargin: 2f, requireClearOfBottomLeftHud: false);
                CaptureRealFormationAfterFrame(gui, "C09-formation-swap-after");

                // 3. Real mid-move EndFormation (ReturnHome stage): closing panel mid-move still finishes facing 45 deg.
                preview.Camera?.Publish();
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

                PrepareFramingForFormationAfterShot(
                    session, preview, animations, overlay, hud, gui, screenSize,
                    allyIds: new[] { primaryId, secondaryId },
                    enemyId: enemyId,
                    captureName: "C09-formation-return-home-check");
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

        private static Bounds GetActorWorldBounds(BattlePreview preview, string actorId)
        {
            var actorViews = (IDictionary)Field(preview, "_actors");
            object view = actorViews[actorId];
            Assert.That(view, Is.Not.Null, $"Expected rendered ActorView for {actorId}.");
            var actorObject = (GameObject)Field(view, "Object");
            Assert.That(actorObject, Is.Not.Null, $"Expected rendered GameObject for {actorId}.");

            if (Field(view, "Renderers") is Renderer[] renderers)
            {
                bool initialized = false;
                Bounds combined = default;
                foreach (Renderer renderer in renderers)
                {
                    if (renderer == null || !renderer.enabled)
                        continue;
                    Bounds bounds = renderer.bounds;
                    if (bounds.size.sqrMagnitude <= 1e-6f)
                        continue;
                    if (!initialized)
                    {
                        combined = bounds;
                        initialized = true;
                    }
                    else
                    {
                        combined.Encapsulate(bounds);
                    }
                }

                if (initialized)
                    return combined;
            }

            var model = (Mv3File)Field(view, "Model");
            Assert.That(model, Is.Not.Null, $"Expected MV3 model for {actorId}.");
            Assert.That(model.Meshes.Length, Is.GreaterThan(0), $"Expected non-empty MV3 meshes for {actorId}.");
            Bounds local = new(model.Meshes[0].GameBoxBoundsMin.ToUnityPosition(), Vector3.zero);
            foreach (Mv3Mesh mesh in model.Meshes)
            {
                local.Encapsulate(mesh.GameBoxBoundsMin.ToUnityPosition());
                local.Encapsulate(mesh.GameBoxBoundsMax.ToUnityPosition());
            }

            Transform transform = actorObject.transform;
            Vector3 min = local.min;
            Vector3 max = local.max;
            Bounds world = new(transform.TransformPoint(new Vector3(min.x, min.y, min.z)), Vector3.zero);
            for (int i = 1; i < 8; i++)
            {
                world.Encapsulate(transform.TransformPoint(new Vector3(
                    (i & 1) == 0 ? min.x : max.x,
                    (i & 2) == 0 ? min.y : max.y,
                    (i & 4) == 0 ? min.z : max.z)));
            }

            return world;
        }

        private static bool TryProjectActorFullBodyRect(
            BattlePreview preview,
            Rect viewport,
            string actorId,
            out Rect projectedRect)
        {
            projectedRect = default;
            Bounds bounds = GetActorWorldBounds(preview, actorId);
            Vector3 min = bounds.min;
            Vector3 max = bounds.max;
            float minX = float.PositiveInfinity;
            float maxX = float.NegativeInfinity;
            float minY = float.PositiveInfinity;
            float maxY = float.NegativeInfinity;

            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = new(
                    (i & 1) == 0 ? min.x : max.x,
                    (i & 2) == 0 ? min.y : max.y,
                    (i & 4) == 0 ? min.z : max.z);
                if (!preview.View.Project(corner, viewport, out Vector2 pt))
                    return false;
                minX = Mathf.Min(minX, pt.x);
                maxX = Mathf.Max(maxX, pt.x);
                minY = Mathf.Min(minY, pt.y);
                maxY = Mathf.Max(maxY, pt.y);
            }

            projectedRect = Rect.MinMaxRect(minX, minY, maxX, maxY);
            return true;
        }

        private static bool IsActorFullBodyContainedInViewport(
            BattlePreview preview,
            Rect viewport,
            string actorId,
            float minEdgeMargin,
            bool requireClearOfBottomLeftHud,
            out Rect projectedRect)
        {
            if (!TryProjectActorFullBodyRect(preview, viewport, actorId, out projectedRect))
                return false;
            if (projectedRect.width < 12f || projectedRect.height < 24f)
                return false;
            if (projectedRect.xMin < viewport.xMin + minEdgeMargin ||
                projectedRect.xMax > viewport.xMax - minEdgeMargin ||
                projectedRect.yMin < viewport.yMin + minEdgeMargin ||
                projectedRect.yMax > viewport.yMax - minEdgeMargin)
            {
                return false;
            }

            if (requireClearOfBottomLeftHud &&
                projectedRect.xMin < viewport.xMin + viewport.width * 0.45f &&
                projectedRect.yMax > viewport.yMin + viewport.height * 0.78f)
            {
                return false;
            }

            return true;
        }

        private static bool AreAllActorsCleanlyFramed(
            BattlePreview preview,
            Rect viewport,
            string[] allyIds,
            string enemyId,
            float allyMargin)
        {
            foreach (string id in allyIds)
            {
                if (!IsActorFullBodyContainedInViewport(preview, viewport, id, allyMargin, requireClearOfBottomLeftHud: true, out _))
                    return false;
                if (!preview.TryActorSelectionPoint(id, viewport, out Vector2 center) || !viewport.Contains(center))
                    return false;
            }

            return IsActorFullBodyContainedInViewport(preview, viewport, enemyId, minEdgeMargin: 2f, requireClearOfBottomLeftHud: false, out _) &&
                preview.TryActorSelectionPoint(enemyId, viewport, out Vector2 enemyCenter) &&
                viewport.Contains(enemyCenter);
        }

        private static string DescribeProjectedActors(BattlePreview preview, Rect viewport, string[] allyIds, string enemyId)
        {
            var parts = new List<string>(allyIds.Length + 1);
            foreach (string id in allyIds.Concat(new[] { enemyId }))
            {
                bool projected = TryProjectActorFullBodyRect(preview, viewport, id, out Rect rect);
                parts.Add(projected
                    ? $"{id}=(x:{rect.x:F1},y:{rect.y:F1},w:{rect.width:F1},h:{rect.height:F1},yMax:{rect.yMax:F1})"
                    : $"{id}=<behind-camera>");
            }

            return string.Join(", ", parts);
        }

        private static void PrepareFramingForFormationAfterShot(
            Model.BattleSession session,
            BattlePreview preview,
            BattleAnimationCatalog animations,
            BattleGameOverlay overlay,
            BattleHudView hud,
            RuntimePersistentGuiHarness gui,
            Vector2 screenSize,
            string[] allyIds,
            string enemyId,
            string captureName)
        {
            preview.ApplyBattle(session, animations);
            Call(overlay, "LateUpdate");
            gui.Paint(screenSize);

            Rect viewport = ((BattleHudViewport)Field(hud, "_viewport")).Viewport;
            float allyMargin = Mathf.Max(12f, Mathf.Min(viewport.width, viewport.height) * 0.03f);

            if (AreAllActorsCleanlyFramed(preview, viewport, allyIds, enemyId, allyMargin))
            {
                TestContext.Progress.WriteLine(
                    $"[C09] {captureName}: using settled real battle camera; {DescribeProjectedActors(preview, viewport, allyIds, enemyId)}");
                return;
            }

            string realCameraSummary = DescribeProjectedActors(preview, viewport, allyIds, enemyId);

            // Deterministic finite QA overview camera search via existing preview.View.SetCamera
            // (no product camera edits or capture flags) when the settled real battle camera clips or
            // crowds any actor against the viewport edge or bottom-left party status HUD.
            Bounds combined = GetActorWorldBounds(preview, allyIds[0]);
            Vector3 allyCenter = combined.center;
            for (int i = 1; i < allyIds.Length; i++)
            {
                Bounds allyBounds = GetActorWorldBounds(preview, allyIds[i]);
                combined.Encapsulate(allyBounds);
                allyCenter += allyBounds.center;
            }

            allyCenter /= allyIds.Length;
            Bounds enemyBounds = GetActorWorldBounds(preview, enemyId);
            combined.Encapsulate(enemyBounds);

            Vector3 allyToEnemy = enemyBounds.center - allyCenter;
            allyToEnemy.y = 0f;
            if (allyToEnemy.sqrMagnitude < 1e-4f)
                allyToEnemy = new Vector3(-1f, 0f, 1f);
            allyToEnemy.Normalize();

            Vector3 side = Vector3.Cross(Vector3.up, allyToEnemy).normalized;
            const float overviewFov = 48f;
            float radius = Mathf.Max(2.5f, combined.extents.magnitude);
            float baseDistance = radius / Mathf.Sin(overviewFov * 0.5f * Mathf.Deg2Rad);

            // Try lateralSign = -1 first so allies naturally sit on the right side of the frame, clear of the
            // bottom-left status cards, then +1; aiming slightly lower lifts full bodies above the bottom HUD.
            float[] lateralSigns = { -1f, 1f };
            float[] distanceScales = { 1.15f, 1.30f, 1.48f };
            float[] targetYOffsets = { -0.35f, -0.75f, 0.10f };

            int attempts = 0;
            foreach (float lateralSign in lateralSigns)
            {
                foreach (float distanceScale in distanceScales)
                {
                    foreach (float targetYOffset in targetYOffsets)
                    {
                        attempts++;
                        Vector3 viewDir = (-allyToEnemy * 0.68f + side * (0.58f * lateralSign) + Vector3.up * 0.62f).normalized;
                        float distance = baseDistance * distanceScale;
                        Vector3 target = combined.center + Vector3.up * targetYOffset;
                        Vector3 eye = target + viewDir * distance;

                        preview.View.SetCamera(eye, target, overviewFov);
                        Call(overlay, "LateUpdate");
                        if (!AreAllActorsCleanlyFramed(preview, viewport, allyIds, enemyId, allyMargin))
                            continue;

                        gui.Paint(screenSize);
                        TestContext.Progress.WriteLine(
                            $"[C09] {captureName}: using QA overview camera via preview.View.SetCamera " +
                            $"(attempt={attempts}, lateralSign={lateralSign:+0;-0}, distScale={distanceScale:F2}, targetY={targetYOffset:F2}, " +
                            $"fov={overviewFov:F0}, eye=({eye.x:F2},{eye.y:F2},{eye.z:F2}), target=({target.x:F2},{target.y:F2},{target.z:F2})); " +
                            $"{DescribeProjectedActors(preview, viewport, allyIds, enemyId)}");
                        return;
                    }
                }
            }

            gui.Paint(screenSize);
            Assert.Fail(
                $"[C09] {captureName}: neither settled real battle camera nor {attempts} QA overview candidates framed all actors inside viewport {viewport} (allyMargin={allyMargin:F1}). " +
                $"Real camera: {realCameraSummary}. Last candidate: {DescribeProjectedActors(preview, viewport, allyIds, enemyId)}.");
        }

        private static void AssertActorFullBodyVisibleInViewport(
            BattlePreview preview,
            BattleHudView hud,
            string actorId,
            float minEdgeMargin,
            bool requireClearOfBottomLeftHud)
        {
            Rect viewport = ((BattleHudViewport)Field(hud, "_viewport")).Viewport;
            bool contained = IsActorFullBodyContainedInViewport(
                preview, viewport, actorId, minEdgeMargin, requireClearOfBottomLeftHud, out Rect projected);
            Assert.That(contained, Is.True,
                $"Rendered 3D actor {actorId} full body rect {projected} must be cleanly contained inside viewport {viewport} (margin={minEdgeMargin:F1}, clearHud={requireClearOfBottomLeftHud}).");
            Assert.That(preview.TryActorSelectionPoint(actorId, viewport, out Vector2 center), Is.True,
                $"Actor {actorId} selection point must project in front of camera.");
            Assert.That(viewport.Contains(center), Is.True,
                $"Actor {actorId} projected center {center} must lie inside viewport {viewport}.");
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

            Rect viewport = ((BattleHudViewport)Field(hud, "_viewport")).Viewport;
            float allyMargin = Mathf.Max(8f, Mathf.Min(viewport.width, viewport.height) * 0.02f);
            AssertActorFullBodyVisibleInViewport(preview, hud, snapshot.Id, allyMargin, requireClearOfBottomLeftHud: true);
        }

        private static void CaptureRealFormationAfterFrame(RuntimePersistentGuiHarness gui, string captureName)
        {
            Color32[] pixels = ReadHudPixels(gui, out _, out _, captureName);
            Assert.That(pixels.Select(c => (c.r, c.g, c.b)).Distinct().Take(65).Count(), Is.GreaterThan(64),
                $"Real PlayMode battle AFTER capture '{captureName}' must contain the rendered 3D battlefield and HUD.");
        }
#endif
    }
}
