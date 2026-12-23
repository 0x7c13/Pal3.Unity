// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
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

    public sealed class BinkUnitTests
    {
        [Test]
        public void CpkSubStreamClampsBoundsAndSupportsAllSeekOrigins()
        {
            byte[] backing = Encoding.ASCII.GetBytes("0123456789ABCDEFGH");
            using var ms = new MemoryStream(backing);
            using var sub = new CpkSubStream(ms, baseOffset: 4, length: 8, leaveOpen: true);

            Assert.That(sub.CanRead, Is.True);
            Assert.That(sub.CanSeek, Is.True);
            Assert.That(sub.CanWrite, Is.False);
            Assert.That(sub.Length, Is.EqualTo(8));

            byte[] buf = new byte[4];
            Assert.That(sub.Read(buf, 0, 4), Is.EqualTo(4));
            Assert.That(Encoding.ASCII.GetString(buf), Is.EqualTo("4567"));
            Assert.That(sub.Position, Is.EqualTo(4));

            Assert.That(sub.Seek(-2, SeekOrigin.End), Is.EqualTo(6));
            byte[] tail = new byte[10];
            Assert.That(sub.Read(tail, 0, 10), Is.EqualTo(2));
            Assert.That(Encoding.ASCII.GetString(tail, 0, 2), Is.EqualTo("AB"));
            Assert.That(sub.Read(tail, 0, 10), Is.EqualTo(0));

            Assert.That(sub.Seek(1, SeekOrigin.Begin), Is.EqualTo(1));
            Assert.That(sub.Seek(2, SeekOrigin.Current), Is.EqualTo(3));
            Assert.That(sub.ReadByte(), Is.EqualTo((int)'7'));

            Assert.Throws<IOException>(() => sub.Seek(-1, SeekOrigin.Begin));
        }

        [Test]
        public void PcmRingBufferHandlesWrapAroundCorrectly()
        {
            var ring = new PcmRingBuffer(6);
            float[] input1 = { 1f, 2f, 3f, 4f };
            Assert.That(ring.Write(input1), Is.EqualTo(4));
            Assert.That(ring.AvailableRead, Is.EqualTo(4));

            float[] out1 = new float[2];
            Assert.That(ring.Read(out1), Is.EqualTo(2));
            Assert.That(out1, Is.EqualTo(new[] { 1f, 2f }));

            // Now 2 used, 4 free; write 5 -> clamps to 4 and wraps around
            float[] input2 = { 5f, 6f, 7f, 8f, 9f };
            Assert.That(ring.Write(input2), Is.EqualTo(4));
            Assert.That(ring.AvailableRead, Is.EqualTo(6));

            float[] out2 = new float[6];
            Assert.That(ring.Read(out2), Is.EqualTo(6));
            Assert.That(out2, Is.EqualTo(new[] { 3f, 4f, 5f, 6f, 7f, 8f }));
            Assert.That(ring.AvailableRead, Is.EqualTo(0));
        }

        [Test]
        public void PlaybackClockFallsBackToWallClockWhenAudioStopsProgressing()
        {
            const int sampleRate = 48000;
            var clock = new BinkPlaybackClock(hasAudio: true, sampleRate: sampleRate);

            // Advance normally for 0.5s with live audio
            long realFrames = 0;
            for (int i = 0; i < 30; i++)
            {
                realFrames += sampleRate / 60;
                clock.Advance(1.0 / 60.0, realFrames, underrunFrames: 0, droppedAudioFrames: 0,
                    hasBufferedAudio: true, isEndOfStream: false);
            }

            Assert.That(clock.IsWallClockFallbackActive, Is.False);
            Assert.That(clock.ElapsedSeconds, Is.EqualTo(0.5).Within(0.02));

            // Audio callback stops completely (e.g. device switch / reset failure) for 2 seconds
            for (int i = 0; i < 120; i++)
            {
                clock.Advance(1.0 / 60.0, realFrames, underrunFrames: 0, droppedAudioFrames: 0,
                    hasBufferedAudio: true, isEndOfStream: false);
            }

            Assert.That(clock.IsWallClockFallbackActive, Is.True);
            double elapsedBeforeResume = clock.ElapsedSeconds;
            Assert.That(elapsedBeforeResume, Is.GreaterThan(2.0),
                "Video clock must continue advancing instead of freezing at 0.5s when audio stops.");

            // A resumed callback cannot leave fallback before the owner discards stale PCM.
            realFrames += sampleRate / 60;
            double elapsedAfterResume = clock.Advance(1.0 / 60.0, realFrames, underrunFrames: 0, droppedAudioFrames: 0,
                hasBufferedAudio: true, isEndOfStream: false);
            Assert.That(clock.IsWallClockFallbackActive, Is.True);
            double discardedSeconds = elapsedAfterResume - (double)realFrames / sampleRate;
            clock.OnAudioResynchronized(realFrames, 0, discardedSeconds, exitWallClockFallback: true);
            elapsedAfterResume = clock.Advance(1.0 / 60.0, 0, 0, 0, true, false);
            Assert.That(clock.IsWallClockFallbackActive, Is.False);
            Assert.That(elapsedAfterResume, Is.GreaterThanOrEqualTo(elapsedBeforeResume),
                "Exiting wall-clock fallback must never roll video time backwards.");
        }

        [Test]
        public void PcmRingBufferSkipDiscardsOldestSamplesCorrectly()
        {
            var ring = new PcmRingBuffer(8);
            Assert.That(ring.Write(new[] { 1f, 2f, 3f, 4f, 5f, 6f }), Is.EqualTo(6));
            Assert.That(ring.Skip(4), Is.EqualTo(4));
            Assert.That(ring.AvailableRead, Is.EqualTo(2));

            float[] remaining = new float[4];
            Assert.That(ring.Read(remaining), Is.EqualTo(2));
            Assert.That(remaining[0], Is.EqualTo(5f));
            Assert.That(remaining[1], Is.EqualTo(6f));
        }

        [Test]
        public void OfflineDecoderCanDecodeChecksSupportedBink1Signatures()
        {
            byte[] valid = new byte[44];
            valid[0] = (byte)'B';
            valid[1] = (byte)'I';
            valid[2] = (byte)'K';
            valid[3] = (byte)'i';
            Assert.That(BinkOfflineDecoder.CanDecode(valid), Is.True);

            byte[] syntheticUnknown = new byte[44];
            syntheticUnknown[0] = (byte)'B';
            syntheticUnknown[1] = (byte)'I';
            syntheticUnknown[2] = (byte)'K';
            syntheticUnknown[3] = 0;
            Assert.That(BinkOfflineDecoder.CanDecode(syntheticUnknown), Is.False);

            Assert.That(BinkOfflineDecoder.CanDecode(new byte[10]), Is.False);
        }

        [Test]
        public void PlaybackClockExcludesUnderrunSilenceAndRecoversSyncAfterMainThreadStall()
        {
            const int sampleRate = 48000;
            var clock = new BinkPlaybackClock(hasAudio: true, sampleRate: sampleRate);

            // Play 0.3s normally
            long realFrames = 0;
            for (int i = 0; i < 18; i++)
            {
                realFrames += sampleRate / 60;
                clock.Advance(1.0 / 60.0, realFrames, underrunFrames: 0, droppedAudioFrames: 0,
                    hasBufferedAudio: true, isEndOfStream: false);
            }

            // Simulate a 1.0s main-thread stall: audio drains 0.784s real audio, then outputs 0.216s silence
            realFrames += (long)(0.784 * sampleRate);
            long underrunFrames = (long)(0.216 * sampleRate);

            double tAfterWake = clock.Advance(1.0, realFrames, underrunFrames, droppedAudioFrames: 0,
                hasBufferedAudio: false, isEndOfStream: false);

            double expectedRealAudioTime = (double)realFrames / sampleRate;
            Assert.That(clock.IsWallClockFallbackActive, Is.False);
            Assert.That(Math.Abs(tAfterWake - expectedRealAudioTime), Is.LessThan(0.005),
                "Clock must snap to real audio time rather than counting 216ms of silence padding.");
        }

        [Test]
        public void PlaybackClockPreservesContinuityAcrossSampleRateChange()
        {
            var clock = new BinkPlaybackClock(hasAudio: true, sampleRate: 48000);

            // Advance 1.0s at 48kHz
            clock.Advance(1.0, realAudioFramesConsumed: 48000, underrunFrames: 0, droppedAudioFrames: 0,
                hasBufferedAudio: true, isEndOfStream: false);
            Assert.That(clock.ElapsedSeconds, Is.EqualTo(1.0).Within(0.001));

            // Switch to 44.1kHz with 0.25s of discarded old-rate buffered audio
            clock.OnSampleRateChanged(newSampleRate: 44100, realAudioFramesBeforeSwitch: 48000,
                droppedAudioFramesBeforeSwitch: 0, discardedBufferedSeconds: 0.25);

            // Advance 0.5s at 44.1kHz -> timeline should be at 1.0 + 0.25 + 0.5 = 1.75s
            double t = clock.Advance(0.5, realAudioFramesConsumed: 22050, underrunFrames: 0, droppedAudioFrames: 0,
                hasBufferedAudio: true, isEndOfStream: false);
            Assert.That(t, Is.EqualTo(1.75).Within(0.005));
        }
    }
}
