// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.Tests
{
    using System;
    using System.IO;
    using System.Reflection;
    using DataReader.Cpk;
    using NUnit.Framework;

    public sealed class CpkPreloadTests
    {
        [Test]
        public void PreloadReusesOnlyUnchangedBytesWithoutModifyingAnOutstandingReader()
        {
            string path = Path.GetTempFileName();
            try
            {
                var data = new byte[256 * 1024 + 3];
                data[0] = 1;
                File.WriteAllBytes(path, data);
                DateTime modified = File.GetLastWriteTimeUtc(path);
                var archive = new CpkArchive(path, null, 936);
                var field = typeof(CpkArchive).GetField("_inMemoryArchiveData", BindingFlags.NonPublic | BindingFlags.Instance);
                byte[] Buffer() => (byte[])field.GetValue(archive);

                archive.LoadArchiveIntoMemory();
                byte[] reader = Buffer();
                Assert.That(reader, Is.EqualTo(data));
                archive.DisposeInMemoryArchive();
                Assert.That(Buffer(), Is.Null);
                archive.LoadArchiveIntoMemory();
                Assert.That(Buffer(), Is.SameAs(reader));

                archive.DisposeInMemoryArchive();
                data[data.Length - 1] = 2;
                File.WriteAllBytes(path, data);
                File.SetLastWriteTimeUtc(path, modified);
                archive.LoadArchiveIntoMemory();
                Assert.That(Buffer(), Is.EqualTo(data));
                Assert.That(reader[reader.Length - 1], Is.Zero);

                archive.DisposeInMemoryArchive();
                File.WriteAllBytes(path, new byte[] { 3 });
                archive.LoadArchiveIntoMemory();
                Assert.That(Buffer(), Is.EqualTo(new byte[] { 3 }));
                archive.DisposeInMemoryArchive();
                File.Delete(path);
                Assert.Throws<FileNotFoundException>(() => archive.LoadArchiveIntoMemory());
                Assert.That(Buffer(), Is.Null);
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
