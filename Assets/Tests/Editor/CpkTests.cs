// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Threading;
    using System.Linq;
    using System.Text;
    using DataReader.Cpk;
    using DataReader.Cpk.Lzo;
    using FileSystem;
    using NUnit.Framework;

    public sealed class CpkTests
    {
        private string _root;
        [SetUp] public void SetUp() { _root = Path.Combine(Path.GetTempPath(), "pal3-cpk-" + Guid.NewGuid()); Directory.CreateDirectory(_root); }
        [TearDown] public void TearDown() => Directory.Delete(_root, true);
        private static Crc32Hash Hash() { var hash = new Crc32Hash(); hash.Init(); return hash; }

        // Fixed vectors from the original CPK::Crc algorithm, not a standard CRC32 library.
        [TestCase("", 936, 0u)] [TestCase("a", 936, 0x61000000u)] [TestCase("abcd", 936, 0x61626364u)]
        [TestCase("abcde", 936, 0x7BF0FF0Eu)] [TestCase("仙剑三", 936, 0x43E5BA15u)]
        [TestCase("仙劍三", 950, 0x0E8E9A1Au)] [TestCase("data\\test.bin", 936, 0xBA7CB63Au)]
        [TestCase("cbdata\\pal3_softstar.gdb", 936, 0xB27328D6u)]
        [TestCase("cbdata\\pal3a_softstar.gdb", 936, 0x505213ADu)]
        [TestCase("abcd\0ignored", 936, 0x61626364u)]
        public void OriginalCrcVectorsIncludingChineseAndNullTerminationMatch(string text, int codepage, uint expected) =>
            Assert.That(Hash().Compute(text, codepage), Is.EqualTo(expected));

        [TestCase(false)] [TestCase(true)]
        public void SparseArchiveUsesTableOffsetSkipsDeletedEntriesAndReadsSameBytesAfterPreload(bool compressed)
        {
            string path = Fixture("test.cpk", "data\\test.bin", compressed);
            var archive = new CpkArchive(path, Hash(), 936); archive.Init();
            Assert.That(archive.FileExists("DATA/test.BIN", out uint hash), Is.True);
            Assert.That(hash, Is.EqualTo(0xBA7CB63Au));
            Assert.That(archive.ReadAllBytes(hash), Is.EqualTo(Encoding.ASCII.GetBytes("HELLO")));
            archive.LoadArchiveIntoMemory(); Assert.That(archive.ReadAllBytes(hash), Is.EqualTo(Encoding.ASCII.GetBytes("HELLO")));
            Assert.That(LocalGameDataTests.Files(archive.GetRootEntries()), Is.EqualTo(new[] { "data\\test.bin" }));
            archive.DisposeInMemoryArchive(); Assert.That(archive.ReadAllBytes(hash), Is.EqualTo(Encoding.ASCII.GetBytes("HELLO")));
            Assert.Throws<FileNotFoundException>(() => archive.ReadAllBytes(0xDEADBEEF));
            Assert.Throws<InvalidOperationException>(() => archive.ReadAllBytes(0x64617461));
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void CallerBufferOnlyReceivesTheDecodedEntry(bool compressed, bool preload)
        {
            Fixture("q02_01.cpk", "data\\test.bin", compressed);
            var fs = new CpkFileSystem(_root, Hash(), 936);
            fs.Mount("q02_01.cpk", 936);
            if (preload)
                fs.LoadArchiveIntoMemory("q02_01.cpk");
            const string path = "Q02.CPK/DATA/TEST.BIN";
            var destination = Enumerable.Repeat((byte)77, 16).ToArray();
            Assert.That(fs.ReadInto(path, destination), Is.EqualTo(5));
            Assert.That(destination.Take(5), Is.EqualTo(fs.ReadAllBytes(path)));
            Assert.That(destination.Skip(5), Is.All.EqualTo((byte)77));
            Assert.Throws<ArgumentException>(() => fs.ReadInto(path, new byte[4]));
            Assert.Throws<FileNotFoundException>(() => fs.ReadInto("q02.cpk/missing", destination));
        }

        [Test]
        public void VirtualPathsAreCaseAndSeparatorIndependentEvenInTurkishCulture()
        {
            Fixture("test.cpk", "data\\pi01.bin", false);
            var fs = new CpkFileSystem(_root, Hash(), 936); fs.Mount("test.cpk", 936);
            var culture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
                Assert.That(fs.FileExists("TEST.CPK/DATA/PI01.BIN"), Is.True);
                Assert.That(fs.ReadAllBytes("TEST.CPK\\DATA\\PI01.BIN"), Is.EqualTo(Encoding.ASCII.GetBytes("HELLO")));
            }
            finally { CultureInfo.CurrentCulture = culture; }
        }

        [Test]
        public void SegmentedArchiveResolvesLogicalNameAndReportsPhysicalArchive()
        {
            Fixture("q02_01.cpk", "q02_01.cpk\\data\\test.bin", false);
            var fs = new CpkFileSystem(_root, Hash(), 936); fs.Mount("q02_01.cpk", 936);
            Assert.That(fs.FileExists("Q02.CPK/Q02.CPK/DATA/TEST.BIN", out string archive), Is.True);
            Assert.That(archive, Is.EqualTo("q02_01.cpk"));
            Assert.That(fs.ReadAllBytes("q02.cpk\\q02.cpk\\data\\test.bin"), Is.EqualTo(Encoding.ASCII.GetBytes("HELLO")));
            Assert.That(fs.FileExists("q02.cpk\\missing.bin"), Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MetadataReportsReadSizeWithoutReadingPayload(bool compressed)
        {
            string path = Fixture("q02_01.cpk", "data\\test.bin", compressed);
            var fs = new CpkFileSystem(_root, Hash(), 936);
            fs.Mount("q02_01.cpk", 936);
            File.Delete(path);
            var sizes = fs.GetFileSizes("Q02.CPK/DATA/TEST.BIN");
            Assert.That(sizes.length, Is.EqualTo(5));
            Assert.That(sizes.packedLength, Is.EqualTo(compressed ? 9 : 5));
            Assert.Throws<FileNotFoundException>(() => fs.GetFileSizes("q02.cpk/missing"));
        }

        [Test]
        public void TruncatedArchiveHeaderAndIndexTableAreRejected()
        {
            string path = Fixture("test.cpk", "data\\test.bin", false);
            byte[] data = File.ReadAllBytes(path);
            foreach (int length in new[] { 0, 127, 160 + 28 * 7 })
            {
                File.WriteAllBytes(path, data.Take(length).ToArray());
                var archive = new CpkArchive(path, Hash(), 936);
                Assert.That(() => archive.Init(), Throws.InstanceOf<EndOfStreamException>().Or.InstanceOf<InvalidDataException>());
            }
        }

        [Test]
        public void StreamedLzoStopsAtTheReadInProgressWhenCancelled()
        {
            using var cancellation = new CancellationTokenSource();
            byte[] input = { 22, 72, 69, 76, 76, 79, 17, 0, 0 };
            using var stream = new ShortReadStream(input, cancellation);
            var error = Assert.Throws<OperationCanceledException>(() =>
                LzoStreamReader.Read(stream, input.Length, 5, cancellation.Token));
            Assert.That(error.CancellationToken, Is.EqualTo(cancellation.Token));
            Assert.That(stream.Position, Is.EqualTo(1));
        }

        [Test]
        public void StreamedLzoHandlesSplitTokensOverlappingMatchesAndEntryBoundaries()
        {
            // ABCD followed by a distance-one match of length six and a trailing literal.
            byte[] input = { 21, 65, 66, 67, 68, 161, 0, 69, 17, 0, 0, 255 };
            using var stream = new ShortReadStream(input);
            byte[] output = LzoStreamReader.Read(stream, input.Length - 1, 11);
            Assert.That(Encoding.ASCII.GetString(output), Is.EqualTo("ABCDDDDDDDE"));
            Assert.That(stream.ReadByte(), Is.EqualTo(255));
            Assert.Throws<OverflowException>(() => LzoStreamReader.Read(new MemoryStream(input), input.Length, 11));
            Assert.Throws<OverflowException>(() => LzoStreamReader.Read(new MemoryStream(input), 10, 11));
            Assert.Throws<OverflowException>(() => LzoStreamReader.Read(new MemoryStream(input), 11, 10));
            Assert.Throws<OverflowException>(() => LzoStreamReader.Read(new MemoryStream(input), 11, 12));
            Assert.Throws<EndOfStreamException>(() => LzoStreamReader.Read(new MemoryStream(input, 0, 6), 11, 11));
        }

        [TestCase(2049, 0, 0)]
        [TestCase(16385, 17, 4)]
        [TestCase(32768, 25, 0)]
        public void StreamedLzoSupportsExtendedRunsAndDistantMatches(int size, byte token, byte offset)
        {
            // Extended literal run followed by a three-byte reference to its first byte.
            var input = new List<byte> { 0 };
            int extension = size - 18;
            while (extension > 255)
            {
                input.Add(0);
                extension -= 255;
            }
            input.Add((byte)extension);
            byte[] literals = Enumerable.Range(0, size).Select(i => (byte)(i % 251)).ToArray();
            input.AddRange(literals);
            input.Add(token);
            input.Add(offset);
            if (token != 0)
                input.Add(0);
            input.AddRange(new byte[] { 17, 0, 0 });
            byte[] bytes = input.ToArray();
            using var stream = new ShortReadStream(bytes);
            byte[] output = LzoStreamReader.Read(stream, bytes.Length, size + 3);
            Assert.That(output, Is.EqualTo(literals.Concat(literals.Take(3)).ToArray()));
        }

        [Test]
        public void StreamedLzoHandlesShortMatchesAndRejectsInvalidDistancesAndEndMarkers()
        {
            // One literal, a two-byte short match, then a three-byte M3 match.
            byte[] bytes = { 18, 65, 0, 0, 33, 0, 0, 17, 0, 0 };
            Assert.That(LzoStreamReader.Read(new ShortReadStream(bytes), bytes.Length, 6),
                Is.EqualTo(Encoding.ASCII.GetBytes("AAAAAA")));
            bytes[3] = 1;
            Assert.Throws<OverflowException>(() => LzoStreamReader.Read(new MemoryStream(bytes), bytes.Length, 6));
            Assert.That(LzoStreamReader.Read(new MemoryStream(new byte[] { 17, 0, 0 }), 3, 0), Is.Empty);
            Assert.Throws<OverflowException>(() => LzoStreamReader.Read(new MemoryStream(new byte[] { 17, 1, 0 }), 3, 0));
            Assert.Throws<OverflowException>(() => LzoStreamReader.Read(new MemoryStream(new byte[] { 18, 65, 18, 0, 0 }), 5, 1));
        }

        private sealed class ShortReadStream : MemoryStream
        {
            private readonly CancellationTokenSource _cancelOnRead;

            internal ShortReadStream(byte[] data, CancellationTokenSource cancelOnRead = null) : base(data)
            {
                _cancelOnRead = cancelOnRead;
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                _cancelOnRead?.Cancel();
                return base.Read(buffer, offset, Math.Min(count, 1));
            }
        }

        [Test]
        public void LzoRejectsShortInputAndIncorrectDeclaredOutputSize()
        {
            foreach (int length in new[] { 0, 1, 2 })
                Assert.Throws<OverflowException>(() => MiniLzo.Decompress(new byte[length], new byte[5]));
            byte[] compressed = { 22, 72, 69, 76, 76, 79, 17, 0, 0 };
            Assert.Throws<OverflowException>(() => MiniLzo.Decompress(compressed, new byte[10]));
            Assert.Throws<OverflowException>(() => MiniLzo.Decompress(compressed, new byte[4]));
            Assert.DoesNotThrow(() => MiniLzo.Decompress(new byte[] { 17, 0, 0 }, Array.Empty<byte>()));
        }

        [Test]
        public void LargeArchiveEntryStreamsFromItsOwnOffsetAndStopsBeforeTheFileName()
        {
            const int size = 1024 * 1024 + 31;
            byte[] output = new byte[size];
            new Random(508).NextBytes(output);
            var packed = new List<byte> { 0 };
            int extension = size - 18;
            while (extension > 255)
            {
                packed.Add(0);
                extension -= 255;
            }
            packed.Add((byte)extension);
            packed.AddRange(output);
            packed.AddRange(new byte[] { 17, 0, 0 });
            Fixture("test.cpk", @"data\test.bin", true, packed.ToArray(), size);
            var fs = new CpkFileSystem(_root, Hash(), 936);
            fs.Mount("test.cpk", 936);
            byte[] actual = fs.ReadAllBytes(@"test.cpk\data\test.bin", streamCompressedInput: true);
            Assert.That(actual.SequenceEqual(output), Is.True);
        }

        private string Fixture(string name, string virtualPath, bool compressed, byte[] content = null, uint outputSize = 5)
        {
            var crc = Hash();
            var entries = new List<(uint crc, uint parent, uint flag, byte[] data, string name)>();
            string prefix = ""; uint parent = 0;
            string[] parts = virtualPath.Split('\\');
            for (int i = 0; i < parts.Length; i++)
            {
                prefix += (prefix.Length == 0 ? "" : "\\") + parts[i];
                uint key = crc.Compute(prefix, 936); bool directory = i < parts.Length - 1;
                byte[] payload = directory ? Array.Empty<byte>() : content ?? (compressed ?
                    new byte[] { 22, 72, 69, 76, 76, 79, 17, 0, 0 } : Encoding.ASCII.GetBytes("HELLO"));
                entries.Add((key, parent, directory ? 3u : compressed ? 1u : 0x10001u, payload, parts[i]));
                parent = key;
            }
            byte[] data = ProtocolTestData.Build(w =>
            {
                w.Write(0x1A545352u); w.Write(1u); w.Write(160u); w.Write(1024u); w.Write(8u); w.Write((uint)entries.Count);
                w.Write(0u); w.Write(128u); w.Write((uint)(entries.Count + 1)); w.Write(8u); w.Write(1u); w.Write(0u); w.Write(new byte[80]);
                w.At(160); w.Write(new byte[28]); // empty first slot
                uint start = 1024;
                foreach (var entry in entries)
                {
                    byte[] filename = Encoding.ASCII.GetBytes(entry.name + '\0');
                    w.Write(entry.crc); w.Write(entry.flag); w.Write(entry.parent); w.Write(start);
                    w.Write((uint)entry.data.Length);
                    w.Write(entry.data.Length == 0 ? 0u : outputSize);
                    w.Write((uint)filename.Length);
                    long tablePosition = w.BaseStream.Position; w.At(start); w.Write(entry.data); w.Write(filename);
                    start += (uint)(entry.data.Length + filename.Length); w.BaseStream.Position = tablePosition;
                }
                w.Write(0xDEADBEEFu); w.Write(0x11u); w.Write(new byte[20]); // deleted
                w.Write(new byte[(8 - entries.Count - 2) * 28]);
            });
            string path = Path.Combine(_root, name); File.WriteAllBytes(path, data); return path;
        }
    }
}
