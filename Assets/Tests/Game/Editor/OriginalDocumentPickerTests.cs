// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using NUnit.Framework;
    using State;
    using UnityEngine;

    public sealed class OriginalDocumentPickerTests
    {
        [Test]
        public void SelectionCopiesBothInputAndReturnedPathsAndCachesTheFirstTerminalResponse()
        {
            string[] input = { "one.arc" };
            var selected = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, input);
            input[0] = "wrong.arc";
            selected.Paths[0] = "another.arc";
            Assert.That(selected.Paths, Is.EqualTo(new[] { "one.arc" }));
            var request = new Request();
            using var session = new OriginalDocumentSession(request, OriginalDocumentKind.Save);
            Assert.That(session.Poll().Status, Is.EqualTo(OriginalDocumentStatus.Pending));
            request.Result = selected;
            Assert.That(session.Poll().Paths, Is.EqualTo(new[] { "one.arc" }));
            request.Result = new OriginalDocumentSelection(OriginalDocumentStatus.Failed, error: "later response");
            Assert.That(session.Poll().Status, Is.EqualTo(OriginalDocumentStatus.Selected));
            Assert.That(request.Polls, Is.EqualTo(2), "A cached terminal response does not poll the backend again.");
        }

        [Test]
        public void InvalidResponsesCannotStartReadingAndDisposedSessionsNeverConsultTheOldRequest()
        {
            foreach (OriginalDocumentSelection response in new[]
            {
                null, new OriginalDocumentSelection((OriginalDocumentStatus)99),
                new OriginalDocumentSelection(OriginalDocumentStatus.Cancelled),
                new OriginalDocumentSelection(OriginalDocumentStatus.Failed, error: "provider IO"),
                new OriginalDocumentSelection(OriginalDocumentStatus.Pending),
            })
            {
                var request = new Request { Result = response };
                var session = new OriginalDocumentSession(request, OriginalDocumentKind.Save);
                Assert.That(session.Poll().Status, Is.Not.EqualTo(OriginalDocumentStatus.Selected));
                Assert.Throws<InvalidOperationException>(() => session.StartRead());
                session.Dispose();
                session.Dispose();
                int polls = request.Polls;
                request.Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, new[] { "still-valid.arc" });
                Assert.That(session.Poll().Status, Is.EqualTo(OriginalDocumentStatus.Cancelled));
                Assert.That(request.Polls, Is.EqualTo(polls));
                Assert.That(request.Disposals, Is.EqualTo(1));
            }
        }

        [Test]
        public void DisposeDuringWorkerReadKeepsTheLeaseUntilRealFileReadFinishesAndCannotReadTwice()
        {
            using var files = new Files();
            string path = files.Write("save.arc", new byte[] { 1, 2, 3, 4 });
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var request = new Request { Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, new[] { path }) };
            int mainThread = Environment.CurrentManagedThreadId, readerThread = mainThread;
            var session = new OriginalDocumentSession(request, OriginalDocumentKind.Save, (kind, paths) =>
            {
                readerThread = Environment.CurrentManagedThreadId;
                entered.Set();
                if (!release.Wait(TimeSpan.FromSeconds(10)))
                    throw new TimeoutException("Reader barrier was not released.");
                Assert.That(request.Disposals, Is.Zero, "The actual file lease must still be held during its read.");
                return OriginalDocumentSession.ReadSelection(kind, paths);
            });
            try
            {
                session.Poll();
                var task = session.StartRead();
                Assert.That(entered.Wait(TimeSpan.FromSeconds(10)), Is.True);
                Assert.That(readerThread, Is.Not.EqualTo(mainThread));
                Assert.Throws<InvalidOperationException>(() => session.StartRead());
                session.Dispose();
                session.Dispose();
                Assert.That(request.Disposals, Is.Zero);
                Assert.That(session.Poll().Status, Is.EqualTo(OriginalDocumentStatus.Cancelled));
                release.Set();
                Assert.That(task.Wait(TimeSpan.FromSeconds(10)), Is.True);
                Assert.That(task.Result.Error, Is.Null);
                Assert.That(task.Result.Data, Is.EqualTo(new byte[] { 1, 2, 3, 4 }));
                Assert.That(SpinWait.SpinUntil(() => request.Disposals == 1, TimeSpan.FromSeconds(10)), Is.True);
            }
            finally
            {
                release.Set();
                session.Dispose();
                Assert.That(SpinWait.SpinUntil(() => request.Disposals == 1, TimeSpan.FromSeconds(10)), Is.True);
            }
        }

        [Test]
        public void DetachedReaderFailureIsObservedAsDataErrorAndReleasesExactlyOneRequest()
        {
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var request = new Request { Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, new[] { "missing.arc" }) };
            var session = new OriginalDocumentSession(request, OriginalDocumentKind.Save, (kind, paths) =>
            {
                entered.Set();
                if (!release.Wait(TimeSpan.FromSeconds(10)))
                    throw new TimeoutException("Detached read barrier was not released.");
                throw new IOException("Controlled original document reader failure");
            });
            try
            {
                session.Poll();
                var task = session.StartRead();
                Assert.That(entered.Wait(TimeSpan.FromSeconds(10)), Is.True);
                session.Dispose();
                Assert.That(request.Disposals, Is.Zero);
                release.Set();
                Assert.That(task.Wait(TimeSpan.FromSeconds(10)), Is.True);
                Assert.That(task.IsFaulted, Is.False);
                Assert.That(task.Result.Error, Is.TypeOf<IOException>());
                Assert.That(task.Result.Data, Is.Null);
            }
            finally
            {
                release.Set();
                session.Dispose();
                Assert.That(SpinWait.SpinUntil(() => request.Disposals == 1, TimeSpan.FromSeconds(10)), Is.True);
            }
        }

        [Test]
        public void ActualDocumentSelectionReadsEitherPairOrderAndValidatesWrongNamesBeforeOptionalIO()
        {
            using var files = new Files();
            byte[] archive = { 11, 22, 33 };
            byte[] image = Picture();
            string arc = files.Write("PaL02.arc", archive);
            string jpg = files.Write("PAL3_0002.JPG", image);
            foreach (string[] paths in new[] { new[] { arc, jpg }, new[] { jpg, arc } })
            {
                var result = OriginalDocumentSession.ReadSelection(OriginalDocumentKind.Save, paths);
                Assert.That(result.Error, Is.Null);
                Assert.That(result.Data, Is.EqualTo(archive));
                Assert.That(result.Screenshot, Is.EqualTo(image), "This is a real JPEG I/O oracle; the three archive bytes are not a claimed valid ARC.");
            }
            string missingMatched = Path.Combine(files.Root, "PAL3_0002.jpeg");
            var optional = OriginalDocumentSession.ReadSelection(OriginalDocumentKind.Save, new[] { arc, missingMatched });
            Assert.That(optional.Error, Is.Null);
            Assert.That(optional.Data, Is.EqualTo(archive));
            Assert.That(optional.Screenshot, Is.Null);
            string missingWrong = Path.Combine(files.Root, "PAL3_0003.jpeg");
            var mismatch = OriginalDocumentSession.ReadSelection(OriginalDocumentKind.Save, new[] { arc, missingWrong });
            Assert.That(mismatch.Error, Is.TypeOf<InvalidDataException>());
            Assert.That(mismatch.Data, Is.Null, "An unreadable wrong-name image cannot be erased into an accepted ARC-only selection.");
        }

        [Test]
        public void PrimaryAndOptionalFileCapsAreInclusiveAndIndependent()
        {
            using var files = new Files();
            string arc = files.Sized("pal02.arc", SaveSlotStore.MaximumFileBytes);
            string unlock = files.Sized("registry.txt", OriginalUnlockRecords.MaximumBytes);
            string jpg = files.Write("PAL3_0002.JPG", PaddedPicture(SaveScreenshot.MaximumBytes));
            Assert.That(OriginalDocumentSession.ReadSelection(OriginalDocumentKind.Save, new[] { arc }).Data.Length,
                Is.EqualTo(SaveSlotStore.MaximumFileBytes));
            Assert.That(OriginalDocumentSession.ReadSelection(OriginalDocumentKind.Unlocks, new[] { unlock }).Data.Length,
                Is.EqualTo(OriginalUnlockRecords.MaximumBytes));
            Assert.That(OriginalDocumentSession.ReadSelection(OriginalDocumentKind.Save, new[] { arc, jpg }).Screenshot.Length,
                Is.EqualTo(SaveScreenshot.MaximumBytes));
            files.Sized("PAL3_0002.JPG", SaveScreenshot.MaximumBytes + 1);
            var noImage = OriginalDocumentSession.ReadSelection(OriginalDocumentKind.Save, new[] { arc, jpg });
            Assert.That(noImage.Error, Is.Null);
            Assert.That(noImage.Data.Length, Is.EqualTo(SaveSlotStore.MaximumFileBytes));
            Assert.That(noImage.Screenshot, Is.Null);
            files.Sized("pal02.arc", SaveSlotStore.MaximumFileBytes + 1);
            Assert.That(OriginalDocumentSession.ReadSelection(OriginalDocumentKind.Save, new[] { arc }).Error,
                Is.TypeOf<InvalidDataException>());
            files.Sized("registry.txt", OriginalUnlockRecords.MaximumBytes + 1);
            Assert.That(OriginalDocumentSession.ReadSelection(OriginalDocumentKind.Unlocks, new[] { unlock }).Error,
                Is.TypeOf<InvalidDataException>());
        }

        [Test]
        public void EachKindRejectsForeignExtensionsEmptyAndInvalidSelectionsWithoutReturningData()
        {
            using var files = new Files();
            string arc = files.Write("one.arc", new byte[] { 1 });
            string second = files.Write("two.arc", new byte[] { 2 });
            string txt = files.Write("registry.txt", new byte[] { 3 });
            foreach (var selection in new[]
            {
                (OriginalDocumentKind.Save, Array.Empty<string>()),
                (OriginalDocumentKind.Save, new[] { arc, arc }),
                (OriginalDocumentKind.Save, new[] { files.Root, arc }),
                (OriginalDocumentKind.Save, new[] { txt }),
                (OriginalDocumentKind.SaveFolder, Array.Empty<string>()),
                (OriginalDocumentKind.SaveFolder, new[] { arc }),
                (OriginalDocumentKind.SaveFolder, new[] { files.Root, files.Root }),
                (OriginalDocumentKind.Unlocks, new[] { arc }),
                (OriginalDocumentKind.Unlocks, new[] { txt, txt }),
                (OriginalDocumentKind.Completion, new[] { txt }),
                (OriginalDocumentKind.Completion, new[] { arc, second }),
                ((OriginalDocumentKind)99, new[] { arc }),
            })
            {
                var result = OriginalDocumentSession.ReadSelection(selection.Item1, selection.Item2);
                Assert.That(result.Error, Is.TypeOf<InvalidDataException>());
                Assert.That(result.Data, Is.Null);
                Assert.That(result.Archives, Is.Null);
            }
        }

        [Test]
        public void MultiArchiveSelectionReadsMatchedScreenshotsCollidingBasenamesAndIgnoresCorruptOptionalImages()
        {
            using var files = new Files();
            byte[] firstBytes = { 1, 2, 3 };
            byte[] secondBytes = { 4, 5, 6, 7 };
            byte[] firstImage = Picture();
            byte[] secondImage = Picture();

            string arc1 = files.WriteInSubdir("item_0", "pal01.arc", firstBytes);
            string arc2 = files.WriteInSubdir("item_1", "pal02.arc", secondBytes);
            string jpg1 = files.WriteInSubdir("item_2", "PAL3_0001.JPG", firstImage);
            string jpg2 = files.WriteInSubdir("item_3", "pal02.jpeg", secondImage);

            var paired = OriginalDocumentSession.ReadSelection(OriginalDocumentKind.Save, new[] { jpg2, arc2, jpg1, arc1 });
            Assert.That(paired.Error, Is.Null);
            Assert.That(paired.Data, Is.Null);
            Assert.That(paired.Archives, Is.Not.Null);
            Assert.That(paired.Archives.Select(entry => entry.Name), Is.EqualTo(new[] { "pal01.arc", "pal02.arc" }));
            Assert.That(paired.Archives[0].Data, Is.EqualTo(firstBytes));
            Assert.That(paired.Archives[0].Screenshot, Is.EqualTo(firstImage));
            Assert.That(paired.Archives[1].Data, Is.EqualTo(secondBytes));
            Assert.That(paired.Archives[1].Screenshot, Is.EqualTo(secondImage));

            string sameName1 = files.WriteInSubdir("dup_0", "pal01.arc", new byte[] { 10 });
            string sameName2 = files.WriteInSubdir("dup_1", "pal01.arc", new byte[] { 20 });
            var sameNames = OriginalDocumentSession.ReadSelection(OriginalDocumentKind.Save, new[] { sameName1, sameName2 });
            Assert.That(sameNames.Error, Is.Null);
            Assert.That(sameNames.Archives.Length, Is.EqualTo(2));
            Assert.That(sameNames.Archives.Select(entry => entry.Name), Is.EqualTo(new[] { "pal01.arc", "pal01.arc" }));
            Assert.That(sameNames.Archives.Select(entry => entry.Data.Single()), Is.EquivalentTo(new byte[] { 10, 20 }));

            string corruptJpg = files.WriteInSubdir("corrupt", "PAL3_0001.JPG", new byte[] { 0x00, 0x01, 0x02 });
            string oversizedJpg = files.SizedInSubdir("oversized", "pal02.jpg", SaveScreenshot.MaximumBytes + 1);
            var optionalBroken = OriginalDocumentSession.ReadSelection(OriginalDocumentKind.Save,
                new[] { arc1, corruptJpg, arc2, oversizedJpg });
            Assert.That(optionalBroken.Error, Is.Null);
            Assert.That(optionalBroken.Archives.Length, Is.EqualTo(2));
            Assert.That(optionalBroken.Archives[0].Screenshot, Is.Null);
            Assert.That(optionalBroken.Archives[1].Screenshot, Is.Null);
        }

        [Test]
        public void MultiArchiveSelectionRejectsUnmatchedAmbiguousDuplicateImagesAndEnforcesBatchLimits()
        {
            using var files = new Files();
            string arc1 = files.WriteInSubdir("a", "pal01.arc", new byte[] { 1 });
            string arc2 = files.WriteInSubdir("b", "pal02.arc", new byte[] { 2 });
            string dupArc1 = files.WriteInSubdir("c", "pal01.arc", new byte[] { 3 });
            string unmatchedJpg = files.WriteInSubdir("d", "PAL3_0009.JPG", Picture());
            string jpg1A = files.WriteInSubdir("e", "PAL3_0001.JPG", Picture());
            string jpg1B = files.WriteInSubdir("f", "pal01.jpg", Picture());
            string foreign = files.WriteInSubdir("g", "readme.txt", new byte[] { 9 });
            string oversizedArc = files.SizedInSubdir("h", "pal03.arc", SaveSlotStore.MaximumFileBytes + 1);

            foreach (string[] bad in new[]
            {
                new[] { arc1, arc2, unmatchedJpg },
                new[] { arc1, arc2, jpg1A, jpg1B },
                new[] { arc1, dupArc1, jpg1A },
                new[] { arc1, arc2, foreign },
                new[] { arc1, oversizedArc },
            })
            {
                var result = OriginalDocumentSession.ReadSelection(OriginalDocumentKind.Save, bad);
                Assert.That(result.Error, Is.TypeOf<InvalidDataException>());
                Assert.That(result.Archives, Is.Null);
            }

            string[] tooMany = Enumerable.Range(0, OriginalSaveFolder.MaximumArchives + 1)
                .Select(index => files.WriteInSubdir("many", $"save_{index:0000}.arc", new byte[] { 1 }))
                .ToArray();
            var overCount = OriginalDocumentSession.ReadSelection(OriginalDocumentKind.Save, tooMany);
            Assert.That(overCount.Error, Is.TypeOf<InvalidDataException>());
            Assert.That(overCount.Archives, Is.Null);

            string[] tooLargeTotal = Enumerable.Range(0, 17)
                .Select(index => files.SizedInSubdir("total", $"big_{index:00}.arc", SaveSlotStore.MaximumFileBytes))
                .ToArray();
            var overTotal = OriginalDocumentSession.ReadSelection(OriginalDocumentKind.Save, tooLargeTotal);
            Assert.That(overTotal.Error, Is.TypeOf<InvalidDataException>());
            Assert.That(overTotal.Archives, Is.Null);
        }

        [Test]
        public void SaveFolderKindReadsNestedSubdirectoriesAndSidecarScreenshots()
        {
            using var files = new Files();
            byte[] image1 = Picture();
            byte[] image2 = Picture();
            files.Write("pal01.arc", new byte[] { 1 });
            files.Write("PAL3_0001.JPG", image1);
            files.WriteInSubdir(Path.Combine("nested", "deeper"), "pal02.ARC", new byte[] { 2 });
            files.WriteInSubdir(Path.Combine("nested", "deeper"), "PAL3_0002.JPG", image2);
            files.Write("._pal01.arc", new byte[] { 9 });
            files.Write("notes.txt", new byte[] { 8 });

            var result = OriginalDocumentSession.ReadSelection(OriginalDocumentKind.SaveFolder, new[] { files.Root });
            Assert.That(result.Error, Is.Null);
            Assert.That(result.Data, Is.Null);
            Assert.That(result.Archives.Length, Is.EqualTo(2));
            Assert.That(result.Archives.Select(entry => entry.Name), Is.EquivalentTo(new[] { "pal01.arc", "pal02.ARC" }));
            Assert.That(result.Archives.Single(entry => entry.Name == "pal01.arc").Screenshot, Is.EqualTo(image1));
            Assert.That(result.Archives.Single(entry => entry.Name == "pal02.ARC").Screenshot, Is.EqualTo(image2));
        }

        [Test]
        public void ResponseJsonParserValidatesStatusesPathsAndErrors()
        {
            var pending = OriginalDocumentSelection.FromJson("{\"status\":0,\"paths\":[]}");
            Assert.That(pending.Status, Is.EqualTo(OriginalDocumentStatus.Pending));
            Assert.That(pending.Paths, Is.Empty);

            var selected = OriginalDocumentSelection.FromJson("{\"status\":1,\"paths\":[\"/tmp/a.arc\",\"/tmp/b.arc\"]}");
            Assert.That(selected.Status, Is.EqualTo(OriginalDocumentStatus.Selected));
            Assert.That(selected.Paths, Is.EqualTo(new[] { "/tmp/a.arc", "/tmp/b.arc" }));

            var cancelled = OriginalDocumentSelection.FromJson("{\"status\":2,\"paths\":[]}");
            Assert.That(cancelled.Status, Is.EqualTo(OriginalDocumentStatus.Cancelled));

            var failed = OriginalDocumentSelection.FromJson("{\"status\":3,\"paths\":[],\"error\":\"provider error\"}");
            Assert.That(failed.Status, Is.EqualTo(OriginalDocumentStatus.Failed));
            Assert.That(failed.Error, Is.EqualTo("provider error"));

            foreach (string invalid in new[] { null, "", "not-json", "null", "{\"status\":-1}", "{\"status\":4}", "{}", "{\"status\":2147483648}", "{\"status\":\"1\"}", "{\"status\":1,\"paths\":[42]}" })
            {
                var parsed = OriginalDocumentSelection.FromJson(invalid);
                Assert.That(parsed.Status, Is.EqualTo(OriginalDocumentStatus.Failed));
                Assert.That(parsed.Paths, Is.Empty);
            }
        }

        [Test]
        public void BoundedReadStopsAfterTheFirstExcessByteAndCompletionReadsOnlyItsOneActualFile()
        {
            int read = 0;
            Assert.Throws<InvalidDataException>(() => SaveSlotStore.ReadBounded((buffer, requested) =>
            {
                read += requested;
                return requested;
            }, 64));
            Assert.That(read, Is.EqualTo(65));
            using var files = new Files();
            string completion = files.Write("pal3a98.arc", new byte[] { 7, 8, 9 });
            var result = OriginalDocumentSession.ReadSelection(OriginalDocumentKind.Completion, new[] { completion });
            Assert.That(result.Error, Is.Null);
            Assert.That(result.Data, Is.EqualTo(new byte[] { 7, 8, 9 }));
            Assert.That(result.Screenshot, Is.Null);
        }

        private static byte[] Picture()
        {
            var texture = new Texture2D(1, 1, TextureFormat.RGB24, false);
            try
            {
                texture.SetPixel(0, 0, Color.white);
                texture.Apply();
                return texture.EncodeToJPG();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        private static byte[] PaddedPicture(int length)
        {
            byte[] image = Picture();
            using var output = new MemoryStream();
            output.Write(image, 0, 2); // retain SOI; legal JPEG COM segments carry padding before the remaining stream
            int remaining = length - image.Length;
            while (remaining > 0)
            {
                int total = Math.Min(remaining, 65537);
                Assert.That(total, Is.GreaterThanOrEqualTo(4));
                output.WriteByte(0xff);
                output.WriteByte(0xfe);
                int segmentLength = total - 2;
                output.WriteByte((byte)(segmentLength >> 8));
                output.WriteByte((byte)segmentLength);
                output.Write(new byte[total - 4], 0, total - 4);
                remaining -= total;
            }
            output.Write(image, 2, image.Length - 2);
            Assert.That(output.Length, Is.EqualTo(length));
            return output.ToArray();
        }

        private sealed class Request : IOriginalDocumentRequest
        {
            internal OriginalDocumentSelection Result = new(OriginalDocumentStatus.Pending);
            internal int Polls;
            private int _disposals;

            internal int Disposals => Volatile.Read(ref _disposals);

            public OriginalDocumentSelection Poll()
            {
                Polls++;
                return Result;
            }

            public void Dispose() => Interlocked.Increment(ref _disposals);
        }

        private sealed class Files : IDisposable
        {
            internal readonly string Root;

            internal Files()
            {
                Root = EditorTestArtifacts.CreateTempDirectory("OriginalDocumentPicker");
            }

            internal string Write(string name, byte[] bytes)
            {
                string path = Path.Combine(Root, name);
                File.WriteAllBytes(path, bytes);
                return path;
            }

            internal string WriteInSubdir(string subdir, string name, byte[] bytes)
            {
                string directory = Path.Combine(Root, subdir);
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, name);
                File.WriteAllBytes(path, bytes);
                return path;
            }

            internal string Sized(string name, int length)
            {
                string path = Path.Combine(Root, name);
                using var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
                stream.SetLength(length);
                return path;
            }

            internal string SizedInSubdir(string subdir, string name, int length)
            {
                string directory = Path.Combine(Root, subdir);
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, name);
                using var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
                stream.SetLength(length);
                return path;
            }

            public void Dispose() => Directory.Delete(Root, true);
        }
    }
}
