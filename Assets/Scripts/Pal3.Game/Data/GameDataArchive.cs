// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Data
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.IO.Compression;
    using System.Threading;

    internal static class GameDataArchive
    {
        private const string BaseFile = "basedata/basedata.cpk";

        private static readonly uint[] CrcTable = CreateCrcTable();

        private static uint[] CreateCrcTable()
        {
            // ZIP uses the reflected CRC-32 polynomial, unlike the game's CPK path hashes.
            var table = new uint[256];
            for (uint index = 0; index < table.Length; index++)
            {
                uint value = index;
                for (int bit = 0; bit < 8; bit++)
                    value = (value >> 1) ^ ((value & 1) == 0 ? 0u : 0xedb88320u);
                table[index] = value;
            }
            return table;
        }

        // The caller owns an empty, disposable stage. Only a validated stage can become live.
        internal static void Extract(string path, string stage, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            using var input = File.OpenRead(path);
            if (input.Length > GameDataLocationManager.MaxTotalBytes)
                throw new InvalidDataException("游戏数据压缩包过大。");

            using var zip = new ZipArchive(input, ZipArchiveMode.Read);
            if (zip.Entries.Count > GameDataLocationManager.MaxCopyFiles)
                throw new InvalidDataException("游戏数据压缩包中的文件过多。");

            string prefix = null;
            var files = new List<(ZipArchiveEntry Entry, string Name)>();
            foreach (var entry in zip.Entries)
            {
                token.ThrowIfCancellationRequested();
                string name = entry.FullName.Replace('\\', '/');
                if (name.EndsWith("/", StringComparison.Ordinal))
                    continue;

                string[] parts = name.Split('/');
                if (parts.Length > GameDataLocationManager.MaxCopyDepth ||
                    (entry.ExternalAttributes >> 16 & 0xf000) == 0xa000)
                    throw new InvalidDataException("不支持链接或层级过深的目录。");
                bool metadata = false;
                foreach (string part in parts)
                {
                    if (part.Length == 0 || part is "." or ".." || part.Contains(':') || part.Contains('\0'))
                        throw new InvalidDataException("压缩包内含无效路径。");
                    if (part is "__MACOSX" or ".DS_Store" || part.StartsWith("._", StringComparison.Ordinal))
                        metadata = true;
                }
                if (metadata)
                    continue;

                files.Add((entry, name));
                if (name.Equals(BaseFile, StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith("/" + BaseFile, StringComparison.OrdinalIgnoreCase))
                {
                    if (prefix != null)
                        throw new InvalidDataException("请选择仅包含一部作品的压缩包。");
                    prefix = name.Substring(0, name.Length - BaseFile.Length);
                }
            }

            if (prefix == null)
                throw new FileNotFoundException(BaseFile);

            byte[] buffer = new byte[64 * 1024];
            long total = 0;
            var extracted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (entry, name) in files)
            {
                token.ThrowIfCancellationRequested();
                if (!name.StartsWith(prefix, StringComparison.Ordinal))
                    continue;

                string relative = name.Substring(prefix.Length);
                if (!extracted.Add(relative) || entry.Length > GameDataLocationManager.MaxSingleFileBytes ||
                    entry.Length > GameDataLocationManager.MaxTotalBytes - total)
                    throw new InvalidDataException("压缩包内含重名或超出大小限制的文件。");

                string destination = Path.Combine(stage, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                using var source = entry.Open();
                using var target = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                long remaining = entry.Length;
                uint crc = uint.MaxValue;
                int count;
                while ((count = source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    if (count > remaining)
                        throw new InvalidDataException("解压数据超出文件长度。");
                    for (int i = 0; i < count; i++)
                        crc = (crc >> 8) ^ CrcTable[(crc ^ buffer[i]) & 0xff];
                    target.Write(buffer, 0, count);
                    remaining -= count;
                }
                if (remaining != 0 || ~crc != entry.Crc32)
                    throw new InvalidDataException("压缩包内的文件不完整或已损坏。");
                total += entry.Length;
            }
        }
    }
}
