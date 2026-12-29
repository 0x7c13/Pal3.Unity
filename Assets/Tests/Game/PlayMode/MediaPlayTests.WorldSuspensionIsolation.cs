// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Linq;
    using Audio;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Data;
    using Effect.PostProcessing;
    using Effect.Runtime;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using Engine.Services;
    using NUnit.Framework;
    using Rendering.ScreenEffects;
    using Scene;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;
    using Object = UnityEngine.Object;

    public sealed partial class MediaPlayTests : PlayTestBase
    {
#if PAL3A
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator PcmStopInvalidatesColdLoopAndAllowsImmediateWarmReplay()
        {
            yield return BootAndEnter();
            const string name = "WD523";
            var audio = Get<AudioManager>();
            var resources = Get<GameResourceProvider>();
            var cache = (IDictionary)Field(resources, "_audioClipCache");
            string key = resources.GetSfxFilePath(name).ToLower();
            var previous = (AudioClip)cache[key];
            cache.Remove(key);
            try
            {
                // This stereo clip needs five reads, so neither cold loop can bind this frame.
                audio.Execute(new PlaySfxCommand(name, 0));
                audio.Execute(new PlaySfxCommand(name, 0));
                var owners = (IDictionary)Field(audio, "_cameraSfx");
                var pending = ((System.Threading.CancellationTokenSource)owners[name]).Token;
                audio.Execute(new PlaySfxCommand("wd523", -1));
                audio.Execute(new PlaySfxCommand(name, 1));
                Assert.That(pending.IsCancellationRequested, Is.True);
                yield return Wait(() => FindActive2DLoopAudioSource(audio, name) != null, "cold one-shot binds");
                AudioSource oneShot = FindActive2DLoopAudioSource(audio, name);
                Assert.That(oneShot.loop, Is.False);
                Assert.That(oneShot.clip, Is.Null);

                audio.Execute(new PlaySfxCommand(name, -1));
                audio.Execute(new PlaySfxCommand(name, 0));
                yield return null;
                yield return Wait(() => FindActive2DLoopAudioSource(audio, name) != null, "warm replay survives deferred destruction");
                AudioSource loop = FindActive2DLoopAudioSource(audio, name);
                Assert.That(loop, Is.Not.SameAs(oneShot));
                Assert.That(loop.loop, Is.True);
                Assert.That(loop.clip, Is.SameAs(cache[key]));
            }
            finally
            {
                audio.Execute(new PlaySfxCommand(name, -1));
                if (previous != null)
                {
                    Object.Destroy((AudioClip)cache[key]);
                    cache[key] = previous;
                }
            }
        }
#endif

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator WorldEffectsAndPortalFreezeClockRenderersAndSoundsWhileSuspendedWithoutPausingStandaloneOrManual()
        {
            yield return BootAndEnter();
            var resources = Get<GameResourceProvider>();
            var scenes = Get<SceneManager>();
            var states = Get<GameStateManager>();
            GameScene scene = scenes.GetCurrentScene();
            IGameEntity sceneRoot = scenes.GetSceneRootGameEntity();
            IGameEntity container = GameEntityFactory.Create("QA world effect suspension", sceneRoot, worldPositionStays: false);
            var standaloneRoot = new GameObject("QA standalone auto effect");
            var manualRoot = new GameObject("QA manual battle effect");
            IDisposable portalHandle = null;
            IDisposable loopHandle = null;
            EffectPlayer standalone = null;
            EffectPlayer manual = null;
            Func<bool> previousHold = states.HoldsCombatState;
            float previousCaptureDelta = Time.captureDeltaTime;
            try
            {
                Time.captureDeltaTime = 1f / 30f;

                portalHandle = resources.Effects.AttachPortal(container);
                loopHandle = resources.Effects.Attach(175, container);
                Assert.That(resources.Effects.Play(254, container, Vector3.zero), Is.True);

                PortalEffectPlayer worldPortal = ((GameObject)container.NativeObject).GetComponentInChildren<PortalEffectPlayer>(true);
                EffectPlayer[] worldPlayers = ((GameObject)container.NativeObject).GetComponentsInChildren<EffectPlayer>(true);
                Assert.That(worldPortal, Is.Not.Null);
                Assert.That(worldPlayers.Length, Is.EqualTo(2));
                EffectPlayer worldLoop = worldPlayers.Single(player => player.Loop);
                EffectPlayer worldOneShot = worldPlayers.Single(player => !player.Loop);

                int worldSounds = 0;
                Action<string> originalSound = (Action<string>)Field(worldOneShot, "_sound");
                typeof(EffectPlayer).GetField("_sound", Members).SetValue(worldOneShot, (Action<string>)(name =>
                {
                    worldSounds++;
                    originalSound?.Invoke(name);
                }));

                standalone = standaloneRoot.AddComponent<EffectPlayer>();
                standalone.AutoAdvance = true;
                standalone.Loop = true;
                standalone.Initialize(resources.EffectResources, 175, seed: 77);

                manual = manualRoot.AddComponent<EffectPlayer>();
                manual.AutoAdvance = false;
                manual.Loop = true;
                manual.Initialize(resources.EffectResources, 175, seed: 88);

                for (int frame = 0; frame < 4; frame++)
                {
                    yield return null;
                }

                Assert.That(worldPortal.CurrentTime, Is.GreaterThan(0f));
                Assert.That(worldLoop.Time, Is.GreaterThan(0f));
                Assert.That(worldOneShot.Time, Is.GreaterThan(0f));
                Assert.That(standalone.Time, Is.GreaterThan(0f));
                Assert.That(((GameObject)container.NativeObject).GetComponentsInChildren<Renderer>(true).Any(r => r.enabled), Is.True);

                states.HoldsCombatState = () => true;
                Assert.That(states.TryGoToState(GameState.Combat), Is.True);
                scenes.SuspendOverworldForBattle(scene);

                Assert.That(GameTimeProvider.Instance.IsPaused, Is.False,
                    "Combat must not globally pause GameTimeProvider.");

                float frozenPortalTime = worldPortal.CurrentTime;
                float frozenLoopTime = worldLoop.Time;
                float frozenOneShotTime = worldOneShot.Time;
                int soundsBeforeSuspend = worldSounds;
                float standaloneBeforeSuspend = standalone.Time;
                float manualBeforeSuspend = manual.Time;

                for (int frame = 0; frame < 10; frame++)
                {
                    yield return null;
                    Renderer[] worldRenderers = ((GameObject)container.NativeObject).GetComponentsInChildren<Renderer>(true);
                    Assert.That(worldRenderers.All(r => !r.enabled), Is.True,
                        "Suspended world effects and portals must not re-enable their renderers during battle.");
                    Assert.That(worldPortal.CurrentTime, Is.EqualTo(frozenPortalTime));
                    Assert.That(worldLoop.Time, Is.EqualTo(frozenLoopTime));
                    Assert.That(worldOneShot != null && worldOneShot.IsAlive, Is.True);
                    Assert.That(worldOneShot.Time, Is.EqualTo(frozenOneShotTime));
                    Assert.That(worldSounds, Is.EqualTo(soundsBeforeSuspend));
                }

                Assert.That(standalone.Time, Is.GreaterThan(standaloneBeforeSuspend + 0.15f),
                    "Standalone auto-advancing previews must not be paused by overworld battle suspension.");
                manual.AdvanceFrame(0.05f);
                Assert.That(manual.Time, Is.GreaterThan(manualBeforeSuspend + 0.04f),
                    "Manual battle/editor effect clocks must keep working while overworld is suspended.");

                scenes.ResumeOverworldAfterBattle(scene, restoreScene: true);
                states.HoldsCombatState = () => false;
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);

                yield return null;

                Assert.That(worldPortal.CurrentTime, Is.GreaterThan(frozenPortalTime));
                Assert.That(worldPortal.CurrentTime - frozenPortalTime, Is.LessThan(0.1f),
                    "Resuming world portal must not catch up elapsed battle time.");
                Assert.That(worldLoop.Time, Is.GreaterThan(frozenLoopTime));
                Assert.That(worldLoop.Time - frozenLoopTime, Is.LessThan(0.1f),
                    "Resuming world effect must not catch up elapsed battle time.");
                Assert.That(worldOneShot.Time, Is.GreaterThan(frozenOneShotTime));
                Assert.That(worldOneShot.Time - frozenOneShotTime, Is.LessThan(0.1f),
                    "Resuming one-shot world effect must preserve remaining lifetime without catch-up.");
                Assert.That(worldPortal.GetComponentsInChildren<Renderer>(true).All(r => r.enabled), Is.True);
                AssertQaAudioMuted();
            }
            finally
            {
                Time.captureDeltaTime = previousCaptureDelta;
                scenes.ResumeOverworldAfterBattle(scene, restoreScene: true);
                states.HoldsCombatState = () => false;
                states.TryGoToState(GameState.Gameplay);
                states.HoldsCombatState = previousHold;
                portalHandle?.Dispose();
                loopHandle?.Dispose();
                standalone?.Dispose();
                manual?.Dispose();
                if (standaloneRoot != null)
                {
                    Object.Destroy(standaloneRoot);
                }

                if (manualRoot != null)
                {
                    Object.Destroy(manualRoot);
                }

                if (!container.IsNullOrDisposed())
                {
                    container.Destroy();
                }
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator RainSuspendsRenderAndSimulationInCombatAndVideoWithoutClobberingAuthoredFlag()
        {
            yield return BootAndEnter();
            var postProcess = Get<PostProcessManager>();
            var scenes = Get<SceneManager>();
            var states = Get<GameStateManager>();
            GameScene scene = scenes.GetCurrentScene();
            var rainRoot = (GameObject)Field(postProcess, "_rain");
            RainRenderer rain = rainRoot.GetComponent<RainRenderer>();
            Func<bool> previousHold = states.HoldsCombatState;
            float previousCaptureDelta = Time.captureDeltaTime;
            try
            {
                Time.captureDeltaTime = 1f / 30f;

                Pal3.Instance.Execute(new SceneEnableRainCommand(1));
                for (int frame = 0; frame < 8; frame++)
                {
                    yield return null;
                }

                Assert.That(postProcess.IsRainActive, Is.True);
                Assert.That(rain.IsRendererEnabled, Is.True);
                float[] lifeBeforeCombat = ((float[])Field(rain, "_life")).ToArray();
                Vector3[] verticesBeforeCombat = ((Vector3[])Field(rain, "_vertices")).ToArray();
                Assert.That(lifeBeforeCombat.Any(life => life > 0f), Is.True);

                states.HoldsCombatState = () => true;
                scenes.SuspendOverworldForBattle(scene);
                Assert.That(states.TryGoToState(GameState.Combat), Is.True);

                Assert.That(postProcess.IsRainActive, Is.True,
                    "Combat suspension must not clobber the authored SceneEnableRain flag.");
                Assert.That(rain.IsRendererEnabled, Is.False);

                for (int frame = 0; frame < 6; frame++)
                {
                    yield return null;
                    Assert.That(rain.IsRendererEnabled, Is.False);
                    Assert.That((float[])Field(rain, "_life"), Is.EqualTo(lifeBeforeCombat));
                    Assert.That((Vector3[])Field(rain, "_vertices"), Is.EqualTo(verticesBeforeCombat));
                }

                scenes.ResumeOverworldAfterBattle(scene, restoreScene: true);
                states.HoldsCombatState = () => false;
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);

                Assert.That(postProcess.IsRainActive, Is.True);
                Assert.That(rain.IsRendererEnabled, Is.True);

                for (int frame = 0; frame < 4; frame++)
                {
                    yield return null;
                }

                float[] lifeAfterCombat = ((float[])Field(rain, "_life")).ToArray();
                Assert.That(lifeAfterCombat, Is.Not.EqualTo(lifeBeforeCombat),
                    "Rain simulation must resume after battle.");

                Assert.That(states.TryGoToState(GameState.VideoPlaying), Is.True);
                Assert.That(postProcess.IsRainActive, Is.True,
                    "Video playback must not clobber the authored SceneEnableRain flag.");
                Assert.That(rain.IsRendererEnabled, Is.False);
                float[] lifeBeforeVideo = ((float[])Field(rain, "_life")).ToArray();

                for (int frame = 0; frame < 6; frame++)
                {
                    yield return null;
                    Assert.That(rain.IsRendererEnabled, Is.False);
                    Assert.That((float[])Field(rain, "_life"), Is.EqualTo(lifeBeforeVideo));
                }

                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
                Assert.That(postProcess.IsRainActive, Is.True);
                Assert.That(rain.IsRendererEnabled, Is.True);
                AssertQaAudioMuted();
            }
            finally
            {
                Time.captureDeltaTime = previousCaptureDelta;
                scenes.ResumeOverworldAfterBattle(scene, restoreScene: true);
                states.HoldsCombatState = () => false;
                states.TryGoToState(GameState.Gameplay);
                states.HoldsCombatState = previousHold;
                Pal3.Instance.Execute(new SceneEnableRainCommand(0));
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator World3DAnd2DLoopSfxMuteAcrossCombatGameOverAndVideoPreserveUserMute()
        {
            yield return BootAndEnter();
            var audio = Get<AudioManager>();
            var scenes = Get<SceneManager>();
            var states = Get<GameStateManager>();
            GameScene scene = scenes.GetCurrentScene();
            IGameEntity sceneRoot = scenes.GetSceneRootGameEntity();
            IGameEntity emitter = GameEntityFactory.Create("QA 3D sfx emitter", sceneRoot, worldPositionStays: false);
            var battleAudioProbeObject = new GameObject("QA unrelated battle audio probe");
            AudioSource battleAudioProbe = battleAudioProbeObject.AddComponent<AudioSource>();
            battleAudioProbe.playOnAwake = false;
            battleAudioProbe.mute = false;
            Func<bool> previousHold = states.HoldsCombatState;
            try
            {
                const string sourceName = "QAWorldLoop3D";
                const string delayedSourceName = "QADelayedLoop3D";
                const string loop2DName = "wa002";

                Pal3.Instance.Execute(new AttachSfxToGameEntityRequest(
                    emitter,
                    "wa001",
                    sourceName,
                    loopCount: -1,
                    volume: 0.4f,
                    startDelayInSeconds: 0f,
                    interval: 0f));
                Pal3.Instance.Execute(new PlaySfxCommand(loop2DName, 0));

                AudioSource world3D = null;
                yield return Wait(() =>
                {
                    world3D = emitter.FindChild(sourceName)?.GetComponent<AudioSource>();
                    return world3D != null && world3D.clip != null;
                }, "real 3D scene loop binds its clip");

                AudioSource world2D = null;
                yield return Wait(() =>
                {
                    world2D = FindActive2DLoopAudioSource(audio, loop2DName);
                    return world2D != null && world2D.clip != null;
                }, "real 2D loop binds its clip");

                Assert.That(world3D.mute, Is.False);
                Assert.That(world2D.mute, Is.False);
                Assert.That(battleAudioProbe.mute, Is.False);

                states.HoldsCombatState = () => true;
                scenes.SuspendOverworldForBattle(scene);
                audio.BeginBattleMusic(hasSeparateTrack: true, replacesScriptMusic: false);
                Assert.That(states.TryGoToState(GameState.Combat), Is.True);

                Assert.That(world3D.mute, Is.True);
                Assert.That(world2D.mute, Is.True);
                Assert.That(battleAudioProbe.mute, Is.False,
                    "Unrelated battle/HUD AudioSources must never be muted by world SFX suspension.");
                AssertQaAudioMuted();

                // Simulate a delayed 3D sound finishing load while combat is already active.
                Pal3.Instance.Execute(new AttachSfxToGameEntityRequest(
                    emitter,
                    "wa001",
                    delayedSourceName,
                    loopCount: -1,
                    volume: 0.4f,
                    startDelayInSeconds: 0f,
                    interval: 0f));

                AudioSource delayed3D = null;
                yield return Wait(() =>
                {
                    delayed3D = emitter.FindChild(delayedSourceName)?.GetComponent<AudioSource>();
                    return delayed3D != null && delayed3D.clip != null;
                }, "delayed 3D loop created during combat binds its clip");

                Assert.That(delayed3D.mute, Is.True,
                    "World SFX created while suspended in combat must start muted.");

                // Simulate Game Over while still in combat.
                audio.MuteOverworldMusic();
                Assert.That(world3D.mute, Is.True);
                Assert.That(delayed3D.mute, Is.True);
                Assert.That(world2D.mute, Is.True);
                Assert.That(battleAudioProbe.mute, Is.False);

                audio.EndBattleMusic(restoreOverworld: true);
                scenes.ResumeOverworldAfterBattle(scene, restoreScene: true);
                states.HoldsCombatState = () => false;
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);

                Assert.That(world3D.mute, Is.False);
                Assert.That(delayed3D.mute, Is.False);
                Assert.That(world2D.mute, Is.False);
                Assert.That(battleAudioProbe.mute, Is.False);

                // User mute must compose with both VideoPlaying and Combat without being clobbered.
                audio.SetWorldSfxUserMuted(true);
                Assert.That(world3D.mute, Is.True);
                Assert.That(delayed3D.mute, Is.True);
                Assert.That(world2D.mute, Is.True);

                Assert.That(states.TryGoToState(GameState.VideoPlaying), Is.True);
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
                Assert.That(world3D.mute, Is.True);
                Assert.That(delayed3D.mute, Is.True);
                Assert.That(world2D.mute, Is.True);

                states.HoldsCombatState = () => true;
                scenes.SuspendOverworldForBattle(scene);
                audio.BeginBattleMusic(hasSeparateTrack: true, replacesScriptMusic: false);
                Assert.That(states.TryGoToState(GameState.Combat), Is.True);

                audio.EndBattleMusic(restoreOverworld: true);
                scenes.ResumeOverworldAfterBattle(scene, restoreScene: true);
                states.HoldsCombatState = () => false;
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);

                Assert.That(world3D.mute, Is.True,
                    "Exiting combat must preserve explicit user mute.");
                Assert.That(delayed3D.mute, Is.True);
                Assert.That(world2D.mute, Is.True);

                audio.SetWorldSfxUserMuted(false);
                Assert.That(world3D.mute, Is.False);
                Assert.That(delayed3D.mute, Is.False);
                Assert.That(world2D.mute, Is.False);
                Assert.That(battleAudioProbe.mute, Is.False);
                AssertQaAudioMuted();
            }
            finally
            {
                audio.SetWorldSfxUserMuted(false);
                audio.EndBattleMusic(restoreOverworld: true);
                scenes.ResumeOverworldAfterBattle(scene, restoreScene: true);
                states.HoldsCombatState = () => false;
                states.TryGoToState(GameState.Gameplay);
                states.HoldsCombatState = previousHold;
                Pal3.Instance.Execute(new PlaySfxCommand("wa002", -1));
                if (!emitter.IsNullOrDisposed())
                {
                    Pal3.Instance.Execute(new StopSfxPlayingAtGameEntityRequest(emitter, "QAWorldLoop3D", disposeSource: true));
                    Pal3.Instance.Execute(new StopSfxPlayingAtGameEntityRequest(emitter, "QADelayedLoop3D", disposeSource: true));
                    emitter.Destroy();
                }

                if (battleAudioProbeObject != null)
                {
                    Object.Destroy(battleAudioProbeObject);
                }
            }
        }

        private static AudioSource FindActive2DLoopAudioSource(AudioManager audio, string sfxName)
        {
#if PAL3
            object[] bindings = ((IEnumerable)Field(audio, "_native2DSoundBindings")).Cast<object>().ToArray();
            var sources = (AudioSource[])Field(audio, "_native2DSoundSources");
            for (int slot = 0; slot < bindings.Length; slot++)
            {
                if (bindings[slot] != null &&
                    string.Equals((string)Field(bindings[slot], "Name"), sfxName, StringComparison.OrdinalIgnoreCase))
                {
                    return sources[slot];
                }
            }

            return null;
#elif PAL3A
            var cameraEntity = (IGameEntity)Field(audio, "_cameraEntity");
            return cameraEntity?.FindChild(sfxName.ToUpperInvariant())?.GetComponent<AudioSource>();
#endif
        }
    }
}
