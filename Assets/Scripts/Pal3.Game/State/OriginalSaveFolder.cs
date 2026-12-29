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
    using System.Threading;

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

        internal static void AddToTotal(ref long total, byte[] data, byte[] screenshot)
        {
            total += data.Length + (screenshot?.Length ?? 0);
            if (total > MaximumTotalBytes)
                throw new InvalidDataException("所选存档和截图的总大小超过 256 MiB。");
        }

        internal static OriginalArchiveBytes[] Read(string directory, CancellationToken token = default)
        {
            var archives = new List<OriginalArchiveBytes>();
            long total = 0;
            var paths = Enumerate(directory, token).Take(MaximumArchives + 1).ToArray();
            if (paths.Length > MaximumArchives)
                throw new InvalidDataException("文件夹中的存档数量超过 1024 个。");
            foreach (string path in paths.OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ThenBy(path => path, StringComparer.Ordinal))
            {
                token.ThrowIfCancellationRequested();
                byte[] data = SaveSlotStore.ReadBounded(path);
                token.ThrowIfCancellationRequested();
                byte[] image = SaveScreenshot.ReadOriginalSidecar(path);
                AddToTotal(ref total, data, image);
                archives.Add(new OriginalArchiveBytes
                {
                    Name = Path.GetFileName(path),
                    Data = data,
                    Screenshot = image,
                });
            }
            if (archives.Count == 0)
                throw new InvalidDataException("所选文件夹中没有 .arc 或 .save 存档。");
            return archives.ToArray();
        }

        private static IEnumerable<string> Enumerate(string directory, CancellationToken token)
        {
            // Do not follow links out of the user-selected directory.
            foreach (string path in Directory.EnumerateFileSystemEntries(directory))
            {
                token.ThrowIfCancellationRequested();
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
                    foreach (string child in Enumerate(path, token))
                        yield return child;
                }
                else if (string.Equals(Path.GetExtension(path), ".arc", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(Path.GetExtension(path), ".save", StringComparison.OrdinalIgnoreCase))
                    yield return path;
            }
        }
    }
}
