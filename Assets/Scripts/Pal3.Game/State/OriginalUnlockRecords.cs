// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.State
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Text.RegularExpressions;

    internal sealed class OriginalUnlockRecords
    {
        internal const int MaximumBytes = 1024 * 1024;
        private static readonly Regex ExportValue = new("^\\\"(?<name>[^\\\"]+)\\\"\\s*=\\s*dword:(?<value>[0-9a-fA-F]{1,8})\\s*(?:;.*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex ExportName = new("^\\\"(?<name>[^\\\"]+)\\\"", RegexOptions.CultureInvariant);
#if PAL3
        private static readonly string[] MovieKeys =
        {
            "001", "1A", "1C", "1K", "1N", "2E", "2M1", "2M2",
            "3F", "3H", "3L", "4G", "4O1", "4O2", "5F", "6G1",
            "6G2", "6G3", "7C", "7L", "9E", "9I", "10A", "10F",
            "11G", "11J", "12E", "12F", "13D", "13I1", "13I2", "13I3",
            "13J", "14D", "14I1", "14I2", "14K", "14L", "15B1", "15B2",
            "15C1", "15C2", "15F", "15G", "15H1", "15H2", "END1", "END2",
            "END3", "END4", "END5", "END",
        };

#elif PAL3A
        private static readonly string[] MovieKeys =
        {
            "PAL3A", "1C", "1E", "2E", "4H", "5J", "6G", "7N", "9G", "9J1",
            "9J2", "10I", "10M", "13E", "14I", "14L", "15H", "17D", "17F", "17M",
            "18C", "19F1", "19F2", "19F3", "19H1", "19H2", "END1", "END2", "END3", "END",
        };

#endif
        internal string Game => GameSaveSnapshot.CurrentGame;

        internal IReadOnlyList<string> Movies
        {
            get;
        }

        internal int MiniGames
        {
            get;
        }

        internal int? GhostLevel
        {
            get;
        }

        private OriginalUnlockRecords(IReadOnlyList<string> movies, int miniGames, int? ghostLevel)
        {
            Movies = movies;
            MiniGames = miniGames;
            GhostLevel = ghostLevel;
        }

        internal static OriginalUnlockRecords Read(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0 || bytes.Length > MaximumBytes)
                throw new InvalidDataException("Invalid original unlock record size.");
            Encoding encoding = bytes.Length >= 2 && bytes[0] == 0xff && bytes[1] == 0xfe
                ? new UnicodeEncoding(false, true, true)
                : bytes.Length >= 2 && bytes[0] == 0xfe && bytes[1] == 0xff
                    ? new UnicodeEncoding(true, true, true) : new UTF8Encoding(false, true);
            string text;
            try
            {
                text = encoding.GetString(bytes).TrimStart('\ufeff');
            }
            catch (DecoderFallbackException exception)
            {
                if (encoding is UnicodeEncoding || bytes.Length >= 3 &&
                    bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf)
                    throw new InvalidDataException("Invalid original unlock record encoding.", exception);
                // REGEDIT4 can use an ANSI code page. All imported paths,
                // names and DWORDs are ASCII; preserve those bytes while
                // ignoring unrelated localized strings and comments.
                text = Encoding.GetEncoding(28591).GetString(bytes);
            }
            if (text.IndexOf('\0') >= 0)
                throw new InvalidDataException("Unexpected binary original unlock records.");

            var values = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
            string section = null;
            bool export = false;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith(';') || line.StartsWith('#') || line.StartsWith("//"))
                    continue;
                if (line.Equals("Windows Registry Editor Version 5.00", StringComparison.OrdinalIgnoreCase) ||
                    line.Equals("REGEDIT4", StringComparison.OrdinalIgnoreCase))
                {
                    export = true;
                    continue;
                }
                if (line.StartsWith('['))
                {
                    export = true;
                    section = line.EndsWith(']') ? NormalizePath(line[1..^1]) : null;
                    continue;
                }
                if (export)
                {
                    Match name = ExportName.Match(line);
                    if (!name.Success || !Recognized(section, name.Groups["name"].Value))
                        continue;
                    Match value = ExportValue.Match(line);
                    if (!value.Success)
                        throw new InvalidDataException("Unlock record must be an unsigned DWORD.");
                    values[name.Groups["name"].Value] = ParseHex(value.Groups["value"].Value);
                }
                else
                {
                    string[] fields = Regex.Split(line, @"\s+");
                    if (fields.Length < 2 || !Recognized(NormalizePath(fields[0]), fields[1]))
                        continue;
                    if (fields.Length != 3)
                        throw new InvalidDataException("Invalid patch unlock tuple.");
                    values[fields[1]] = ParseHex(fields[2]);
                }
            }
            if (values.Count == 0)
                throw new InvalidDataException("No unlock records for the current game were found.");
            values.TryGetValue("MOVIE_A", out uint first);
            values.TryGetValue("MOVIE_B", out uint second);
            var movies = MovieKeys.Where((_, index) =>
                ((index < 32 ? first : second) & (1u << (index % 32))) != 0).ToArray();
            int mini = 0;
            int? ghostLevel = null;
