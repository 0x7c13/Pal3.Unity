// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.IO;
    using System.Reflection;
    using System.Runtime.Serialization;
    using Audio;
    using Core.Utilities;
    using Data;
    using Engine.Core.Implementation;
    using Engine.DataLoader;
    using NUnit.Framework;
    using Scene;
    using Settings;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed class UiFeedbackAudioTransportTests
    {
        [UnityTest, Category("LocalGameData"), Category("NativeAudioTransport"), Timeout(30000)]
        public IEnumerator SaveFeedbackWaitsForTheNativeVoiceAfterItsWallTimeMinimum()
        {
            if (Environment.GetEnvironmentVariable("PAL3_QA_AUDIO_PROFILE") != "music-binding-muted-v1")
                Assert.Ignore("Requires the dedicated native-enabled, game-muted audio QA profile.");
            Assert.That(Application.companyName, Does.StartWith("Pal3 Native Menus QA"));
            var disabled = typeof(AudioSettings).GetProperty("unityAudioDisabled", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(disabled, Is.Not.Null);
            Assert.That((bool)disabled.GetValue(null), Is.False);
            AudioClip clip = null;
            GameObject camera = null;
            GameObject music = null;
            GameSettings settings = null;
            AudioManager audio = null;
            IEnumerator routine = null;
            try
            {
                AudioListener.volume = 0f;
                AudioListener.pause = false;
                Assert.That(AudioListener.volume, Is.Zero);
#if PAL3
                string root = Environment.GetEnvironmentVariable("PAL3_TEST_DATA_ROOT");
                string name = "wa029";
                string extension = ".wav";
#elif PAL3A
                string root = Environment.GetEnvironmentVariable("PAL3A_TEST_DATA_ROOT");
                string name = "WA029";
                string extension = ".WAV";
#endif
                Assert.That(Directory.Exists(root), Is.True);
                string path = Path.Combine(root, "snd", name + extension);
                yield return AudioClipLoader.LoadAudioClipAsync(path, AudioType.WAV, false, loaded => clip = loaded);
                Assert.That(clip, Is.Not.Null);
                Assert.That(clip.samples, Is.EqualTo(33792));
                Assert.That(clip.frequency, Is.EqualTo(22050));
                camera = new GameObject("Silent feedback transport listener");
                camera.AddComponent<AudioListener>();
                music = new GameObject("Silent feedback transport music");
                AudioSource musicSource = music.AddComponent<AudioSource>();
                musicSource.playOnAwake = false;
                musicSource.volume = 0f;
                settings = new GameSettings(new InMemoryKeyValueStore());
                settings.InitOrLoadSettings();
                settings.MusicVolume = settings.SfxVolume = 0f;
                var resources = (GameResourceProvider)FormatterServices.GetUninitializedObject(typeof(GameResourceProvider));
                var scenes = (SceneManager)FormatterServices.GetUninitializedObject(typeof(SceneManager));
                audio = new AudioManager(new GameEntity(camera), resources, scenes, musicSource, settings);
                IEnumerator Load(string _, Action<AudioClip> loaded)
                {
                    loaded(clip);
                    yield break;
                }

                double wall = 0d;
                AudioManager.UiFeedbackPlayback playback = null;
                double dspStarted = AudioSettings.dspTime;
                playback = audio.BeginUiFeedbackPlayback(name, path, Load, () => wall, out routine);
                Assert.That(routine.MoveNext(), Is.True);
                AudioSource source = playback.Source;
                Assert.That(source.volume, Is.Zero);
                source.mute = true;
                double deadline = Time.realtimeSinceStartupAsDouble + 5d;
                while (source.timeSamples == 0 && Time.realtimeSinceStartupAsDouble < deadline)
                    yield return null;
                Assert.That(source.isPlaying, Is.True);
                Assert.That(source.timeSamples, Is.GreaterThan(0).And.LessThan(clip.samples));

                // The independent managed clock has expired while the real native
                // voice is demonstrably still playing. Do not Stop that voice.
                wall = (double)clip.samples / clip.frequency + .1d;
                Assert.That(routine.MoveNext(), Is.True, "Elapsed wall time must not truncate a live DSP voice.");
                Assert.That(playback.IsCompleted, Is.False);
                Assert.That(source.isPlaying, Is.True);
                while (source.isPlaying)
                {
                    Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline), "The nonlooping voice must finish and release its owner.");
                    yield return null;
                }
                Assert.That(playback.IsCompleted, Is.False);
                Assert.That(routine.MoveNext(), Is.False, "The next owner tick cleans up the naturally finished voice.");
                Assert.That(AudioSettings.dspTime - dspStarted, Is.GreaterThanOrEqualTo((double)clip.samples / clip.frequency - .05d));
                Assert.That(playback.IsCompleted, Is.True);
                Assert.That(playback.Source, Is.Null);
                Assert.That(audio.ActiveUiFeedbackPlaybacks, Is.Empty);
            }
            finally
            {
                (routine as IDisposable)?.Dispose();
                audio?.Dispose();
                settings?.Dispose();
                UnityEngine.Object.Destroy(clip);
                UnityEngine.Object.Destroy(camera);
                UnityEngine.Object.Destroy(music);
                AudioListener.pause = true;
                AudioListener.volume = 0f;
            }
        }
    }
}
