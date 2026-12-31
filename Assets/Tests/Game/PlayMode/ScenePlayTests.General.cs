// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Linq;
    using Core.Command.SceCommands;
    using Command.Extensions;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Data;
    using Engine.Services;
    using NUnit.Framework;
    using Scene;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;
    using DisplayStyle = UnityEngine.UIElements.DisplayStyle;

    public sealed partial class ScenePlayTests : PlayTestBase
    {
#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator ToggleSwitchRestoresItsPersistedAnimationPoseAfterAnEvenToggleCount()
        {
            yield return BootAndEnter();
            var resources = Get<GameResourceProvider>();
            var states = Get<SceneStateManager>();
            var scene = resources.GetGameResourceFile<Core.DataReader.Scn.ScnFile>(FileConstants.GetScnFileVirtualPath("m11", "4"));
            var info = scene.ObjectInfos.First(entry => entry.Id == 9);
            Assert.That(info.Type, Is.EqualTo(SceneObjectType.ToggleSwitch));
            info.SwitchState = 0;
            states.Execute(new SceneSaveGlobalObjectAnimationCompletedCommand(scene.SceneInfo.CityName, scene.SceneInfo.SceneName, info.Id, true));
            var toggle = new Scene.SceneObjects.ToggleSwitchObject(info, scene.SceneInfo);
            try
            {
                toggle.Activate(resources, Core.Primitives.Color.White);
                var renderer = (Rendering.Renderer.CvdModelRenderer)Call(toggle, "GetCvdModelRenderer");
                Assert.That(renderer.GetDefaultAnimationDuration(), Is.GreaterThan(0));
                Assert.That(renderer.GetCurrentAnimationTime(), Is.EqualTo(renderer.GetDefaultAnimationDuration()).Within(.001f));
            }
            finally
            {
                toggle.Deactivate();
                states.Execute(new ResetGameStateCommand());
            }
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalWeatherTransitionsAndSaveLoadPreserveWeatherState()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var progressAndFiles = new WeatherCheckpointIsolation();
            using var world = new LegacyCheckpointWorldScope();
            using var clockIsolation = new ScreenEffectClockIsolation();
            var effects = Get<Effect.PostProcessing.PostProcessManager>();
            var scripts = Get<ScriptManager>();
#if PAL3
            Pal3.Instance.Execute(new SceneLoadCommand("q15", "q15"));
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "Snow Ridge setup");
            Assert.That(effects.IsSnowActive, Is.True, "The town has snowfall even without a script trigger");
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 236, 23));
            yield return null;
            ScreenEffectsPlayTests.CaptureCamera(UnityEngine.Camera.main, "snow-ridge-town");
            Assert.That(scripts.AddScript(2051), Is.True);
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "original Snow Ridge to Icewind Valley transition");
            Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("m22", "1"), Is.True);
            Assert.That(effects.IsSnowActive, Is.True, "Icewind Valley retains its own weather after script 2051");
            var pCamera = UnityEngine.Camera.main;
            var nativeSnow = pCamera.GetComponent<Rendering.ScreenEffects.Pal3ScreenEffects>().ParticleSnow;
            Assert.That(nativeSnow, Is.Not.Null);
            yield return Wait(() => nativeSnow.AliveCount > 100, "Icewind has an active snow field");
            Func<bool> pause = GameTimeProvider.Instance.PauseRequested;
            try
            {
                GameTimeProvider.Instance.PauseRequested = () => true;
                Color32[] snowPixels = null, clearPixels = null;
                yield return ScreenEffectsPlayTests.CaptureCameraAfterFrames(pCamera, "icewind-valley-native-snow", pixels => snowPixels = pixels);
                Pal3.Instance.Execute(new EffectShowSnowCommand(0));
                Assert.That(effects.IsSnowActive, Is.True);
                pCamera.GetComponent<Rendering.ScreenEffects.Pal3ScreenEffects>().Snow = false;
                yield return ScreenEffectsPlayTests.CaptureCameraAfterFrames(pCamera, "icewind-valley-clear", pixels => clearPixels = pixels);
                Assert.That(snowPixels.Where((pixel, i) => pixel.r > clearPixels[i].r + 10).Count(), Is.GreaterThan(100),
                    "The snow field must affect a normal Icewind Valley render.");
            }
            finally
            {
                GameTimeProvider.Instance.PauseRequested = pause;
            }
            Pal3.Instance.Execute(new SceneLoadCommand("m22", "4"));
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "Icewind Valley setup");
            Assert.That(scripts.AddScript(105), Is.True);
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "Icewind Valley entrance");
            Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("m22", "5"), Is.True);
            Assert.That(effects.IsSnowActive, Is.True, "The outdoor entrance stays snowy despite the legacy off command.");
            Assert.That(scripts.AddScript(106), Is.True);
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "return to Icewind Valley west");
            Assert.That(effects.IsSnowActive, Is.True);
            Pal3.Instance.Execute(new SceneLoadCommand("q01", "b"));
