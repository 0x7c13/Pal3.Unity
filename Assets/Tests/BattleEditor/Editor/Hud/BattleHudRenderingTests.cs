// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using Battle;
    using Battle.Presentation;
    using NUnit.Framework;
    using Pal3.Tests.EditorSupport;
    using ResourceBrowser;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.TestTools;

    [Category("LocalGameData")]
    [Category("OffscreenGraphics")]
    public sealed partial class BattleHudRenderingTests
    {
        [Test]
        public void MagicCategoryDisabledSpritesUseOnlyTheAuthoredElementTabs()
        {
            const string prefix = "control/MagicList/";
            foreach (string element in new[] { "water", "fire", "thunder", "wind", "earth" })
            {
#if PAL3A
                string expected = prefix + "un" + element + "0";
#elif PAL3
                string expected = prefix + element + "3";
#endif
                Assert.That(BattleHudView.DisabledButtonSprite(prefix + element), Is.EqualTo(expected));
            }
            Assert.That(BattleHudView.DisabledButtonSprite(prefix + "double"), Is.EqualTo(prefix + "double3"));
        }

        private static bool IsRecoveryItem(BattleAbilityDefinition item) =>
            item.Revives || item.Attributes.Any(effect => effect.Attribute <= 2 &&
                (effect.Mode == BattleValueMode.RecoverToMax || effect.Value > 0));

        private sealed class Canvas : IDisposable
        {
            public static readonly Vector2 Size = new(1320, 920);
            private readonly OffscreenGui _gui;

            public readonly BattleEditorSession Editor;
            public readonly BattleHudView View = new();
            public Rect Area;
            public Vector4 SafeInsets = new(13, 9, 17, 11);
            public bool Touch;
            public float? MenuScale;
            public bool Enabled = true, InputFocus = true;
            public bool DrawWorld;
#if PAL3A
            public bool DrawWheel;
#endif
            public int ForeignHotControl;
            public int Downs;
            public int Repaints;
            public bool BottomVisible, Restored;
            public bool PixelOracle;
            public Action PaintOverlay;
            public Rect Clip;
            public string SelectedActor;

            public Canvas(BattleEditorSession editor)
            {
                Editor = editor;
                _gui = new OffscreenGui(Draw);
            }

            public void Paint()
            {
                int before = Repaints;
                _gui.Paint(Size);
                Assert.That(Repaints, Is.GreaterThan(before), "The real IMGUI view must repaint.");
            }

            public void SendEvent(Event input) => _gui.SendEvent(input, Size);

            public void CaptureSequence(string suffix) => Capture("F16", suffix);

            public void Capture(string feature, string suffix)
            {
                string folder = Environment.GetEnvironmentVariable("PAL3_BATTLE_QA_ROOT");
                if (string.IsNullOrWhiteSpace(folder))
                    folder = Environment.GetEnvironmentVariable("PAL3_TEST_ARTIFACTS");
                if (string.IsNullOrWhiteSpace(folder))
                    return;

                Assert.That(_gui.RenderTarget, Is.Not.Null, "Capture the actual GPU-rendered HUD.");
                Directory.CreateDirectory(folder);
                Vector2 scale = new(_gui.RenderTarget.width / Size.x, _gui.RenderTarget.height / Size.y);
                int readX = Mathf.Clamp(Mathf.RoundToInt(Area.x * scale.x), 0, Math.Max(0, _gui.RenderTarget.width - 1));
                int readWidth = Mathf.Clamp(Mathf.RoundToInt(Area.width * scale.x), 1, _gui.RenderTarget.width - readX);
                int readHeight = Mathf.Clamp(Mathf.RoundToInt(Area.height * scale.y), 1, _gui.RenderTarget.height);
                int readY = Mathf.Clamp(_gui.RenderTarget.height - Mathf.RoundToInt(Area.yMax * scale.y), 0, _gui.RenderTarget.height - readHeight);
                RenderTexture previous = RenderTexture.active;
                var image = new Texture2D(readWidth, readHeight, TextureFormat.RGBA32, false);
                try
                {
                    RenderTexture.active = _gui.RenderTarget;
                    image.ReadPixels(new Rect(readX, readY, readWidth, readHeight), 0, 0);
                    image.Apply();
                    File.WriteAllBytes(Path.Combine(folder, $"{BattleData.Variant}-{feature}-{suffix}.png"), image.EncodeToPNG());
                }
                finally
                {
                    RenderTexture.active = previous;
                    UnityEngine.Object.DestroyImmediate(image);
                }
            }

            public Color32[] ReadPixels(Rect viewportRect)
            {
                if (_gui.RenderTarget == null)
                {
                    return Array.Empty<Color32>();
                }

                Vector2 scale = new(_gui.RenderTarget.width / Size.x, _gui.RenderTarget.height / Size.y);
                int readX = Mathf.Clamp(Mathf.RoundToInt(viewportRect.x * scale.x), 0, Math.Max(0, _gui.RenderTarget.width - 1));
                int readWidth = Mathf.Clamp(Mathf.RoundToInt(viewportRect.width * scale.x), 1, _gui.RenderTarget.width - readX);
                int readHeight = Mathf.Clamp(Mathf.RoundToInt(viewportRect.height * scale.y), 1, _gui.RenderTarget.height);
                int readY = Mathf.Clamp(_gui.RenderTarget.height - Mathf.RoundToInt(viewportRect.yMax * scale.y), 0, _gui.RenderTarget.height - readHeight);
                RenderTexture previous = RenderTexture.active;
                var image = new Texture2D(readWidth, readHeight, TextureFormat.RGBA32, false);
                try
                {
                    RenderTexture.active = _gui.RenderTarget;
                    image.ReadPixels(new Rect(readX, readY, readWidth, readHeight), 0, 0);
                    image.Apply();
                    return image.GetPixels32();
                }
                finally
                {
                    RenderTexture.active = previous;
                    UnityEngine.Object.DestroyImmediate(image);
                }
            }

            public void Dispose() => _gui.Dispose();

            private void Draw()
            {
                if (Editor?.Battle == null)
                    return;
                if (Event.current.type == EventType.MouseDown)
                    Downs++;
                Editor.Preview.View.SetViewportContext(Area);
                View.SetInputFocus(InputFocus);
                var viewport = new BattleHudViewport(Area, SafeInsets);
                if (DrawWorld && Event.current.type == EventType.Repaint && Area.width >= 16f && Area.height >= 16f)
                {
                    View.BindBattle(Editor.Battle, Editor.Data, Editor.Preview, () => { }, actor => SelectedActor = actor);
                    View.PreparePointers(Editor.Battle, Editor.Data, Editor.Preview);
                    Editor.Preview.View.Draw(Area, allowCameraInput: false);
                }
                else if (PixelOracle)
                    EditorGUI.DrawRect(Area, new Color(0, .65f, .2f));
#if PAL3A
                if (DrawWheel)
                    Editor.Preview.DrawBattleOverlay(Editor.Battle, Area, SafeInsets);
#endif
                Matrix4x4 matrix = GUI.matrix;
                Color color = GUI.color;
                int savedHotControl = GUIUtility.hotControl;
                if (ForeignHotControl != 0)
                    GUIUtility.hotControl = ForeignHotControl;
                try
                {
                    using (new EditorGUI.DisabledScope(!Enabled))
                        View.Draw(Editor.Battle, Editor.Data, Editor.Preview, Area, () => { }, actor => SelectedActor = actor, SafeInsets, interaction: MenuScale.HasValue
                            ? new BattleHudInteractionProfile(Touch, MenuScale.Value)
                            : new BattleHudInteractionProfile(Touch));
                }
                finally
                {
                    if (ForeignHotControl != 0)
                        GUIUtility.hotControl = savedHotControl;
                }
                Restored = GUI.matrix == matrix && GUI.color == color;
                using (new BattleHudCanvas(viewport))
                {
                    Type clip = typeof(GUI).Assembly.GetType("UnityEngine.GUIClip");
                    Clip = (Rect)clip.GetProperty("visibleRect", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).GetValue(null);
                    BottomVisible = Clip.Contains(new Vector2(viewport.CanvasSize.x - 5, viewport.CanvasSize.y - 5));
                }
                if (Event.current.type == EventType.Repaint)
                {
                    PaintOverlay?.Invoke();
                    Repaints++;
                }
            }
        }

        private static string DataRoot()
        {
            string configured = Environment.GetEnvironmentVariable(BattleData.Variant + "_TEST_DATA_ROOT");
            string root = configured ?? Path.GetFullPath(Path.Combine(Application.dataPath, "../../Game Data", BattleData.Variant));
            if (!Directory.Exists(root) && configured == null)
                Assert.Ignore("Original local data unavailable.");
            return root;
        }

        private static void AssertPreparedPointers(
            BattleHudView view,
            BattleSession battle,
            BattlePreview preview,
            params string[] expectedActorIds)
        {
            Assert.That(view.TryGetPreparedPointerSeconds(battle, preview, out _), Is.True,
                "World-rendered HUD capture must prepare pointers before the world draw so pointer and HP share the same clock.");
            Assert.That(preview.View.Root, Is.Not.Null);

            var expected = new HashSet<string>(expectedActorIds, StringComparer.Ordinal);
            foreach (string actorId in expected)
            {
                Assert.That(view.TryGetPreparedPointerWorldPosition(actorId, out _), Is.True,
                    $"Expected prepared 3D pointer world position for {actorId}.");
                Transform pointer = preview.View.Root.transform.Find("Battle selection pointer " + actorId);
                Assert.That(pointer, Is.Not.Null, $"Expected 3D pointer object for {actorId}.");
                Renderer[] renderers = pointer.GetComponentsInChildren<Renderer>(true);
                Assert.That(renderers.Length, Is.GreaterThan(0), $"Expected 3D pointer renderers for {actorId}.");
                Assert.That(renderers.Any(renderer => renderer.enabled), Is.True,
                    $"Expected at least one enabled 3D pointer renderer for {actorId}.");
            }

            const string prefix = "Battle selection pointer ";
            foreach (Transform child in preview.View.Root.transform)
            {
                if (!child.name.StartsWith(prefix, StringComparison.Ordinal))
                {
                    continue;
                }

                string actorId = child.name[prefix.Length..];
                if (expected.Contains(actorId))
                {
                    continue;
                }

                Renderer[] renderers = child.GetComponentsInChildren<Renderer>(true);
                Assert.That(renderers.All(renderer => !renderer.enabled), Is.True,
                    $"Unexpected enabled 3D pointer renderer for non-selected actor {actorId}.");
            }
        }

        [Test]
        public void ActualHudRestoresGuiStateAndKeepsBottomControlsInsideTheScaledClip()
        {
            using var editor = new BattleEditorSession();
            editor.Load(DataRoot(), 936);
            var scenario = new BattleScenario { Variant = BattleData.Variant, Scene = editor.Data.Scenes.First(), DataFingerprint = editor.Data.Fingerprint, Encounter = BattleEncounter.AllyAmbush };
            scenario.Participants.Add(editor.Data.CreateParticipant(101, BattleSide.Ally, BattleSlot.Water));
            foreach (BattleState state in new[] { BattleState.AttackIncrease, BattleState.DefenseIncrease, BattleState.SpeedIncrease, BattleState.LuckIncrease })
                scenario.Participants[0].Statuses.Add(new BattleStatus { Id = (int)state, Rounds = 9 });
            int enemy = editor.Data.Database.CombatActorInfos.Keys.First(id => BattleAnimationCatalog.IsBasicEnemy(editor.Data, id));
            scenario.Participants.Add(editor.Data.CreateParticipant(enemy, BattleSide.Enemy, BattleSlot.Water));
            editor.StartBattle(scenario);
            editor.Preview.Audio.Muted = editor.Preview.Effects.Muted = true;
            using var canvas = new Canvas(editor);
            foreach (bool touch in new[] { false, true })
                foreach (Vector2 size in new[] { new Vector2(600, 450), new Vector2(880, 660) })
                {
                    canvas.Touch = touch;
                    canvas.Area = new Rect(new Vector2(40, 70), size);
                    canvas.Paint();
                    Assert.That(canvas.Restored, Is.True, "HUD rendering must restore the caller's matrix and color.");
                    Assert.That(canvas.BottomVisible, Is.True, "The shared production canvas cut its bottom/right controls: " + canvas.Clip);
                }
            LogAssert.NoUnexpectedReceived();
        }

#if PAL3A
        [Test]
        public void SpiritCaptureOpensTheWheelWithoutShowingCommandControls()
        {
            using var editor = new BattleEditorSession();
            BattleHudSpiritReplayTests.StartCapture(editor, expand: true);
            using var canvas = new Canvas(editor)
            {
                Area = new Rect(30, 60, 1260, 582),
                Touch = true,
                PixelOracle = true
            };
            var viewport = new BattleHudViewport(canvas.Area, canvas.SafeInsets);
            var wheel = new Rect(viewport.NativeToViewport(new Vector2(710, 20)), new Vector2(90, 100) * viewport.Scale);
            canvas.PaintOverlay = () =>
            {
                bool controls = BattleHudView.ElementWheelVisible(editor.Battle, canvas.View.Presenter);
                Assert.That(controls, Is.False);
                editor.Preview.DrawBattleOverlay(editor.Battle, canvas.Area, canvas.SafeInsets, controls);
            };
            canvas.Paint();
            Color32[] previous = canvas.ReadPixels(wheel);
            Assert.That(previous, Is.Not.Empty);
            for (int stage = 1; stage <= 3; stage++)
            {
                for (int tick = 0; tick < 4; tick++)
                    editor.StepBattle();
                canvas.Paint();
                Color32[] opened = canvas.ReadPixels(wheel);
                Assert.That(opened.SequenceEqual(previous), Is.False, $"Missing spirit wheel stage {stage}.");
                previous = opened;
            }
        }

        [TestCase(0)]
        [TestCase(9)]
        public void SpiritWheelPiecesAndTransformRenderTogetherOnAWideTouchScreen(int charge)
        {
            using var editor = new BattleEditorSession();
            editor.Load(DataRoot(), 936);
            var scenario = new BattleScenario
            {
                Variant = BattleData.Variant,
                Scene = editor.Data.Scenes.First(),
                DataFingerprint = editor.Data.Fingerprint,
                Encounter = BattleEncounter.AllyAmbush
            };
            scenario.Participants.Add(editor.Data.CreateParticipant(101, BattleSide.Ally, BattleSlot.Water));
            scenario.Participants.Add(editor.Data.CreateParticipant(7311, BattleSide.Enemy, BattleSlot.Water));
            scenario.Pal3A.SpiritWheel.Charges = Enumerable.Repeat(charge, 5).ToArray();
            editor.StartBattle(scenario);
            editor.Preview.Audio.Muted = editor.Preview.Effects.Muted = true;
            using var canvas = new Canvas(editor)
            {
                Area = new Rect(30, 60, 1260, 582),
                Touch = true,
                DrawWheel = true,
                DrawWorld = true
            };
            canvas.Paint();
            Assert.That(BattleHudView.ElementWheelVisible(editor.Battle, canvas.View.Presenter), Is.True);
            canvas.Capture("F113", "wheel-" + charge);
        }
#endif

        [Test]
        public void WideViewCentersTheCommandWheelAndItsPointerTargets()
        {
            using var editor = new BattleEditorSession();
            editor.Load(DataRoot(), 936);
            var scenario = new BattleScenario
            {
                Variant = BattleData.Variant,
                Scene = editor.Data.Scenes.First(),
                DataFingerprint = editor.Data.Fingerprint,
                Encounter = BattleEncounter.AllyAmbush
            };
            scenario.Participants.Add(editor.Data.CreateParticipant(101, BattleSide.Ally, BattleSlot.Water));
            int enemy = editor.Data.Database.CombatActorInfos.Keys.First(id => BattleAnimationCatalog.IsBasicEnemy(editor.Data, id));
            scenario.Participants.Add(editor.Data.CreateParticipant(enemy, BattleSide.Enemy, BattleSlot.Water));
            editor.StartBattle(scenario);
            editor.Preview.Audio.Muted = editor.Preview.Effects.Muted = true;

            using var canvas = new Canvas(editor) { Area = new Rect(30, 60, 1260, 450) };
            var viewport = new BattleHudViewport(canvas.Area, new Vector4(13, 9, 17, 11));
            float left = viewport.SafeRect.center.x - viewport.SafeRect.height * (8f / 9f);
            var controlsField = typeof(BattleHudView).GetField("_hitControls", BindingFlags.Instance | BindingFlags.NonPublic);
            var profiles = new (bool touch, float? menuScale, float scale)[]
            {
                (false, null, 1f),
                (true, null, 1.2f),
                (true, 1.3f, 1.3f)
            };
            foreach (var (touch, menuScale, scale) in profiles)
            {
                canvas.Touch = touch;
                canvas.MenuScale = menuScale;
                canvas.Paint();
                var controls = (System.Collections.Generic.List<(string Id, Rect Rect)>)controlsField.GetValue(canvas.View);
                Rect attack = controls.Single(control => control.Id == "attack").Rect;
                Assert.That(attack.width, Is.EqualTo(46 * scale).Within(.001));
                Assert.That(attack.height, Is.EqualTo(46 * scale).Within(.001));
                Vector2 point = viewport.ToViewport(attack.center);
                Assert.That(point.x, Is.EqualTo(left + 86 * scale * viewport.Scale).Within(.001));
                Assert.That(point.y, Is.EqualTo(viewport.SafeRect.yMax - (118 + 78 * scale) * viewport.Scale).Within(.001));
                Assert.That(canvas.View.SendMouseHover(point, simulateTouch: touch), Is.True);
                Assert.That(canvas.View.Presenter.FocusedId, Is.EqualTo("attack"));
            }
        }

        [TestCase(Battle.Presentation.BattleHudPage.Items)]
        [TestCase(Battle.Presentation.BattleHudPage.Magic)]
        public void CategoryFocusDoesNotLightAnotherTab(Battle.Presentation.BattleHudPage page)
        {
            using var editor = new BattleEditorSession();
            editor.Load(DataRoot(), 936);
            var scenario = new BattleScenario { Variant = BattleData.Variant, Scene = editor.Data.Scenes.First(), DataFingerprint = editor.Data.Fingerprint, Encounter = BattleEncounter.AllyAmbush };
            scenario.Participants.Add(editor.Data.CreateTestParticipant(101, BattleSide.Ally, BattleSlot.Water));
            int enemy = editor.Data.Database.CombatActorInfos.Keys.First(id => BattleAnimationCatalog.IsBasicEnemy(editor.Data, id));
            scenario.Participants.Add(editor.Data.CreateParticipant(enemy, BattleSide.Enemy, BattleSlot.Water));
            editor.StartBattle(scenario);
            editor.Preview.Audio.Muted = editor.Preview.Effects.Muted = true;
            using var canvas = new Canvas(editor) { Area = new Rect(40, 70, 800, 600), Touch = true };
            var viewport = new BattleHudViewport(canvas.Area, canvas.SafeInsets);
            var presenter = canvas.View.Presenter;
            presenter.Synchronize(editor.Battle);
            presenter.Open(page);
            canvas.Paint();
            var controls = (System.Collections.Generic.List<(string Id, Rect Rect)>)typeof(BattleHudView)
                .GetField("_hitControls", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(canvas.View);
            Vector2 Center(int index) => viewport.ToViewport(controls.Single(c => c.Id == "category:" + index).Rect.center);
            foreach (int index in new[] { 1, 2, 0 })
            {
                Vector2 point = Center(index);
                Assert.That(canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerDown, 55, point), Is.True);
                Assert.That(canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerUp, 55, point), Is.True);
                canvas.Paint();
                Assert.That(presenter.Category, Is.EqualTo(index));
                int other = (index + 1) % 3;
                Assert.That(presenter.SetFocus("category:" + index), Is.True);
                canvas.Paint();
                Rect sample = new(Center(other) - Vector2.one * 10, Vector2.one * 20);
                Color32[] normal = canvas.ReadPixels(sample);
                Assert.That(normal, Is.Not.Empty);
                Assert.That(presenter.SetFocus("category:" + other), Is.True);
                canvas.Paint();
                Assert.That(canvas.ReadPixels(sample), Is.EqualTo(normal), "Focus alone must not draw a second selected tab.");
            }
            canvas.Capture("Category", page.ToString());
        }

        [TestCase(0, 0f)]
        [TestCase(50, 60.5f)]
        [TestCase(100, 121f)]
        [TestCase(999, 121f)]
        public void ProtectionLoveUsesTheOriginalTrackAndCapsOnlyItsDisplay(int love, float expectedWidth)
        {
            Rect fill = BattleHudCanvas.ProtectionLoveFill(new Rect(27, 94, 184, 38), love);
            Assert.That(fill, Is.EqualTo(new Rect(77, 118, expectedWidth, 7)));
        }

        private static (BattleParticipant First, BattleParticipant Second) StartProtectionBattle(BattleEditorSession editor, bool secondFallen)
        {
            editor.Load(DataRoot(), 936);
            var scenario = new BattleScenario { Variant = BattleData.Variant, Scene = editor.Data.Scenes.First(), DataFingerprint = editor.Data.Fingerprint, Encounter = BattleEncounter.AllyAmbush };
            bool pal3A = BattleData.Variant == "PAL3A";
            BattleParticipant first = editor.Data.CreateParticipant(pal3A ? 102 : 104, BattleSide.Ally, BattleSlot.Fire);
            BattleParticipant second = editor.Data.CreateParticipant(pal3A ? 103 : 106, BattleSide.Ally, BattleSlot.Wind);
            first.Love = 50;
            second.Love = 123;
            if (secondFallen)
                second.Vitals[0] = 0;
            scenario.Participants.Add(editor.Data.CreateParticipant(101, BattleSide.Ally, BattleSlot.Center));
            scenario.Participants.Add(first);
            scenario.Participants.Add(second);
            int enemy = editor.Data.Database.CombatActorInfos.Keys.First(id => BattleAnimationCatalog.IsBasicEnemy(editor.Data, id));
            scenario.Participants.Add(editor.Data.CreateParticipant(enemy, BattleSide.Enemy, BattleSlot.Water));
            editor.StartBattle(scenario);
            editor.Preview.Audio.Muted = editor.Preview.Effects.Muted = true;
            return (first, second);
        }

        private static void DefeatCompanion(BattleSession battle, string id)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var byId = (IDictionary)typeof(BattleSession).GetField("_byId", flags).GetValue(battle);
            typeof(BattleSession).GetMethod("ChangeHp", flags).Invoke(battle,
                new object[] { byId[id], -99999, null, 0L, "hit", true, false, false });
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ProtectionWorldSelectionSurvivesFirstPanelPaint(bool touch)
        {
            using var editor = new BattleEditorSession();
            var (first, _) = StartProtectionBattle(editor, secondFallen: false);
            using var canvas = new Canvas(editor) { Area = new Rect(40, 70, 800, 600), SafeInsets = default, Touch = touch };
            var center = BattleAnimationCatalog.UnityPosition(editor.Battle.Actors.Single(actor => actor.Id == first.InstanceId).Position);
            editor.Preview.View.SetCamera(center + new Vector3(0, 12, -4), center + Vector3.up, 50);
            canvas.Paint();
            var hud = canvas.View;
            Assert.That(hud.SendIntent(new BattleHudIntent(BattleHudIntentKind.Confirm, "protection")), Is.True);
            Assert.That(editor.Preview.TryActorSelectionPoint(first.InstanceId, canvas.Area, out var point), Is.True);

            void Tap(int pointer)
            {
                hud.SendPointer(BattleHudIntentKind.PointerDown, pointer, point, touch);
                hud.SendPointer(BattleHudIntentKind.PointerUp, pointer, point, touch);
            }

            if (touch)
                Tap(1);
            else
                hud.SendMouseHover(point);
            Assert.That(hud.VisiblePointerActors(editor.Battle), Does.Contain(first.InstanceId));
            canvas.Paint();
            Assert.That(hud.VisiblePointerActors(editor.Battle), Does.Contain(first.InstanceId));
            Assert.That(hud.Presenter.ProtectionSelection, Is.Null);
            Tap(touch ? 2 : 0);
            Assert.That(hud.Presenter.ProtectionSelection, Is.EqualTo(first.InstanceId));
        }

        [Test]
        public void ProtectionHoverEndsOverTheAutomaticBattleButtonWithoutChangingTheDraft()
        {
            using var editor = new BattleEditorSession();
            var (first, _) = StartProtectionBattle(editor, secondFallen: false);
            using var canvas = new Canvas(editor) { Area = new Rect(40, 70, 800, 600), SafeInsets = default };
            var center = BattleAnimationCatalog.UnityPosition(editor.Battle.Actors.Single(actor => actor.Id == first.InstanceId).Position);
            editor.Preview.View.SetCamera(center + new Vector3(0, 12, -4), center + Vector3.up, 50);
            canvas.Paint();
            var hud = canvas.View;
            Assert.That(hud.SendIntent(new BattleHudIntent(BattleHudIntentKind.Confirm, "protection")), Is.True);
            canvas.Paint();
            var viewport = new BattleHudViewport(canvas.Area, default);
            Assert.That(editor.Preview.TryActorSelectionPoint(first.InstanceId, canvas.Area, out var point), Is.True);
            hud.PreparePointers(editor.Battle, editor.Data, editor.Preview, mouse: (point, true, viewport));
            Assert.That(hud.VisiblePointerActors(editor.Battle), Does.Contain(first.InstanceId));

            // The overlay reports the toggle as a viewport exit, without a navigation takeover.
            hud.PreparePointers(editor.Battle, editor.Data, editor.Preview, mouse: (canvas.Area.max, false, viewport));
            Assert.That(hud.VisiblePointerActors(editor.Battle), Is.Empty);
            Assert.That(hud.Presenter.ProtectionSelection, Is.Null);
            Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Protection));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ProtectionConfirmWaitsWhenThePaintedFocusFalls(bool navigate)
        {
            using var editor = new BattleEditorSession();
            var (first, second) = StartProtectionBattle(editor, secondFallen: false);
            using var canvas = new Canvas(editor) { Area = new Rect(40, 70, 800, 600) };
            canvas.Paint();
            BattleHudView hud = canvas.View;
            hud.TakeNavigationInput(editor.Battle);
            Assert.That(hud.SendIntent(new BattleHudIntent(BattleHudIntentKind.Confirm, "protection")), Is.True);
            var down = new BattleHudIntent(BattleHudIntentKind.Navigate, direction: BattleHudDirection.Down);
            if (navigate)
                Assert.That(hud.SendIntent(down), Is.True);
            canvas.Paint();
            string focused = (navigate ? second : first).InstanceId;
            string survivor = (navigate ? first : second).InstanceId;
            Assert.That(hud.Presenter.FocusedId, Is.EqualTo("protect:" + focused));

            DefeatCompanion(editor.Battle, focused);
            hud.TakeNavigationInput(editor.Battle);
            var confirm = new BattleHudIntent(BattleHudIntentKind.Confirm);
            Assert.That(hud.SendIntent(confirm), Is.True);
            Assert.That(hud.Presenter.ProtectionSelection, Is.Null);
            Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Protection));
            if (navigate)
            {
                // A new direction supersedes the stale focus even before a repaint.
                Assert.That(hud.SendIntent(down), Is.True);
                Assert.That(hud.SendIntent(down), Is.True);
            }
            else
                canvas.Paint();
            Assert.That(hud.SendIntent(confirm), Is.True);
            Assert.That(hud.Presenter.ProtectionSelection, Is.EqualTo(survivor));
        }

        [TestCase(false, false, false)]
        [TestCase(false, true, false)]
        [TestCase(false, true, true)]
        [TestCase(true, false, false)]
        [TestCase(true, true, false)]
        public void ProtectionPanelUsesNativePortraitsAndConfirmsOnlyTheDraft(bool touch, bool expireBeforeTap, bool confirmByKey)
        {
            using var editor = new BattleEditorSession();
            var (companion, fallen) = StartProtectionBattle(editor, secondFallen: true);
            bool pal3A = BattleData.Variant == "PAL3A";
            using var canvas = new Canvas(editor) { Area = new Rect(40, 70, 800, 600), SafeInsets = default, Touch = touch, PixelOracle = true };
            canvas.Paint();
            BattleHudView hud = canvas.View;
            Assert.That(hud.SendIntent(new BattleHudIntent(BattleHudIntentKind.Confirm, "protection")), Is.True);
            canvas.Paint();
            int inputs = editor.Battle.RecordedInputCount;
            float scale = touch ? 1.2f : 1;
            Vector2 origin = canvas.Area.position + new Vector2(10 * scale, 482 - 211 * scale);
            Vector2 face = origin + new Vector2(53, pal3A ? 110 : 73) * scale;
            Vector2 disabled = origin + new Vector2(53, pal3A ? 148 : 110) * scale;
            Vector2 ok = origin + new Vector2(114, 183) * scale;

            void Tap(Vector2 point)
            {
                int pointer = touch ? 1 : 0;
                Assert.That(hud.SendPointer(BattleHudIntentKind.PointerDown, pointer, point), Is.True);
                Assert.That(hud.SendPointer(BattleHudIntentKind.PointerUp, pointer, point), Is.True);
            }

            // The native track turns bright red near the right end of a
            // full bar. Only the second companion has reached that point.
            int RedNearEnd(Vector2 center)
            {
                Vector2 sample = center + new Vector2(125, 10) * scale;
                return canvas.ReadPixels(new Rect(sample, new Vector2(4, 3) * scale)).Max(pixel => (int)pixel.r);
            }

            Assert.That(RedNearEnd(disabled), Is.GreaterThan(RedNearEnd(face) + 60));
            Tap(disabled);
            Tap(origin + new Vector2(140, 110) * scale);
            Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Protection));
            Assert.That(hud.Presenter.ProtectionSelection, Is.Null);
            Rect portrait = new(face - Vector2.one * 16 * scale, Vector2.one * 32 * scale);
            Color32[] unselected = canvas.ReadPixels(portrait);
            Assert.That(unselected, Is.Not.Empty);
            Tap(face);
            Assert.That(hud.Presenter.ProtectionSelection, Is.EqualTo(companion.InstanceId));
            canvas.Paint();
            Assert.That(canvas.ReadPixels(portrait), Is.Not.EqualTo(unselected));
            if (expireBeforeTap)
            {
                // Both pointer edges can arrive after the target falls,
                // before the panel has painted the restored selection.
                DefeatCompanion(editor.Battle, companion.InstanceId);
                if (confirmByKey)
                    Assert.That(hud.SendIntent(new BattleHudIntent(BattleHudIntentKind.Confirm, "end")), Is.True);
                else
                    Tap(ok);
                // The editor drawer outside the battle viewport still owns its mouse press.
                var outside = new Vector2(canvas.Area.xMax + 10, ok.y);
                Assert.That(hud.SendPointer(BattleHudIntentKind.PointerDown, 0, outside, isTouch: false), Is.False);
                hud.TakeNavigationInput(editor.Battle);
                Assert.That(hud.SendIntent(new BattleHudIntent(BattleHudIntentKind.Confirm)), Is.True);
                Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Protection));
                Assert.That(hud.Presenter.ProtectionSelection, Is.Null);
                canvas.Paint();
                Tap(ok);
                Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Commands));
                Assert.That(editor.Battle.RecordedInputCount, Is.EqualTo(inputs));
                return;
            }
            canvas.Capture("Protection", touch ? "touch" : "mouse");
            Assert.That(editor.Battle.ProtectionTarget, Is.Null);
            Assert.That(editor.Battle.RecordedInputCount, Is.EqualTo(inputs));
            Tap(ok);
            Assert.That(editor.Battle.ProtectionTarget, Is.EqualTo(companion.InstanceId));
            Assert.That(editor.Battle.RecordedInputCount, Is.EqualTo(inputs + 1));
            Assert.That(editor.Battle.Actors.Single(actor => actor.Id == fallen.InstanceId).Love, Is.EqualTo(123));
        }

        [Test]
        public void AbilityMenusUseOutsideTapsWithoutAnInvisibleBackControl()
        {
            using var editor = new BattleEditorSession();
            editor.Load(DataRoot(), 936);
            var scenario = new BattleScenario { Variant = BattleData.Variant, Scene = editor.Data.Scenes.First(), DataFingerprint = editor.Data.Fingerprint, Encounter = BattleEncounter.AllyAmbush };
            scenario.Participants.Add(editor.Data.CreateTestParticipant(101, BattleSide.Ally, BattleSlot.Water));
            int enemy = editor.Data.Database.CombatActorInfos.Keys.First(id => BattleAnimationCatalog.IsBasicEnemy(editor.Data, id));
            scenario.Participants.Add(editor.Data.CreateParticipant(enemy, BattleSide.Enemy, BattleSlot.Water));
            editor.StartBattle(scenario);
            editor.Preview.Audio.Muted = editor.Preview.Effects.Muted = true;
            using var canvas = new Canvas(editor);
            canvas.View.Presenter.Synchronize(editor.Battle);
            foreach (bool touch in new[] { false, true })
                foreach (Rect area in new[] { new Rect(40, 70, 800, 600), new Rect(21, 110, 1050, 450), new Rect(40, 70, 700, 700) })
                    foreach (Battle.Presentation.BattleHudPage page in new[] { Battle.Presentation.BattleHudPage.Skills, Battle.Presentation.BattleHudPage.Magic, Battle.Presentation.BattleHudPage.Items })
                    {
                        canvas.Touch = touch;
                        canvas.Area = area;
                        canvas.View.Presenter.Open(page);
                        canvas.Paint();
                        var viewport = new BattleHudViewport(area, canvas.SafeInsets);
                        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                        var menu = (Rect)typeof(BattleHudView).GetMethod("AbilityMenuViewport", flags).Invoke(canvas.View, null);
                        var list = (Rect)typeof(BattleHudView).GetField("_touchPanel", flags).GetValue(canvas.View);
                        float listWidth = BattleHudText.ListBounds(page, BattleData.Variant == "PAL3A").width;
                        Assert.That(list.width, Is.EqualTo(listWidth * viewport.Scale * (touch ? 1.5f : 1f)).Within(.001f));
                        Assert.That(viewport.SafeRect.Contains(menu.min) && viewport.SafeRect.Contains(menu.max), Is.True);
                        Assert.That(menu.Contains(list.center), Is.True);
                        var controls = (System.Collections.Generic.List<(string Id, Rect Rect)>)typeof(BattleHudView).GetField("_hitControls", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(canvas.View);
                        Assert.That(controls.Any(control => control.Id == "back"), Is.False);
                        Assert.That(canvas.View.Presenter.FocusItems().Any(control => control.Id == "back"), Is.False);
                        Vector2 outside = viewport.ToViewport(new Vector2(viewport.CanvasSize.x - 20, 150));
                        int inputs = editor.Battle.Inputs.Count;
                        Assert.That(canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerDown, 71, outside), Is.True);
                        Assert.That(canvas.View.Presenter.Page, Is.EqualTo(page), "A tap confirms on release.");
                        Assert.That(canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerDown, 72, outside), Is.True);
                        Assert.That(canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerUp, 72, outside), Is.True);
                        Assert.That(canvas.View.Presenter.Page, Is.EqualTo(page), "A second finger cannot cancel the captured tap.");
                        Assert.That(canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerUp, 71, outside), Is.True);
                        Assert.That(canvas.View.Presenter.Page, Is.EqualTo(Battle.Presentation.BattleHudPage.Commands));
                        Assert.That(editor.Battle.Inputs.Count, Is.EqualTo(inputs), "Closing a menu must not issue a parent-page battle command.");
                        canvas.View.Presenter.Open(page);
                        canvas.Paint();
                        canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerDown, 73, outside);
                        canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerMove, 73, outside + new Vector2(30, 0));
                        canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerUp, 73, outside + new Vector2(30, 0));
                        Assert.That(canvas.View.Presenter.Page, Is.EqualTo(page), "An outside drag is not a tap.");
                        canvas.View.SendIntent(new Battle.Presentation.BattleHudIntent(Battle.Presentation.BattleHudIntentKind.Back));
                        Assert.That(canvas.View.Presenter.Page, Is.EqualTo(Battle.Presentation.BattleHudPage.Commands));
                    }
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void ClippedItemRowsCannotReceivePointerInputUntilScrolledIntoView()
        {
            using var editor = new BattleEditorSession();
            editor.Load(DataRoot(), 936);
            bool pal3A = BattleData.Variant == "PAL3A";
            Rect list = BattleHudText.ListBounds(Battle.Presentation.BattleHudPage.Items, pal3A);
            int hiddenIndex = Mathf.CeilToInt(list.height / 19);
            var scenario = new BattleScenario { Variant = BattleData.Variant, Scene = editor.Data.Scenes.First(), DataFingerprint = editor.Data.Fingerprint, Encounter = BattleEncounter.AllyAmbush };
            scenario.Participants.Add(editor.Data.CreateParticipant(101, BattleSide.Ally, BattleSlot.Water));
            int enemy = editor.Data.Database.CombatActorInfos.Keys.First(id => BattleAnimationCatalog.IsBasicEnemy(editor.Data, id));
            scenario.Participants.Add(editor.Data.CreateParticipant(enemy, BattleSide.Enemy, BattleSlot.Water));
            scenario.Items = editor.Data.Database.GameItemInfos.Values.Where(item => item.Type == Core.Contract.Enums.ItemType.Healing)
                .Select(BattleDefinitionCompiler.Item)
                .Where(IsRecoveryItem)
                .OrderBy(item => item.Id).Take(hiddenIndex + 1).Reverse()
                .Select(item => new BattleItem { Id = item.Id }).ToList();
            Assert.That(scenario.Items.Count, Is.EqualTo(hiddenIndex + 1));
            int hiddenId = scenario.Items[0].Id;
            editor.StartBattle(scenario);
            editor.Preview.Audio.Muted = editor.Preview.Effects.Muted = true;
            using var canvas = new Canvas(editor);
            canvas.Area = new Rect(40, 70, 800, 600);
            canvas.View.Presenter.Synchronize(editor.Battle);
            canvas.View.Presenter.Open(Battle.Presentation.BattleHudPage.Items);
            Assert.That(canvas.View.Presenter.Abilities().Select(row => row.Definition.Id), Is.EqualTo(scenario.Items.Select(item => item.Id).Reverse()));
            Assert.That(canvas.View.Presenter.Abilities()[hiddenIndex].Denied, Is.Null);
            Assert.That(canvas.View.Presenter.SetFocus("category:0"), Is.True);
            canvas.Paint();
            var viewport = new BattleHudViewport(canvas.Area, new Vector4(13, 9, 17, 11));
            Vector2 panel = new(10, pal3A ? 258 : 278);
            Vector2 hiddenRow = panel + list.position + new Vector2(30, hiddenIndex * 19 + 9);
            Vector2 canvasPoint = hiddenRow + new Vector2(0, viewport.CanvasSize.y - 600);
            Vector2 point = viewport.ToViewport(canvasPoint);
            canvas.SendEvent(new Event { type = EventType.MouseDown, button = 0, mousePosition = point });
            canvas.SendEvent(new Event { type = EventType.MouseUp, button = 0, mousePosition = point });
            Assert.That(canvas.View.Presenter.Page, Is.EqualTo(Battle.Presentation.BattleHudPage.Items), "The clipped row below the list must not activate through a drawing fallback.");
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(BattleHudView).GetField("_listScroll", flags).SetValue(canvas.View, new Vector2(0, hiddenIndex * 19));
            canvas.Paint();
            var controls = (System.Collections.Generic.List<(string Id, Rect Rect)>)typeof(BattleHudView).GetField("_hitControls", flags).GetValue(canvas.View);
            Rect visible = controls.Single(control => control.Id == "ability:" + hiddenId).Rect;
            point = viewport.ToViewport(visible.center);
            canvas.SendEvent(new Event { type = EventType.MouseDown, button = 0, mousePosition = point });
            Assert.That(canvas.View.Presenter.Page, Is.EqualTo(Battle.Presentation.BattleHudPage.Items), "Pointer-down only captures; release confirms the same native control.");
            canvas.SendEvent(new Event { type = EventType.MouseUp, button = 0, mousePosition = point });
            Assert.That(canvas.View.Presenter.Page, Is.EqualTo(Battle.Presentation.BattleHudPage.Targets));
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void UnfocusedTargetPointerCannotBypassTheViewInputGate() => CheckTargetInputGate(false, true);

        [Test]
        public void DisabledTargetPointerCannotBypassTheViewInputGate() => CheckTargetInputGate(true, false);

        private static void CheckTargetInputGate(bool focus, bool enabled)
        {
            using var editor = new BattleEditorSession();
            editor.Load(DataRoot(), 936);
            var scenario = new BattleScenario { Variant = BattleData.Variant, Scene = editor.Data.Scenes.First(), DataFingerprint = editor.Data.Fingerprint, Encounter = BattleEncounter.AllyAmbush };
            scenario.Participants.Add(editor.Data.CreateParticipant(101, BattleSide.Ally, BattleSlot.Water));
            int enemyId = editor.Data.Database.CombatActorInfos.Keys.First(id => BattleAnimationCatalog.IsBasicEnemy(editor.Data, id));
            scenario.Participants.Add(editor.Data.CreateParticipant(enemyId, BattleSide.Enemy, BattleSlot.Water));
            editor.StartBattle(scenario);
            editor.Preview.Audio.Muted = editor.Preview.Effects.Muted = true;
            using var canvas = new Canvas(editor);
            canvas.InputFocus = focus;
            canvas.Enabled = enabled;
            canvas.Area = new Rect(40, 70, 800, 600);
            canvas.View.Presenter.Synchronize(editor.Battle);
            Assert.That(canvas.View.Presenter.ChooseAction(BattleAction.Attack), Is.True);
            canvas.Paint();
            BattleActorSnapshot enemy = editor.Battle.Actors.First(actor => actor.Side == BattleSide.Enemy);
            Assert.That(editor.Preview.View.Project(BattleAnimationCatalog.UnityPosition(enemy.Position) + Vector3.up, canvas.Area, out Vector2 point), Is.True);
            int before = editor.Battle.Inputs.Count;
            canvas.SendEvent(new Event { type = EventType.MouseDown, button = 0, mousePosition = point });
            Assert.That(canvas.Downs, Is.GreaterThan(0));
            Assert.That(editor.Battle.Inputs.Count, Is.EqualTo(before), "An unfocused/disabled view must block target input.");
            canvas.Enabled = canvas.InputFocus = true;
            canvas.SendEvent(new Event { type = EventType.MouseDown, button = 0, mousePosition = point });
            canvas.SendEvent(new Event { type = EventType.MouseUp, button = 0, mousePosition = point });
            Assert.That(editor.Battle.Inputs.Count, Is.EqualTo(before + 1), "The exact same point must submit when enabled, validating the negative test.");
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void RealAttackPortraitAndProgressBottomPixelsSurviveTheProductionSpriteCrop()
        {
            using var data = new BattleData(DataRoot(), 936);
            using var preview = new ResourceModelPreview(data.Resources, false);
            var layout = new BattleHudLayout(BattleData.Variant);
            foreach ((string resource, int width, int height) in new[]
            {
                ("control/attack0", 46, 46), (layout.StateFace(0), 64, layout.IsPal3A ? 93 : 82), ("state/ProgBar_HP", 85, 12)
            })
            {
                Texture2D original = preview.GetTexture("basedata.cpk\\ui\\combat\\" + resource.Replace('/', '\\') + ".tga");
                Color32[] source = original.GetPixels32();
                var opaque = Enumerable.Range(0, source.Length).Where(index => source[index].a > 200).ToArray();
                Assert.That(opaque.Length, Is.GreaterThan(8), resource);
                int bottom = opaque.Min(index => index / original.width);
                int top = opaque.Max(index => index / original.width);
                int band = bottom + Math.Max(1, (top - bottom + 1) / 4);
                // The oracle comes from the complete original bitmap's opaque
                // ink bounds, independently of the production UV calculation.
                int[] samples = opaque.Where(index => index % original.width < width && index / original.width < height && index / original.width < band).ToArray();
                Assert.That(samples.Length, Is.GreaterThan(8), resource);
                Rect uv = BattleHudCanvas.SpriteUv(original, new Vector2(width, height));
                var target = new RenderTexture(width * 2, height * 2, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                var pixels = new Texture2D(width * 2, height * 2, TextureFormat.RGBA32, false);
                RenderTexture previous = RenderTexture.active;
                FilterMode filter = original.filterMode;
                try
                {
                    target.Create();
                    original.filterMode = FilterMode.Point;
                    Graphics.Blit(original, target, uv.size, uv.position);
                    RenderTexture.active = target;
                    pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                    pixels.Apply();
                    Color32[] actual = pixels.GetPixels32();
                    int matched = samples.Count(index =>
                    {
                        int x = index % original.width, y = index / original.width;
                        Color32 expected = source[index], found = actual[(y * 2 + 1) * target.width + x * 2 + 1];
                        return found.a > 200 && Math.Abs(found.r - expected.r) < 48 && Math.Abs(found.g - expected.g) < 48 && Math.Abs(found.b - expected.b) < 48;
                    });
                    Assert.That(matched / (double)samples.Length, Is.GreaterThan(.9), resource + " lost the native bitmap's bottom pixels.");
                }
                finally
                {
                    original.filterMode = filter;
                    RenderTexture.active = previous;
                    UnityEngine.Object.DestroyImmediate(target);
                    UnityEngine.Object.DestroyImmediate(pixels);
                }
            }
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void LargeItemListDrawsOnlyVisibleRowsAndPreservesKeyboardTouchScrollingAndSubmission()
        {
            using var editor = new BattleEditorSession();
            editor.Load(DataRoot(), 936);
            bool pal3A = BattleData.Variant == "PAL3A";
            var scenario = new BattleScenario
            {
                Variant = BattleData.Variant,
                Scene = editor.Data.Scenes.First(),
                DataFingerprint = editor.Data.Fingerprint,
                Encounter = BattleEncounter.AllyAmbush
            };
            scenario.Participants.Add(editor.Data.CreateParticipant(101, BattleSide.Ally, BattleSlot.Water));
            int enemyId = editor.Data.Database.CombatActorInfos.Keys.First(id => BattleAnimationCatalog.IsBasicEnemy(editor.Data, id));
            scenario.Participants.Add(editor.Data.CreateParticipant(enemyId, BattleSide.Enemy, BattleSlot.Water));

            var healingItems = editor.Data.Database.GameItemInfos.Values
                .Where(item => item.Type == Core.Contract.Enums.ItemType.Healing)
                .OrderBy(item => item.Id)
                .Take(42)
                .Select(item => new BattleItem { Id = checked((int)item.Id), Count = 99 })
                .ToList();
            Assert.That(healingItems.Count, Is.GreaterThanOrEqualTo(20), "Expected abundant real healing items from local game data.");
            scenario.Items = healingItems;

            editor.StartBattle(scenario);
            editor.Preview.Audio.Muted = editor.Preview.Effects.Muted = true;

            using var canvas = new Canvas(editor) { Area = new Rect(40, 70, 800, 600) };
            canvas.View.Presenter.Synchronize(editor.Battle);
            canvas.View.Presenter.Open(Battle.Presentation.BattleHudPage.Items);
            var abilities = canvas.View.Presenter.Abilities();
            // Type 1 also includes status-only items. Only recovery items appear on this tab.
            var recoveryIds = healingItems.Select(item => editor.Battle.Definitions.Items[item.Id])
                .Where(IsRecoveryItem)
                .Select(item => item.Id);
            Assert.That(abilities.Select(row => row.Definition.Id), Is.EquivalentTo(recoveryIds));

            Rect list = BattleHudText.ListBounds(Battle.Presentation.BattleHudPage.Items, pal3A);
            int maxVisibleRows = Mathf.FloorToInt((list.height - 2) / 19f) + 1;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;

            // 1. Initial and repeated paints draw only visible rows and keep the cached abilities snapshot.
            canvas.Paint();
            Assert.That(canvas.View.LastDrawnAbilityRowCount, Is.InRange(1, maxVisibleRows),
                "DrawAbilities must only draw rows intersecting the scroll viewport.");
            var controls = (System.Collections.Generic.List<(string Id, Rect Rect)>)typeof(BattleHudView).GetField("_hitControls", flags).GetValue(canvas.View);
            int hitAbilityRows = controls.Count(control => control.Id.StartsWith("ability:", StringComparison.Ordinal));
            Assert.That(hitAbilityRows, Is.EqualTo(canvas.View.LastDrawnAbilityRowCount));

            for (int frame = 0; frame < 5; frame++)
            {
                canvas.Paint();
                Assert.That(ReferenceEquals(canvas.View.Presenter.Abilities(), abilities), Is.True);
                Assert.That(canvas.View.LastDrawnAbilityRowCount, Is.InRange(1, maxVisibleRows));
            }

            // 2. Keyboard/gamepad navigation past the visible window scrolls focus into view and confirms the off-screen row.
            canvas.View.TakeNavigationInput(editor.Battle);
            // Leave room to scroll by two more rows with touch.
            int targetIndex = Math.Min(abilities.Count - 3, maxVisibleRows + 2);
            Assert.That(targetIndex, Is.GreaterThanOrEqualTo(maxVisibleRows));
            for (int step = 0; step < targetIndex; step++)
                Assert.That(canvas.View.SendIntent(new Battle.Presentation.BattleHudIntent(Battle.Presentation.BattleHudIntentKind.Navigate, direction: Battle.Presentation.BattleHudDirection.Down)), Is.True);
            string expectedFocus = abilities[targetIndex].ControlId;
            Assert.That(canvas.View.Presenter.FocusedId, Is.EqualTo(expectedFocus));

            canvas.Paint();
            Vector2 scrollAfterNav = (Vector2)typeof(BattleHudView).GetField("_listScroll", flags).GetValue(canvas.View);
            Assert.That(scrollAfterNav.y, Is.GreaterThan(0f), "Navigating to an off-screen row must scroll it into view.");
            Assert.That(canvas.View.LastDrawnAbilityRowCount, Is.InRange(1, maxVisibleRows));
            controls = (System.Collections.Generic.List<(string Id, Rect Rect)>)typeof(BattleHudView).GetField("_hitControls", flags).GetValue(canvas.View);
            Assert.That(controls.Any(control => control.Id == expectedFocus), Is.True, "The scrolled-in focused row must be drawn and registered.");

            // 3. Confirming the scrolled-in keyboard/gamepad focused item opens Targets consistently with the cached row.
            if (abilities[targetIndex].Denied == null)
            {
                Assert.That(canvas.View.SendIntent(new Battle.Presentation.BattleHudIntent(Battle.Presentation.BattleHudIntentKind.Confirm)), Is.True);
                Assert.That(canvas.View.Presenter.Page, Is.EqualTo(Battle.Presentation.BattleHudPage.Targets));
                Assert.That(canvas.View.Presenter.Command.AbilityId, Is.EqualTo(abilities[targetIndex].Definition.Id));
                Assert.That(canvas.View.SendIntent(new Battle.Presentation.BattleHudIntent(Battle.Presentation.BattleHudIntentKind.Back)), Is.True);
                Assert.That(canvas.View.Presenter.Page, Is.EqualTo(Battle.Presentation.BattleHudPage.Items));
            }

            // 4. Touch drag scrolling moves the viewport, draws only the newly visible slice, and allows tapping a newly scrolled-in row.
            canvas.Paint();
            Rect desktopPanel = (Rect)typeof(BattleHudView).GetField("_touchPanel", flags).GetValue(canvas.View);
            canvas.Touch = true;
            canvas.Paint();
            float scrollBeforeTouch = ((Vector2)typeof(BattleHudView).GetField("_listScroll", flags).GetValue(canvas.View)).y;
            Rect touchPanel = (Rect)typeof(BattleHudView).GetField("_touchPanel", flags).GetValue(canvas.View);
            Assert.That(touchPanel.width, Is.EqualTo(desktopPanel.width * 1.5f).Within(.001f));
            Assert.That(touchPanel.height, Is.EqualTo(desktopPanel.height * 1.5f).Within(.001f));
            // Drag by one and a half rows so fixed grid lines would cross the text.
            float rowHeight = touchPanel.width / list.width * 19f;
            Vector2 start = touchPanel.center;
            Vector2 end = start + Vector2.down * (1.5f * rowHeight);
            Assert.That(canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerDown, 51, start), Is.True);
            Assert.That(canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerMove, 51, end), Is.True);
            canvas.Paint();
            Assert.That(canvas.View.Presenter.Page, Is.EqualTo(Battle.Presentation.BattleHudPage.Items));
            canvas.Capture("Drag", "touch");
            // Sample the blank area between the name and quantity columns.
            byte DarkestGreen(float row) => canvas.ReadPixels(new Rect(touchPanel.center.x, touchPanel.y + row * rowHeight - 4, 8, 8))
                .Min(pixel => pixel.g);
            Assert.That(DarkestGreen(1.5f) + 20, Is.LessThan(DarkestGreen(1f)), "Only the moving rule should remain.");
            Assert.That(canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerUp, 51, end), Is.True);
            canvas.Paint();
            canvas.Capture("Drag", "released");
            Vector2 scrollAfterTouch = (Vector2)typeof(BattleHudView).GetField("_listScroll", flags).GetValue(canvas.View);
            Assert.That(scrollAfterTouch.y % 19f, Is.EqualTo(0f).Within(.001f), "A released list must not leave two clipped rows.");
            Assert.That(scrollAfterTouch.y, Is.GreaterThan(scrollBeforeTouch), "Touch drag must scroll the virtualized item list.");
            Assert.That(canvas.View.LastDrawnAbilityRowCount, Is.InRange(1, maxVisibleRows));

            controls = (System.Collections.Generic.List<(string Id, Rect Rect)>)typeof(BattleHudView).GetField("_hitControls", flags).GetValue(canvas.View);
            var usableHit = controls.FirstOrDefault(control => control.Id.StartsWith("ability:", StringComparison.Ordinal) &&
                abilities.Any(row => row.ControlId == control.Id && row.Denied == null));
            Assert.That(usableHit.Id, Is.Not.Null);
            var viewport = new BattleHudViewport(canvas.Area, new Vector4(13, 9, 17, 11));
            Vector2 tapPoint = viewport.ToViewport(usableHit.Rect.center);
            Assert.That(canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerDown, 52, tapPoint), Is.True);
            Assert.That(canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerUp, 52, tapPoint), Is.True);
            Assert.That(canvas.View.Presenter.Page, Is.EqualTo(Battle.Presentation.BattleHudPage.Targets));
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void SequencePortraitLayeringElevatesControllerAndSelectedTargetsWithoutMovingSlots()
        {
            using var editor = new BattleEditorSession();
            editor.Load(DataRoot(), 936);

#if PAL3
            const int firstAllyActorId = 101;
            const int secondAllyActorId = 104;
#elif PAL3A
            const int firstAllyActorId = 101;
            const int secondAllyActorId = 102;
#endif
            int[] enemyIds = editor.Data.Database.CombatActorInfos.Values
                .Where(info => BattleAnimationCatalog.IsBasicEnemy(editor.Data, (int)info.Id) &&
                    !string.IsNullOrEmpty(info.ModelId) &&
                    editor.Data.Resources.Find($"basedata.cpk\\ui\\combat\\attacksequen\\{info.ModelId}.tga") != null)
                .OrderBy(info => info.Id)
                .GroupBy(info => info.ModelId, StringComparer.OrdinalIgnoreCase)
                .Select(group => (int)group.First().Id)
                .Take(2)
                .ToArray();
            Assert.That(enemyIds.Length, Is.EqualTo(2), "Expected two distinct basic enemies with attacksequen portraits.");

            var scenario = new BattleScenario
            {
                Variant = BattleData.Variant,
                Scene = editor.Data.Scenes.First(),
                DataFingerprint = editor.Data.Fingerprint,
                Encounter = BattleEncounter.AllyAmbush,
                Music = "NONE",
            };
            BattleParticipant ally1 = editor.Data.CreateTestParticipant(firstAllyActorId, BattleSide.Ally, BattleSlot.Water);
            BattleParticipant ally2 = editor.Data.CreateTestParticipant(secondAllyActorId, BattleSide.Ally, BattleSlot.Fire);
            BattleParticipant enemy1 = editor.Data.CreateParticipant(enemyIds[0], BattleSide.Enemy, BattleSlot.Water);
            BattleParticipant enemy2 = editor.Data.CreateParticipant(enemyIds[1], BattleSide.Enemy, BattleSlot.Fire);
            scenario.Participants.Add(ally1);
            scenario.Participants.Add(ally2);
            scenario.Participants.Add(enemy1);
            scenario.Participants.Add(enemy2);

            editor.StartBattle(scenario);
            editor.Preview.Audio.Muted = editor.Preview.Effects.Muted = true;
            editor.Battle.SetAutomatic(BattleSide.Ally, false);
            editor.Battle.SetAutomatic(BattleSide.Enemy, false);

            string ally1Id = ally1.InstanceId;
            string ally2Id = ally2.InstanceId;
            string enemy1Id = enemy1.InstanceId;
            string enemy2Id = enemy2.InstanceId;
            Assert.That(editor.Battle.Actors.Select(actor => actor.Id).ToArray(),
                Is.EqualTo(new[] { ally1Id, ally2Id, enemy1Id, enemy2Id }),
                "Fixed actor list order must place allies before enemies so layering elevation is genuinely exercised.");

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var liveById = (IDictionary)typeof(BattleSession).GetField("_byId", flags).GetValue(editor.Battle);
            FieldInfo manualControllerField = typeof(BattleSession).GetField("_manualController", flags);
            FieldInfo hitControlsField = typeof(BattleHudView).GetField("_hitControls", flags);
            MethodInfo hitControlMethod = typeof(BattleHudView).GetMethod("HitControl", flags);
            Assert.That(liveById, Is.Not.Null);
            Assert.That(manualControllerField, Is.Not.Null);
            Assert.That(hitControlsField, Is.Not.Null);
            Assert.That(hitControlMethod, Is.Not.Null);

            void SetTimelineState(string controllerId, Dictionary<string, int> gauges)
            {
                manualControllerField.SetValue(editor.Battle, null);
                foreach (BattleActorSnapshot actor in editor.Battle.Actors)
                {
                    object live = liveById[actor.Id];
                    bool isController = actor.Id == controllerId;
                    live.GetType().GetField("Gauge", flags).SetValue(live, gauges[actor.Id]);
                    live.GetType().GetField("CastGauge", flags).SetValue(live, 0);
                    live.GetType().GetField("Ready", flags).SetValue(live, isController);
                    live.GetType().GetField("Rounds", flags).SetValue(live, 0);
                    live.GetType().GetField("ProcessedRounds", flags).SetValue(live, 0);
                }

                Assert.That(editor.Battle.WaitingActor, Is.EqualTo(controllerId));
            }

            (string ActorId, Rect Rect)[] SequenceControls(BattleHudView view)
            {
                var controls = (List<(string Id, Rect Rect)>)hitControlsField.GetValue(view);
                return controls
                    .Where(control => control.Id.StartsWith("inspect:", StringComparison.Ordinal) && control.Rect.y < 100f)
                    .Select(control => (control.Id[8..], control.Rect))
                    .ToArray();
            }

            using var canvas = new Canvas(editor) { Area = new Rect(40, 70, 800, 600), DrawWorld = true };
            var safeInsets = new Vector4(13, 9, 17, 11);
            var viewport = new BattleHudViewport(canvas.Area, safeInsets);
            var layout = new BattleHudLayout(BattleData.Variant);
            float extraWidth = viewport.CanvasSize.x - 800f;

            string ClickInspectSlot(Rect slotRect, int pointerId)
            {
                canvas.SelectedActor = null;
                Vector2 point = viewport.ToViewport(slotRect.center);
                Assert.That(canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerDown, pointerId, point), Is.True);
                canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerUp, pointerId, point);
                return canvas.SelectedActor;
            }

            // 1. All four actors share the exact same gauge slot: current controller (ally1, first in list) paints and hits on top.
            var allSameSlot = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                [ally1Id] = BattleSession.FullGauge,
                [ally2Id] = BattleSession.FullGauge,
                [enemy1Id] = BattleSession.FullGauge,
                [enemy2Id] = BattleSession.FullGauge,
            };
            SetTimelineState(ally1Id, allSameSlot);
            canvas.Paint();

            (string ActorId, Rect Rect)[] painted = SequenceControls(canvas.View);
            Assert.That(painted.Select(entry => entry.ActorId).ToArray(),
                Is.EqualTo(new[] { ally2Id, enemy1Id, enemy2Id, ally1Id }),
                "Current controller must paint above all unfocused portraits while preserving stable tier order.");

            Vector2 expectedFullPoint = layout.AttackPortrait(BattleSession.FullGauge, 0, false);
            expectedFullPoint.x += extraWidth;
            Rect sharedRect = new(expectedFullPoint.x, expectedFullPoint.y, 64f, 64f);
            foreach ((string ActorId, Rect Rect) entry in painted)
            {
                Assert.That(entry.Rect, Is.EqualTo(sharedRect),
                    $"Layering must not alter AttackPortrait coordinates for {entry.ActorId}.");
            }

            Assert.That(ClickInspectSlot(sharedRect, pointerId: 101), Is.EqualTo(ally1Id),
                "Reverse hit testing must select the top visible controller portrait at the overlapping slot.");
            AssertPreparedPointers(canvas.View, editor.Battle, editor.Preview, ally1Id);
            canvas.CaptureSequence("current-controller-800x600");

            // 2. Controller switch (ally1 -> ally2) at the exact same slot promotes ally2 and drops ally1 back to stable tier 0.
            SetTimelineState(ally2Id, allSameSlot);
            canvas.Paint();

            Assert.That(canvas.View.Presenter.Controller, Is.EqualTo(ally2Id));
            painted = SequenceControls(canvas.View);
            Assert.That(painted.Select(entry => entry.ActorId).ToArray(),
                Is.EqualTo(new[] { ally1Id, enemy1Id, enemy2Id, ally2Id }),
                "Switching controller must elevate the new controller and restore the former controller to stable unfocused order.");
            Assert.That(ClickInspectSlot(sharedRect, pointerId: 102), Is.EqualTo(ally2Id));

            // 3. Targets page: selected target paints on top AND current controller stays elevated above unfocused actors
            //    even though VisiblePointerActors only contains the selected target(s).
            canvas.View.TakeNavigationInput(editor.Battle);
            Assert.That(canvas.View.Presenter.ChooseAction(BattleAction.Attack), Is.True);
            Assert.That(canvas.View.Presenter.HoverTarget(enemy1Id), Is.True);
            canvas.Paint();

            Assert.That(canvas.View.Presenter.Page, Is.EqualTo(Battle.Presentation.BattleHudPage.Targets));
            Assert.That(canvas.View.VisiblePointerActors(editor.Battle), Is.EqualTo(new[] { enemy1Id }));
            painted = SequenceControls(canvas.View);
            Assert.That(painted.Select(entry => entry.ActorId).ToArray(),
                Is.EqualTo(new[] { ally1Id, enemy2Id, ally2Id, enemy1Id }),
                "On Targets page, selected target must paint on top and current controller must stay above unfocused actors.");
            Assert.That(hitControlMethod.Invoke(canvas.View, new object[] { sharedRect.center, false, false, false }),
                Is.EqualTo("inspect:" + enemy1Id),
                "Reverse hit testing must resolve to the topmost selected target portrait.");

            // 4. Changing target (enemy1 -> enemy2) swaps the top portrait while keeping controller elevated in tier 1.
            Assert.That(canvas.View.Presenter.HoverTarget(enemy2Id), Is.True);
            canvas.Paint();

            Assert.That(canvas.View.VisiblePointerActors(editor.Battle), Is.EqualTo(new[] { enemy2Id }));
            painted = SequenceControls(canvas.View);
            Assert.That(painted.Select(entry => entry.ActorId).ToArray(),
                Is.EqualTo(new[] { ally1Id, enemy1Id, ally2Id, enemy2Id }),
                "Changing selected target must put the new target on top and return the previous target to tier 0.");
            Assert.That(hitControlMethod.Invoke(canvas.View, new object[] { sharedRect.center, false, false, false }),
                Is.EqualTo("inspect:" + enemy2Id));

            // 5. Multi-target OpponentAll preserves stable order among selected targets while keeping controller elevated.
            SetTimelineState(ally1Id, allSameSlot);
            canvas.View.TakeNavigationInput(editor.Battle);
            canvas.View.Presenter.Open(Battle.Presentation.BattleHudPage.Magic);
            int aoeSkill = editor.Battle.Definitions.Skills.Values
                .Where(ability => ability.IsMagic && ability.Range == BattleTargetRange.OpponentAll &&
                    canvas.View.Presenter.Reason(BattleAction.Skill, ability.Id) == null)
                .OrderBy(ability => ability.Id)
                .Select(ability => ability.Id)
                .First();
            Assert.That(canvas.View.Presenter.ChooseAbility(aoeSkill), Is.True);
            canvas.Paint();

            Assert.That(canvas.View.VisiblePointerActors(editor.Battle), Is.EqualTo(new[] { enemy1Id, enemy2Id }));
            painted = SequenceControls(canvas.View);
            Assert.That(painted.Select(entry => entry.ActorId).ToArray(),
                Is.EqualTo(new[] { ally2Id, ally1Id, enemy1Id, enemy2Id }),
                "Multi-target selection must keep unfocused lowest, controller middle, and selected targets on top in stable order.");

            // 6. All-target spells can be confirmed anywhere in the viewport, including empty space.
            Vector2 emptyCorner = canvas.Area.position + new Vector2(2f, 2f);
            Assert.That(editor.Preview.PickActor(emptyCorner, canvas.Area, allSameSlot.Keys), Is.Null);
            canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerMove, 0, emptyCorner);
            canvas.Paint();

            Assert.That(canvas.View.Presenter.Page, Is.EqualTo(Battle.Presentation.BattleHudPage.Targets));
            Assert.That(canvas.View.VisiblePointerActors(editor.Battle), Is.EqualTo(new[] { enemy1Id, enemy2Id }));
            AssertPreparedPointers(canvas.View, editor.Battle, editor.Preview, enemy1Id, enemy2Id);
            Assert.That(SequenceControls(canvas.View), Is.EqualTo(painted),
                "Moving to empty space in the viewport must preserve selected portraits and their slots.");

            // Leaving the viewport hides the target preview but keeps the controller elevated.
            Vector2 outside = emptyCorner - new Vector2(4f, 0f);
            canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerMove, 0, outside);
            canvas.Paint();

            Assert.That(canvas.View.Presenter.Page, Is.EqualTo(Battle.Presentation.BattleHudPage.Targets));
            Assert.That(canvas.View.VisiblePointerActors(editor.Battle), Is.Empty);
            AssertPreparedPointers(canvas.View, editor.Battle, editor.Preview);
            painted = SequenceControls(canvas.View);
            Assert.That(painted.Select(entry => entry.ActorId).ToArray(),
                Is.EqualTo(new[] { ally2Id, enemy1Id, enemy2Id, ally1Id }),
                "With the pointer outside the viewport, the current controller must remain elevated.");

            // 7. Non-overlapping distinct gauge slots keep exact unchanged AttackPortrait coordinates and independent hit boxes.
            canvas.View.Presenter.Back();
            canvas.View.Presenter.Back();
            var distinctSlots = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                [ally1Id] = BattleSession.FullGauge,
                [ally2Id] = BattleSession.FullGauge * 2 / 3,
                [enemy1Id] = BattleSession.FullGauge / 3,
                [enemy2Id] = 0,
            };
            SetTimelineState(ally1Id, distinctSlots);
            canvas.Paint();

            painted = SequenceControls(canvas.View);
            Assert.That(painted.Select(entry => entry.ActorId).ToArray(),
                Is.EqualTo(new[] { ally2Id, enemy1Id, enemy2Id, ally1Id }));
            var rectByActor = painted.ToDictionary(entry => entry.ActorId, entry => entry.Rect, StringComparer.Ordinal);
            foreach (BattleActorSnapshot actor in editor.Battle.Actors)
            {
                Vector2 expectedPoint = layout.AttackPortrait(actor);
                expectedPoint.x += extraWidth;
                Assert.That(rectByActor[actor.Id], Is.EqualTo(new Rect(expectedPoint.x, expectedPoint.y, 64f, 64f)),
                    $"Non-overlapping portrait coordinates must remain unchanged for {actor.Id}.");
            }

            Assert.That(rectByActor.Values.Select(rect => rect.x).Distinct().Count(), Is.EqualTo(4));
            Assert.That(ClickInspectSlot(rectByActor[enemy2Id], pointerId: 103), Is.EqualTo(enemy2Id));
            Assert.That(ClickInspectSlot(rectByActor[ally1Id], pointerId: 104), Is.EqualTo(ally1Id));

            // 8. Dead and escaped actors are omitted from timeline painting and hit registration.
            object deadAllyLive = liveById[ally2Id];
            deadAllyLive.GetType().GetField("Hp", flags).SetValue(deadAllyLive, 0);
            deadAllyLive.GetType().GetField("Alive", flags).SetValue(deadAllyLive, false);
            deadAllyLive.GetType().GetField("ModelAlive", flags).SetValue(deadAllyLive, false);
            object escapedEnemyLive = liveById[enemy2Id];
            escapedEnemyLive.GetType().GetField("Escaped", flags).SetValue(escapedEnemyLive, true);

            SetTimelineState(ally1Id, allSameSlot);
            canvas.Paint();
            painted = SequenceControls(canvas.View);
            Assert.That(painted.Select(entry => entry.ActorId).ToArray(),
                Is.EqualTo(new[] { enemy1Id, ally1Id }),
                "Dead and escaped actors must remain omitted from the battle timeline.");
            Assert.That(ClickInspectSlot(sharedRect, pointerId: 105), Is.EqualTo(ally1Id));

            canvas.View.TakeNavigationInput(editor.Battle);
            Assert.That(canvas.View.Presenter.ChooseAction(BattleAction.Attack), Is.True);
            Assert.That(canvas.View.Presenter.HoverTarget(enemy1Id), Is.True);
            canvas.Paint();
            painted = SequenceControls(canvas.View);
            Assert.That(painted.Select(entry => entry.ActorId).ToArray(),
                Is.EqualTo(new[] { ally1Id, enemy1Id }));

            AssertPreparedPointers(canvas.View, editor.Battle, editor.Preview, enemy1Id);
            canvas.CaptureSequence("selected-target-800x600");
            canvas.Area = new Rect(40, 70, 1280, 720);
            canvas.Paint();
            AssertPreparedPointers(canvas.View, editor.Battle, editor.Preview, enemy1Id);
            canvas.CaptureSequence("selected-target-1280x720");

            canvas.View.Release();
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void CurrentActorPortraitRepeatsRKeyHonorsGuardsAcrossViewportsAndSafeInsets()
        {
            using var editor = new BattleEditorSession();
            editor.Load(DataRoot(), 936);

            bool pal3A = BattleData.Variant == "PAL3A";
            int firstAllyActorId = 101;
            int secondAllyActorId = pal3A ? 102 : 104;
            int enemyActorId = editor.Data.Database.CombatActorInfos.Keys
                .Where(id => BattleAnimationCatalog.IsBasicEnemy(editor.Data, id))
                .OrderBy(id => id)
                .First();

            BattleScenario CreateScenario()
            {
                var scenario = new BattleScenario
                {
                    Variant = BattleData.Variant,
                    Scene = editor.Data.Scenes.First(),
                    DataFingerprint = editor.Data.Fingerprint,
                    Encounter = BattleEncounter.AllyAmbush,
                    Music = "NONE",
                };
                scenario.Participants.Add(editor.Data.CreateTestParticipant(firstAllyActorId, BattleSide.Ally, BattleSlot.Water));
                scenario.Participants.Add(editor.Data.CreateTestParticipant(secondAllyActorId, BattleSide.Ally, BattleSlot.Fire));
                scenario.Participants.Add(editor.Data.CreateParticipant(enemyActorId, BattleSide.Enemy, BattleSlot.Water));
                foreach (BattleParticipant participant in scenario.Participants)
                {
                    participant.Attributes[0] = Math.Max(participant.Attributes[0], 5000);
                    participant.Vitals[0] = Math.Max(participant.Vitals[0], 5000);
                    participant.Attributes[5] = Math.Max(participant.Attributes[5], 5);
                }
                return scenario;
            }

            void AdvanceUntilWaiting(string actorId)
            {
                for (int tick = 0; tick < 3000 && editor.Battle.WaitingActor != actorId; tick++)
                {
                    if (editor.Battle.WaitingActor is { } other && other != actorId)
                    {
                        Assert.That(editor.Battle.Submit(other, BattleAction.Defend), Is.True,
                            $"Expected non-target actor {other} to defend while advancing to {actorId}.");
                    }

                    editor.Battle.Step();
                }

                Assert.That(editor.Battle.WaitingActor, Is.EqualTo(actorId));
            }

            FieldInfo hitControlsField = typeof(BattleHudView).GetField("_hitControls", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(hitControlsField, Is.Not.Null);

            List<(string Id, Rect Rect)> HitControls(BattleHudView view) =>
                (List<(string Id, Rect Rect)>)hitControlsField.GetValue(view);

            BattleScenario initialScenario = CreateScenario();
            string ally1Id = initialScenario.Participants[0].InstanceId;
            string ally2Id = initialScenario.Participants[1].InstanceId;
            string enemy1Id = initialScenario.Participants[2].InstanceId;

            editor.StartBattle(initialScenario);
            editor.Preview.Audio.Muted = editor.Preview.Effects.Muted = true;
            editor.Battle.SetAutomatic(BattleSide.Ally, false);
            editor.Battle.SetAutomatic(BattleSide.Enemy, false);
            Assert.That(editor.Battle.WaitingActor, Is.EqualTo(ally1Id));

            using var canvas = new Canvas(editor) { DrawWorld = true };
            // The shortcut uses the existing active actor portrait in every input layout.
            foreach ((Rect area, Vector4 insets, bool touch) in new[]
            {
                (new Rect(40, 70, 800, 600), new Vector4(13, 9, 17, 11), true),
                (new Rect(20, 40, 1280, 720), new Vector4(13, 9, 17, 11), false),
                (new Rect(30, 60, 1260, 450), new Vector4(48, 24, 48, 28), true),
            })
            {
                canvas.Area = area;
                canvas.SafeInsets = insets;
                canvas.Touch = touch;
                canvas.Paint();
                var viewport = new BattleHudViewport(area, insets);
                Rect portrait = HitControls(canvas.View).Single(control => control.Id == "repeat").Rect;
                Rect card = viewport.StateCard(0, 2);
                Assert.That(portrait.xMin, Is.GreaterThanOrEqualTo(card.xMin));
                Assert.That(portrait.xMax, Is.LessThanOrEqualTo(card.xMax));
                Assert.That(portrait.center.y, Is.InRange(card.yMin, card.yMax));
                Assert.That(portrait.Overlaps(viewport.StateCard(1, 2)), Is.False);
                AssertPreparedPointers(canvas.View, editor.Battle, editor.Preview, ally1Id);
                Assert.That(HitControls(canvas.View).Any(control => control.Rect == new Rect(38f, 280f, 96f, 30f)), Is.False,
                    "The removed separate Repeat button must not retain a hit region.");
                canvas.Capture("F17", $"repeat-portrait-{(touch ? "touch" : "desktop")}-{area.width:0}x{area.height:0}");
            }

            // 2. Visibility gating: hidden on unrelated pages, automatic battle, and enemy turn.
            canvas.Area = new Rect(40, 70, 800, 600);
            canvas.SafeInsets = new Vector4(13, 9, 17, 11);
            canvas.Touch = true;
            canvas.DrawWorld = false;

            canvas.Paint();
            var focusViewport = new BattleHudViewport(canvas.Area, canvas.SafeInsets);
            Rect focusPortrait = HitControls(canvas.View).Single(control => control.Id == "repeat").Rect;
            Rect focusPixels = new(focusViewport.ToViewport(focusPortrait.position), focusPortrait.size * focusViewport.Scale);
            Color32[] unfocusedPortrait = canvas.ReadPixels(focusPixels);
            canvas.View.TakeNavigationInput(editor.Battle);
            Assert.That(canvas.View.Presenter.SetFocus("repeat"), Is.True);
            canvas.Paint();
            Assert.That(canvas.View.NavigationFocusedControl, Is.EqualTo("repeat"));
            Color32[] focusedPortrait = canvas.ReadPixels(focusPixels);
            Assert.That(unfocusedPortrait.Length, Is.GreaterThan(0), "The unfocused portrait must produce captured pixels.");
            Assert.That(focusedPortrait.Length, Is.EqualTo(unfocusedPortrait.Length), "Both focus states must capture the same portrait area.");
            Assert.That(unfocusedPortrait.Zip(focusedPortrait, (before, after) => before.Equals(after)).Count(equal => !equal),
                Is.GreaterThan(20), "Navigation focus on the portrait must visibly tint and pulse its native artwork.");
            canvas.Capture("F17", "repeat-portrait-navigation-focus");

            foreach (Battle.Presentation.BattleHudPage page in new[]
            {
                Battle.Presentation.BattleHudPage.Skills,
                Battle.Presentation.BattleHudPage.Magic,
                Battle.Presentation.BattleHudPage.Items,
                Battle.Presentation.BattleHudPage.Ai,
            })
            {
                canvas.View.Presenter.Open(page);
                canvas.Paint();
                Assert.That(HitControls(canvas.View).Any(control => control.Id == "repeat"), Is.False,
                    $"Repeat button must not be drawn on page {page}.");
                canvas.View.Presenter.Back();
            }

            Assert.That(canvas.View.Presenter.BeginFormation(), Is.True);
            canvas.Paint();
            Assert.That(HitControls(canvas.View).Any(control => control.Id == "repeat"), Is.False,
                "Repeat button must not be drawn on Formation page.");
            Assert.That(canvas.View.Presenter.CommitFormation(), Is.True);

            Assert.That(canvas.View.Presenter.ChooseAction(BattleAction.Attack), Is.True);
            canvas.Paint();
            Assert.That(HitControls(canvas.View).Any(control => control.Id == "repeat"), Is.False,
                "Repeat button must not be drawn on Targets page.");
            canvas.View.Presenter.Back();

            editor.Battle.SetAutomatic(BattleSide.Ally, true);
            canvas.Paint();
            Assert.That(canvas.View.Presenter.Controller, Is.Null);
            Assert.That(HitControls(canvas.View).Any(control => control.Id == "repeat"), Is.False,
                "Repeat button must not appear during automatic battle.");
            editor.Battle.SetAutomatic(BattleSide.Ally, false);
            canvas.Paint();
            Assert.That(canvas.View.Presenter.Controller, Is.EqualTo(ally1Id));

            // 3. No-history touch tap falls back to normal attack (same fallback as R).
            var standardViewport = new BattleHudViewport(canvas.Area, canvas.SafeInsets);
            Rect repeatRect = HitControls(canvas.View).Single(control => control.Id == "repeat").Rect;
            Vector2 repeatPoint = standardViewport.ToViewport(repeatRect.center);

            int inputsBeforePortraitGuards = editor.Battle.RecordedInputCount;
            Rect otherCard = standardViewport.StateCard(1, 2);
            Vector2 otherPortrait = standardViewport.ToViewport(new Vector2(otherCard.x + 65, otherCard.y + 45));
            canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerDown, 96, otherPortrait);
            canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerUp, 96, otherPortrait);
            Assert.That(editor.Battle.RecordedInputCount, Is.EqualTo(inputsBeforePortraitGuards),
                "Tapping another party member must not repeat the active actor's action.");
            Vector2 vitals = standardViewport.ToViewport(new Vector2(repeatRect.xMax + 2, repeatRect.center.y));
            canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerDown, 97, vitals);
            canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerUp, 97, vitals);
            Assert.That(editor.Battle.RecordedInputCount, Is.EqualTo(inputsBeforePortraitGuards),
                "The portrait shortcut must not expand into the nearby status bars.");
            Assert.That(canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerDown, 98, repeatPoint), Is.True);
            canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerUp, 98, otherPortrait);
            Assert.That(editor.Battle.RecordedInputCount, Is.EqualTo(inputsBeforePortraitGuards),
                "Releasing away from the current actor portrait must cancel the repeat tap.");

            int inputsBeforeFallback = editor.Battle.RecordedInputCount;
            Assert.That(canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerDown, 101, repeatPoint), Is.True);
            Assert.That(editor.Battle.RecordedInputCount, Is.EqualTo(inputsBeforeFallback),
                "PointerDown on Repeat must not submit before release.");
            Assert.That(canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerUp, 101, repeatPoint), Is.True);
            Assert.That(editor.Battle.Inputs.Last(input => input.Kind == BattleInputKind.AiRepeat).Actor, Is.EqualTo(ally1Id));
            BattleInput fallbackCommand = editor.Battle.Inputs.Last(input => input.Kind == BattleInputKind.Command);
            Assert.That((fallbackCommand.Actor, fallbackCommand.Action), Is.EqualTo((ally1Id, BattleAction.Attack)));

            // 4. Enemy manual turn must not show the Repeat button.
            AdvanceUntilWaiting(enemy1Id);
            canvas.Paint();
            Assert.That(canvas.View.Presenter.Controller, Is.EqualTo(enemy1Id));
            Assert.That(HitControls(canvas.View).Any(control => control.Id == "repeat"), Is.False,
                "Repeat button must not appear during an enemy turn.");

            // 5. Touch Repeat submits the same repeated action (Defend) as keyboard R.
            AdvanceUntilWaiting(ally1Id);
            Assert.That(editor.Battle.Submit(ally1Id, BattleAction.Defend), Is.True);
            AdvanceUntilWaiting(ally1Id);
            canvas.Paint();
            repeatRect = HitControls(canvas.View).Single(control => control.Id == "repeat").Rect;
            repeatPoint = standardViewport.ToViewport(repeatRect.center);

            Assert.That(canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerDown, 102, repeatPoint), Is.True);
            Assert.That(canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerUp, 102, repeatPoint), Is.True);
            BattleInput touchRepeatCommand = editor.Battle.Inputs.Last(input => input.Kind == BattleInputKind.Command);
            Assert.That(editor.Battle.Inputs.Last(input => input.Kind == BattleInputKind.AiRepeat).Actor, Is.EqualTo(ally1Id));
            Assert.That((touchRepeatCommand.Actor, touchRepeatCommand.Action), Is.EqualTo((ally1Id, BattleAction.Defend)));

            AdvanceUntilWaiting(ally1Id);
            canvas.Paint();
            Assert.That(canvas.View.SendIntent(BattleHudView.KeyboardIntent(KeyCode.R).Value), Is.True);
            BattleInput rKeyRepeatCommand = editor.Battle.Inputs.Last(input => input.Kind == BattleInputKind.Command);
            Assert.That(editor.Battle.Inputs.Last(input => input.Kind == BattleInputKind.AiRepeat).Actor, Is.EqualTo(ally1Id));
            Assert.That((rKeyRepeatCommand.Actor, rKeyRepeatCommand.Action),
                Is.EqualTo((touchRepeatCommand.Actor, touchRepeatCommand.Action)));

            AdvanceUntilWaiting(ally1Id);
            canvas.Touch = false;
            canvas.Paint();
            Assert.That(HitControls(canvas.View).Any(control => control.Id == "repeat"), Is.True);
            canvas.View.SendGamepadIntent(new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Repeat));
            BattleInput gamepadRepeatCommand = editor.Battle.Inputs.Last(input => input.Kind == BattleInputKind.Command);
            Assert.That((gamepadRepeatCommand.Actor, gamepadRepeatCommand.Action),
                Is.EqualTo((touchRepeatCommand.Actor, touchRepeatCommand.Action)));
            // A desktop hover is only a pointer preview: Confirm must keep the chosen command.
            AdvanceUntilWaiting(ally1Id);
            canvas.Touch = false;
            canvas.Paint();
            repeatRect = HitControls(canvas.View).Single(control => control.Id == "repeat").Rect;
            repeatPoint = standardViewport.ToViewport(repeatRect.center);
            Assert.That(canvas.View.Presenter.SetFocus("attack"), Is.True);
            int inputsBeforeHover = editor.Battle.RecordedInputCount;
            canvas.View.SendMouseHover(repeatPoint);
            Assert.That(canvas.View.Presenter.FocusedId, Is.EqualTo("attack"));
            Assert.That(editor.Battle.RecordedInputCount, Is.EqualTo(inputsBeforeHover));
            Assert.That(canvas.View.SendIntent(new Battle.Presentation.BattleHudIntent(Battle.Presentation.BattleHudIntentKind.Confirm)), Is.True);
            Assert.That(canvas.View.Presenter.Page, Is.EqualTo(Battle.Presentation.BattleHudPage.Targets),
                "Confirm after merely hovering the portrait must choose Attack targets, not repeat Defend.");
            Assert.That(editor.Battle.RecordedInputCount, Is.EqualTo(inputsBeforeHover));
            canvas.View.Presenter.Back();
            canvas.Paint();
            canvas.SendEvent(new Event { type = EventType.MouseDown, button = 0, mousePosition = repeatPoint });
            Assert.That(editor.Battle.RecordedInputCount, Is.EqualTo(inputsBeforeHover));
            canvas.SendEvent(new Event { type = EventType.MouseUp, button = 0, mousePosition = repeatPoint });
            Assert.That(editor.Battle.RecordedInputCount, Is.GreaterThan(inputsBeforeHover),
                "A real mouse click on the same portrait must still submit Repeat.");
            Assert.That(editor.Battle.Inputs.Last(input => input.Kind == BattleInputKind.AiRepeat).Actor, Is.EqualTo(ally1Id));
            Assert.That(editor.Battle.Inputs.Last(input => input.Kind == BattleInputKind.Command).Action, Is.EqualTo(BattleAction.Defend));
            canvas.Touch = true;

            // 6. Controller switch between PointerDown and PointerUp cannot submit stale or new actor action.
            BattleScenario switchScenario = CreateScenario();
            string switchAlly1 = switchScenario.Participants[0].InstanceId;
            string switchAlly2 = switchScenario.Participants[1].InstanceId;
            editor.StartBattle(switchScenario);
            editor.Preview.Audio.Muted = editor.Preview.Effects.Muted = true;
            editor.Battle.SetAutomatic(BattleSide.Ally, false);
            editor.Battle.SetAutomatic(BattleSide.Enemy, false);
            canvas.Paint();
            Assert.That(canvas.View.Presenter.Controller, Is.EqualTo(switchAlly1));

            repeatRect = HitControls(canvas.View).Single(control => control.Id == "repeat").Rect;
            repeatPoint = standardViewport.ToViewport(repeatRect.center);
            Assert.That(canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerDown, 201, repeatPoint), Is.True);
            Assert.That(editor.Battle.Submit(switchAlly1, BattleAction.Defend), Is.True);
            Assert.That(editor.Battle.WaitingActor, Is.EqualTo(switchAlly2));
            int inputsAfterSwitch = editor.Battle.RecordedInputCount;

            canvas.Paint();
            Assert.That(canvas.View.Presenter.Controller, Is.EqualTo(switchAlly2));
            canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerUp, 201, repeatPoint);
            Assert.That(editor.Battle.RecordedInputCount, Is.EqualTo(inputsAfterSwitch),
                "Releasing a pointer pressed before a controller switch must not submit for either the stale or new actor.");
            Assert.That(editor.Battle.WaitingActor, Is.EqualTo(switchAlly2));

            // 7. Probe the new controller's live portrait, not the previous actor's old hit area.
            repeatRect = HitControls(canvas.View).Single(control => control.Id == "repeat").Rect;
            repeatPoint = standardViewport.ToViewport(repeatRect.center);
            Assert.That(repeatRect.Overlaps(standardViewport.StateCard(1, 2)), Is.True);
            canvas.Enabled = false;
            canvas.Paint();
            Assert.That(canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerDown, 202, repeatPoint), Is.False);
            Assert.That(canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerUp, 202, repeatPoint), Is.False);
            Assert.That(editor.Battle.RecordedInputCount, Is.EqualTo(inputsAfterSwitch));

            canvas.Enabled = true;
            canvas.InputFocus = false;
            canvas.Paint();
            Assert.That(canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerDown, 203, repeatPoint), Is.False);
            Assert.That(canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerUp, 203, repeatPoint), Is.False);
            Assert.That(editor.Battle.RecordedInputCount, Is.EqualTo(inputsAfterSwitch));

            canvas.InputFocus = true;
            canvas.ForeignHotControl = 9001;
            canvas.Paint();
            canvas.SendEvent(new Event { type = EventType.MouseDown, button = 0, mousePosition = repeatPoint });
            canvas.SendEvent(new Event { type = EventType.MouseUp, button = 0, mousePosition = repeatPoint });
            Assert.That(editor.Battle.RecordedInputCount, Is.EqualTo(inputsAfterSwitch),
                "Foreign GUI hotControl ownership must deny GUI mouse submission on Repeat.");
            canvas.ForeignHotControl = 0;
            canvas.Paint();
            canvas.SendEvent(new Event { type = EventType.MouseDown, button = 0, mousePosition = repeatPoint });
            canvas.SendEvent(new Event { type = EventType.MouseUp, button = 0, mousePosition = repeatPoint });
            Assert.That(editor.Battle.RecordedInputCount, Is.GreaterThan(inputsAfterSwitch),
                "Without the foreign GUI owner, the exact same new-controller portrait coordinates must submit.");
            Assert.That(editor.Battle.Inputs.Last(input => input.Kind == BattleInputKind.AiRepeat).Actor, Is.EqualTo(switchAlly2));
            AdvanceUntilWaiting(switchAlly2);

            // 8. Resized wide viewport with phone safe-area insets remains visible and hittable.
            canvas.Area = new Rect(30, 60, 1260, 450);
            canvas.SafeInsets = new Vector4(48, 24, 48, 28);
            canvas.Touch = true;
            canvas.Paint();
            var resizedViewport = new BattleHudViewport(canvas.Area, canvas.SafeInsets);
            Rect resizedRepeat = HitControls(canvas.View).Single(control => control.Id == "repeat").Rect;
            Vector2 resizedPoint = resizedViewport.ToViewport(resizedRepeat.center);
            Assert.That(resizedViewport.SafeRect.Contains(resizedPoint), Is.True);
            Assert.That(canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerDown, 204, resizedPoint), Is.True);
            Assert.That(canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerUp, 204, resizedPoint), Is.True);
            Assert.That(editor.Battle.Inputs.Last(input => input.Kind == BattleInputKind.AiRepeat).Actor, Is.EqualTo(switchAlly2));
            Assert.That(editor.Battle.Inputs.Last(input => input.Kind == BattleInputKind.Command).Action, Is.EqualTo(BattleAction.Attack));

            canvas.View.Release();
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void AbilityCursorMemoryRestoresAndVisiblyScrollsRememberedRowsAcrossInputsAndBattles()
        {
            using var editor = new BattleEditorSession();
            editor.Load(DataRoot(), 936);

            bool pal3A = BattleData.Variant == "PAL3A";
            int firstAllyActorId = 101;
            int secondAllyActorId = pal3A ? 102 : 104;
            int enemyActorId = editor.Data.Database.CombatActorInfos.Keys
                .Where(id => BattleAnimationCatalog.IsBasicEnemy(editor.Data, id))
                .OrderBy(id => id)
                .First();

            var healingItems = editor.Data.Database.GameItemInfos.Values
                .Where(item => item.Type == Core.Contract.Enums.ItemType.Healing)
                .OrderBy(item => item.Id)
                .Select(BattleDefinitionCompiler.Item)
                .Where(IsRecoveryItem)
                .Take(20)
                .ToList();

            var throwableItems = editor.Data.Database.GameItemInfos.Values
                .Where(item => item.Type == Core.Contract.Enums.ItemType.Throwable)
                .OrderBy(item => item.Id)
                .Take(4)
                .ToList();
            Assert.That(throwableItems.Count, Is.GreaterThanOrEqualTo(2),
                "Expected at least two real throwable items to verify multi-category item memory.");

            Rect itemListBounds = BattleHudText.ListBounds(Battle.Presentation.BattleHudPage.Items, pal3A);
            int visibleItemRows = Mathf.FloorToInt((itemListBounds.height - 2) / 19f);
            // PAL3 has 13 recovery items. Reserve three tail rows for depletion
            // and require the remembered row to start entirely outside the viewport.
            int offscreenItemIndex = Math.Min(healingItems.Count - 4, visibleItemRows + 4);
            Assert.That(offscreenItemIndex, Is.GreaterThan(visibleItemRows),
                "The remembered item must require scrolling, even with a partially visible row.");

            BattleScenario CreateScenario()
            {
                var scenario = new BattleScenario
                {
                    Variant = BattleData.Variant,
                    Scene = editor.Data.Scenes.First(),
                    DataFingerprint = editor.Data.Fingerprint,
                    Encounter = BattleEncounter.AllyAmbush,
                    Music = "NONE",
                };
                BattleParticipant ally1 = editor.Data.CreateTestParticipant(firstAllyActorId, BattleSide.Ally, BattleSlot.Water);
                ally1.InstanceId = "party:" + firstAllyActorId;
                BattleParticipant ally2 = editor.Data.CreateTestParticipant(secondAllyActorId, BattleSide.Ally, BattleSlot.Fire);
                ally2.InstanceId = "party:" + secondAllyActorId;
                BattleParticipant enemy = editor.Data.CreateParticipant(enemyActorId, BattleSide.Enemy, BattleSlot.Water);
                enemy.InstanceId = "enemy:0";
                scenario.Participants.Add(ally1);
                scenario.Participants.Add(ally2);
                scenario.Participants.Add(enemy);
                foreach (BattleParticipant participant in scenario.Participants)
                {
                    participant.Attributes[0] = Math.Max(participant.Attributes[0], 5000);
                    participant.Vitals[0] = participant.Side == BattleSide.Ally ? 2000 : Math.Max(participant.Vitals[0], 5000);
                    participant.Attributes[2] = Math.Max(participant.Attributes[2], 999);
                    participant.Vitals[2] = Math.Max(participant.Vitals[2], 999);
                    participant.Attributes[5] = Math.Max(participant.Attributes[5], 5);
                }

                for (int i = 0; i < healingItems.Count; i++)
                {
                    scenario.Items.Add(new BattleItem
                    {
                        Id = healingItems[i].Id,
                        Count = i > offscreenItemIndex ? 1 : 99,
                    });
                }

                foreach (var throwable in throwableItems)
                {
                    scenario.Items.Add(new BattleItem
                    {
                        Id = checked((int)throwable.Id),
                        Count = 10,
                    });
                }

                return scenario;
            }

            void AdvanceUntilWaiting(string actorId)
            {
                for (int tick = 0; tick < 3000 && editor.Battle.WaitingActor != actorId; tick++)
                {
                    if (editor.Battle.WaitingActor is { } other && other != actorId)
                    {
                        Assert.That(editor.Battle.Submit(other, BattleAction.Defend), Is.True);
                    }

                    editor.Battle.Step();
                }

                Assert.That(editor.Battle.WaitingActor, Is.EqualTo(actorId));
            }

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            FieldInfo hitControlsField = typeof(BattleHudView).GetField("_hitControls", flags);
            FieldInfo listScrollField = typeof(BattleHudView).GetField("_listScroll", flags);
            FieldInfo scrollFocusField = typeof(BattleHudView).GetField("_scrollFocus", flags);
            Assert.That(hitControlsField, Is.Not.Null);
            Assert.That(listScrollField, Is.Not.Null);
            Assert.That(scrollFocusField, Is.Not.Null);

            List<(string Id, Rect Rect)> HitControls(BattleHudView view) =>
                (List<(string Id, Rect Rect)>)hitControlsField.GetValue(view);
            Vector2 ListScroll(BattleHudView view) => (Vector2)listScrollField.GetValue(view);

            void AssertRowVisiblyRegistered(BattleHudView view, string controlId, string message)
            {
                List<(string Id, Rect Rect)> controls = HitControls(view);
                Assert.That(controls.Any(control => control.Id == controlId), Is.True, message);
                Rect rowRect = controls.Single(control => control.Id == controlId).Rect;
                Assert.That(rowRect.height, Is.GreaterThan(0f), message);
            }

            BattleScenario scenario1 = CreateScenario();
            string ally1Id = scenario1.Participants[0].InstanceId;
            editor.StartBattle(scenario1);
            editor.Preview.Audio.Muted = editor.Preview.Effects.Muted = true;
            editor.Battle.SetAutomatic(BattleSide.Ally, false);
            editor.Battle.SetAutomatic(BattleSide.Enemy, false);
            Assert.That(editor.Battle.WaitingActor, Is.EqualTo(ally1Id));

            using var canvas = new Canvas(editor)
            {
                Area = new Rect(40, 70, 800, 600),
                SafeInsets = new Vector4(13, 9, 17, 11),
                Touch = true,
                DrawWorld = true,
            };

            canvas.Paint();
            Assert.That(canvas.View.Presenter.Controller, Is.EqualTo(ally1Id));

            // 1. Items: navigate to an off-screen Recovery row, verify scroll reveal on reopen even after manual scroll away + same saved focus ID.
            canvas.View.TakeNavigationInput(editor.Battle);
            canvas.View.Presenter.Open(Battle.Presentation.BattleHudPage.Items);
            var recoveryRows = canvas.View.Presenter.Abilities();
            Assert.That(recoveryRows.Count, Is.EqualTo(healingItems.Count));
            string targetItemControl = recoveryRows[offscreenItemIndex].ControlId;
            for (int step = 0; step < recoveryRows.Count; step++)
            {
                Assert.That(canvas.View.SendIntent(new Battle.Presentation.BattleHudIntent(
                    Battle.Presentation.BattleHudIntentKind.Navigate,
                    direction: Battle.Presentation.BattleHudDirection.Down)), Is.True);
                if (canvas.View.Presenter.FocusedId == targetItemControl)
                    break;
            }
            Assert.That(canvas.View.Presenter.FocusedId, Is.EqualTo(targetItemControl));
            canvas.Paint();
            Assert.That(ListScroll(canvas.View).y, Is.GreaterThan(0f),
                "Off-screen item navigation must scroll the list down.");
            AssertRowVisiblyRegistered(canvas.View, targetItemControl,
                "Off-screen focused item must be drawn and registered inside the visible list slice.");

            // Simulate scrolling back to the top without changing focus, then Back + Open(Items) without an intermediate paint.
            listScrollField.SetValue(canvas.View, Vector2.zero);
            Assert.That(scrollFocusField.GetValue(canvas.View), Is.EqualTo(targetItemControl));
            canvas.View.Presenter.Back();
            canvas.View.Presenter.Open(Battle.Presentation.BattleHudPage.Items);
            canvas.Paint();
            Assert.That(canvas.View.Presenter.FocusedId, Is.EqualTo(targetItemControl));
            Assert.That(ListScroll(canvas.View).y, Is.GreaterThan(0f),
                "Reopening Items with the same saved focus ID must reset _scrollFocus and scroll the remembered row into view.");
            AssertRowVisiblyRegistered(canvas.View, targetItemControl,
                "Remembered off-screen item row must be visibly drawn and hittable after reopening.");
            AssertPreparedPointers(canvas.View, editor.Battle, editor.Preview, ally1Id);
            canvas.Capture("F18", "items-restored-touch-800x600");

            // 2. Touch activate an Attack (Category 1) item without prior FocusNavigation -> Back -> Reopen restores Category 1 & that row.
            canvas.View.Presenter.SetCategory(1);
            canvas.Paint();
            var attackItemRows = canvas.View.Presenter.Abilities();
            int usableAttackIndex = -1;
            for (int i = attackItemRows.Count - 1; i >= 0; i--)
            {
                if (attackItemRows[i].Denied == null)
                {
                    usableAttackIndex = i;
                    break;
                }
            }
            Assert.That(usableAttackIndex, Is.GreaterThanOrEqualTo(0));
            string tappedAttackItem = attackItemRows[usableAttackIndex].ControlId;
            var standardViewport = new BattleHudViewport(canvas.Area, canvas.SafeInsets);
            Rect attackItemRect = HitControls(canvas.View).Single(control => control.Id == tappedAttackItem).Rect;
            Vector2 attackItemPoint = standardViewport.ToViewport(attackItemRect.center);
            Assert.That(canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerDown, 301, attackItemPoint), Is.True);
            Assert.That(canvas.View.SendPointer(Battle.Presentation.BattleHudIntentKind.PointerUp, 301, attackItemPoint), Is.True);
            Assert.That(canvas.View.Presenter.Page, Is.EqualTo(Battle.Presentation.BattleHudPage.Targets));
            canvas.View.Presenter.Back();
            canvas.View.Presenter.Back();
            canvas.Paint();
            canvas.View.Presenter.Open(Battle.Presentation.BattleHudPage.Items);
            canvas.Paint();
            Assert.That(canvas.View.Presenter.Category, Is.EqualTo(1));
            Assert.That(canvas.View.Presenter.FocusedId, Is.EqualTo(tappedAttackItem));
            AssertRowVisiblyRegistered(canvas.View, tappedAttackItem,
                "Touch-activated Attack item must be restored visibly on Items reopen.");

            // 3. Consume count-1 Recovery item -> next turn Items reopen falls back safely to first enabled Recovery row.
            canvas.View.Presenter.SetCategory(0);
            Battle.Presentation.BattleHudAbility depletableRow = canvas.View.Presenter.Abilities()
                .LastOrDefault(row => row.Denied == null && row.Count == 1);
            Assert.That(depletableRow, Is.Not.Null, "Expected an enabled count-1 healing item for depletion testing.");
            int depletableItemId = depletableRow.Definition.Id;
            string depletableItemControl = depletableRow.ControlId;
            Assert.That(canvas.View.Presenter.ChooseAbility(depletableItemId), Is.True);
            Assert.That(canvas.View.Presenter.Submit(), Is.True);
            AdvanceUntilWaiting(ally1Id);
            canvas.Paint();
            canvas.View.Presenter.Open(Battle.Presentation.BattleHudPage.Items);
            canvas.Paint();
            Assert.That(canvas.View.Presenter.Abilities().Any(row => row.Definition.Id == depletableItemId), Is.False,
                "Consumed count-1 item must be removed from the list.");
            string firstEnabledRecovery = canvas.View.Presenter.Abilities().First(row => row.Denied == null).ControlId;
            Assert.That(canvas.View.Presenter.FocusedId, Is.EqualTo(firstEnabledRecovery));
            Assert.That(canvas.View.Presenter.FocusedId, Is.Not.EqualTo(depletableItemControl));
            AssertRowVisiblyRegistered(canvas.View, firstEnabledRecovery,
                "Depleted item fallback must visibly display the first enabled Recovery item.");
            canvas.View.Presenter.Back();

            // 4. Magic & Skills: pick a concrete spell in the richest Magic category (and a concrete Skill), then cross into Battle 2.
            canvas.View.TakeNavigationInput(editor.Battle);
            canvas.View.Presenter.Open(Battle.Presentation.BattleHudPage.Magic);
            int bestMagicCategory = 0;
            int bestMagicCount = -1;
            for (int category = 0; category < 6; category++)
            {
                canvas.View.Presenter.SetCategory(category);
                int count = canvas.View.Presenter.Abilities().Count;
                if (count > bestMagicCount || count == bestMagicCount && category > 0 && bestMagicCategory == 0)
                {
                    bestMagicCount = count;
                    bestMagicCategory = category;
                }
            }
            Assert.That(bestMagicCount, Is.GreaterThanOrEqualTo(2),
                "Expected at least two real mastered spells in a magic category.");
            canvas.View.Presenter.SetCategory(bestMagicCategory);
            var magicRows = canvas.View.Presenter.Abilities();
            int targetMagicIndex = magicRows.Count - 1;
            for (int i = magicRows.Count - 1; i >= 0; i--)
            {
                if (magicRows[i].Definition.Costs.Any(cost => cost.Resource == 2 && cost.Value > 0))
                {
                    targetMagicIndex = i;
                    break;
                }
            }
            string targetMagicControl = magicRows[targetMagicIndex].ControlId;
            for (int step = 0; step < magicRows.Count; step++)
            {
                Assert.That(canvas.View.SendIntent(new Battle.Presentation.BattleHudIntent(
                    Battle.Presentation.BattleHudIntentKind.Navigate,
                    direction: Battle.Presentation.BattleHudDirection.Down)), Is.True);
                if (canvas.View.Presenter.FocusedId == targetMagicControl)
                    break;
            }
            Assert.That(canvas.View.Presenter.FocusedId, Is.EqualTo(targetMagicControl));
            canvas.View.Presenter.Back();

            canvas.View.Presenter.Open(Battle.Presentation.BattleHudPage.Skills);
            var skillRows = canvas.View.Presenter.Abilities();
            Assert.That(skillRows.Count, Is.GreaterThanOrEqualTo(2),
                "Expected at least two real mastered skills for actor 101.");
            int targetSkillIndex = skillRows.Count - 1;
            string targetSkillControl = skillRows[targetSkillIndex].ControlId;
            for (int step = 0; step < skillRows.Count; step++)
            {
                Assert.That(canvas.View.SendIntent(new Battle.Presentation.BattleHudIntent(
                    Battle.Presentation.BattleHudIntentKind.Navigate,
                    direction: Battle.Presentation.BattleHudDirection.Down)), Is.True);
                if (canvas.View.Presenter.FocusedId == targetSkillControl)
                    break;
            }
            Assert.That(canvas.View.Presenter.FocusedId, Is.EqualTo(targetSkillControl));
            canvas.View.Presenter.Back();

            Battle.Presentation.BattleHudMenuMemory crossBattleMemory = canvas.View.Presenter.CaptureMenuMemory();
            Assert.That(crossBattleMemory.AbilityRows.Keys.Any(key => key.Page == Battle.Presentation.BattleHudPage.Items), Is.False);

            // 5. Battle 2: restore cross-battle memory, verify Magic + Skills rows visibly scroll & render, and Items reset.
            BattleScenario scenario2 = CreateScenario();
            string battle2Ally1Id = scenario2.Participants[0].InstanceId;
            Assert.That(battle2Ally1Id, Is.EqualTo(ally1Id));
            editor.StartBattle(scenario2);
            editor.Preview.Audio.Muted = editor.Preview.Effects.Muted = true;
            editor.Battle.SetAutomatic(BattleSide.Ally, false);
            editor.Battle.SetAutomatic(BattleSide.Enemy, false);
            canvas.View.BindBattle(editor.Battle, editor.Data, editor.Preview, null, null);
            canvas.View.Presenter.RestoreMenuMemory(crossBattleMemory);

            canvas.View.Presenter.Open(Battle.Presentation.BattleHudPage.Items);
            canvas.Paint();
            Assert.That(canvas.View.Presenter.Category, Is.EqualTo(0), "New battle must reset Items category.");
            Assert.That(ListScroll(canvas.View).y, Is.EqualTo(0f), "New battle must start Items at top.");
            canvas.View.Presenter.Back();

            canvas.Touch = false;
            canvas.Area = new Rect(40, 70, 800, 600);
            canvas.View.Presenter.Open(Battle.Presentation.BattleHudPage.Magic);
            canvas.Paint();
            Assert.That(canvas.View.Presenter.Category, Is.EqualTo(bestMagicCategory));
            Assert.That(canvas.View.Presenter.FocusedId, Is.EqualTo(targetMagicControl));
            Rect magicListBounds = BattleHudText.ListBounds(Battle.Presentation.BattleHudPage.Magic, pal3A);
            int visibleMagicRows = Mathf.FloorToInt((magicListBounds.height - 2) / 19f);
            if (targetMagicIndex >= visibleMagicRows)
                Assert.That(ListScroll(canvas.View).y, Is.GreaterThan(0f), "Cross-battle restored off-screen spell must scroll into view.");
            AssertRowVisiblyRegistered(canvas.View, targetMagicControl,
                "Cross-battle restored Magic row must be visibly drawn and hittable.");
            AssertPreparedPointers(canvas.View, editor.Battle, editor.Preview, battle2Ally1Id);
            canvas.Capture("F18", "magic-restored-800x600");

            canvas.Touch = true;
            canvas.Area = new Rect(20, 40, 1280, 720);
            canvas.Paint();
            AssertRowVisiblyRegistered(canvas.View, targetMagicControl,
                "Cross-battle restored Magic row must remain visible in wide 1280x720 touch layout.");
            AssertPreparedPointers(canvas.View, editor.Battle, editor.Preview, battle2Ally1Id);
            canvas.Capture("F18", "magic-restored-1280x720");

            // Drain MP to 0 via session ChangeResource so HUD state stamp invalidates cleanly:
            // disabled-but-present remembered spell remains highlighted & visibly scrolled into view.
            var byId = (IDictionary)typeof(BattleSession).GetField("_byId", flags).GetValue(editor.Battle);
            object liveAlly = byId[battle2Ally1Id];
            MethodInfo changeResource = typeof(BattleSession).GetMethod("ChangeResource", flags);
            Assert.That(changeResource, Is.Not.Null);
            changeResource.Invoke(editor.Battle, new object[] { liveAlly, 2, -999, null, 0L, "drain mp", false });
            canvas.View.Presenter.Back();
            canvas.View.Presenter.Open(Battle.Presentation.BattleHudPage.Magic);
            canvas.Paint();
            Assert.That(canvas.View.Presenter.FocusedId, Is.EqualTo(targetMagicControl),
                "Remembered spell with insufficient MP must stay highlighted.");
            Battle.Presentation.BattleHudAbility disabledSpellRow = canvas.View.Presenter.Abilities()
                .Single(row => row.ControlId == targetMagicControl);
            if (disabledSpellRow.Definition.Costs.Any(cost => cost.Resource == 2 && cost.Value > 0))
            {
                Assert.That(disabledSpellRow.Denied, Is.Not.Null);
                Assert.That(canvas.View.SendIntent(new Battle.Presentation.BattleHudIntent(Battle.Presentation.BattleHudIntentKind.Confirm)), Is.False);
                Assert.That(canvas.View.Presenter.Page, Is.EqualTo(Battle.Presentation.BattleHudPage.Magic));
            }
            AssertRowVisiblyRegistered(canvas.View, targetMagicControl,
                "Disabled remembered spell must still be visibly revealed.");
            canvas.View.Presenter.Back();

            canvas.Touch = false;
            canvas.Area = new Rect(40, 70, 800, 600);
            canvas.View.Presenter.Open(Battle.Presentation.BattleHudPage.Skills);
            canvas.Paint();
            Assert.That(canvas.View.Presenter.FocusedId, Is.EqualTo(targetSkillControl));
            Rect skillListBounds = BattleHudText.ListBounds(Battle.Presentation.BattleHudPage.Skills, pal3A);
            int visibleSkillRows = Mathf.FloorToInt((skillListBounds.height - 2) / 19f);
            if (targetSkillIndex >= visibleSkillRows)
                Assert.That(ListScroll(canvas.View).y, Is.GreaterThan(0f), "Cross-battle restored off-screen skill must scroll into view.");
            AssertRowVisiblyRegistered(canvas.View, targetSkillControl,
                "Cross-battle restored Skill row must be visibly drawn and hittable.");
            AssertPreparedPointers(canvas.View, editor.Battle, editor.Preview, battle2Ally1Id);
            canvas.Capture("F18", "skills-restored-800x600");

            canvas.View.Release();
            LogAssert.NoUnexpectedReceived();
        }
    }
}
