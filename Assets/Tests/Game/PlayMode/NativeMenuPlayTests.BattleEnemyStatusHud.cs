// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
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
    using BattlePresentation = global::Pal3.Battle.Presentation;
    using Model = global::Pal3.Battle;
    using Object = UnityEngine.Object;

    public sealed partial class NativeMenuPlayTests
    {
#if UNITY_EDITOR
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator VitalNumbersPopulateTheBundledFontWhenDrawn()
        {
            yield return BootAndEnter();
            Font font = Resources.Load<Font>("Fonts/LXGWWenKai-Regular");
            Assert.That(font, Is.Not.Null);

            // Use a fresh size so an earlier draw cannot hide an accidental font override.
            const string digits = "786";
            int size = Enumerable.Range(41, 32).First(candidate =>
                !font.GetCharacterInfo(digits[0], out _, candidate, FontStyle.Bold));
            using var gui = new RuntimePersistentGuiHarness(() =>
                BattleHudCanvas.DrawVitalNumber(new Rect(1, 40, 180, 16), 786, "HP", size / 20f));
            gui.Paint(new Vector2(Screen.width, Screen.height));
            foreach (char digit in digits)
                Assert.That(font.GetCharacterInfo(digit, out _, size, FontStyle.Bold), Is.True, $"Missing bold digit {digit}.");
            AssertQaAudioMuted();
        }
#endif

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator SelectedEnemyPersistentStatusesRenderOnRealBattleHudAndTrackTransitions()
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

                bool IsBasicSingleAttackEnemy(CombatActorInfo info) =>
                    info.Type != CombatActorType.MainActor &&
                    !string.IsNullOrEmpty(info.ModelId) &&
                    info.Id != 7366 &&
                    skillsInfo.TryGetValue((int)info.NormalAttackModeId, out SkillInfo mode) &&
                    mode.TargetRangeType is TargetRangeType.FirstPartySingle or TargetRangeType.EnemyPartySingle &&
                    mode.CombatStateImpactTypes.Count == 0 &&
                    mode.SpecialSkillId == 0;

                CombatActorInfo normalEnemyInfo = actorsInfo.Values
                    .Where(info => IsBasicSingleAttackEnemy(info) &&
                        !info.ModelId.StartsWith("b", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(info => info.Id)
                    .First();
                CombatActorInfo bossEnemyInfo = actorsInfo.Values
                    .Where(info => IsBasicSingleAttackEnemy(info) &&
                        info.ModelId.StartsWith("b", StringComparison.OrdinalIgnoreCase) &&
                        info.AttributeValues[ActorAttributeType.Hp] >= 200)
                    .OrderBy(info => info.Id)
                    .FirstOrDefault();
                if (bossEnemyInfo.Id == 0)
                {
                    bossEnemyInfo = actorsInfo.Values
                        .Where(info => info.Type != CombatActorType.MainActor &&
                            !string.IsNullOrEmpty(info.ModelId) &&
                            info.ModelId.StartsWith("b", StringComparison.OrdinalIgnoreCase) &&
                            info.NormalAttackModeId != 0 &&
                            info.Id != 7366)
                        .OrderBy(info => info.Id)
                        .First();
                }

#if PAL3
                const PlayerActorId primaryActor = PlayerActorId.JingTian;
#elif PAL3A
                const PlayerActorId primaryActor = PlayerActorId.NanGongHuang;
#endif
                SkillInfo[] aoeCandidates = skillsInfo.Values
                    .Where(skill => skill.Type == SkillType.DamageMagic &&
                        skill.ElementAttributes.Count == 1 &&
                        skill.TargetRangeType == TargetRangeType.EnemyPartyAll &&
                        skill.ApplicableActors.Contains(primaryActor) &&
                        skill.SpecialSkillId == 0 &&
                        skill.SpecialConsumeType < 0 &&
                        skill.SpConsumeValue == 0)
                    .OrderBy(skill => skill.MpConsumeValue)
                    .ThenBy(skill => skill.Id)
                    .ToArray();
                Assert.That(aoeCandidates, Is.Not.Empty,
                    $"Expected at least one EnemyPartyAll DamageMagic candidate for {primaryActor}.");

                foreach (SkillInfo candidate in aoeCandidates)
                    Pal3.Instance.Execute(new ActorAddSkillCommand((int)primaryActor, (int)candidate.Id));
                Pal3.Instance.Execute(new ActorSetAttributeToFullCommand((int)primaryActor, (int)ActorAttributeType.Hp));
                Pal3.Instance.Execute(new ActorSetAttributeToFullCommand((int)primaryActor, (int)ActorAttributeType.Sp));
                Pal3.Instance.Execute(new ActorSetAttributeToFullCommand((int)primaryActor, (int)ActorAttributeType.Mp));

                Pal3.Instance.Execute(new CombatEnterBossFightCommand(normalEnemyInfo.Id, bossEnemyInfo.Id, 0, 0, 0, 0));
                Assert.That(coordinator.HasActiveBattle, Is.True);
                Assert.That(manager.Session, Is.Not.Null);
                MuteRuntimeBattleAudio(manager);

                Model.BattleSession session = manager.Session;
                session.SetAutomatic(Model.BattleSide.Ally, false);
                session.SetAutomatic(Model.BattleSide.Enemy, false);

                string primaryActorBattleId = session.Actors
                    .First(actor => actor.Side == Model.BattleSide.Ally &&
                        BattleData.PlayerIdentity(actor.ActorId) == (int)primaryActor).Id;
                for (int step = 0; step < 3000 && session.WaitingActor != primaryActorBattleId; step++)
                {
                    if (session.WaitingActor is { } otherWaiting)
                    {
                        Assert.That(session.Submit(otherWaiting, Model.BattleAction.Defend), Is.True,
                            $"Failed to defend non-primary waiting actor {otherWaiting} while waiting for {primaryActorBattleId}.");
                    }

                    session.Step();
                }

                Assert.That(session.WaitingActor, Is.EqualTo(primaryActorBattleId),
                    $"Expected primary actor {primaryActorBattleId} to own manual control (actual waiting={session.WaitingActor}).");

                // Ensure the primary player has enough MP to preview any granted EnemyPartyAll magic.
                var liveById = (IDictionary)Field(session, "_byId");
                object primaryLive = liveById[primaryActorBattleId];
                int[] attributes = (int[])Field(primaryLive, "Attributes");
                int requiredMp = Math.Max(attributes[2], aoeCandidates.Max(skill => skill.MpConsumeValue) + 50);
                attributes[2] = requiredMp;
                primaryLive.GetType().GetField("Mp", Members).SetValue(primaryLive, requiredMp);

                string normalEnemyId = session.Actors
                    .First(actor => actor.Side == Model.BattleSide.Enemy && actor.ActorId == normalEnemyInfo.Id).Id;
                string bossEnemyId = session.Actors
                    .First(actor => actor.Side == Model.BattleSide.Enemy && actor.ActorId == bossEnemyInfo.Id).Id;

                Model.BattleState bossThirdState = session.Definitions.Actors[bossEnemyId].ImmuneStates.Contains(Model.BattleState.PoisonResist)
                    ? Model.BattleState.LuckIncrease
                    : Model.BattleState.PoisonResist;
                ApplyBattleStatusForQa(session, normalEnemyId, Model.BattleState.Barrier, remove: false, duration: 4);
                ApplyBattleStatusForQa(session, normalEnemyId, Model.BattleState.AttackIncrease, remove: false, duration: 5);
                ApplyBattleStatusForQa(session, normalEnemyId, Model.BattleState.SpeedIncrease, remove: false, duration: 5);
                ApplyBattleStatusForQa(session, bossEnemyId, Model.BattleState.Barrier, remove: false, duration: 4);
                ApplyBattleStatusForQa(session, bossEnemyId, Model.BattleState.DefenseIncrease, remove: false, duration: 5);
                ApplyBattleStatusForQa(session, bossEnemyId, bossThirdState, remove: false,
                    duration: bossThirdState == Model.BattleState.PoisonResist ? null : 5,
                    permanent: bossThirdState == Model.BattleState.PoisonResist);

                var overlay = (BattleGameOverlay)Field(manager, "_overlay");
                var hud = (BattleHudView)Field(overlay, "_hud");
                var preview = (BattlePreview)Field(manager, "_view");
                Assert.That(overlay, Is.Not.Null);
                Assert.That(hud, Is.Not.Null);
                Assert.That(preview, Is.Not.Null);

                Vector2 screenSize = new(Screen.width, Screen.height);
                using var gui = new RuntimePersistentGuiHarness(() =>
                {
                    if (overlay != null && overlay.enabled)
                        Call(overlay, "OnGUI");
                });

                // Prime HUD focus for headless batchmode where Application.isFocused is false.
                Call(overlay, "LateUpdate");
                gui.Paint(screenSize);
                if (!Application.isFocused)
                    hud.SetInputFocus(true);

                // 1. Single-target normal enemy with Barrier + AttackIncrease + SpeedIncrease.
                hud.TakeNavigationInput(session);
                Assert.That(hud.Presenter.ChooseAction(Model.BattleAction.Attack), Is.True);
                Assert.That(hud.Presenter.HoverTarget(normalEnemyId), Is.True);
                yield return null;
                yield return null;
                Call(overlay, "LateUpdate");
                gui.Paint(screenSize);

                Assert.That(hud.VisiblePointerActors(session), Is.EqualTo(new[] { normalEnemyId }));
                AssertEnemyStatusVisibleOnRealHud(gui, screenSize, preview, session, hud, normalEnemyId,
                    new[] { Model.BattleState.AttackIncrease, Model.BattleState.SpeedIncrease, Model.BattleState.Barrier },
                    captureName: "C03-enemy-status-single");

                // 2. Switch target to Boss with hidden HP + Barrier + DefenseIncrease + PoisonResist.
                Model.BattleActorSnapshot bossSnapshot = session.Actors.Single(actor => actor.Id == bossEnemyId);
                Assert.That(session.Definitions.Actors[bossEnemyId].Boss, Is.True);
                string mask = new('?', Math.Clamp(bossSnapshot.MaxHp.ToString().Length, 3, 6));
                Assert.That(BattleHudView.HealthText(bossSnapshot, boss: true, session.ConcealsHealth(bossEnemyId)), Is.EqualTo($"{mask}/{mask}"));
                Assert.That(hud.Presenter.HoverTarget(bossEnemyId), Is.True);
                // A GUI event after LateUpdate cannot change the rendered battlefield.
                gui.Paint(screenSize);
                Assert.That(hud.TryGetPreparedPointerWorldPosition(normalEnemyId, out _), Is.True);
                Assert.That(hud.TryGetPreparedPointerWorldPosition(bossEnemyId, out _), Is.False);
                yield return null;
                yield return null;
                Call(overlay, "LateUpdate");
                gui.Paint(screenSize);

                Assert.That(hud.TryGetPreparedPointerWorldPosition(bossEnemyId, out _), Is.True);
                Assert.That(hud.VisiblePointerActors(session), Is.EqualTo(new[] { bossEnemyId }));
                AssertEnemyStatusVisibleOnRealHud(gui, screenSize, preview, session, hud, bossEnemyId,
                    new[] { Model.BattleState.DefenseIncrease, Model.BattleState.Barrier, bossThirdState },
                    captureName: "C03-enemy-status-boss-hidden-hp");

                // 3. Multi-target OpponentAll magic displays persistent statuses on both enemies simultaneously.
                hud.Presenter.Back();
                Assert.That(hud.Presenter.Page, Is.EqualTo(BattlePresentation.BattleHudPage.Commands),
                    $"Expected Back() from Targets to return to Commands (controller={hud.Presenter.Controller}, waiting={session.WaitingActor}).");
                Assert.That(hud.Presenter.Controller, Is.EqualTo(primaryActorBattleId),
                    $"Expected primary actor {primaryActorBattleId} to remain active controller before opening Magic.");
                hud.Presenter.Open(BattlePresentation.BattleHudPage.Magic);
                Assert.That(hud.Presenter.Page, Is.EqualTo(BattlePresentation.BattleHudPage.Magic),
                    $"Expected Open(Magic) to enter Magic page (controller={hud.Presenter.Controller}, waiting={session.WaitingActor}).");

                Model.BattleAbilityDefinition aoeAbility = session.Definitions.Skills.Values
                    .Where(ability => ability.IsMagic &&
                        ability.Range == Model.BattleTargetRange.OpponentAll &&
                        hud.Presenter.Reason(Model.BattleAction.Skill, ability.Id) == null)
                    .OrderBy(ability => ability.Id)
                    .FirstOrDefault();
                Assert.That(aoeAbility, Is.Not.Null,
                    () => $"No legal OpponentAll magic for controller={hud.Presenter.Controller} (waiting={session.WaitingActor}). Candidates: " +
                        string.Join("; ", aoeCandidates.Select(skill =>
                            $"{skill.Id}({skill.Name})={hud.Presenter.Reason(Model.BattleAction.Skill, (int)skill.Id)}")));

                string reasonBeforeChoose = hud.Presenter.Reason(Model.BattleAction.Skill, aoeAbility.Id);
                bool choseAoe = hud.Presenter.ChooseAbility(aoeAbility.Id);
                Assert.That(choseAoe, Is.True,
                    () => $"ChooseAbility({aoeAbility.Id} {aoeAbility.Name}) failed: page={hud.Presenter.Page}, " +
                        $"controller={hud.Presenter.Controller}, waiting={session.WaitingActor}, " +
                        $"reason={reasonBeforeChoose ?? "<null>"}, message={hud.Presenter.Message ?? "<null>"}.");
                Assert.That(hud.Presenter.Page, Is.EqualTo(BattlePresentation.BattleHudPage.Targets),
                    $"Expected ChooseAbility({aoeAbility.Id}) to enter Targets page.");
                yield return null;
                yield return null;
                Call(overlay, "LateUpdate");
                gui.Paint(screenSize);

                Assert.That(hud.VisiblePointerActors(session), Is.EquivalentTo(new[] { normalEnemyId, bossEnemyId }));
                AssertEnemyStatusVisibleOnRealHud(gui, screenSize, preview, session, hud, normalEnemyId,
                    new[] { Model.BattleState.AttackIncrease, Model.BattleState.SpeedIncrease, Model.BattleState.Barrier },
                    captureName: "C03-enemy-status-multi-target");
                AssertEnemyStatusVisibleOnRealHud(gui, screenSize, preview, session, hud, bossEnemyId,
                    new[] { Model.BattleState.DefenseIncrease, Model.BattleState.Barrier, bossThirdState },
                    captureName: null);
                hud.Presenter.Back();
                hud.Presenter.Back();

                // 4. Barrier removal clears its rendered icon cleanly on the exact same frozen prepared 3D frame.
                hud.TakeNavigationInput(session);
                Assert.That(hud.Presenter.ChooseAction(Model.BattleAction.Attack), Is.True);
                Assert.That(hud.Presenter.HoverTarget(normalEnemyId), Is.True);
                yield return null;
                yield return null;
                Call(overlay, "LateUpdate");
                gui.Paint(screenSize);

                var beforeRemovalIcons = new List<BattleHudLayout.SelectedStatusIcon>();
                BattleHudLayout.SelectedTargetLayout beforeRemovalLayout = ComputeSelectedLayout(
                    preview, session, hud, normalEnemyId, beforeRemovalIcons, out BattleHudViewport removalViewport);
                Rect barrierIconRect = beforeRemovalIcons.Single(icon => icon.State == Model.BattleState.Barrier).Rect;
                BattleHudLayout.SelectedStatusIcon[] expectedRemainingIcons = beforeRemovalIcons
                    .Where(icon => icon.State is Model.BattleState.AttackIncrease or Model.BattleState.SpeedIncrease)
                    .ToArray();
                Assert.That(expectedRemainingIcons.Length, Is.EqualTo(2));

                Color32[] beforeRemovalPixels = ReadHudPixels(gui, out int removalWidth, out int removalHeight, captureName: null);
                Color32[] noStatusBaselinePixels = CaptureWithoutActorStatusesInMemory(
                    gui, screenSize, preview, session, hud, normalEnemyId, beforeRemovalLayout.HealthBounds,
                    out int baseWidth, out int baseHeight);
                Assert.That((baseWidth, baseHeight), Is.EqualTo((removalWidth, removalHeight)));
                Assert.That(CountChangedPixels(beforeRemovalPixels, noStatusBaselinePixels, removalWidth, removalHeight,
                        removalViewport, barrierIconRect),
                    Is.GreaterThanOrEqualTo(15),
                    $"Expected Barrier icon to alter pixels inside {barrierIconRect} before removal.");

                ApplyBattleStatusForQa(session, normalEnemyId, Model.BattleState.Barrier, remove: true);
                Model.BattleActorSnapshot updatedNormal = session.Actors.Single(actor => actor.Id == normalEnemyId);
                Assert.That(updatedNormal.States.Any(status => status.State == Model.BattleState.Barrier), Is.False);

                // Repaint over the exact same frozen prepared 3D background without calling LateUpdate or Step.
                gui.Paint(screenSize);
                Color32[] afterRemovalPixels = ReadHudPixels(gui, out int afterWidth, out int afterHeight, captureName: null);
                Assert.That((afterWidth, afterHeight), Is.EqualTo((removalWidth, removalHeight)));
                Assert.That(CountChangedPixels(beforeRemovalPixels, afterRemovalPixels, removalWidth, removalHeight,
                        removalViewport, barrierIconRect),
                    Is.GreaterThanOrEqualTo(15),
                    $"Removing Barrier must change pixels inside its former rect {barrierIconRect}.");
                Assert.That(CountChangedPixels(afterRemovalPixels, noStatusBaselinePixels, removalWidth, removalHeight,
                        removalViewport, barrierIconRect),
                    Is.Zero,
                    $"Removed Barrier icon left lingering pixels inside {barrierIconRect} compared to same-background baseline.");
                foreach (BattleHudLayout.SelectedStatusIcon remaining in expectedRemainingIcons)
                {
                    Assert.That(CountChangedPixels(afterRemovalPixels, noStatusBaselinePixels, removalWidth, removalHeight,
                            removalViewport, remaining.Rect),
                        Is.GreaterThanOrEqualTo(15),
                        $"Remaining status icon {remaining.State} must stay visibly rendered inside {remaining.Rect}.");
                }

                // Also verify remaining icons continue to render across normal live frames after Barrier removal.
                yield return null;
                yield return null;
                Call(overlay, "LateUpdate");
                gui.Paint(screenSize);
                AssertEnemyStatusVisibleOnRealHud(gui, screenSize, preview, session, hud, normalEnemyId,
                    new[] { Model.BattleState.AttackIncrease, Model.BattleState.SpeedIncrease },
                    captureName: null);

                // Kill the normal enemy and verify dead enemy no longer appears in targets or renders status icons.
                KillBattleEnemyForQa(session, normalEnemyId);
                hud.Presenter.Synchronize(session);
                yield return null;
                yield return null;
                Call(overlay, "LateUpdate");
                gui.Paint(screenSize);

                Model.BattleActorSnapshot deadNormal = session.Actors.Single(actor => actor.Id == normalEnemyId);
                Assert.That(deadNormal.Alive, Is.False);
                Assert.That(hud.VisiblePointerActors(session), Does.Not.Contain(normalEnemyId));
                var iconsAfterDeath = new List<BattleHudLayout.SelectedStatusIcon>();
                BattleHudLayout.LayoutSelectedTarget(new Vector2(320f, 240f), new Vector2(800f, 600f), "0/100", deadNormal, iconsAfterDeath);
                Assert.That(iconsAfterDeath, Is.Empty);

                // A blank click must submit the whole spell with only the surviving enemy affected.
                hud.Presenter.Back();
                hud.Presenter.Open(BattlePresentation.BattleHudPage.Magic);
                Assert.That(hud.Presenter.ChooseAbility(aoeAbility.Id), Is.True);
                gui.Paint(screenSize);
                hud.SetInputFocus(true);
                Rect fieldRect = ((BattleHudViewport)Field(hud, "_viewport")).Viewport;
                string[] actorIds = session.Actors.Select(actor => actor.Id).ToArray();
                Vector2 blank = Enumerable.Range(1, 9)
                    .Select(x => fieldRect.min + Vector2.Scale(fieldRect.size, new Vector2(x * .1f, .1f)))
                    .First(point => preview.PickActor(point, fieldRect, actorIds) == null);
                Assert.That(hud.Presenter.Affected.Select(actor => actor.Id), Is.EquivalentTo(new[] { bossEnemyId }));
                int inputs = session.Inputs.Count;
                hud.SendPointer(BattlePresentation.BattleHudIntentKind.PointerDown, 0, blank, false);
                hud.SendPointer(BattlePresentation.BattleHudIntentKind.PointerUp, 0, blank, false);
                Model.BattleInput submitted = session.Inputs.Skip(inputs).Single(i => i.Kind == Model.BattleInputKind.Command);
                Assert.That(submitted.AbilityId, Is.EqualTo(aoeAbility.Id));
                Assert.That(submitted.Target, Is.Null);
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
        private static void ApplyBattleStatusForQa(
            Model.BattleSession session,
            string actorId,
            Model.BattleState state,
            bool remove,
            int? duration = null,
            bool permanent = false)
        {
            var liveById = (IDictionary)Field(session, "_byId");
            object actor = liveById[actorId];
            MethodInfo apply = typeof(Model.BattleSession).GetMethod("ApplyState", Members);
            Assert.That(apply, Is.Not.Null);
            bool applied = (bool)apply.Invoke(session, new object[] { actor, state, remove, duration, permanent, null, 0L, false });
            Assert.That(applied, Is.True, $"Failed to {(remove ? "remove" : "apply")} {state} on {actorId}.");
        }

        private static void KillBattleEnemyForQa(Model.BattleSession session, string actorId)
        {
            var liveById = (IDictionary)Field(session, "_byId");
            object actor = liveById[actorId];
            actor.GetType().GetField("Hp", Members).SetValue(actor, 0);
            actor.GetType().GetField("Alive", Members).SetValue(actor, false);
            actor.GetType().GetField("ModelAlive", Members).SetValue(actor, false);
            MethodInfo requestEnd = typeof(Model.BattleSession).GetMethod("RequestRoleEnd", Members);
            Assert.That(requestEnd, Is.Not.Null);
            requestEnd.Invoke(session, new object[] { actor });
        }

        private static BattleHudLayout.SelectedTargetLayout ComputeSelectedLayout(
            BattlePreview preview,
            Model.BattleSession session,
            BattleHudView hud,
            string actorId,
            List<BattleHudLayout.SelectedStatusIcon> icons,
            out BattleHudViewport viewport)
        {
            viewport = (BattleHudViewport)Field(hud, "_viewport");
            Model.BattleActorSnapshot actor = session.Actors.Single(entry => entry.Id == actorId);
            Assert.That(hud.TrySelectedHealthAnchor(session, preview, viewport.Viewport, actorId, out Vector2 screenPoint), Is.True,
                $"Expected actor {actorId} head pointer to project into battle viewport.");
            Assert.That(preview.TryActorSelectionPoint(actorId, viewport.Viewport, out Vector2 centerPoint), Is.True,
                $"Expected actor {actorId} center to project into battle viewport.");
            Assert.That(screenPoint.y, Is.LessThan(centerPoint.y),
                $"Expected selected HP anchor for {actorId} to float above actor center.");

            GUIStyle healthStyle = BattleHudView.SelectedHealthStyle();
            Assert.That(healthStyle.alignment, Is.EqualTo(TextAnchor.LowerLeft));
            Assert.That(healthStyle.normal.textColor, Is.EqualTo(Color.white));
            Assert.That(healthStyle.normal.background, Is.Null);

            bool boss = session.Definitions.Actors[actorId].Boss;
            string healthText = BattleHudView.HealthText(actor, boss, session.ConcealsHealth(actorId));
            Vector2? measured = BattleHudView.TryGetMeasuredSelectedHealthSize(healthText, out Vector2 cachedSize) ? cachedSize : null;
            return BattleHudLayout.LayoutSelectedTarget(
                viewport.ToCanvas(screenPoint), viewport.CanvasSize, healthText, actor, icons, measured);
        }

        private static Color32[] ReadHudPixels(
            RuntimePersistentGuiHarness gui,
            out int width,
            out int height,
            string captureName)
        {
            RenderTexture buffer = gui.RenderTarget;
            Assert.That(buffer, Is.Not.Null, "Real PlayMode HUD capture requires a GPU RenderTexture.");
            width = buffer.width;
            height = buffer.height;

            var image = new Texture2D(width, height, TextureFormat.RGBA32, false);
            RenderTexture previous = RenderTexture.active;
            try
            {
                RenderTexture.active = buffer;
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                image.Apply();

                if (!string.IsNullOrEmpty(captureName))
                {
                    string directory = Environment.GetEnvironmentVariable("PAL3_TEST_ARTIFACTS");
                    if (string.IsNullOrWhiteSpace(directory))
                        directory = Environment.GetEnvironmentVariable("PAL3_NATIVE_MENU_CAPTURES");
                    if (!string.IsNullOrWhiteSpace(directory))
                    {
                        Directory.CreateDirectory(directory);
                        string fileName = Constants.GameConstants.AppName + "-" + captureName + ".png";
                        File.WriteAllBytes(Path.Combine(directory, fileName), image.EncodeToPNG());
                    }
                }

                return image.GetPixels32();
            }
            finally
            {
                RenderTexture.active = previous;
                Object.DestroyImmediate(image);
            }
        }

        private static Color32[] CaptureWithoutActorStatusesInMemory(
            RuntimePersistentGuiHarness gui,
            Vector2 screenSize,
            BattlePreview preview,
            Model.BattleSession session,
            BattleHudView hud,
            string actorId,
            Rect expectedHealthBounds,
            out int width,
            out int height)
        {
            var liveById = (IDictionary)Field(session, "_byId");
            object liveActor = liveById[actorId];
            var liveStates = (Dictionary<Model.BattleState, Model.BattleStatusInstance>)Field(liveActor, "States");
            var saved = new List<KeyValuePair<Model.BattleState, Model.BattleStatusInstance>>(liveStates);
            try
            {
                liveStates.Clear();
                gui.Paint(screenSize);
                BattleHudLayout.SelectedTargetLayout baselineLayout = ComputeSelectedLayout(
                    preview, session, hud, actorId, new List<BattleHudLayout.SelectedStatusIcon>(), out _);
                Assert.That(baselineLayout.HealthBounds, Is.EqualTo(expectedHealthBounds),
                    $"Baseline HealthBounds must remain stationary for {actorId} so icon-rect diffs isolate status icons.");
                return ReadHudPixels(gui, out width, out height, captureName: null);
            }
            finally
            {
                liveStates.Clear();
                foreach (KeyValuePair<Model.BattleState, Model.BattleStatusInstance> entry in saved)
                    liveStates.Add(entry.Key, entry.Value);
                gui.Paint(screenSize);
            }
        }

        private static int CountChangedPixels(
            Color32[] first,
            Color32[] second,
            int width,
            int height,
            BattleHudViewport viewport,
            Rect canvasRect)
        {
            Vector2 origin = viewport.ToViewport(canvasRect.position);
            Vector2 size = canvasRect.size * viewport.Scale;
            Vector2 scale = new(width / (float)Screen.width, height / (float)Screen.height);
            int minX = Mathf.Max(0, Mathf.FloorToInt(origin.x * scale.x));
            int maxX = Mathf.Min(width, Mathf.CeilToInt((origin.x + size.x) * scale.x));
            int minY = Mathf.Max(0, Mathf.FloorToInt(origin.y * scale.y));
            int maxY = Mathf.Min(height, Mathf.CeilToInt((origin.y + size.y) * scale.y));

            int changed = 0;
            for (int y = minY; y < maxY; y++)
            {
                int row = (height - 1 - y) * width;
                for (int x = minX; x < maxX; x++)
                {
                    Color32 a = first[row + x];
                    Color32 b = second[row + x];
                    int diff = Math.Abs(a.r - b.r) + Math.Abs(a.g - b.g) + Math.Abs(a.b - b.b);
                    if (diff >= 24)
                        changed++;
                }
            }

            return changed;
        }

        private static void AssertEnemyStatusVisibleOnRealHud(
            RuntimePersistentGuiHarness gui,
            Vector2 screenSize,
            BattlePreview preview,
            Model.BattleSession session,
            BattleHudView hud,
            string actorId,
            Model.BattleState[] requiredStates,
            string captureName)
        {
            gui.Paint(screenSize);
            var icons = new List<BattleHudLayout.SelectedStatusIcon>();
            BattleHudLayout.SelectedTargetLayout layout = ComputeSelectedLayout(
                preview, session, hud, actorId, icons, out BattleHudViewport viewport);
            Assert.That(layout.StatusCount, Is.GreaterThanOrEqualTo(requiredStates.Length));
            foreach (Model.BattleState expected in requiredStates)
            {
                Assert.That(icons.Any(icon => icon.State == expected), Is.True,
                    $"Expected status icon {expected} in selected layout for {actorId}.");
            }

            Color32[] withStatuses = ReadHudPixels(gui, out int width, out int height, captureName);
            Assert.That(withStatuses.Select(c => (c.r, c.g, c.b)).Distinct().Take(65).Count(), Is.GreaterThan(64),
                "Real PlayMode battle HUD frame must contain the rendered 3D battlefield and HUD.");

            // Compare against an in-memory no-status baseline painted over the exact same
            // frozen prepared 3D scene (no LateUpdate/Step), proving each icon actually paints
            // pixels inside its rect rather than passing on background brightness.
            Color32[] withoutStatuses = CaptureWithoutActorStatusesInMemory(
                gui, screenSize, preview, session, hud, actorId, layout.HealthBounds, out int baseWidth, out int baseHeight);
            Assert.That((baseWidth, baseHeight), Is.EqualTo((width, height)));

            foreach (Model.BattleState expected in requiredStates)
            {
                BattleHudLayout.SelectedStatusIcon icon = icons.Single(entry => entry.State == expected);
                int changed = CountChangedPixels(withStatuses, withoutStatuses, width, height, viewport, icon.Rect);
                Assert.That(changed, Is.GreaterThanOrEqualTo(15),
                    $"Expected status icon {expected} to alter rendered pixels inside {icon.Rect} vs same-background baseline for {actorId} (changed={changed}).");
            }
        }
#endif
    }
}
