// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Reflection;
    using Core.Utilities;
    using Engine.Utilities;
    using NUnit.Framework;
    using Settings;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.UI;

    public sealed class SettingsPreferenceTests
    {
        [Test]
        public void AutomaticCombatDefaultsToManualAndPersistsAnExplicitToggle()
        {
            var store = new InMemoryKeyValueStore();
            using (var settings = new GameSettings(store))
            {
                settings.InitOrLoadSettings();
                Assert.That(settings.IsAutomaticCombatEnabled, Is.False);
                settings.IsAutomaticCombatEnabled = true;
                settings.SaveSettings();
            }
            using var restored = new GameSettings(store);
            restored.InitOrLoadSettings();
            Assert.That(restored.IsAutomaticCombatEnabled, Is.True);
            restored.IsAutomaticCombatEnabled = false;
            restored.SaveSettings();
            using var manual = new GameSettings(store);
            manual.InitOrLoadSettings();
            Assert.That(manual.IsAutomaticCombatEnabled, Is.False);
        }

        [TestCase(false, 120)]
        [TestCase(true, 60)]
        public void AllDevicesOfferTheSameRefreshRateCaps(bool handheld, int expectedDefault)
        {
            Assert.That(DisplayFrameRate.AvailableLimits(), Is.EqualTo(new[] { 30, 60, 90, 120 }));
            Assert.That(DisplayFrameRate.DefaultLimit(handheld), Is.EqualTo(expectedDefault));
        }

        [TestCase(30, false, 30)]
        [TestCase(60, false, 60)]
        [TestCase(90, false, 90)]
        [TestCase(120, false, 120)]
        [TestCase(30, true, 30)]
        [TestCase(60, true, 60)]
        [TestCase(90, true, 90)]
        [TestCase(120, true, 120)]
        [TestCase(240, false, 120)]
        [TestCase(240, true, 120)]
        [TestCase(75, false, 60)]
        [TestCase(-1, false, 120)]
        [TestCase(-1, true, 60)]
        [TestCase(20, false, 20)]
        public void SavedPreferencesUseTheSelectedCapWithoutInspectingTheCurrentDisplay(int requested, bool handheld, int expected) =>
            Assert.That(DisplayFrameRate.SettingsLimit(requested, handheld), Is.EqualTo(expected));

        [TestCase(1, 60, 60.004, 1)]
        [TestCase(1, 120, 120.01, 1)]
        [TestCase(2, 60, 120.01, 2)]
        [TestCase(1, 60, 59.94, 1)]
        [TestCase(1, 30, 60.004, 0)]
        [TestCase(1, 60, 144, 0)]
        [TestCase(1, 120, 144, 0)]
        public void VSyncRoundsNominalRefreshRatesWithoutDroppingCompatibleCaps(int configured, int limit, double refresh, int expected) =>
            Assert.That(DisplayFrameRate.VSyncForLimit(configured, limit, refresh), Is.EqualTo(expected));

        [Test]
        public void FirstRunDefaultsAndExplicitPreferencesSurviveReload()
        {
            int sleep = Screen.sleepTimeout;
            bool hideInput = TouchScreenKeyboard.hideInput;
            try
            {
                var store = new InMemoryKeyValueStore();
                using (var settings = new GameSettings(store))
                {
                    settings.InitOrLoadSettings();
                    Assert.That(settings.IsVoiceOverEnabled, Is.False);
                    Assert.That(settings.IsDebugInfoEnabled, Is.True);
                    Assert.That(settings.IsDebugInfoDetailed, Is.False);
                    Assert.That(settings.CameraRotationSpeed, Is.EqualTo(1));
                    Assert.That(settings.ResolutionScale, Is.EqualTo(.75f));
                    Assert.That(settings.VSyncCount, Is.Zero);
                    Assert.That(settings.TargetFrameRate, Is.EqualTo(-1));
                    Assert.That(settings.ToonContactShadows && settings.ToonCharacterLighting && settings.ToonNightFireBoost &&
                        settings.ToonFireShadows && settings.BloomEnabled && settings.ToonRendering, Is.True);
                    settings.SaveSettings();
                    Assert.That(store.TryGet(nameof(GameSettings.TargetFrameRate), out int _), Is.False,
                        "First-run default must stay unselected instead of persisting a platform-specific rate.");
                }

                using (var stillDefault = new GameSettings(store))
                {
                    stillDefault.InitOrLoadSettings();
                    Assert.That(stillDefault.TargetFrameRate, Is.EqualTo(-1));
                    Assert.That(DisplayFrameRate.SettingsLimit(stillDefault.TargetFrameRate, false), Is.EqualTo(120));
                    Assert.That(DisplayFrameRate.SettingsLimit(stillDefault.TargetFrameRate, true), Is.EqualTo(60));

                    Assert.That(stillDefault.IsDebugInfoEnabled, Is.True);
                    Assert.That(stillDefault.IsDebugInfoDetailed, Is.False);
                    stillDefault.IsDebugInfoDetailed = true;
                    stillDefault.IsDebugInfoEnabled = false;
                    stillDefault.CameraRotationSpeed = 1.75f;
                    stillDefault.TargetFrameRate = 240;
                    stillDefault.BloomEnabled = false;
                    store.Set(nameof(GameSettings.IsVoiceOverEnabled), true);
                    stillDefault.ResolutionScale = .5f;
                    stillDefault.SaveSettings();
                }

                using var reloaded = new GameSettings(store);
                reloaded.InitOrLoadSettings();
                Assert.That(reloaded.IsDebugInfoDetailed, Is.True, "An explicitly saved detailed preference must survive reload.");
                Assert.That(reloaded.IsDebugInfoEnabled, Is.False, "An explicitly disabled overlay must stay disabled.");
                Assert.That(reloaded.CameraRotationSpeed, Is.EqualTo(1.75f));
                Assert.That(reloaded.TargetFrameRate, Is.EqualTo(240));
                Assert.That(DisplayFrameRate.SettingsLimit(reloaded.TargetFrameRate, false), Is.EqualTo(120));
                Assert.That(DisplayFrameRate.SettingsLimit(reloaded.TargetFrameRate, true), Is.EqualTo(120));
                Assert.That(reloaded.BloomEnabled, Is.False);
                Assert.That(reloaded.IsVoiceOverEnabled, Is.False);
                Assert.That(reloaded.ResolutionScale, Is.EqualTo(.5f));

                reloaded.ResetSettings();
                Assert.That(reloaded.IsDebugInfoEnabled, Is.True);
                Assert.That(reloaded.IsDebugInfoDetailed, Is.False);
                Assert.That(reloaded.CameraRotationSpeed, Is.EqualTo(1));
                Assert.That(reloaded.IsVoiceOverEnabled, Is.False);
                Assert.That(reloaded.TargetFrameRate, Is.EqualTo(-1));
                Assert.That(store.TryGet(nameof(GameSettings.TargetFrameRate), out int _), Is.False);
            }
            finally
            {
                Screen.sleepTimeout = sleep;
                TouchScreenKeyboard.hideInput = hideInput;
            }
        }

        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(.49f)]
        [TestCase(2.01f)]
        public void InvalidSavedCameraSpeedsReturnToDefault(float speed)
        {
            int sleep = Screen.sleepTimeout;
            bool hideInput = TouchScreenKeyboard.hideInput;
            try
            {
                var store = new InMemoryKeyValueStore();
                store.Set(nameof(GameSettings.CameraRotationSpeed), speed);
                using var settings = new GameSettings(store);
                settings.InitOrLoadSettings();
                Assert.That(settings.CameraRotationSpeed, Is.EqualTo(1));
                settings.CameraRotationSpeed = speed;
                Assert.That(settings.CameraRotationSpeed, Is.EqualTo(1));
            }
            finally
            {
                Screen.sleepTimeout = sleep;
                TouchScreenKeyboard.hideInput = hideInput;
            }
        }

        [Test]
        public void FrameMissingArtworkFallsBackToPanelColorWithoutWhiteBox()
        {
            var panelObject = new GameObject("MissingArtPanel", typeof(RectTransform));
            try
            {
                RectTransform root = panelObject.GetComponent<RectTransform>();
                root.sizeDelta = new Vector2(200f, 100f);
                NativeMenuSkin.Frame(root, art: null, edge: 18f);

                Image body = root.Find("Panel fill").GetComponent<Image>();
                Assert.That(body.sprite, Is.Null);
                Assert.That(body.color, Is.EqualTo(NativeMenuSkin.PanelColor));
                Assert.That(body.color, Is.Not.EqualTo(Color.white));
                Assert.That(body.enabled, Is.True);
                Assert.That(body.rectTransform.offsetMin, Is.EqualTo(Vector2.zero));
                Assert.That(body.rectTransform.offsetMax, Is.EqualTo(Vector2.zero));

                for (int i = 0; i < 8; i++)
                {
                    Image border = root.Find("Frame " + i).GetComponent<Image>();
                    Assert.That(border.sprite, Is.Null);
                    Assert.That(border.color, Is.EqualTo(Color.clear));
                    Assert.That(border.enabled, Is.False);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(panelObject);
            }
        }

        [Test]
        public void RuntimePipelineAssetSaveGuardSnapshotIncludesRenderScale()
        {
            Type guardType = Type.GetType("Editor.RuntimePipelineAssetSaveGuard, Assembly-CSharp-Editor");
            Assert.That(guardType, Is.Not.Null);
            Type snapshotType = guardType.GetNestedType("Snapshot", BindingFlags.NonPublic);
            Assert.That(snapshotType, Is.Not.Null);
            FieldInfo renderScaleField = snapshotType.GetField("RenderScale", BindingFlags.Public | BindingFlags.Instance);
            Assert.That(renderScaleField, Is.Not.Null);

            object snapshot = Activator.CreateInstance(snapshotType);
            renderScaleField.SetValue(snapshot, 0.75f);
            string json = JsonUtility.ToJson(snapshot);
            object restored = JsonUtility.FromJson(json, snapshotType);
            Assert.That((float)renderScaleField.GetValue(restored), Is.EqualTo(0.75f).Within(0.0001f));
        }
    }
}
