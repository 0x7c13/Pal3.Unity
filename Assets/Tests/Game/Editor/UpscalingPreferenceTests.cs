// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using Core.Utilities;
    using NUnit.Framework;
    using Settings;
    using UnityEngine;

    public sealed class UpscalingPreferenceTests
    {
        [TestCase(UpscalingMethod.Basic, UpscalingMethod.Basic)]
        [TestCase(UpscalingMethod.DLSS, UpscalingMethod.DLSS)]
        [TestCase(UpscalingMethod.Native, UpscalingMethod.Basic)]
        public void ExplicitScaleActivatesCustomEvenWhenTheValueIsUnchanged(UpscalingMethod method, UpscalingMethod expected)
        {
            using var settings = new GameSettings(new InMemoryKeyValueStore(), "", "", RuntimePlatform.WindowsPlayer);
            settings.InitOrLoadSettings();
            settings.Upscaling = method;
            settings.ResolutionScale = .5f;
            Assert.That(settings.UpscalingQuality, Is.EqualTo(UpscalingQuality.Quality));
            settings.SetCustomResolutionScale(.5f);
            Assert.That(settings.Upscaling, Is.EqualTo(expected));
            Assert.That(settings.UpscalingQuality, Is.EqualTo(UpscalingQuality.Custom));
            Assert.That(UpscalingPolicy.Scale(settings.Upscaling, settings.UpscalingQuality, settings.ResolutionScale), Is.EqualTo(.5f));
        }

        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(.09f)]
        [TestCase(1.1f)]
        public void InvalidScaleCommandKeepsTheCurrentPreset(float value)
        {
            using var settings = new GameSettings(new InMemoryKeyValueStore(), "", "", RuntimePlatform.WindowsPlayer);
            settings.InitOrLoadSettings();
            settings.Upscaling = UpscalingMethod.Native;
            settings.SetCustomResolutionScale(value);
            Assert.That(settings.Upscaling, Is.EqualTo(UpscalingMethod.Native));
            Assert.That(settings.UpscalingQuality, Is.EqualTo(UpscalingQuality.Quality));
            Assert.That(settings.ResolutionScale, Is.EqualTo(.75f));
        }

        [Test]
        public void CameraCutsResetOnlyTheNextRenderedFrame()
        {
            var history = new UpscalingController.CameraHistory();
            Assert.That(history.BeginRender(Vector3.zero, Quaternion.identity, 1), Is.True);
            Assert.That(history.BeginRender(Vector3.zero, Quaternion.identity, 1), Is.False);

            // A follow-camera snap can be smaller than the generic cut threshold.
            var snap = Vector3.forward * 7.5f;
            history.Invalidate();
            history.Invalidate();
            Assert.That(history.BeginRender(snap, Quaternion.identity, 1), Is.True);
            Assert.That(history.BeginRender(snap, Quaternion.identity, 1), Is.False);
            var jump = snap + Vector3.right * 9f;
            Assert.That(history.BeginRender(jump, Quaternion.identity, 1), Is.True);
            Assert.That(history.BeginRender(jump, Quaternion.identity, 1), Is.False);

            Quaternion rotation = Quaternion.Euler(0, 60, 0);
            Assert.That(history.BeginRender(jump, rotation, 1), Is.True);
            Assert.That(history.BeginRender(jump + Vector3.right, rotation, 1), Is.False);
        }

        [Test]
        public void OnlyTheCameraThatMissedAFrameResetsOnResume()
        {
            var battle = new UpscalingController.CameraHistory();
            var world = new UpscalingController.CameraHistory();
            bool BeginBattle(int frame) => battle.BeginRender(Vector3.zero, Quaternion.identity, frame);
            bool BeginWorld(int frame) => world.BeginRender(Vector3.zero, Quaternion.identity, frame);

            Assert.That(BeginBattle(10), Is.True);
            Assert.That(BeginWorld(10), Is.True);
            Assert.That(BeginWorld(11), Is.False);
            Assert.That(BeginBattle(12), Is.True);
            Assert.That(BeginBattle(12), Is.False);
            Assert.That(BeginWorld(12), Is.False);
            Assert.That(BeginBattle(13), Is.False);
            Assert.That(BeginBattle(16), Is.True);
            Assert.That(BeginBattle(17), Is.False);
        }

        [Test]
        public void WorldAndBattleResetRequestsSurviveIndependentIdlePeriods()
        {
            var world = new UpscalingController.CameraHistory();
            var battle = new UpscalingController.CameraHistory();
            world.BeginRender(Vector3.zero, Quaternion.identity, 1);
            battle.BeginRender(Vector3.zero, Quaternion.identity, 1);
            world.Invalidate();
            Assert.That(battle.BeginRender(Vector3.zero, Quaternion.identity, 1), Is.False);
            Assert.That(world.BeginRender(Vector3.zero, Quaternion.identity, 1), Is.True);
            Assert.That(world.BeginRender(Vector3.zero, Quaternion.identity, 1), Is.False);
        }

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
                Assert.That(settings.Upscaling, Is.EqualTo(UpscalingMethod.Basic));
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
        public void FormerAutomaticPreferenceMigratesToBasicWithoutChangingQualityOrScale()
        {
            var store = new InMemoryKeyValueStore();
            const UpscalingMethod formerAutomatic = (UpscalingMethod)0;
            store.Set(nameof(GameSettings.Upscaling), formerAutomatic);
            store.Set(nameof(GameSettings.UpscalingQuality), UpscalingQuality.Custom);
            store.Set(nameof(GameSettings.ResolutionScale), .8f);
            CollectionAssert.DoesNotContain(UpscalingPolicy.Methods, formerAutomatic);
            using var settings = new GameSettings(store);
            settings.InitOrLoadSettings();
            Assert.That(settings.Upscaling, Is.EqualTo(UpscalingMethod.Basic));
            Assert.That(settings.UpscalingQuality, Is.EqualTo(UpscalingQuality.Custom));
            Assert.That(settings.ResolutionScale, Is.EqualTo(.8f));
            Assert.That(store.TryGet(nameof(GameSettings.Upscaling), out UpscalingMethod saved), Is.True);
            Assert.That(saved, Is.EqualTo(UpscalingMethod.Basic));
        }

        [TestCase(UpscalingMethod.MetalFXTemporal)]
        [TestCase(UpscalingMethod.MetalFXSpatial)]
        public void IosMigratesMetalFXToBasicAndKeepsThePlayersScale(UpscalingMethod method)
        {
            var store = new InMemoryKeyValueStore();
            store.Set(nameof(GameSettings.Upscaling), method);
            store.Set(nameof(GameSettings.UpscalingQuality), UpscalingQuality.Custom);
            store.Set(nameof(GameSettings.ResolutionScale), .8f);
            using (var settings = new GameSettings(store, "", "", RuntimePlatform.IPhonePlayer))
            {
                settings.InitOrLoadSettings();
                Assert.That(settings.AllowsUpscalingMethod(method), Is.False);
                Assert.That(settings.Upscaling, Is.EqualTo(UpscalingMethod.Basic));
                Assert.That(store.TryGet(nameof(GameSettings.Upscaling), out UpscalingMethod saved), Is.True);
                Assert.That(saved, Is.EqualTo(UpscalingMethod.Basic));
                settings.Upscaling = UpscalingMethod.FSR1;
                Assert.That(settings.Upscaling, Is.EqualTo(UpscalingMethod.FSR1));
                settings.Upscaling = method;
                Assert.That(settings.Upscaling, Is.EqualTo(UpscalingMethod.Basic));
                settings.SaveSettings();
            }
            using var restarted = new GameSettings(store, "", "", RuntimePlatform.IPhonePlayer);
            restarted.InitOrLoadSettings();
            Assert.That(restarted.Upscaling, Is.EqualTo(UpscalingMethod.Basic));
            Assert.That(restarted.UpscalingQuality, Is.EqualTo(UpscalingQuality.Custom));
            Assert.That(restarted.ResolutionScale, Is.EqualTo(.8f));
        }

        [TestCase(UpscalingMethod.MetalFXTemporal)]
        [TestCase(UpscalingMethod.MetalFXSpatial)]
        public void MacKeepsMetalFXPreferences(UpscalingMethod method)
        {
            var store = new InMemoryKeyValueStore();
            store.Set(nameof(GameSettings.Upscaling), method);
            using var settings = new GameSettings(store, "", "", RuntimePlatform.OSXPlayer);
            settings.InitOrLoadSettings();
            Assert.That(settings.AllowsUpscalingMethod(method), Is.True);
            Assert.That(settings.Upscaling, Is.EqualTo(method));
        }

        [TestCase(1, UpscalingMethod.Native)]
        [TestCase(2, UpscalingMethod.Basic)]
        [TestCase(3, UpscalingMethod.MetalFXTemporal)]
        [TestCase(4, UpscalingMethod.MetalFXSpatial)]
        [TestCase(5, UpscalingMethod.STP)]
        [TestCase(6, UpscalingMethod.FSR1)]
        [TestCase(7, UpscalingMethod.DLSS)]
        [TestCase(8, UpscalingMethod.FSR2)]
        [TestCase(9, UpscalingMethod.FSR3)]
        [TestCase(10, UpscalingMethod.FSR4)]
        public void ExplicitPreferencesKeepTheirSavedIds(int id, UpscalingMethod expected)
        {
            var store = new InMemoryKeyValueStore();
            store.Set(nameof(GameSettings.Upscaling), (UpscalingMethod)id);
            using var settings = new GameSettings(store);
            settings.InitOrLoadSettings();
            Assert.That(settings.Upscaling, Is.EqualTo(expected));
            Assert.That(UpscalingPolicy.Resolve(settings.Upscaling, new[] { expected }), Is.EqualTo(expected));
        }

        [Test]
        public void MissingHardwareFallsBackToBasicEvenWhenOtherUpscalersAreAvailable()
        {
            var available = new[] { UpscalingMethod.MetalFXSpatial, UpscalingMethod.FSR1 };
            Assert.That(UpscalingPolicy.Resolve(UpscalingMethod.DLSS, available), Is.EqualTo(UpscalingMethod.Basic));
            Assert.That(UpscalingPolicy.Resolve(UpscalingMethod.Native, available), Is.EqualTo(UpscalingMethod.Native));
            Assert.That(UpscalingPolicy.Resolve(UpscalingMethod.Basic, available), Is.EqualTo(UpscalingMethod.Basic));
            Assert.That(UpscalingPolicy.IsTemporal(UpscalingMethod.MetalFXSpatial), Is.False);
            Assert.That(UpscalingPolicy.IsTemporal(UpscalingMethod.MetalFXTemporal), Is.True);
        }

        [TestCase(UpscalingMethod.Basic, UpscalingQuality.Quality)]
        [TestCase(UpscalingMethod.Native, UpscalingQuality.Performance)]
        public void ResetDefaultsRemainBasicAndQualityAfterRestart(UpscalingMethod method, UpscalingQuality quality)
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
                Assert.That(settings.Upscaling, Is.EqualTo(UpscalingMethod.Basic));
                Assert.That(settings.UpscalingQuality, Is.EqualTo(UpscalingQuality.Quality));
            }
            using var restarted = new GameSettings(store);
            restarted.InitOrLoadSettings();
            Assert.That(restarted.Upscaling, Is.EqualTo(UpscalingMethod.Basic));
            Assert.That(restarted.UpscalingQuality, Is.EqualTo(UpscalingQuality.Quality));
            Assert.That(restarted.ResolutionScale, Is.EqualTo(.75f));
        }

        [TestCase(.05f, .1f)]
        [TestCase(.1f, .1f)]
        [TestCase(.95f, .95f)]
        [TestCase(.96f, 1f)]
        [TestCase(.99f, 1f)]
        [TestCase(1f, 1f)]
        public void CustomScaleMatchesUrpLimits(float requested, float expected)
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
            Assert.That(settings.Upscaling, Is.EqualTo(UpscalingMethod.Basic));
            Assert.That(settings.UpscalingQuality, Is.EqualTo(UpscalingQuality.Quality));
            Assert.That(UpscalingPolicy.Scale(UpscalingMethod.Native, UpscalingQuality.Performance, .3f), Is.EqualTo(1));
            Assert.That(UpscalingPolicy.Scale(UpscalingMethod.Basic, UpscalingQuality.Custom, float.NaN), Is.EqualTo(.75f));
        }
    }
}
