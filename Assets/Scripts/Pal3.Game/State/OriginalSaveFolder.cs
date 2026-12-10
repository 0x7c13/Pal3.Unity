// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.State
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Security.Cryptography;

    internal sealed class OriginalArchiveBytes
    {
        internal string Name;
        internal byte[] Data;
        internal byte[] Screenshot;
    }

    internal static class OriginalSaveFolder
    {
        internal const int MaximumArchives = 1024;
        internal const long MaximumTotalBytes = 256L * 1024 * 1024;

        internal static string Hash(byte[] data)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", string.Empty);
        }

        internal static OriginalArchiveBytes[] Read(string directory)
        {
            var archives = new List<OriginalArchiveBytes>();
            long total = 0;
            foreach (string path in Enumerate(directory).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            {
                if (archives.Count == MaximumArchives)
                    throw new InvalidDataException("文件夹中的存档数量超过 1024 个。");
                byte[] data = SaveSlotStore.ReadBounded(path);
                total += data.Length;
                if (total > MaximumTotalBytes)
                    throw new InvalidDataException("文件夹中的存档总大小超过 256 MiB。");
                archives.Add(new OriginalArchiveBytes
                {
                    Name = Path.GetFileName(path),
                    Data = data,
                    Screenshot = SaveScreenshot.ReadOriginalSidecar(path),
                });
            }
            if (archives.Count == 0)
                throw new InvalidDataException("所选文件夹中没有 .arc 或 .save 存档。");
            return archives.ToArray();
        }

        private static IEnumerable<string> Enumerate(string directory)
        {
            // Do not follow links out of the user-selected directory.
            foreach (string path in Directory.EnumerateFileSystemEntries(directory).OrderBy(path => path, StringComparer.Ordinal))
            {
                string name = Path.GetFileName(path);
                if (name.StartsWith("._", StringComparison.Ordinal) || name == "__MACOSX")
                    continue;
                FileAttributes attributes;
                try
                {
                    attributes = File.GetAttributes(path);
                }
                catch (FileNotFoundException)
                {
                    continue;
                }
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    continue;
                if ((attributes & FileAttributes.Directory) != 0)
                {
                    foreach (string child in Enumerate(path))
                        yield return child;
                }
                else if (string.Equals(Path.GetExtension(path), ".arc", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(Path.GetExtension(path), ".save", StringComparison.OrdinalIgnoreCase))
                    yield return path;
            }
        }
    }
}
