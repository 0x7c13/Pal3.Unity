// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using Audio;
    using BattleEditor;
    using Core.Contract.Constants;
    using Core.DataReader.Cpk;
    using Core.FileSystem;
    using Engine.DataLoader;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using Object = UnityEngine.Object;

    public sealed class StreamingMusicTests
    {
        private static void WaitForMusic(StreamingMusic music)
        {
            Assert.That(SpinWait.SpinUntil(() => music.Ready, TimeSpan.FromSeconds(10)), Is.True);
            Assert.That(music.Error, Is.Null);
        }

        [Test, Category("LocalGameData")]
        public void PackedMusicSurvivesRapidSeeksAndWrapsWithoutLosingItsFirstBlock()
        {
            string root = Environment.GetEnvironmentVariable(BattleData.Variant + "_TEST_DATA_ROOT");
            if (!Directory.Exists(root))
                Assert.Ignore("Original local data unavailable.");
            var hash = new Crc32Hash();
            hash.Init();
            var files = new CpkFileSystem(root, hash, 936);
            files.Mount(FileConstants.MusicCpkFileRelativePath, 936);
            string path = FileConstants.GetMusicFileVirtualPath(BattleData.Variant == "PAL3" ? "PI24" : "P54");
            using Stream stream = files.OpenRead(path);
            using var music = new StreamingMusic(() => stream);
            WaitForMusic(music);
            // Unity prefetches 0.8 seconds synchronously on the tested mixer.
            const int prefetchSamples = 44100 * 2 * 8 / 10;
            var intro = new float[prefetchSamples];
            music.Read(intro);
            Assert.That(intro.All(value => value is >= -1f and <= 1f), Is.True);

            music.PrepareSeek(44100 * 5);
            WaitForMusic(music);
            music.Seek(44100 * 5);
            Assert.That(music.Ready, Is.True, "Unity must reuse the prepared seek.");
            var positioned = new float[prefetchSamples];
            music.Read(positioned);
            Assert.That(positioned.Skip(prefetchSamples / 2).Any(value => Math.Abs(value) > .001f), Is.True);

            music.Seek(44100 * 2);
            music.Seek(music.FrameCount - 1024);
            var tail = new float[2048];
            music.Read(tail); // May underrun while the seek is in flight.
            WaitForMusic(music);
            music.Seek(0); // Unity loop notification at the expected frame.
            Assert.That(music.Ready, Is.True);
            var wrapped = new float[intro.Length];
            music.Read(wrapped);
            Assert.That(wrapped, Is.EqualTo(intro));
            music.Dispose();
            Assert.That(SpinWait.SpinUntil(() => !stream.CanRead, TimeSpan.FromSeconds(5)), Is.True);
            Array.Fill(wrapped, 1f);
            music.Read(wrapped);
            Assert.That(wrapped.All(sample => sample == 0), Is.True);
        }

        [Test]
        public void InvalidMusicReportsFailureAndReleasesTheInput()
        {
            using var stream = new MemoryStream(new byte[256]);
            using var music = new StreamingMusic(() => stream);
            Assert.That(SpinWait.SpinUntil(() => music.Ready, TimeSpan.FromSeconds(5)), Is.True);
            Assert.That(music.Error, Is.Not.Null);
            Assert.That(stream.CanRead, Is.False);
        }

        [UnityTest, Category("LocalGameData"), Timeout(30000)]
        public IEnumerator StreamedWaveInvokesTheLoaderCallbackWithAClip()
        {
            string root = Environment.GetEnvironmentVariable(BattleData.Variant + "_TEST_DATA_ROOT");
            if (!Directory.Exists(root))
                Assert.Ignore("Original local data unavailable.");
            yield return CheckStreamedWave(root, "wa029.wav", 33792);
            yield return CheckStreamedWave(root, "wc030.wav", 54069);
        }

        private static IEnumerator CheckStreamedWave(string root, string fileName, int frames)
        {
            string path = Path.Combine(root, "snd", BattleData.Variant == "PAL3" ? fileName : fileName.ToUpperInvariant());
            AudioClip clip = null;
            int callbacks = 0;
            try
            {
                yield return AudioClipLoader.LoadAudioClipAsync(path, AudioType.WAV, true, loaded =>
                {
                    callbacks++;
                    clip = loaded;
                });
                Assert.That(callbacks, Is.EqualTo(1));
                Assert.That(clip, Is.Not.Null);
                Assert.That(WaveClipLoader.GetDurationSeconds(clip), Is.EqualTo((double)frames / 22050).Within(1e-8));
                if (AudioSettings.GetConfiguration().sampleRate != 0)
                {
                    Assert.That(clip.samples, Is.EqualTo(frames));
                    Assert.That(clip.frequency, Is.EqualTo(22050));
                }
            }
            finally
            {
                if (clip != null)
                    Object.DestroyImmediate(clip);
            }
        }

        [TestCase(8, 1)]
        [TestCase(16, 2)]
        public void WaveBlocksRetainBothSidesOfTheBoundary(int bits, int channels)
        {
            const int frames = 262147;
            int stride = channels * bits / 8;
            using var data = new MemoryStream();
            using var writer = new BinaryWriter(data, System.Text.Encoding.ASCII, leaveOpen: true);
            writer.Write("RIFF".ToCharArray());
            writer.Write(36 + frames * stride);
            writer.Write("WAVEfmt ".ToCharArray());
            writer.Write(16);
            writer.Write((ushort)1);
            writer.Write((ushort)channels);
            writer.Write(44100);
            writer.Write(44100 * stride);
            writer.Write((ushort)stride);
            writer.Write((ushort)bits);
            writer.Write("data".ToCharArray());
            writer.Write(frames * stride);
            // Repeat at periods that do not divide the decoder block size.
            for (int i = 0; i < frames * channels; i++)
            {
                if (bits == 8)
                    writer.Write((byte)(i % 251));
                else
                    writer.Write((short)(i % 32749));
            }
            data.Position = 0;
            using var wave = new WaveClipLoader(() => data);
            AudioClip clip = null;
            try
            {
                Assert.That(SpinWait.SpinUntil(() => wave.TryLoad(out clip), TimeSpan.FromSeconds(5)), Is.True);
                Assert.That(clip, Is.Not.Null);
                Assert.That(WaveClipLoader.GetDurationSeconds(clip), Is.EqualTo((double)frames / 44100).Within(1e-8));
                if (AudioSettings.GetConfiguration().sampleRate == 0)
                {
                    Assert.That(clip.samples, Is.Zero, "The disabled Unity mixer has no native PCM storage.");
                    return;
                }
                Assert.That(clip.samples, Is.EqualTo(frames));
                var samples = new float[frames * channels];
                Assert.That(clip.GetData(samples, 0), Is.True);
                for (int i = 0; i < samples.Length; i++)
                {
                    float expected = bits == 8 ? (i % 251 - 128) / 128f : i % 32749 / 32768f;
                    if (Math.Abs(samples[i] - expected) > .0001f)
                        Assert.Fail($"Incorrect PCM at {i}: {samples[i]} vs {expected}");
                }
            }
            finally
            {
                if (clip != null)
                    Object.DestroyImmediate(clip);
            }
        }
    }
}
