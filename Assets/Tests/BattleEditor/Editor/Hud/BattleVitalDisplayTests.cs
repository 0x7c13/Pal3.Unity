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
    using NUnit.Framework;
    using Pal3.Tests.EditorSupport;
    using ResourceBrowser;
    using UnityEngine;
    using UnityEngine.TestTools.Constraints;
    using Is = UnityEngine.TestTools.Constraints.Is;

    public sealed class BattleVitalDisplayTests
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        [Test, Category("OffscreenGraphics")]
        public void CachedVitalWidthTracksValueAndFontSizeAcrossRepaints()
        {
            var label = new BattleHudCanvas.VitalLabel();
            using var gui = new OffscreenGui(() =>
            {
                if (Event.current.type != EventType.Repaint)
                    return;
                foreach (int size in new[] { 20, 32, 20 })
                {
                    GUIStyle style = BattleHudCanvas.VitalStyle(size);
                    Assert.That(style, Is.SameAs(BattleHudCanvas.VitalStyle(size)));
                    Assert.That(style.fontStyle, Is.EqualTo(FontStyle.Bold));
                    Assert.That(style.clipping, Is.EqualTo(TextClipping.Overflow));
                    Assert.That(BattleHudCanvas.LabelStyle(size, Color.white, tight: true).clipping, Is.EqualTo(TextClipping.Clip));
                    foreach (int value in new[] { 99999, 0, 0, 786, 99999 })
                    {
                        var content = new GUIContent(value.ToString());
                        Assert.That(label.Measure(value, style), Is.EqualTo(style.CalcSize(content).x));
                        Assert.That(label.Content.text, Is.EqualTo(content.text));
                    }
                }
            });
            gui.Paint(new Vector2(360, 100));
            gui.Paint(new Vector2(360, 100));
        }

        [Test]
        public void PixelSpeedDigitsReversalMaximumAndZeroFollowTheNativeProgressControl()
        {
            var p = new VitalProgress();
            p.SetTarget(1000, 1000);
            p.Advance(.1f);
            Assert.That(p.Pixels, Is.EqualTo(10.8f).Within(.00001));
            Assert.That(p.Value, Is.EqualTo(142));
            p.Advance(1f);
            Assert.That(p.Pixels, Is.EqualTo(76f));
            p.SetTarget(0, 1000);
            p.Advance(.1f);
            Assert.That(p.Pixels, Is.EqualTo(65.2f).Within(.00001));
            p.SetTarget(1000, 1000);
            p.Advance(.05f);
            Assert.That(p.Pixels, Is.EqualTo(70.6f).Within(.00002));
            p.SetTarget(2000, 2000);
            Assert.That(p.Pixels, Is.EqualTo(70.6f).Within(.00002));
            Assert.That(p.Value, Is.EqualTo(1858));
            p.Advance(10f);
            Assert.That(p.Value, Is.EqualTo(2000));
            p.SetTarget(0, 0);
            Assert.That(p.Fraction, Is.Zero);
            Assert.That(p.Value, Is.Zero);
            p.Advance(float.NaN);
            p.Advance(-1f);
            Assert.That(p.Pixels, Is.Zero);
            p.SetTarget(50, 100);
            p.Advance(1f);
            Assert.That(p.Value, Is.EqualTo(50));
        }

        [Test]
        public void DigitsUseNearestEvenAndProgressIsIndependentOfRenderFrequency()
        {
            var rounded = new VitalProgress();
            rounded.SetTarget(1, 1);
            rounded.Advance(38f / 108f);
            Assert.That(rounded.Value, Is.Zero, "Native default x87 rounding of .5 is even, not away from zero.");
            rounded.SetTarget(3, 3);
            Assert.That(rounded.Value, Is.EqualTo(2));
            foreach (int hz in new[] { 30, 60, 120 })
            {
                var p = new VitalProgress();
                p.SetTarget(100, 100);
                for (int i = 0; i < hz / 2; i++)
                    p.Advance(1f / hz);
                Assert.That(p.Pixels, Is.EqualTo(54f).Within(.0001));
            }
        }

        [Test]
        public void VitalQueriesMatchLiveSnapshotsWithoutAllocatingPartySnapshots()
        {
            BattleSession battle = Session();
            foreach (var actor in battle.Actors)
            {
                Assert.That(battle.TryGetHudVitals(actor.Id, out var values), Is.True);
                Assert.That(values, Is.EqualTo((actor.Hp, actor.MaxHp, actor.Sp, actor.MaxSp, actor.Mp, actor.MaxMp)));
            }
            Assert.That(battle.TryGetHudVitals(null, out _), Is.False);
            Assert.That(battle.TryGetHudVitals("absent", out _), Is.False);
            var display = new BattleHudVitalDisplay();
            display.Advance(battle, 0f, true);
            display.Advance(battle, .01f, true);
            // Some Unity Mono builds report zero for GC.GetAllocatedBytesForCurrentThread.
            // Calibrate the profiler constraint with a known allocation before relying on it.
            Assert.That(() => GC.KeepAlive(new byte[256]), Is.AllocatingGCMemory());
            Assert.That(() =>
            {
                for (int i = 0; i < 100; i++)
                    display.Advance(battle, .01f, true);
            }, Is.Not.AllocatingGCMemory());
        }

        [Test]
        public void HudClockIsExplicitAndPreservesPixelsAcrossBattlesButResetClearsThem()
        {
            BattleSession battle = Session();
            var display = new BattleHudVitalDisplay();
            display.Advance(battle, 0f, true);
            display.Advance(battle, 1f, true);
            var hp = display.Get("Ally", 0);
            Assert.That(hp.Value, Is.EqualTo(100));
            object live = ((IDictionary)typeof(BattleSession).GetField("_byId", Private).GetValue(battle))["Ally"];
            live.GetType().GetField("Hp", Private).SetValue(live, 0);
            display.Advance(battle, .1f, true);
            Assert.That(battle.Actors.Single(x => x.Id == "Ally").Hp, Is.Zero);
            Assert.That(hp.Value, Is.EqualTo(86), "The real zero HP must already be committed while the display catches up.");
            display.Advance(battle, 100f, false);
            display.Advance(battle, 100f, true);
            Assert.That(hp.Value, Is.EqualTo(86), "Returning from a hidden/movie/focus gap must not catch up wall time.");
            display.Advance(battle, .1f, true);
            Assert.That(hp.Value, Is.EqualTo(72));
            display.Detach(battle);
            BattleSession replacement = Session();
            display.Bind(replacement);
            Assert.That(display.Get("Ally", 0).Pixels, Is.EqualTo(hp.Pixels));
            display.Advance(replacement, 0f, true);
            display.Suspend(battle);
            Assert.That(typeof(BattleHudVitalDisplay).GetField("_visible", Private).GetValue(display), Is.True);
            display.Detach(battle);
            Assert.That(display.Get("Ally", 0), Is.Not.Null, "Destroying an old overlay a second time must not detach its replacement.");
            display.Clear();
            display.Bind(replacement);
            Assert.That(display.Get("Ally", 0).Pixels, Is.Zero);
        }

        [Test]
        public void OtherVariantKeepsImmediateRenderingAndDoesNotReusePal3Panels()
        {
            var display = new BattleHudVitalDisplay();
            display.Advance(Session("PAL3A"), 1f, true);
            Assert.That(display.Get("Ally", 0), Is.Null);
        }

        private static IEnumerable<bool> VitalCardCases()
        {
            yield return false;
#if PAL3
            yield return true;
#endif
        }

        [TestCase(true, false, false, false, true)]
        [TestCase(false, true, false, false, true)]
        [TestCase(false, false, true, true, true)]
        [TestCase(false, false, true, false, false)]
        [TestCase(false, false, false, true, false)]
        public void EditorUiClockMatchesTheActualPlaybackAndRepaintDomain(bool playing, bool replay, bool preview, bool focused, bool expected)
        {
            MethodInfo policy = typeof(BattleEditorWindow).GetMethod("VitalDisplayActive", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(policy, Is.Not.Null);
            Assert.That(policy.Invoke(null, new object[] { playing, replay, preview, focused }), Is.EqualTo(expected));
        }

        [TestCaseSource(nameof(VitalCardCases)), Category("LocalGameData"), Category("OffscreenGraphics")]
        public void RealStateCardUsesTheSameIntermediateProgressForDigitsAndBarsWithoutRepaintAdvancingIt(bool sword)
        {
            string root = Environment.GetEnvironmentVariable(BattleData.Variant + "_TEST_DATA_ROOT");
            Assert.That(Directory.Exists(root), Is.True);
            using var data = new BattleData(root, 936);
            using var resources = new ResourceModelPreview(data.Resources, false);
            var view = new BattleHudView();
            typeof(BattleHudView).GetField("_layout", Private).SetValue(view, new BattleHudLayout(BattleData.Variant));
            var textures = (Dictionary<string, Texture2D>)typeof(BattleHudView).GetField("_spriteTextures", Private).GetValue(view);
            var layout = new BattleHudLayout(BattleData.Variant);
            var names = new List<string> { "state/StatePanel", "state/ProgBar", "state/ProgBar_HP", "state/ProgBar_GP", "state/ProgBar_MP", layout.StateFace(0), layout.StateName(0) };
            if (sword)
            {
                names.Add("state/StatePanel0");
                names.Add("state/swordbar");
            }
            foreach (string name in names)
                textures[name] = resources.GetTexture("basedata.cpk\\ui\\combat\\" + name.Replace('/', '\\') + ".tga");
            BattleSession battle = Session();
            view.AdvanceVitalDisplay(battle, 0f);
            view.AdvanceVitalDisplay(battle, 38f / 108f);
            var animated = (BattleHudVitalDisplay)typeof(BattleHudView).GetField("_vitalDisplay", Private).GetValue(view);
            BattleActorSnapshot actual = battle.Actors.Single(x => x.Id == "Ally");
            BattleActorSnapshot expected = battle.Actors.Single(x => x.Id == "Ally");
            Set(expected, "Hp", 50);
            Set(expected, "Sp", 25);
            Set(expected, "Mp", 15);
            MethodInfo draw = typeof(BattleHudView).GetMethod("DrawStateCard", Private);
            float before = animated.Get("Ally", 0).Pixels;
            Vector2 size = new(660, 190);
            using var gui = new OffscreenGui(() =>
            {
                view.UseVitalDisplay(animated);
                draw.Invoke(view, new object[] { actual, new Vector2(0, 30), sword, 1f, false });
                view.UseVitalDisplay(new BattleHudVitalDisplay());
                draw.Invoke(view, new object[] { expected, new Vector2(220, 30), sword, 1f, false });
                draw.Invoke(view, new object[] { actual, new Vector2(440, 30), sword, 1f, false });
                view.UseVitalDisplay(animated);
            });
            gui.Paint(size);
            gui.Paint(size);
            Assert.That(animated.Get("Ally", 0).Pixels, Is.EqualTo(before));
            RenderTexture old = RenderTexture.active;
            var image = new Texture2D(gui.RenderTarget.width, gui.RenderTarget.height, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = gui.RenderTarget;
                image.ReadPixels(new Rect(0, 0, image.width, image.height), 0, 0);
                image.Apply();
                float difference = 0, fullDifference = 0, actualInk = 0, referenceInk = 0;
                for (int y = 0; y < 112; y++)
                    for (int x = 0; x < 214; x++)
                    {
                        Color a = image.GetPixelBilinear((x + .5f) / size.x, 1f - (y + 30.5f) / size.y);
                        Color b = image.GetPixelBilinear((x + 220.5f) / size.x, 1f - (y + 30.5f) / size.y);
                        Color full = image.GetPixelBilinear((x + 440.5f) / size.x, 1f - (y + 30.5f) / size.y);
                        difference += Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b);
                        fullDifference += Mathf.Abs(a.r - full.r) + Mathf.Abs(a.g - full.g) + Mathf.Abs(a.b - full.b);
                        actualInk += a.r + a.g + a.b;
                        referenceInk += b.r + b.g + b.b;
                    }
                Assert.That(actualInk, Is.GreaterThan(20f), "The actual GPU card must contain rendered pixels.");
                Assert.That(referenceInk, Is.GreaterThan(20f), "The independent half-value card must contain rendered pixels.");
                Assert.That(fullDifference, Is.GreaterThan(10f), "The same full snapshot must actually look different, otherwise the bar/number oracle is vacuous.");
                Assert.That(difference, Is.LessThan(.1f), "At half progress, the real state card must match 50/25/15, not the actual 100/50/30 snapshot.");
                string output = Environment.GetEnvironmentVariable("PAL3_TEST_ARTIFACTS");
                if (!string.IsNullOrEmpty(output))
                {
                    Directory.CreateDirectory(output);
                    File.WriteAllBytes(Path.Combine(output, BattleData.Variant + "-53-intermediate-card-" + (sword ? "sword" : "regular") + ".png"), image.EncodeToPNG());
                }
            }
            finally
            {
                RenderTexture.active = old;
                UnityEngine.Object.DestroyImmediate(image);
                view.Release();
            }
        }

        private static void Set(object target, string name, object value) => target.GetType().GetProperty(name, Private).SetValue(target, value);

        private static BattleSession Session(string variant = "PAL3")
        {
            BattleScenario scenario = BattleSessionTests.Scenario();
            scenario.Variant = variant;
            scenario.Participants[0].ActorId = 101;
            scenario.Participants[0].Vitals = new[] { 100, 50, 30 };
            return new BattleSession(new BattleSetup(scenario), new BattleSessionTests.Catalog());
        }
    }
}
