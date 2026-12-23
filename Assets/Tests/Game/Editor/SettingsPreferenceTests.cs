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
        public void SpellEffectsDefaultToUltraAndStayOffUntilReset()
        {
            var store = new InMemoryKeyValueStore();
            using (var settings = new GameSettings(store))
            {
                settings.InitOrLoadSettings();
                Assert.That(settings.SpellEffects, Is.EqualTo(EffectQuality.Ultra));
                settings.SpellEffects = EffectQuality.Original;
                settings.SaveSettings();
            }

            using var restarted = new GameSettings(store);
            restarted.InitOrLoadSettings();
            Assert.That(restarted.SpellEffects, Is.EqualTo(EffectQuality.Original));
            restarted.ResetSettings();
            Assert.That(restarted.SpellEffects, Is.EqualTo(EffectQuality.Ultra));
        }

        [TestCase(DepthOfFieldQuality.Light)]
        [TestCase(DepthOfFieldQuality.Enhanced)]
        public void DepthOfFieldDefaultsOffAndSurvivesRestartUntilReset(DepthOfFieldQuality mode)
        {
            var store = new InMemoryKeyValueStore();
            using (var settings = new GameSettings(store))
            {
                settings.InitOrLoadSettings();
                Assert.That(settings.DepthOfField, Is.EqualTo(DepthOfFieldQuality.Off));
                settings.DepthOfField = mode;
                settings.SaveSettings();
            }

            using var restarted = new GameSettings(store);
            restarted.InitOrLoadSettings();
            Assert.That(restarted.DepthOfField, Is.EqualTo(mode));
            restarted.ResetSettings();
            Assert.That(restarted.DepthOfField, Is.EqualTo(DepthOfFieldQuality.Off));
            store.Set(nameof(GameSettings.DepthOfField), (DepthOfFieldQuality)99);
            restarted.InitOrLoadSettings();
            Assert.That(restarted.DepthOfField, Is.EqualTo(DepthOfFieldQuality.Off));
            Assert.That(store.TryGet(nameof(GameSettings.DepthOfField), out DepthOfFieldQuality saved), Is.True);
            Assert.That(saved, Is.EqualTo(DepthOfFieldQuality.Off));
        }

        [Test]
        public void GraphicsModeChangesOnRestartAndRetainsEnhancedPreferences()
        {
            var store = new InMemoryKeyValueStore();
            store.Set(nameof(GameSettings.ToonRendering), false);
            store.Set("ToonCharacterLighting", false);
            store.Set("ToonNightFireLighting", false);
            store.Set("BloomEnabled", false);
            using (var settings = new GameSettings(store))
            {
                settings.InitOrLoadSettings();
                Assert.That(settings.EnhancedGraphicsActive, Is.False);
                settings.DepthOfField = DepthOfFieldQuality.Light;
                Assert.That(settings.DepthOfFieldAvailable, Is.False);
                settings.ToonRendering = true;
                Assert.That(settings.DepthOfFieldAvailable, Is.False);
                settings.ToonContactShadows = false;
                settings.ToonFireShadows = false;
                Assert.That(settings.ToonWaterReflection, Is.True);
                Assert.That(settings.ToonSnow, Is.True);
                Assert.That(settings.ToonSceneDetails, Is.True);
                settings.SaveSettings();
                Assert.That(settings.EnhancedGraphicsActive, Is.False);
            }

            using (var enhanced = new GameSettings(store))
            {
                enhanced.InitOrLoadSettings();
                Assert.That(enhanced.EnhancedGraphicsActive, Is.True);
                Assert.That(enhanced.ToonCharacterLightingStrength, Is.EqualTo(.9f));
                Assert.That(enhanced.DepthOfFieldAvailable, Is.True);
                Assert.That(enhanced.DepthOfField, Is.EqualTo(DepthOfFieldQuality.Light));
                enhanced.ToonRendering = false;
                Assert.That(enhanced.DepthOfFieldAvailable, Is.False);
                enhanced.SaveSettings();
                Assert.That(enhanced.EnhancedGraphicsActive, Is.True);
            }

            using var original = new GameSettings(store);
            original.InitOrLoadSettings();
            Assert.That(original.EnhancedGraphicsActive, Is.False);
            Assert.That(original.DepthOfFieldAvailable, Is.False);
            Assert.That(original.DepthOfField, Is.EqualTo(DepthOfFieldQuality.Light));
            Assert.That(original.ToonWaterReflection, Is.True);
            Assert.That(original.ToonSnow, Is.True);
            Assert.That(original.ToonContactShadows || original.ToonFireShadows, Is.False);
            original.ResetSettings();
            Assert.That(store.TryGet<bool>("BloomEnabled", out _), Is.False);
            Assert.That(original.ToonRendering, Is.True);
            Assert.That(original.EnhancedGraphicsActive, Is.False);
        }

        [TestCase(false, "选择增强版", "当前为原版。重启后将切换到增强版")]
        [TestCase(true, "同范围下靠后的插件优先", "当前为增强版。重启后将切换到原版")]
        public void ScenePackHintTracksActiveModeAndPendingRestart(bool enhanced, string current, string pending)
        {
            var store = new InMemoryKeyValueStore();
            store.Set(nameof(GameSettings.ToonRendering), enhanced);
            using var settings = new GameSettings(store);
            settings.InitOrLoadSettings();
            settings.ToonSceneDetails = true;
            Assert.That(Dev.MainMenu.ScenePackHint(settings, true), Does.Contain(current));

            settings.ToonRendering = !enhanced;
            Assert.That(Dev.MainMenu.ScenePackHint(settings, true), Does.Contain(pending));
            Assert.That(Dev.MainMenu.ScenePackHint(settings, false), Does.Contain("配置读取失败"));
            settings.ToonSceneDetails = false;
            Assert.That(Dev.MainMenu.ScenePackHint(settings, true), Does.Contain("已全局禁用插件"));

            settings.ToonSceneDetails = true;
            settings.ToonRendering = enhanced;
            Assert.That(Dev.MainMenu.ScenePackHint(settings, true), Does.Contain(current));
        }

        [Test]
        public void FireShadowsUseTheSavedBudgetOnlyWhileActive()
        {
            var store = new InMemoryKeyValueStore();
            using (var settings = new GameSettings(store))
            {
                settings.InitOrLoadSettings();
                settings.ToonFireShadowBudget = 4;
                Assert.That(settings.ActiveFireShadowBudget, Is.EqualTo(4));
                settings.ToonFireShadows = false;
                Assert.That(settings.ActiveFireShadowBudget, Is.Zero);
                settings.ToonFireShadows = true;
                settings.ToonFireRangeScale = 0f;
                Assert.That(settings.ActiveFireShadowBudget, Is.Zero);
                settings.ToonFireRangeScale = 1f;
                settings.ToonRendering = false;
                Assert.That(settings.ActiveFireShadowBudget, Is.EqualTo(4));
                settings.SaveSettings();
            }

            using var original = new GameSettings(store);
            original.InitOrLoadSettings();
            Assert.That(original.ToonFireShadowBudget, Is.EqualTo(4));
            Assert.That(original.ActiveFireShadowBudget, Is.Zero);
        }

        [Test]
        public void GamepadVibrationIsOptInAndResetClearsIt()
        {
            var store = new InMemoryKeyValueStore();
            using (var settings = new GameSettings(store))
            {
                settings.InitOrLoadSettings();
                Assert.That(settings.GamepadVibration, Is.False);
                settings.GamepadVibration = true;
                settings.SaveSettings();
            }

            using var reloaded = new GameSettings(store);
            reloaded.InitOrLoadSettings();
            Assert.That(reloaded.GamepadVibration, Is.True);
            reloaded.ResetSettings();
            Assert.That(reloaded.GamepadVibration, Is.False);
        }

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
                    Assert.That(settings.VSyncCount, Is.EqualTo(UnityEngineUtility.IsDesktopDevice() ? 1 : 0));
                    Assert.That(settings.TargetFrameRate, Is.EqualTo(-1));
                    Assert.That(settings.ToonSceneDetails, Is.True);
                    Assert.That(settings.ToonWaterReflection, Is.True);
                    Assert.That(settings.ToonSnow, Is.True);
                    Assert.That(settings.ToonRealtimeShadows && settings.ToonBakedShadows && settings.ToonFireLighting, Is.True);
                    Assert.That(settings.ToonEnvironmentContrast, Is.True);
                    Assert.That(settings.ToonContactShadows && settings.ToonCharacterLightingStrength > 0f &&
                        settings.ToonFireShadows && settings.ToonRendering, Is.True);
                    settings.SaveSettings();
                    Assert.That(store.TryGet(nameof(GameSettings.TargetFrameRate), out int _), Is.False,
                        "First-run default must stay unselected instead of persisting a platform-specific rate.");
                }

                using (var stillDefault = new GameSettings(store))
                {
                    stillDefault.InitOrLoadSettings();
                    Assert.That(stillDefault.TargetFrameRate, Is.EqualTo(-1));

                    Assert.That(stillDefault.IsDebugInfoEnabled, Is.True);
                    Assert.That(stillDefault.IsDebugInfoDetailed, Is.False);
                    stillDefault.IsDebugInfoDetailed = true;
                    stillDefault.IsDebugInfoEnabled = false;
                    stillDefault.CameraRotationSpeed = 1.75f;
                    stillDefault.TargetFrameRate = 240;
                    stillDefault.ToonContactShadows = false;
                    stillDefault.ToonSceneDetails = false;
                    stillDefault.ToonWaterReflection = false;
                    stillDefault.ToonSnow = false;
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
                Assert.That(reloaded.ToonContactShadows, Is.False);
                Assert.That(reloaded.ToonSceneDetails, Is.False);
                Assert.That(reloaded.ToonWaterReflection, Is.False);
                Assert.That(reloaded.ToonSnow, Is.False);
                Assert.That(reloaded.IsVoiceOverEnabled, Is.True, "The reserved voice preference must persist even while its UI is hidden.");
                Assert.That(reloaded.ResolutionScale, Is.EqualTo(.5f));

                reloaded.ResetSettings();
                Assert.That(reloaded.ToonContactShadows, Is.True);
                Assert.That(reloaded.ToonSceneDetails, Is.True);
                Assert.That(reloaded.ToonWaterReflection, Is.True);
                Assert.That(reloaded.ToonSnow, Is.True);
                Assert.That(reloaded.IsDebugInfoEnabled, Is.True);
                Assert.That(reloaded.IsDebugInfoDetailed, Is.False);
                Assert.That(reloaded.CameraRotationSpeed, Is.EqualTo(1));
                Assert.That(reloaded.IsVoiceOverEnabled, Is.False, "Reset must also reset the reserved voice preference.");
                Assert.That(reloaded.TargetFrameRate, Is.EqualTo(-1));
                Assert.That(store.TryGet(nameof(GameSettings.TargetFrameRate), out int _), Is.False);
            }
            finally
            {
                Screen.sleepTimeout = sleep;
                TouchScreenKeyboard.hideInput = hideInput;
            }
        }

        [Test]
        public void ExistingInstallWithoutVSyncKeyUsesTheNewDefaultAndPreservesOtherPreferences()
        {
            int sleep = Screen.sleepTimeout;
            bool hideInput = TouchScreenKeyboard.hideInput;
            try
            {
                var store = new InMemoryKeyValueStore();
                store.Set(nameof(GameSettings.TargetFrameRate), 90);
                store.Set(nameof(GameSettings.ResolutionScale), .5f);
                using var settings = new GameSettings(store);
                settings.InitOrLoadSettings();
                Assert.That(settings.VSyncCount, Is.EqualTo(UnityEngineUtility.IsDesktopDevice() ? 1 : 0));
                Assert.That(settings.TargetFrameRate, Is.EqualTo(90));
                Assert.That(settings.ResolutionScale, Is.EqualTo(.5f));
            }
            finally
            {
                Screen.sleepTimeout = sleep;
                TouchScreenKeyboard.hideInput = hideInput;
            }
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void ExistingExplicitVSyncPreferenceIsNotReplacedByTheNewDefault(int saved)
        {
            int sleep = Screen.sleepTimeout;
            bool hideInput = TouchScreenKeyboard.hideInput;
            try
            {
                var store = new InMemoryKeyValueStore();
                store.Set(nameof(GameSettings.VSyncCount), saved);
                using (var settings = new GameSettings(store))
                {
                    settings.InitOrLoadSettings();
                    settings.SaveSettings();
                }
                using var restored = new GameSettings(store);
                restored.InitOrLoadSettings();
                Assert.That(restored.VSyncCount, Is.EqualTo(saved));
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