#if PAL3
            for (int id = 0; id < 3; id++)
                if (values.TryGetValue("S_GAME_" + (char)('A' + id), out uint unlocked) && unlocked != 0)
                    mini |= 1 << id;
#elif PAL3A
            if (values.TryGetValue("LEVEL", out uint level))
            {
                int signedLevel = unchecked((int)level);
                if (signedLevel is < -1 or > 4)
                    throw new InvalidDataException("Invalid original ghost hunting level.");
                ghostLevel = signedLevel;
            }
#endif
            return new OriginalUnlockRecords(movies, mini, ghostLevel);
        }

        private static uint ParseHex(string value)
        {
            if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                value = value[2..];
            if (value.Length is < 1 or > 8 || !uint.TryParse(value, NumberStyles.AllowHexSpecifier,
                    CultureInfo.InvariantCulture, out uint result))
                throw new InvalidDataException("Invalid unlock DWORD.");
            return result;
        }

        private static string NormalizePath(string path)
        {
            foreach (string root in new[] { @"HKEY_LOCAL_MACHINE\", @"HKEY_CURRENT_USER\", @"HKLM\", @"HKCU\" })
                if (path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                {
                    path = path[root.Length..];
                    break;
                }
            const string wow = @"SOFTWARE\WOW6432Node\";
            if (path.StartsWith(wow, StringComparison.OrdinalIgnoreCase))
                path = @"SOFTWARE\" + path[wow.Length..];
            return path.TrimEnd('\\');
        }

        private static bool Recognized(string path, string name)
        {
            if (path == null)
                return false;
            if (path.Equals(@"SOFTWARE\SOFTSTAR\" + GameSaveSnapshot.CurrentGame + "_MOVIE", StringComparison.OrdinalIgnoreCase))
                return name.Equals("MOVIE_A", StringComparison.OrdinalIgnoreCase)
#if PAL3
                    || name.Equals("MOVIE_B", StringComparison.OrdinalIgnoreCase)
#elif PAL3A
                    // There is only one native movie DWORD in PAL3A.
#endif
                    ;
#if PAL3
            return path.Equals(@"SOFTWARE\SOFTSTAR\PAL3_S_GAME", StringComparison.OrdinalIgnoreCase) &&
                (name.Equals("S_GAME_A", StringComparison.OrdinalIgnoreCase) ||
                 name.Equals("S_GAME_B", StringComparison.OrdinalIgnoreCase) ||
                 name.Equals("S_GAME_C", StringComparison.OrdinalIgnoreCase));
#elif PAL3A
            return path.Equals(@"SOFTWARE\SOFTSTAR\PAL3A_SUBGAME", StringComparison.OrdinalIgnoreCase) &&
                name.Equals("LEVEL", StringComparison.OrdinalIgnoreCase);
#endif
        }
    }
}
