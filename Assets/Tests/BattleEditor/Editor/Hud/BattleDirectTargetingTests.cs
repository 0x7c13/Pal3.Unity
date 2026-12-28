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
    using Pal3.Tests.EditorSupport;
    using UnityEngine;
    using UnityEngine.TestTools;
    using Object = UnityEngine.Object;

    public sealed class BattleDirectNavigationTests
    {
        [TestCase(BattleHudDirection.Up, "skills")]
        [TestCase(BattleHudDirection.UpRight, "protection")]
        [TestCase(BattleHudDirection.Right, "defend")]
        [TestCase(BattleHudDirection.DownRight, "flee")]
        [TestCase(BattleHudDirection.Down, "items")]
        [TestCase(BattleHudDirection.DownLeft, "formation")]
        [TestCase(BattleHudDirection.Left, "magic")]
        [TestCase(BattleHudDirection.UpLeft, "ai")]
        public void RingDirectionSelectsItsNativePositionWithoutSubmitting(BattleHudDirection direction, string expected)
        {
            foreach (string variant in new[] { "PAL3", "PAL3A" })
            {
                var battle = BattleHudTests.Session(variant);
                var presenter = new BattleHudPresenter();
                presenter.Synchronize(battle);
                int inputs = battle.Inputs.Count;
                presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Navigate, direction: BattleHudDirection.Down));
                Assert.That(presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Navigate, direction: direction)), Is.True);
                Assert.That(presenter.FocusedId, Is.EqualTo(expected));
                Assert.That(battle.Inputs.Count, Is.EqualTo(inputs));
                presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Primary));
                Assert.That(presenter.FocusedId, Is.EqualTo("attack"));
            }
        }

        [Test]
        public void AiDefaultsToTheCurrentControllerInsteadOfTheFirstActor()
        {
            var battle = BattleHudTests.Session();
            Assert.That(battle.RequestAiNormal(battle.WaitingActor), Is.True);
            for (int step = 0; step < 500 && (battle.WaitingActor == null || battle.WaitingActor == "A"); step++)
                battle.Step();
            Assert.That(battle.WaitingActor, Is.Not.Null.And.Not.EqualTo("A"));
            var presenter = new BattleHudPresenter();
            presenter.Synchronize(battle);
            presenter.Open(BattleHudPage.Ai);
            Assert.That(presenter.FocusedId, Is.EqualTo("flag:0"));
            Assert.That(presenter.AiActor, Is.EqualTo(battle.WaitingActor));
            Assert.That(BattleHudView.PointerActors(battle, presenter), Is.EqualTo(new[] { battle.WaitingActor }));
        }

        [Test]
        public void TargetsUseProjectedDirectionsAndHaveNoHiddenBackControl()
        {
            var battle = BattleHudTests.Session();
            var presenter = new BattleHudPresenter();
            presenter.Synchronize(battle);
            presenter.ChooseAction(BattleAction.Attack);
            // Projected actor positions override earlier controls for the same ID.
            presenter.SetFocusLayout(new[] { ("target:E2", 0f, 0f), ("target:E", 100f, 100f), ("target:E2", 200f, 90f), ("target:E3", 150f, 200f) });
            Assert.That(presenter.FocusItems().Select(item => item.Id), Does.Not.Contain("back"));
            presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Navigate, direction: BattleHudDirection.Right));
            Assert.That(presenter.Target, Is.EqualTo("E2"));
            presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Navigate, direction: BattleHudDirection.Down));
            Assert.That(presenter.Target, Is.EqualTo("E3"));
            Assert.That(battle.Inputs.Count(input => input.Kind == BattleInputKind.Command), Is.Zero);
        }
    }

    [Category("LocalGameData")]
    [Category("OffscreenGraphics")]
    public sealed class BattleDirectTargetingTests
    {
        private BattleEditorSession _editor;
        private SelectionCanvas _canvas;
        private string _enemy;

        private sealed class SelectionCanvas : IDisposable
        {
            private static readonly Vector2 Size = new(1260, 850);
            private readonly OffscreenGui _gui;
            private readonly BattleEditorSession _editor;

            public readonly BattleHudView Hud = new();
            public Rect Area = new(20, 30, 800, 600);
            public bool Touch;
            public int Repaints;
            public double Clock;
            public int DrawerClicks;
            public Vector2? Pointer;

            public SelectionCanvas(BattleEditorSession editor)
            {
                _editor = editor;
                _gui = new OffscreenGui(Draw);
            }

            public RenderTexture RenderTarget => _gui.RenderTarget;

            public void Paint()
            {
                int previous = Repaints;
                _gui.Paint(Size);
                Assert.That(Repaints, Is.GreaterThan(previous));
            }

            public Rect AbilityRow(int id)
            {
                var controls = (System.Collections.Generic.List<(string Id, Rect Rect)>)typeof(BattleHudView)
                    .GetField("_hitControls", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(Hud);
                return controls.Single(control => control.Id == "ability:" + id).Rect;
            }

            public void SendEvent(Event input) => _gui.SendEvent(input, Size);

            public void Dispose() => _gui.Dispose();

            private void Draw()
            {
                if (Pointer is { } point)
                    Event.current.mousePosition = point;
                _editor.Preview.View.SetViewportContext(Area);
                if (Event.current.type != EventType.Repaint)
                    DrawHud();
                Hud.PreparePointers(_editor.Battle, _editor.Data, _editor.Preview, Clock);
                _editor.Preview.View.Draw(Area);
                if (Event.current.type == EventType.Repaint)
                {
                    DrawHud();
                    Repaints++;
                }
                if (GUI.Button(new Rect(Area.xMax + 4, Area.y + 24, 180, 24), "Drawer test"))
                    DrawerClicks++;
            }

            private void DrawHud() => Hud.Draw(_editor.Battle, _editor.Data, _editor.Preview, Area,
                () => _editor.SyncBattle(), _ => { }, interaction: new BattleHudInteractionProfile(Touch));
        }

        [SetUp]
        public void SetUp()
        {
            _editor = new BattleEditorSession();
            string configured = Environment.GetEnvironmentVariable(BattleData.Variant + "_TEST_DATA_ROOT");
            string root = configured ?? Path.GetFullPath(Path.Combine(Application.dataPath, "../../Game Data", BattleData.Variant));
            if (!Directory.Exists(root) && configured == null)
                Assert.Ignore("Original local data unavailable.");
            _editor.Load(root, 936);
            var scenario = new BattleScenario
            {
                Variant = BattleData.Variant,
                Scene = _editor.Data.Scenes.First(),
                DataFingerprint = _editor.Data.Fingerprint,
                Encounter = BattleEncounter.AllyAmbush,
                Music = "NONE"
            };
            scenario.Participants.Add(_editor.Data.CreateTestParticipant(101, BattleSide.Ally, BattleSlot.Water));
            int enemy = _editor.Data.Database.CombatActorInfos.Keys.First(id => BattleAnimationCatalog.IsBasicEnemy(_editor.Data, id));
            scenario.Participants.Add(_editor.Data.CreateParticipant(enemy, BattleSide.Enemy, BattleSlot.Water));
            scenario.Participants.Add(_editor.Data.CreateParticipant(enemy, BattleSide.Enemy, BattleSlot.Fire));
            _canvas = new SelectionCanvas(_editor);
            StartBattle(scenario);
        }

        private void StartBattle(BattleScenario scenario)
        {
            _enemy = scenario.Participants[1].InstanceId;
            _editor.StartBattle(scenario);
            _editor.Preview.Audio.Muted = _editor.Preview.Effects.Muted = true;
            var actors = _editor.Battle.Actors;
            Vector3 center = actors.Select(actor => BattleAnimationCatalog.UnityPosition(actor.Position)).Aggregate(Vector3.zero, (sum, value) => sum + value) / actors.Count;
            _editor.Preview.View.SetCamera(center + new Vector3(9, 9, -14), center + Vector3.up, 50);
            _canvas.Hud.TakeNavigationInput(_editor.Battle);
            Assert.That(_canvas.Hud.Presenter.ChooseAction(BattleAction.Attack), Is.True);
        }

        [TearDown]
        public void TearDown()
        {
            _canvas?.Dispose();
            _editor?.Dispose();
        }

        private Vector2 TargetPoint()
        {
            Assert.That(_editor.Preview.TryActorSelectionPoint(_enemy, _canvas.Area, out Vector2 point), Is.True);
            Assert.That(_canvas.Area.Contains(point), Is.True);
            Assert.That(_editor.Preview.PickActor(point, _canvas.Area, new[] { _enemy }), Is.EqualTo(_enemy));
            return point;
        }

        private int Commands => _editor.Battle.Inputs.Count(input => input.Kind == BattleInputKind.Command);

        [Test]
        public void MouseHoversTheBodyAndClicksOnceAcrossLandscapeAspects()
        {
            foreach (Vector2 size in new[] { new Vector2(800, 600), new Vector2(1050, 450), new Vector2(1000, 500), new Vector2(700, 700) })
            {
                _canvas.Area = new Rect(new Vector2(20, 30), size);
                _canvas.Paint();
                Vector2 point = TargetPoint();
                _canvas.Pointer = point;
                Assert.That(_canvas.Hud.SendPointer(BattleHudIntentKind.PointerMove, 0, point), Is.True);
                Assert.That(_canvas.Hud.Presenter.Target, Is.EqualTo(_enemy));
                _canvas.Clock = .1;
                _canvas.Paint();
                Assert.That(Commands, Is.Zero);
                Transform pointer = _editor.Preview.View.Root.transform.Find("Battle selection pointer " + _enemy);
                Assert.That(pointer, Is.Not.Null);
                Assert.That(pointer.GetComponentsInChildren<Renderer>().Any(renderer => renderer.enabled), Is.True);
                Capture("mouse-" + size.x + "x" + size.y);
            }
            Vector2 target = TargetPoint();
            _canvas.Hud.SendPointer(BattleHudIntentKind.PointerDown, 0, target);
            _canvas.Hud.SendPointer(BattleHudIntentKind.PointerUp, 0, target);
            Assert.That(Commands, Is.EqualTo(1));
            LogAssert.NoUnexpectedReceived();
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void OnlyAcceptedGamepadInputCancelsPendingTargetSelection(bool touch, bool cancel)
        {
            _canvas.Touch = touch;
            _canvas.Paint();
            Vector2 target = TargetPoint();
            int pointer = touch ? 17 : 0;
            BattleHudView hud = _canvas.Hud;
            hud.SendPointer(BattleHudIntentKind.PointerDown, pointer, target);
            Assert.That(hud.Presenter.CapturedPointerId, Is.EqualTo(pointer));

            var kind = cancel ? BattleEditorGamepadIntentKind.Cancel : BattleEditorGamepadIntentKind.Primary;
            bool accepted = hud.DispatchGamepadNavigation(_editor.Battle, new BattleEditorGamepadIntent(kind), null);
            Assert.That(accepted, Is.EqualTo(cancel));
            Assert.That(hud.Presenter.CapturedPointerId, Is.EqualTo(cancel ? (int?)null : pointer));
            Assert.That(Commands, Is.Zero);
            hud.SendPointer(BattleHudIntentKind.PointerUp, pointer, target);
            Assert.That(Commands, Is.EqualTo(cancel ? 0 : 1));
        }

        [Test]
        public void HoverTracksViewportExitAndRespectsNavigationUntilTheMouseMoves()
        {
            _canvas.Paint();
            var hud = _canvas.Hud;
            Vector2 target = TargetPoint();
            string other = _editor.CapturedScenario.Participants[2].InstanceId;
            var viewport = new BattleHudViewport(_canvas.Area, new Vector4(16, 4, 12, 0));
            void Hover(Vector2 point, bool moved) =>
                hud.PreparePointers(_editor.Battle, _editor.Data, _editor.Preview, mouse: (point, moved, viewport));

            Hover(target, true);
            Assert.That(hud.Presenter.Target, Is.EqualTo(_enemy));
            Hover(_canvas.Area.max, false);
            Assert.That(hud.VisiblePointerActors(_editor.Battle), Is.Empty);
            Hover(target, false);
            Assert.That(hud.VisiblePointerActors(_editor.Battle), Does.Contain(_enemy));
            Hover(new Vector2(_canvas.Area.xMax + 1, target.y), true);
            Assert.That(hud.VisiblePointerActors(_editor.Battle), Is.Empty);
            Hover(target, true);
            Assert.That(hud.VisiblePointerActors(_editor.Battle), Does.Contain(_enemy));

            hud.TakeNavigationInput(_editor.Battle);
            Assert.That(hud.Presenter.SetFocus("target:" + other), Is.True);
            Hover(_canvas.Area.max, false);
            Hover(target, false);
            Hover(target, false);
            Assert.That(hud.Presenter.Target, Is.EqualTo(other));
            Hover(target + Vector2.right, true);
            Assert.That(hud.Presenter.Target, Is.EqualTo(_enemy));
            Assert.That(Commands, Is.Zero);
        }

        [Test]
        public void TouchTapConfirmsAndIdleMouseCannotOverrideNavigation()
        {
            _canvas.Touch = true;
            _canvas.Paint();
            Vector2 target = TargetPoint();
            Vector2 outside = new(_canvas.Area.xMax + 1, target.y);
            Assert.That(_canvas.Hud.SendPointer(BattleHudIntentKind.PointerDown, 40, outside), Is.False);
            _canvas.Hud.Presenter.Open(BattleHudPage.Magic);
            _canvas.Paint();
            Vector2 background = _canvas.Area.position + new Vector2(620, 170);
            int takeovers = 0;
            void TakePointer() => takeovers++;
            _canvas.Hud.PointerTookControl += TakePointer;
            _canvas.Hud.TakeNavigationInput(_editor.Battle);
            _canvas.Hud.SendPointer(BattleHudIntentKind.PointerDown, 100, background);
            Assert.That(takeovers, Is.EqualTo(1));
            _canvas.Hud.PointerTookControl -= TakePointer;
            Assert.That(_canvas.Hud.SendPointer(BattleHudIntentKind.PointerDown, 101, outside), Is.True);
            Assert.That(_canvas.Hud.SendPointer(BattleHudIntentKind.PointerUp, 101, outside), Is.True);
            _canvas.Hud.SendPointer(BattleHudIntentKind.PointerCancel, 100, background);
            Assert.That(_canvas.Hud.Presenter.ChooseAction(BattleAction.Attack), Is.True);
            _canvas.Paint();
            _canvas.Hud.SendPointer(BattleHudIntentKind.PointerDown, 0, target);
            Vector2 drawer = new(_canvas.Area.xMax + 40, _canvas.Area.y + 36);
            _canvas.Pointer = drawer;
            _canvas.SendEvent(new Event { type = EventType.MouseDown, button = 0, mousePosition = drawer });
            _canvas.SendEvent(new Event { type = EventType.MouseUp, button = 0, mousePosition = drawer });
            Assert.That(_canvas.DrawerClicks, Is.EqualTo(1));
            string other = _editor.CapturedScenario.Participants[2].InstanceId;
            Assert.That(_canvas.Hud.Presenter.SetFocus("target:" + other), Is.True);
            _canvas.Pointer = target;
            _canvas.SendEvent(new Event { type = EventType.MouseMove, mousePosition = target });
            Assert.That(_canvas.Hud.Presenter.Target, Is.EqualTo(_enemy));
            _canvas.Hud.SendPointer(BattleHudIntentKind.PointerDown, 6, target);
            _canvas.Hud.SendPointer(BattleHudIntentKind.PointerCancel, 6, target);
            Assert.That(Commands, Is.Zero, "An incomplete or cancelled touch cannot cast.");
            _canvas.Hud.SendPointer(BattleHudIntentKind.PointerDown, 6, target);
            _canvas.Hud.SendPointer(BattleHudIntentKind.PointerDown, 6, target);
            Assert.That(Commands, Is.Zero, "A fresh Down after a missing Up still waits for release.");
            _canvas.Hud.SendPointer(BattleHudIntentKind.PointerCancel, 6, target);
            _canvas.Hud.TakeNavigationInput(_editor.Battle);
            _canvas.Hud.SendIntent(new BattleHudIntent(BattleHudIntentKind.Navigate, direction: BattleHudDirection.Down));
            string navigated = _canvas.Hud.Presenter.Target;
            _canvas.Pointer = target;
            _canvas.Paint();
            Assert.That(_canvas.Hud.Presenter.Target, Is.EqualTo(navigated));
            _canvas.Hud.SendPointer(BattleHudIntentKind.PointerDown, 8, target);
            Assert.That(Commands, Is.Zero);
            _canvas.Hud.SendPointer(BattleHudIntentKind.PointerUp, 8, target);
            Assert.That(Commands, Is.EqualTo(1), "One complete tap on the recipient casts once.");
            LogAssert.NoUnexpectedReceived();
        }

        private int OpenAllTargetSpell(BattleTargetRange range, bool touch)
        {
            var presenter = _canvas.Hud.Presenter;
            presenter.Open(BattleHudPage.Magic);
            int ability = _editor.Battle.Definitions.Skills.Values.First(skill => skill.IsMagic &&
                skill.Range == range && presenter.Reason(BattleAction.Skill, skill.Id) == null).Id;
            Assert.That(presenter.ChooseAbility(ability), Is.True);
            Assert.That(presenter.Affected, Is.Not.Empty);
            _canvas.Touch = touch;
            _canvas.Paint();
            return ability;
        }

        private void AssertGroupCast(Vector2 down, Vector2 up, bool touch, int ability)
        {
            var hud = _canvas.Hud;
            int pointer = touch ? 8 : 0;
            if (!touch)
                hud.SendMouseHover(down);
            Assert.That(hud.VisiblePointerActors(_editor.Battle), Is.EquivalentTo(hud.Presenter.Affected.Select(actor => actor.Id)));
            hud.SendPointer(BattleHudIntentKind.PointerDown, pointer, down, touch);
            hud.SendPointer(BattleHudIntentKind.PointerMove, pointer, up, touch);
            Assert.That(Commands, Is.Zero);
            hud.SendPointer(BattleHudIntentKind.PointerUp, pointer, up, touch);
            Assert.That(Commands, Is.EqualTo(1));
            BattleInput command = _editor.Battle.Inputs.Single(input => input.Kind == BattleInputKind.Command);
            Assert.That(command.AbilityId, Is.EqualTo(ability));
            Assert.That(command.Target, Is.Null);
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void AllTargetTapCanCrossAnActorEdgeByOnePixel(bool touch, bool startOnActor)
        {
            int ability = OpenAllTargetSpell(BattleTargetRange.OpponentAll, touch);
            var presenter = _canvas.Hud.Presenter;
            var points = presenter.Affected.Select(actor =>
            {
                Assert.That(_editor.Preview.TryActorSelectionPoint(actor.Id, _canvas.Area, out Vector2 center), Is.True);
                return (actor.Id, center);
            }).OrderBy(point => point.center.x).ToArray();
            Assert.That(points.Length, Is.EqualTo(2));
            Assert.That(presenter.SetFocus("target:" + points[1].Id), Is.True);
            string[] ids = _editor.Battle.Actors.Select(actor => actor.Id).ToArray();
            Vector2 edge = points[0].center;
            // Touch also accepts a 28 px radius around each projected center.
            bool HitsActor(Vector2 point) => _editor.Preview.PickActor(point, _canvas.Area, ids) != null ||
                touch && points.Any(candidate => Vector2.Distance(point, candidate.center) <= 28);
            while (_canvas.Area.Contains(edge) && HitsActor(edge + Vector2.left))
                edge += Vector2.left;
            Vector2 blank = edge + Vector2.left;
            Assert.That(_canvas.Area.Contains(blank), Is.True);
            Assert.That(edge.x, Is.LessThan(_canvas.Area.center.x));
            Assert.That(HitsActor(edge), Is.True);
            Assert.That(HitsActor(blank), Is.False);
            AssertGroupCast(startOnActor ? edge : blank, startOnActor ? blank : edge, touch, ability);
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void AllTargetReleaseCannotRetargetAfterDeathOrReplacement(bool touch, bool replacement)
        {
            int ability = OpenAllTargetSpell(BattleTargetRange.OpponentAll, touch);
            var battle = _editor.Battle;
            var hud = _canvas.Hud;
            Vector2 blank = EmptyPoint(true);
            int pointer = touch ? 8 : 0;
            hud.SendPointer(BattleHudIntentKind.PointerDown, pointer, blank, touch);
            string pressed = hud.Presenter.Target;
            Assert.That(hud.Presenter.PressedControlId, Is.EqualTo("target:" + pressed));

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            if (replacement)
            {
                var generations = (System.Collections.IDictionary)typeof(BattleSession)
                    .GetField("_monsterGenerations", flags).GetValue(battle);
                generations[pressed] = battle.MonsterGeneration(pressed) + 1;
            }
            else
            {
                var actors = (System.Collections.IDictionary)typeof(BattleSession).GetField("_byId", flags).GetValue(battle);
                object actor = actors[pressed];
                actor.GetType().GetField("Alive").SetValue(actor, false);
            }
            hud.Presenter.Synchronize(battle);
            Assert.That(hud.Presenter.Affected, Is.Not.Empty);
            if (!replacement)
                Assert.That(hud.Presenter.Target, Is.Not.EqualTo(pressed));
            hud.SendPointer(BattleHudIntentKind.PointerUp, pointer, blank, touch);
            Assert.That(Commands, Is.Zero);
            AssertGroupCast(blank, blank, touch, ability);
        }

        [TestCase(BattleTargetRange.OwnAll)]
        [TestCase(BattleTargetRange.OpponentAll)]
        public void MouseAllTargetClickOnOtherSideKeepsTheHighlightedGroup(BattleTargetRange range)
        {
            var actors = _editor.Battle.Actors;
            // The default camera can crop the party from the viewport.
            Vector3 center = actors.Select(actor => BattleAnimationCatalog.UnityPosition(actor.Position))
                .Aggregate(Vector3.zero, (sum, position) => sum + position) / actors.Count;
            _editor.Preview.View.SetCamera(center + new Vector3(18, 18, -28), center + Vector3.up, 60);
            int ability = OpenAllTargetSpell(range, false);
            string[] ids = actors.Select(actor => actor.Id).ToArray();
            string[] affected = _canvas.Hud.Presenter.Affected.Select(actor => actor.Id).ToArray();
            string other = ids.First(id => !affected.Contains(id));
            Assert.That(_editor.Preview.TryActorSelectionPoint(other, _canvas.Area, out Vector2 point), Is.True);
            Assert.That(_editor.Preview.PickActor(point, _canvas.Area, ids), Is.EqualTo(other));
            AssertGroupCast(point, point, false, ability);
        }

        [TestCase(BattleTargetRange.OwnAll, false)]
        [TestCase(BattleTargetRange.OpponentAll, false)]
        [TestCase(BattleTargetRange.OwnAll, true)]
        [TestCase(BattleTargetRange.OpponentAll, true)]
        public void BlankFieldConfirmsAllTargetsOnceAfterRelease(BattleTargetRange range, bool touch)
        {
            BattleHudView hud = _canvas.Hud;
            BattleHudPresenter presenter = hud.Presenter;
            int ability = OpenAllTargetSpell(range, touch);
            string[] affected = presenter.Affected.Select(actor => actor.Id).ToArray();
            int pointer = touch ? 8 : 0;
            Vector2 blank = EmptyPoint(range == BattleTargetRange.OpponentAll);
            Vector2 opposite = EmptyPoint(range != BattleTargetRange.OpponentAll);
            if (touch && range == BattleTargetRange.OwnAll)
            {
                // Both halves confirm the highlighted party. Check the formerly cancelling half.
                (blank, opposite) = (opposite, blank);
            }
            else if (touch)
            {
                hud.SendPointer(BattleHudIntentKind.PointerDown, pointer, opposite, true);
                Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Targets));
                hud.SendPointer(BattleHudIntentKind.PointerUp, pointer, opposite, true);
                Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Magic));
                Assert.That(Commands, Is.Zero);
                Assert.That(presenter.ChooseAbility(ability), Is.True);
                _canvas.Paint();
            }
            else
            {
                hud.SendMouseHover(opposite);
                Assert.That(hud.VisiblePointerActors(_editor.Battle), Is.EquivalentTo(affected));
            }
            hud.SendPointer(BattleHudIntentKind.PointerDown, pointer, blank, touch);
            hud.SendPointer(BattleHudIntentKind.PointerMove, pointer, opposite, touch);
            hud.SendPointer(BattleHudIntentKind.PointerUp, pointer, blank, touch);
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Targets));
            Assert.That(Commands, Is.Zero);
            hud.SendPointer(BattleHudIntentKind.PointerDown, pointer, blank, touch);
            hud.SendPointer(BattleHudIntentKind.PointerCancel, pointer, blank, touch);
            Assert.That(Commands, Is.Zero);
            hud.SendPointer(BattleHudIntentKind.PointerDown, pointer, blank, touch);
            Assert.That(hud.VisiblePointerActors(_editor.Battle), Is.EquivalentTo(affected));
            Assert.That(Commands, Is.Zero);
            hud.SendPointer(BattleHudIntentKind.PointerUp, pointer, blank, touch);
            hud.SendPointer(BattleHudIntentKind.PointerUp, pointer, blank, touch);
            BattleInput command = _editor.Battle.Inputs.Single(input => input.Kind == BattleInputKind.Command);
            Assert.That(command.Action, Is.EqualTo(BattleAction.Skill));
            Assert.That(command.Target, Is.Null);
        }

        private int ChooseSingleEnemySpell(bool touch)
        {
            var hud = _canvas.Hud;
            var presenter = hud.Presenter;
            presenter.Open(BattleHudPage.Magic);
            var slot = _editor.Battle.CaptureAllyMagicSlots(presenter.Controller).First(entry =>
                entry.Definition.Range == BattleTargetRange.OpponentSingle &&
                presenter.Reason(BattleAction.Skill, entry.SkillId) == null);
            presenter.SetCategory(slot.Group);
            _canvas.Touch = touch;
            _canvas.Paint();
            var point = new BattleHudViewport(_canvas.Area, default).ToViewport(_canvas.AbilityRow(slot.SkillId).center);
            int pointer = touch ? 7 : 0;
            hud.SendPointer(BattleHudIntentKind.PointerDown, pointer, point);
            hud.SendPointer(BattleHudIntentKind.PointerUp, pointer, point);
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Targets));
            Assert.That(presenter.Target, Is.Not.Null);
            Assert.That(hud.VisiblePointerActors(_editor.Battle), Is.EqualTo(new[] { presenter.Target }));
            return slot.SkillId;
        }

        [TestCase(6201, true)]
        [TestCase(6201, false)]
        [TestCase(6230, true)]
        [TestCase(6230, false)]
        [TestCase(6230, null)]
        public void TouchMedicineRequiresDirectTapForPoisonDragonGall(int item, bool? emptyLeft)
        {
            var scenario = _editor.CapturedScenario;
            scenario.Items.Add(new BattleItem { Id = item, Count = 2 });
            StartBattle(scenario);
            var hud = _canvas.Hud;
            _canvas.Touch = true;
            hud.Presenter.Open(BattleHudPage.Items);
            _canvas.Paint();
            Assert.That(hud.Presenter.ChooseAbility(item), Is.True);
            _canvas.Paint();
            string target = hud.Presenter.Target;
            Assert.That(Commands, Is.Zero);
            Vector2 point;
            if (emptyLeft is bool left)
                point = EmptyPoint(left);
            else
            {
                var actor = _editor.Battle.Actors.Single(actor => actor.Id == target);
                var center = BattleAnimationCatalog.UnityPosition(actor.Position);
                _editor.Preview.View.SetCamera(center + new Vector3(9, 9, -14), center + Vector3.up, 50);
                _canvas.Paint();
                Assert.That(_editor.Preview.TryActorSelectionPoint(target, _canvas.Area, out point), Is.True);
                Assert.That(_canvas.Area.Contains(point), Is.True);
            }
            hud.SendPointer(BattleHudIntentKind.PointerDown, 7, point, true);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 7, point, true);
            if (item == 6230 && emptyLeft.HasValue)
            {
                Assert.That(Commands, Is.Zero);
                return;
            }
            var command = _editor.Battle.Inputs.Single(input => input.Kind == BattleInputKind.Command);
            Assert.That((command.Action, command.Target), Is.EqualTo((BattleAction.Item, target)));
        }

        [Test]
        public void ClosingTheItemListCannotSwallowADragOnTheBattlefield()
        {
            var scenario = _editor.CapturedScenario;
            scenario.Items = BattleTestLoadoutBuilder.CreateScenario(_editor.Data).Items;
            StartBattle(scenario);
            var hud = _canvas.Hud;
            hud.Presenter.Open(BattleHudPage.Items);
            hud.Presenter.SetCategory(1);
            _canvas.Touch = true;
            _canvas.Paint();
            var items = hud.Presenter.Abilities();
            Assert.That(items.Count, Is.GreaterThan(hud.LastDrawnAbilityRowCount));
            var item = items.First(row => row.Denied == null);
            Rect row = _canvas.AbilityRow(item.Definition.Id);
            var point = new BattleHudViewport(_canvas.Area, default).ToViewport(new Vector2(row.xMin + 5, row.center.y));
            hud.SendPointer(BattleHudIntentKind.PointerDown, 7, point);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 7, point);
            Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Targets));

            // The next press and drag can arrive before the list disappears on screen.
            hud.SendPointer(BattleHudIntentKind.PointerDown, 8, point);
            hud.SendPointer(BattleHudIntentKind.PointerMove, 8, point + Vector2.up * 24);
            _canvas.Paint();
            hud.SendPointer(BattleHudIntentKind.PointerUp, 8, point);
            Assert.That(Commands, Is.Zero);
            Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Targets));

            hud.SendPointer(BattleHudIntentKind.PointerDown, 9, point);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 9, point);
            Assert.That(Commands, Is.EqualTo(1));
        }

        [TestCase(1, false, true)]
        [TestCase(2, false, true)]
        [TestCase(1, true, true)]
        [TestCase(2, true, true)]
        [TestCase(1, false, false)]
        [TestCase(1, true, false)]
        public void SingleSpellHighlightsAnEnemyAsSoonAsTheRowIsChosen(int enemyCount, bool touch, bool left)
        {
            if (enemyCount == 1)
            {
                BattleScenario scenario = _editor.CapturedScenario;
                scenario.Participants.RemoveAt(2);
                StartBattle(scenario);
            }

            int ability = ChooseSingleEnemySpell(touch);
            var hud = _canvas.Hud;
            string selected = hud.Presenter.Target;
            int pointer = touch ? 8 : 0;
            Vector2 blank = EmptyPoint(left);
            // A fast second tap can start before the first target repaint.
            if (enemyCount > 1)
                _canvas.Paint();
            hud.SendPointer(BattleHudIntentKind.PointerDown, pointer, blank);
            if (touch && enemyCount == 1)
                _canvas.Paint();
            Assert.That(Commands, Is.Zero);
            hud.SendPointer(BattleHudIntentKind.PointerUp, pointer, blank);
            if (!left)
            {
                Assert.That(Commands, Is.Zero);
                Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Magic));
                return;
            }
            var command = _editor.Battle.Inputs.Single(input => input.Kind == BattleInputKind.Command);
            Assert.That(command.AbilityId, Is.EqualTo(ability));
            Assert.That(command.Target, Is.EqualTo(selected));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SingleSpellDoesNotHighlightOrCastOverTheCancelAreaOrAllyCard(bool card)
        {
            ChooseSingleEnemySpell(false);
            var hud = _canvas.Hud;
            var viewport = new BattleHudViewport(_canvas.Area, default);
            Vector2 point = card ? viewport.ToViewport(viewport.StateCard(0, 1).position + new Vector2(70, 55)) : EmptyPoint(false);
            hud.PreparePointers(_editor.Battle, _editor.Data, _editor.Preview, mouse: (point, false, viewport));
            Assert.That(hud.VisiblePointerActors(_editor.Battle), Is.Empty);
            hud.SendPointer(BattleHudIntentKind.PointerDown, 0, point);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 0, point);
            Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Magic));
            Assert.That(Commands, Is.Zero);
        }

        [Test]
        public void FirstTargetRepaintKeepsTheEnemyAlreadyPickedByTheMouse()
        {
            ChooseSingleEnemySpell(false);
            var hud = _canvas.Hud;
            string other = hud.Presenter.Targets.Single(actor => actor.Id != hud.Presenter.Target).Id;
            Assert.That(_editor.Preview.TryActorSelectionPoint(other, _canvas.Area, out Vector2 point), Is.True);
            var viewport = new BattleHudViewport(_canvas.Area, default);
            hud.PreparePointers(_editor.Battle, _editor.Data, _editor.Preview, mouse: (point, true, viewport));
            Assert.That(hud.VisiblePointerActors(_editor.Battle), Is.EqualTo(new[] { other }));

            _canvas.Paint();
            Assert.That(hud.VisiblePointerActors(_editor.Battle), Is.EqualTo(new[] { other }));
            Assert.That(hud.Presenter.Target, Is.EqualTo(other));
            Assert.That(Commands, Is.Zero);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ClickConfirmsTheEnemyRevealedUnderTheMouseButDraggingCancels(bool spell)
        {
            var hud = _canvas.Hud;
            if (spell)
                ChooseSingleEnemySpell(false);
            else
            {
                hud.Presenter.Back();
                _canvas.Paint();
                Vector2 attack = _canvas.Area.position + new Vector2(86, 404);
                hud.SendPointer(BattleHudIntentKind.PointerDown, 0, attack);
                hud.SendPointer(BattleHudIntentKind.PointerUp, 0, attack);
            }
            _canvas.Paint();
            string selected = hud.Presenter.Targets.Single(actor => actor.Id != hud.Presenter.Target).Id;
            Assert.That(_editor.Preview.TryActorSelectionPoint(selected, _canvas.Area, out Vector2 other), Is.True);
            var viewport = new BattleHudViewport(_canvas.Area, default);
            hud.PreparePointers(_editor.Battle, _editor.Data, _editor.Preview, mouse: (other, false, viewport));
            Assert.That(hud.VisiblePointerActors(_editor.Battle), Is.EqualTo(new[] { selected }));
            Vector2 blank = EmptyPoint(left: true);
            hud.SendPointer(BattleHudIntentKind.PointerDown, 0, other);
            hud.SendPointer(BattleHudIntentKind.PointerMove, 0, blank);
            Assert.That(hud.VisiblePointerActors(_editor.Battle), Is.Empty);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 0, blank);
            Assert.That(Commands, Is.Zero, "Dragging off an enemy must not trigger the empty-ground shortcut.");
            hud.SendMouseHover(blank);
            Assert.That(hud.VisiblePointerActors(_editor.Battle), Is.EqualTo(new[] { selected }));
            hud.SendPointer(BattleHudIntentKind.PointerDown, 0, blank);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 0, blank);
            Assert.That(_editor.Battle.Inputs.Single(input => input.Kind == BattleInputKind.Command).Target, Is.EqualTo(selected));
        }

        [TestCase(2, BattleTargetRange.OpponentAll)]
        [TestCase(2, BattleTargetRange.OpponentSingle)]
        [TestCase(2, BattleTargetRange.None)]
        [TestCase(1, BattleTargetRange.None)]
        public void TouchBlankLeftConfirmsTheHighlightedOpponents(int enemyCount, BattleTargetRange spellRange)
        {
            if (enemyCount == 1)
            {
                BattleScenario scenario = _editor.CapturedScenario;
                scenario.Participants.RemoveAt(2);
                StartBattle(scenario);
            }
            BattleHudPresenter presenter = _canvas.Hud.Presenter;
            bool spell = spellRange != BattleTargetRange.None;
            if (spell)
            {
                presenter.Open(BattleHudPage.Magic);
                int ability = _editor.Battle.Definitions.Skills.Values.Where(skill => skill.IsMagic &&
                    skill.Range == spellRange && presenter.Reason(BattleAction.Skill, skill.Id) == null)
                    .OrderBy(skill => skill.Id).First().Id;
                Assert.That(presenter.ChooseAbility(ability), Is.True);
            }
            if (spell)
                Assert.That(presenter.Range, Is.EqualTo(spellRange));
            string selected = presenter.Target;
            Assert.That(presenter.Targets.Count, Is.EqualTo(enemyCount));
            string[] affected = presenter.Affected.Select(actor => actor.Id).ToArray();
            Assert.That(affected, Does.Contain(selected));
            if (spellRange == BattleTargetRange.OpponentAll)
                Assert.That(affected, Has.Length.EqualTo(enemyCount));

            _canvas.Touch = true;
            _canvas.Paint();
            Vector2 left = EmptyPoint(left: true);
            _canvas.Hud.SendPointer(BattleHudIntentKind.PointerDown, 21, left);
            _canvas.Paint();
            Capture(spell ? $"spell-{spellRange}-blank-left" : $"attack-{enemyCount}-blank-left");
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Targets), "Blank left field must not back out of hostile target selection.");
            Assert.That(_canvas.Hud.VisiblePointerActors(_editor.Battle), Is.EquivalentTo(affected));
            Assert.That(Commands, Is.Zero, "A press previews and only the release commits.");
            _canvas.Hud.SendPointer(BattleHudIntentKind.PointerUp, 21, left);
            BattleInput command = _editor.Battle.Inputs.Single(input => input.Kind == BattleInputKind.Command);
            Assert.That(command.Action, Is.EqualTo(spell ? BattleAction.Skill : BattleAction.Attack));
            Assert.That(command.Target, Is.EqualTo(spellRange == BattleTargetRange.OpponentAll ? null : selected));
        }

        [TestCase("enemy")]
        [TestCase("ground")]
        [TestCase("cancel")]
        [TestCase("hold")]
        public void SingleSpellPreviewKeepsTheHighlightedEnemyUnlessCanceled(string release)
        {
            var hud = _canvas.Hud;
            BattleHudPresenter presenter = hud.Presenter;
            ChooseSingleEnemySpell(true);
            string previous = _editor.CapturedScenario.Participants[2].InstanceId;
            Assert.That(presenter.SetFocus("target:" + previous), Is.True);
            _canvas.Touch = true;
            _canvas.Paint();
            Vector2 point = TargetPoint();
            Vector2 blank = EmptyPoint(left: true);
            hud.SendPointer(BattleHudIntentKind.PointerDown, 5, release == "hold" ? point : blank, true);
            if (release == "hold")
                typeof(BattleHudView).GetField("_touchWorldPressedAt", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(hud, BattleGui.TimeSeconds - .5);
            else
                hud.SendPointer(BattleHudIntentKind.PointerMove, 5, point, true);
            Assert.That(presenter.Target, Is.EqualTo(_enemy));
            hud.SendPointer(release == "cancel" ? BattleHudIntentKind.PointerCancel : BattleHudIntentKind.PointerUp,
                5, release == "ground" ? blank : point, true);

            string expected = release == "cancel" ? previous : _enemy;
            Assert.That(Commands, Is.Zero);
            Assert.That(presenter.Target, Is.EqualTo(expected));
            hud.SendPointer(BattleHudIntentKind.PointerDown, 6, blank, true);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 6, blank, true);
            Assert.That(_editor.Battle.Inputs.Single(input => input.Kind == BattleInputKind.Command).Target, Is.EqualTo(expected));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ConfirmWhileTouchIsHeldUsesTheVisibleTargetOnce(bool gamepad)
        {
            _canvas.Touch = true;
            _canvas.Paint();
            var hud = _canvas.Hud;
            Assert.That(hud.Presenter.SetFocus("target:" + _editor.CapturedScenario.Participants[2].InstanceId), Is.True);
            Vector2 point = TargetPoint();
            hud.SendPointer(BattleHudIntentKind.PointerDown, 5, point, true);
            Assert.That(hud.Presenter.Target, Is.EqualTo(_enemy));
            if (gamepad)
                hud.DispatchGamepadNavigation(_editor.Battle, new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Confirm), null);
            else
                _canvas.SendEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.Return });
            Assert.That(Commands, Is.EqualTo(1));
            hud.SendPointer(BattleHudIntentKind.PointerUp, 5, point, true);
            Assert.That(_editor.Battle.Inputs.Single(input => input.Kind == BattleInputKind.Command).Target, Is.EqualTo(_enemy));
        }

        [TestCase("cancel")]
        [TestCase("drag")]
        [TestCase("hurt")]
        public void CanceledTargetPreviewCannotRedirectTheNextBlankTap(string interruption)
        {
            _canvas.Touch = true;
            _canvas.Paint();
            var hud = _canvas.Hud;
            string previous = _editor.CapturedScenario.Participants[2].InstanceId;
            Assert.That(hud.Presenter.SetFocus("target:" + previous), Is.True);
            Vector2 point = TargetPoint();
            hud.SendPointer(BattleHudIntentKind.PointerDown, 5, point, true);
            Assert.That(hud.Presenter.Target, Is.EqualTo(_enemy));
            if (interruption == "cancel")
                hud.SendPointer(BattleHudIntentKind.PointerCancel, 5, point, true);
            else if (interruption == "hurt")
            {
                BattleSession battle = _editor.Battle;
                string controller = battle.WaitingActor;
                object actors = typeof(BattleSession).GetField("_byId", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(battle);
                object actor = actors.GetType().GetProperty("Item").GetValue(actors, new object[] { controller });
                FieldInfo hurt = actor.GetType().GetField("HurtUntil");
                object previousHurt = hurt.GetValue(actor);
                try
                {
                    hurt.SetValue(actor, checked((int)battle.SimulationTick + 10));
                    Assert.That(battle.PendingInputActor, Is.EqualTo(controller));
                    Assert.That(battle.WaitingActor, Is.Not.EqualTo(controller));
                    hud.BindBattle(battle, _editor.Data, _editor.Preview, () => _editor.SyncBattle(), null);
                    Assert.That(hud.Presenter.CapturedPointerId, Is.Null);
                }
                finally
                {
                    hurt.SetValue(actor, previousHurt);
                }
                hud.SendPointer(BattleHudIntentKind.PointerUp, 5, point, true);
            }
            else
            {
                hud.SendPointer(BattleHudIntentKind.PointerMove, 5, point + Vector2.right * 40, true);
                hud.SendPointer(BattleHudIntentKind.PointerUp, 5, point, true);
            }
            Assert.That(Commands, Is.Zero);
            Assert.That(hud.Presenter.Target, Is.EqualTo(previous));
            Vector2 left = EmptyPoint(true);
            hud.SendPointer(BattleHudIntentKind.PointerDown, 6, left, true);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 6, left, true);
            Assert.That(_editor.Battle.Inputs.Single(input => input.Kind == BattleInputKind.Command).Target, Is.EqualTo(previous));
        }

        [Test]
        public void UnclaimedCommandTouchCannotChangeTheNextTarget()
        {
            _canvas.Touch = true;
            var hud = _canvas.Hud;
            hud.Presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Back));
            _canvas.Paint();
            Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Commands));
            Assert.That(hud.SendPointer(BattleHudIntentKind.PointerDown, 11, EmptyPoint(false), true), Is.False);
            Assert.That(hud.Presenter.ChooseAction(BattleAction.Attack), Is.True);
            _canvas.Paint();
            string other = _editor.CapturedScenario.Participants[2].InstanceId;
            Assert.That(hud.Presenter.SetFocus("target:" + other), Is.True);
            Vector2 target = TargetPoint();
            hud.SendPointer(BattleHudIntentKind.PointerMove, 11, target, true);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 11, target, true);
            Assert.That(hud.Presenter.Target, Is.EqualTo(other));
            Assert.That(Commands, Is.Zero);
            Vector2 left = EmptyPoint(true);
            hud.SendPointer(BattleHudIntentKind.PointerDown, 11, left, true);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 11, left, true);
            Assert.That(_editor.Battle.Inputs.Single(input => input.Kind == BattleInputKind.Command).Target, Is.EqualTo(other));
        }

        [Test]
        public void FingerHeldBeforeFocusReturnsCannotTakeOverTargetSelection()
        {
            _canvas.Touch = true;
            _canvas.Paint();
            var hud = _canvas.Hud;
            hud.SetInputFocus(false);
            hud.SetInputFocus(true);
            hud.TakeNavigationInput();
            string other = _editor.CapturedScenario.Participants[2].InstanceId;
            Assert.That(hud.Presenter.SetFocus("target:" + other), Is.True);
            int takeovers = 0;
            hud.PointerTookControl += () => takeovers++;
            Vector2 target = TargetPoint();
            hud.SendPointer(BattleHudIntentKind.PointerMove, 12, target, true);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 12, target, true);
            Assert.That(takeovers, Is.Zero);
            Assert.That(hud.Presenter.Target, Is.EqualTo(other));
            Assert.That(Commands, Is.Zero);
        }

        [Test]
        public void EditorMouseHoverRecoversAfterReleasingInAnotherWindow()
        {
            _canvas.Paint();
            var hud = _canvas.Hud;
            Vector2 target = TargetPoint();
            Assert.That(hud.SendPointer(BattleHudIntentKind.PointerDown, 0, target), Is.True);
            hud.SetInputFocus(false);
            hud.SetInputFocus(true);
            _canvas.Paint();
            string other = _editor.CapturedScenario.Participants[2].InstanceId;
            Assert.That(hud.Presenter.SetFocus("target:" + other), Is.True);
            _canvas.Pointer = target;
            _canvas.SendEvent(new Event { type = EventType.MouseDrag, mousePosition = target });
            Assert.That(hud.Presenter.Target, Is.EqualTo(other));
            _canvas.SendEvent(new Event { type = EventType.MouseMove, mousePosition = target });
            Assert.That(hud.Presenter.Target, Is.EqualTo(_enemy));
            Assert.That(Commands, Is.Zero);
        }

        [Test]
        public void TouchEnteringFromOutsideTheViewportCannotChangeTheTarget()
        {
            _canvas.Touch = true;
            _canvas.Paint();
            var hud = _canvas.Hud;
            string other = _editor.CapturedScenario.Participants[2].InstanceId;
            Assert.That(hud.Presenter.SetFocus("target:" + other), Is.True);
            hud.TakeNavigationInput();
            int takeovers = 0;
            hud.PointerTookControl += () => takeovers++;
            Vector2 target = TargetPoint();
            Vector2 outside = new(_canvas.Area.xMax + 1, target.y);
            Assert.That(hud.SendPointer(BattleHudIntentKind.PointerDown, 11, outside, true), Is.False);
            hud.SendPointer(BattleHudIntentKind.PointerMove, 11, target, true);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 11, target, true);
            Assert.That(takeovers, Is.Zero);
            Assert.That(hud.Presenter.Target, Is.EqualTo(other));
            Assert.That(Commands, Is.Zero);
            hud.SendPointer(BattleHudIntentKind.PointerDown, 11, target, true);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 11, target, true);
            Assert.That(Commands, Is.EqualTo(1));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ManualEnemyConfirmsOnTheTargetSideOfTheField(bool left)
        {
            var scenario = _editor.CapturedScenario;
            scenario.Encounter = BattleEncounter.EnemyAmbush;
            scenario.Participants.RemoveAt(2);
            _editor.StartBattle(scenario);
            _editor.Preview.Audio.Muted = _editor.Preview.Effects.Muted = true;
            _editor.Battle.SetAutomatic(BattleSide.Enemy, false);
            var hud = _canvas.Hud;
            _canvas.Touch = true;
            _canvas.Paint();
            Assert.That(hud.Presenter.Controller, Is.EqualTo(_enemy));
            Assert.That(hud.Presenter.ChooseAction(BattleAction.Attack), Is.True);
            _canvas.Paint();
            var point = EmptyPoint(left);
            hud.SendPointer(BattleHudIntentKind.PointerDown, 11, point);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 11, point);
            Assert.That(Commands, Is.EqualTo(left ? 0 : 1));
            if (left)
                Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Commands));
        }

        [Test]
        public void BlankTouchPreservesBackCancelAndDrag()
        {
            _canvas.Touch = true;
            _canvas.Paint();
            Vector2 left = EmptyPoint(left: true);
            Vector2 right = EmptyPoint(left: false);
            BattleHudPresenter presenter = _canvas.Hud.Presenter;
            _canvas.Hud.SendPointer(BattleHudIntentKind.PointerDown, 23, left);
            _canvas.Hud.SendPointer(BattleHudIntentKind.PointerCancel, 23, left);
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Targets));
            _canvas.Hud.SendPointer(BattleHudIntentKind.PointerDown, 24, left);
            _canvas.Hud.SendPointer(BattleHudIntentKind.PointerMove, 24, right);
            _canvas.Hud.SendPointer(BattleHudIntentKind.PointerUp, 24, right);
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Targets));
            _canvas.Hud.SendPointer(BattleHudIntentKind.PointerDown, 25, right);
            _canvas.Hud.SendPointer(BattleHudIntentKind.PointerCancel, 25, right);
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Targets));
            _canvas.Hud.SendPointer(BattleHudIntentKind.PointerDown, 25, right);
            _canvas.Hud.SendPointer(BattleHudIntentKind.PointerMove, 25, left);
            _canvas.Hud.SendPointer(BattleHudIntentKind.PointerUp, 25, right);
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Targets));
            _canvas.Hud.SendPointer(BattleHudIntentKind.PointerDown, 25, right);
            _canvas.Hud.SendPointer(BattleHudIntentKind.PointerUp, 25, right);
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Commands));
            Assert.That(Commands, Is.Zero);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AutomaticToggleMasksAttackPreviewEvenBeforeFirstWorldHover(bool hoverWorldFirst)
        {
            BattleHudView hud = _canvas.Hud;
            hud.Presenter.Back();
            _canvas.Paint();
            Vector2 attack = _canvas.Area.position + new Vector2(86, 404);
            hud.SendPointer(BattleHudIntentKind.PointerDown, 0, attack);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 0, attack);
            Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Targets));
            string selected = hud.Presenter.Target;
            var viewport = new BattleHudViewport(_canvas.Area, default);
            void Hover(Vector2 point, bool moved) =>
                hud.PreparePointers(_editor.Battle, _editor.Data, _editor.Preview, mouse: (point, moved, viewport));

            if (hoverWorldFirst)
                Hover(EmptyPoint(true), true);
            Assert.That(hud.VisiblePointerActors(_editor.Battle), Is.EqualTo(new[] { selected }));
            Hover(_canvas.Area.max, false);
            Assert.That(hud.VisiblePointerActors(_editor.Battle), Is.Empty);
            Assert.That(hud.Presenter.Target, Is.EqualTo(selected));
            Hover(EmptyPoint(true), true);
            Assert.That(hud.VisiblePointerActors(_editor.Battle), Is.EqualTo(new[] { selected }));
            Assert.That(Commands, Is.Zero);
        }

        [Test]
        public void DraggingOffAnEnemyCannotConfirmAnAttackOnEmptyGround()
        {
            _canvas.Paint();
            var hud = _canvas.Hud;
            hud.SendPointer(BattleHudIntentKind.PointerDown, 0, TargetPoint());
            hud.SendPointer(BattleHudIntentKind.PointerUp, 0, EmptyPoint(left: true));
            Assert.That(Commands, Is.Zero);
            Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Targets));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void MouseAttackConfirmsHighlightedEnemyOnEitherSideOfTheField(bool left)
        {
            BattleHudView hud = _canvas.Hud;
            hud.Presenter.Back();
            _canvas.Paint();
            Vector2 attack = _canvas.Area.position + new Vector2(86, 404);
            hud.SendPointer(BattleHudIntentKind.PointerDown, 0, attack);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 0, attack);
            Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Targets));
            string selected = hud.Presenter.Target;
            Assert.That(hud.VisiblePointerActors(_editor.Battle), Is.EqualTo(new[] { selected }));
            // A second click may arrive before repaint, without a mouse move.
            Vector2 blank = left ? attack : EmptyPoint(false);
            if (!left)
            {
                selected = hud.Presenter.Targets.Single(actor => actor.Id != selected).Id;
                Assert.That(hud.Presenter.HoverTarget(selected), Is.True);
                hud.SendPointer(BattleHudIntentKind.PointerMove, 0, blank);
            }
            Assert.That(hud.VisiblePointerActors(_editor.Battle), Is.EqualTo(new[] { selected }));
            hud.SendPointer(BattleHudIntentKind.PointerDown, 0, blank);
            Assert.That(Commands, Is.Zero);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 0, blank);
            BattleInput command = _editor.Battle.Inputs.Single(input => input.Kind == BattleInputKind.Command);
            Assert.That(command.Action, Is.EqualTo(BattleAction.Attack));
            Assert.That(command.Target, Is.EqualTo(selected));
        }

        private Vector2 EmptyPoint(bool left)
        {
            Rect area = _canvas.Area;
            Vector2 point = new(area.x + area.width * (left ? .15f : .85f), area.y + area.height * .2f);
            var actors = _editor.Battle.Actors;
            Assert.That(_editor.Preview.PickActor(point, area, actors.Select(actor => actor.Id)), Is.Null);
            foreach (BattleActorSnapshot actor in actors)
            {
                if (_editor.Preview.TryActorSelectionPoint(actor.Id, area, out Vector2 center))
                    Assert.That(Vector2.Distance(center, point), Is.GreaterThan(28));
            }
            return point;
        }

        private void Capture(string name)
        {
            string root = Environment.GetEnvironmentVariable("PAL3_BATTLE_QA_ROOT");
            if (string.IsNullOrEmpty(root))
                return;
            string folder = Path.Combine(root, "DirectSelection");
            Directory.CreateDirectory(folder);
            RenderTexture buffer = _canvas.RenderTarget;
            var image = new Texture2D(buffer.width, buffer.height, TextureFormat.RGBA32, false);
            RenderTexture previous = RenderTexture.active;
            try
            {
                RenderTexture.active = buffer;
                image.ReadPixels(new Rect(0, 0, buffer.width, buffer.height), 0, 0);
                image.Apply();

                File.WriteAllBytes(Path.Combine(folder, BattleData.Variant + (_editor.CapturedScenario.ToonRendering ? "-toon-" : "-native-") + name + ".png"), image.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
                Object.DestroyImmediate(image);
            }
        }
    }
}
