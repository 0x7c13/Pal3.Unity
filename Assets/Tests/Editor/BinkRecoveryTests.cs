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
        [TestCase('b')]
        [TestCase('i')]
        public void BundleRefillsPreserveUnreadBlockTypesAcrossRows(char version)
        {
            // Three solid 8x8 blocks. One type bundle covers all three rows,
            // but the color bundle has to be refilled at every row.
            var info = new BinkVideoInfo(version, 8, 24, 1, 30, 1, 0, false, false, Array.Empty<BinkAudioTrackInfo>());
            var decoder = new BinkVideoDecoder(info);
            var packet = new byte[40];
            int bit = 0;
            void WriteBits(int value, int count)
            {
                for (int i = 0; i < count; i++, bit++)
                    packet[bit >> 3] |= (byte)(((value >> i) & 1) << (bit & 7));
            }

            if (version == 'b')
            {
                WriteBits(3, 13);
                WriteBits(0x555, 12);
            }
            else
            {
                bit = 32 + 23 * 4; // Plane size and identity Huffman trees.
                WriteBits(3, 10);
                WriteBits(1, 1);
                WriteBits(6, 4);
                WriteBits(0, 9); // No scaled blocks.
            }

            for (int row = 1; row <= 3; row++)
            {
                WriteBits(1, version == 'b' ? 13 : 10);
                if (version != 'b')
                    WriteBits(1, 1);
                WriteBits(row * 0x11, 8);
                if (row == 1)
                    bit += version == 'b' ? 8 * 13 : 6 * 10; // Other bundles are empty.
            }

            decoder.DecodeFrame(packet.AsSpan(0, ((bit + 31) / 32) * 4));
            for (int y = 0; y < info.Height; y++)
                Assert.That(decoder.YPlane[y * decoder.YStride + 7], Is.EqualTo((1 + y / 8) * 0x11));
        }

        [Test]
        public void ConstantChromaCoversTheLastPixelOfOddSizedFrames()
        {
            var info = new BinkVideoInfo('k', 3, 3, 1, 30, 1, 0, false, true, Array.Empty<BinkAudioTrackInfo>());
            var decoder = new BinkVideoDecoder(info);
            // Each 32-bit aligned plane starts with a fill bit and an 8-bit value.
            decoder.DecodeFrame(new byte[] { 0, 0, 0, 0, 201, 0, 0, 0, 1, 1, 0, 0, 1, 1, 0, 0 });
            var pixels = new byte[3 * 3 * 4];
            decoder.CopyRgba32(pixels);
            for (int i = 0; i < pixels.Length; i += 4)
                Assert.That(pixels.AsSpan(i, 4).ToArray(), Is.EqualTo(new byte[] { 100, 100, 100, 255 }));
        }

        [TestCase('i', 0, 255, 185)]
        [TestCase('k', 16, 235, 176)]
        public void RgbaConversionUsesSharedChromaAndAnOddTrailingPixel(char version, byte dark, byte light, byte green)
        {
            var info = new BinkVideoInfo(version, 3, 1, 1, 30, 1, 0, false, false, Array.Empty<BinkAudioTrackInfo>());
            var decoder = new BinkVideoDecoder(info);
            decoder.YPlane[0] = 16;
            decoder.YPlane[1] = 235;
            decoder.YPlane[2] = 128;
            decoder.UPlane[0] = decoder.VPlane[0] = 128;
            decoder.UPlane[1] = 255;
            decoder.VPlane[1] = 0;

            byte[] rgba = new byte[12];
            decoder.CopyRgba32(rgba);
            Assert.That(rgba, Is.EqualTo(new byte[] { dark, dark, dark, 255, light, light, light, 255, 0, green, 255, 255 }));
            Assert.Throws<ArgumentException>(() => decoder.CopyRgba32(new byte[11]));
        }

        [Test]
        public void RgbaConversionUsesPaddedAlphaAndChromaStridesOnOddRows()
        {
            var info = new BinkVideoInfo('k', 3, 3, 1, 30, 1, 0, true, false, Array.Empty<BinkAudioTrackInfo>());
            var decoder = new BinkVideoDecoder(info);
            for (int y = 0; y < 3; y++)
            {
                for (int x = 0; x < 3; x++)
                {
                    decoder.YPlane[y * decoder.YStride + x] = (byte)(100 + y);
                    decoder.AlphaPlane[y * decoder.YStride + x] = (byte)(y * 3 + x);
                }
            }
            decoder.UPlane[0] = 138;
            decoder.UPlane[1] = 128;
            decoder.UPlane[decoder.UvStride] = 118;
            decoder.UPlane[decoder.UvStride + 1] = 128;
            Array.Fill(decoder.VPlane, (byte)128);

            byte[] rgba = new byte[36];
            decoder.CopyRgba32(rgba);
            Assert.That(rgba, Is.EqualTo(new byte[]
            {
                100, 97, 118, 0, 100, 97, 118, 1, 100, 100, 100, 2,
                101, 98, 119, 3, 101, 98, 119, 4, 101, 101, 101, 5,
                102, 105, 84, 6, 102, 105, 84, 7, 102, 102, 102, 8
            }));
        }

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

        [Test]
        public void SynchronousAudioMatchesBufferedSamplesAcrossRateChanges()
        {
            var received = new float[48000 * 2];
            var expected = new float[received.Length];
            int count = 0;
            void Receive(ReadOnlySpan<float> samples)
            {
                samples.CopyTo(received.AsSpan(count));
                count += samples.Length;
            }

            using var buffered = new BinkMediaPlayer(OpenMovieStream("END2.bik"));
            using var direct = new BinkMediaPlayer(OpenMovieStream("END2.bik"), Receive);
            foreach (int rate in new[] { 48000, 44100, 48000 })
            {
                buffered.SetOutputSampleRate(rate);
                Assert.That(direct.SetOutputSampleRate(rate), Is.Zero);
                // Some video frames carry no audio. Compare each packet and require PCM at each rate.
                int total = 0;
                for (int frame = 0; frame < 8; frame++)
                {
                    count = 0;
                    Assert.That(buffered.DecodeNextFrame(), Is.True);
                    Assert.That(direct.DecodeNextFrame(), Is.True);
                    int read = buffered.ReadAudioSamples(expected);
                    total += read;
                    Assert.That(count, Is.EqualTo(read));
                    Assert.That(received.AsSpan(0, count).SequenceEqual(expected.AsSpan(0, read)), Is.True);
                    Assert.That(direct.BufferedAudioSamples, Is.Zero);
                    Assert.That(direct.ReadAudioSamples(expected), Is.Zero);
                    Assert.That(direct.DroppedAudioFrames, Is.Zero);
                }
                Assert.That(total, Is.Positive);
            }
        }

        private static RecoveryPlayback OpenOriginalMovie(string movie = "Pal3op.bik") =>
            new(OpenMovieStream(movie));

        private static Stream OpenMovieStream(string movie)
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
            return files.OpenRead(@"movie_end.cpk\movie\" + movie);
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
