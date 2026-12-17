// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Reflection;
    using System.Runtime.Serialization;
    using System.Threading;
    using Audio;
    using NUnit.Framework;
    using UnityEditor.SceneManagement;
    using UnityEngine;
    using UnityEngine.SceneManagement;

    public sealed class AudioPlaybackLifecycleTests
    {
        private GameObject _root;
        private AudioSource _source;
        private AudioClip _clip;
        private Scene _scene;
        private readonly List<string> _warnings = new();

        [SetUp]
        public void SetUp()
        {
            if (Environment.GetEnvironmentVariable("PAL3_AUDIO_PLAYBACK_TESTS") != "1")
                Assert.Ignore("Set PAL3_AUDIO_PLAYBACK_TESTS=1 in an audio-enabled, game-muted QA project.");
            _scene = EditorSceneManager.NewPreviewScene();
            _root = new GameObject("Audio playback lifecycle QA") { hideFlags = HideFlags.HideAndDontSave };
            SceneManager.MoveGameObjectToScene(_root, _scene);
            _source = _root.AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.volume = 0;
            _clip = AudioClip.Create("Silent lifecycle sample", 4800, 1, 48000, false);
            _warnings.Clear();
            Application.logMessageReceived += Record;
        }

        private void Record(string message, string stack, LogType type)
        {
            if (message.Contains("disabled audio source"))
                _warnings.Add(message);
        }

        [TearDown]
        public void TearDown()
        {
            Application.logMessageReceived -= Record;
            if (_root != null)
                UnityEngine.Object.DestroyImmediate(_root);
            if (_clip != null)
                UnityEngine.Object.DestroyImmediate(_clip);
            if (_scene.IsValid())
                EditorSceneManager.ClosePreviewScene(_scene);
            Assert.That(_warnings, Is.Empty);
        }

        private IEnumerator Playback(int count, float interval)
        {
            var manager = (AudioManager)FormatterServices.GetUninitializedObject(typeof(AudioManager));
            return (IEnumerator)typeof(AudioManager).GetMethod("PlayAudioClipAsync", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(manager, new object[] { _source, _clip, count, interval, 1f, CancellationToken.None, false });
        }

        [TestCase(-1, true)]
        [TestCase(-1, false)]
        [TestCase(2, true)]
        [TestCase(2, false)]
        public void LoopRechecksSourceAndParentAfterWaiting(int count, bool disableComponent)
        {
            IEnumerator routine = Playback(count, count == -1 ? 1 : 0);
            Assert.That(routine.MoveNext(), Is.True);
            if (disableComponent)
                _source.enabled = false;
            else
                _root.SetActive(false);
            Assert.That(routine.MoveNext(), Is.EqualTo(count == -1),
                "A finite sequence must end after its last scheduled attempt.");
            Assert.That(_warnings, Is.Empty);
            if (count == -1)
            {
                Assert.That(routine.Current, Is.Null, "An inactive recurring source waits instead of scheduling another one-shot.");
                _source.enabled = true;
                _root.SetActive(true);
                Assert.That(routine.MoveNext(), Is.True);
                Assert.That(routine.Current, Is.Not.Null, "A reactivated source resumes its normal repeat interval.");
            }
            (routine as IDisposable)?.Dispose();
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void FinitePlaybackOnlyWaitsBetweenRepetitions(int count)
        {
            IEnumerator routine = Playback(count, 0);
            for (int i = 1; i < count; i++)
                Assert.That(routine.MoveNext(), Is.True);
            Assert.That(routine.MoveNext(), Is.False);
        }

        [TestCase(3, 0f)]
        [TestCase(-1, .75f)]
        public void RepeatWaitsForTheUnscaledClipDurationAndReusesTheWait(int count, float interval)
        {
            var routine = Playback(count, interval);
            try
            {
                Assert.That(routine.MoveNext(), Is.True);
                Assert.That(routine.Current, Is.TypeOf<WaitForSecondsRealtime>());
                var wait = (WaitForSecondsRealtime)routine.Current;
                Assert.That(wait.waitTime, Is.EqualTo(.1f + interval).Within(.0001f));
                Assert.That(routine.MoveNext(), Is.True);
                Assert.That(routine.Current, Is.SameAs(wait));
            }
            finally
            {
                (routine as IDisposable)?.Dispose();
            }
        }

        [Test]
        public void InitiallyInactiveParentDoesNotStartPlayback()
        {
            _root.SetActive(false);
            Assert.That(Playback(-1, 1).MoveNext(), Is.False);
        }
    }
}
