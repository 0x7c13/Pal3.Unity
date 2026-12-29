// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using Battle;
    using Battle.Presentation;
    using NUnit.Framework;
    using UnityEngine;

    public sealed partial class BattleHudRenderingTests
    {
        private static string StartFormation20(BattleEditorSession editor, bool blockedFire = false)
        {
            editor.Load(DataRoot(), 936);
            var scenario = new BattleScenario { Variant = BattleData.Variant, Scene = editor.Data.Scenes.First(), DataFingerprint = editor.Data.Fingerprint, Encounter = BattleEncounter.AllyAmbush };
            scenario.Participants.Add(editor.Data.CreateParticipant(101, BattleSide.Ally, BattleSlot.Water));
            if (blockedFire)
            {
                BattleParticipant blocker = editor.Data.CreateParticipant(102, BattleSide.Ally, BattleSlot.Fire);
                blocker.Statuses.Add(new BattleStatus { Id = (int)BattleState.Paralysis, Rounds = 99 });
                scenario.Participants.Add(blocker);
            }
            int enemy = editor.Data.Database.CombatActorInfos.Keys.First(id => BattleAnimationCatalog.IsBasicEnemy(editor.Data, id));
            scenario.Participants.Add(editor.Data.CreateParticipant(enemy, BattleSide.Enemy, BattleSlot.Water));
            foreach (BattleParticipant participant in scenario.Participants)
            {
                participant.Attributes[0] = 5000;
                participant.Vitals[0] = 5000;
            }
            editor.StartBattle(scenario);
            editor.Preview.Audio.Muted = editor.Preview.Effects.Muted = true;
            for (int tick = 0; tick < 2000 && editor.Battle.WaitingActor == null; tick++)
                editor.StepBattle();
            string actor = editor.Battle.WaitingActor;
            Assert.That(actor, Is.Not.Null);
            Assert.That(editor.Battle.BeginFormation(actor), Is.True);
            return actor;
        }

        private static List<(string Id, Rect Rect)> Formation20Controls(BattleHudView view) =>
            (List<(string Id, Rect Rect)>)typeof(BattleHudView).GetField("_hitControls", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(view);

        private static void AssertFormation20GhostQuad(Canvas canvas, Rect source, Vector2 topLeft, bool touch)
        {
            var viewport = new BattleHudViewport(canvas.Area, canvas.SafeInsets);
            var layout = (BattleHudLayout)typeof(BattleHudView).GetField("_layout", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(canvas.View);
            var textures = (IDictionary<string, Texture2D>)typeof(BattleHudView).GetField("_spriteTextures", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(canvas.View);
            Texture2D face = textures[layout.FormationFace(0, false)];
            Assert.That(face, Is.Not.Null, "The independent reference must use the loaded original protagonist face.");
            // Native UIButton scales about its rectangle center, but samples the
            // original 40x38 crop. Do not read the production drag visual rectangle
            // or call its Sprite/SpriteUv helpers for this independent GPU oracle.
            Rect enlarged = new(viewport.ToViewport(topLeft - source.size * .2f), source.size * (1.4f * viewport.Scale));
            Rect sample = enlarged;
            sample.position -= new Vector2(3, 3);
            sample.size += new Vector2(6, 6);
            Color32[] actual = canvas.ReadPixels(sample);
            canvas.Capture("Feedback20", touch ? "drag-touch-actual" : "drag-mouse-actual");
            try
            {
                canvas.PaintOverlay = () =>
                {
                    UnityEditor.EditorGUI.DrawRect(sample, new Color(0, .65f, .2f));
                    Color saved = GUI.color;
                    GUI.color = Color.white;
                    GUI.DrawTextureWithTexCoords(enlarged, face, new Rect(0, 0, 40f / face.width, 38f / face.height), true);
                    GUI.color = saved;
                };
                canvas.Paint();
                Color32[] expected = canvas.ReadPixels(sample);
                Assert.That(expected.Length, Is.EqualTo(actual.Length));
                int differing = actual.Zip(expected, (a, b) => Math.Max(Math.Abs(a.r - b.r), Math.Max(Math.Abs(a.g - b.g), Math.Abs(a.b - b.b))))
                    .Count(delta => delta > 12);
                Assert.That(differing / (float)actual.Length, Is.LessThan(.015f),
                    "The actual moving face must match an independent 1.4x native quad with fixed 40x38 source UV; merely moving a 1x face is insufficient.");
                canvas.Capture("Feedback20", touch ? "drag-touch-reference" : "drag-mouse-reference");
            }
            finally
            {
                canvas.PaintOverlay = null;
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FormationOutsideTapRestoresLineupWithoutSpendingTheTurn(bool touch)
        {
            using var editor = new BattleEditorSession();
            string actor = StartFormation20(editor);
            using var canvas = new Canvas(editor) { Area = new Rect(20, 35, 1280, 850), Touch = touch };
            canvas.Paint();
            var viewport = new BattleHudViewport(canvas.Area, canvas.SafeInsets);
            Vector2 blank = viewport.SafeRect.center + new Vector2(260, -80);

            void Tap(Vector2 down, Vector2 up)
            {
                canvas.View.SendPointer(BattleHudIntentKind.PointerDown, 420, down, touch);
                canvas.View.SendPointer(BattleHudIntentKind.PointerUp, 420, up, touch);
                canvas.Paint();
            }

            Tap(blank, blank + Vector2.up * 90);
            Assert.That(editor.Battle.ActiveFormationController, Is.EqualTo(actor));
            Tap(blank, blank);
            Assert.That(editor.Battle.ActiveFormationController, Is.Null);
            Assert.That(editor.Battle.WaitingActor, Is.EqualTo(actor));

            Assert.That(editor.Battle.BeginFormation(actor), Is.True);
            canvas.Paint();
            Assert.That(editor.Battle.SwapFormation(actor, BattleSlot.Fire), Is.True);
            canvas.Paint();
            Tap(blank, blank + Vector2.up * 90);
            Assert.That(editor.Battle.HasFormationChanges, Is.True);
            Vector2 outside = viewport.SafeRect.min + new Vector2(60, 20);
            Tap(outside, outside);
            Assert.That(canvas.View.Presenter.Page, Is.EqualTo(BattleHudPage.Commands));
            Assert.That(editor.Battle.ActiveFormationController, Is.Null);
            Assert.That(editor.Battle.WaitingActor, Is.EqualTo(actor));
            Assert.That(editor.Battle.Actors.Single(a => a.Id == actor).Slot, Is.EqualTo(BattleSlot.Water));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FormationEscapeAndGamepadCancelRestoreLineupWithActorSelected(bool gamepad)
        {
            using var editor = new BattleEditorSession();
            string actor = StartFormation20(editor);
            using var canvas = new Canvas(editor) { Area = new Rect(20, 35, 1280, 850) };
            Assert.That(editor.Battle.SwapFormation(actor, BattleSlot.Fire), Is.True);
            canvas.Paint();
            Assert.That(canvas.View.SendIntent(new BattleHudIntent(BattleHudIntentKind.Confirm, "actor:" + actor)), Is.True);
            if (gamepad)
                Assert.That(canvas.View.SendGamepadIntent(new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Cancel)), Is.True);
            else
                canvas.SendEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.Escape });
            canvas.Paint();
            Assert.That(canvas.View.Presenter.Page, Is.EqualTo(BattleHudPage.Commands));
            Assert.That(editor.Battle.WaitingActor, Is.EqualTo(actor));
            Assert.That(editor.Battle.Actors.Single(a => a.Id == actor).Slot, Is.EqualTo(BattleSlot.Water));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NativeFormationDragFollowsGrabOffsetAndDropsByFaceOverlapRatherThanPointer(bool touch)
        {
            using var editor = new BattleEditorSession();
            string actor = StartFormation20(editor);
            using var canvas = new Canvas(editor) { Area = new Rect(20, 35, 1280, 850), Touch = touch, PixelOracle = true };
            canvas.Paint();
            var viewport = new BattleHudViewport(canvas.Area, canvas.SafeInsets);
            Rect source = Formation20Controls(canvas.View).Single(c => c.Id == "actor:" + actor).Rect;
            Rect target = Formation20Controls(canvas.View).Single(c => c.Id == "slot:" + (int)BattleSlot.Fire).Rect;
            Vector2 grab = new(source.width - 2, source.height * .5f);
            Vector2 down = viewport.ToViewport(source.position + grab);
            Vector2 freeTopLeft = new(420, 190);
            var freeRect = new Rect(viewport.ToViewport(freeTopLeft), source.size * viewport.Scale);
            Color32[] before = canvas.ReadPixels(freeRect);
            Assert.That(canvas.View.SendPointer(BattleHudIntentKind.PointerDown, 420, down, touch), Is.True);
            canvas.View.SendPointer(BattleHudIntentKind.PointerMove, 420, viewport.ToViewport(freeTopLeft + grab), touch);
            canvas.Paint();
            Color32[] shown = canvas.ReadPixels(freeRect);
            Assert.That(before.Zip(shown, (a, b) => System.Math.Abs(a.r - b.r) + System.Math.Abs(a.g - b.g) + System.Math.Abs(a.b - b.b)).Count(d => d > 20), Is.GreaterThan(40),
                "The moving portrait must reach GPU pixels away from its original slot.");
            AssertFormation20GhostQuad(canvas, source, freeTopLeft, touch);
            Vector2 releaseCanvas = new(target.xMax + 12, target.center.y);
            Vector2 release = viewport.ToViewport(releaseCanvas);
            Assert.That(target.Contains(releaseCanvas), Is.False);
            Assert.That(canvas.View.SendPointer(BattleHudIntentKind.PointerMove, 420, release, touch), Is.True);
            canvas.Paint();
            Assert.That(editor.Battle.Actors.Single(a => a.Id == actor).Slot, Is.EqualTo(BattleSlot.Water));
            var position = (Vector2)typeof(BattleHudView).GetField("_formationDragPosition", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(canvas.View);
            Assert.That(Vector2.Distance(position, releaseCanvas - grab), Is.LessThanOrEqualTo(.0001f),
                "Viewport scaling may round a grab offset by a fraction of a logical pixel.");
            Assert.That(canvas.View.SendPointer(BattleHudIntentKind.PointerUp, 420, release, touch), Is.True);
            Assert.That(editor.Battle.Actors.Single(a => a.Id == actor).Slot, Is.EqualTo(BattleSlot.Fire),
                "Pointer outside the target still drops when the restored face overlaps it.");
            canvas.Paint();
            Assert.That(editor.Battle.Events.Count(e => e.Kind == BattleEventKind.FormationChanged), Is.EqualTo(1));
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void NativeFormationNavigationSelectionThenPointerSlotOrEndIsNotAnActorDrag(bool touch, bool end)
        {
            using var editor = new BattleEditorSession();
            string actor = StartFormation20(editor);
            using var canvas = new Canvas(editor) { Area = new Rect(20, 35, 1280, 850), Touch = touch };
            canvas.Paint();
            var viewport = new BattleHudViewport(canvas.Area, canvas.SafeInsets);
            Rect source = Formation20Controls(canvas.View).Single(c => c.Id == "actor:" + actor).Rect;
            // Populate the previous drag projection with this same actor. Merely
            // gating initialization must not let these stale fields claim a later
            // non-actor press after navigation has selected the actor again.
            Assert.That(canvas.View.SendPointer(BattleHudIntentKind.PointerDown, 440, viewport.ToViewport(source.center), touch), Is.True);
            Assert.That(canvas.View.SendPointer(BattleHudIntentKind.PointerCancel, 440, viewport.ToViewport(source.center), touch), Is.True);
            if (touch)
                canvas.View.TakeGamepadInput(editor.Battle);
            else
                canvas.View.TakeNavigationInput(editor.Battle);
            Assert.That(canvas.View.Presenter.SetFocus("actor:" + actor), Is.True);
            Assert.That(canvas.View.Presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Confirm)), Is.True);
            Assert.That(canvas.View.Presenter.FormationActor, Is.EqualTo(actor));
            Assert.That(canvas.View.Presenter.CapturedPointerId, Is.Null);
            Assert.That(canvas.View.Presenter.PressedControlId, Is.Null);
            canvas.Paint();
            string destination = end ? "end" : "slot:" + (int)BattleSlot.Fire;
            Rect hit = Formation20Controls(canvas.View).Single(c => c.Id == destination).Rect;
            Vector2 point = viewport.ToViewport(hit.center);
            Assert.That(canvas.View.SendPointer(BattleHudIntentKind.PointerDown, 441, point, touch), Is.True);
            Assert.That(canvas.View.Presenter.PressedControlId, Is.EqualTo(destination));
            Assert.That(canvas.View.SendPointer(BattleHudIntentKind.PointerUp, 441, point, touch), Is.True,
                "A destination/confirmation click after navigation selection must retain its own control identity.");
            if (end)
                Assert.That(editor.Battle.ActiveFormationController, Is.Null);
            else
            {
                Assert.That(editor.Battle.Actors.Single(a => a.Id == actor).Slot, Is.EqualTo(BattleSlot.Fire));
                Assert.That(editor.Battle.Events.Count(e => e.Kind == BattleEventKind.FormationChanged), Is.EqualTo(1));
            }
            Assert.That(canvas.View.Presenter.CapturedPointerId, Is.Null);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NativeFormationDragTiedOverlapKeepsNativeSlotOrderAndDoesNotSkipIllegalWinner(bool blocked)
        {
            using var editor = new BattleEditorSession();
            string actor = StartFormation20(editor, blocked);
            using var canvas = new Canvas(editor) { Area = new Rect(20, 35, 800, 600), SafeInsets = Vector4.zero };
            canvas.Paint();
            var viewport = new BattleHudViewport(canvas.Area, canvas.SafeInsets);
            var controls = Formation20Controls(canvas.View);
            Rect source = controls.Single(c => c.Id == "actor:" + actor).Rect;
            Rect fire = controls.Single(c => c.Id == "slot:" + (int)BattleSlot.Fire).Rect;
            Rect center = controls.Single(c => c.Id == "slot:" + (int)BattleSlot.Center).Rect;
            Vector2 topLeft = new((fire.xMax + center.xMin - source.width) / 2f,
                (fire.yMin + center.yMax - source.height) / 2f);
            Vector2 grab = source.size / 2;
            canvas.View.SendPointer(BattleHudIntentKind.PointerDown, 425, viewport.ToViewport(source.center));
            canvas.View.SendPointer(BattleHudIntentKind.PointerMove, 425, viewport.ToViewport(topLeft + grab));
            canvas.View.SendPointer(BattleHudIntentKind.PointerUp, 425, viewport.ToViewport(topLeft + grab));
            Assert.That(editor.Battle.Actors.Single(a => a.Id == actor).Slot, Is.EqualTo(blocked ? BattleSlot.Water : BattleSlot.Fire),
                "An equal-area tie keeps native slot order; an illegal winner cannot fall through to the legal center slot.");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NativeFormationDragOutsideAndCancelCannotSnapToAnUnrelatedSlot(bool cancel)
        {
            using var editor = new BattleEditorSession();
            string actor = StartFormation20(editor);
            using var canvas = new Canvas(editor) { Area = new Rect(20, 35, 1280, 850), Touch = true };
            canvas.Paint();
            var viewport = new BattleHudViewport(canvas.Area, canvas.SafeInsets);
            Rect source = Formation20Controls(canvas.View).Single(c => c.Id == "actor:" + actor).Rect;
            Assert.That(canvas.View.SendPointer(BattleHudIntentKind.PointerDown, 430, viewport.ToViewport(source.center), true), Is.True);
            Vector2 outside = viewport.ToViewport(new Vector2(650, 100));
            canvas.View.SendPointer(BattleHudIntentKind.PointerMove, 431, outside, true);
            Assert.That(canvas.View.SendPointer(BattleHudIntentKind.PointerMove, 430, outside, true), Is.True);
            canvas.View.SendPointer(cancel ? BattleHudIntentKind.PointerCancel : BattleHudIntentKind.PointerUp, 430, outside, true);
            Assert.That(editor.Battle.Actors.Single(a => a.Id == actor).Slot, Is.EqualTo(BattleSlot.Water));
            Assert.That(editor.Battle.Events.Any(e => e.Kind == BattleEventKind.FormationChanged), Is.False);
        }
    }
}
