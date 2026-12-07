// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Bink.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using System.Text;
    using Core.DataReader.Bink;
    using Core.DataReader.Cpk;
    using Core.FileSystem;
    using NUnit.Framework;

    public sealed class SteamPal3BinkIntegrationTests
    {
        private static string GetPal3RootOrIgnore()
        {
            string root = Environment.GetEnvironmentVariable("PAL3_STEAM_ROOT");
            if (string.IsNullOrEmpty(root))
            {
                string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string[] candidates =
                {
                    Path.Combine(userProfile, "Library", "Application Support", "Steam", "steamapps", "common", "PAL3"),
                    Path.Combine(userProfile, ".local", "share", "Steam", "steamapps", "common", "PAL3"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam", "steamapps", "common", "PAL3"),
                };
                root = candidates.FirstOrDefault(HasMovieCpks);
            }

            if (string.IsNullOrEmpty(root) || !HasMovieCpks(root))
            {
                Assert.Ignore("Steam PAL3 movie CPKs not found (set PAL3_STEAM_ROOT to run real-asset verification).");
            }

            return root;
        }

        private static bool HasMovieCpks(string root)
        {
            if (string.IsNullOrEmpty(root))
            {
                return false;
            }

            string movieDir = Path.Combine(root, "movie");
            return Directory.Exists(movieDir) &&
                File.Exists(Path.Combine(movieDir, "movie.cpk")) &&
                File.Exists(Path.Combine(movieDir, "movie_end.cpk"));
        }

        private static string GetFfmpegPathOrIgnore()
        {
            string envPath = Environment.GetEnvironmentVariable("PAL3_FFMPEG");
            if (!string.IsNullOrEmpty(envPath) && File.Exists(envPath))
            {
                return envPath;
            }

            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            string[] names = OperatingSystem.IsWindows() ? new[] { "ffmpeg.exe", "ffmpeg" } : new[] { "ffmpeg" };
            foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                foreach (string name in names)
                {
                    string candidate = Path.Combine(dir, name);
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }

            Assert.Ignore("ffmpeg binary not found on PATH (or set PAL3_FFMPEG); skipping reference comparison.");
            return string.Empty;
        }

        private static CpkFileSystem MountMovieFileSystem(string root)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var hash = new Crc32Hash();
            hash.Init();
            var fs = new CpkFileSystem(root, hash, 936);
            fs.Mount(Path.Combine("movie", "movie.cpk"), 936);
            fs.Mount(Path.Combine("movie", "movie_end.cpk"), 936);
            return fs;
        }

        [Test]
        public void All60SteamPal3BikFilesDecodeCompletelyWithZeroErrors()
        {
            string root = GetPal3RootOrIgnore();
            CpkFileSystem fs = MountMovieFileSystem(root);

            IList<string> bikFiles = fs.Search(".bik")
                .Where(p => p.EndsWith(".bik", StringComparison.OrdinalIgnoreCase))
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();

            Assert.That(bikFiles.Count, Is.EqualTo(60), "Expected 60 .bik entries across movie.cpk and movie_end.cpk.");

            long totalFrames = 0;
            var sw = Stopwatch.StartNew();

            foreach (string virtualPath in bikFiles)
            {
                using Stream stream = fs.OpenRead(virtualPath);
                using var player = new BinkMediaPlayer(stream, outputSampleRate: 48000, leaveOpen: true);

                int decodedFrames = 0;
                float[] audioScratch = new float[8192];
                while (player.DecodeNextFrame())
                {
                    decodedFrames++;
                    while (player.ReadAudioSamples(audioScratch) > 0)
                    {
                    }
                }

                Assert.That(decodedFrames, Is.EqualTo(player.Info.FrameCount),
                    $"Frame count mismatch for {virtualPath}");
                totalFrames += decodedFrames;
            }

            sw.Stop();
            double fps = totalFrames / sw.Elapsed.TotalSeconds;
            TestContext.Out.WriteLine($"Decoded all {bikFiles.Count} .bik files ({totalFrames} frames) in {sw.Elapsed.TotalSeconds:F2}s ({fps:F1} fps).");
            Assert.That(fps, Is.GreaterThan(30.0));
        }

        [Test]
        public void RepresentativeBikVideoAndAudioMatchFfmpegReference()
        {
            string root = GetPal3RootOrIgnore();
            string ffmpegPath = GetFfmpegPathOrIgnore();

            CpkFileSystem fs = MountMovieFileSystem(root);
            IList<string> allBiks = fs.Search(".bik")
                .Where(p => p.EndsWith(".bik", StringComparison.OrdinalIgnoreCase))
                .ToList();

            // Select representative files covering all 4 resolutions + 22050 stereo, 44100 stereo, 22050 mono
            var targets = new List<string>
            {
                @"movie_end.cpk\movie\LOGO.bik",
                @"movie.cpk\movie\1A.bik",
                @"movie.cpk\movie\2M1.bik",
                @"movie.cpk\2DEFFECT\t102.BIK",
                @"movie_end.cpk\movie\Pal3op.bik",
            };

            string sr44100 = FindFirstMatching(fs, allBiks, info => info.AudioTracks.Length > 0 && info.AudioTracks[0].SampleRate == 44100);
            string mono = FindFirstMatching(fs, allBiks, info => info.AudioTracks.Length > 0 && info.AudioTracks[0].Channels == 1);
            if (sr44100 != null && !targets.Contains(sr44100, StringComparer.OrdinalIgnoreCase)) targets.Add(sr44100);
            if (mono != null && !targets.Contains(mono, StringComparer.OrdinalIgnoreCase)) targets.Add(mono);

            foreach (string virtualPath in targets)
            {
                VerifySingleVideoAndAudioAgainstFfmpeg(fs, ffmpegPath, virtualPath, maxFramesToCompare: 90);
            }
        }

        private static string FindFirstMatching(CpkFileSystem fs, IList<string> paths, Func<BinkVideoInfo, bool> predicate)
        {
            foreach (string p in paths)
            {
                using Stream s = fs.OpenRead(p);
                using var d = new BinkDemuxer(s, leaveOpen: true);
                if (predicate(d.Info))
                {
                    return p;
                }
            }
            return null;
        }

        private static void VerifySingleVideoAndAudioAgainstFfmpeg(CpkFileSystem fs, string ffmpegPath, string virtualPath, int maxFramesToCompare)
        {
            using Stream stream = fs.OpenRead(virtualPath);
            using var demuxer = new BinkDemuxer(stream, leaveOpen: true);
            BinkVideoInfo info = demuxer.Info;
            var videoDecoder = new BinkVideoDecoder(info);
            var audioDecoder = info.AudioTracks.Length > 0 ? new BinkAudioDecoder(info, info.AudioTracks[0]) : null;

            int framesToCompare = Math.Min(maxFramesToCompare, info.FrameCount);

            // Decode reference YUV420P frames from ffmpeg
            byte[] refYuv = RunFfmpegPipe(fs, ffmpegPath, virtualPath,
                $"-v error -i pipe:0 -vframes {framesToCompare} -f rawvideo -pix_fmt yuv420p pipe:1");

            // Decode reference float32 PCM (at native sample rate & channels) from ffmpeg across entire clip
            byte[] refAudioBytes = RunFfmpegPipe(fs, ffmpegPath, virtualPath,
                "-v error -i pipe:0 -vn -f f32le -acodec pcm_f32le pipe:1");

            int ySize = info.Width * info.Height;
            int uvWidth = info.Width >> 1;
            int uvHeight = info.Height >> 1;
            int uvSize = uvWidth * uvHeight;
            int frameBytes = ySize + 2 * uvSize;
            Assert.That(refYuv.Length, Is.EqualTo(framesToCompare * frameBytes), $"Reference YUV size mismatch for {virtualPath}");

            double ySeSum = 0, uSeSum = 0, vSeSum = 0;
            int yMaxDiff = 0, uMaxDiff = 0, vMaxDiff = 0;

            var ourAudio = new List<float>(refAudioBytes.Length / 4);
            float[] audioScratch = audioDecoder != null
                ? new float[Math.Max(audioDecoder.MaxBlockOutputSamples * 4, (int)info.AudioTracks[0].MaxPacketSize)]
                : Array.Empty<float>();

            int frameIdx = 0;
            while (demuxer.TryReadNextFrame(out ReadOnlySpan<byte> frameBuf, out BinkPacketSlice vSlice, out ReadOnlySpan<BinkPacketSlice> aSlices, out _))
            {
                if (audioDecoder != null && aSlices.Length > 0 && aSlices[0].Length > 0)
                {
                    int floats = audioDecoder.DecodePacket(frameBuf.Slice(aSlices[0].Offset, aSlices[0].Length), audioScratch);
                    for (int i = 0; i < floats; i++)
                    {
                        ourAudio.Add(audioScratch[i]);
                    }
                }

                if (frameIdx < framesToCompare)
                {
                    videoDecoder.DecodeFrame(frameBuf.Slice(vSlice.Offset, vSlice.Length));
                    int refOffset = frameIdx * frameBytes;
                    AccumulatePlaneDiff(videoDecoder.YPlane, videoDecoder.YStride, refYuv, refOffset, info.Width, info.Height, ref ySeSum, ref yMaxDiff);
                    AccumulatePlaneDiff(videoDecoder.UPlane, videoDecoder.UvStride, refYuv, refOffset + ySize, uvWidth, uvHeight, ref uSeSum, ref uMaxDiff);
                    AccumulatePlaneDiff(videoDecoder.VPlane, videoDecoder.UvStride, refYuv, refOffset + ySize + uvSize, uvWidth, uvHeight, ref vSeSum, ref vMaxDiff);
                }

                frameIdx++;
            }

            double yPsnr = ComputePsnr(ySeSum, (double)framesToCompare * ySize);
            double uPsnr = ComputePsnr(uSeSum, (double)framesToCompare * uvSize);
            double vPsnr = ComputePsnr(vSeSum, (double)framesToCompare * uvSize);

            // Compare PCM audio
            int refSampleCount = refAudioBytes.Length / 4;
            int commonSamples = Math.Min(refSampleCount, ourAudio.Count);
            double sigPower = 0, errPower = 0;
            double sumA = 0, sumB = 0, sumAA = 0, sumBB = 0, sumAB = 0;
            for (int i = 0; i < commonSamples; i++)
            {
                float r = BitConverter.ToSingle(refAudioBytes, i * 4);
                float o = ourAudio[i];
                double d = r - o;
                sigPower += (double)r * r;
                errPower += d * d;
                sumA += r;
                sumB += o;
                sumAA += (double)r * r;
                sumBB += (double)o * o;
                sumAB += (double)r * o;
            }

            double audioSnr = errPower == 0 ? 120.0 : 10.0 * Math.Log10(sigPower / errPower);
            double denom = Math.Sqrt((sumAA - sumA * sumA / commonSamples) * (sumBB - sumB * sumB / commonSamples));
            double corr = denom > 0 ? (sumAB - sumA * sumB / commonSamples) / denom : 1.0;

            TestContext.Out.WriteLine(
                $"{virtualPath} ({info.Width}x{info.Height}, sr={info.AudioTracks[0].SampleRate} ch={info.AudioTracks[0].Channels}): " +
                $"PSNR Y={yPsnr:F2}dB(max={yMaxDiff}) U={uPsnr:F2}dB(max={uMaxDiff}) V={vPsnr:F2}dB(max={vMaxDiff}) | " +
                $"Audio samples={ourAudio.Count}/{refSampleCount} SNR={audioSnr:F2}dB corr={corr:F6}");

            Assert.That(yPsnr, Is.GreaterThanOrEqualTo(45.0), $"Y PSNR too low for {virtualPath}");
            Assert.That(uPsnr, Is.GreaterThanOrEqualTo(45.0), $"U PSNR too low for {virtualPath}");
            Assert.That(vPsnr, Is.GreaterThanOrEqualTo(45.0), $"V PSNR too low for {virtualPath}");
            Assert.That(Math.Abs(ourAudio.Count - refSampleCount), Is.LessThanOrEqualTo(info.AudioTracks[0].Channels * 2048),
                $"Audio sample count mismatch for {virtualPath}");
            Assert.That(audioSnr, Is.GreaterThanOrEqualTo(45.0), $"Audio SNR too low for {virtualPath}");
            Assert.That(corr, Is.GreaterThanOrEqualTo(0.999), $"Audio correlation too low for {virtualPath}");
        }

        private static void AccumulatePlaneDiff(byte[] our, int stride, byte[] refBuf, int refOff, int w, int h, ref double seSum, ref int maxDiff)
        {
            for (int y = 0; y < h; y++)
            {
                int ourRow = y * stride;
                int refRow = refOff + y * w;
                for (int x = 0; x < w; x++)
                {
                    int diff = Math.Abs(our[ourRow + x] - refBuf[refRow + x]);
                    seSum += diff * diff;
                    if (diff > maxDiff)
                    {
                        maxDiff = diff;
                    }
                }
            }
        }

        private static double ComputePsnr(double seSum, double totalPixels)
        {
            if (seSum == 0.0)
            {
                return 120.0;
            }
            double mse = seSum / totalPixels;
            return 10.0 * Math.Log10((255.0 * 255.0) / mse);
        }

        private static byte[] RunFfmpegPipe(CpkFileSystem fs, string ffmpegPath, string virtualPath, string arguments)
        {
            var psi = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                Arguments = arguments,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            using var proc = Process.Start(psi);
            Assert.That(proc, Is.Not.Null);

            using var stdoutMs = new MemoryStream();
            var stderrTask = proc.StandardError.ReadToEndAsync();
            var stdoutTask = proc.StandardOutput.BaseStream.CopyToAsync(stdoutMs);

            using (Stream input = fs.OpenRead(virtualPath))
            {
                try
                {
                    input.CopyTo(proc.StandardInput.BaseStream);
                }
                catch (IOException)
                {
                    // ffmpeg exits early when -vframes limit is reached
                }
            }

            try
            {
                proc.StandardInput.Close();
            }
            catch (IOException)
            {
            }

            stdoutTask.GetAwaiter().GetResult();
            string stderr = stderrTask.GetAwaiter().GetResult();
            proc.WaitForExit();

            Assert.That(string.IsNullOrWhiteSpace(stderr), Is.True, $"ffmpeg reported errors: {stderr}");
            return stdoutMs.ToArray();
        }
    }
}
