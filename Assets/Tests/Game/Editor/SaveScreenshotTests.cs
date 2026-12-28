// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.IO;
    using System.Linq;
    using NUnit.Framework;
    using State;
    using UnityEngine;

    public sealed class SaveScreenshotTests
    {
        private string _folder;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "pal3-screenshots-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_folder, true);

        [Test]
        public void JpegValidationRejectsTruncationHugeDimensionsAndOtherImageFormats()
        {
            byte[] jpeg = Picture(Color.red);
            Assert.That(SaveScreenshot.IsValid(jpeg), Is.True);
            Assert.That(SaveScreenshot.IsValid(null), Is.True);
            Assert.That(SaveScreenshot.IsValid(jpeg[..20]), Is.False);
            Assert.That(SaveScreenshot.IsValid(new byte[SaveScreenshot.MaximumBytes + 1]), Is.False);
            int marker = Enumerable.Range(2, jpeg.Length - 12).First(i => jpeg[i] == 0xFF && jpeg[i + 1] is 0xC0 or 0xC2);
            jpeg[marker + 5] = 0x7F;
            jpeg[marker + 6] = 0xFF;
            Assert.That(SaveScreenshot.IsValid(jpeg), Is.False, "Reject huge dimensions before calling a native decoder.");
        }

        [Test]
        public void AutoSavePreviewRetriesOnlyMissingInvalidOrFailedReadbacks()
        {
            byte[] preview = Picture(Color.green);
            int reads = 0;
            byte[] ReadPixels()
            {
                reads++;
                return preview;
            }

            Assert.That(SaveScreenshot.AutoSavePreview.EncodeWithFallback(() => preview, ReadPixels), Is.SameAs(preview));
            Assert.That(reads, Is.Zero);
            Assert.That(SaveScreenshot.AutoSavePreview.EncodeWithFallback(() => null, ReadPixels), Is.SameAs(preview));
            Assert.That(SaveScreenshot.AutoSavePreview.EncodeWithFallback(() => preview[..20], ReadPixels), Is.SameAs(preview));
            Assert.That(SaveScreenshot.AutoSavePreview.EncodeWithFallback(
                () => throw new NotSupportedException("Unsupported readback format"), ReadPixels), Is.SameAs(preview));
            Assert.That(reads, Is.EqualTo(3));
            Assert.That(SaveScreenshot.AutoSavePreview.EncodeWithFallback(
                () => null, () => throw new UnityException("ReadPixels failed")), Is.Null);
        }

        [Test]
        public void AtomicSlotPreviewAndBackupKeepTheMatchingScreenshot()
        {
            var store = new SaveSlotStore(_folder);
            byte[] red = Picture(Color.red), blue = Picture(Color.blue);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "1", Screenshot = red };
            bool Validate(GameSaveSnapshot save) => SaveScreenshot.IsValid(save.Screenshot);
            Assert.That(store.Write(1, snapshot, Validate), Is.True);
            snapshot.Screenshot = blue;
            Assert.That(store.Write(1, snapshot, Validate), Is.True);
            var current = store.Read(1, Validate);
            Assert.That(current.Snapshot.Screenshot, Is.EqualTo(blue));
            var card = SaveManager.BuildSlotCardData(1, null, current.Snapshot, DateTime.UtcNow, false, _ => 1);
            Assert.That(card.Screenshot, Is.EqualTo(blue));
            File.WriteAllText(store.GetSlotPath(1), "interrupted write");
            var recovered = new SaveSlotStore(_folder).Read(1, Validate);
            Assert.That(recovered.RecoveredBackup, Is.True);
            Assert.That(recovered.Snapshot.Screenshot, Is.EqualTo(red));
        }

        [TestCase("PaL02.arc")]
        [TestCase("PaL3a02.arc")]
        public void OriginalSidecarUsesTheNativeNameWithCaseInsensitiveLookup(string archiveName)
        {
            string archive = Path.Combine(_folder, archiveName);
            byte[] image = Picture(Color.green);
            File.WriteAllBytes(Path.Combine(_folder, "pal3_0002.jpg"), image);
            Assert.That(SaveScreenshot.OriginalSidecarName(archive), Is.EqualTo("PAL3_0002.JPG"));
            Assert.That(SaveScreenshot.ReadOriginalSidecar(archive), Is.EqualTo(image));
            File.WriteAllBytes(Path.Combine(_folder, "pal3_0002.jpg"), new byte[SaveScreenshot.MaximumBytes + 1]);
            Assert.That(SaveScreenshot.ReadOriginalSidecar(archive), Is.Null);
        }

        [TestCase("pal02.arc")]
        [TestCase("pal3a02.arc")]
        public void DocumentPairSelectionWorksInEitherOrderAndRejectsAnotherSlotsImage(string archiveName)
        {
            var paths = new[] { "content://photo", "content://save" };
            string Name(string path) => path.EndsWith("photo") ? "PAL3_0002.JPG" : archiveName;
            Assert.That(SaveScreenshot.SelectOriginalDocumentBatch(paths, Name, out var selected), Is.True);
            Assert.That(selected[0].ArchivePath, Is.EqualTo(paths[1]));
            Assert.That(selected[0].ScreenshotPath, Is.EqualTo(paths[0]));
            Assert.That(SaveScreenshot.SelectOriginalDocumentBatch(new[] { paths[1], paths[0] }, Name, out _), Is.True);
            Assert.That(SaveScreenshot.SelectOriginalDocumentBatch(new[] { archiveName, "PAL3_0003.JPG" }, Path.GetFileName, out _), Is.False);
            Assert.That(SaveScreenshot.SelectOriginalDocumentBatch(new[] { "renamed.arc", "renamed.jpeg" }, Path.GetFileName, out _), Is.True);
            Assert.That(SaveScreenshot.SelectOriginalDocumentBatch(new[] { "one.arc", "two.arc" }, Path.GetFileName, out var batch), Is.True);
            Assert.That(batch, Has.Length.EqualTo(2));
            Assert.That(SaveScreenshot.SelectOriginalDocumentBatch(new[] { "pal02.arc" }, Path.GetFileName, out _), Is.True);
            int queries = 0;
            Assert.That(SaveScreenshot.SelectOriginalDocumentBatch(paths, path =>
            {
                queries++;
                return Name(path);
            }, out _), Is.True);
            Assert.That(queries, Is.EqualTo(2), "Resolve each provider display name only once.");
            Assert.That(SaveScreenshot.SelectOriginalDocumentBatch(new[] { "pal02.arc", "PAL3_0002.jpeg" }, Path.GetFileName, out _), Is.True);
        }

        [Test]
        public void DuplicateSlotNamesRequireAnUnambiguousScreenshotInTheSameDirectory()
        {
            string[] paths = { "A/pal02.arc", "B/pal02.arc", "B/pal3_0002.jpg", "A/PAL02.jpeg" };
            Assert.That(SaveScreenshot.SelectOriginalDocumentBatch(paths, Path.GetFileName, out var selected), Is.True);
            Assert.That(selected[0].ScreenshotPath, Is.EqualTo(paths[3]));
            Assert.That(selected[1].ScreenshotPath, Is.EqualTo(paths[2]));
            paths[3] = "C/PAL02.jpeg";
            Assert.That(SaveScreenshot.SelectOriginalDocumentBatch(paths, Path.GetFileName, out _), Is.False);
        }

        [Test]
        public void RenamedArchiveFindsItsJpegSidecar()
        {
            string renamed = System.IO.Path.Combine(_folder, "renamed.arc");
            byte[] jpeg = Picture(Color.blue);
            File.WriteAllBytes(System.IO.Path.Combine(_folder, "renamed.jpeg"), jpeg);
            Assert.That(SaveScreenshot.ReadOriginalSidecar(renamed), Is.EqualTo(jpeg));
        }

        [Test]
        public void ScreenshotDocumentReadStopsAtItsOwnByteLimit()
        {
            int offset = 0;
            Assert.Throws<InvalidDataException>(() => SaveSlotStore.ReadBounded((buffer, count) =>
            {
                offset += count;
                return count;
            }, maximumBytes: 100));
            Assert.That(offset, Is.EqualTo(101));
            Assert.That(SaveScreenshot.ReadOptional(() => SaveSlotStore.ReadBounded((_, count) => count, 100)), Is.Null,
                "An oversized optional image must not reject the successfully read archive.");
        }

        private static byte[] Picture(Color color)
        {
            var image = new Texture2D(64, 64, TextureFormat.RGB24, false);
            try
            {
                image.SetPixels(Enumerable.Repeat(color, 64 * 64).ToArray());
                image.Apply();
                return image.EncodeToJPG();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(image);
            }
        }
    }
}
