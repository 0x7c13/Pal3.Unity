// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using Battle;
    using Battle.Presentation;
    using NUnit.Framework;
    using Pal3.Tests.EditorSupport;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.TestTools;
    using Object = UnityEngine.Object;

    [Category("LocalGameData")]
    [Category("OffscreenGraphics")]
    public sealed class BattleHudPolishTests
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private BattleEditorSession _session;
        private Canvas _canvas;
        private int _magicSkill;

        private sealed class Canvas : IDisposable
        {
            public static readonly Vector2 Size = new(980, 760);
            private readonly OffscreenGui _gui;

            public readonly BattleEditorSession Editor;
            public readonly BattleHudView Hud = new();
            public readonly Rect Area = new(30, 40, 800, 600);
            public bool Enabled = true;
            public bool Touch;
            public int HotControl;
            public Vector2? Pointer;
            public int Repaints;
            public string Tooltip;
            public bool InspectionEnabled = true;
            public string InspectedActor;

            public Canvas(BattleEditorSession editor)
            {
                Editor = editor;
                _gui = new OffscreenGui(Draw);
            }

            public RenderTexture RenderTarget => _gui.RenderTarget;

            public void Paint()
            {
                int before = Repaints;
                _gui.Paint(Size);
                Assert.That(Repaints, Is.GreaterThan(before));
            }

            public void SendEvent(Event input) => _gui.SendEvent(input, Size);

            public void Dispose() => _gui.Dispose();

            private void Draw()
            {
                if (Editor?.Battle == null)
                    return;
                if (Pointer is { } pointer)
                    Event.current.mousePosition = pointer;
                EditorGUI.DrawRect(Area, new Color(.28f, .28f, .28f));
                using (new EditorGUI.DisabledScope(!Enabled))
                    Hud.Draw(Editor.Battle, Editor.Data, Editor.Preview, Area, () => Editor.SyncBattle(),
                        InspectionEnabled ? actor => InspectedActor = actor : null,
                        interaction: new BattleHudInteractionProfile(Touch));
                HotControl = GUIUtility.hotControl;
                if (Event.current.type == EventType.Repaint)
                {
                    Tooltip = GUI.tooltip;
                    Repaints++;
                }
            }
        }

        [SetUp]
        public void SetUp()
        {
            string root = Environment.GetEnvironmentVariable(BattleData.Variant + "_TEST_DATA_ROOT");
            Assert.That(Directory.Exists(root), Is.True);
            _session = new BattleEditorSession();
            _session.Load(root, 936);
            var scenario = new BattleScenario
            {
                Variant = BattleData.Variant,
                Scene = _session.Data.Scenes.First(),
                DataFingerprint = _session.Data.Fingerprint,
                Encounter = BattleEncounter.AllyAmbush,
                Music = "NONE"
            };
            BattleParticipant ally = _session.Data.CreateTestParticipant(101, BattleSide.Ally, BattleSlot.Water);
            ally.Vitals[2] = 0;
            _magicSkill = ally.Skills.First(skill =>
            {
                var info = _session.Data.Database.SkillInfos[skill.Id];
                return (int)info.Type is >= 1 and <= 3 && info.ElementAttributes.Count == 1 && info.MpConsumeValue > 0;
            }).Id;
            ally.Skills.Clear();
            ally.Skills.Add(new BattleSkill { Id = _magicSkill, Level = 4, Mastered = true });
            scenario.Participants.Add(ally);
            int enemy = _session.Data.Database.CombatActorInfos.Keys.First(id => BattleAnimationCatalog.IsBasicEnemy(_session.Data, id));
            scenario.Participants.Add(_session.Data.CreateParticipant(enemy, BattleSide.Enemy, BattleSlot.Water));
            _session.StartBattle(scenario);
            _session.Preview.Audio.Muted = _session.Preview.Effects.Muted = true;
            _canvas = new Canvas(_session);
            _canvas.Hud.Presenter.Synchronize(_session.Battle);
        }

        [TearDown]
        public void TearDown()
        {
            _canvas?.Dispose();
            _session?.Dispose();
        }

        private T Field<T>(string name) => (T)typeof(BattleHudView).GetField(name, Members).GetValue(_canvas.Hud);

        [TestCase(false)]
        [TestCase(true)]
        public void EnabledBattleControlPrecedesAnOverlappingInspectorPortrait(bool inspectionEnabled)
        {
            _canvas.InspectionEnabled = inspectionEnabled;
#if PAL3A
            BattleScenario scenario = _session.CapturedScenario;
            scenario.Pal3A.SpiritWheel.Charges = new[] { 9, 9, 9, 9, 9 };
            _session.StartBattle(scenario);
            _session.Preview.Audio.Muted = _session.Preview.Effects.Muted = true;
            _canvas.Hud.Presenter.Synchronize(_session.Battle);
            const string controlId = "wheel:264";
#elif PAL3
            const string controlId = "attack";
#endif
            _canvas.Paint();
            var controls = Field<List<(string Id, Rect Rect)>>("_hitControls");
            Rect control = controls.Single(item => item.Id == controlId).Rect;
            MethodInfo hit = typeof(BattleHudView).GetMethod("HitControl", Members);
            Vector2? opaque = null;
            for (float y = control.yMin + .5f; y < control.yMax && !opaque.HasValue; y++)
                for (float x = control.xMin + .5f; x < control.xMax; x++)
                {
                    var point = new Vector2(x, y);
                    if ((string)hit.Invoke(_canvas.Hud, new object[] { point, false, false, false }) == controlId)
                    {
                        opaque = point;
                        break;
                    }
                }
            Assert.That(opaque.HasValue, Is.True, "Use an actual opaque, enabled control pixel.");
            // Sequence portraits register after the wheel. Reproduce their
            // passive overlap without requiring a particular cast clock tick.
            controls.Add(("inspect:" + _session.Battle.Actors.Last().Id, control));
            Vector2 viewport = Field<BattleHudViewport>("_viewport").ToViewport(opaque.Value);
#if PAL3A
            _canvas.Hud.SendMouseHover(viewport);
            _canvas.Hud.SendMouseHover(_canvas.Area.position + Vector2.one);
            Assert.That(_canvas.Hud.NavigationFocusedControl, Is.EqualTo(controlId),
                "If confirm still fires a charged wheel, its focus must remain visible.");
#endif
            Assert.That(_canvas.Hud.SendPointer(BattleHudIntentKind.PointerDown, 88, viewport), Is.True);
            Assert.That(_canvas.Hud.Presenter.FocusedId, Is.EqualTo(controlId));
            Assert.That(_canvas.InspectedActor, Is.Null);
            Assert.That(_canvas.Hud.SendPointer(BattleHudIntentKind.PointerCancel, 88, viewport), Is.True);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AiOutsideCardTapDismissesWithOrWithoutAnInspectorCallback(bool inspectionEnabled)
        {
            _canvas.InspectionEnabled = inspectionEnabled;
            _canvas.Hud.Presenter.Open(BattleHudPage.Ai);
            _canvas.Paint();
            Rect card = Field<List<(string Id, Rect Rect)>>("_hitControls")
                .First(item => item.Id.StartsWith("inspect:", StringComparison.Ordinal) && item.Rect.yMin > 480).Rect;
            Vector2 point = Field<BattleHudViewport>("_viewport").ToViewport(card.center);
            Assert.That(_canvas.Hud.SendPointer(BattleHudIntentKind.PointerDown, 89, point), Is.True);
            Assert.That(_canvas.Hud.SendPointer(BattleHudIntentKind.PointerUp, 89, point), Is.True);
            Assert.That(_canvas.Hud.Presenter.Page, Is.EqualTo(BattleHudPage.Commands));
            Assert.That(_canvas.InspectedActor, Is.Null);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PassiveCardSelectionRequiresAnInspectorCallback(bool inspectionEnabled)
        {
            _canvas.InspectionEnabled = inspectionEnabled;
            _canvas.Paint();
            var card = Field<List<(string Id, Rect Rect)>>("_hitControls")
                .First(item => item.Id.StartsWith("inspect:", StringComparison.Ordinal) && item.Rect.yMin > 480);
            // The controller's portrait center is an active Repeat control. Use
            // the passive status-card corner so this test exercises inspection.
            Vector2 point = Field<BattleHudViewport>("_viewport").ToViewport(card.Rect.max - Vector2.one * 2f);
            Assert.That(_canvas.Hud.SendPointer(BattleHudIntentKind.PointerDown, 90, point), Is.EqualTo(inspectionEnabled));
            Assert.That(_canvas.InspectedActor, Is.EqualTo(inspectionEnabled ? card.Id[8..] : null));
            Assert.That(_canvas.Hud.Presenter.Page, Is.EqualTo(BattleHudPage.Commands));
        }

        [Test]
        public void EmptyAndDisabledDescriptionsStayInTheBottomStripWithReadableHoverText()
        {
            BattleHudPresenter presenter = _canvas.Hud.Presenter;
            presenter.Open(BattleHudPage.Magic);
            int category = -1;
            for (int index = 0; index < 6; index++)
            {
                presenter.SetCategory(index);
                if (presenter.Abilities().Any(row => row.Definition.Id == _magicSkill))
                {
                    category = index;
                    break;
                }
            }
            Assert.That(category, Is.GreaterThanOrEqualTo(0));
            presenter.SetCategory((category + 1) % 6);
            _canvas.Paint();
            Assert.That(presenter.Abilities(), Is.Empty);
            Assert.That(Field<string>("_descriptionText"), Is.EqualTo("此分类没有可用条目"));
            Rect strip = Field<Rect>("_descriptionRect");
            Assert.That(strip.yMin, Is.EqualTo(BattleData.Variant == "PAL3A" ? 460 : 454));
            Assert.That(strip.height, Is.EqualTo(BattleData.Variant == "PAL3A" ? 16 : 20));
            Object.DestroyImmediate(Capture("empty-category"));
            presenter.SetCategory(category);
            _canvas.Paint();
            BattleHudAbility row = presenter.Abilities().Single();
            Assert.That(row.Denied, Does.StartWith("Resource 2:"));
            Rect panel = BattleHudText.AbilityPanelBounds(BattleHudPage.Magic, BattleData.Variant == "PAL3A");
            Rect list = BattleHudText.ListBounds(BattleHudPage.Magic, BattleData.Variant == "PAL3A");
            Rect ink = new Rect(_canvas.Area.position + panel.position + list.position + new Vector2(5, 3), new Vector2(80, 13));
            _canvas.Pointer = Vector2.zero;
            _canvas.Paint();
            Texture2D normal = Capture("disabled-normal");
            int normalInk;
            try
            {
                normalInk = DarkPixels(normal, ink);
            }
            finally { Object.DestroyImmediate(normal); }
            Assert.That(normalInk, Is.GreaterThan(20));
            Vector2 point = _canvas.Area.position + panel.position + list.position + new Vector2(30, 9);
            _canvas.Pointer = point;
            _canvas.SendEvent(new Event { type = EventType.MouseMove, mousePosition = point });
            _canvas.Paint();
            Assert.That(Field<string>("_descriptionText"), Does.StartWith("神不足"));
            Assert.That(Field<string>("_descriptionText"), Does.Not.Contain("Resource"));
            Assert.That(Field<string>("_descriptionTooltip"), Does.Contain("需要").And.Contain("当前"));
            Assert.That(_canvas.Tooltip, Does.Contain("需要").And.Contain("当前"), "The full denial must be available while hovering the disabled row, without moving to the description strip.");
            Assert.That(BattleHudText.DescriptionFontSize, Is.EqualTo(14));
            Texture2D capture = Capture("disabled-hover");
            try
            {
                // Exclude the native grid lines and name/cost separator.
                Assert.That(DarkPixels(capture, ink), Is.GreaterThan(normalInk * .7f), "Hover text must remain dark on the pale native list, rather than switching to white.");
            }
            finally { Object.DestroyImmediate(capture); }
            _canvas.Pointer = _canvas.Area.position + panel.position + list.position + new Vector2(115, 9);
            _canvas.Paint();
            Assert.That(_canvas.Tooltip, Does.Contain("需要").And.Contain("当前"), "The denial tooltip must cover the cost column as well as the skill name.");
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void OutsideTapRetiresSecondaryAndDisabledGestureTails()
        {
            var hud = _canvas.Hud;
            Vector2 outside = _canvas.Area.position + new Vector2(620, 170);
            hud.Presenter.Open(BattleHudPage.Magic);
            _canvas.Paint();
            hud.SendPointer(BattleHudIntentKind.PointerDown, 1, outside);
            hud.SendPointer(BattleHudIntentKind.PointerDown, 2, outside);
            Assert.That(hud.SendPointer(BattleHudIntentKind.PointerUp, 1, outside), Is.True);
            Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Commands));
            Assert.That(hud.SendPointer(BattleHudIntentKind.PointerMove, 2, outside + Vector2.right * 40), Is.True, "A swallowed second touch must not leak a camera drag after the first touch closes the menu.");
            Assert.That(hud.SendPointer(BattleHudIntentKind.PointerUp, 2, outside), Is.True);
            hud.Presenter.Open(BattleHudPage.Magic);
            _canvas.Paint();
            hud.SendPointer(BattleHudIntentKind.PointerDown, 3, outside);
            _canvas.Enabled = false;
            _canvas.Paint();
            _canvas.Enabled = true;
            _canvas.Paint();
            Assert.That(hud.SendPointer(BattleHudIntentKind.PointerUp, 3, outside), Is.True);
            Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Magic), "A gesture invalidated during disabled input cannot dismiss a resumed menu.");
            hud.SendPointer(BattleHudIntentKind.PointerDown, 3, outside);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 3, outside);
            Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Commands), "A fresh gesture may reuse an old pointer ID.");
            hud.Presenter.Open(BattleHudPage.Magic);
            _canvas.Paint();
            hud.SendPointer(BattleHudIntentKind.PointerDown, 4, outside);
            hud.SendPointer(BattleHudIntentKind.PointerMove, 4, outside + Vector2.right * 40);
            // The old release happened outside the host. A fresh Down must
            // reset the drag state even when focus and the pointer ID survive.
            hud.SendPointer(BattleHudIntentKind.PointerDown, 4, outside);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 4, outside);
            Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Commands));
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void DisabledMagicOnlyRequestsErrorAudioForDeliberateInput()
        {
            BattleHudView hud = _canvas.Hud;
            var presenter = hud.Presenter;
            presenter.Open(BattleHudPage.Magic);
            for (int category = 0; category < 6 && presenter.Abilities().Count == 0; category++)
                presenter.SetCategory(category);
            var row = presenter.Abilities().Single();
            Assert.That(row.Denied, Does.StartWith("Resource 2:"));
            var sounds = new List<string>();
            var audio = _session.Preview.Audio;
            BattleHudAudioTests.PrepareSilentClips(audio);
            audio.PlaybackEnabled = true;
            audio.Muted = false;
            audio.SoundPlayed += sounds.Add;
            foreach (bool touch in new[] { false, true })
            {
                _canvas.Touch = touch;
                _canvas.Paint();
                hud.AcceptGuiPointer = !touch;
                Vector2 point = _canvas.Area.position + Field<List<(string Id, Rect Rect)>>("_hitControls")
                    .Single(hit => hit.Id == row.ControlId).Rect.center;
                int id = touch ? 3 : 0;
                void Send(BattleHudIntentKind kind, float dy = 0) =>
                    hud.SendPointer(kind, id, point + Vector2.up * dy, touch);

                sounds.Clear();
                if (!touch)
                {
                    // A rebuilt list can paint the same ability at the same position.
                    // Releasing an old press there must not inspect the new row.
                    Send(BattleHudIntentKind.PointerDown);
                    presenter.Open(BattleHudPage.Commands);
                    presenter.Open(BattleHudPage.Magic);
                    _canvas.Paint();
                    Send(BattleHudIntentKind.PointerUp);
                    Assert.That(sounds, Is.Empty);
                }
                Send(BattleHudIntentKind.PointerDown);
                Send(BattleHudIntentKind.PointerCancel);
                Send(BattleHudIntentKind.PointerDown);
                Send(BattleHudIntentKind.PointerMove, 24);
                Send(BattleHudIntentKind.PointerUp);
                Assert.That(sounds, Is.Empty);
                Send(BattleHudIntentKind.PointerDown);
                Send(BattleHudIntentKind.PointerUp);
                CollectionAssert.AreEqual(new[] { "wa004.wav" }, sounds, touch ? "touch" : "mouse");
            }
            hud.TakeNavigationInput();
            Assert.That(hud.SendIntent(new BattleHudIntent(BattleHudIntentKind.Confirm)), Is.False);
            CollectionAssert.AreEqual(new[] { "wa004.wav", "wa004.wav" }, sounds);
            // Scrolling can leave just part of a denied row in the viewport.
            var hits = Field<List<(string Id, Rect Rect)>>("_hitControls");
            int index = hits.FindIndex(hit => hit.Id == row.ControlId);
            var rect = hits[index].Rect;
            rect.height *= .5f;
            hits[index] = (row.ControlId, rect);
            sounds.Clear();
            Assert.That(hud.SendIntent(new BattleHudIntent(BattleHudIntentKind.Confirm)), Is.False);
            CollectionAssert.AreEqual(new[] { "wa004.wav" }, sounds);

            // A keyboard-selected row can be clipped after scrolling, too.
            hud.SendIntent(new BattleHudIntent(BattleHudIntentKind.Navigate, direction: BattleHudDirection.Down));
            Assert.That(presenter.FocusedId, Is.EqualTo(row.ControlId));
            sounds.Clear();
            hud.SendIntent(new BattleHudIntent(BattleHudIntentKind.Confirm));
            CollectionAssert.AreEqual(new[] { "wa004.wav" }, sounds);
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Magic));
        }

        [Test]
        public void DisabledMagicTouchOnlyInspectsAnUncancelledTapAndCannotConfirmAnotherControl()
        {
            _canvas.Touch = true;
            BattleHudView hud = _canvas.Hud;
            hud.AcceptGuiPointer = false;
            BattleHudPresenter presenter = hud.Presenter;
            presenter.Open(BattleHudPage.Magic);
            for (int category = 0; category < 6 && presenter.Abilities().Count == 0; category++)
                presenter.SetCategory(category);
            var row = presenter.Abilities().Single();
            Assert.That(row.Denied, Does.StartWith("Resource 2:"));
            _canvas.Paint();
            string focus = presenter.FocusedId;
            var memory = presenter.CaptureMenuMemory();
            Vector2 point = _canvas.Area.position + Field<List<(string Id, Rect Rect)>>("_hitControls")
                .Single(hit => hit.Id == row.ControlId).Rect.center;
            void Touch(BattleHudIntentKind kind, float offset = 0) =>
                hud.SendPointer(kind, 3, point + Vector2.right * offset, isTouch: true);

            Touch(BattleHudIntentKind.PointerDown);
            Touch(BattleHudIntentKind.PointerCancel);
            _canvas.Paint();
            Assert.That(Field<string>("_descriptionText"), Is.Empty);
            Touch(BattleHudIntentKind.PointerDown);
            Touch(BattleHudIntentKind.PointerMove, 24);
            Touch(BattleHudIntentKind.PointerUp);
            _canvas.Paint();
            Assert.That(Field<string>("_descriptionText"), Is.Empty);

            Touch(BattleHudIntentKind.PointerDown);
            Touch(BattleHudIntentKind.PointerUp);
            _canvas.Paint();
            Assert.That(Field<string>("_descriptionText"), Does.StartWith("神不足"));
            Assert.That(presenter.FocusedId, Is.EqualTo(focus));
            Assert.That(presenter.CaptureMenuMemory().AbilityRows, Is.EqualTo(memory.AbilityRows));
            Assert.That(presenter.CapturedPointerId, Is.Null);
            hud.TakeNavigationInput();
            Assert.That(hud.SendIntent(new BattleHudIntent(BattleHudIntentKind.Confirm)), Is.False);
            Assert.That(hud.SendIntent(new BattleHudIntent(BattleHudIntentKind.Confirm)), Is.False);
            Assert.That(presenter.ActivatedControl, Is.Null);
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Magic));
            _canvas.Paint();
            Assert.That(Field<string>("_descriptionText"), Is.Empty);

            hud.AcceptGuiPointer = true;
            string other = presenter.FocusItems().First(item => item.Enabled && item.Id.StartsWith("category:") &&
                item.Id != "category:" + presenter.Category).Id;
            Assert.That(presenter.SetFocus(other), Is.True);
            hud.SendMouseHover(point + Vector2.right);
            Assert.That(presenter.FocusedId, Is.EqualTo("category:" + presenter.Category));
            Assert.That(Field<string>("_abilityPreview"), Is.EqualTo(row.ControlId));
            _canvas.Pointer = point;
            _canvas.Paint();
            hud.SendMouseHover(point);
            hud.SendPointer(BattleHudIntentKind.PointerDown, 0, point, isTouch: false);
            hud.TakeNavigationInput();
            Assert.That(hud.SendIntent(new BattleHudIntent(BattleHudIntentKind.Confirm)), Is.False);
            Assert.That(presenter.ActivatedControl, Is.Null);
        }

        [TestCase(BattleHudPage.Skills, "skills")]
        [TestCase(BattleHudPage.Magic, "magic")]
        [TestCase(BattleHudPage.Items, "items")]
        public void TouchReopenIgnoresStaleGuiPositionAndMousePreviewReplacesOneHighlight(BattleHudPage page, string command)
        {
            BattleScenario scenario = _session.CapturedScenario;
            scenario.Participants[0] = _session.Data.CreateTestParticipant(101, BattleSide.Ally, BattleSlot.Water);
            scenario.Items = _session.Data.Database.GameItemInfos.Values.Where(item => (int)item.Type == 1)
                .Take(10).Select(item => new BattleItem { Id = checked((int)item.Id), Count = 1 }).ToList();
            _session.StartBattle(scenario);
            _session.Preview.Audio.Muted = _session.Preview.Effects.Muted = true;
            _canvas.Touch = true;
            BattleHudView hud = _canvas.Hud;
            hud.AcceptGuiPointer = false;
            BattleHudPresenter presenter = hud.Presenter;
            presenter.Synchronize(_session.Battle);
            presenter.Open(page);
            if (page == BattleHudPage.Magic)
            {
                // The first learned element differs between the two protagonists.
                for (int category = 0; category < 6 && presenter.Abilities().Count < 3; category++)
                    presenter.SetCategory(category);
            }
            var rows = presenter.Abilities();
            Assert.That(rows.Count, Is.GreaterThanOrEqualTo(3));
            var down = new BattleHudIntent(BattleHudIntentKind.Navigate, direction: BattleHudDirection.Down);
            for (int i = 0; i <= rows.Count && presenter.FocusedId != rows[1].ControlId; i++)
                Assert.That(presenter.Handle(down), Is.True);
            Assert.That(presenter.FocusedId, Is.EqualTo(rows[1].ControlId));
            presenter.Back();
            _canvas.Paint();

            Vector2 Center(string id) => _canvas.Area.position +
                Field<List<(string Id, Rect Rect)>>("_hitControls").Single(item => item.Id == id).Rect.center;

            Vector2 tap = Center(command);
            Assert.That(hud.SendPointer(BattleHudIntentKind.PointerDown, 1, tap), Is.True);
            Assert.That(hud.SendPointer(BattleHudIntentKind.PointerUp, 1, tap), Is.True);
            Assert.That(presenter.Page, Is.EqualTo(page));
            Assert.That(presenter.FocusedId, Is.EqualTo(rows[1].ControlId));
            _canvas.Pointer = Vector2.zero;
            _canvas.Paint();
            Vector2 second = Center(rows[1].ControlId);
            Vector2 third = Center(rows[2].ControlId);

            (Color, Color, string) ReadRows(string name)
            {
                Texture2D image = Capture(page + "-" + name);
                try
                {
                    Color Background(Vector2 center) => image.GetPixelBilinear(
                        center.x / Canvas.Size.x, 1 - center.y / Canvas.Size.y);

                    return (Background(second), Background(third), Field<string>("_descriptionText"));
                }
                finally
                {
                    Object.DestroyImmediate(image);
                }
            }

            var focused = ReadRows("focus");
            _canvas.Pointer = third;
            Assert.That(ReadRows("touch"), Is.EqualTo(focused));
            hud.SendPointer(BattleHudIntentKind.PointerDown, 9, third, true);
            typeof(BattleHudView).GetField("_rowPressTime", Members).SetValue(hud, BattleGui.TimeSeconds - .2);
            hud.SendPointer(BattleHudIntentKind.PointerMove, 9, second, true);
            Assert.That(ReadRows("drag-up"), Is.EqualTo(focused));
            hud.SendPointer(BattleHudIntentKind.PointerMove, 9, third, true);
            var dragged = ReadRows("drag-down");
            hud.SendPointer(BattleHudIntentKind.PointerCancel, 9, third, true);
            Assert.That(ReadRows("cancel"), Is.EqualTo(focused));
            hud.SendPointer(BattleHudIntentKind.PointerDown, 9, second, true);
            typeof(BattleHudView).GetField("_rowPressTime", Members).SetValue(hud, BattleGui.TimeSeconds - .2);
            hud.SendPointer(BattleHudIntentKind.PointerMove, 9, third, true);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 9, third, true);
            Assert.That(ReadRows("lift"), Is.EqualTo(dragged));
            Assert.That(presenter.Page, Is.EqualTo(page));
            Assert.That(presenter.FocusedId, Is.EqualTo(rows[1].ControlId));
            hud.SendPointer(BattleHudIntentKind.PointerDown, 9, third, true);
            hud.SendPointer(BattleHudIntentKind.PointerCancel, 9, third, true);
            hud.AcceptGuiPointer = true;
            Assert.That(ReadRows("idle-mouse"), Is.EqualTo(focused));

            // Take over with a real mouse, then move only the repaint coordinate.
            hud.SendMouseHover(_canvas.Area.position + Vector2.one);
            var preview = ReadRows("hover");
            Assert.That(dragged, Is.EqualTo(preview), "Touch and mouse must highlight and describe the same row.");
            Assert.That(preview.Item1, Is.Not.EqualTo(focused.Item1), "The previous row must lose its highlight.");
            Assert.That(preview.Item2, Is.Not.EqualTo(focused.Item2), "The new row must gain the highlight.");
            Assert.That(presenter.FocusedId, Is.EqualTo(rows[1].ControlId));
            hud.TakeNavigationInput();
            Assert.That(ReadRows("navigation"), Is.EqualTo(focused));
            Assert.That(presenter.Handle(down), Is.True);
            Assert.That(presenter.FocusedId, Is.EqualTo(rows[2].ControlId));
            Assert.That(ReadRows("next"), Is.EqualTo(preview), "Mouse preview and navigation must describe the same single row.");

            // A stationary pointer may cover a different row after opening or scrolling.
            // Navigate and confirm without giving takeover an intervening repaint.
            hud.SendMouseHover(_canvas.Area.position + Vector2.one * 2);
            _canvas.Pointer = second;
            _canvas.Paint();
            hud.TakeNavigationInput();
            Assert.That(hud.SendIntent(new BattleHudIntent(BattleHudIntentKind.Navigate, direction: BattleHudDirection.Up)), Is.True);
            Assert.That(presenter.FocusedId, Is.EqualTo(rows[0].ControlId));
            hud.SendMouseHover(_canvas.Area.position + Vector2.one * 3);
            var visible = rows.First(row => row.Denied == null);
            if (visible.ControlId == presenter.FocusedId)
                Assert.That(presenter.Handle(down), Is.True);
            _canvas.Pointer = Center(visible.ControlId);
            _canvas.Paint();
            Assert.That(presenter.FocusedId, Is.Not.EqualTo(visible.ControlId));
            if (page == BattleHudPage.Magic)
                hud.DispatchGamepadNavigation(_session.Battle, new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Confirm), null);
            else
            {
                hud.TakeNavigationInput();
                hud.SendIntent(BattleHudView.KeyboardIntent(KeyCode.Return).Value);
            }
            Assert.That(presenter.ActivatedControl, Is.EqualTo(visible.ControlId));
        }

        private BattleHudView OpenTouchItems(int count = 20)
        {
            BattleScenario scenario = _session.CapturedScenario;
            // Some PAL3A type 1 items only affect status and never enter the recovery list.
            scenario.Items = _session.Data.Database.GameItemInfos.Values.Where(item => (int)item.Type == 1)
                .Select(BattleDefinitionCompiler.Item)
                .Where(item => item.Revives || item.Attributes.Any(effect => effect.Attribute <= 2 &&
                    (effect.Mode == BattleValueMode.RecoverToMax || effect.Value > 0)))
                .Take(count).Select(item => new BattleItem { Id = item.Id, Count = 1 }).ToList();
            Assert.That(scenario.Items.Count, Is.GreaterThanOrEqualTo(Math.Min(count, 10)));
            _session.StartBattle(scenario);
            _session.Preview.Audio.Muted = _session.Preview.Effects.Muted = true;
            BattleHudView hud = _canvas.Hud;
            hud.Presenter.Synchronize(_session.Battle);
            hud.Presenter.Open(BattleHudPage.Items);
            _canvas.Touch = true;
            hud.AcceptGuiPointer = false;
            _canvas.Paint();
            return hud;
        }

        private Vector2 ControlCenter(string id) => _canvas.Area.position +
            Field<List<(string Id, Rect Rect)>>("_hitControls").Single(hit => hit.Id == id).Rect.center;

        [TestCase(3)]
        [TestCase(20)]
        public void DragAcrossItemsFollowsFingerWithoutUsingAnything(int count)
        {
            var hud = OpenTouchItems(count);
            var rows = hud.Presenter.Abilities();
            string original = hud.Presenter.FocusedId;
            Vector2 first = ControlCenter(rows[0].ControlId);
            hud.SendPointer(BattleHudIntentKind.PointerDown, 7, first, true);
            string previous = null;
            foreach (int i in new[] { 1, 2, 1 })
            {
                hud.SendPointer(BattleHudIntentKind.PointerMove, 7, ControlCenter(rows[i].ControlId), true);
                _canvas.Paint();
                Assert.That(Field<string>("_abilityPreview"), Is.EqualTo(rows[i].ControlId));
                Assert.That(Field<string>("_descriptionText"), Is.Not.Empty.And.Not.EqualTo(previous));
                previous = Field<string>("_descriptionText");
                Assert.That(Field<Vector2>("_listScroll").y, Is.Zero);
            }
            hud.SendPointer(BattleHudIntentKind.PointerUp, 7, ControlCenter(rows[1].ControlId), true);
            Assert.That(hud.Presenter.ActivatedControl, Is.Null);
            Assert.That(hud.Presenter.FocusedId, Is.EqualTo(original));
            _canvas.Paint();
            Assert.That(Field<string>("_abilityPreview"), Is.EqualTo(rows[1].ControlId));
            Assert.That(Field<string>("_descriptionText"), Is.EqualTo(previous));
            hud.SendPointer(BattleHudIntentKind.PointerDown, 7, ControlCenter(rows[1].ControlId), true);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 7, ControlCenter(rows[1].ControlId), true);
            Assert.That(hud.Presenter.ActivatedControl, Is.EqualTo(rows[1].ControlId));
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void DraggingAnEnabledItemNeverCommitsThePress(bool sendMove, bool returnToStart)
        {
            var hud = OpenTouchItems(3);
            var rows = hud.Presenter.Abilities();
            string original = rows[0].ControlId;
            string pressed = rows[1].ControlId;
            Assert.That(hud.Presenter.SetFocus(original), Is.True);
            _canvas.Paint();
            Vector2 start = ControlCenter(pressed);
            Vector2 end = start + Vector2.right * 24;
            Assert.That(hud.SendPointer(BattleHudIntentKind.PointerDown, 4, start, true), Is.True);
            if (sendMove)
                hud.SendPointer(BattleHudIntentKind.PointerMove, 4, end, true);
            if (returnToStart)
                hud.SendPointer(BattleHudIntentKind.PointerMove, 4, start, true);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 4, returnToStart ? start : end, true);
            _canvas.Paint();
            Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Items));
            Assert.That(hud.Presenter.CapturedPointerId, Is.Null);
            Assert.That(hud.Presenter.FocusedId, Is.EqualTo(original));

            // A small amount of motion must still count as a tap.
            hud.SendPointer(BattleHudIntentKind.PointerDown, 4, start, true);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 4, start + Vector2.right * 3, true);
            Assert.That(hud.Presenter.ActivatedControl, Is.EqualTo(pressed));
        }

        [Test]
        public void MovingFromOutsideTheListIntoAnItemCannotActivateIt()
        {
            var hud = OpenTouchItems();
            string id = hud.Presenter.Abilities()[1].ControlId;
            Rect row = Field<List<(string Id, Rect Rect)>>("_hitControls").Single(hit => hit.Id == id).Rect;
            Vector2 outside = _canvas.Area.position + new Vector2(row.xMin - 1, row.center.y);
            Assert.That(Field<Rect>("_touchPanel").Contains(outside), Is.False);
            hud.SendPointer(BattleHudIntentKind.PointerDown, 12, outside, true);
            hud.SendPointer(BattleHudIntentKind.PointerMove, 12, ControlCenter(id), true);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 12, ControlCenter(id), true);
            Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Items));
            Assert.That(hud.Presenter.ActivatedControl, Is.Null);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NavigationTakesOverThePressedItemAfterMinorTouchMotion(bool gamepad)
        {
            var hud = OpenTouchItems();
            var rows = hud.Presenter.Abilities();
            Vector2 start = ControlCenter(rows[1].ControlId);
            hud.SendPointer(BattleHudIntentKind.PointerDown, 7, start, true);
            hud.SendPointer(BattleHudIntentKind.PointerMove, 7, start + Vector2.right * 3, true);
            _canvas.Paint();
            Assert.That(Field<string>("_abilityPreview"), Is.EqualTo(rows[1].ControlId));
            if (gamepad)
                hud.DispatchGamepadNavigation(_session.Battle, new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Confirm), null);
            else
                _canvas.SendEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.Return });
            Assert.That(hud.Presenter.ActivatedControl, Is.EqualTo(rows[1].ControlId));
            hud.SendPointer(BattleHudIntentKind.PointerUp, 7, start, true);
            Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Targets));
        }

        [Test]
        public void ReturningFromTargetsNeedsOnePaintBeforeItemConfirmation()
        {
            BattleHudView hud = OpenTouchItems();
            void Send(BattleEditorGamepadIntentKind kind) =>
                hud.DispatchGamepadNavigation(_session.Battle, new BattleEditorGamepadIntent(kind), null);

            Send(BattleEditorGamepadIntentKind.Confirm);
            Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Targets));
            _canvas.Paint();
            Send(BattleEditorGamepadIntentKind.Cancel);
            Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Items));
            Send(BattleEditorGamepadIntentKind.Confirm);
            Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Items));
            _canvas.Paint();
            Send(BattleEditorGamepadIntentKind.Confirm);
            Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Targets));
        }

        [Test]
        public void LostTouchMustRetireTheTemporaryItemPreview()
        {
            BattleHudView hud = OpenTouchItems();
            var rows = hud.Presenter.Abilities();
            Assert.That(hud.Presenter.SetFocus(rows[0].ControlId), Is.True);
            _canvas.Paint();
            hud.SendPointer(BattleHudIntentKind.PointerDown, 7, ControlCenter(rows[1].ControlId), true);
            Assert.That(Field<string>("_abilityPreview"), Is.EqualTo(rows[1].ControlId));
            hud.CancelUnreleasedTouch();
            _canvas.Paint();
            hud.DispatchGamepadNavigation(_session.Battle, new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Confirm), null);
            Assert.That(hud.Presenter.ActivatedControl, Is.EqualTo(rows[0].ControlId));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void DraggingThePortraitNeverRepeatsTheLastCommand(bool returnToStart)
        {
            _canvas.Touch = true;
            _canvas.Paint();
            var hud = _canvas.Hud;
            Vector2 start = ControlCenter("repeat");
            int before = _session.Battle.RecordedInputCount;
            hud.SendPointer(BattleHudIntentKind.PointerDown, 7, start, true);
            Assert.That(hud.Presenter.PressedControlId, Is.EqualTo("repeat"));
            if (returnToStart)
                hud.SendPointer(BattleHudIntentKind.PointerMove, 7, start + Vector2.right * 100, true);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 7, returnToStart ? start : start + Vector2.right * 12, true);
            Assert.That(_session.Battle.RecordedInputCount, Is.EqualTo(before));
            Assert.That(hud.Presenter.CapturedPointerId, Is.Null);
            hud.SendPointer(BattleHudIntentKind.PointerDown, 7, start, true);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 7, start + Vector2.right * 3, true);
            Assert.That(_session.Battle.RecordedInputCount, Is.GreaterThan(before));
        }

