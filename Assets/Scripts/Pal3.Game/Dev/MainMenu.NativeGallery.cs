// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Engine.Core.Abstraction;
    using Engine.Utilities;
    using State;
    using TMPro;
    using UI;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.UI;

    public sealed partial class MainMenu
    {
        private enum NativeGalleryTab
        {
            Videos = 0,
#if PAL3A
            Artbook = 1,
            Music = 2,
            Artwork = 3,
            Help = 4,
#elif PAL3
            Music = 1,
            Artwork = 2,
            Help = 3,
#endif
        }

        private readonly struct NativeGalleryMovieSlot
        {
            public readonly string Key;
            public readonly string FallbackKey;
            public readonly string ArtPath;

            public NativeGalleryMovieSlot(string key, string artPath, string fallbackKey = null)
            {
                Key = key;
                ArtPath = artPath;
                FallbackKey = fallbackKey;
            }
        }

        private readonly struct NativeGalleryMusicEntry
        {
            public readonly string Id;
            public readonly string Title;
            public readonly bool IsCombatTrack;

            public NativeGalleryMusicEntry(string id, string title, bool isCombatTrack)
            {
                Id = id;
                Title = title;
                IsCombatTrack = isCombatTrack;
            }
        }

        private readonly struct NativeGalleryArtworkEntry
        {
            public readonly string Id;
            public readonly string Title;
            public readonly string Subtitle;
            public readonly string AssetPath;
            public readonly bool IsCaptionTexture;

            public NativeGalleryArtworkEntry(
                string id,
                string title,
                string subtitle,
                string assetPath,
                bool isCaptionTexture)
            {
                Id = id;
                Title = title;
                Subtitle = subtitle;
                AssetPath = assetPath;
                IsCaptionTexture = isCaptionTexture;
            }
        }

#if PAL3A
        private sealed class NativeArtbookTopic
        {
            public string Title;
            public string TextPath;
            public string ImagePath;
            public Rect ImageRect;
            public string InlineText;
        }

        private sealed class NativeArtbookCategory
        {
            public string Title;
            public string TabArtPrefix;
            public readonly List<NativeArtbookTopic> Topics = new();
        }
#endif

        private static readonly Color NativeGalleryPanelTint = new Color32(14, 22, 28, 210);
        private static readonly Color NativeGalleryInfoBoxTint = new Color32(12, 20, 26, 205);
        private static readonly Color NativeGalleryActiveTabTint = new Color32(255, 226, 138, 255);
        private static readonly Color NativeGalleryMutedText = new Color32(188, 180, 152, 255);
        private static readonly Color NativeGalleryAccentText = new Color32(138, 232, 255, 255);
#if PAL3A
        private static readonly Color NativeGalleryParchmentInk = new Color32(20, 40, 122, 255);
        private static readonly Color NativeGalleryParchmentHeading = new Color32(0, 18, 8, 255);
        private static readonly Color NativeGalleryThumbDim = new Color32(255, 255, 255, 100);
#endif

#if PAL3
        private const string NativeGalleryExitArt = @"ui\Menu\Sub_Exit";
        private const string NativeGalleryVideosBackground = @"ui\Menu\QCYM\background.tga";
        private const string NativeGalleryButtonSfx = "wa001";

        private static readonly Rect NativeGalleryExitRect = new(745f, 537f, 56f, 64f);

        private static readonly NativeGalleryMovieSlot[] NativeGalleryMovieSlots =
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

        private static readonly string[] NativeGalleryMusicIds =
        {
            "PI01", "PI03", "PI05", "PI05A", "PI06", "PI06A", "PI08", "PI09",
            "PI10", "PI10A", "PI11", "PI12", "PI13", "PI14", "PI15", "PI16",
            "PI17", "PI17A", "PI19", "PI20", "PI21", "PI22", "PI23", "PI24",
            "PI24A", "PI25", "PI25A", "PI26", "PI26A", "PI27", "PI27A", "PI28",
            "PI28A", "PI29", "PI30", "PI30A", "PI31", "PI31A", "PI32", "PI33",
            "PI33A", "PI34",
        };

        private static readonly NativeGalleryArtworkEntry[] NativeGalleryArtworkCatalog =
        {
            new("cap_1a", "诗词幕间 · 1A", "原版过场诗词原画（caption\\1A.tga）", "1A", true),
            new("cap_3j", "诗词幕间 · 3J", "原版过场诗词原画（caption\\3J.tga）", "3J", true),
            new("cap_7k", "诗词幕间 · 7K", "原版过场诗词原画（caption\\7K.tga）", "7K", true),
            new("cap_8d", "诗词幕间 · 8D", "原版过场诗词原画（caption\\8D.tga）", "8D", true),
            new("cap_10a", "诗词幕间 · 10A", "原版过场诗词原画（caption\\10A.tga）", "10A", true),
            new("cap_10d", "诗词幕间 · 10D", "原版过场诗词原画（caption\\10D.tga）", "10D", true),
            new("cap_12f", "诗词幕间 · 12F", "原版过场诗词原画（caption\\12f.tga）", "12f", true),
            new("cap_13d", "诗词幕间 · 13D", "原版过场诗词原画（caption\\13D.tga）", "13D", true),
            new("cap_13e", "诗词幕间 · 13E", "原版过场诗词原画（caption\\13E.tga）", "13E", true),
            new("cap_14f", "诗词幕间 · 14F", "原版过场诗词原画（caption\\14f.tga）", "14f", true),
            new("cap_15h", "诗词幕间 · 15H", "原版过场诗词原画（caption\\15H.tga）", "15H", true),
            new("ui_logo", "仙剑奇侠传三 · 标题题字", "原版标题主徽标（ui\\Menu\\LOG0.tga）", @"ui\Menu\LOG0.tga", false),
            new("ui_beijing", "仙剑奇侠传三 · 蜀山云景", "原版标题中央圆景（ui\\Menu\\beijing.tga）", @"ui\Menu\beijing.tga", false),
            new("ui_ditu", "仙剑奇侠传三 · 标题外框", "原版标题屏风边框（ui\\Menu\\ditu.tga）", @"ui\Menu\ditu.tga", false),
            new("ui_qcym", "前尘忆梦 · 鉴赏底图", "原版前尘忆梦界面原画（ui\\Menu\\QCYM\\background.tga）", @"ui\Menu\QCYM\background.tga", false),
            new("ui_jdhy", "旧的回忆 · 读档底图", "原版旧的回忆界面原画（ui\\Menu\\JDHY\\background.tga）", @"ui\Menu\JDHY\background.tga", false),
            new("ui_bbty", "把臂同游 · 拓展底图", "原版把臂同游界面原画（ui\\Menu\\BBTY\\background.tga）", @"ui\Menu\BBTY\background.tga", false),
            new("ui_zzq", "制作群长卷", "原版制作人员名单长图（ui\\UILib\\zzq.tga）", @"ui\UILib\zzq.tga", false),
        };
#elif PAL3A
        private const string NativeGalleryExitArt = @"ui\menu\sub_exit";
        private const string NativeGalleryVideosBackground = @"ui\menu\background.tga";
        private const string NativeGalleryButtonSfx = "wa001";

        private static readonly Rect NativeGalleryExitRect = new(745f, 539f, 56f, 62f);

        private static readonly NativeGalleryMovieSlot[] NativeGalleryMovieSlots =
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

        private static readonly string[] NativeGalleryMusicIds =
        {
            "P01", "P02", "P03", "P04", "P05", "P06", "P07", "P08",
            "P09", "P10", "P11", "P12", "P13", "P14", "P15", "P16",
            "P17", "P18", "P19", "P20", "P21", "P22", "P23", "P24",
            "P25", "P26", "P27", "P28", "P29", "P30", "P31", "P32",
            "P33", "P34", "P41", "P42", "P43", "P44", "P45", "P46",
            "P47", "P48", "P49", "P50", "P51", "P52", "P53", "P54",
            "P55", "P56", "P57", "P58", "P59", "P60", "P61", "P62",
        };

        private static readonly NativeGalleryArtworkEntry[] NativeGalleryArtworkCatalog =
        {
            new("cap_s1", "诗词幕间 · S1", "原版剧情诗词原画（caption\\s1.tga）", "s1", true),
            new("cap_s2", "诗词幕间 · S2", "原版剧情诗词原画（caption\\s2.tga）", "s2", true),
            new("cap_s3", "诗词幕间 · S3", "原版剧情诗词原画（caption\\s3.tga）", "s3", true),
            new("cap_s4", "诗词幕间 · S4", "原版剧情诗词原画（caption\\s4.tga）", "s4", true),
            new("cap_s5", "诗词幕间 · S5", "原版剧情诗词原画（caption\\s5.tga）", "s5", true),
            new("cap_s6", "诗词幕间 · S6", "原版剧情诗词原画（caption\\s6.tga）", "s6", true),
            new("cap_s7", "诗词幕间 · S7", "原版剧情诗词原画（caption\\s7.tga）", "s7", true),
            new("cap_s9", "诗词幕间 · S9", "原版剧情诗词原画（caption\\s9.tga）", "s9", true),
            new("cap_s11", "诗词幕间 · S11", "原版剧情诗词原画（caption\\s11.tga）", "s11", true),
            new("cap_s12", "诗词幕间 · S12", "原版剧情诗词原画（caption\\s12.tga）", "s12", true),
            new("cap_s14", "诗词幕间 · S14", "原版剧情诗词原画（caption\\s14.tga）", "s14", true),
            new("cap_s15", "诗词幕间 · S15", "原版剧情诗词原画（caption\\s15.tga）", "s15", true),
            new("cap_s16", "诗词幕间 · S16", "原版剧情诗词原画（caption\\s16.tga）", "s16", true),
            new("cap_s17", "诗词幕间 · S17", "原版剧情诗词原画（caption\\s17.tga）", "s17", true),
            new("cap_s21", "诗词幕间 · S21", "原版剧情诗词原画（caption\\s21.tga）", "s21", true),
            new("cap_s81", "诗词幕间 · S81", "原版剧情诗词原画（caption\\s81.tga）", "s81", true),
            new("cap_s82", "诗词幕间 · S82", "原版剧情诗词原画（caption\\s82.tga）", "s82", true),
            new("ui_wlxk", "五灵生克属性图", "原版仙剑图目五灵相克图解（ui\\menu\\xjtm\\wlxk.tga）", @"ui\menu\xjtm\wlxk.tga", false),
            new("ui_logo", "问情篇 · 标题题字", "原版标题主徽标（ui\\menu\\log0.tga）", @"ui\menu\log0.tga", false),
            new("ui_beijing", "问情篇 · 标题圆景", "原版标题中央圆景（ui\\menu\\beijing.tga）", @"ui\menu\beijing.tga", false),
            new("ui_ditu", "问情篇 · 标题边框", "原版标题屏风边框（ui\\menu\\ditu.tga）", @"ui\menu\ditu.tga", false),
            new("ui_tm02", "仙剑图目 · 卷轴底板", "原版仙剑图目卷轴底图（ui\\menu\\tm02.tga）", @"ui\menu\tm02.tga", false),
        };

        private static readonly string[] NativeArtbookTabPrefixes =
        {
            @"ui\menu\xjtm\xjtm_ls",
            @"ui\menu\xjtm\xjtm_sj",
            @"ui\menu\xjtm\xjtm_gs",
            @"ui\menu\xjtm\xjtm_ts",
        };
#endif

        private string[] _nativeGalleryMovieDescriptions;
        private List<NativeGalleryMusicEntry> _nativeGalleryMusicCatalog;
        private Dictionary<string, string> _nativeGalleryInstalledVideos;
        private bool _nativeGalleryMusicDirty;
        private string _nativeGalleryPlayingTrack;
        private int _nativeGallerySelectedMusic;
        private int _nativeGallerySelectedArtwork;
        private int _nativeGalleryHelpSection;
        private int _nativeGallerySessionId;
        private bool _nativeGalleryVideoActive;
        private Coroutine _nativeGalleryVideoPlayback;
        private ITexture2D _nativeGalleryActiveCaption;

#if PAL3A
        private List<NativeArtbookCategory> _nativeArtbookCategories;
        private int _nativeArtbookCategoryIndex;
        private int _nativeArtbookTopicIndex;
#endif

        private bool NativeGalleryVideoActive => _nativeGalleryVideoActive;

        private void ShowNativeGallery()
        {
            ShowNativeGalleryTab(NativeGalleryTab.Videos);
        }

        private void ShowNativeArtbook()
        {
#if PAL3A
            ShowNativeGalleryTab(NativeGalleryTab.Artbook);
#elif PAL3
            ShowNativeGalleryTab(NativeGalleryTab.Artwork);
#endif
        }

        private void ShowNativeGalleryTab(NativeGalleryTab tab, int focusIndex = 0)
        {
            DisposeNativeGalleryCaptionTexture();

            switch (tab)
            {
                case NativeGalleryTab.Videos:
                    ShowNativeGalleryVideos(focusIndex);
                    break;
#if PAL3A
                case NativeGalleryTab.Artbook:
                    ShowNativeGalleryArtbook();
                    break;
#endif
                case NativeGalleryTab.Music:
                    ShowNativeGalleryMusic();
                    break;
                case NativeGalleryTab.Artwork:
                    ShowNativeGalleryArtwork(fullscreen: false);
                    break;
                case NativeGalleryTab.Help:
                    ShowNativeGalleryHelp();
                    break;
                default:
                    ShowNativeGalleryVideos(focusIndex);
                    break;
            }
        }

        private void CancelNativeGallerySession()
        {
            _nativeGallerySessionId++;
            _nativeGalleryVideoActive = false;

            Coroutine playback = _nativeGalleryVideoPlayback;
            _nativeGalleryVideoPlayback = null;
            if (playback != null && Pal3.Instance != null)
            {
                Pal3.Instance.StopCoroutine(playback);
            }

            DisposeNativeGalleryCaptionTexture();
            _nativeGalleryMusicDirty = false;
            _nativeGalleryPlayingTrack = null;
        }

        private void ExitNativeGalleryToTitle()
        {
            RestoreNativeGalleryTitleMusic();
            CancelNativeGallerySession();

            if (_nativeView == null)
            {
                return;
            }

            _nativeView.TabRequested = null;
            _nativeView.ActorRequested = null;

            PlayNativeGallerySfx();
            ShowNativeTitle();
        }

        private void RestoreNativeGalleryTitleMusic()
        {
            if (!_nativeGalleryMusicDirty)
            {
                return;
            }

            _nativeGalleryMusicDirty = false;
            _nativeGalleryPlayingTrack = null;

            if (_isInInitView && Pal3.Instance != null)
            {
                Pal3.Instance.Execute(new PlayScriptMusicCommand(AudioConstants.ThemeMusicName, -1));
            }
        }

        private void RestoreNativeGalleryMusicAfterVideo()
        {
            if (!_isInInitView || Pal3.Instance == null)
            {
                return;
            }

            if (_nativeGalleryMusicDirty)
            {
                if (!string.IsNullOrEmpty(_nativeGalleryPlayingTrack))
                {
                    Pal3.Instance.Execute(new PlayScriptMusicCommand(_nativeGalleryPlayingTrack, -1));
                }
            }
            else
            {
                Pal3.Instance.Execute(new PlayScriptMusicCommand(AudioConstants.ThemeMusicName, -1));
            }
        }

        private void BeginNativeGalleryPage(NativeGalleryTab activeTab, string pageTitle, Action back = null)
        {
            Action resolvedBack = back ?? ExitNativeGalleryToTitle;
            NativeBegin(NativeMenuPage.Title, pageTitle, resolvedBack, navigation: false);
            _nativeView.ActorRequested = null;
            _nativeView.TabRequested = delta => CycleNativeGalleryTab(activeTab, delta);
        }

        private void CycleNativeGalleryTab(NativeGalleryTab current, int delta)
        {
            NativeGalleryTab[] order = GetNativeGalleryTabOrder();
            int index = Array.IndexOf(order, current);
            int nextIndex = (Math.Max(0, index) + order.Length + delta) % order.Length;
            PlayNativeGallerySfx();
            ShowNativeGalleryTab(order[nextIndex]);
        }

        private static NativeGalleryTab[] GetNativeGalleryTabOrder()
        {
#if PAL3A
            return new[]
            {
                NativeGalleryTab.Videos,
                NativeGalleryTab.Artbook,
                NativeGalleryTab.Music,
                NativeGalleryTab.Artwork,
                NativeGalleryTab.Help,
            };
#elif PAL3
            return new[]
            {
                NativeGalleryTab.Videos,
                NativeGalleryTab.Music,
                NativeGalleryTab.Artwork,
                NativeGalleryTab.Help,
            };
#endif
        }

        private void DrawNativeGalleryModeTabs(NativeGalleryTab activeTab)
        {
            NativeGalleryTab[] tabs = GetNativeGalleryTabOrder();
#if PAL3A
            const float startX = 28f;
            const float startY = 12f;
            const float tabWidth = 92f;
            const float tabHeight = 32f;
            const float gap = 4f;
#elif PAL3
            const float startX = 44f;
            const float startY = 12f;
            const float tabWidth = 104f;
            const float tabHeight = 34f;
            const float gap = 6f;
#endif
            for (int i = 0; i < tabs.Length; i++)
            {
                NativeGalleryTab tab = tabs[i];
                string label = GetNativeGalleryTabLabel(tab);
                Rect rect = new(startX + i * (tabWidth + gap), startY, tabWidth, tabHeight);
                bool isActive = tab == activeTab;
                Button button = NativeButton(label, rect, () =>
                {
                    if (!isActive)
                    {
                        PlayNativeGallerySfx();
                        ShowNativeGalleryTab(tab);
                    }
                });

                if (isActive && button.targetGraphic is Image image)
                {
                    image.color = NativeGalleryActiveTabTint;
                }
            }
        }

        private static string GetNativeGalleryTabLabel(NativeGalleryTab tab)
        {
            return tab switch
            {
                NativeGalleryTab.Videos => "过场动画",
#if PAL3A
                NativeGalleryTab.Artbook => "仙剑图目",
#endif
                NativeGalleryTab.Music => "音乐鉴赏",
                NativeGalleryTab.Artwork => "原画图鉴",
                NativeGalleryTab.Help => "操作说明",
                _ => "鉴赏",
            };
        }

        private void DrawNativeGalleryExitButton(Action back = null)
        {
            Action target = back ?? ExitNativeGalleryToTitle;
            if (_nativeView.Art != null && _nativeView.Art.Contains(NativeGalleryExitArt + "0.tga"))
            {
                NativeButton("返回标题", NativeGalleryExitRect, target, NativeGalleryExitArt);
            }
            else
            {
                NativeButton("返回", new Rect(668f, 548f, 108f, 36f), target);
            }
        }

        private void ShowNativeGalleryVideos(int focusSlotIndex = 0)
        {
#if PAL3
            const string title = "前尘忆梦";
#elif PAL3A
            const string title = "前尘听梦";
#endif
            BeginNativeGalleryPage(NativeGalleryTab.Videos, title);

            if (_nativeView.Art != null && _nativeView.Art.Contains(NativeGalleryVideosBackground))
            {
                _nativeView.Picture(NativeGalleryVideosBackground, new Rect(0f, 0f, 800f, 600f));
            }
            else
            {
                NativeTitleBackground();
            }

#if PAL3A
            _nativeView.Picture(@"ui\menu\qcym\wz_qcym.tga", new Rect(522f, 7f, 188f, 47f));
#endif
            DrawNativeGalleryModeTabs(NativeGalleryTab.Videos);

            Dictionary<string, string> installed = GetInstalledNativeGalleryVideos();
            string[] descriptions = GetNativeGalleryMovieDescriptions();

#if PAL3
            Rect infoBoxRect = new(404f, 472f, 344f, 58f);
            DrawNativeGallerySolidBox("MovieInfoBackdrop", infoBoxRect, NativeGalleryInfoBoxTint);
            TextMeshProUGUI infoText = _nativeView.Text(
                "MovieInfo",
                string.Empty,
                new Rect(412f, 476f, 328f, 50f),
                16,
                NativeLight);
#elif PAL3A
            Rect smkRect = new(168f, 496f, 457f, 59f);
            if (_nativeView.Picture(@"ui\menu\qcym\smk.tga", smkRect) == null)
            {
                DrawNativeGallerySolidBox("MovieInfoBackdrop", smkRect, NativeGalleryInfoBoxTint);
            }

            TextMeshProUGUI infoText = _nativeView.Text(
                "MovieInfo",
                string.Empty,
                new Rect(186f, 504f, 421f, 44f),
                15,
                NativeLight);
#endif
            infoText.overflowMode = TextOverflowModes.Ellipsis;

            Button preferred = null;
            int availableCount = 0;
            int previewIndex = -1;
            int previewThroughFrame = -1;
            string initialDescription = null;

            for (int i = 0; i < NativeGalleryMovieSlots.Length; i++)
            {
                NativeGalleryMovieSlot slot = NativeGalleryMovieSlots[i];
                Rect cellRect = GetNativeGalleryMovieCellRect(i);
                string description = i < descriptions.Length && !string.IsNullOrWhiteSpace(descriptions[i])
                    ? descriptions[i]
                    : slot.Key;

                bool unlocked = _gameSettings.Progress.IsMovieUnlocked(slot.Key) ||
                    _gameSettings.Progress.IsMovieUnlocked(slot.FallbackKey);
                if (!TryResolveInstalledVideoKey(slot, installed, out string playableKey) || !unlocked)
                {
#if PAL3A
                    Image emptySlot = _nativeView.Picture(@"ui\menu\qcym\dt.tga", cellRect);
                    if (emptySlot != null)
                    {
                        emptySlot.color = NativeGalleryThumbDim;
                    }
#endif
                    continue;
                }

                availableCount++;
                int capturedIndex = i;
                string capturedKey = playableKey;
                string capturedDescription = description;
                string artPath = _nativeView.Art != null && _nativeView.Art.Contains(slot.ArtPath)
                    ? slot.ArtPath
                    : null;

                Button button = NativeButton(
                    capturedDescription,
                    cellRect,
                    () => LaunchNativeGalleryVideo(capturedKey, capturedIndex),
                    artPath);

                // Default focus and pointer down both highlight a thumbnail.
                // Only a completed tap counts as a preview, with no time limit.
                // The normal navigation frame hides on pointer input. Let this
                // thumbnail's highlight own the same frame as its synopsis.
                var control = button.GetComponent<NativeMenuControl>();
                GameObject previewFrame = control.FocusVisual;
                control.FocusVisual = null;
                bool highlighted = false;
                ((NativeMenuButton)button).ConfirmTouch = () =>
                {
                    if (previewIndex == capturedIndex && Time.frameCount <= previewThroughFrame)
                        return true;
                    previewIndex = capturedIndex;
                    previewThroughFrame = highlighted ? int.MaxValue : Time.frameCount;
                    return false;
                };
                MenuHighlight.Attach(button, _nativeView.Highlights, lit =>
                {
                    highlighted = lit;
                    if (previewFrame != null)
                        previewFrame.SetActive(lit);
                    // A newer Down can be dispatched before an earlier completed
                    // tap. Let queued taps finish in order without stealing focus.
                    if (!lit && previewIndex == capturedIndex && previewThroughFrame == int.MaxValue)
                        previewThroughFrame = Time.frameCount;
                    if (lit && infoText != null)
                    {
                        infoText.text = $"{capturedDescription}（{capturedKey}）";
                    }
                });

                if (capturedIndex == focusSlotIndex || preferred == null)
                {
                    preferred = button;
                    initialDescription = $"{capturedDescription}（{capturedKey}）";
                }
            }

            if (availableCount == 0)
            {
                NativePanel(new Rect(140f, 186f, 520f, 184f));
                TextMeshProUGUI emptyTitle = _nativeView.Text(
                    "EmptyVideosTitle",
                    installed.Count == 0 ? "未检测到可用的过场动画文件" : "尚未解锁过场回忆",
                    new Rect(168f, 214f, 464f, 34f),
                    22,
                    NativeLight);
                emptyTitle.alignment = TextAlignmentOptions.Center;

                TextMeshProUGUI emptyBody = _nativeView.Text(
                    "EmptyVideosBody",
                    installed.Count == 0
                        ? "当前数据目录的 movie 文件夹下未找到当前平台支持的视频文件。"
                        : "在故事中经历过场后，可在此重温。回忆记录在各存档之间保留。",
                    new Rect(168f, 258f, 464f, 84f),
                    16,
                    NativeGalleryMutedText);
                emptyBody.alignment = TextAlignmentOptions.Center;
                infoText.text = installed.Count == 0 ? "当前无可播放的过场动画资源" : "继续故事以解锁过场回忆";
            }
            else
            {
                infoText.text = initialDescription ?? "选择过场动画缩略图以播放";
            }

            Rect footerRect = new(44f, 560f, 686f, 28f);
            DrawNativeGallerySolidBox("FooterBackdrop", footerRect, NativeGalleryInfoBoxTint);
            TextMeshProUGUI footer = _nativeView.Text(
                "GalleryFooter",
                $"可用动画 {availableCount}/{NativeGalleryMovieSlots.Length} · 轻触预览，再点播放 · 长按屏幕/空格/ABXY 3 秒跳过 · LB/RB 切页 · Esc 返回",
                new Rect(52f, 564f, 670f, 22f),
                13,
                NativeLight);
            footer.alignment = TextAlignmentOptions.MidlineLeft;
            footer.overflowMode = TextOverflowModes.Ellipsis;

            DrawNativeGalleryExitButton();
            var import = NativeButton("导入原版记录", new Rect(28f, 532f, 132f, 26f), ShowOriginalUnlockRecordPicker);
            NativeComplete(preferred ?? import);
        }

        private static Rect GetNativeGalleryMovieCellRect(int index)
        {
#if PAL3
            const float startX = 44f;
            const float startY = 60f;
            const float cellW = 86f;
            const float cellH = 63f;
            const float stepX = 89f;
            const float stepY = 68f;
            int row = index / 8;
            int col = index % 8;
            return new Rect(startX + col * stepX, startY + row * stepY, cellW, cellH);
#elif PAL3A
            const float startX = 62f;
            const float startY = 62f;
            const float cellW = 104f;
            const float cellH = 77f;
            const float stepX = 114f;
            const float stepY = 85f;
            int row = index / 6;
            int col = index % 6;
            return new Rect(startX + col * stepX, startY + row * stepY, cellW, cellH);
#endif
        }

        private void LaunchNativeGalleryVideo(string movieKey, int focusSlotIndex)
        {
            if (_nativeGalleryVideoActive || !_gameSettings.Progress.IsMovieUnlocked(movieKey))
            {
                return;
            }

            if (Pal3.Instance == null || _gameStateManager == null || _mainMenuCanvasGroup == null)
            {
                return;
            }

            // Verify video file exists before altering menu interactivity or game state.
            if (!TryVerifyNativeGalleryVideoPath(movieKey))
            {
                Pal3.Instance.Execute(new UIDisplayNoteCommand("未找到过场动画文件，无法播放"));
                return;
            }

            PlayNativeGallerySfx();
            int session = ++_nativeGallerySessionId;
            _nativeGalleryVideoActive = true;
            _nativeGalleryVideoPlayback = null;

            // Suspend interaction while preserving the title session for return after playback.
            _eventSystem?.SetSelectedGameObject(null);
            _mainMenuCanvasGroup.alpha = 0f;
            _mainMenuCanvasGroup.blocksRaycasts = false;
            _mainMenuCanvasGroup.interactable = false;

            try
            {
                Pal3.Instance.Execute(new PlayVideoCommand(movieKey));
            }
            catch (Exception)
            {
                CompleteNativeGalleryVideoSession(session, focusSlotIndex);
                throw;
            }

            if (session != _nativeGallerySessionId)
            {
                return;
            }

            if (_gameStateManager.GetCurrentState() != GameState.VideoPlaying)
            {
                CompleteNativeGalleryVideoSession(session, focusSlotIndex);
                return;
            }

            try
            {
                Coroutine playback = Pal3.Instance.StartCoroutine(
                    WaitForNativeGalleryVideoCompletionAsync(session, focusSlotIndex));
                if (session == _nativeGallerySessionId && _nativeGalleryVideoActive)
                {
                    _nativeGalleryVideoPlayback = playback;
                }
            }
            catch (Exception)
            {
                CompleteNativeGalleryVideoSession(session, focusSlotIndex);
                throw;
            }
        }

        private IEnumerator WaitForNativeGalleryVideoCompletionAsync(int session, int focusSlotIndex)
        {
            try
            {
                while (session == _nativeGallerySessionId &&
                       _gameStateManager != null &&
                       _gameStateManager.GetCurrentState() == GameState.VideoPlaying)
                {
                    yield return null;
                }
            }
            finally
            {
                CompleteNativeGalleryVideoSession(session, focusSlotIndex);
            }
        }

        private void CompleteNativeGalleryVideoSession(int session, int focusSlotIndex)
        {
            if (session != _nativeGallerySessionId || !_nativeGalleryVideoActive)
            {
                return;
            }

            _nativeGalleryVideoActive = false;
            _nativeGalleryVideoPlayback = null;

            if (_isInInitView && _nativeView != null && _mainMenuCanvasGroup != null)
            {
                _gameStateManager?.TryGoToState(GameState.UI);
                _mainMenuCanvasGroup.alpha = 1f;
                _mainMenuCanvasGroup.blocksRaycasts = true;
                _mainMenuCanvasGroup.interactable = true;
                RestoreNativeGalleryMusicAfterVideo();
                ShowNativeGalleryTab(NativeGalleryTab.Videos, focusSlotIndex);
            }
        }

        private bool TryVerifyNativeGalleryVideoPath(string movieKey)
        {
            try
            {
                return _partyResources != null && _partyResources.HasVideo(movieKey);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private Dictionary<string, string> GetInstalledNativeGalleryVideos()
        {
            if (_nativeGalleryInstalledVideos != null)
            {
                return _nativeGalleryInstalledVideos;
            }

            Dictionary<string, string> videos = new(StringComparer.OrdinalIgnoreCase);

            try
            {
                if (_partyResources != null)
                {
                    var candidates = NativeGalleryMovieSlots.SelectMany(slot => new[] { slot.Key, slot.FallbackKey });
                    foreach (string stem in _partyResources.GetAvailableVideoNames(candidates))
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

            _nativeGalleryInstalledVideos = videos;
            return _nativeGalleryInstalledVideos;
        }

        private static bool TryResolveInstalledVideoKey(
            NativeGalleryMovieSlot slot,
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

        private string[] GetNativeGalleryMovieDescriptions()
        {
            if (_nativeGalleryMovieDescriptions != null)
            {
                return _nativeGalleryMovieDescriptions;
            }

            int expectedCount = NativeGalleryMovieSlots.Length;
            string[] result = new string[expectedCount];

            try
            {
                if (_partyResources != null && _partyResources.FileExists(@"basedata.cpk\AssisLang.lang"))
                {
                    string content = _partyResources.ReadBaseDataText("AssisLang.lang");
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
                    result[i] = NativeGalleryMovieSlots[i].Key;
                }
            }

            _nativeGalleryMovieDescriptions = result;
            return _nativeGalleryMovieDescriptions;
        }

#if PAL3A
        private void ShowNativeGalleryArtbook()
        {
            BeginNativeGalleryPage(NativeGalleryTab.Artbook, "仙剑图目");
            NativeTitleBackground();
            _nativeView.Picture(@"ui\menu\xjtm\wz_xjtm.tga", new Rect(522f, 7f, 188f, 47f));
            DrawNativeGalleryModeTabs(NativeGalleryTab.Artbook);

            bool hasScrollPaper = _nativeView.Picture(@"ui\menu\tm02.tga", new Rect(28f, 54f, 745f, 487f)) != null;
            if (!hasScrollPaper)
            {
                NativePanel(new Rect(28f, 54f, 745f, 487f));
            }

            List<NativeArtbookCategory> categories = GetNativeArtbookCategories();
            if (categories.Count == 0)
            {
                TextMeshProUGUI empty = _nativeView.Text(
                    "EmptyArtbook",
                    "未在 basedata.cpk 中检测到 xjtm\\xjtm.txt 图目资料。",
                    new Rect(80f, 220f, 640f, 60f),
                    20,
                    hasScrollPaper ? NativeGalleryParchmentInk : NativeLight);
                empty.alignment = TextAlignmentOptions.Center;
                DrawNativeGalleryExitButton();
                NativeComplete();
                return;
            }

            _nativeArtbookCategoryIndex = Math.Clamp(_nativeArtbookCategoryIndex, 0, categories.Count - 1);
            NativeArtbookCategory activeCategory = categories[_nativeArtbookCategoryIndex];
            _nativeArtbookTopicIndex = Math.Clamp(
                _nativeArtbookTopicIndex,
                0,
                Math.Max(0, activeCategory.Topics.Count - 1));

            _nativeView.ActorRequested = delta =>
            {
                _nativeArtbookCategoryIndex = (_nativeArtbookCategoryIndex + categories.Count + delta) % categories.Count;
                _nativeArtbookTopicIndex = 0;
                PlayNativeGallerySfx();
                ShowNativeGalleryArtbook();
            };

            _nativeView.Picture(@"ui\menu\xjtm\tm01.tga", new Rect(46f, 66f, 249f, 46f));

            Button preferred = null;
            for (int i = 0; i < categories.Count; i++)
            {
                int capturedCat = i;
                NativeArtbookCategory category = categories[i];
                bool isSelected = i == _nativeArtbookCategoryIndex;
                Rect catRect = new(46f + i * 64f, 62f, 54f, 55f);
                string art = !string.IsNullOrEmpty(category.TabArtPrefix) &&
                             _nativeView.Art != null &&
                             _nativeView.Art.Contains(category.TabArtPrefix + "0.tga")
                    ? isSelected ? category.TabArtPrefix + "2.tga" : category.TabArtPrefix
                    : null;

                Button catButton = NativeButton(category.Title, catRect, () =>
                {
                    if (_nativeArtbookCategoryIndex != capturedCat)
                    {
                        _nativeArtbookCategoryIndex = capturedCat;
                        _nativeArtbookTopicIndex = 0;
                        PlayNativeGallerySfx();
                        ShowNativeGalleryArtbook();
                    }
                }, art);

                if (isSelected && catButton.targetGraphic is Image catImage && art == null)
                {
                    catImage.color = NativeGalleryActiveTabTint;
                }
            }

            Color headingColor = hasScrollPaper ? NativeGalleryParchmentHeading : NativeLight;
            Color bodyColor = hasScrollPaper ? NativeGalleryParchmentInk : NativeLight;

            TextMeshProUGUI catTitle = _nativeView.Text(
                "ArtbookCategoryTitle",
                activeCategory.Title,
                new Rect(54f, 126f, 180f, 28f),
                19,
                headingColor);
            catTitle.fontStyle = FontStyles.Bold;

            bool hasTman = _nativeView.Art != null && _nativeView.Art.Contains(@"ui\menu\tman0.tga");
            for (int j = 0; j < activeCategory.Topics.Count; j++)
            {
                int capturedTopic = j;
                NativeArtbookTopic topic = activeCategory.Topics[j];
                bool isCurrent = j == _nativeArtbookTopicIndex;
                Rect topicRect = new(48f, 162f + j * 42f, 166f, 34f);

                Button topicButton = NativeButton(
                    topic.Title,
                    topicRect,
                    () =>
                    {
                        if (_nativeArtbookTopicIndex != capturedTopic)
                        {
                            _nativeArtbookTopicIndex = capturedTopic;
                            PlayNativeGallerySfx();
                            ShowNativeGalleryArtbook();
                        }
                    },
                    hasTman ? (isCurrent ? @"ui\menu\tman2.tga" : @"ui\menu\tman") : null);

                if (hasTman)
                {
                    TextMeshProUGUI overlay = _nativeView.Text(
                        "TopicLabel",
                        topic.Title,
                        new Rect(8f, 0f, topicRect.width - 16f, topicRect.height),
                        16,
                        isCurrent ? NativeGalleryParchmentHeading : NativeGalleryParchmentInk,
                        topicButton.transform);
                    overlay.alignment = TextAlignmentOptions.Center;
                    overlay.overflowMode = TextOverflowModes.Truncate;
                    if (isCurrent)
                    {
                        overlay.fontStyle = FontStyles.Bold;
                    }
                }
                else if (isCurrent && topicButton.targetGraphic is Image topicImage)
                {
                    topicImage.color = NativeGalleryActiveTabTint;
                }

                if (isCurrent || preferred == null)
                {
                    preferred = topicButton;
                }
            }

            if (activeCategory.Topics.Count > 0)
            {
                NativeArtbookTopic activeTopic = activeCategory.Topics[_nativeArtbookTopicIndex];
                TextMeshProUGUI topicHeader = _nativeView.Text(
                    "ArtbookTopicHeader",
                    $"{activeCategory.Title} · {activeTopic.Title}",
                    new Rect(236f, 124f, 506f, 30f),
                    20,
                    headingColor);
                topicHeader.fontStyle = FontStyles.Bold;

                if (!string.IsNullOrEmpty(activeTopic.ImagePath) &&
                    _nativeView.Art != null &&
                    _nativeView.Art.Contains(activeTopic.ImagePath))
                {
                    float imageWidth = activeTopic.ImageRect.width > 0f
                        ? Mathf.Min(360f, activeTopic.ImageRect.width)
                        : 256f;
                    float imageHeight = activeTopic.ImageRect.height > 0f
                        ? Mathf.Min(256f, activeTopic.ImageRect.height)
                        : 256f;
                    Rect imageRect = new(
                        236f + (506f - imageWidth) * 0.5f,
                        174f + (256f - imageHeight) * 0.5f,
                        imageWidth,
                        imageHeight);
                    Image diagram = _nativeView.Picture(activeTopic.ImagePath, imageRect);
                    if (diagram != null)
                    {
                        diagram.preserveAspect = true;
                    }

                    TextMeshProUGUI caption = _nativeView.Text(
                        "ArtbookImageCaption",
                        "五灵相克：水克火 · 火克雷 · 雷克风 · 风克土 · 土克水",
                        new Rect(244f, 444f, 480f, 34f),
                        16,
                        bodyColor);
                    caption.alignment = TextAlignmentOptions.Center;
                }
                else
                {
                    string body = LoadNativeArtbookBody(activeTopic, hasScrollPaper);
                    Rect scrollBounds = new(236f, 160f, 514f, 354f);
                    float estimatedHeight = EstimateNativeGalleryTextHeight(body, scrollBounds.width - 30f, 16);
                    ScrollRect scroll = _nativeView.Scroll("ArtbookBodyScroll", scrollBounds, estimatedHeight);
                    TextMeshProUGUI content = _nativeView.Text(
                        "ArtbookBodyText",
                        body,
                        new Rect(6f, 4f, scrollBounds.width - 34f, estimatedHeight),
                        16,
                        bodyColor,
                        scroll.content);
                    content.lineSpacing = 6f;
                    AdjustScrollContentHeight(scroll, content, scrollBounds.height);
                }
            }

            Rect footerRect = new(28f, 558f, 700f, 28f);
            DrawNativeGallerySolidBox("ArtbookFooterBackdrop", footerRect, NativeGalleryInfoBoxTint);
            TextMeshProUGUI footer = _nativeView.Text(
                "ArtbookFooter",
                "原版仙剑图目（xjtm.txt）· LT/RT 切换大类 · LB/RB 切页 · Esc/右键/手柄右侧键返回标题",
                new Rect(38f, 562f, 680f, 22f),
                13,
                NativeLight);
            footer.alignment = TextAlignmentOptions.MidlineLeft;
            footer.overflowMode = TextOverflowModes.Ellipsis;

            DrawNativeGalleryExitButton();
            NativeComplete(preferred);
        }

        private List<NativeArtbookCategory> GetNativeArtbookCategories()
        {
            if (_nativeArtbookCategories != null)
            {
                return _nativeArtbookCategories;
            }

            List<NativeArtbookCategory> categories = new();

            try
            {
                if (_partyResources != null && _partyResources.FileExists(@"basedata.cpk\xjtm\xjtm.txt"))
                {
                    string raw = _partyResources.ReadBaseDataText(@"xjtm\xjtm.txt");
                    List<(string Title, string Info, int ChildCount)> nodes = ParseXjtmNodes(raw);
                    if (nodes.Count > 1)
                    {
                        int cursor = 1;
                        int categoryCount = nodes[0].ChildCount;
                        for (int c = 0; c < categoryCount && cursor < nodes.Count; c++)
                        {
                            var catNode = nodes[cursor++];
                            NativeArtbookCategory category = new()
                            {
                                Title = catNode.Title,
                                TabArtPrefix = c < NativeArtbookTabPrefixes.Length ? NativeArtbookTabPrefixes[c] : null,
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

            _nativeArtbookCategories = categories;
            return _nativeArtbookCategories;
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

        private static NativeArtbookTopic ParseArtbookTopic(string title, string info)
        {
            NativeArtbookTopic topic = new()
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

                    string[] rectTokens = parts[1].Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (rectTokens.Length >= 4 &&
                        float.TryParse(rectTokens[0], out float x) &&
                        float.TryParse(rectTokens[1], out float y) &&
                        float.TryParse(rectTokens[2], out float w) &&
                        float.TryParse(rectTokens[3], out float h))
                    {
                        topic.ImageRect = new Rect(x, y, w, h);
                    }

                    topic.ImagePath = parts[2].Trim();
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

        private string LoadNativeArtbookBody(NativeArtbookTopic topic, bool lightParchment)
        {
            string raw = topic.InlineText ?? string.Empty;
            if (!string.IsNullOrEmpty(topic.TextPath))
            {
                try
                {
                    if (_partyResources != null && _partyResources.FileExists(@"basedata.cpk\" + topic.TextPath))
                    {
                        raw = _partyResources.ReadBaseDataText(topic.TextPath);
                    }
                }
                catch (Exception)
                {
                    raw = string.Empty;
                }
            }

            if (string.IsNullOrWhiteSpace(raw))
            {
                return "暂无对应文本内容。";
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

        private void ShowNativeGalleryMusic()
        {
            BeginNativeGalleryPage(NativeGalleryTab.Music, "音乐鉴赏");
            NativeTitleBackground();
#if PAL3A
            _nativeView.Picture(@"ui\menu\qcym\wz_qcym.tga", new Rect(522f, 7f, 188f, 47f));
#endif
            DrawNativeGalleryModeTabs(NativeGalleryTab.Music);

            List<NativeGalleryMusicEntry> tracks = GetInstalledNativeGalleryMusic();
            NativePanel(new Rect(36f, 58f, 404f, 480f));
            NativePanel(new Rect(454f, 58f, 310f, 466f));

            TextMeshProUGUI listHeader = _nativeView.Text(
                "MusicListHeader",
                $"已安装配乐（{tracks.Count} 首）",
                new Rect(56f, 74f, 364f, 30f),
                20,
                NativeLight);
            listHeader.fontStyle = FontStyles.Bold;

            if (tracks.Count == 0)
            {
                TextMeshProUGUI empty = _nativeView.Text(
                    "EmptyMusic",
                    "未在 music.cpk 中检测到可试听的配乐文件。",
                    new Rect(60f, 180f, 356f, 80f),
                    18,
                    NativeGalleryMutedText);
                empty.alignment = TextAlignmentOptions.Center;
                DrawNativeGalleryExitButton();
                NativeComplete();
                return;
            }

            _nativeGallerySelectedMusic = Math.Clamp(_nativeGallerySelectedMusic, 0, tracks.Count - 1);
            NativeGalleryMusicEntry selectedTrack = tracks[_nativeGallerySelectedMusic];
            Button playButton = null;
            bool pageCompleted = false;

            TextMeshProUGUI detailTitle = _nativeView.Text(
                "MusicDetailTitle",
                string.Empty,
                new Rect(478f, 84f, 262f, 64f),
                20,
                NativeLight);
            detailTitle.fontStyle = FontStyles.Bold;
            detailTitle.enableAutoSizing = true;
            detailTitle.fontSizeMax = 20;
            detailTitle.fontSizeMin = 14;

            TextMeshProUGUI detailMeta = _nativeView.Text(
                "MusicDetailMeta",
                string.Empty,
                new Rect(478f, 156f, 262f, 148f),
                15,
                NativeGalleryMutedText);

            TextMeshProUGUI statusText = _nativeView.Text(
                "MusicStatus",
                string.Empty,
                new Rect(478f, 310f, 262f, 42f),
                15,
                NativeGalleryAccentText);

            void UpdateDetail(int index, NativeGalleryMusicEntry entry, bool lockSelection = true, bool inspectingBlocked = false)
            {
                if (detailTitle == null || detailMeta == null || statusText == null)
                {
                    return;
                }

                if (lockSelection)
                {
                    selectedTrack = entry;
                    _nativeGallerySelectedMusic = index;
                }

                bool blocked = IsNativeGalleryCombatTrackBlocked(entry);
                detailTitle.text = entry.Title;
                detailMeta.text =
                    $"编号：{entry.Id}\n" +
                    $"资源：music.cpk\\music\\{entry.Id}.mp3\n" +
                    $"类型：{(entry.IsCombatTrack ? "战斗配乐" : "场景 / 剧情配乐")}" +
                    (blocked ? "\n\n提示：当前关闭了回合制战斗，请在「逆天改命」的全局设置中开启战斗后再试听。" : string.Empty);

                if (!string.IsNullOrEmpty(_nativeGalleryPlayingTrack))
                {
                    statusText.text = $"当前播放：{_nativeGalleryPlayingTrack}";
                }
                else if (_nativeGalleryMusicDirty)
                {
                    statusText.text = "当前状态：已停止播放";
                }
                else
                {
                    statusText.text = $"当前状态：标题主题曲（{AudioConstants.ThemeMusicName}）";
                }

                if (playButton != null)
                {
                    bool canPlay = !inspectingBlocked && !IsNativeGalleryCombatTrackBlocked(selectedTrack);
                    if (playButton.interactable != canPlay)
                    {
                        playButton.interactable = canPlay;
                        if (pageCompleted && _nativeView != null)
                        {
                            _nativeView.RefreshNavigation();
                        }
                    }
                }
            }

            const float rowHeight = 36f;
            const float rowGap = 4f;
            Rect listBounds = new(54f, 112f, 368f, 404f);
            float contentHeight = tracks.Count * (rowHeight + rowGap);
            ScrollRect scroll = _nativeView.Scroll("MusicListScroll", listBounds, contentHeight);

            Button preferred = null;
            int preferredIndex = _nativeGallerySelectedMusic;
            int bestPreferredDistance = int.MaxValue;
            for (int i = 0; i < tracks.Count; i++)
            {
                int capturedIndex = i;
                NativeGalleryMusicEntry entry = tracks[i];
                bool isCurrentPlaying = string.Equals(
                    _nativeGalleryPlayingTrack,
                    entry.Id,
                    StringComparison.OrdinalIgnoreCase);
                bool blocked = IsNativeGalleryCombatTrackBlocked(entry);

                string prefix = isCurrentPlaying ? "▶ " : string.Empty;
                string suffix = blocked ? "（战斗已关）" : string.Empty;
                Rect rowRect = new(0f, i * (rowHeight + rowGap), listBounds.width - 26f, rowHeight);

                Button row = NativeButton(
                    $"{prefix}{entry.Id} · {entry.Title}{suffix}",
                    rowRect,
                    () =>
                    {
                        _nativeGallerySelectedMusic = capturedIndex;
                        AuditionNativeGalleryTrack(entry);
                    },
                    enabled: !blocked,
                    parent: scroll.content);

                if (isCurrentPlaying && row.targetGraphic is Image rowImage)
                {
                    rowImage.color = NativeGalleryActiveTabTint;
                }

                MenuHighlight.Attach(row, _nativeView.Highlights, deferTouchSelection: true);
                row.GetComponent<NativeMenuControl>().CommittedSelection = () => preferred;
                AttachNativeRowHook(row.gameObject,
                    () => UpdateDetail(capturedIndex, entry, lockSelection: false),
                    onSelect: () =>
                    {
                        preferred = row;
                        UpdateDetail(capturedIndex, entry);
                    },
                    onHoverExit: () => UpdateDetail(_nativeGallerySelectedMusic, selectedTrack, lockSelection: false),
                    onTouchInspect: blocked ? () => UpdateDetail(capturedIndex, entry, lockSelection: false, inspectingBlocked: true) : null);

                if (!blocked)
                {
                    int distance = Math.Abs(capturedIndex - _nativeGallerySelectedMusic);
                    if (distance < bestPreferredDistance)
                    {
                        bestPreferredDistance = distance;
                        preferred = row;
                        preferredIndex = capturedIndex;
                    }
                }
            }

            NativeGalleryMusicEntry selected = tracks[preferredIndex];
            playButton = NativeButton(
                "播放试听",
                new Rect(478f, 364f, 262f, 38f),
                () => AuditionNativeGalleryTrack(selectedTrack),
                enabled: !IsNativeGalleryCombatTrackBlocked(selected));

            UpdateDetail(preferredIndex, selected);

            NativeButton(
                "停止播放",
                new Rect(478f, 412f, 126f, 38f),
                StopNativeGalleryMusic);

            NativeButton(
                "恢复标题曲",
                new Rect(614f, 412f, 126f, 38f),
                () =>
                {
                    RestoreNativeGalleryTitleMusic();
                    PlayNativeGallerySfx();
                    ShowNativeGalleryMusic();
                });

            Rect footerRect = new(36f, 558f, 694f, 28f);
            DrawNativeGallerySolidBox("MusicFooterBackdrop", footerRect, NativeGalleryInfoBoxTint);
            TextMeshProUGUI footer = _nativeView.Text(
                "MusicFooter",
                "离开鉴赏页时将自动恢复标题主题曲 · LB/RB 切页 · Esc/右键/手柄右侧键返回",
                new Rect(46f, 562f, 674f, 22f),
                13,
                NativeLight);
            footer.alignment = TextAlignmentOptions.MidlineLeft;

            DrawNativeGalleryExitButton();
            if (preferred != null)
            {
                NativeMenuView.RevealInScroll(scroll, (RectTransform)preferred.transform);
            }

            NativeComplete(preferred);
            pageCompleted = true;
        }

        private void AuditionNativeGalleryTrack(NativeGalleryMusicEntry entry)
        {
            if (IsNativeGalleryCombatTrackBlocked(entry))
            {
                return;
            }

            PlayNativeGallerySfx();
            _nativeGalleryMusicDirty = true;
            _nativeGalleryPlayingTrack = entry.Id;

            if (Pal3.Instance != null)
            {
                Pal3.Instance.Execute(new PlayScriptMusicCommand(entry.Id, -1));
            }

            ShowNativeGalleryMusic();
        }

        private void StopNativeGalleryMusic()
        {
            PlayNativeGallerySfx();
            _nativeGalleryMusicDirty = true;
            _nativeGalleryPlayingTrack = null;

            if (Pal3.Instance != null)
            {
                Pal3.Instance.Execute(new PlayScriptMusicCommand(AudioConstants.StopMusicName, 1));
            }

            ShowNativeGalleryMusic();
        }

        private bool IsNativeGalleryCombatTrackBlocked(NativeGalleryMusicEntry entry)
        {
            return entry.IsCombatTrack && _gameSettings != null && !_gameSettings.IsTurnBasedCombatEnabled;
        }

        private List<NativeGalleryMusicEntry> GetInstalledNativeGalleryMusic()
        {
            if (_nativeGalleryMusicCatalog != null)
            {
                return _nativeGalleryMusicCatalog;
            }

            Dictionary<string, string> labels = ParseNativeGalleryMusicLabels();
            HashSet<string> combatIds = new(MusicConstants.CombatMusicInfo.Values, StringComparer.OrdinalIgnoreCase);
#if PAL3
            combatIds.Add("PI25");
            combatIds.Add("PI25A");
#endif

            List<NativeGalleryMusicEntry> catalog = new();
            HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

            void TryAdd(string id)
            {
                if (string.IsNullOrEmpty(id) ||
                    id.Equals(AudioConstants.StopMusicName, StringComparison.OrdinalIgnoreCase) ||
                    !seen.Add(id))
                {
                    return;
                }

                if (_partyResources == null || !_partyResources.FileExists(FileConstants.GetMusicFileVirtualPath(id)))
                {
                    return;
                }

                string title;
                if (id.Equals(AudioConstants.ThemeMusicName, StringComparison.OrdinalIgnoreCase))
                {
                    title = "标题主题曲";
                }
                else if (labels.TryGetValue(id, out string parsed) && !string.IsNullOrWhiteSpace(parsed))
                {
                    title = parsed;
                }
                else
                {
                    title = combatIds.Contains(id) ? $"战斗配乐（{id}）" : $"剧情配乐（{id}）";
                }

                catalog.Add(new NativeGalleryMusicEntry(id, title, combatIds.Contains(id)));
            }

            TryAdd(AudioConstants.ThemeMusicName);

            foreach (string id in NativeGalleryMusicIds)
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

            _nativeGalleryMusicCatalog = catalog;
            return _nativeGalleryMusicCatalog;
        }

        private Dictionary<string, string> ParseNativeGalleryMusicLabels()
        {
            Dictionary<string, List<string>> collected = new(StringComparer.OrdinalIgnoreCase);

            try
            {
                if (_partyResources != null && _partyResources.FileExists(@"basedata.cpk\datascript\music.txt"))
                {
                    string text = _partyResources.ReadBaseDataText(@"datascript\music.txt");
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

        private void ShowNativeGalleryArtwork(bool fullscreen)
        {
            DisposeNativeGalleryCaptionTexture();

            List<NativeGalleryArtworkEntry> artworks = GetInstalledNativeGalleryArtworks();
            if (artworks.Count == 0)
            {
                BeginNativeGalleryPage(NativeGalleryTab.Artwork, "原画图鉴");
                NativeTitleBackground();
                DrawNativeGalleryModeTabs(NativeGalleryTab.Artwork);
                NativePanel(new Rect(150f, 190f, 500f, 170f));
                TextMeshProUGUI empty = _nativeView.Text(
                    "EmptyArtwork",
                    "未检测到可浏览的原版原画或诗词幕间贴图资源。",
                    new Rect(180f, 246f, 440f, 60f),
                    19,
                    NativeLight);
                empty.alignment = TextAlignmentOptions.Center;
                DrawNativeGalleryExitButton();
                NativeComplete();
                return;
            }

            _nativeGallerySelectedArtwork = Math.Clamp(_nativeGallerySelectedArtwork, 0, artworks.Count - 1);
            NativeGalleryArtworkEntry selected = artworks[_nativeGallerySelectedArtwork];

            if (fullscreen)
            {
                ShowNativeGalleryArtworkFullscreen(artworks, selected);
                return;
            }

            BeginNativeGalleryPage(NativeGalleryTab.Artwork, "原画图鉴");
            NativeTitleBackground();
#if PAL3A
            _nativeView.Picture(@"ui\menu\qcym\wz_qcym.tga", new Rect(522f, 7f, 188f, 47f));
#endif
            DrawNativeGalleryModeTabs(NativeGalleryTab.Artwork);

            _nativeView.ActorRequested = delta =>
            {
                _nativeGallerySelectedArtwork = (_nativeGallerySelectedArtwork + artworks.Count + delta) % artworks.Count;
                PlayNativeGallerySfx();
                ShowNativeGalleryArtwork(fullscreen: false);
            };

            NativePanel(new Rect(34f, 58f, 248f, 480f));
            NativePanel(new Rect(296f, 58f, 470f, 466f));

            TextMeshProUGUI listTitle = _nativeView.Text(
                "ArtworkListTitle",
                $"原版图鉴（{artworks.Count} 张）",
                new Rect(52f, 74f, 212f, 28f),
                19,
                NativeLight);
            listTitle.fontStyle = FontStyles.Bold;

            const float rowHeight = 36f;
            const float rowGap = 4f;
            Rect listBounds = new(48f, 110f, 220f, 408f);
            ScrollRect scroll = _nativeView.Scroll(
                "ArtworkListScroll",
                listBounds,
                artworks.Count * (rowHeight + rowGap));

            Button preferred = null;
            for (int i = 0; i < artworks.Count; i++)
            {
                int capturedIndex = i;
                NativeGalleryArtworkEntry entry = artworks[i];
                bool isCurrent = i == _nativeGallerySelectedArtwork;

                Button row = NativeButton(
                    entry.Title,
                    new Rect(0f, i * (rowHeight + rowGap), listBounds.width - 24f, rowHeight),
                    () =>
                    {
                        if (_nativeGallerySelectedArtwork != capturedIndex)
                        {
                            _nativeGallerySelectedArtwork = capturedIndex;
                            PlayNativeGallerySfx();
                            ShowNativeGalleryArtwork(fullscreen: false);
                        }
                    },
                    parent: scroll.content);

                if (isCurrent && row.targetGraphic is Image rowImage)
                {
                    rowImage.color = NativeGalleryActiveTabTint;
                }

                if (isCurrent || preferred == null)
                {
                    preferred = row;
                }
            }

            TextMeshProUGUI artTitle = _nativeView.Text(
                "ArtworkTitle",
                selected.Title,
                new Rect(318f, 72f, 426f, 28f),
                20,
                NativeLight);
            artTitle.fontStyle = FontStyles.Bold;

            TextMeshProUGUI artSub = _nativeView.Text(
                "ArtworkSubtitle",
                selected.Subtitle,
                new Rect(318f, 100f, 426f, 22f),
                13,
                NativeGalleryMutedText);
            artSub.overflowMode = TextOverflowModes.Ellipsis;

            Rect frameRect = new(318f, 130f, 426f, 322f);
            DrawNativeGallerySolidBox("ArtworkMatte", frameRect, NativeGalleryPanelTint);
            RenderNativeGalleryArtworkPreview(selected, new Rect(326f, 138f, 410f, 306f));

            NativeButton(
                "上一张",
                new Rect(318f, 468f, 118f, 36f),
                () =>
                {
                    _nativeGallerySelectedArtwork = (_nativeGallerySelectedArtwork + artworks.Count - 1) % artworks.Count;
                    PlayNativeGallerySfx();
                    ShowNativeGalleryArtwork(fullscreen: false);
                });

            NativeButton(
                "下一张",
                new Rect(448f, 468f, 118f, 36f),
                () =>
                {
                    _nativeGallerySelectedArtwork = (_nativeGallerySelectedArtwork + 1) % artworks.Count;
                    PlayNativeGallerySfx();
                    ShowNativeGalleryArtwork(fullscreen: false);
                });

            NativeButton(
                "全屏预览",
                new Rect(586f, 468f, 158f, 36f),
                () =>
                {
                    PlayNativeGallerySfx();
                    ShowNativeGalleryArtwork(fullscreen: true);
                });

            Rect footerRect = new(34f, 558f, 696f, 28f);
            DrawNativeGallerySolidBox("ArtworkFooterBackdrop", footerRect, NativeGalleryInfoBoxTint);
            TextMeshProUGUI footer = _nativeView.Text(
                "ArtworkFooter",
                $"第 {_nativeGallerySelectedArtwork + 1}/{artworks.Count} 张 · LT/RT 切换图片 · LB/RB 切页 · Esc/右键/手柄右侧键返回",
                new Rect(44f, 562f, 676f, 22f),
                13,
                NativeLight);
            footer.alignment = TextAlignmentOptions.MidlineLeft;

            DrawNativeGalleryExitButton();
            if (preferred != null)
            {
                NativeMenuView.RevealInScroll(scroll, (RectTransform)preferred.transform);
            }

            NativeComplete(preferred);
        }

        private void ShowNativeGalleryArtworkFullscreen(
            List<NativeGalleryArtworkEntry> artworks,
            NativeGalleryArtworkEntry selected)
        {
            Action backToList = () =>
            {
                PlayNativeGallerySfx();
                ShowNativeGalleryArtwork(fullscreen: false);
            };

            BeginNativeGalleryPage(NativeGalleryTab.Artwork, selected.Title, backToList);
            DrawNativeGallerySolidBox("FullscreenMatte", new Rect(0f, 0f, 800f, 600f), new Color(0f, 0f, 0f, 0.94f));

            _nativeView.ActorRequested = delta =>
            {
                _nativeGallerySelectedArtwork = (_nativeGallerySelectedArtwork + artworks.Count + delta) % artworks.Count;
                PlayNativeGallerySfx();
                ShowNativeGalleryArtwork(fullscreen: true);
            };

            RenderNativeGalleryArtworkPreview(selected, new Rect(20f, 18f, 760f, 514f));

            DrawNativeGallerySolidBox("FullscreenBar", new Rect(0f, 540f, 800f, 60f), NativeGalleryInfoBoxTint);
            TextMeshProUGUI caption = _nativeView.Text(
                "FullscreenCaption",
                $"{selected.Title}（{_nativeGallerySelectedArtwork + 1}/{artworks.Count}）",
                new Rect(20f, 554f, 380f, 30f),
                18,
                NativeLight);
            caption.overflowMode = TextOverflowModes.Ellipsis;

            NativeButton(
                "上一张",
                new Rect(418f, 552f, 108f, 36f),
                () =>
                {
                    _nativeGallerySelectedArtwork = (_nativeGallerySelectedArtwork + artworks.Count - 1) % artworks.Count;
                    PlayNativeGallerySfx();
                    ShowNativeGalleryArtwork(fullscreen: true);
                });

            NativeButton(
                "下一张",
                new Rect(536f, 552f, 108f, 36f),
                () =>
                {
                    _nativeGallerySelectedArtwork = (_nativeGallerySelectedArtwork + 1) % artworks.Count;
                    PlayNativeGallerySfx();
                    ShowNativeGalleryArtwork(fullscreen: true);
                });

            Button backButton = NativeButton("返回列表", new Rect(654f, 552f, 126f, 36f), backToList);
            NativeComplete(backButton);
        }

        private void RenderNativeGalleryArtworkPreview(NativeGalleryArtworkEntry entry, Rect bounds)
        {
            if (entry.IsCaptionTexture)
            {
                try
                {
                    ITexture2D loaded = _partyResources?.GetCaptionTexture(entry.AssetPath);
                    if (loaded?.NativeObject is Texture texture && texture.width > 0 && texture.height > 0)
                    {
                        _nativeGalleryActiveCaption = loaded;
                        RectTransform container = _nativeView.Rect("CaptionPreviewFrame", bounds);
                        NativeGalleryTextureCleanup cleanup = container.gameObject.AddComponent<NativeGalleryTextureCleanup>();
                        cleanup.Owner = this;
                        cleanup.Texture = loaded;

                        GameObject imageGo = new("CaptionPreviewImage", typeof(RectTransform), typeof(RawImage), typeof(AspectRatioFitter));
                        imageGo.layer = container.gameObject.layer;
                        RectTransform imageRect = (RectTransform)imageGo.transform;
                        imageRect.SetParent(container, false);
                        imageRect.anchorMin = Vector2.zero;
                        imageRect.anchorMax = Vector2.one;
                        imageRect.offsetMin = Vector2.zero;
                        imageRect.offsetMax = Vector2.zero;

                        RawImage rawImage = imageGo.GetComponent<RawImage>();
                        rawImage.texture = texture;
                        rawImage.raycastTarget = false;

                        AspectRatioFitter fitter = imageGo.GetComponent<AspectRatioFitter>();
                        fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                        fitter.aspectRatio = (float)texture.width / texture.height;
                        return;
                    }

                    loaded?.Destroy();
                }
                catch (Exception)
                {
                    // Fall through to honest unavailable text if optional asset fails to decode.
                }
            }
            else
            {
                Image picture = _nativeView.Picture(entry.AssetPath, bounds);
                if (picture != null)
                {
                    picture.preserveAspect = true;
                    return;
                }
            }

            TextMeshProUGUI fallback = _nativeView.Text(
                "ArtworkLoadFallback",
                "当前无法加载此原画资源。",
                bounds,
                16,
                NativeGalleryMutedText);
            fallback.alignment = TextAlignmentOptions.Center;
        }

        private List<NativeGalleryArtworkEntry> GetInstalledNativeGalleryArtworks()
        {
            List<NativeGalleryArtworkEntry> available = new();

            foreach (NativeGalleryArtworkEntry entry in NativeGalleryArtworkCatalog)
            {
                if (entry.IsCaptionTexture)
                {
                    string virtualPath = FileConstants.CaptionFolderVirtualPath + entry.AssetPath + ".tga";
                    if (_partyResources != null && _partyResources.FileExists(virtualPath))
                    {
                        available.Add(entry);
                    }
                }
                else if (_nativeView.Art != null && _nativeView.Art.Contains(entry.AssetPath))
                {
                    available.Add(entry);
                }
            }

            return available;
        }

        private void ShowNativeGalleryHelp()
        {
            BeginNativeGalleryPage(NativeGalleryTab.Help, "操作说明");
            NativeTitleBackground();
#if PAL3A
            _nativeView.Picture(@"ui\menu\xjtm\wz_xjtm.tga", new Rect(522f, 7f, 188f, 47f));
#endif
            DrawNativeGalleryModeTabs(NativeGalleryTab.Help);

            string[] sectionTitles =
            {
                "探索与交互",
                "菜单与鉴赏",
                "战斗与五灵",
            };

            _nativeGalleryHelpSection = Math.Clamp(_nativeGalleryHelpSection, 0, sectionTitles.Length - 1);

            _nativeView.ActorRequested = delta =>
            {
                _nativeGalleryHelpSection = (_nativeGalleryHelpSection + sectionTitles.Length + delta) % sectionTitles.Length;
                PlayNativeGallerySfx();
                ShowNativeGalleryHelp();
            };

            NativePanel(new Rect(36f, 58f, 206f, 476f));
            NativePanel(new Rect(256f, 58f, 510f, 466f));

            TextMeshProUGUI navTitle = _nativeView.Text(
                "HelpNavTitle",
                "说明目录",
                new Rect(56f, 74f, 166f, 28f),
                19,
                NativeLight);
            navTitle.fontStyle = FontStyles.Bold;

            Button preferred = null;
            for (int i = 0; i < sectionTitles.Length; i++)
            {
                int captured = i;
                bool isCurrent = i == _nativeGalleryHelpSection;
                Button button = NativeButton(
                    sectionTitles[i],
                    new Rect(52f, 114f + i * 48f, 174f, 38f),
                    () =>
                    {
                        if (_nativeGalleryHelpSection != captured)
                        {
                            _nativeGalleryHelpSection = captured;
                            PlayNativeGallerySfx();
                            ShowNativeGalleryHelp();
                        }
                    });

                if (isCurrent && button.targetGraphic is Image image)
                {
                    image.color = NativeGalleryActiveTabTint;
                }

                if (isCurrent || preferred == null)
                {
                    preferred = button;
                }
            }

            TextMeshProUGUI bodyHeader = _nativeView.Text(
                "HelpBodyHeader",
                sectionTitles[_nativeGalleryHelpSection],
                new Rect(280f, 74f, 460f, 30f),
                21,
                NativeLight);
            bodyHeader.fontStyle = FontStyles.Bold;

            string bodyText = GetNativeGalleryHelpText(_nativeGalleryHelpSection);
#if PAL3A
            bool showFiveElementDiagram = _nativeGalleryHelpSection == 2 &&
                                          _nativeView.Art != null &&
                                          _nativeView.Art.Contains(@"ui\menu\xjtm\wlxk.tga");
#elif PAL3
            bool showFiveElementDiagram = false;
#endif
            float scrollHeight = showFiveElementDiagram ? 228f : 392f;
            Rect scrollBounds = new(278f, 114f, 468f, scrollHeight);
            float estimatedHeight = EstimateNativeGalleryTextHeight(bodyText, scrollBounds.width - 30f, 16);
            ScrollRect scroll = _nativeView.Scroll("HelpBodyScroll", scrollBounds, estimatedHeight);
            TextMeshProUGUI bodyLabel = _nativeView.Text(
                "HelpBodyText",
                bodyText,
                new Rect(4f, 4f, scrollBounds.width - 32f, estimatedHeight),
                16,
                NativeLight,
                scroll.content);
            bodyLabel.lineSpacing = 6f;
            AdjustScrollContentHeight(scroll, bodyLabel, scrollBounds.height);

#if PAL3A
            if (showFiveElementDiagram)
            {
                Image diagram = _nativeView.Picture(@"ui\menu\xjtm\wlxk.tga", new Rect(432f, 350f, 160f, 160f));
                if (diagram != null)
                {
                    diagram.preserveAspect = true;
                }
            }
#endif

            Rect footerRect = new(36f, 558f, 694f, 28f);
            DrawNativeGallerySolidBox("HelpFooterBackdrop", footerRect, NativeGalleryInfoBoxTint);
            TextMeshProUGUI footer = _nativeView.Text(
                "HelpFooter",
                "支持键鼠 / 手柄 / 触屏混合输入 · LT/RT 切换目录 · LB/RB 切页 · Esc/右键/手柄右侧键返回",
                new Rect(46f, 562f, 674f, 22f),
                13,
                NativeLight);
            footer.alignment = TextAlignmentOptions.MidlineLeft;

            DrawNativeGalleryExitButton();
            NativeComplete(preferred);
        }

        private static string GetNativeGalleryHelpText(int section)
        {
            return section switch
            {
                0 =>
                    "【鼠标与触屏】\n" +
                    "· 左键点击 / 触屏点按：移动、对话或调查场景机关。\n" +
                    "· 鼠标滚轮 / 双指缩放：调整镜头视距。\n" +
                    "· 右键（特定位置）：快捷移动或返回上一级。\n\n" +
                    "【键盘】\n" +
                    "· 方向键：控制角色移动。\n" +
                    "· A / D：旋转镜头方向。\n" +
                    "· Space（空格）：交互调查、继续剧情对话。\n" +
                    "· Tab：切换带队角色。\n" +
#if PAL3
                    "· 战斗中按 R 重复上次操作。读条时可提前按 R 或手柄上方键，下一位手动角色会重复一次自己的上次行动。\n" +
#elif PAL3A
                    "· 战斗中按 R 重复当前角色上次操作。\n" +
#endif
                    "· 队列中可逐人设置自动战斗，系统设置可开启全队自动。按 F5 或点左上按钮关闭本队自动，全员自动时也可按 Esc、右键或手柄右侧键。\n" +
                    "· N：展开或收起小地图。M：打开或关闭御剑大地图。\n" +
                    "· Esc / U：呼出主菜单。\n\n" +
                    "【手柄】\n" +
                    "· 左摇杆：控制角色移动；右摇杆：旋转镜头。按下右摇杆（R3）展开或收起小地图。\n" +
                    "· 下方键（Xbox A / NS B）交互、确认或推进对话。右侧键（Xbox B / NS A）返回。\n" +
                    "· LB / RB 切换带队角色，战斗中切换指令。\n" +
                    "· 战斗时用左摇杆或十字键选择指令，松开后按确认。左侧键回到「击」，上方键重复上次行动。\n" +
                    "· 战斗中按 Start 停止本队自动。探索时按 Start 打开大地图，按 Select 打开主菜单。",
                1 =>
                    "【原生菜单导航】\n" +
                    "· 鼠标点击或触屏点按：直接选择栏目与条目；列表支持滚轮与拖曳滚动。\n" +
                    "· 键盘方向键 / 手柄十字键与摇杆：在按钮、列表与滑块间移动焦点。\n" +
                    "· Enter 或手柄下方键确认。选中道具或可穿戴装备后，按确认即可使用或穿戴。\n" +
                    "· Esc、鼠标右键或手柄右侧键返回。\n" +
                    "· 手柄 LB / RB：快速切换顶部或底部大类页签。\n" +
                    "· 手柄 LT / RT：快速切换角色、原画或目录分组。\n\n" +
                    "【过场动画与配乐鉴赏】\n" +
                    "· 过场动画播放期间，按 Esc 或长按屏幕、空格、ABXY 任一键 3 秒可跳过。\n" +
                    "· 试听配乐后返回标题界面时，将自动恢复标题主题曲。\n" +
                    "· 过场回忆随剧情解锁，记录跨存档保留；播放还需要安装对应过场资源。",
                _ =>
                    "【五灵相克】\n" +
                    "· 水克火 · 火克雷 · 雷克风 · 风克土 · 土克水。\n" +
                    "· 合理搭配五灵仙术与站位，可在战斗中获得显著优势。\n\n" +
                    "【界面与显示适配】\n" +
                    "· 原生菜单保留原版 800×600（4:3）构图，在宽屏、竖屏及异形安全区内等比居中缩放，不拉伸变形。\n" +
                    "· 可在系统设置中调节音乐/音效音量、视角速度、调试信息、自动战斗与画面效果。",
            };
        }

        private void DisposeNativeGalleryCaptionTexture()
        {
            if (_nativeGalleryActiveCaption != null)
            {
                ITexture2D texture = _nativeGalleryActiveCaption;
                _nativeGalleryActiveCaption = null;
                if (!texture.IsNativeObjectDisposed)
                {
                    texture.Destroy();
                }
            }
        }

        private void ReleaseNativeGalleryCaptionIfOwned(ITexture2D texture)
        {
            if (texture == null)
            {
                return;
            }

            if (ReferenceEquals(_nativeGalleryActiveCaption, texture))
            {
                _nativeGalleryActiveCaption = null;
            }

            if (!texture.IsNativeObjectDisposed)
            {
                texture.Destroy();
            }
        }

        private void DrawNativeGallerySolidBox(string name, Rect bounds, Color color, Transform parent = null)
        {
            RectTransform rect = _nativeView.Rect(name, bounds, parent);
            Image image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
        }

        private static void PlayNativeGallerySfx()
        {
            if (Pal3.Instance != null)
            {
                Pal3.Instance.Execute(new PlaySfxCommand(NativeGalleryButtonSfx, 1));
            }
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

        private static float EstimateNativeGalleryTextHeight(string text, float width, int fontSize)
        {
            if (string.IsNullOrEmpty(text))
            {
                return 64f;
            }

            float usableWidth = Mathf.Max(80f, width);
            float charsPerLine = Mathf.Max(8f, usableWidth / (fontSize * 0.96f));
            int totalLines = 0;

            foreach (string paragraph in text.Split('\n'))
            {
                float visualChars = 0f;
                bool insideTag = false;

                for (int i = 0; i < paragraph.Length; i++)
                {
                    char ch = paragraph[i];
                    if (ch == '<')
                    {
                        insideTag = true;
                        continue;
                    }

                    if (insideTag)
                    {
                        if (ch == '>')
                        {
                            insideTag = false;
                        }

                        continue;
                    }

                    visualChars += ch > 127 ? 1f : 0.56f;
                }

                totalLines += Math.Max(1, Mathf.CeilToInt(visualChars / charsPerLine));
            }

            return totalLines * (fontSize * 1.55f) + 32f;
        }

        private void AdjustScrollContentHeight(ScrollRect scroll, TextMeshProUGUI label, float minHeight)
        {
            if (scroll == null || scroll.content == null || label == null || label.font == null)
            {
                return;
            }

            float width = Mathf.Max(40f, label.rectTransform.sizeDelta.x);
            Vector2 preferred = label.GetPreferredValues(label.text, width, 0f);
            float targetHeight = Mathf.Max(minHeight, Mathf.Max(label.rectTransform.sizeDelta.y, preferred.y + 24f));
            label.rectTransform.sizeDelta = new Vector2(width, targetHeight);
            _nativeView.SetScrollContentHeight(scroll, targetHeight);
        }

        private sealed class NativeGalleryTextureCleanup : MonoBehaviour
        {
            [NonSerialized]
            public MainMenu Owner;

            [NonSerialized]
            public ITexture2D Texture;

            private void OnDestroy()
            {
                ITexture2D texture = Texture;
                Texture = null;

                if (Owner != null)
                {
                    Owner.ReleaseNativeGalleryCaptionIfOwned(texture);
                }
                else if (texture != null && !texture.IsNativeObjectDisposed)
                {
                    texture.Destroy();
                }
            }
        }
    }
}
