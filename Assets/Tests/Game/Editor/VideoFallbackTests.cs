// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.IO;
    using System.Linq;
    using Core.DataReader.Cpk;
    using Core.FileSystem;
    using Data;
    using NUnit.Framework;
    using UnityEngine;

    public sealed class VideoFallbackTests
    {
        [Test]
        public void ArchiveMountAndLoosePlaybackShareMixedCaseMovieDirectory()
        {
            string root = Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            string folder = Directory.CreateDirectory(Path.Combine(root, "MoViE")).FullName;
            try
            {
                foreach (string name in new[] { "Movie.CPK", "MOVIE_END.cpk", "other.cpk", "story.webm" })
                    File.WriteAllText(Path.Combine(folder, name), string.Empty);

                string mods = Directory.CreateDirectory(Path.Combine(root, "movie")).FullName;
                File.WriteAllText(Path.Combine(mods, "Story.mp4"), string.Empty);
                if (!File.Exists(Path.Combine(mods, "Movie.CPK")))
                    File.WriteAllText(Path.Combine(mods, "Movie.CPK"), string.Empty);
                var candidates = GameResourceInitializer.FindMovieArchiveCandidates(root).ToArray();
                string[] archives = candidates.GroupBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
                    .Select(group => group.First()).ToArray();
                Assert.That(archives.Select(path => Path.GetFileName(path)), Is.EquivalentTo(new[] { "Movie.CPK", "MOVIE_END.cpk" }));
                Assert.That(archives.All(path => !Path.IsPathRooted(path) && File.Exists(Path.Combine(root, path))), Is.True);

                string[] resolved = GameResourceProvider.GetMovieFolders(root);
                Assert.That(candidates, Has.Length.EqualTo(resolved.Length + 1));
                if (resolved.Length > 1)
                    Assert.That(archives, Does.Contain(Path.Combine("movie", "Movie.CPK")));
                Assert.That(GameResourceProvider.FindVideoFiles(resolved, "story", RuntimePlatform.Android), Has.Length.EqualTo(2));
                Assert.That(GameResourceProvider.OpenLooseBinkVideos(resolved, "story"), Is.Empty);
                foreach (string pack in new[] { "Z", "A" })
                {
                    string nested = Directory.CreateDirectory(Path.Combine(folder, pack)).FullName;
                    File.WriteAllText(Path.Combine(nested, "STORY.BiK"), pack);
                }
                var first = GameResourceProvider.OpenLooseBinkVideos(resolved, "story").First().Stream;
                using (first)
                    Assert.That(first.ReadByte(), Is.EqualTo((int)'A'));

                using var locked = File.Open(Path.Combine(folder, "A", "STORY.BiK"), FileMode.Open, FileAccess.Read, FileShare.None);
                var next = GameResourceProvider.OpenLooseBinkVideos(resolved, "story").First().Stream;
                using (next)
                    Assert.That(next.ReadByte(), Is.EqualTo((int)'Z'));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [TestCase("removed")]
        [TestCase("truncated")]
        [TestCase("corrupt compressed data")]
        public void UnavailableMountedMovieTriesTheOtherArchiveThenLooseFormats(string damage)
        {
            string root = Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            string folder = Directory.CreateDirectory(Path.Combine(root, "movie")).FullName;
            try
            {
                var crc = new Crc32Hash();
                crc.Init();
                var files = new CpkFileSystem(root, crc, 936);
                foreach (string archive in new[] { "movie.cpk", "movie_end.cpk" })
                {
                    GameDataLocationTests.WriteSyntheticCpk(folder, archive, archive, "story.bik");
                    if (archive == "movie.cpk" && damage == "corrupt compressed data")
                    {
                        // Mark the short plain-text payload as compressed before mounting.
                        using var file = File.OpenWrite(Path.Combine(folder, archive));
                        file.Position = 128 + sizeof(uint);
                        using var writer = new BinaryWriter(file);
                        writer.Write(1u);
                    }
                    files.Mount(Path.Combine("movie", archive), 936);
                }
                string first = Path.Combine(folder, "movie.cpk");
                if (damage == "truncated")
                {
                    // Leave the mounted index intact but only one byte of its payload on disk.
                    using var file = File.OpenWrite(first);
                    file.SetLength(257);
                }
                else if (damage == "removed")
                    File.Delete(first);
                Assert.That(files.FileExists(@"movie.cpk\story.bik"), Is.True);
                var backup = GameResourceProvider.OpenArchivedBinkVideos(files, "story").First().Stream;
                using (var reader = new StreamReader(backup))
                    Assert.That(reader.ReadToEnd(), Is.EqualTo("movie_end.cpk"));

                File.Delete(Path.Combine(folder, "movie_end.cpk"));
                File.WriteAllText(Path.Combine(folder, "story.webm"), string.Empty);
                Assert.That(GameResourceProvider.OpenArchivedBinkVideos(files, "story"), Is.Empty);
                Assert.That(GameResourceProvider.FindVideoFiles(new[] { folder }, "story", RuntimePlatform.Android),
                    Is.EqualTo(new[] { Path.Combine(folder, "story.webm") }));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Test]
        public void RemovedModDirectoryDoesNotHideRemainingMovies()
        {
            string root = Directory.CreateDirectory(Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                string[] folders = { Path.Combine(root, "removed"), root };
                string webm = Path.Combine(root, "story.webm");
                File.WriteAllText(webm, string.Empty);
                Assert.That(GameResourceProvider.FindVideoFiles(folders, "story", RuntimePlatform.Android), Is.EqualTo(new[] { webm }));
                Assert.That(GameResourceProvider.OpenLooseBinkVideos(folders, "story"), Is.Empty);
                File.WriteAllText(Path.Combine(root, "story.bik"), "mod");
                var stream = GameResourceProvider.OpenLooseBinkVideos(folders, "story").First().Stream;
                using (stream)
                    Assert.That(stream.Length, Is.EqualTo(3));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [TestCase(RuntimePlatform.WindowsPlayer)]
        [TestCase(RuntimePlatform.OSXPlayer)]
        [TestCase(RuntimePlatform.LinuxPlayer)]
        [TestCase(RuntimePlatform.Android)]
        [TestCase(RuntimePlatform.IPhonePlayer)]
        public void LooseMoviesMatchExactStemsAndPreferWebMThenMp4(RuntimePlatform platform)
        {
            string root = Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            string nested = Directory.CreateDirectory(Path.Combine(root, "HD pack")).FullName;
            try
            {
                string originals = Directory.CreateDirectory(Path.Combine(root, "Originals")).FullName;
                string[] folders = { originals, nested };
                foreach (string name in new[] { "story.bik", "STORY.Mp4", "Story.avi", "Story2.webm", "story.mp4.old" })
                    File.WriteAllText(Path.Combine(originals, name), string.Empty);
                File.WriteAllText(Path.Combine(nested, "Story.WeBm"), string.Empty);

                File.WriteAllText(Path.Combine(nested, "Story.mp4"), string.Empty);
                File.WriteAllText(Path.Combine(nested, "Story.bik"), "alternate");
                var bink = GameResourceProvider.OpenLooseBinkVideos(folders, "story").First().Stream;
                using (bink)
                    Assert.That(bink.Length, Is.Zero);

                string[] expected = platform == RuntimePlatform.WindowsPlayer
                    ? new[] { "Story.WeBm", "STORY.Mp4", "Story.mp4", "Story.avi" }
                    : new[] { "Story.WeBm", "STORY.Mp4", "Story.mp4" };
                string[] paths = GameResourceProvider.FindVideoFiles(folders, "story", platform);
                Assert.That(paths.Select(path => Path.GetFileName(path)), Is.EqualTo(expected));
                Assert.That(GameResourceProvider.FindVideoFiles(folders, "other", platform), Is.Empty);
                File.Delete(paths[0]);
                Assert.That(GameResourceProvider.FindVideoFiles(folders, "Story", platform)[0], Is.EqualTo(Path.Combine(originals, "STORY.Mp4")));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }
    }
}
