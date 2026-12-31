// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Library
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Data;
    using Settings;
    using State;
    using UI.Toolkit;
    using UnityEngine;

    internal sealed partial class GalleryController
    {
        private readonly MainMenu _menu;
        private readonly GameResourceProvider _resources;
        private readonly GameSettings _gameSettings;
        private readonly GameStateManager _gameStateManager;

        internal GalleryController(MainMenu menu, GameResourceProvider resources, GameSettings settings, GameStateManager state)
        {
            _menu = menu;
            _resources = resources;
            _gameSettings = settings;
            _gameStateManager = state;
        }

        internal static IEnumerable<string> MovieKeys => GalleryMovieSlots.Select(slot => slot.Key);

        private enum GalleryTab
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

        private int _selectedMusic;

        internal void ShowArtbook()
        {
#if PAL3A
            ShowTab(GalleryTab.Artbook);
#elif PAL3
            ShowTab(GalleryTab.Artwork);
#endif
        }

        internal void ShowVideos() => ShowTab(GalleryTab.Videos);

        private void ShowTab(GalleryTab tab, int focusIndex = 0)
        {
            var tabs = GetTabOrder();
            var page = new LibraryPage(_menu.T("典藏鉴赏", "典藏鑑賞"), ExitGalleryToTitle)
            {
                Tabs = tabs.Select(GetTabLabel).ToArray(),
                Tab = Array.IndexOf(tabs, tab),
                Switch = index => ShowTab(tabs[index], tabs[index] == GalleryTab.Music ? _selectedMusic : 0),
                Index = focusIndex,
                PreviewFirst = true,
                Description = _menu.T("暂无可鉴赏的内容", "暫無可鑑賞的內容")
            };
            MenuAssetCache pictures = null;
            Sprite GalleryIcon(string path) => (pictures ??= new MenuAssetCache(_menu.MenuAssets)).Get(path);
            page.ReleasePictures = () =>
            {
                pictures?.Dispose();
                pictures = null;
            };
            switch (tab)
            {
                case GalleryTab.Videos:
                    var movies = GetInstalledGalleryVideos();
                    var descriptions = GetGalleryMovieDescriptions();
                    int count = 0;
                    for (int i = 0; i < GalleryMovieSlots.Length; i++)
                    {
                        var slot = GalleryMovieSlots[i];
                        string number = (i + 1).ToString("00");
                        if (!TryResolveInstalledVideoKey(slot, movies, out string key))
                        {
                            page.Add("影片  " + number, _menu.T("资源缺失", "資源缺失"), null, _menu.T("未找到影片，请检查游戏资源目录。", "未找到影片，請檢查遊戲資源目錄。"));
                            continue;
                        }
                        if (!_gameSettings.Progress.IsMovieUnlocked(key))
                        {
                            page.Add("影片  " + number, _menu.T("未解锁", "未解鎖"), null, _menu.T("随故事推进解锁影片，也可导入原版解锁记录。", "隨故事推進解鎖影片，也可導入原版解鎖記錄。"));
                            continue;
                        }
                        count++;
                        int index = i;
                        var film = page.Add("影片  " + number, null, () => LaunchGalleryVideo(key, index),
                            descriptions.ElementAtOrDefault(i) ?? slot.Key, "播放");
                        film.Icon = () => GalleryIcon(slot.ArtPath);
                        if (count == 1 && focusIndex == 0)
                            page.Index = i;
                    }
                    page.Status = _menu.T($"已解锁   {count} / {page.Rows.Count}", $"已解鎖   {count} / {page.Rows.Count}");
                    page.Preview = LibraryPreview.Movie;
                    page.Tool(_menu.T("导入解锁记录", "導入解鎖記錄"), _menu.ShowOriginalUnlockRecordPicker);
                    break;
#if PAL3A
                case GalleryTab.Artbook:
                    page.Status = _menu.T("仙剑图目", "仙劍圖目");
                    page.Preview = LibraryPreview.Text;
                    page.RichText = true;
                    foreach (var category in GetArtbookCategories())
                    {
                        foreach (var topic in category.Topics)
                        {
                            var row = page.Add(topic.Title, category.Title, null, category.Title);
                            string body = null;
                            row.Read = () => body ??= LoadArtbookBody(topic, false);
                        }
                    }
                    break;
#endif
                case GalleryTab.Music:
                    page.Preview = LibraryPreview.Music;
                    _selectedMusic = focusIndex;
                    page.Selected = index => _selectedMusic = index;
                    foreach (var track in GetInstalledGalleryMusic())
                    {
                        bool playing = _playingTrack == track.Id;
                        if (IsGalleryCombatTrackBlocked(track))
                            page.Add(track.Title, "已停用", null, _menu.T("请在全局设置中开启战斗后再试听。", "請在全局設置中開啟戰鬥後再試聽。"));
                        else
                            page.Add(track.Title, playing ? "播放中" : null,
                                playing ? StopGalleryMusic : () => AuditionGalleryTrack(track),
                                track.IsCombatTrack ? _menu.T("战斗乐曲", "戰鬥樂曲") : _menu.T("故事乐曲", "故事樂曲"), playing ? "停止" : _menu.T("试听", "試聽"));
                    }
                    page.Status = _menu.T($"配乐   ·   {page.Rows.Count} 首", $"配樂   ·   {page.Rows.Count} 首");
                    if (_playingTrack != null)
                        page.Tool("停止播放", StopGalleryMusic);
                    break;
                case GalleryTab.Artwork:
                    page.Status = _menu.T("原画鉴赏", "原畫鑑賞");
                    page.Fullscreen = true;
                    page.ReleasePictures += DisposeGalleryCaptionTexture;
                    foreach (var art in GetInstalledGalleryArtworks())
                    {
                        if (art.IsCaptionTexture)
                        {
                            string title = _menu.T("诗词幕间", "詩詞幕間") + " · " + art.AssetPath.ToUpperInvariant();
#if PAL3
                            string caption = _menu.T("原版过场诗词原画", "原版過場詩詞原畫");
#elif PAL3A
                            string caption = _menu.T("原版剧情诗词原画", "原版劇情詩詞原畫");
#endif
                            page.Add(title, null, null, $@"{caption}（caption\{art.AssetPath}.tga）").Picture = () => GalleryCaption(art.AssetPath);
                        }
                        else
                        {
                            string detail = _menu.T(art.Subtitle, art.SubtitleTw) + $"（{art.AssetPath}）";
                            page.Add(_menu.T(art.Title, art.TitleTw), null, null, detail).Icon = () => GalleryIcon(art.AssetPath);
                        }
                    }
                    break;
                case GalleryTab.Help:
                    page.Preview = LibraryPreview.Text;
                    string[] names = { _menu.T("探索与交互", "探索與交互"), _menu.T("菜单与操作", "選單與操作"), _menu.T("战斗与五灵", "戰鬥與五靈") };
                    for (int i = 0; i < names.Length; i++)
                    {
                        string body = GetGalleryHelpText(i);
                        var row = page.Add(names[i], null, null, body);
                        row.Read = () => body;
                    }
                    break;
            }
            _menu.ShowLibrary(page);
        }

        private static GalleryTab[] GetTabOrder()
        {
#if PAL3A
            return new[]
            {
                GalleryTab.Videos,
                GalleryTab.Artbook,
                GalleryTab.Music,
                GalleryTab.Artwork,
                GalleryTab.Help,
            };
#elif PAL3
            return new[]
            {
                GalleryTab.Videos,
                GalleryTab.Music,
                GalleryTab.Artwork,
                GalleryTab.Help,
            };
#endif
        }

        private string GetTabLabel(GalleryTab tab)
        {
            return tab switch
            {
                GalleryTab.Videos => _menu.T("过场动画", "過場動畫"),
#if PAL3A
                GalleryTab.Artbook => _menu.T("仙剑图目", "仙劍圖目"),
#endif
                GalleryTab.Music => _menu.T("音乐鉴赏", "音樂鑑賞"),
                GalleryTab.Artwork => _menu.T("原画图鉴", "原畫圖鑑"),
                GalleryTab.Help => _menu.T("操作说明", "操作說明"),
                _ => _menu.T("鉴赏", "鑑賞"),
            };
        }

        private string GetGalleryHelpText(int section)
        {
            return section switch
            {
                0 =>
                    _menu.T("【鼠标与触屏】\n", "【滑鼠與觸屏】\n") +
                    _menu.T("· 左键点击 / 触屏点按：移动、对话或调查场景机关。\n", "· 左鍵點擊 / 觸屏點按：移動、對話或調查場景機關。\n") +
                    _menu.T("· 鼠标滚轮或在屏幕右侧横向拖动可旋转视角。\n", "· 滑鼠滾輪或在螢幕右側橫向拖曳可旋轉視角。\n") +
                    _menu.T("· 右键（特定位置）：快捷移动或返回上一级。\n\n", "· 右鍵（特定位置）：快捷移動或返回上一級。\n\n") +
                    _menu.T("【键盘】\n", "【鍵盤】\n") +
                    _menu.T("· 方向键：控制角色移动。\n", "· 方向鍵：控制角色移動。\n") +
                    _menu.T("· A / D：旋转镜头方向。\n", "· A / D：旋轉鏡頭方向。\n") +
                    _menu.T("· Space（空格）：交互调查、继续剧情对话。\n", "· Space（空格）：交互調查、繼續劇情對話。\n") +
                    _menu.T("· Tab：切换带队角色。\n", "· Tab：切換帶隊角色。\n") +
#if PAL3
                    _menu.T("· 战斗中按 R 重复上次操作。读条时可提前按 R 或手柄上方键，下一位手动角色会重复一次自己的上次行动。\n", "· 戰鬥中按 R 重複上次操作。讀條時可提前按 R 或手把上方鍵，下一位手動角色會重複一次自己的上次行動。\n") +
#elif PAL3A
                    _menu.T("· 战斗中按 R 重复当前角色上次操作。\n", "· 戰鬥中按 R 重複當前角色上次操作。\n") +
#endif
                    _menu.T("· 队列中可逐人设置自动战斗。按 F5 或点左上按钮关闭本队自动，全员自动时也可按 Esc、右键或手柄右侧键。\n", "· 隊列中可逐人設置自動戰鬥。按 F5 或點左上按鈕關閉本隊自動，全員自動時也可按 Esc、右鍵或手把右側鍵。\n") +
                    _menu.T("· 短按 M 开关全景地图，长按收放小地图。点罗盘收放小地图，点小地图查看全景。按 N 收放御剑大地图。\n", "· 短按 M 開關全景地圖，長按收放小地圖。點羅盤收放小地圖，點小地圖查看全景。按 N 收放御劍大地圖。\n") +
                    _menu.T("· 全景地图：双指或滚轮缩放，拖动平移。键盘用 − / + 缩放，方向键平移。\n", "· 全景地圖：雙指或滾輪縮放，拖動平移。鍵盤用 − / + 縮放，方向鍵平移。\n") +
                    _menu.T("· Esc / U：呼出主菜单。\n\n", "· Esc / U：呼出主選單。\n\n") +
                    _menu.T("【手柄】\n", "【手把】\n") +
                    _menu.T("· 左摇杆移动，拨动右摇杆或按住 LB / RB 旋转视角。短按 View / Select 开关全景地图，长按收放小地图。\n", "· 左搖桿移動，撥動右搖桿或按住 LB / RB 旋轉視角。短按 View / Select 開關全景地圖，長按收放小地圖。\n") +
                    _menu.T("· 全景地图：左右扳机缩放，左摇杆平移，确认键切换全景和附近。\n", "· 全景地圖：左右扳機縮放，左搖桿平移，確認鍵切換全景和附近。\n") +
                    _menu.T("· 下方键（Xbox A / NS B）交互、确认或推进对话。右侧键（Xbox B / NS A）返回。\n", "· 下方鍵（Xbox A / NS B）交互、確認或推進對話。右側鍵（Xbox B / NS A）返回。\n") +
                    _menu.T("· 迷宫中按 LT / RT 切换领队。战斗中按 LB / RB 切换指令。\n", "· 迷宮中按 LT / RT 切換領隊。戰鬥中按 LB / RB 切換指令。\n") +
                    _menu.T("· 战斗时用左摇杆或十字键选择指令，松开后按确认。左侧键回到「击」，上方键重复上次行动。\n", "· 戰鬥時用左搖桿或十字鍵選擇指令，鬆開後按確認。左側鍵回到「擊」，上方鍵重複上次行動。\n") +
                    _menu.T("· 战斗中按 Start 停止本队自动。探索时按 Start 打开主菜单，按下右摇杆（R3）打开大地图。", "· 戰鬥中按 Start 停止本隊自動。探索時按 Start 打開主選單，按下右搖桿（R3）打開大地圖。"),
                1 =>
                    _menu.T("【菜单导航】\n", "【選單導航】\n") +
                    _menu.T("· 鼠标点击或触屏点按：直接选择栏目与条目；列表支持滚轮与拖曳滚动。\n", "· 滑鼠點擊或觸屏點按：直接選擇欄目與條目；列表支持滾輪與拖曳滾動。\n") +
                    _menu.T("· 键盘方向键 / 手柄十字键与摇杆：在按钮、列表与滑块间移动焦点。\n", "· 鍵盤方向鍵 / 手把十字鍵與搖桿：在按鈕、列表與滑塊間移動焦點。\n") +
                    _menu.T("· Enter 或手柄下方键确认。选中道具或可穿戴装备后，按确认即可使用或穿戴。\n", "· Enter 或手把下方鍵確認。選中道具或可穿戴裝備後，按確認即可使用或穿戴。\n") +
                    _menu.T("· Esc、鼠标右键或手柄右侧键返回。\n", "· Esc、滑鼠右鍵或手把右側鍵返回。\n") +
                    _menu.T("· 手柄 LB / RB：快速切换顶部或底部大类页签。\n", "· 手把 LB / RB：快速切換頂部或底部大類頁簽。\n") +
                    _menu.T("· 全屏鉴赏时，按左右方向键或横向滑动切换原画。\n\n", "· 全屏鑑賞時，按左右方向鍵或橫向滑動切換原畫。\n\n") +
                    _menu.T("【过场动画与配乐鉴赏】\n", "【過場動畫與配樂鑑賞】\n") +
                    _menu.T("· 过场动画播放期间，按 Esc，或长按屏幕、空格键、手柄任一面键即可跳过。\n", "· 過場動畫播放期間，按 Esc，或長按螢幕、空格鍵、手把任一面鍵即可跳過。\n") +
                    _menu.T("· 试听配乐后返回标题界面时，将自动恢复标题主题曲。\n", "· 試聽配樂後返回標題界面時，將自動恢復標題主題曲。\n") +
                    _menu.T("· 过场回忆随剧情解锁，记录跨存档保留；播放还需要安装对应过场资源。", "· 過場回憶隨劇情解鎖，記錄跨存檔保留；播放還需要安裝對應過場資源。"),
                _ =>
                    _menu.T("【五灵相克】\n", "【五靈相克】\n") +
                    _menu.T("· 水克火 · 火克雷 · 雷克风 · 风克土 · 土克水。\n", "· 水克火 · 火克雷 · 雷克風 · 風克土 · 土克水。\n") +
                    _menu.T("· 合理搭配五灵仙术与站位，可在战斗中获得显著优势。\n\n", "· 合理搭配五靈仙術與站位，可在戰鬥中獲得顯著優勢。\n\n") +
                    _menu.T("【界面与显示适配】\n", "【界面與顯示適配】\n") +
                    _menu.T("· 菜单会随屏幕比例调整布局。\n", "· 選單會隨螢幕比例調整佈局。\n") +
                    _menu.T("· 可在系统设置中调节音乐/音效音量、视角速度、运行信息与画面效果。", "· 可在系統設置中調節音樂/音效音量、視角速度、運行資訊與畫面效果。"),
            };
        }

    }
}
