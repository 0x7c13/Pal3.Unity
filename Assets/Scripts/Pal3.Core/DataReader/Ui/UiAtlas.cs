// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.DataReader.Ui
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;

    public readonly struct UiAtlasEntry
    {
        public readonly string Name, Library;
        public readonly int X, Y, Width, Height, LibraryWidth, LibraryHeight, Rotation;

        public UiAtlasEntry(string name, string library, int x, int y, int width, int height,
            int libraryWidth, int libraryHeight, int rotation = 0)
        {
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(library) ||
                x < 0 || y < 0 || width <= 0 || height <= 0 || libraryWidth <= 0 || libraryHeight <= 0 ||
                (long)x + width > libraryWidth || (long)y + height > libraryHeight || rotation is < 0 or > 2)
                throw new InvalidDataException("Invalid native UI atlas rectangle.");
            Name = Normalize(name);
            Library = library;
            X = x;
            Y = y;
            Width = width;
            Height = height;
            LibraryWidth = libraryWidth;
            LibraryHeight = libraryHeight;
            Rotation = rotation;
        }

        public static string Normalize(string name) => name.Replace('/', '\\').ToLowerInvariant();
    }

    public static class UiAtlas
    {
        public static Dictionary<string, UiAtlasEntry> ReadTli(string text)
        {
            var result = new Dictionary<string, UiAtlasEntry>(StringComparer.OrdinalIgnoreCase);
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            using var reader = new StringReader(text);
            while (reader.ReadLine() is { } line)
            {
                line = line.Trim();
                if (line == "#End")
                {
                    if (fields.Count > 0)
                    {
                        var entry = new UiAtlasEntry(fields["t_name"], fields["t_lib"], Number("t_orix"), Number("t_oriy"),
                            Number("t_w"), Number("t_h"), Number("t_libw"), Number("t_libh"), Number("t_m"));
                        result[entry.Name] = entry;
                        fields.Clear();
                    }
                    continue;
                }
                int split = line.IndexOfAny(new[] { ' ', '\t' });
                if (split > 0 && line.StartsWith("t_", StringComparison.Ordinal))
                    fields[line[..split]] = line[(split + 1)..].Trim();
            }
            if (fields.Count != 0 || result.Count == 0)
                throw new InvalidDataException("Incomplete native UI atlas.");
            return result;

            int Number(string key) => int.Parse(fields[key], CultureInfo.InvariantCulture);
        }

        public static Dictionary<string, UiAtlasEntry> ReadUiArtist(string text)
        {
            var result = new Dictionary<string, UiAtlasEntry>(StringComparer.OrdinalIgnoreCase);
            using var reader = new StringReader(text);
            while (reader.ReadLine() is { } flags)
            {
                if (string.IsNullOrWhiteSpace(flags))
                    continue;
                // The first word is an opaque editor field; released files contain nonzero values too.
                string name = Read();
                _ = uint.Parse(Read(), CultureInfo.InvariantCulture);
                int x = Number(), y = Number(), width = Number(), height = Number();
                _ = Number();
                _ = Number();
                string library = Read();
                int libraryWidth = Number(), libraryHeight = Number();
                var entry = new UiAtlasEntry(name, library, x, y, width, height, libraryWidth, libraryHeight);
                result[entry.Name] = entry;
            }
            if (result.Count == 0)
                throw new InvalidDataException("Empty native UI atlas.");
            return result;

            string Read() => reader.ReadLine()?.Trim() ?? throw new InvalidDataException("Truncated UIArtist record.");

            int Number() => int.Parse(Read(), CultureInfo.InvariantCulture);
        }
    }
}