#if PAL3A
        [Test]
        public void RightClickClosesSpiritShortcutWithoutMovingTheMouse()
        {
            var hud = _canvas.Hud;
            hud.TakeGamepadInput(_session.Battle);
            hud.SendGamepadIntent(new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.LeftTrigger));
            hud.SendGamepadIntent(new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.NextSection));
            _canvas.Paint();
            Assert.That(hud.Presenter.FocusedId, Is.EqualTo("wheel:264"));

            _canvas.SendEvent(new Event { type = EventType.MouseDown, button = 1, mousePosition = _canvas.Area.center });
            _canvas.Paint();
            Assert.That(hud.Presenter.FocusedId, Is.EqualTo("attack"));
            Assert.That(Field<string>("_fanSelection"), Is.Null);
        }
#endif

        [Test]
        public void RightClickBackRetiresHeldGamepadDirection()
        {
            var hud = OpenTouchItems();
            hud.AcceptGuiPointer = true;
            hud.TakeGamepadInput(_session.Battle);
            hud.SendGamepadIntent(new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Navigate,
                BattleHudDirection.Down, pointingDirection: BattleHudDirection.Down));
            Assert.That(hud.NavigationFocusedControl, Is.Not.Null);
            int takeovers = 0;
            hud.PointerTookControl += () => takeovers++;
            _canvas.SendEvent(new Event { type = EventType.MouseDown, button = 1, mousePosition = _canvas.Area.center });
            _canvas.SendEvent(new Event { type = EventType.MouseUp, button = 1, mousePosition = _canvas.Area.center });
            _canvas.Paint();
            Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Commands));
            Assert.That(hud.NavigationFocusedControl, Is.Null);
            Assert.That(takeovers, Is.EqualTo(1));
            Assert.That(hud.Presenter.FocusedId, Is.EqualTo("attack"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FingerHeldOutsideTheHudCannotTakeOverCommandsOrItems(bool items)
        {
            var hud = items ? OpenTouchItems() : _canvas.Hud;
            _canvas.Touch = true;
            _canvas.Paint();
            hud.SetInputFocus(false);
            hud.SetInputFocus(true);
            hud.TakeNavigationInput();
            string focus = hud.Presenter.FocusedId;
            string control = items ? hud.Presenter.Abilities()[1].ControlId : "defend";
            Vector2 point = ControlCenter(control);
            int takeovers = 0;
            hud.PointerTookControl += () => takeovers++;
            hud.SendPointer(BattleHudIntentKind.PointerMove, 9, point, true);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 9, point, true);
            Assert.That(hud.Presenter.FocusedId, Is.EqualTo(focus));
            Assert.That(takeovers, Is.Zero);
            hud.SendPointer(BattleHudIntentKind.PointerDown, 9, point, true);
            Assert.That(takeovers, Is.EqualTo(1));
            hud.SendPointer(BattleHudIntentKind.PointerCancel, 9, point, true);
        }

        [TestCase("defend")]
        [TestCase("category:2")]
        public void DraggingAwayAndBackDoesNotActivateATouchButton(string control)
        {
            BattleHudView hud = _canvas.Hud;
            if (control == "category:2")
                hud.Presenter.Open(BattleHudPage.Items);
            _canvas.Touch = true;
            _canvas.Paint();
            Vector2 start = ControlCenter(control);
            int before = _session.Battle.RecordedInputCount;
            hud.SendPointer(BattleHudIntentKind.PointerDown, 11, start, true);
            Assert.That(hud.Presenter.PressedControlId, Is.EqualTo(control));
            hud.SendPointer(BattleHudIntentKind.PointerMove, 11, start + Vector2.right * 100, true);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 11, start, true);
            Assert.That(hud.Presenter.CapturedPointerId, Is.Null);
            Assert.That(_session.Battle.RecordedInputCount, Is.EqualTo(before));
            Assert.That(hud.Presenter.Category, Is.Zero);
            hud.SendPointer(BattleHudIntentKind.PointerDown, 11, start, true);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 11, start + Vector2.right * 3, true);
            if (control == "category:2")
                Assert.That(hud.Presenter.Category, Is.EqualTo(2));
            else
                Assert.That(_session.Battle.RecordedInputCount, Is.GreaterThan(before));
        }

        [Test]
        public void MousePreviewOfAClippedItemMustBeRevealedBeforeSubmit()
        {
            var hud = OpenTouchItems();
            var rows = hud.Presenter.Abilities();
            Assert.That(hud.Presenter.SetFocus(rows[1].ControlId), Is.True);
            _canvas.Paint();
            typeof(BattleHudView).GetField("_listScroll", Members).SetValue(hud, new Vector2(0, 17));
            _canvas.Paint();
            Vector2 point = ControlCenter(rows[0].ControlId);
            hud.AcceptGuiPointer = true;
            hud.SendMouseHover(_canvas.Area.position + Vector2.one);
            _canvas.Pointer = point;
            _canvas.Paint();
            Assert.That(Field<string>("_abilityPreview"), Is.EqualTo(rows[0].ControlId));
            hud.TakeNavigationInput();
            hud.SendIntent(new BattleHudIntent(BattleHudIntentKind.Confirm));
            Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Items));
            _canvas.Paint();
            Assert.That(Field<Vector2>("_listScroll").y, Is.Zero);
            hud.SendIntent(new BattleHudIntent(BattleHudIntentKind.Confirm));
            Assert.That(hud.Presenter.ActivatedControl, Is.EqualTo(rows[0].ControlId));
        }

        [Test]
        public void ItemPanKeepsThePreviousSelectionEvenWhenStartingOnAnotherRow()
        {
            var hud = OpenTouchItems();
            var rows = hud.Presenter.Abilities();
            string original = rows[1].ControlId;
            Assert.That(hud.Presenter.SetFocus(original), Is.True);
            _canvas.Paint();
            Vector2 start = ControlCenter(rows[3].ControlId);
            Vector2 end = start - Vector2.up * 20;
            hud.SendPointer(BattleHudIntentKind.PointerDown, 8, start, true);
            hud.SendPointer(BattleHudIntentKind.PointerMove, 8, start + Vector2.right * 24, true);
            hud.SendPointer(BattleHudIntentKind.PointerMove, 8, end, true);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 8, end, true);
            _canvas.Paint();
            Assert.That(Field<Vector2>("_listScroll").y, Is.GreaterThan(0));
            Assert.That(hud.Presenter.FocusedId, Is.EqualTo(original));
            hud.DispatchGamepadNavigation(_session.Battle, new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Confirm), null);
            Assert.That(hud.Presenter.ActivatedControl, Is.EqualTo(original));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ConfirmWaitsForNewCategoryOrClippedItemToBecomeVisible(bool changeCategory)
        {
            var hud = OpenTouchItems();
            var presenter = hud.Presenter;
            string item = presenter.Abilities()[0].ControlId;
            if (changeCategory)
            {
                presenter.SetCategory(1);
                _canvas.Paint();
                hud.DispatchGamepadNavigation(_session.Battle, new BattleEditorGamepadIntent(
                    BattleEditorGamepadIntentKind.Navigate, BattleHudDirection.Left), null);
                Assert.That(presenter.Category, Is.Zero);
            }
            else
            {
                Assert.That(presenter.SetFocus(item), Is.True);
                _canvas.Paint();
                typeof(BattleHudView).GetField("_listScroll", Members).SetValue(hud, new Vector2(0, 18));
                _canvas.Paint();
                Assert.That(Field<List<(string Id, Rect Rect)>>("_hitControls").Single(hit => hit.Id == item).Rect.height,
                    Is.LessThan(3));
            }
            void Confirm() => hud.DispatchGamepadNavigation(_session.Battle,
                new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Confirm), null);
            Assert.That(presenter.FocusedId, Is.EqualTo(item));
            Confirm();
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Items));
            _canvas.Paint();
            Assert.That(Field<Vector2>("_listScroll").y, Is.Zero);
            Confirm();
            Assert.That(presenter.ActivatedControl, Is.EqualTo(item));
        }

        [Test]
        public void FocusedAiToggleDisplaysItsActualStateAfterEachTap()
        {
            BattleHudView hud = _canvas.Hud;
            var presenter = hud.Presenter;
            presenter.AllowToolAiEditing = false;
            presenter.Open(BattleHudPage.Ai);
            _canvas.Touch = true;
            hud.AcceptGuiPointer = false;
            if ((presenter.AiFlags(presenter.Controller) & 32) == 0)
                presenter.ToggleAiDraft(5);
            _canvas.Paint();
            const string control = "flag:1";
            Vector2 point = ControlCenter(control);
            Color[] TapAndRead()
            {
                int previous = presenter.AiFlags(presenter.Controller);
                hud.SendPointer(BattleHudIntentKind.PointerDown, 1, point, true);
                hud.SendPointer(BattleHudIntentKind.PointerUp, 1, point, true);
                Assert.That(presenter.AiFlags(presenter.Controller) ^ previous, Is.EqualTo(2));
                Assert.That(presenter.FocusedId, Is.EqualTo(control));
                Texture2D image = Capture("ai-toggle");
                try
                {
                    return image.GetPixels((int)point.x - 25, image.height - (int)point.y - 8, 50, 16);
                }
                finally
                {
                    Object.DestroyImmediate(image);
                }
            }
            Color[] first = TapAndRead();
            Color[] second = TapAndRead();
            Assert.That(first.Zip(second, (a, b) => a != b).Count(changed => changed), Is.GreaterThan(10));
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void ConfirmRevealsOffscreenItemBeforeAllowingSubmission(bool gamepad, bool moveBeforeConfirm)
        {
            BattleHudView hud = OpenTouchItems();
            BattleHudPresenter presenter = hud.Presenter;
            var rows = presenter.Abilities();
            presenter.SetFocus(rows[0].ControlId);
            _canvas.Paint();
            var hits = Field<List<(string Id, Rect Rect)>>("_hitControls");
            var start = _canvas.Area.position + hits.First(h => h.Id == rows[0].ControlId).Rect.center;
            var end = start - Vector2.up * 76;
            Assert.That(hud.SendPointer(BattleHudIntentKind.PointerDown, 8, start, true), Is.True);
            Assert.That(hud.SendPointer(BattleHudIntentKind.PointerMove, 8, end, true), Is.True);
            _canvas.Paint();
            Assert.That(hud.SendPointer(BattleHudIntentKind.PointerUp, 8, end, true), Is.True);
            _canvas.Paint();
            if (moveBeforeConfirm)
                hud.DispatchGamepadNavigation(_session.Battle, new BattleEditorGamepadIntent(
                    BattleEditorGamepadIntentKind.Navigate, BattleHudDirection.Down), null);
            string focused = rows[moveBeforeConfirm ? 1 : 0].ControlId;
            Assert.That(presenter.FocusedId, Is.EqualTo(focused));
            Assert.That(hits.Any(hit => hit.Id == focused), Is.False);

            void Confirm()
            {
                if (gamepad)
                    hud.DispatchGamepadNavigation(_session.Battle, new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Confirm), null);
                else
                {
                    hud.TakeNavigationInput();
                    hud.SendIntent(BattleHudView.KeyboardIntent(KeyCode.Return).Value);
                }
            }
            Confirm();
            Confirm();
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Items));
            Assert.That(presenter.ActivatedControl, Is.Null);
            _canvas.Paint();
            Assert.That(hits.Any(hit => hit.Id == focused), Is.True);
            Assert.That(presenter.FocusedId, Is.EqualTo(focused));
            Confirm();
            Assert.That(presenter.ActivatedControl, Is.EqualTo(focused));
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Targets));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SwitchingWhileHoldingATabStartsAtTheFocusedCategoryAndRetiresTheRelease(bool gamepad)
        {
            BattleHudView hud = _canvas.Hud;
            BattleHudPresenter presenter = hud.Presenter;
            presenter.Open(BattleHudPage.Items);
            _canvas.Touch = true;
            _canvas.Paint();
            Assert.That(presenter.Category, Is.Zero);
            const string tab = "category:2";
            Rect rect = Field<List<(string Id, Rect Rect)>>("_hitControls").Single(hit => hit.Id == tab).Rect;
            Vector2 point = _canvas.Area.position + rect.center;
            hud.SendPointer(BattleHudIntentKind.PointerDown, 11, point, true);
            _canvas.Paint();
            Assert.That(Field<string>("_renderFocusedId"), Is.EqualTo(tab));
            if (gamepad)
                hud.DispatchGamepadNavigation(_session.Battle, new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.PreviousSection), null);
            else
                _canvas.SendEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.LeftArrow });
            Assert.That(presenter.Category, Is.EqualTo(1));
            Assert.That(presenter.CapturedPointerId, Is.Null);
            hud.SendPointer(BattleHudIntentKind.PointerUp, 11, point, true);
            Assert.That(presenter.Category, Is.EqualTo(1));
        }

        [Test]
        public void TouchInspectionOfDeniedMagicRetiresThePreviousTabHover()
        {
            _canvas.Touch = true;
            BattleHudView hud = _canvas.Hud;
            BattleHudPresenter presenter = hud.Presenter;
            presenter.Open(BattleHudPage.Magic);
            for (int category = 0; category < 6 && presenter.Abilities().Count == 0; category++)
                presenter.SetCategory(category);
            var row = presenter.Abilities().Single();
            Assert.That(row.Denied, Does.StartWith("Resource 2:"));
            _canvas.Paint();
            int active = presenter.Category;
            Vector2 point = _canvas.Area.position + Field<List<(string Id, Rect Rect)>>("_hitControls")
                .Single(hit => hit.Id == row.ControlId).Rect.center;
            void Touch(BattleHudIntentKind kind) =>
                hud.SendPointer(kind, 3, point, isTouch: true);

            hud.AcceptGuiPointer = true;
            string other = presenter.FocusItems().First(item => item.Enabled && item.Id.StartsWith("category:") &&
                item.Id != "category:" + presenter.Category).Id;
            Rect rect = Field<List<(string Id, Rect Rect)>>("_hitControls").Single(hit => hit.Id == other).Rect;
            for (int x = 1; x < rect.width && presenter.FocusedId != other; x++)
                hud.SendMouseHover(_canvas.Area.position + new Vector2(rect.x + x, rect.center.y));
            Assert.That(presenter.FocusedId, Is.EqualTo(other));
            _canvas.Paint();
            Touch(BattleHudIntentKind.PointerDown);
            _canvas.Paint();
            Touch(BattleHudIntentKind.PointerUp);
            _canvas.Paint();
            Assert.That(Field<string>("_renderFocusedId"), Is.EqualTo("category:" + active));
            Assert.That(Field<string>("_abilityPreview"), Is.EqualTo(row.ControlId));
            for (int i = 0; i < 2; i++)
            {
                hud.TakeNavigationInput();
                hud.SendIntent(BattleHudView.KeyboardIntent(KeyCode.Return).Value);
                _canvas.Paint();
                Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Magic));
                Assert.That(presenter.Category, Is.EqualTo(active));
                Assert.That(presenter.ActivatedControl, Is.Not.EqualTo(other));
            }
        }

        [Test]
        public void ItemNavigationWrapRevealsThePreviouslyFocusedFirstRow()
        {
            BattleScenario scenario = _session.CapturedScenario;
            scenario.Items = _session.Data.Database.GameItemInfos.Values.Where(item => (int)item.Type == 1)
                .Take(20).Select(item => new BattleItem { Id = checked((int)item.Id), Count = 1 }).ToList();
            Assert.That(scenario.Items.Count, Is.GreaterThan(8));
            _session.StartBattle(scenario);

            _session.Preview.Audio.Muted = _session.Preview.Effects.Muted = true;
            BattleHudView hud = _canvas.Hud;
            BattleHudPresenter presenter = hud.Presenter;
            presenter.Synchronize(_session.Battle);
            presenter.Open(BattleHudPage.Items);
            var rows = presenter.Abilities();
            hud.TakeNavigationInput();
            presenter.SetFocus(rows[0].ControlId);
            _canvas.Paint();
            Rect list = Field<Rect>("_touchPanel");
            Vector2 point = new(list.center.x, list.yMax - 8);
            _canvas.Pointer = point;
            _canvas.SendEvent(new Event { type = EventType.ScrollWheel, mousePosition = point, delta = new Vector2(0, 100) });
            _canvas.Paint();
            _canvas.Paint();
            Assert.That(Field<string>("_abilityPreview"), Is.EqualTo(rows.Last().ControlId));
            Assert.That(presenter.FocusedId, Is.EqualTo(rows[0].ControlId));
            hud.TakeNavigationInput();
            Assert.That(hud.SendIntent(BattleHudView.KeyboardIntent(KeyCode.DownArrow).Value), Is.True);
            _canvas.Paint();
            Assert.That(presenter.FocusedId, Is.EqualTo(rows[0].ControlId));
            Assert.That(Field<Vector2>("_listScroll").y, Is.Zero);
            Assert.That(Field<List<(string Id, Rect Rect)>>("_hitControls").Any(hit => hit.Id == presenter.FocusedId), Is.True);
            hud.SendIntent(new BattleHudIntent(BattleHudIntentKind.Confirm));
            Assert.That(presenter.ActivatedControl, Is.EqualTo(rows[0].ControlId));
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Targets));
        }

        [TestCase(BattleHudPage.Items)]
        [TestCase(BattleHudPage.Magic)]
        public void CancelledTabTouchDoesNotLeaveAnInactiveCategoryFocused(BattleHudPage page)
        {
            BattleHudView hud = _canvas.Hud;
            BattleHudPresenter presenter = hud.Presenter;
            presenter.Open(page);
            int active = presenter.Category;
            _canvas.Touch = true;
            _canvas.Paint();
            string tab = presenter.FocusItems().First(item => item.Enabled && item.Id.StartsWith("category:") &&
                item.Id != "category:" + active).Id;
            Rect rect = Field<List<(string Id, Rect Rect)>>("_hitControls").Single(hit => hit.Id == tab).Rect;
            for (int x = 1; x < rect.width && !presenter.CapturedPointerId.HasValue; x += 2)
                hud.SendPointer(BattleHudIntentKind.PointerDown, 11, _canvas.Area.position + new Vector2(rect.x + x, rect.center.y), true);
            Assert.That(presenter.PressedControlId, Is.EqualTo(tab));
            hud.SendPointer(BattleHudIntentKind.PointerCancel, 11, _canvas.Area.position + rect.center, true);
            _canvas.Paint();
            Assert.That(presenter.CapturedPointerId, Is.Null);
            Assert.That(presenter.Category, Is.EqualTo(active));
            Assert.That(presenter.FocusedId, Is.EqualTo("category:" + active));
            Assert.That(Field<string>("_renderFocusedId"), Is.EqualTo(presenter.FocusedId));

            // Moving the mouse off the tab must also retire its preview.
            for (int x = 1; x < rect.width && presenter.FocusedId != tab; x++)
                hud.SendMouseHover(_canvas.Area.position + new Vector2(rect.x + x, rect.center.y));
            Assert.That(presenter.FocusedId, Is.EqualTo(tab));
            hud.SendMouseHover(_canvas.Area.position + Vector2.one);
            Assert.That(presenter.FocusedId, Is.EqualTo("category:" + active));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SkillCycleStartsFromTheVisibleMousePreview(bool previous)
        {
            BattleScenario scenario = _session.CapturedScenario;
            scenario.Participants[0] = _session.Data.CreateTestParticipant(101, BattleSide.Ally, BattleSlot.Water);
            _session.StartBattle(scenario);
            _session.Preview.Audio.Muted = _session.Preview.Effects.Muted = true;
            BattleHudView hud = _canvas.Hud;
            BattleHudPresenter presenter = hud.Presenter;
            presenter.Synchronize(_session.Battle);
            presenter.Open(BattleHudPage.Skills);
            _canvas.Paint();
            var rows = presenter.FocusItems().Where(item => item.Enabled).ToArray();
            Assert.That(rows.Length, Is.GreaterThanOrEqualTo(2));
            Assert.That(presenter.SetFocus(rows[0].Id), Is.True);
            hud.SendMouseHover(_canvas.Area.position + Vector2.one);
            _canvas.Pointer = _canvas.Area.position +
                Field<List<(string Id, Rect Rect)>>("_hitControls").Single(hit => hit.Id == rows[1].Id).Rect.center;
            _canvas.Paint();
            Assert.That(Field<string>("_abilityPreview"), Is.EqualTo(rows[1].Id));
            Assert.That(presenter.FocusedId, Is.EqualTo(rows[0].Id));
            if (previous)
                hud.DispatchGamepadNavigation(_session.Battle, new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.PreviousSection), null);
            else
            {
                hud.TakeNavigationInput();
                Assert.That(hud.SendIntent(BattleHudView.KeyboardIntent(KeyCode.Tab).Value), Is.True);
            }
            Assert.That(presenter.FocusedId, Is.EqualTo(rows[previous ? 0 : 2 % rows.Length].Id));
        }

        [Test]
        public void TouchListLeavesTheNativeScrollbarDragAndReleaseWithItsOwner()
        {
            BattleScenario scenario = _session.CapturedScenario;
            scenario.Items = _session.Data.Database.GameItemInfos.Values.Where(item => (int)item.Type == 1)
                .Take(20).Select(item => new BattleItem { Id = checked((int)item.Id), Count = 1 }).ToList();
            Assert.That(scenario.Items.Count, Is.GreaterThan(8));
            _session.StartBattle(scenario);
            _canvas.Touch = true;
            _canvas.Hud.Presenter.Synchronize(_session.Battle);
            _canvas.Hud.Presenter.Open(BattleHudPage.Items);
            _canvas.Paint();
            Assert.That(Field<float>("_touchScrollLimit"), Is.GreaterThan(0));
            Rect list = Field<Rect>("_touchPanel");
            Vector2 point = new(list.xMax - 1, list.center.y);
            _canvas.SendEvent(new Event { type = EventType.MouseDown, button = 0, mousePosition = point });
            int scrollbar = _canvas.HotControl;
            Assert.That(scrollbar, Is.Not.Zero, "The real GUI scrollbar must capture this press before testing its release.");
            Assert.That(Field<int>("_guiCapturedControl"), Is.Zero, "Scrollbar input belongs to Unity's native control.");
            _canvas.SendEvent(new Event { type = EventType.MouseDrag, button = 0, mousePosition = point + Vector2.down * 24 });
            Assert.That(_canvas.HotControl, Is.EqualTo(scrollbar));
            _canvas.SendEvent(new Event { type = EventType.MouseUp, button = 0, mousePosition = point + Vector2.down * 24 });
            Assert.That(Field<int?>("_touchCandidatePointer"), Is.Null);
            Assert.That(_canvas.HotControl, Is.Zero, "Touch panning must not swallow the native scrollbar's release.");
            Assert.That(_canvas.Hud.Presenter.CapturedPointerId, Is.Null);
            Assert.That(_canvas.Hud.Presenter.Page, Is.EqualTo(BattleHudPage.Items));
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void RightEdgeOfNativeMagicScrollbarIsInsideTheMenu()
        {
            _canvas.Hud.Presenter.Open(BattleHudPage.Magic);
            _canvas.Paint();
            // PAL3A's real list ends at native X=263, four pixels beyond its
            // panel sprite. This point must not be treated as a background tap.
            float x = BattleData.Variant == "PAL3A" ? 261 : 248;
            float y = BattleData.Variant == "PAL3A" ? 356 : 374;
            Vector2 point = _canvas.Area.position + new Vector2(x, y);
            _canvas.Hud.SendPointer(BattleHudIntentKind.PointerDown, 17, point);
            Assert.That(Field<int?>("_outsidePointer"), Is.Null);
            _canvas.Hud.SendPointer(BattleHudIntentKind.PointerUp, 17, point);
            Assert.That(_canvas.Hud.Presenter.Page, Is.EqualTo(BattleHudPage.Magic));
            Object.DestroyImmediate(Capture("scrollbar-edge"));
            _canvas.Hud.Presenter.Open(BattleHudPage.Commands);
            Assert.That(_canvas.Hud.Presenter.SetFocus("magic"), Is.True);
            _canvas.Pointer = Vector2.zero;
            _canvas.Paint();
            Texture2D image = Capture("native-focus");
            try
            {
                Vector2 scale = new(image.width / Canvas.Size.x, image.height / Canvas.Size.y);
                int gold = 0;
                for (int edge = 0; edge < 4; edge++)
                    for (int offset = 0; offset < 46; offset++)
                    {
                        Vector2 local = new(12 + (edge < 2 ? offset : edge == 2 ? 0 : 45), 378 + (edge < 2 ? edge * 45 : offset));
                        Vector2 pixel = Vector2.Scale(_canvas.Area.position + local, scale);
                        Color color = image.GetPixel(Mathf.FloorToInt(pixel.x), image.height - 1 - Mathf.FloorToInt(pixel.y));
                        if (color.r > .7f && color.g > .55f && color.b < .47f)
                            gold++;
                    }
                Assert.That(gold, Is.LessThan(48), "Native focus may change the circular sprite, but must not add a gold rectangular outline around it.");
            }
            finally { Object.DestroyImmediate(image); }
            LogAssert.NoUnexpectedReceived();
        }

        private static int DarkPixels(Texture2D image, Rect gui)
        {
            Vector2 scale = new(image.width / Canvas.Size.x, image.height / Canvas.Size.y);
            int count = 0;
            for (int y = Mathf.CeilToInt(gui.yMin * scale.y); y < gui.yMax * scale.y; y++)
                for (int x = Mathf.CeilToInt(gui.xMin * scale.x); x < gui.xMax * scale.x; x++)
                {
                    Color pixel = image.GetPixel(x, image.height - 1 - y);
                    if (pixel.a > .8f && pixel.r < .55f && pixel.g < .55f && pixel.b < .55f)
                        count++;
                }
            return count;
        }

        private Texture2D Capture(string name)
        {
            _canvas.Paint();
            RenderTexture buffer = _canvas.RenderTarget;
            Assert.That(buffer, Is.Not.Null);
            var image = new Texture2D(buffer.width, buffer.height, TextureFormat.RGBA32, false);
            RenderTexture previous = RenderTexture.active;
            try
            {
                RenderTexture.active = buffer;
                image.ReadPixels(new Rect(0, 0, buffer.width, buffer.height), 0, 0);
                image.Apply();
                string root = Environment.GetEnvironmentVariable("PAL3_BATTLE_QA_ROOT");
                if (!string.IsNullOrEmpty(root))
                {
                    string folder = Path.Combine(root, "HudPolish");
                    Directory.CreateDirectory(folder);
                    File.WriteAllBytes(Path.Combine(folder, BattleData.Variant + "-" + name + ".png"), image.EncodeToPNG());
                }
                return image;
            }
            finally { RenderTexture.active = previous; }
        }
    }
}
