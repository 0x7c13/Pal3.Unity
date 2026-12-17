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
    using NUnit.Framework;
    using Pal3.Tests.EditorSupport;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.TestTools.Constraints;
    using Is = UnityEngine.TestTools.Constraints.Is;

    [Category("LocalGameData")]
    [Category("OffscreenGraphics")]
    public sealed class BattleNumberRenderingTests
    {
        private sealed class Canvas : IDisposable
        {
            public static readonly Vector2 Size = new(1320, 940);
            private readonly OffscreenGui _gui;

            public readonly BattleEditorSession Editor;
            public Rect Area;
            public int Repaints;
            public bool Restored;
            public Color Background = Color.black;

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

            public void Dispose() => _gui.Dispose();

            private void Draw()
            {
                if (Editor?.Battle == null)
                    return;
                EditorGUI.DrawRect(Area, Background);
                Color color = GUI.color;
                Matrix4x4 matrix = GUI.matrix;
                Editor.Preview.DrawBattleNumbers(Editor.Battle, Area, new Vector4(13, 9, 17, 11));
                Restored = GUI.color == color && GUI.matrix == matrix;
                if (Event.current.type == EventType.Repaint)
                    Repaints++;
            }
        }

        [TestCase(0)]
        [TestCase(10)]
        public void MenuFontInOriginalColorIsDrawnAtTheWorldProjectionInAllFourViewports(int resource)
        {
            string root = Environment.GetEnvironmentVariable(BattleData.Variant + "_TEST_DATA_ROOT") ??
                Path.GetFullPath(Path.Combine(Application.dataPath, "../../Game Data", BattleData.Variant));
            if (!Directory.Exists(root))
                Assert.Ignore("Original local data unavailable.");
            using var editor = new BattleEditorSession();
            editor.Load(root, 936);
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
            editor.Preview.View.SetHorizontalCameraOrientation(new Vector3(0, 0, -10), Vector3.forward, Vector3.up, 50);
            editor.Preview.DamageNumberColorMode = BattleDamageNumberColorMode.Original;
            // A published activation is an immutable presentation input. Avoid
            // running AI while independently testing the real IMGUI draw path.
            var events = (List<BattleEvent>)typeof(BattleSession).GetField("_events", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(editor.Battle);
            var number = new BattleEvent();
            void Set(string name, object value) => typeof(BattleEvent).GetProperty(name).SetValue(number, value);
            Set(nameof(BattleEvent.Kind), BattleEventKind.NumberShown);
            Set(nameof(BattleEvent.Target), scenario.Participants[0].InstanceId);
            Set(nameof(BattleEvent.RequestedDelta), -123);
            Set(nameof(BattleEvent.Resource), resource);
            Set(nameof(BattleEvent.DurationSeconds), resource == 10 ? 3f : 2f);
            Set(nameof(BattleEvent.NumberPosition), new BattleMovementPoint(0, 0, 0));
            Set(nameof(BattleEvent.NumberOffset), 16);
            events.Add(number);
            using var canvas = new Canvas(editor);
            foreach (Vector2 size in new[] { new Vector2(1050, 450), new Vector2(800, 600), new Vector2(1200, 600), new Vector2(800, 800) })
            {
                canvas.Area = new Rect(new Vector2(30, 60), size);
                canvas.Paint();
                Assert.That(canvas.Restored, Is.True, "Number drawing must restore the caller's GUI state.");
                Assert.That(editor.Preview.NumberFrames.Single().Text, Is.EqualTo(resource == 10 ? "-123文钱" : "-123"));
                AssertGlyphPixels(canvas, number);
            }
            var atlas = Resources.Load<Texture2D>(BattleNumberAtlas.Path);
            editor.Dispose();
            Assert.That(atlas != null, Is.True, "The shared atlas must survive preview disposal.");
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void RealPhysicalWorkPublishesAndDrawsItsDamageNumber()
        {
            string root = Environment.GetEnvironmentVariable(BattleData.Variant + "_TEST_DATA_ROOT");
            if (!Directory.Exists(root))
                Assert.Ignore("Original local data unavailable.");
            using var editor = new BattleEditorSession();
            editor.Load(root, 936);
            var scenario = new BattleScenario
            {
                Variant = BattleData.Variant,
                Scene = editor.Data.Scenes.First(),
                DataFingerprint = editor.Data.Fingerprint,
                Encounter = BattleEncounter.AllyAmbush
            };
            BattleParticipant ally = editor.Data.CreateParticipant(101, BattleSide.Ally, BattleSlot.Water);
            int enemyId = editor.Data.Database.CombatActorInfos.Keys.First(id => BattleAnimationCatalog.IsBasicEnemy(editor.Data, id));
            BattleParticipant enemy = editor.Data.CreateParticipant(enemyId, BattleSide.Enemy, BattleSlot.Water);
            foreach (BattleParticipant actor in new[] { ally, enemy })
            {
                actor.Attributes = new[] { 5000, 100, 100, 70, 10, 3, 0, 0, 0, 0, 0, 0 };
                actor.Vitals = new[] { 5000, 100, 100 };
                actor.Skills.Clear();
                scenario.Participants.Add(actor);
            }
#if PAL3
            ally.Equipment[0] = 6601;
#endif
            editor.StartBattle(scenario);
            editor.Preview.Audio.Muted = editor.Preview.Effects.Muted = true;
            Assert.That(editor.Battle.Submit(ally.InstanceId, BattleAction.Attack, enemy.InstanceId), Is.True);
            for (int step = 0; step < 500 && !editor.Battle.Events.Any(entry => entry.Kind == BattleEventKind.NumberShown); step++)
                editor.StepBattle();
            BattleEvent number = editor.Battle.Events.Single(entry => entry.Kind == BattleEventKind.NumberShown);
            Assert.That(number.Target, Is.EqualTo(enemy.InstanceId));
            Assert.That(number.RequestedDelta, Is.LessThan(0));
            Assert.That(editor.Battle.Events.Any(entry => entry.Kind == BattleEventKind.Hit && entry.Target == number.Target), Is.True);
            Assert.That(editor.Preview.NumberFrames.Count, Is.EqualTo(1), "Session synchronization must feed the production projection.");
            Vector3 anchor = BattleAnimationCatalog.UnityPosition(number.NumberPosition);
            editor.Preview.View.SetHorizontalCameraOrientation(anchor + new Vector3(0, 0, -10), Vector3.forward, Vector3.up, 50);
            using var canvas = new Canvas(editor);
            canvas.Area = new Rect(30, 60, 800, 600);
            canvas.Paint();
            Assert.That(canvas.Restored, Is.True);
            Assert.That(editor.Preview.DamageNumberColorMode, Is.EqualTo(BattleDamageNumberColorMode.ByTarget));
            AssertImpactPixels(canvas, true, true);
            editor.Preview.DamageNumberColorMode = BattleDamageNumberColorMode.Original;
            canvas.Paint();
            AssertGlyphPixels(canvas, number);
            LogAssert.NoUnexpectedReceived();
        }

        [TestCase(0f, -1234, true, 1)]
        [TestCase(.8f, -1234, false, 1)]
        [TestCase(0f, 0, false, 1)]
        [TestCase(0f, -1234, true, 3)]
        [TestCase(0f, -1234, true, 3, true)]
        [TestCase(.8f, -1234, false, 3)]
        [TestCase(0f, 0, false, 3)]
        [TestCase(.4f, 1234, false, 1)]
        [TestCase(1.1f, 1234, false, 1)]
        public void BothSidesKeepDistinctNumbersAndOnlyFreshDamageEmitsSparks(float age, int value, bool sparks, int hitsPerSide, bool critical = false)
        {
            string root = Environment.GetEnvironmentVariable(BattleData.Variant + "_TEST_DATA_ROOT") ??
                Path.GetFullPath(Path.Combine(Application.dataPath, "../../Game Data", BattleData.Variant));
            if (!Directory.Exists(root))
                Assert.Ignore("Original local data unavailable.");
            using var editor = new BattleEditorSession();
            editor.Load(root, 936);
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
            editor.Preview.View.SetHorizontalCameraOrientation(new Vector3(0, 0, -10), Vector3.forward, Vector3.up, 50);
            var events = (List<BattleEvent>)typeof(BattleSession).GetField("_events", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(editor.Battle);
            for (int i = 0; i < hitsPerSide * 2; i++)
            {
                var number = new BattleEvent();
                void Set(string name, object field) => typeof(BattleEvent).GetProperty(name).SetValue(number, field);
                Set(nameof(BattleEvent.Kind), BattleEventKind.NumberShown);
                Set(nameof(BattleEvent.Target), scenario.Participants[i % 2].InstanceId);
                Set(nameof(BattleEvent.NumberPosition), new BattleMovementPoint(i % 2 == 0 ? 50 : -50, 0, 0));
                Set(nameof(BattleEvent.RequestedDelta), value);
                Set(nameof(BattleEvent.NumberIsRecovery), value > 0);
                Set(nameof(BattleEvent.Critical), critical);
                Set(nameof(BattleEvent.DurationSeconds), 2f);
                Set(nameof(BattleEvent.NumberStartedTime), -age);
                Set(nameof(BattleEvent.NumberOffset), 16);
                events.Add(number);
            }

            using var canvas = new Canvas(editor);
            foreach (Vector2 size in new[] { new Vector2(1050, 450), new Vector2(800, 600), new Vector2(1200, 600), new Vector2(800, 800) })
            {
                canvas.Area = new Rect(new Vector2(30, 60), size);
                foreach (Color background in new[] { Color.black, Color.white })
                {
                    canvas.Background = background;
                    canvas.Paint();
                    Assert.That(canvas.Restored, Is.True);
                    AssertImpactPixels(canvas, sparks, false, hitsPerSide, critical, value > 0 ? age : null);
                    AssertImpactPixels(canvas, sparks, true, hitsPerSide, critical, value > 0 ? age : null);
                }
            }
            if (sparks && hitsPerSide == 3)
                AssertNoRepaintAllocations(editor, events);
            LogAssert.NoUnexpectedReceived();
        }

        private static void AssertNoRepaintAllocations(BattleEditorSession editor, List<BattleEvent> events)
        {
            // Exercise seven hits on one actor alongside MISS, HP, MP, GP and
            // both cost captions. Keep event construction outside the sample.
            BattleEvent hit = events.Last(entry => entry.Kind == BattleEventKind.NumberShown);
            for (int i = 0; i < 4; i++)
                events.Add(hit);
            foreach (int resource in new[] { -1, 0, 1, 2, 10, 16 })
            {
                var caption = new BattleEvent();
                void Set(string name, object value) => typeof(BattleEvent).GetProperty(name).SetValue(caption, value);
                Set(nameof(BattleEvent.Kind), BattleEventKind.NumberShown);
                Set(nameof(BattleEvent.Target), hit.Target);
                Set(nameof(BattleEvent.NumberPosition), hit.NumberPosition);
                Set(nameof(BattleEvent.Resource), Math.Max(0, resource));
                Set(nameof(BattleEvent.NumberIsMiss), resource == -1);
                Set(nameof(BattleEvent.NumberIsRecovery), resource == 0);
                Set(nameof(BattleEvent.NumberStartedTime), -.4f);
                Set(nameof(BattleEvent.RequestedDelta), resource > 2 ? -10 : 123);
                Set(nameof(BattleEvent.DurationSeconds), 2f);
                events.Add(caption);
            }
            Rect area = new(0, 0, 960, 720);
            void Draw() => editor.Preview.DrawBattleNumbers(editor.Battle, area);
            bool measured = false;
            using var gui = new OffscreenGui(() =>
            {
                if (Event.current.type != EventType.Repaint)
                    return;
                Draw();
                Assert.That(() => GC.KeepAlive(new byte[256]), Is.AllocatingGCMemory());
                Assert.That(() =>
                {
                    for (int i = 0; i < 16; i++)
                        Draw();
                }, Is.Not.AllocatingGCMemory());
                measured = true;
            });
            gui.Paint(area.size);
            Assert.That(measured, Is.True);
        }

        private static void AssertImpactPixels(Canvas canvas, bool sparks, bool enemy, int hitsPerSide = 0, bool critical = false, float? healingAge = null)
        {
            RenderTexture buffer = canvas.RenderTarget;
            Vector2 density = new(buffer.width / Canvas.Size.x, buffer.height / Canvas.Size.y);
            Vector2 anchor = canvas.Area.center;
            if (hitsPerSide > 0)
            {
                var target = new BattleMovementPoint(enemy ? -50 : 50, 0, 0);
                Assert.That(canvas.Editor.Preview.View.Project(BattleAnimationCatalog.UnityPosition(target), canvas.Area, out anchor), Is.True);
            }
            Vector2 center = Vector2.Scale(anchor, density);
            float scale = new BattleHudViewport(canvas.Area, new Vector4(13, 9, 17, 11)).Scale;
            int width = Mathf.RoundToInt(160 * scale * density.x);
            int height = Mathf.RoundToInt(220 * scale * density.y);
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            var previous = RenderTexture.active;
            try
            {
                RenderTexture.active = buffer;
                texture.ReadPixels(new Rect(Mathf.Round(center.x - width / 2f), Mathf.Round(buffer.height - center.y - height / 4f),
                    width, height), 0, 0);
                texture.Apply();
                Color32[] pixels = texture.GetPixels32();
                if (healingAge.HasValue)
                {
                    // The green brush fills the middle. The small crosses are
                    // outside the four digits and disappear before the number.
                    int digits = 0, crosses = 0;
                    for (int i = 0; i < pixels.Length; i++)
                    {
                        Color32 pixel = pixels[i];
                        if (pixel.g < 140 || pixel.g - pixel.r < 24 || pixel.g - pixel.b < 12)
                            continue;
                        if (Mathf.Abs(i % width - width / 2) > 42 * scale * density.x)
                            crosses++;
                        else
                            digits++;
                    }
                    Assert.That(digits, Is.GreaterThan(20));
                    Assert.That(crosses > 0, Is.EqualTo(healingAge.Value < 1));
                    return;
                }
                int sparkPixels = 0, inkLeft = width, inkRight = 0, inkBottom = height, inkTop = 0;
                int highlightY = 0, baseY = 0, redCore = 0;
                int highlights = 0, bases = 0;
                // Only mask the flash when present. A zero can extend into that region.
                float labelStart = height / 4 + (sparks ? 29 * scale * density.y : 0);
                for (int y = 0; y < height; y++)
                {
                    int inkPixels = 0;
                    for (int x = 0; x < width; x++)
                    {
                        Color32 pixel = pixels[y * width + x];
                        bool silver = pixel.r >= 155 && pixel.r - pixel.b is >= 8 and <= 56 && pixel.r >= pixel.g;
                        bool fire = pixel.r >= 185 && pixel.r - pixel.g > 72;
                        bool blue = pixel.b >= 155 && pixel.b - pixel.r > 16;
                        if (enemy ? !silver && !fire : !blue)
                            continue;
                        inkPixels++;
                        if (y < labelStart)
                            continue;
                        inkLeft = Math.Min(inkLeft, x);
                        inkRight = Math.Max(inkRight, x);
                        // The tilted brush can have both colors on the same scanline.
                        // Compare the vertical centers of the light and dark strokes.
                        if (fire)
                            redCore++;
                        if (pixel.g > (enemy ? 165 : 155))
                        {
                            highlightY += y;
                            highlights++;
                        }
                        else
                        {
                            baseY += y;
                            bases++;
                        }
                    }
                    if (y < height / 4)
                        sparkPixels += inkPixels;
                    if (inkPixels >= 2 && y >= labelStart)
                    {
                        inkBottom = Math.Min(inkBottom, y);
                        inkTop = y;
                    }
                }
                if (enemy && hitsPerSide > 0)
                    Assert.That(redCore > 0, Is.EqualTo(critical), "Only critical hits have a red core.");
                Assert.That(bases, Is.Positive);
                Assert.That(highlights, Is.Positive);
                if (hitsPerSide > 1)
                {
                    // Overlapping glyphs can put one highlight below another glyph's base.
                    // Bound the whole cluster by the glyph height plus its vertical scatter.
                    Assert.That(inkTop - inkBottom, Is.InRange(12 * scale * density.y, 69 * scale * density.y));
                    Assert.That(inkRight - inkLeft, Is.GreaterThan(18 * scale * density.x));
                }
                else
                {
                    Assert.That((float)highlightY / highlights, Is.GreaterThan((float)baseY / bases), "The light end of each gradient must face up.");
                }
                Assert.That(sparkPixels > 1, Is.EqualTo(sparks), "Only fresh, nonzero damage should flash below the label.");
            }
            finally
            {
                RenderTexture.active = previous;
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        private static void AssertGlyphPixels(Canvas canvas, BattleEvent activation)
        {
            RenderTexture buffer = canvas.RenderTarget;
            Assert.That(buffer, Is.Not.Null);
            Vector2 density = new(buffer.width / Canvas.Size.x, buffer.height / Canvas.Size.y);
            // The independent camera centers the anchor. The first stack raises
            // the glyphs by ten points and the native glyph height is twenty.
            var context = new BattleHudViewport(canvas.Area, new Vector4(13, 9, 17, 11));
            bool money = activation.Resource == 10;
            float elapsed = Math.Max(0, BattleStageScheduler.TimeAt(canvas.Editor.Battle.SimulationTick) - activation.NumberStartedTime);
            int offset = activation.NumberOffset - (money ? 32 : 16);
            int rise = (int)Math.Round(elapsed * 30, MidpointRounding.ToEven);
            int digitsWidth = activation.RequestedDelta.ToString(System.Globalization.CultureInfo.InvariantCulture).Length * 10;
            int width = digitsWidth + (money ? 40 : 0);
            Vector2 start = canvas.Area.center + new Vector2(offset, -10 - rise) * context.Scale;
            Rect expected = new(Vector2.Scale(start, density), Vector2.Scale(new Vector2(width, 20) * context.Scale, density));
            Rect area = new(Vector2.Scale(canvas.Area.position, density), Vector2.Scale(canvas.Area.size, density));
            var texture = new Texture2D(buffer.width, buffer.height, TextureFormat.RGBA32, false);
            RenderTexture previous = RenderTexture.active;
            try
            {
                RenderTexture.active = buffer;
                texture.ReadPixels(new Rect(0, 0, buffer.width, buffer.height), 0, 0);
                texture.Apply();
                Color32[] pixels = texture.GetPixels32();
                int ink = 0, outside = 0, unitInk = 0;
                Rect tolerance = Rect.MinMaxRect(expected.xMin - 2, expected.yMin - 2, expected.xMax + 2, expected.yMax + 2);
                for (int y = Math.Max(0, (int)area.yMin); y < Math.Min(buffer.height, area.yMax); y++)
                    for (int x = Math.Max(0, (int)area.xMin); x < Math.Min(buffer.width, area.xMax); x++)
                    {
                        Color32 pixel = pixels[(buffer.height - 1 - y) * buffer.width + x];
                        if (pixel.b < 140 || pixel.r > 120 || (money ? pixel.g < 140 : pixel.g > 120))
                            continue;
                        ink++;
                        if (money && x >= expected.xMin + digitsWidth * context.Scale * density.x)
                            unitInk++;
                        if (!tolerance.Contains(new Vector2(x, y)))
                            outside++;
                    }
                Assert.That(ink, Is.GreaterThan(20), "The production draw path must render menu font glyph ink.");
                if (money)
                    Assert.That(unitInk, Is.GreaterThan(20), "The Chinese currency suffix must be visible.");
                Assert.That(outside, Is.Zero, "Actual glyph pixels drifted away from the projected cells: " + expected);
            }
            finally
            {
                RenderTexture.active = previous;
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }
    }
}
