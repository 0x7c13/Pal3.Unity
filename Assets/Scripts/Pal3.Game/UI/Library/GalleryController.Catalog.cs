// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Library
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using Core.Contract.Constants;

    internal sealed partial class GalleryController
    {
        private readonly struct GalleryMovieSlot
        {
            public readonly string Key;
            public readonly string FallbackKey;
            public readonly string ArtPath;

            public GalleryMovieSlot(string key, string artPath, string fallbackKey = null)
            {
                Key = key;
                ArtPath = artPath;
                FallbackKey = fallbackKey;
            }
        }

        private readonly struct GalleryMusicEntry
        {
            public readonly string Id;
            public readonly string Title;
            public readonly bool IsCombatTrack;

            public GalleryMusicEntry(string id, string title, bool isCombatTrack)
            {
                Id = id;
                Title = title;
                IsCombatTrack = isCombatTrack;
            }
        }

        private readonly struct GalleryArtworkEntry
        {
            public readonly string AssetPath;
            public readonly string Title;
            public readonly string TitleTw;
            public readonly string Subtitle;
            public readonly string SubtitleTw;

            public bool IsCaptionTexture => Title == null;

            public GalleryArtworkEntry(string path, string title = null, string titleTw = null, string subtitle = null, string subtitleTw = null)
            {
                AssetPath = path;
                Title = title;
                TitleTw = titleTw;
                Subtitle = subtitle;
                SubtitleTw = subtitleTw;
            }
        }

#if PAL3A
        private sealed class ArtbookTopic
        {
            public string Title;
            public string TextPath;
            public string InlineText;
        }

        private sealed class ArtbookCategory
        {
            public string Title;
            public readonly List<ArtbookTopic> Topics = new();
        }
#endif

#if PAL3
        private static readonly GalleryMovieSlot[] GalleryMovieSlots =
        {
            new("001", @"ui\Menu\QCYM\QCYM_A0.tga", "Pal3op"),
            new("1A", @"ui\Menu\QCYM\QCYM_A1.tga"),
            new("1C", @"ui\Menu\QCYM\QCYM_A2.tga"),
            new("1K", @"ui\Menu\QCYM\QCYM_A3.tga"),
            new("1N", @"ui\Menu\QCYM\QCYM_A4.tga"),
            new("2E", @"ui\Menu\QCYM\QCYM_A5.tga"),
            new("2M1", @"ui\Menu\QCYM\QCYM_A6.tga"),
            new("2M2", @"ui\Menu\QCYM\QCYM_A7.tga"),
            new("3F", @"ui\Menu\QCYM\QCYM_B0.tga"),
            new("3H", @"ui\Menu\QCYM\QCYM_B1.tga"),
            new("3L", @"ui\Menu\QCYM\QCYM_B2.tga"),
            new("4G", @"ui\Menu\QCYM\QCYM_B3.tga"),
            new("4O1", @"ui\Menu\QCYM\QCYM_B4.tga"),
            new("4O2", @"ui\Menu\QCYM\QCYM_B5.tga"),
            new("5F", @"ui\Menu\QCYM\QCYM_B6.tga"),
            new("6G1", @"ui\Menu\QCYM\QCYM_B7.tga"),
            new("6G2", @"ui\Menu\QCYM\QCYM_C0.tga"),
            new("6G3", @"ui\Menu\QCYM\QCYM_C1.tga"),
            new("7C", @"ui\Menu\QCYM\QCYM_C2.tga"),
            new("7L", @"ui\Menu\QCYM\QCYM_C3.tga"),
            new("9E", @"ui\Menu\QCYM\QCYM_C4.tga"),
            new("9I", @"ui\Menu\QCYM\QCYM_C5.tga"),
            new("10A", @"ui\Menu\QCYM\QCYM_C6.tga"),
            new("10F", @"ui\Menu\QCYM\QCYM_C7.tga"),
            new("11G", @"ui\Menu\QCYM\QCYM_D0.tga"),
            new("11J", @"ui\Menu\QCYM\QCYM_D1.tga"),
            new("12E", @"ui\Menu\QCYM\QCYM_D2.tga"),
            new("12F", @"ui\Menu\QCYM\QCYM_D3.tga"),
            new("13D", @"ui\Menu\QCYM\QCYM_D4.tga"),
            new("13I1", @"ui\Menu\QCYM\QCYM_D5.tga"),
            new("13I2", @"ui\Menu\QCYM\QCYM_D6.tga"),
            new("13I3", @"ui\Menu\QCYM\QCYM_D7.tga"),
            new("13J", @"ui\Menu\QCYM\QCYM_E0.tga"),
            new("14D", @"ui\Menu\QCYM\QCYM_E1.tga"),
            new("14I1", @"ui\Menu\QCYM\QCYM_E2.tga"),
            new("14I2", @"ui\Menu\QCYM\QCYM_E3.tga"),
            new("14K", @"ui\Menu\QCYM\QCYM_E4.tga"),
            new("14L", @"ui\Menu\QCYM\QCYM_E5.tga"),
            new("15B1", @"ui\Menu\QCYM\QCYM_E6.tga"),
            new("15B2", @"ui\Menu\QCYM\QCYM_E7.tga"),
            new("15C1", @"ui\Menu\QCYM\QCYM_F0.tga"),
            new("15C2", @"ui\Menu\QCYM\QCYM_F1.tga"),
            new("15F", @"ui\Menu\QCYM\QCYM_F2.tga"),
            new("15G", @"ui\Menu\QCYM\QCYM_F3.tga"),
            new("15H1", @"ui\Menu\QCYM\QCYM_F4.tga"),
            new("15H2", @"ui\Menu\QCYM\QCYM_F5.tga"),
            new("END1", @"ui\Menu\QCYM\QCYM_F6.tga"),
            new("END2", @"ui\Menu\QCYM\QCYM_F7.tga"),
            new("END3", @"ui\Menu\QCYM\QCYM_J0.tga"),
            new("END4", @"ui\Menu\QCYM\QCYM_J1.tga"),
            new("END5", @"ui\Menu\QCYM\QCYM_J2.tga"),
            new("END", @"ui\Menu\QCYM\QCYM_J3.tga"),
        };

        private static readonly string[] GalleryMusicIds =
        {
            "PI01", "PI03", "PI05", "PI05A", "PI06", "PI06A", "PI08", "PI09",
            "PI10", "PI10A", "PI11", "PI12", "PI13", "PI14", "PI15", "PI16",
            "PI17", "PI17A", "PI19", "PI20", "PI21", "PI22", "PI23", "PI24",
            "PI24A", "PI25", "PI25A", "PI26", "PI26A", "PI27", "PI27A", "PI28",
            "PI28A", "PI29", "PI30", "PI30A", "PI31", "PI31A", "PI32", "PI33",
            "PI33A", "PI34",
        };

        private static readonly GalleryArtworkEntry[] GalleryArtworkCatalog =
        {
            new("1A"),
            new("3J"),
            new("7K"),
            new("8D"),
            new("10A"),
            new("10D"),
            new("12f"),
            new("13D"),
            new("13E"),
            new("14f"),
            new("15H"),
            new(@"ui\Menu\LOG0.tga", "仙剑奇侠传三 · 标题题字", "仙劍奇俠傳三 · 標題題字", "原版标题主徽标", "原版標題主徽標"),
            new(@"ui\Menu\beijing.tga", "仙剑奇侠传三 · 蜀山云景", "仙劍奇俠傳三 · 蜀山雲景", "原版标题中央圆景", "原版標題中央圓景"),
            new(@"ui\Menu\ditu.tga", "仙剑奇侠传三 · 标题外框", "仙劍奇俠傳三 · 標題外框", "原版标题屏风边框", "原版標題屏風邊框"),
            new(@"ui\Menu\QCYM\background.tga", "前尘忆梦 · 鉴赏底图", "前塵憶夢 · 鑑賞底圖", "原版前尘忆梦界面原画", "原版前塵憶夢界面原畫"),
            new(@"ui\Menu\JDHY\background.tga", "旧的回忆 · 读档底图", "舊的回憶 · 讀檔底圖", "原版旧的回忆界面原画", "原版舊的回憶界面原畫"),
            new(@"ui\Menu\BBTY\background.tga", "把臂同游 · 拓展底图", "把臂同遊 · 拓展底圖", "原版把臂同游界面原画", "原版把臂同遊界面原畫"),
            new(@"ui\UILib\zzq.tga", "制作群长卷", "製作群長卷", "原版制作人员名单长图", "原版製作人員名單長圖"),
        };
#elif PAL3A
        private static readonly GalleryMovieSlot[] GalleryMovieSlots =
        {
            new("PAL3A", @"ui\menu\qcym\a0.tga"),
            new("1C", @"ui\menu\qcym\a1.tga"),
            new("1E", @"ui\menu\qcym\a2.tga"),
            new("2E", @"ui\menu\qcym\a3.tga"),
            new("4H", @"ui\menu\qcym\a4.tga"),
            new("5J", @"ui\menu\qcym\a5.tga"),
            new("6G", @"ui\menu\qcym\b0.tga"),
            new("7N", @"ui\menu\qcym\b1.tga"),
            new("9G", @"ui\menu\qcym\b2.tga"),
            new("9J1", @"ui\menu\qcym\b3.tga"),
            new("9J2", @"ui\menu\qcym\b4.tga"),
            new("10I", @"ui\menu\qcym\b5.tga"),
            new("10M", @"ui\menu\qcym\c0.tga"),
            new("13E", @"ui\menu\qcym\c1.tga"),
            new("14I", @"ui\menu\qcym\c2.tga"),
            new("14L", @"ui\menu\qcym\c3.tga"),
            new("15H", @"ui\menu\qcym\c4.tga"),
            new("17D", @"ui\menu\qcym\c5.tga"),
            new("17F", @"ui\menu\qcym\d0.tga"),
            new("17M", @"ui\menu\qcym\d1.tga"),
            new("18C", @"ui\menu\qcym\d2.tga"),
            new("19F1", @"ui\menu\qcym\d3.tga"),
            new("19F2", @"ui\menu\qcym\d4.tga"),
            new("19F3", @"ui\menu\qcym\d5.tga"),
            new("19H1", @"ui\menu\qcym\e0.tga"),
            new("19H2", @"ui\menu\qcym\e1.tga"),
            new("END1", @"ui\menu\qcym\e2.tga"),
            new("END2", @"ui\menu\qcym\e3.tga"),
            new("END3", @"ui\menu\qcym\e4.tga"),
            new("END", @"ui\menu\qcym\e5.tga"),
        };

        private static readonly string[] GalleryMusicIds =
        {
            "P01", "P02", "P03", "P04", "P05", "P06", "P07", "P08",
            "P09", "P10", "P11", "P12", "P13", "P14", "P15", "P16",
            "P17", "P18", "P19", "P20", "P21", "P22", "P23", "P24",
            "P25", "P26", "P27", "P28", "P29", "P30", "P31", "P32",
            "P33", "P34", "P41", "P42", "P43", "P44", "P45", "P46",
            "P47", "P48", "P49", "P50", "P51", "P52", "P53", "P54",
            "P55", "P56", "P57", "P58", "P59", "P60", "P61", "P62",
        };

        private static readonly GalleryArtworkEntry[] GalleryArtworkCatalog =
        {
            new("s1"),
            new("s2"),
            new("s3"),
            new("s4"),
            new("s5"),
            new("s6"),
            new("s7"),
            new("s9"),
            new("s11"),
            new("s12"),
            new("s14"),
            new("s15"),
            new("s16"),
            new("s17"),
            new("s21"),
            new("s81"),
            new("s82"),
            new(@"ui\menu\xjtm\wlxk.tga", "五灵生克属性图", "五靈生克屬性圖", "原版仙剑图目五灵相克图解", "原版仙劍圖目五靈相克圖解"),
            new(@"ui\menu\log0.tga", "问情篇 · 标题题字", "問情篇 · 標題題字", "原版标题主徽标", "原版標題主徽標"),
            new(@"ui\menu\beijing.tga", "问情篇 · 标题圆景", "問情篇 · 標題圓景", "原版标题中央圆景", "原版標題中央圓景"),
            new(@"ui\menu\ditu.tga", "问情篇 · 标题边框", "問情篇 · 標題邊框", "原版标题屏风边框", "原版標題屏風邊框"),
            new(@"ui\menu\tm02.tga", "仙剑图目 · 卷轴底板", "仙劍圖目 · 捲軸底板", "原版仙剑图目卷轴底图", "原版仙劍圖目捲軸底圖"),
        };
#endif

        private string[] _movieDescriptions;
        private List<GalleryMusicEntry> _musicCatalog;
        private Dictionary<string, string> _installedVideos;
#if PAL3A
        private List<ArtbookCategory> _artbookCategories;
#endif

        private bool TryVerifyGalleryVideoPath(string movieKey)
        {
            try
            {
                return _resources != null && _resources.HasVideo(movieKey);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private Dictionary<string, string> GetInstalledGalleryVideos()
        {
            if (_installedVideos != null)
            {
                return _installedVideos;
            }

            Dictionary<string, string> videos = new(StringComparer.OrdinalIgnoreCase);

            try
            {
                if (_resources != null)
                {
                    var candidates = GalleryMovieSlots.SelectMany(slot => new[] { slot.Key, slot.FallbackKey });
                    foreach (string stem in _resources.GetAvailableVideoNames(candidates))
                    {
                        if (!string.IsNullOrEmpty(stem) && !videos.ContainsKey(stem))
                        {
                            videos.Add(stem, stem);
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Keep empty video table if optional movie folder cannot be enumerated.
            }

            _installedVideos = videos;
            return _installedVideos;
        }

        private static bool TryResolveInstalledVideoKey(
            GalleryMovieSlot slot,
            Dictionary<string, string> installed,
            out string resolvedKey)
        {
            if (installed.TryGetValue(slot.Key, out resolvedKey))
            {
                return true;
            }

            if (!string.IsNullOrEmpty(slot.FallbackKey) &&
                installed.TryGetValue(slot.FallbackKey, out resolvedKey))
            {
                return true;
            }

            resolvedKey = null;
            return false;
        }

        private string[] GetGalleryMovieDescriptions()
        {
            if (_movieDescriptions != null)
            {
                return _movieDescriptions;
            }

            int expectedCount = GalleryMovieSlots.Length;
            string[] result = new string[expectedCount];

            try
            {
                if (_resources != null && _resources.FileExists(@"basedata.cpk\AssisLang.lang"))
                {
                    string content = _resources.ReadBaseDataText("AssisLang.lang");
                    bool collecting = false;
                    int index = 0;

                    foreach (string rawLine in content.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string line = rawLine.Trim();
                        if (line.Length == 0 || line[0] == ';')
                        {
                            continue;
                        }

                        if (!collecting)
                        {
                            if (!line.StartsWith("Lang290", StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }

                            collecting = true;
                        }

                        if (TryExtractDollarToken(line, out string value))
                        {
                            result[index++] = value;
                            if (index >= expectedCount)
                            {
                                break;
                            }
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Fall back to slot keys when optional AssisLang.lang is unavailable.
            }

            for (int i = 0; i < expectedCount; i++)
            {
                if (string.IsNullOrWhiteSpace(result[i]))
                {
                    result[i] = GalleryMovieSlots[i].Key;
                }
            }

            _movieDescriptions = result;
            return _movieDescriptions;
        }

#if PAL3A
        private List<ArtbookCategory> GetArtbookCategories()
        {
            if (_artbookCategories != null)
            {
                return _artbookCategories;
            }

            List<ArtbookCategory> categories = new();

            try
            {
                if (_resources != null && _resources.FileExists(@"basedata.cpk\xjtm\xjtm.txt"))
                {
                    string raw = _resources.ReadBaseDataText(@"xjtm\xjtm.txt");
                    List<(string Title, string Info, int ChildCount)> nodes = ParseXjtmNodes(raw);
                    if (nodes.Count > 1)
                    {
                        int cursor = 1;
                        int categoryCount = nodes[0].ChildCount;
                        for (int c = 0; c < categoryCount && cursor < nodes.Count; c++)
                        {
                            var catNode = nodes[cursor++];
                            ArtbookCategory category = new()
                            {
                                Title = catNode.Title,
                            };

                            for (int t = 0; t < catNode.ChildCount && cursor < nodes.Count; t++)
                            {
                                var topicNode = nodes[cursor++];
                                category.Topics.Add(ParseArtbookTopic(topicNode.Title, topicNode.Info));
                            }

                            if (category.Topics.Count > 0)
                            {
                                categories.Add(category);
                            }
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Leave empty if optional xjtm data is unavailable.
            }

            _artbookCategories = categories;
            return _artbookCategories;
        }

        private static List<(string Title, string Info, int ChildCount)> ParseXjtmNodes(string text)
        {
            List<(string Title, string Info, int ChildCount)> nodes = new();
            bool inBlock = false;
            string title = string.Empty;
            string info = string.Empty;
            int childCount = 0;

            foreach (string rawLine in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = rawLine.Trim();
                if (line.Length == 0 || line[0] == ';')
                {
                    continue;
                }

                if (line == "{")
                {
                    inBlock = true;
                    title = string.Empty;
                    info = string.Empty;
                    childCount = 0;
                    continue;
                }

                if (line == "}")
                {
                    if (inBlock)
                    {
                        nodes.Add((title, info, childCount));
                        inBlock = false;
                    }

                    continue;
                }

                if (!inBlock)
                {
                    continue;
                }

                if (line.StartsWith("title", StringComparison.OrdinalIgnoreCase) &&
                    TryExtractDollarToken(line, out string parsedTitle))
                {
                    title = parsedTitle.Trim();
                }
                else if (line.StartsWith("info", StringComparison.OrdinalIgnoreCase) &&
                         TryExtractDollarToken(line, out string parsedInfo))
                {
                    info = parsedInfo.Trim();
                }
                else if (line.StartsWith("childnum", StringComparison.OrdinalIgnoreCase) &&
                         TryExtractDollarToken(line, out string parsedCount) &&
                         int.TryParse(parsedCount.Trim(), out int count))
                {
                    childCount = count;
                }
            }

            return nodes;
        }

        private static ArtbookTopic ParseArtbookTopic(string title, string info)
        {
            ArtbookTopic topic = new()
            {
                Title = title,
            };

            if (string.IsNullOrWhiteSpace(info))
            {
                return topic;
            }

            if (info.Contains('$'))
            {
                string[] parts = info.Split('$');
                if (parts.Length >= 3)
                {
                    string textPart = parts[0].Trim();
                    if (!string.Equals(textPart, "null", StringComparison.OrdinalIgnoreCase))
                    {
                        if (textPart.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                        {
                            topic.TextPath = textPart;
                        }
                        else
                        {
                            topic.InlineText = textPart;
                        }
                    }

                    return topic;
                }
            }

            if (info.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
            {
                topic.TextPath = info;
            }
            else
            {
                topic.InlineText = info;
            }

            return topic;
        }

        private string LoadArtbookBody(ArtbookTopic topic, bool lightParchment)
        {
            string raw = topic.InlineText ?? string.Empty;
            if (!string.IsNullOrEmpty(topic.TextPath))
            {
                try
                {
                    if (_resources != null && _resources.FileExists(@"basedata.cpk\" + topic.TextPath))
                    {
                        raw = _resources.ReadBaseDataText(topic.TextPath);
                    }
                }
                catch (Exception)
                {
                    raw = string.Empty;
                }
            }

            if (string.IsNullOrWhiteSpace(raw))
            {
                return _menu.T("暂无对应文本内容。", "暫無對應文字內容。");
            }

            return FormatXjtmRichText(raw, lightParchment);
        }
#endif

        internal static string FormatXjtmRichText(string raw, bool lightParchment)
        {
            if (string.IsNullOrEmpty(raw))
            {
                return string.Empty;
            }

            string headingHex = lightParchment ? "#001408" : "#FFE498";
            string bodyHex = lightParchment ? "#14287A" : "#FFEAB1";
            StringBuilder builder = new(raw.Length + 64);
            bool colorOpen = false;
            int index = 0;

            while (index < raw.Length)
            {
                if (raw[index] == '\\' && index + 1 < raw.Length)
                {
                    char code = raw[index + 1];
                    if (code == 't')
                    {
                        builder.Append("\u3000\u3000");
                        index += 2;
                        continue;
                    }

                    if (code == 's' || code == 'c')
                    {
                        int openParen = index + 2 < raw.Length && raw[index + 2] == '='
                            ? index + 3
                            : index + 2;
                        if (openParen < raw.Length && raw[openParen] == '(')
                        {
                            int closeParen = raw.IndexOf(')', openParen + 1);
                            if (closeParen > openParen)
                            {
                                if (code == 'c')
                                {
                                    string colorSpec = raw.Substring(openParen, closeParen - openParen + 1);
                                    bool isHeading = IsXjtmHeadingColor(colorSpec);
                                    if (colorOpen)
                                    {
                                        builder.Append("</color>");
                                    }

                                    builder.Append("<color=");
                                    builder.Append(isHeading ? headingHex : bodyHex);
                                    builder.Append('>');
                                    colorOpen = true;
                                }

                                index = closeParen + 1;
                                continue;
                            }
                        }
                    }
                }

                if (raw[index] != '\r')
                {
                    builder.Append(raw[index]);
                }

                index++;
            }

            if (colorOpen)
            {
                builder.Append("</color>");
            }

            return builder.ToString().Trim();
        }

        private static bool IsXjtmHeadingColor(string colorSpec)
        {
            int openParen = colorSpec.IndexOf('(');
            int closeParen = colorSpec.LastIndexOf(')');
            if (openParen < 0 || closeParen <= openParen)
            {
                return false;
            }

            string inner = colorSpec.Substring(openParen + 1, closeParen - openParen - 1);
            string[] channels = inner.Split(',');
            return channels.Length == 3 &&
                   int.TryParse(channels[0].Trim(), out int red) &&
                   int.TryParse(channels[1].Trim(), out int green) &&
                   int.TryParse(channels[2].Trim(), out int blue) &&
                   red == 0 && green == 10 && blue == 0;
        }

        private List<GalleryMusicEntry> GetInstalledGalleryMusic()
        {
            if (_musicCatalog != null)
            {
                return _musicCatalog;
            }

            Dictionary<string, string> labels = ParseGalleryMusicLabels();
            HashSet<string> combatIds = new(MusicConstants.CombatMusicInfo.Values, StringComparer.OrdinalIgnoreCase);
#if PAL3
            combatIds.Add("PI25");
            combatIds.Add("PI25A");
#endif

            List<GalleryMusicEntry> catalog = new();
            HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

            void TryAdd(string id)
            {
                if (string.IsNullOrEmpty(id) ||
                    id.Equals(AudioConstants.StopMusicName, StringComparison.OrdinalIgnoreCase) ||
                    !seen.Add(id))
                {
                    return;
                }

                if (_resources == null || !_resources.FileExists(FileConstants.GetMusicFileVirtualPath(id)))
                {
                    return;
                }

                string title;
                if (id.Equals(AudioConstants.ThemeMusicName, StringComparison.OrdinalIgnoreCase))
                {
                    title = _menu.T("标题主题曲", "標題主題曲");
                }
                else if (labels.TryGetValue(id, out string parsed) && !string.IsNullOrWhiteSpace(parsed))
                {
                    title = parsed;
                }
                else
                {
                    title = combatIds.Contains(id) ? _menu.T($"战斗配乐（{id}）", $"戰鬥配樂（{id}）") : _menu.T($"剧情配乐（{id}）", $"劇情配樂（{id}）");
                }

                catalog.Add(new GalleryMusicEntry(id, title, combatIds.Contains(id)));
            }

            TryAdd(AudioConstants.ThemeMusicName);

            foreach (string id in GalleryMusicIds)
            {
                TryAdd(id);
            }

            foreach (string id in MusicConstants.SceneMusicInfo.Values)
            {
                TryAdd(id);
            }

            foreach (string id in MusicConstants.CombatMusicInfo.Values)
            {
                TryAdd(id);
            }

            _musicCatalog = catalog;
            return _musicCatalog;
        }

        private Dictionary<string, string> ParseGalleryMusicLabels()
        {
            Dictionary<string, List<string>> collected = new(StringComparer.OrdinalIgnoreCase);

            try
            {
                if (_resources != null && _resources.FileExists(@"basedata.cpk\datascript\music.txt"))
                {
                    string text = _resources.ReadBaseDataText(@"datascript\music.txt");
                    foreach (string rawLine in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string line = rawLine.Trim();
                        if (!TryExtractDollarToken(line, out string musicId))
                        {
                            continue;
                        }

                        musicId = musicId.Trim();
                        if (string.IsNullOrEmpty(musicId) ||
                            musicId.Equals(AudioConstants.StopMusicName, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        int commentIndex = line.IndexOf("//", StringComparison.Ordinal);
                        if (commentIndex < 0)
                        {
                            continue;
                        }

                        string comment = line[(commentIndex + 2)..].Trim();
                        if (string.IsNullOrWhiteSpace(comment))
                        {
                            continue;
                        }

                        if (!collected.TryGetValue(musicId, out List<string> list))
                        {
                            list = new List<string>();
                            collected[musicId] = list;
                        }

                        if (!list.Contains(comment, StringComparer.Ordinal))
                        {
                            list.Add(comment);
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Ignore missing optional music.txt metadata.
            }

            Dictionary<string, string> labels = new(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, List<string>> pair in collected)
            {
                IEnumerable<string> firstTwo = pair.Value.Take(2);
                labels[pair.Key] = string.Join(" / ", firstTwo);
            }

            return labels;
        }

        private List<GalleryArtworkEntry> GetInstalledGalleryArtworks()
        {
            List<GalleryArtworkEntry> available = new();

            foreach (GalleryArtworkEntry entry in GalleryArtworkCatalog)
            {
                if (entry.IsCaptionTexture)
                {
                    string virtualPath = FileConstants.CaptionFolderVirtualPath + entry.AssetPath + ".tga";
                    if (_resources != null && _resources.FileExists(virtualPath))
                    {
                        available.Add(entry);
                    }
                }
                else if (_menu.MenuAssets.Contains(entry.AssetPath))
                {
                    available.Add(entry);
                }
            }

            return available;
        }

        private static bool TryExtractDollarToken(string line, out string value)
        {
            int start = line.IndexOf('$');
            int end = line.LastIndexOf('&');
            if (start >= 0 && end > start)
            {
                value = line.Substring(start + 1, end - start - 1);
                return true;
            }

            value = null;
            return false;
        }
    }
}