#elif PAL3A
            Pal3.Instance.Execute(new SceneLoadCommand("q02", "hs"));
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "snowy Mount Shu setup");
            var camera = UnityEngine.Camera.main;
            Assert.That(camera.GetComponent<Rendering.ScreenEffects.Pal3ScreenEffects>().Snow, Is.True);
            yield return null;
            var snowPixels = ScreenEffectsPlayTests.CaptureCamera(camera, "mount-shu-snow");
            Pal3.Instance.Execute(new EffectShowSnowCommand(0));
            Assert.That(effects.IsSnowActive, Is.True);
            camera.GetComponent<Rendering.ScreenEffects.Pal3ScreenEffects>().Snow = false;
            var clearPixels = ScreenEffectsPlayTests.CaptureCamera(camera, "mount-shu-clear");
            Assert.That(snowPixels.Where((pixel, i) => pixel.r > clearPixels[i].r + 10).Count(), Is.GreaterThan(100));
            Pal3.Instance.Execute(new SceneLoadCommand("q01", "n04"));
#endif
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "clear-weather setup");
            var activeCamera = UnityEngine.Camera.main;
            Assert.That(activeCamera.GetComponent<Rendering.ScreenEffects.Pal3ScreenEffects>().Snow, Is.False);
            Pal3.Instance.Execute(new EffectShowSnowCommand(1));
            Pal3.Instance.Execute(new SceneEnableRainCommand(1));
            Pal3.Instance.Execute(new EffectSetScreenEffectCommand(1));
            var saves = Get<SaveManager>();
            var layer = Get<SceneManager>().GetCurrentScene().GetTilemap().GetLayer(0);
            int spawn = Array.FindIndex(layer.Tiles, tile => tile.IsWalkable());
            Assert.That(spawn, Is.GreaterThanOrEqualTo(0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, spawn % layer.Width, spawn / layer.Width));
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            Assert.That(saves.SaveGameStateToSlot(3), Is.True);
            Assert.That(saves.TryLoadSlot(3, saves.GetSlotCardData(3).Revision, () => { }, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring, "restore weather from the actual save slot");
            Assert.That(effects.IsRainActive, Is.True);
            Assert.That(effects.IsSnowActive, Is.False);
            Assert.That(effects.GetCurrentAppliedEffectMode(), Is.EqualTo(1));
            Pal3.Instance.Execute(new ResetGameStateCommand());
            Assert.That(effects.IsRainActive, Is.False);
            Assert.That(activeCamera.GetComponent<Rendering.ScreenEffects.Pal3ScreenEffects>().Snow, Is.False);
            Assert.That(effects.GetCurrentAppliedEffectMode(), Is.EqualTo(-1));
            Assert.That(activeCamera.GetComponent<Rendering.ScreenEffects.Pal3ScreenEffects>().ParticleSnow.AliveCount, Is.Zero);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ScreenFadesAndShakeRespondToTheirScriptCommands()
        {
            yield return BootAndEnter();
            var camera = Get<global::Pal3.Game.Camera.CameraManager>();
            var curtain = (UnityEngine.UIElements.VisualElement)Field(camera, "_curtainImage");
            var scenes = Get<SceneManager>();
            var scene = scenes.GetCurrentScene();
            foreach (bool white in new[] { false, true })
            {
                if (white)
                    Pal3.Instance.Execute(new CameraFadeOutWhiteCommand());
                else
                    Pal3.Instance.Execute(new CameraFadeOutCommand());
                yield return Wait(() => Mathf.Approximately(curtain.style.backgroundColor.value.a, 1f), "fade out");
                Color cover = curtain.style.backgroundColor.value;
                Assert.That(cover.r, Is.EqualTo(white ? 1f : 0f));

                scenes.SuspendOverworldForBattle(scene);
                try
                {
                    yield return null;
                    Assert.That(curtain.resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                }
                finally
                {
                    scenes.ResumeOverworldAfterBattle(scene, restoreScene: true);
                }

                yield return null;
                Assert.That(curtain.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(curtain.style.backgroundColor.value, Is.EqualTo(cover));
                if (white)
                    Pal3.Instance.Execute(new CameraFadeInWhiteCommand());
                else
                    Pal3.Instance.Execute(new CameraFadeInCommand());
                yield return Wait(() => curtain.style.backgroundColor.value.a < .01f, "fade in");
            }
            Vector3 before = camera.GetCameraTransform().Position;
            Pal3.Instance.Execute(new CameraShakeEffectCommand(.2f, 20f));
            bool moved = false;
            float deadline = Time.realtimeSinceStartup + .5f;
            while (Time.realtimeSinceStartup < deadline)
            {
                moved |= (camera.GetCameraTransform().Position - before).sqrMagnitude > .00001f;
                yield return null;
            }
            Assert.That(moved, Is.True, "Shake command changes the camera position during its duration");
            Assert.That(Field(camera, "_cameraPositionBeforeShake"), Is.Null, "Shake completes without retaining a displacement");
        }
    }
}
