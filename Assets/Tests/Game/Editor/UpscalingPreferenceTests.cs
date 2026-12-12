// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using Core.Utilities;
    using NUnit.Framework;
    using Settings;

    public sealed class UpscalingPreferenceTests
    {
        [TestCase(.75f, 4)]
        [TestCase(.25f, 0)]
        public void LegacySettingsKeepTheirScaleAndAntialiasingAcrossReload(float scale, int samples)
        {
            var store = new InMemoryKeyValueStore();
            store.Set(nameof(GameSettings.ResolutionScale), scale);
            store.Set(nameof(GameSettings.AntiAliasing), samples);
            for (int i = 0; i < 2; i++)
            {
                using var settings = new GameSettings(store);
                settings.InitOrLoadSettings();
                Assert.That(settings.Upscaling, Is.EqualTo(UpscalingMethod.Basic));
                Assert.That(settings.UpscalingQuality, Is.EqualTo(UpscalingQuality.Custom));
                Assert.That(settings.ResolutionScale, Is.EqualTo(scale));
                Assert.That(settings.AntiAliasing, Is.EqualTo(samples));
                settings.SaveSettings();
            }
        }

        [Test]
        public void OlderMobileInstallWithImplicitRenderDefaultsKeepsOrdinaryScaling()
        {
            var store = new InMemoryKeyValueStore();
            store.Set(nameof(GameSettings.ToonRendering), true);
            using var settings = new GameSettings(store);
            settings.InitOrLoadSettings();
            Assert.That(settings.Upscaling, Is.EqualTo(UpscalingMethod.Basic));
            Assert.That(settings.UpscalingQuality, Is.EqualTo(UpscalingQuality.Custom));
            Assert.That(settings.ResolutionScale, Is.EqualTo(.75f));
        }

        [Test]
        public void NewPreferencesAndHiddenVoiceCapabilityPersistWithoutOverwritingCustomScale()
        {
            var store = new InMemoryKeyValueStore();
            using (var settings = new GameSettings(store))
            {
                settings.InitOrLoadSettings();
                Assert.That(settings.Upscaling, Is.EqualTo(UpscalingMethod.Automatic));
                Assert.That(settings.UpscalingQuality, Is.EqualTo(UpscalingQuality.Quality));
                settings.ResolutionScale = .8f;
                settings.Upscaling = UpscalingMethod.Native;
                settings.AntiAliasing = 4;
                settings.IsVoiceOverEnabled = true;
                settings.InputPrompts = InputPromptStyle.Gamepad;
                settings.SaveSettings();
            }
            using var restored = new GameSettings(store);
            restored.InitOrLoadSettings();
            Assert.That(restored.Upscaling, Is.EqualTo(UpscalingMethod.Native));
            Assert.That(restored.ResolutionScale, Is.EqualTo(.8f));
            Assert.That(restored.AntiAliasing, Is.EqualTo(4));
            Assert.That(restored.IsVoiceOverEnabled, Is.True);
            Assert.That(restored.InputPrompts, Is.EqualTo(InputPromptStyle.Gamepad));
        }

        [Test]
        public void MissingHardwareFallsBackWithoutTreatingAnExplicitNativeChoiceAsAutomatic()
        {
            var available = new[] { UpscalingMethod.MetalFXSpatial, UpscalingMethod.FSR1 };
            Assert.That(UpscalingPolicy.Resolve(UpscalingMethod.DLSS, available), Is.EqualTo(UpscalingMethod.FSR1));
            Assert.That(UpscalingPolicy.Resolve(UpscalingMethod.Native, available), Is.EqualTo(UpscalingMethod.Native));
            Assert.That(UpscalingPolicy.Resolve(UpscalingMethod.Basic, available), Is.EqualTo(UpscalingMethod.Basic));
            Assert.That(UpscalingPolicy.IsTemporal(UpscalingMethod.MetalFXSpatial), Is.False);
            Assert.That(UpscalingPolicy.IsTemporal(UpscalingMethod.MetalFXTemporal), Is.True);
        }

        [TestCase(UpscalingPlatform.Desktop, UpscalingMethod.DLSS)]
        [TestCase(UpscalingPlatform.AppleMobile, UpscalingMethod.MetalFXSpatial)]
        [TestCase(UpscalingPlatform.OtherMobile, UpscalingMethod.STP)]
        public void AutomaticSelectionUsesThePlatformPreference(UpscalingPlatform platform, UpscalingMethod expected)
        {
            Assert.That(UpscalingPolicy.Resolve(UpscalingMethod.Automatic, UpscalingPolicy.Methods, platform), Is.EqualTo(expected));
            Assert.That(UpscalingPolicy.Resolve(UpscalingMethod.Native, UpscalingPolicy.Methods, platform), Is.EqualTo(UpscalingMethod.Native));
            Assert.That(UpscalingPolicy.Resolve(UpscalingMethod.MetalFXSpatial, UpscalingPolicy.Methods, platform), Is.EqualTo(UpscalingMethod.MetalFXSpatial));
        }

        [Test]
        public void AppleMobileOnlyUsesTemporalWhenExplicitlySelected()
        {
            var available = new[] { UpscalingMethod.MetalFXTemporal, UpscalingMethod.STP, UpscalingMethod.FSR1 };
            Assert.That(UpscalingPolicy.Resolve(UpscalingMethod.Automatic, available, UpscalingPlatform.AppleMobile),
                Is.EqualTo(UpscalingMethod.Basic));
            Assert.That(UpscalingPolicy.Resolve(UpscalingMethod.MetalFXTemporal, available, UpscalingPlatform.AppleMobile),
                Is.EqualTo(UpscalingMethod.MetalFXTemporal));
            Assert.That(UpscalingPolicy.Resolve(UpscalingMethod.DLSS, new[] { UpscalingMethod.MetalFXSpatial }, UpscalingPlatform.AppleMobile),
                Is.EqualTo(UpscalingMethod.MetalFXSpatial));
        }

        [Test]
        public void DesktopFallbackDescendsThroughFsrThenStp()
        {
            var priority = new[] { UpscalingMethod.DLSS, UpscalingMethod.FSR4, UpscalingMethod.FSR3,
                UpscalingMethod.FSR2, UpscalingMethod.FSR1, UpscalingMethod.STP, UpscalingMethod.Basic };
            for (int start = 0; start < priority.Length; start++)
            {
                var remaining = new UpscalingMethod[priority.Length - start];
                System.Array.Copy(priority, start, remaining, 0, remaining.Length);
                Assert.That(UpscalingPolicy.Resolve(UpscalingMethod.Automatic, remaining), Is.EqualTo(priority[start]));
            }
            Assert.That(UpscalingPolicy.Resolve(UpscalingMethod.Automatic, System.Array.Empty<UpscalingMethod>()), Is.EqualTo(UpscalingMethod.Basic));
            Assert.That(UpscalingPolicy.Resolve(UpscalingMethod.Automatic, new[] { UpscalingMethod.FSR1 }, UpscalingPlatform.OtherMobile), Is.EqualTo(UpscalingMethod.FSR1));
            Assert.That(UpscalingPolicy.Resolve(UpscalingMethod.Automatic, new[] { UpscalingMethod.MetalFXSpatial }, UpscalingPlatform.AppleMobile), Is.EqualTo(UpscalingMethod.MetalFXSpatial));
        }

        [TestCase(UpscalingMethod.Automatic, UpscalingQuality.Quality)]
        [TestCase(UpscalingMethod.Native, UpscalingQuality.Performance)]
        public void ResetDefaultsRemainAutomaticAndQualityAfterRestart(UpscalingMethod method, UpscalingQuality quality)
        {
            var store = new InMemoryKeyValueStore();
            using (var settings = new GameSettings(store))
            {
                settings.InitOrLoadSettings();
                settings.Upscaling = method;
                settings.UpscalingQuality = quality;
                settings.ResolutionScale = .8f;
                settings.MusicVolume = .8f;
                settings.ResetSettings();
                Assert.That(settings.Upscaling, Is.EqualTo(UpscalingMethod.Automatic));
                Assert.That(settings.UpscalingQuality, Is.EqualTo(UpscalingQuality.Quality));
            }
            using var restarted = new GameSettings(store);
            restarted.InitOrLoadSettings();
            Assert.That(restarted.Upscaling, Is.EqualTo(UpscalingMethod.Automatic));
            Assert.That(restarted.UpscalingQuality, Is.EqualTo(UpscalingQuality.Quality));
            Assert.That(restarted.ResolutionScale, Is.EqualTo(.75f));
        }

        [TestCase(.95f, .95f)]
        [TestCase(.96f, 1f)]
        [TestCase(.99f, 1f)]
        [TestCase(1f, 1f)]
        public void CustomScaleMatchesUrpNearNativeResolution(float requested, float expected)
        {
            Assert.That(UpscalingPolicy.Scale(UpscalingMethod.DLSS, UpscalingQuality.Custom, requested), Is.EqualTo(expected));
            Assert.That(UpscalingPolicy.Scale(UpscalingMethod.FSR2, UpscalingQuality.Custom, requested), Is.EqualTo(expected));
        }

        [Test]
        public void InvalidStoredChoicesAndScalesHaveValidFallbacks()
        {
            var store = new InMemoryKeyValueStore();
            store.Set(nameof(GameSettings.Upscaling), (UpscalingMethod)999);
            store.Set(nameof(GameSettings.UpscalingQuality), (UpscalingQuality)999);
            using var settings = new GameSettings(store);
            settings.InitOrLoadSettings();
            Assert.That(settings.Upscaling, Is.EqualTo(UpscalingMethod.Automatic));
            Assert.That(settings.UpscalingQuality, Is.EqualTo(UpscalingQuality.Quality));
            Assert.That(UpscalingPolicy.Scale(UpscalingMethod.Native, UpscalingQuality.Performance, .3f), Is.EqualTo(1));
            Assert.That(UpscalingPolicy.Scale(UpscalingMethod.Basic, UpscalingQuality.Custom, float.NaN), Is.EqualTo(.75f));
        }
    }
}
