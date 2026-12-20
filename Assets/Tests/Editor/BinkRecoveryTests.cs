// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Bink.Tests
{
    using System;
    using System.IO;
    using System.Text;
    using Core.DataReader.Bink;
    using Core.DataReader.Cpk;
    using Core.FileSystem;
    using NUnit.Framework;

    public sealed class BinkRecoveryTests
    {
        [TestCase(2.0)]
        [TestCase(5.0)]
        public void JointPauseDoesNotAdvancePastUnchangedAudio(double pauseSeconds)
        {
            var clock = new BinkPlaybackClock(true, 48000);
            clock.Advance(1.0, 48000, 0, 0, true, false);

            double elapsed = clock.Advance(pauseSeconds, 48000, 0, 0, true, false);

            Assert.That(clock.IsWallClockFallbackActive, Is.False);
            Assert.That(elapsed, Is.InRange(1.0, 1.05),
                "A single stalled frame must not skip the video ahead of unplayed PCM.");
        }

        [Test]
        public void NewAudioCounterCannotExitFallbackWithoutQueueResynchronization()
        {
            var clock = new BinkPlaybackClock(true, 48000);
            clock.Advance(1.0, 48000, 0, 0, true, false);
            for (int i = 0; i < 60; i++)
            {
                clock.Advance(1.0 / 60.0, 48000, 0, 0, true, false);
            }

            Assert.That(clock.IsWallClockFallbackActive, Is.True);
            double before = clock.ElapsedSeconds;

            // The callback resumes after the owner checked whether to resynchronize PCM.
            clock.Advance(1.0 / 60.0, 49024, 0, 0, true, false);

            Assert.That(clock.IsWallClockFallbackActive, Is.True,
                "Only the owner that discards stale PCM may exit wall-clock fallback.");
            Assert.That(clock.GetAudioClockSeconds(49024, 0), Is.EqualTo(49024.0 / 48000.0).Within(1e-9),
                "Do not hide stale PCM by artificially increasing its media timestamp.");
            Assert.That(clock.ElapsedSeconds, Is.GreaterThanOrEqualTo(before));
        }

        [TestCase(2.0)]
        [TestCase(5.0)]
        public void OriginalMovieContinuesImmediatelyAfterJointPause(double pauseSeconds)
        {
            using var playback = OpenOriginalMovie();
            playback.PlayFor(1.0);
            double before = playback.Clock.ElapsedSeconds;

            playback.Step(pauseSeconds);

            Assert.That(playback.Clock.ElapsedSeconds - before, Is.InRange(0.0, 0.05));
            Assert.That(playback.Player.DroppedAudioFrames, Is.Zero);
            int frameBeforeResume = playback.PresentedFrame;
            playback.PlayFor(1.0);

            Assert.That(playback.PresentedFrame - frameBeforeResume, Is.GreaterThanOrEqualTo(25));
            Assert.That(Math.Abs(playback.Clock.ElapsedSeconds - playback.ActualAudioSeconds), Is.LessThan(0.05));
            Assert.That(playback.Player.DroppedAudioFrames, Is.Zero);
        }

        [Test]
        public void OriginalMovieResynchronizesWhenCallbackResumesBetweenRecoveryReads()
        {
            using var playback = OpenOriginalMovie();
            playback.PlayFor(1.0);
            for (int i = 0; i < 66; i++)
            {
                playback.Step(1.0 / 60.0);
            }

            Assert.That(playback.Clock.IsWallClockFallbackActive, Is.True);

            // Reproduce the old two-read race: recovery was checked before this callback,
            // but Advance observes the new counter. No PCM has been discarded yet.
            playback.PullAudio(1024.0 / 48000.0);
            playback.Clock.Advance(1.0 / 60.0, playback.Bridge.RealFramesConsumed,
                playback.Bridge.UnderrunFrames, playback.Player.DroppedAudioFrames,
                playback.Player.BufferedAudioSamples > 0, playback.Player.IsEndOfStream);

            Assert.That(playback.Clock.IsWallClockFallbackActive, Is.True);
            int before = playback.PresentedFrame;
            playback.PlayFor(3.0);

            Assert.That(playback.Clock.IsWallClockFallbackActive, Is.False);
            Assert.That(playback.PresentedFrame - before, Is.GreaterThanOrEqualTo(85));
            Assert.That(Math.Abs(playback.Clock.ElapsedSeconds - playback.ActualAudioSeconds), Is.LessThan(0.05),
                "Compare against PCM actually read or discarded, not just the rebased clock.");
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(6)]
        public void MovieVolumeScalesDecodedAudioWithoutStoppingItsClock(int channels)
        {
            // Pal3op starts with more than ten seconds of near-silence.
            // END2 has audible PCM from the first buffer in both games.
            using var reference = OpenOriginalMovie("END2.bik");
            using var playback = OpenOriginalMovie("END2.bik");
            var full = new float[channels * 1600];
            var scaled = new float[full.Length];
            foreach (float volume in new[] { .25f, 0f, 1f })
            {
                playback.Bridge.Volume = volume;
                long before = playback.Bridge.RealFramesConsumed;
                Assert.That(reference.Player.DecodeNextFrame(), Is.True);
                Assert.That(playback.Player.DecodeNextFrame(), Is.True);
                reference.Bridge.FillAudioBuffer(full, channels);
                playback.Bridge.FillAudioBuffer(scaled, channels);
                Assert.That(Array.Exists(full, sample => Math.Abs(sample) > .0001f), Is.True);
                Assert.That(scaled, Is.EqualTo(Array.ConvertAll(full, sample => sample * volume)).Within(.000001f));
                Assert.That(playback.Bridge.RealFramesConsumed, Is.GreaterThan(before));
                Assert.That(playback.Bridge.RealFramesConsumed, Is.EqualTo(reference.Bridge.RealFramesConsumed));
                Assert.That(playback.Bridge.UnderrunFrames, Is.EqualTo(reference.Bridge.UnderrunFrames));
            }
        }

        private static RecoveryPlayback OpenOriginalMovie(string movie = "Pal3op.bik")
        {
            string root = Environment.GetEnvironmentVariable("PAL3_STEAM_ROOT");
            if (string.IsNullOrEmpty(root) || !File.Exists(Path.Combine(root, "movie", "movie_end.cpk")))
            {
                Assert.Ignore("Set PAL3_STEAM_ROOT to run original Bink recovery regressions.");
            }

#if !UNITY_EDITOR
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
#endif
            var hash = new Crc32Hash();
            hash.Init();
            var files = new CpkFileSystem(root, hash, 936);
            files.Mount(Path.Combine("movie", "movie_end.cpk"), 936);
            return new RecoveryPlayback(files.OpenRead(@"movie_end.cpk\movie\" + movie));
        }

        private sealed class RecoveryPlayback : IDisposable
        {
            private const int SampleRate = 48000;
            private const int DspFrames = 1024;
            private readonly float[] _audio = new float[DspFrames * 2];
            private double _audioRemainder;

            public BinkMediaPlayer Player
            {
                get;
            }

            public BinkAudioOutputBridge Bridge { get; } = new();

            public BinkPlaybackClock Clock { get; } = new(true, SampleRate);

            public int PresentedFrame
            {
                get; private set;
            }

            public double ActualAudioSeconds
            {
                get; private set;
            }

            public RecoveryPlayback(Stream stream)
            {
                Player = new BinkMediaPlayer(stream, SampleRate);
                Bridge.Bind(Player);
                Assert.That(Player.DecodeNextFrame(), Is.True);
            }

            public void PullAudio(double seconds)
            {
                _audioRemainder += seconds * SampleRate;
                while (_audioRemainder >= DspFrames)
                {
                    long before = Bridge.RealFramesConsumed;
                    Bridge.FillAudioBuffer(_audio, 2);
                    ActualAudioSeconds += (double)(Bridge.RealFramesConsumed - before) / SampleRate;
                    _audioRemainder -= DspFrames;
                }
            }

            public void PlayFor(double seconds)
            {
                for (int i = 0; i < (int)Math.Round(seconds * 60); i++)
                {
                    PullAudio(1.0 / 60.0);
                    Step(1.0 / 60.0);
                }
            }

            public void Step(double deltaTime)
            {
                long realFrames = Bridge.RealFramesConsumed;
                long underrunFrames = Bridge.UnderrunFrames;
                if (Clock.IsWallClockFallbackActive && realFrames > Clock.LastObservedRealFrames)
                {
                    Bridge.Unbind();
                    long consumed = Bridge.RealFramesConsumed;
                    long dropped = Player.ConsumeDroppedAudioFrames();
                    double lag = Clock.ElapsedSeconds - Clock.GetAudioClockSeconds(consumed, dropped);
                    double discarded = lag > 0.0
                        ? Player.DiscardBufferedAudioFrames((int)Math.Round(lag * SampleRate))
                        : 0.0;
                    ActualAudioSeconds += discarded;
                    Clock.OnAudioResynchronized(consumed, dropped, discarded, true);
                    Bridge.Bind(Player);
                    realFrames = Bridge.RealFramesConsumed;
                    underrunFrames = Bridge.UnderrunFrames;
                }

                double before = Clock.ElapsedSeconds;
                double elapsed = Clock.Advance(deltaTime, realFrames, underrunFrames,
                    Player.DroppedAudioFrames, Player.BufferedAudioSamples > 0, Player.IsEndOfStream);
                Assert.That(elapsed, Is.GreaterThanOrEqualTo(before));
                int target = Math.Min(Player.Info.FrameCount - 1, (int)Math.Floor(elapsed / Player.FrameDurationSeconds));
                while (PresentedFrame < target && Player.DecodeNextFrame())
                {
                    PresentedFrame++;
                }
            }

            public void Dispose()
            {
                Bridge.Unbind();
                Player.Dispose();
            }
        }
    }
}
