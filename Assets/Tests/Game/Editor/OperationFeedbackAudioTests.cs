// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using System.Runtime.Serialization;
    using System.Text;
    using System.Threading;
    using Audio;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using Core.DataReader.Scn;
    using Core.Utilities;
    using Data;
    using UI;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using GameSystems.Trading;
    using NUnit.Framework;
    using Scene;
    using Settings;
    using State;
    using UnityEngine;

    public sealed class OperationFeedbackAudioTests
    {
        private sealed class SfxDispatchProbe : IDisposable, ICommandExecutor<PlaySfxCommand>
        {
            private readonly ICommandExecutorRegistry<ICommand> _registry = CommandExecutorRegistry<ICommand>.Instance;
            private readonly ICommandExecutor<PlaySfxCommand>[] _original;
            internal readonly List<PlaySfxCommand> Commands = new();

            internal SfxDispatchProbe()
            {
                _original = _registry.GetRegisteredExecutors<PlaySfxCommand>().ToArray();
                try
                {
                    foreach (ICommandExecutor<PlaySfxCommand> handler in _original)
                    {
                        _registry.UnRegister<PlaySfxCommand>(handler);
                    }

                    _registry.Register<PlaySfxCommand>(this);
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            public void Execute(PlaySfxCommand command)
            {
                Commands.Add(command);
            }

            public void Dispose()
            {
                _registry.UnRegister<PlaySfxCommand>(this);
                foreach (ICommandExecutor<PlaySfxCommand> handler in _original)
                {
                    _registry.Register<PlaySfxCommand>(handler);
                }
            }
        }

        [Test]
        public void AllButtonSoundsResolveAsDistinctShortClips()
        {
            var sounds = AudioManager.LoadButtonClips();
            var clips = new HashSet<AudioClip>();
            foreach (UiCue cue in Enum.GetValues(typeof(UiCue)))
            {
                var clip = sounds[(int)cue];
                Assert.That(clip, Is.Not.Null, cue.ToString());
                Assert.That(clip.name, Is.EqualTo(cue.ToString()));
                Assert.That(clip.length, Is.InRange(.04f, .3f), cue.ToString());
                Assert.That(clips.Add(clip), Is.True, cue.ToString());
            }
        }

        [Test]
        public void AnimationSoundsArePreloaded()
        {
            var sounds = AudioManager.LoadClips(typeof(UiEffect));
            foreach (UiEffect effect in Enum.GetValues(typeof(UiEffect)))
            {
                var clip = sounds[(int)effect];
                Assert.That(clip, Is.Not.Null, effect.ToString());
                Assert.That(clip.name, Is.EqualTo(effect.ToString()));
                Assert.That(clip.preloadAudioData, Is.True, effect.ToString());
            }
        }

        [Test]
        public void NativeOperationSfxConstantsMatchOriginalContracts()
        {
#if PAL3
            Assert.That(MainMenu.SfxSave, Is.EqualTo("wa029"));
            Assert.That(TradingManager.TradeSuccessSfxName, Is.EqualTo("wa001"));
            Assert.That(InventoryManager.NativeItemObtainSfxName, Is.EqualTo("wa006"));
#elif PAL3A
            Assert.That(MainMenu.SfxSave, Is.EqualTo("wa029"));
            Assert.That(TradingManager.TradeSuccessSfxName, Is.EqualTo("wa001"));
            Assert.That(InventoryManager.NativeItemObtainSfxName, Is.EqualTo("wa006"));
#endif
        }

        [Test, Category("LocalGameData")]
        public void NativeOperationSfxResourcesExistAndContainValidWavHeaders()
        {
#if PAL3
            const string variant = "PAL3";
            bool expectUpper = false;
#elif PAL3A
            const string variant = "PAL3A";
            bool expectUpper = true;
#endif
            string root = Environment.GetEnvironmentVariable(variant + "_TEST_DATA_ROOT");
            if (string.IsNullOrEmpty(root))
            {
                Assert.Ignore($"Set {variant}_TEST_DATA_ROOT to verify native operation SFX WAV files.");
            }

            string[] ids =
            {
                MainMenu.SfxSave,
                TradingManager.TradeSuccessSfxName,
                InventoryManager.NativeItemObtainSfxName,
            };

            string sndDir = Path.Combine(root, FileConstants.SfxFolderName);
            Assert.That(Directory.Exists(sndDir), Is.True, sndDir);
            string[] actualEntries = Directory.GetFiles(sndDir)
                .Select(Path.GetFileName)
                .ToArray();

            foreach (string id in ids)
            {
                string expectedName = expectUpper
                    ? (id + ".wav").ToUpperInvariant()
                    : (id + ".wav").ToLowerInvariant();
                Assert.That(actualEntries, Does.Contain(expectedName),
                    $"{variant} must contain exact-case sound file {expectedName}.");

                string fullPath = Path.Combine(sndDir, expectedName);
                byte[] bytes = File.ReadAllBytes(fullPath);
                Assert.That(bytes.Length, Is.GreaterThanOrEqualTo(44), fullPath);
                Assert.That(Encoding.ASCII.GetString(bytes, 0, 4), Is.EqualTo("RIFF"), fullPath);
                Assert.That(Encoding.ASCII.GetString(bytes, 8, 4), Is.EqualTo("WAVE"), fullPath);
            }
        }

        [Test]
        public void InventoryGrantAudioDispatchesOncePerFrameAndSuppressesLowLevelRestoreFadeAndFailures()
        {
            int singletonsBefore = Resources.FindObjectsOfTypeAll<Pal3>().Length;
            int frame = 1;
            bool fadedOut = false;
            var notifications = new List<string>();
            var items = new Dictionary<int, GameItemInfo>
            {
                [101] = new() { Id = 101, Name = "灵珠", Type = ItemType.Plot, Price = 0 },
                [102] = new() { Id = 102, Name = "止血草", Type = ItemType.Healing, Price = 50 },
                [103] = new() { Id = 103, Name = "行军丹", Type = ItemType.Healing, Price = 100 },
            };

            using var probe = new SfxDispatchProbe();
            using var inventory = new InventoryManager(items, notifications.Add, () => frame, () => fadedOut);

            // Low-level restore and direct mutations must stay silent.
            inventory.RestoreInventory(500, new Dictionary<int, int> { [102] = 2 });
            Assert.That(inventory.TryAdd(102, 1), Is.True);
            Assert.That(inventory.TryApplyInventoryChanges(new Dictionary<int, long> { [103] = 1 }, -50), Is.True);
            Assert.That(inventory.TryTrade(102, 1, 50, purchase: true), Is.True);
            Assert.That(inventory.TrySpendMoney(10), Is.True);
            Assert.That(probe.Commands, Is.Empty);

            // Invalid/failed item and non-positive money commands must stay silent.
            inventory.Execute(new InventoryAddItemCommand(999, 1));
            inventory.Execute(new InventoryAddItemCommand(101, 0));
            inventory.Execute(new InventoryAddMoneyCommand(0));
            inventory.Execute(new InventoryAddMoneyCommand(-20));
            Assert.That(probe.Commands, Is.Empty);

            // Visible key-item grant dispatches once; additional same-frame grants do not layer.
            inventory.Execute(new InventoryAddItemCommand(101, 1));
            inventory.Execute(new InventoryAddItemCommand(102, 1));
            inventory.Execute(new InventoryAddMoneyCommand(80));
            Assert.That(probe.Commands.Count, Is.EqualTo(1));
            Assert.That(probe.Commands[0].SfxName, Is.EqualTo("wa006"));
            Assert.That(probe.Commands[0].LoopCount, Is.EqualTo(1));
            Assert.That(inventory.WasGainSfxDispatchedByInventoryThisFrame(), Is.True);

            // Next frame positive money grant dispatches once.
            frame++;
            inventory.Execute(new InventoryAddMoneyCommand(25));
            Assert.That(probe.Commands.Count, Is.EqualTo(2));
            Assert.That(probe.Commands[1].SfxName, Is.EqualTo("wa006"));

            // Overflow money grant with zero delta does not dispatch.
            frame++;
            inventory.RestoreInventory(int.MaxValue, new Dictionary<int, int>());
            inventory.Execute(new InventoryAddMoneyCommand(10));
            Assert.That(probe.Commands.Count, Is.EqualTo(2));

            // Faded-out screen suppresses obtain SFX (native ScreenEffectMgr::IsFadingOut contract).
            frame++;
            fadedOut = true;
            inventory.Execute(new InventoryAddItemCommand(101, 1));
            inventory.Execute(new InventoryAddMoneyCommand(10));
            Assert.That(probe.Commands.Count, Is.EqualTo(2));
            fadedOut = false;

            // Silent notification (mini-game settlement path) displays message without SFX.
            frame++;
            int notifyCountBefore = notifications.Count;
            inventory.NotifyItemGrantedSilent(101, 1);
            Assert.That(notifications.Count, Is.EqualTo(notifyCountBefore + 1));
            Assert.That(probe.Commands.Count, Is.EqualTo(2));

            // Explicit script wa006 ownership in the same frame prevents InventoryManager layering.
            frame++;
            inventory.RecordExternalGainSfxPlayed();
            Assert.That(inventory.WasGainSfxDispatchedByInventoryThisFrame(), Is.False);
            inventory.Execute(new InventoryAddItemCommand(102, 1));
            Assert.That(probe.Commands.Count, Is.EqualTo(2));

            // Reset clears same-frame tracking cleanly.
            frame++;
            inventory.Execute(new InventoryAddItemCommand(103, 1));
            Assert.That(probe.Commands.Count, Is.EqualTo(3));
            Assert.That(inventory.WasGainSfxDispatchedByInventoryThisFrame(), Is.True);
            inventory.Execute(new ResetGameStateCommand());
            Assert.That(inventory.WasGainSfxDispatchedByInventoryThisFrame(), Is.False);

            Assert.That(Resources.FindObjectsOfTypeAll<Pal3>().Length, Is.EqualTo(singletonsBefore));
        }

        [Test]
        public void ScriptRewardWithCompanionsAndLinkedBatchDispatchesSingleObtainSound()
        {
            int frame = 10;
            var notifications = new List<string>();
#if PAL3
            const int primaryId = 6119;
            const int companionId = 8146;
#elif PAL3A
            const int primaryId = 6119;
            const int companionId = 8152;
#endif
            var items = new Dictionary<int, GameItemInfo>
            {
                [primaryId] = new() { Id = primaryId, Name = "古董甲", Type = ItemType.Treasure },
                [companionId] = new() { Id = companionId, Name = "古董伴生", Type = ItemType.Plot },
                [201] = new() { Id = 201, Name = "任务物品甲", Type = ItemType.Plot },
                [202] = new() { Id = 202, Name = "任务物品乙", Type = ItemType.Plot },
            };

            using var probe = new SfxDispatchProbe();
            using var inventory = new InventoryManager(items, notifications.Add, () => frame, () => false);
            using var progress = new PlayerProgressManager(
                new Dictionary<int, CombatActorInfo>
                {
                    [ActorConstants.MainActorCombatActorIdMap[(PlayerActorId)0]] = new() { Level = 1 },
                },
                items,
                null,
                inventory);

            Assert.That(progress.TryHandleScriptReward(new InventoryAddItemCommand(primaryId, 1)), Is.True);
            Assert.That(inventory.GetQuantity(primaryId), Is.EqualTo(1));
            Assert.That(inventory.GetQuantity(companionId), Is.EqualTo(1));
            Assert.That(probe.Commands.Select(command => command.SfxName).ToArray(), Is.EqualTo(new[] { "wa006" }));

            frame++;
            progress.Execute(new InventoryGrantRewardCommand(201, 1, -1, -1, new[] { 202, 1 }));
            Assert.That(inventory.GetQuantity(201), Is.EqualTo(1));
            Assert.That(inventory.GetQuantity(202), Is.EqualTo(1));
            Assert.That(probe.Commands.Select(command => command.SfxName).ToArray(),
                Is.EqualTo(new[] { "wa006", "wa006" }));
        }

        [Test]
        public void UiFeedbackAudioLifecycleSurvivesWorldResetThroughColdLoadWarmSourceVolumeMuteAndDispose()
        {
            const string mutedBindingProfile = "music-binding-muted-v1";
            if (!string.Equals(
                Environment.GetEnvironmentVariable("PAL3_QA_AUDIO_PROFILE"),
                mutedBindingProfile,
                StringComparison.Ordinal))
            {
                Assert.Ignore(
                    $"Requires PAL3_QA_AUDIO_PROFILE={mutedBindingProfile} in a native-enabled, game-muted QA profile.");
            }

            var nativeDisabled = typeof(AudioSettings).GetProperty(
                "unityAudioDisabled",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            Assert.That(nativeDisabled, Is.Not.Null,
                "The installed Unity version must expose its native audio-disabled state.");
            Assert.That((bool)nativeDisabled.GetValue(null), Is.False,
                "The dedicated silent binding profile must enable real native clip PCM metadata.");
            Assert.That(AudioListener.pause, Is.True,
                "Game-only QA mute must pause AudioListener before creating silent binding clips.");
            Assert.That(AudioListener.volume, Is.Zero,
                "Game-only QA mute must keep AudioListener.volume at zero before creating silent binding clips.");

            int singletonsBefore = Resources.FindObjectsOfTypeAll<Pal3>().Length;
            var cameraGo = new GameObject("UiFeedbackTestCamera");
            var musicGo = new GameObject("UiFeedbackTestMusic");
            AudioSource musicSource = musicGo.AddComponent<AudioSource>();
            musicSource.playOnAwake = false;
            musicSource.volume = 0f;
            AudioClip clip = AudioClip.Create("UiFeedbackTestClip", 4800, 1, 48000, false);

            var settings = new GameSettings(new InMemoryKeyValueStore());
            settings.InitOrLoadSettings();
            settings.SfxVolume = 0.75f;

            var cameraEntity = new GameEntity(cameraGo);
            var dummyResources = (GameResourceProvider)FormatterServices.GetUninitializedObject(typeof(GameResourceProvider));
            var dummyScenes = (SceneManager)FormatterServices.GetUninitializedObject(typeof(SceneManager));
            var audio = new AudioManager(cameraEntity, dummyResources, dummyScenes, musicSource, settings);
            bool audioDisposed = false;

            try
            {
                // 1. Cold delayed clip load across ResetGameStateCommand & ScenePreLoadingNotification.
                double now = 10.0d;
                IEnumerator DelayedLoader(string path, Action<AudioClip> onLoaded)
                {
                    yield return null;
                    yield return null;
                    onLoaded(clip);
                }

                AudioManager.UiFeedbackPlayback cold = audio.BeginUiFeedbackPlayback(
                    MainMenu.SfxSave,
                    "wa029.wav",
                    DelayedLoader,
                    () => now,
                    out IEnumerator coldRoutine);
                Assert.That(cold, Is.Not.Null);
                Assert.That(cold.IsLoading, Is.True);
                Assert.That(coldRoutine.MoveNext(), Is.True);
                Assert.That(cold.Source, Is.Null);

                // Immediate world reset and scene preload must NOT cancel the pending cold UI feedback load.
                now = 10.3d;
                audio.Execute(new ResetGameStateCommand());
                audio.Execute(new ScenePreLoadingNotification(default(ScnSceneInfo)));
                Assert.That(cold.IsLoading, Is.True);
                Assert.That(cold.IsCompleted, Is.False);
                Assert.That(audio.ActiveUiFeedbackPlaybacks, Contains.Item(cold));

                // Second loader yield completes clip decoding and binds the live AudioSource.
                // Elapsed load time (0.6s > 0.1s clip) must NOT be charged to playback lifetime.
                Assert.That(coldRoutine.MoveNext(), Is.True);
                now = 10.6d;
                Assert.That(coldRoutine.MoveNext(), Is.True);
                Assert.That(cold.IsLoading, Is.False);
                Assert.That(cold.IsPlaying, Is.True);
                Assert.That(cold.StartedAt, Is.EqualTo(10.6d).Within(0.0001d));
                Assert.That(cold.Source, Is.Not.Null);
                Assert.That(cold.Source.clip, Is.SameAs(clip));
                Assert.That(cold.Source.spatialBlend, Is.EqualTo(0f));
                Assert.That(cold.Source.ignoreListenerPause, Is.False);
                Assert.That(cold.Source.ignoreListenerVolume, Is.False);
                Assert.That(cold.Source.volume, Is.EqualTo(0.75f).Within(0.001f));
                Assert.That(cold.Source.mute, Is.False);
                Assert.That(cold.Duration, Is.EqualTo(0.1f).Within(0.001f));

                // Live SfxVolume updates and user mute propagate; world suspension does not clobber UI feedback mute.
                settings.SfxVolume = 0.25f;
                audio.Execute(new SettingChangedNotification(nameof(GameSettings.SfxVolume)));
                Assert.That(cold.Source.volume, Is.EqualTo(0.25f).Within(0.001f));

                audio.SetWorldSfxUserMuted(true);
                Assert.That(cold.Source.mute, Is.True);
                audio.Execute(new ResetGameStateCommand());
                Assert.That(cold.Source, Is.Not.Null);
                Assert.That(cold.Source.mute, Is.True, "User mute must persist across world reset.");
                audio.SetWorldSfxUserMuted(false);
                Assert.That(cold.Source.mute, Is.False);

                audio.Execute(new GameStateChangedNotification(GameState.Gameplay, GameState.VideoPlaying));
                Assert.That(cold.Source.mute, Is.False, "World video suspension must not mute UI feedback.");

                // The simulated clock does not advance a paused DSP voice.
                // End it early to test the wall-time minimum independently.
                // UiFeedbackAudioTransportTests covers a live voice finishing later.
                cold.Source.Stop();
                // Full intended clip lifetime (0.10s): alive at 0.04s and 0.08s, completes and cleans up at 0.12s.
                now = 10.64d;
                Assert.That(coldRoutine.MoveNext(), Is.True);
                Assert.That(cold.IsPlaying, Is.True);
                Assert.That(cold.Source, Is.Not.Null);
                now = 10.68d;
                Assert.That(coldRoutine.MoveNext(), Is.True);
                Assert.That(cold.IsPlaying, Is.True);
                Assert.That(cold.Source, Is.Not.Null);
                now = 10.72d;
                Assert.That(coldRoutine.MoveNext(), Is.False);
                Assert.That(cold.IsCompleted, Is.True);
                Assert.That(cold.IsPlaying, Is.False);
                Assert.That(cold.Source, Is.Null);
                Assert.That(cold.Entity, Is.Null);
                Assert.That(audio.ActiveUiFeedbackPlaybacks, Is.Empty);
                Assert.That(cameraGo.transform.childCount, Is.Zero);

                // 2. Warm already-loaded source survives ResetGameStateCommand and pre-play long frame hitch
                // while world SFX is destroyed.
                IEnumerator WarmLoader(string path, Action<AudioClip> onLoaded)
                {
                    onLoaded(clip);
                    yield break;
                }

                IGameEntity worldChild = GameEntityFactory.Create("WORLD_LOOP_TEST", cameraEntity);
                AudioSource worldSource = worldChild.GetOrAddComponent<AudioSource>();
                worldSource.clip = clip;
                var worldToken = (CancellationToken)typeof(AudioManager)
                    .GetMethod("GetCameraSfxToken", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    .Invoke(audio, new object[] { "WORLD_LOOP_TEST" });

                // Simulate a 1.6s pre-play synchronous save hitch before source.Play() near frame end.
                now = 21.600d;
                AudioManager.UiFeedbackPlayback warm = audio.BeginUiFeedbackPlayback(
                    MainMenu.SfxSave,
                    "wa029.wav",
                    WarmLoader,
                    () => now,
                    out IEnumerator warmRoutine);
                Assert.That(warmRoutine.MoveNext(), Is.True);
                Assert.That(warm.IsPlaying, Is.True);
                Assert.That(warm.Source, Is.Not.Null);
                Assert.That(warm.StartedAt, Is.EqualTo(21.600d).Within(0.0001d));

                audio.Execute(new ResetGameStateCommand());
                Assert.That(worldToken.IsCancellationRequested, Is.True);
                Assert.That(cameraEntity.FindChild("WORLD_LOOP_TEST"), Is.Null, "World SFX must still be destroyed on reset.");
                Assert.That(warm.IsPlaying, Is.True);
                Assert.That(warm.Source, Is.Not.Null);
                Assert.That(warm.Source.clip, Is.SameAs(clip));

                warm.Source.Stop();
                // Next frame begins 16ms after source.Play() (total frame delta would be 1.616s > 0.1s clip).
                now = 21.616d;
                Assert.That(warmRoutine.MoveNext(), Is.True);
                Assert.That(warm.IsPlaying, Is.True);
                Assert.That(warm.Source, Is.Not.Null);
                now = 21.650d;
                Assert.That(warmRoutine.MoveNext(), Is.True);
                Assert.That(warm.IsPlaying, Is.True);
                Assert.That(warm.Source, Is.Not.Null);
                now = 21.705d;
                Assert.That(warmRoutine.MoveNext(), Is.False);
                Assert.That(warm.IsCompleted, Is.True);
                Assert.That(audio.ActiveUiFeedbackPlaybacks, Is.Empty);

                // 3. Default monotonic clock (Time.realtimeSinceStartupAsDouble) anchors to playback start
                // after a same-frame pre-play hitch rather than frame start or frame delta.
                double beforeHitch = Time.realtimeSinceStartupAsDouble;
                BlockCurrentThreadForSeconds(0.15d);
                double afterHitch = Time.realtimeSinceStartupAsDouble;
                Assert.That(afterHitch - beforeHitch, Is.GreaterThanOrEqualTo(0.14d));

                AudioManager.UiFeedbackPlayback defaultClock = audio.BeginUiFeedbackPlayback(
                    MainMenu.SfxSave,
                    "wa029.wav",
                    WarmLoader,
                    monotonicTimeProvider: null,
                    out IEnumerator defaultClockRoutine);
                Assert.That(defaultClockRoutine.MoveNext(), Is.True);
                Assert.That(defaultClock.IsPlaying, Is.True);
                Assert.That(defaultClock.Source, Is.Not.Null);
                Assert.That(defaultClock.StartedAt, Is.GreaterThanOrEqualTo(afterHitch));

                defaultClock.Source.Stop();
                // Immediate resume (~few ms after Play) must stay alive despite the 0.15s pre-play hitch.
                Assert.That(defaultClockRoutine.MoveNext(), Is.True);
                Assert.That(defaultClock.IsPlaying, Is.True);
                Assert.That(defaultClock.Source, Is.Not.Null);

                BlockCurrentThreadForSeconds(0.12d);
                Assert.That(defaultClockRoutine.MoveNext(), Is.False);
                Assert.That(defaultClock.IsCompleted, Is.True);
                Assert.That(defaultClock.Source, Is.Null);
                Assert.That(defaultClock.Entity, Is.Null);
                Assert.That(audio.ActiveUiFeedbackPlaybacks, Is.Empty);

                // 4. AudioManager.Dispose() cleans up both active playing sources and pending cold loads.
                AudioManager.UiFeedbackPlayback activeBeforeDispose = audio.BeginUiFeedbackPlayback(
                    MainMenu.SfxSave,
                    "wa029.wav",
                    WarmLoader,
                    () => now,
                    out IEnumerator activeRoutine);
                Assert.That(activeRoutine.MoveNext(), Is.True);
                Assert.That(activeBeforeDispose.Source, Is.Not.Null);

                AudioManager.UiFeedbackPlayback pendingBeforeDispose = audio.BeginUiFeedbackPlayback(
                    MainMenu.SfxSave,
                    "wa029.wav",
                    DelayedLoader,
                    () => now,
                    out IEnumerator pendingRoutine);
                Assert.That(pendingRoutine.MoveNext(), Is.True);
                Assert.That(pendingBeforeDispose.IsLoading, Is.True);

                audio.Dispose();
                audioDisposed = true;
                Assert.That(activeBeforeDispose.IsCompleted, Is.True);
                Assert.That(activeBeforeDispose.Source, Is.Null);
                Assert.That(activeBeforeDispose.Entity, Is.Null);
                Assert.That(pendingBeforeDispose.IsCompleted, Is.True);
                Assert.That(audio.ActiveUiFeedbackPlaybacks, Is.Empty);
                Assert.That(pendingRoutine.MoveNext(), Is.False);
                Assert.That(cameraGo.transform.childCount, Is.Zero);
                Assert.That(Resources.FindObjectsOfTypeAll<Pal3>().Length, Is.EqualTo(singletonsBefore));
            }
            finally
            {
                if (!audioDisposed)
                {
                    audio.Dispose();
                }

                settings.Dispose();
                clip.Destroy();
                musicGo.Destroy();
                cameraGo.Destroy();
            }
        }

        private static void BlockCurrentThreadForSeconds(double seconds)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            while (stopwatch.Elapsed.TotalSeconds < seconds)
            {
                int remainingMs = (int)Math.Ceiling((seconds - stopwatch.Elapsed.TotalSeconds) * 1000d);
                if (remainingMs > 1)
                {
                    Thread.Sleep(Math.Min(remainingMs, 10));
                }
            }
        }
    }
}
