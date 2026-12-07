// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor.Tests
{
    using System;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using Battle;
    using Battle.Presentation;
    using NUnit.Framework;
    using UnityEngine;

    [Category("LocalGameData")]
    [Category("OffscreenGraphics")]
    public sealed class BattleHudRuntimeIsolationTests
    {
        private const BindingFlags NonPublicInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        private static BattleEditorSession CreateSession(out string allyB, out string enemy)
        {
            string root = Environment.GetEnvironmentVariable(BattleData.Variant + "_TEST_DATA_ROOT");
            if (string.IsNullOrEmpty(root))
            {
                root = Path.GetFullPath(Path.Combine(Application.dataPath, "../../Game Data", BattleData.Variant));
            }

            if (!Directory.Exists(root))
            {
                Assert.Ignore("Local game data directory is required.");
            }

            var session = new BattleEditorSession();
            session.Load(root, 936);
            var scenario = new BattleScenario
            {
                Variant = BattleData.Variant,
                Scene = session.Data.Scenes.First(),
                DataFingerprint = session.Data.Fingerprint,
                Encounter = BattleEncounter.AllyAmbush,
                ToonRendering = false,
                Music = "NONE"
            };
            scenario.Participants.Add(session.Data.CreateTestParticipant(101, BattleSide.Ally, BattleSlot.Water));
            int secondAllyId = session.Data.Database.CombatActorInfos.Keys
                .First(id => id != 101 && BattleData.PlayerIdentity(id) is >= 0 and < 5);
            scenario.Participants.Add(session.Data.CreateTestParticipant(secondAllyId, BattleSide.Ally, BattleSlot.Fire));
            int enemyId = session.Data.Database.CombatActorInfos.Keys
                .First(id => BattleAnimationCatalog.IsBasicEnemy(session.Data, id));
            scenario.Participants.Add(session.Data.CreateParticipant(enemyId, BattleSide.Enemy, BattleSlot.Water));
            allyB = scenario.Participants[1].InstanceId;
            enemy = scenario.Participants[2].InstanceId;
            session.StartBattle(scenario);
            session.Preview.Audio.Muted = session.Preview.Effects.Muted = true;
            Vector3 center = session.Battle.Actors
                .Select(actor => BattleAnimationCatalog.UnityPosition(actor.Position))
                .Aggregate(Vector3.zero, (sum, value) => sum + value) / session.Battle.Actors.Count;
            session.Preview.View.SetCamera(center + new Vector3(9, 9, -14), center + Vector3.up, 50);
            return session;
        }

        private static BattleHudView BoundHud(BattleEditorSession session, bool touch, Rect viewport, bool allowToolAiEditing)
        {
            var hud = new BattleHudView(simulateTouchWithMouse: false, allowToolAiEditing: allowToolAiEditing);
            hud.BindBattle(session.Battle, session.Data, session.Preview, null, null);
            typeof(BattleHudView).GetField("_viewport", NonPublicInstance).SetValue(hud, new BattleHudViewport(viewport, default));
            typeof(BattleHudView).GetField("_interaction", NonPublicInstance).SetValue(hud, new BattleHudInteractionProfile(touch));
            hud.SetInputFocus(true);
            return hud;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RuntimeAiHudBlocksEnemyAndAllyHoverTapAndCycleAndDismissesOnEnemyClick(bool touch)
        {
            using var session = CreateSession(out string allyB, out string enemy);
            var viewport = new Rect(0, 0, 800, 600);
            session.Preview.View.SetViewportContext(viewport);
            BattleHudView hud = BoundHud(session, touch, viewport, allowToolAiEditing: false);
            BattleSession battle = session.Battle;
            string controller = battle.WaitingActor;
            Assert.That(controller, Is.Not.Null);
            battle.SetAiProfile(enemy, 63);
            int enemyProfile = battle.GetAiProfile(enemy);
            int allyBProfile = battle.GetAiProfile(allyB);
            int controllerProfile = battle.GetAiProfile(controller);

            Assert.That(hud.SendIntent(new BattleHudIntent(BattleHudIntentKind.Confirm, "ai")), Is.True);
            Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Ai));
            Assert.That(hud.Presenter.AiActor, Is.EqualTo(controller));
            Assert.That(hud.VisiblePointerActors(battle), Is.EqualTo(new[] { controller }));

            // Keyboard Tab and Gamepad LB/RB cannot cycle to enemies or other allies.
            Assert.That(hud.SendIntent(new BattleHudIntent(BattleHudIntentKind.CycleNext)), Is.False);
            Assert.That(hud.SendIntent(new BattleHudIntent(BattleHudIntentKind.CyclePrevious)), Is.False);
            Assert.That(hud.SendGamepadIntent(new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.NextSection)), Is.False);
            Assert.That(hud.SendGamepadIntent(new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.PreviousSection)), Is.False);
            Assert.That(hud.Presenter.AiActor, Is.EqualTo(controller));

            // Hovering and tapping on the enemy or other ally model cannot select ai-actor:*;
            // tapping outside the native AI panel over an enemy dismisses the panel instead.
            Assert.That(session.Preview.TryActorSelectionPoint(enemy, viewport, out Vector2 enemyPoint), Is.True);
            hud.SendMouseHover(enemyPoint);
            Assert.That(hud.Presenter.AiActor, Is.EqualTo(controller));
            Assert.That(hud.VisiblePointerActors(battle), Is.EqualTo(new[] { controller }));

            hud.SendPointer(BattleHudIntentKind.PointerDown, 1, enemyPoint);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 1, enemyPoint);
            Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Commands));
            Assert.That(battle.GetAiProfile(enemy), Is.EqualTo(enemyProfile));
            Assert.That(battle.GetAiProfile(allyB), Is.EqualTo(allyBProfile));

            // Re-opening AI panel still permits costed acting-role AiControl.
            Assert.That(hud.SendIntent(new BattleHudIntent(BattleHudIntentKind.Confirm, "ai")), Is.True);
            Assert.That(hud.SendIntent(new BattleHudIntent(BattleHudIntentKind.Confirm, "flag:5")), Is.True);
            int expectedController = BattleHudPresenter.ToggleAiFlag(controllerProfile, 5);
            Assert.That(hud.SendIntent(new BattleHudIntent(BattleHudIntentKind.Confirm, "end")), Is.True);
            Assert.That(battle.GetAiProfile(controller), Is.EqualTo(expectedController));
            Assert.That(battle.GetAiProfile(enemy), Is.EqualTo(enemyProfile));
            Assert.That(battle.GetAiProfile(allyB), Is.EqualTo(allyBProfile));
            Assert.That(battle.Inputs.Any(input => input.Kind == BattleInputKind.AiControl && input.Actor == controller && input.AiFlags == expectedController), Is.True);
        }

        [Test]
        public void FocusLossDuringBlockedPointerCaptureClearsCaptureAndRecoversForHoverAndNewFinger()
        {
            using var session = CreateSession(out _, out string enemy);
            var viewport = new Rect(0, 0, 800, 600);
            session.Preview.View.SetViewportContext(viewport);
            BattleHudView hud = BoundHud(session, touch: true, viewport, allowToolAiEditing: false);
            BattleSession battle = session.Battle;
            string controller = battle.WaitingActor;
            Assert.That(hud.SendIntent(new BattleHudIntent(BattleHudIntentKind.Confirm, "attack")), Is.True);
            Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Targets));
            Assert.That(session.Preview.TryActorSelectionPoint(enemy, viewport, out Vector2 enemyPoint), Is.True);

            hud.SendPointer(BattleHudIntentKind.PointerDown, 1, enemyPoint);
            Assert.That(hud.Presenter.CapturedPointerId, Is.EqualTo(1));

            // Simulate pending-input suspension (e.g. hurt / modal) where WaitingActor != Controller
            // while Controller is retained, followed by focus loss (CancelInput -> PointerCancel).
            object rawActors = typeof(BattleSession).GetField("_byId", NonPublicInstance).GetValue(battle);
            object rawController = rawActors.GetType().GetProperty("Item").GetValue(rawActors, new object[] { controller });
            FieldInfo hurtField = rawController.GetType().GetField("HurtUntil");
            int savedHurt = (int)hurtField.GetValue(rawController);
            try
            {
                hurtField.SetValue(rawController, checked((int)battle.SimulationTick + 10));
                Assert.That(battle.WaitingActor, Is.Not.EqualTo(controller));
                Assert.That(battle.PendingInputActor, Is.EqualTo(controller));

                hud.SetInputFocus(false);
                Assert.That(hud.Presenter.CapturedPointerId, Is.Null);
                Assert.That(hud.Presenter.FormationActor, Is.Null);
                Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Targets));
                Assert.That(hud.Presenter.Target, Is.EqualTo(enemy));
                Assert.That(hud.CanChangeInteractionProfile, Is.True);
            }
            finally
            {
                hurtField.SetValue(rawController, savedHurt);
            }

            Assert.That(battle.WaitingActor, Is.EqualTo(controller));
            hud.SetInputFocus(true);
            hud.BindBattle(battle, session.Data, session.Preview, null, null);
            Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Targets));
            Assert.That(hud.Presenter.Target, Is.EqualTo(enemy));

            // Mouse hover works again without being blocked by stale capture.
            hud.SendMouseHover(enemyPoint);
            Assert.That(hud.Presenter.Target, Is.EqualTo(enemy));

            // A different finger can press and confirm without being swallowed as a retired pointer.
            hud.SendPointer(BattleHudIntentKind.PointerDown, 2, enemyPoint);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 2, enemyPoint);
            Assert.That(battle.Inputs.Any(input => input.Kind == BattleInputKind.Command && input.Actor == controller && input.Target == enemy), Is.True);
        }
    }
}
