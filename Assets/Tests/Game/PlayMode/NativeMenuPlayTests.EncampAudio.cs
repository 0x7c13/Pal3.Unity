// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Linq;
    using Audio;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        private static object[] Native2DBindings(AudioManager audio) =>
            ((IEnumerable)Field(audio, "_native2DSoundBindings")).Cast<object>().ToArray();

        private static object Native2DRequest(AudioManager audio, string name, int loops) =>
            Call(audio, "RequestNative2DSound", name, loops);

        private static IEnumerator Native2DLoaded(object request)
        {
            yield return Wait(() => (bool)Field(request, "Ready"), "real native 2D clip request completes");
            Assert.That(Field(request, "Clip"), Is.Not.Null);
            Assert.That(Field(request, "Playback"), Is.Not.Null);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator PcmFiniteSoundReusesExpiredSilentSlotButKeepsPausedDspVoice()
        {
            yield return BootAndEnter();
            var audio = Get<AudioManager>();
            Call(audio, "ClearNative2DSounds");
            try
            {
                object loop = Native2DRequest(audio, "wa033", 0);
                object first = Native2DRequest(audio, "wd001", 1);
                yield return Native2DLoaded(loop);
                yield return Native2DLoaded(first);
                object policy = Field(audio, "_native2DSoundPolicy");
                object oldPlayback = Field(first, "Playback");
                var clip = (AudioClip)Field(first, "Clip");
                Assert.That(AudioListener.pause, Is.True);
                yield return new WaitForSecondsRealtime((float)Engine.DataLoader.WaveClipLoader.GetDurationSeconds(clip) + 0.1f);

                object replay = Native2DRequest(audio, "wd001", 1);
                yield return Native2DLoaded(replay);
                object replacement = Field(replay, "Playback");
                Assert.That(Call(policy, "IsPlaying", Field(loop, "Playback")), Is.True);
                Assert.That(Call(policy, "IsPlaying", replacement), Is.True);
                bool disabled = AudioSettings.GetConfiguration().sampleRate == 0;
                Assert.That(Call(policy, "IsPlaying", oldPlayback), Is.EqualTo(!disabled));
                Assert.That(Equals(Field(oldPlayback, "Slot"), Field(replacement, "Slot")), Is.EqualTo(disabled));
            }
            finally
            {
                Call(audio, "ClearNative2DSounds");
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator EncampAudioFiveRealRecoveriesShareOneDecodeAndStealOnlyTheOldestOfFourSlots()
        {
            yield return BootAndEnter();
            AudioManager audio = Get<AudioManager>();
            Call(audio, "ClearNative2DSounds");
            try
            {
                object[] requests = Enumerable.Range(0, 5).Select(_ => Native2DRequest(audio, "wd001", 1)).ToArray();
                foreach (object request in requests)
                    yield return Native2DLoaded(request);
                object[] plays = requests.Select(request => Field(request, "Playback")).ToArray();
                object policy = Field(audio, "_native2DSoundPolicy");
                Assert.That(Call(policy, "IsCurrent", plays[0]), Is.False);
                Assert.That(plays.Skip(1).All(play => (bool)Call(policy, "IsPlaying", play)), Is.True);
                Assert.That(plays.Select(play => (int)Field(play, "Slot")), Is.EqualTo(new[] { 0, 1, 2, 3, 0 }));
                Assert.That(requests.Select(request => Field(request, "Clip")).Distinct().Count(), Is.EqualTo(1));
                var sources = (AudioSource[])Field(audio, "_native2DSoundSources");
                Assert.That(sources.Length, Is.EqualTo(4));
                Assert.That(sources.All(source => source != null && ReferenceEquals(source.clip, Field(requests[0], "Clip"))), Is.True);
                foreach (AudioSource source in sources)
                {
                    Assert.That(source.volume, Is.Zero);
                    Assert.That(source.spatialBlend, Is.Zero);
                    Assert.That(source.ignoreListenerPause || source.ignoreListenerVolume, Is.False);
                    Assert.That(source.loop, Is.False);
                }
                // This proves decoded-resource binding and reservation order,
                // not audible playback or DSP completion while Listener is paused.
                Assert.That(AudioListener.pause, Is.True);
                AssertQaAudioMuted();
                Assert.That(((IDictionary)Field(audio, "_native2DSoundLoads")).Count, Is.EqualTo(1));
                Assert.That(((ICollection)Field(audio, "_native2DSoundRequests")).Count, Is.Zero);
                Call(audio, "ChangeNative2DSoundMute", true);
                Assert.That(sources.All(source => source.mute), Is.True);
                Call(audio, "ChangeNative2DSoundMute", false);
                Assert.That(sources.All(source => !source.mute), Is.True);
            }
            finally
            {
                Call(audio, "ChangeNative2DSoundMute", false);
                Call(audio, "ClearNative2DSounds");
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator EncampAudioCanceledLoadsAndStaleLoopLeasesCannotRetireTheReplacementOwner()
        {
            yield return BootAndEnter();
            AudioManager audio = Get<AudioManager>();
            Call(audio, "ClearNative2DSounds");
            IDisposable canceled = null, current = null, stale = null;
            try
            {
                canceled = audio.BeginMiniGameSound("wa033");
                canceled.Dispose();
                canceled.Dispose();
                current = audio.BeginMiniGameSound("wa033");
                yield return Wait(() => Native2DBindings(audio).Any(play => play != null && (string)Field(play, "Name") == "wa033"), "the surviving loop binds its real clip");
                object initial = Native2DBindings(audio).Single(play => play != null);
                object policy = Field(audio, "_native2DSoundPolicy");
                Assert.That(Call(policy, "IsPlaying", initial), Is.True);
                Assert.That(((IDictionary)Field(audio, "_native2DSoundLoads")).Count, Is.EqualTo(1));
                object[] preempting = Enumerable.Range(0, 4).Select(_ => Native2DRequest(audio, "wd001", 1)).ToArray();
                foreach (object request in preempting)
                    yield return Native2DLoaded(request);
                Assert.That(Call(policy, "IsCurrent", initial), Is.False, "Four real new reservations preempt the original still-owned loop lease.");
                stale = current;
                current = audio.BeginMiniGameSound("wa033");
                yield return Wait(() => Native2DBindings(audio).Any(play => play != null && (string)Field(play, "Name") == "wa033"), "the replacement loop owns its current slot");
                object replacement = Native2DBindings(audio).Single(play => play != null && (string)Field(play, "Name") == "wa033");
                object[] beforeRelease = Native2DBindings(audio);
                stale.Dispose();
                Assert.That(Native2DBindings(audio), Is.EqualTo(beforeRelease), "This is the old live lease's first Dispose after actual slot preemption, not an idempotent second Dispose.");
                Assert.That(Call(policy, "IsPlaying", replacement), Is.True);
                Assert.That(((AudioSource[])Field(audio, "_native2DSoundSources"))[(int)Field(replacement, "Slot")].loop, Is.True);
                audio.Execute(new ResetGameStateCommand());
                Assert.That(Native2DBindings(audio).All(play => play == null), Is.True);
                object finite = Native2DRequest(audio, "wd001", 1);
                yield return Native2DLoaded(finite);
                object afterReset = Field(finite, "Playback");
                current.Dispose();
                Assert.That(Call(policy, "IsPlaying", afterReset), Is.True);
                Assert.That(Native2DBindings(audio).Where(play => play != null), Is.EqualTo(new[] { afterReset }));
                Assert.That(AudioListener.pause, Is.True);
                AssertQaAudioMuted();
            }
            finally
            {
                canceled?.Dispose();
                current?.Dispose();
                stale?.Dispose();
                Call(audio, "ClearNative2DSounds");
            }
        }
    }
}
#endif
