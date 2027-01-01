// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Constants;
    using Engine.Display;
    using Scene.Details;
    using Settings;
    using UI.Options;
    using UnityEngine;

    public sealed partial class MainMenu
    {
        private static readonly UpscalingQuality[] AllQualities = (UpscalingQuality[])Enum.GetValues(typeof(UpscalingQuality));
        private static readonly UpscalingQuality[] FixedQualities = AllQualities.Where(q => q != UpscalingQuality.Adaptive).ToArray();

        private SettingsScreen _options;
        private SettingsTab _returnTab;
        private int _returnRow;
        private (int Index, float Offset) _pluginSelection;

        private bool UseTraditionalChinese => _settingsInitialLanguage == Language.TraditionalChinese;

        internal string T(string zh, string tw) => UseTraditionalChinese ? tw : zh;

        private void ShowSettings() => OpenSettings(SettingsTab.Common);

        private void ResumeSettings() => OpenSettings(_returnTab, _returnRow);

        private void OpenSettings(SettingsTab tab, int row = 0)
        {
            _settingsReturn ??= SystemBack;
            BeginPage();
            _options = SettingsScreen.Create(_menuHost, _inputManager, _gameSettings.InputPrompts,
                CanUseMenu, Expansion, UseTraditionalChinese,
                tab, row, SettingsRows, ExitSettings, ScenePackStore.Current.HasCapabilities, _pluginSelection);
        }

        private void CloseSettings()
        {
            if (_options == null)
                return;
            _pluginSelection = _options.PluginSelection;
            _returnTab = _options.Tab;
            _returnRow = _options.FocusIndex;
            _options.Close();
            _options = null;
        }

        private void BrowseSettingsSaves()
        {
            _settingsSaveBrowser = true;
            OpenSaves(UI.Saves.SavePage.Manage);
        }

        private List<SettingItem> SettingsRows(SettingsTab tab)
        {
            var result = new List<SettingItem>(7);
            var s = _gameSettings;
            string reload = _isInInitView
                ? T("退出设置时重新加载并生效", "離開設定時重新載入並生效")
                : T("返回标题并重新加载后生效", "返回標題並重新載入後生效");

            void Toggle(string title, string icon, SettingPreview preview, string description, string note,
                bool value, Action<bool> write)
            {
                result.Add(new SettingItem(title, icon, preview, description, note)
                {
                    Value = value ? 1 : 0,
                    Write = n => write(n != 0)
                });
            }

            void Choice(string title, string icon, SettingPreview preview, string description, string note,
                string[] labels, int value, Action<int> write, int sampleRate = 0, bool fallback = false)
            {
                result.Add(new SettingItem(title, icon, preview, description, note)
                {
                    Choices = labels,
                    SampleRate = sampleRate,
                    Value = value,
                    IsFallback = fallback,
                    Write = write
                });
            }

            void Slider(string title, string icon, SettingPreview preview, string description, string note,
                float value, Action<float> write, int min = 0, int max = 100, int step = 1, bool release = false, bool multiplier = false)
            {
                result.Add(new SettingItem(title, icon, preview, description, note)
                {
                    Min = min,
                    Max = max,
                    Step = step,
                    // Only a truly silent channel should show 0%, even for legacy fractional volumes.
                    Value = value > 0 ? Mathf.Max(1, Mathf.RoundToInt(value * 100)) : 0,
                    Write = n => write(n / 100f),
                    ApplyOnRelease = release,
                    Multiplier = multiplier
                });
            }

            void Link(string title, string icon, SettingPreview preview, string description, string caption, Action open, string note = null)
            {
                result.Add(new SettingItem(title, icon, preview, description, note)
                {
                    LinkCaption = caption,
                    Open = open
                });
            }

            void FrameRate()
            {
                // Keep a saved cap selectable after moving to a different display.
                int requested = s.TargetFrameRate;
                var rates = _displaySettings.AvailableRates.ToList();
                if (!rates.Contains(requested))
                {
                    rates.Add(requested);
                    rates.Sort();
                }
                string note = DisplayStatus(null, requested, _displaySettings.AdaptedFrameRate, _displaySettings.Capabilities, UseTraditionalChinese);
                Choice(T("帧率上限", "幀率上限"), "clock", SettingPreview.FrameRate,
                    T("限制每秒绘制的画面数量。帧率越高，移动越流畅，也更耗电。", "限制每秒繪製的畫面數量。幀率越高，移動越流暢，也更耗電。"),
                    note, rates.Select(rate => rate < 0 ? T("自动", "自動") : rate + T(" 帧", " 幀")).ToArray(),
                    rates.IndexOf(requested), i => s.TargetFrameRate = rates[i], requested);
            }

            void CameraSpeed() => Slider(T("视角转速", "視角轉速"), "camera", SettingPreview.Camera,
                T("数值越大，镜头转动越快。", "數值越大，鏡頭轉動越快。"),
                T("默认转速为 1.00 倍", "預設轉速為 1.00 倍"), s.CameraRotationSpeed, n => s.CameraRotationSpeed = n, 50, 300, 5, multiplier: true);

            void Vibration() => Toggle(T("手柄震动", "手把震動"), "pad", SettingPreview.Vibration,
                T("命中、暴击和剧情震屏时，通过手柄传递震动反馈。", "命中、暴擊和劇情震屏時，透過手把傳遞震動回饋。"),
                T("需要支持震动的手柄", "需要支援震動的手把"), s.GamepadVibration, on => s.GamepadVibration = on);

            switch (tab)
            {
                case SettingsTab.Common:
                    string mute = T("将滑块拖到最左侧即可静音", "將滑桿拖到最左側即可靜音");
                    Slider(T("音乐音量", "音樂音量"), "music", SettingPreview.Music,
                        T("调整场景和战斗中的背景音乐，不影响环境声和战斗音效。", "調整場景和戰鬥中的背景音樂，不影響環境聲和戰鬥音效。"),
                        mute, s.MusicVolume, n => s.MusicVolume = n);
                    Slider("音效音量", "sfx", SettingPreview.Sound, T("调整菜单、环境、战斗音效和影片音量，不影响背景音乐。", "調整選單、環境、戰鬥音效和影片音量，不影響背景音樂。"),
                        mute, s.SfxVolume, n => s.SfxVolume = n);
                    CameraSpeed();
                    FrameRate();
                    Vibration();
                    break;
                case SettingsTab.Display:
                    var upscaling = _settingsUpscalingController;
                    var methods = UpscalingPolicy.Methods.Where(m => string.IsNullOrEmpty(upscaling.UnavailableReason(m))).ToArray();
                    var method = UpscalingPolicy.Resolve(s.Upscaling, methods);
                    bool fallback = method != s.Upscaling;
                    string status = _isInInitView
                        ? T("进入游戏后可在此查看实际渲染分辨率", "進入遊戲後可在此查看實際彩現解析度")
                        : upscaling.Status();
                    Choice(T("超分辨率", "超解析度"), "mountain", SettingPreview.Upscaling,
                        fallback ? T("已切换至当前设备可用的方案。", "已切換至目前裝置可用的方案。") :
                        T("以较低分辨率绘制场景，再重建清晰画面。界面与文字保持原有分辨率。", "以較低解析度繪製場景，再重建清晰畫面。介面與文字保持原有解析度。"),
                        status, methods.Select(m => UpscalingPolicy.Label(m, UseTraditionalChinese)).ToArray(), Array.IndexOf(methods, method),
                        upscaling.IsReady ? i => s.Upscaling = methods[i] : null, fallback: fallback);
                    if (s.Upscaling != UpscalingMethod.Native)
                    {
                        bool adaptive = _displaySettings.Capabilities.Platform == DisplayPlatformKind.Android && UpscalingPolicy.SupportsAdaptive(method);
                        var qualities = adaptive ? AllQualities : FixedQualities;
                        var quality = !adaptive && s.UpscalingQuality == UpscalingQuality.Adaptive ? UpscalingQuality.Quality : s.UpscalingQuality;
                        Choice("清晰度", "focus", SettingPreview.Quality,
                            quality != s.UpscalingQuality ? T("当前方案不支持动态调节，已采用「质量」。", "目前方案不支援動態調節，已採用「品質」。") :
                            T("想看清细节选「质量」，想更流畅选「均衡」或「性能」。自定义可调整渲染比例。", "想看清細節選「品質」，想更流暢選「均衡」或「效能」。自訂可調整彩現比例。"),
                            status, qualities.Select(QualityLabel).ToArray(), Array.IndexOf(qualities, quality), i => s.UpscalingQuality = qualities[i],
                            fallback: quality != s.UpscalingQuality);
                        if (quality == UpscalingQuality.Custom)
                            Slider(T("渲染比例", "彩現比例"), "display", SettingPreview.Scale, T("松开滑块后应用，文字保持清晰。", "放開滑桿後套用，文字保持清晰。"),
                                status, UpscalingPolicy.CustomScale(s.ResolutionScale), n => s.ResolutionScale = n, min: 10, release: true);
                    }
                    if (_displaySettings.Capabilities.CanConfigureVSync)
                    {
                        Toggle("垂直同步", "display", SettingPreview.Sync, T("让画面更新与屏幕刷新同步，减少移动时的撕裂。优先遵守帧率上限。", "讓畫面更新與螢幕刷新同步，減少移動時的撕裂。優先遵守幀率上限。"),
                            CurrentVSyncValue(UseTraditionalChinese), s.VSyncCount > 0, on => s.VSyncCount = on ? 1 : 0);
                    }
                    FrameRate();
                    RuntimeInfo();
                    break;
                case SettingsTab.Effects:
                    Choice(T("画面风格", "畫面風格"), "mountain", SettingPreview.Style,
                        T("增强版为场景加入光影、倒影和天气细节。", "增強版為場景加入光影、倒影和天氣細節。"),
                        reload, new[] { "原版", T("增强版", "增強版") }, s.ToonRendering ? 1 : 0, i => s.ToonRendering = i == 1);
                    if (!s.ToonRendering)
                        break;
                    Toggle("新版特效", "spark", SettingPreview.Spell, T("增强法术和场景的粒子、烟雾与光照。", "增強法術和場景的粒子、煙霧與光照。"),
                        T("下次播放特效时生效", "下次播放特效時生效"), s.SpellEffects != EffectQuality.Original,
                        on => s.SpellEffects = on ? EffectQuality.Ultra : EffectQuality.Original);
                    Toggle(T("环境光遮蔽", "環境光遮蔽"), "shadow", SettingPreview.Ambient, T("加深墙角和物体接触处的阴影，让景物更有层次。", "加深牆角和物體接觸處的陰影，讓景物更有層次。"),
                        null, s.ToonContactShadows, on => s.ToonContactShadows = on);
                    Choice(T("高级水面", "高級水面"), "wave", SettingPreview.Water,
                        T("开启后可见水波和浅水折射。实时反射还会映出人物和岸边景物。", "開啟後可見水波和淺水折射。即時反射還會映出人物和岸邊景物。"),
                        T("实时反射影响流畅度时，可改选「开启」", "即時反射影響流暢度時，可改選「開啟」"),
                        new[] { T("关闭", "關閉"), T("开启", "開啟"), T("开启+实时反射", "開啟+即時反射") },
                        (int)s.ToonWaterQuality, i => s.ToonWaterQuality = (WaterQuality)i);
                    Toggle(T("雪地足迹", "雪地足跡"), "snow", SettingPreview.Snow,
                        T("走过雪地时，角色会在积雪上留下脚印。", "走過雪地時，角色會在積雪上留下腳印。"),
                        null, s.ToonSnow, on => s.ToonSnow = on);
                    Toggle("火光投影", "fire", SettingPreview.Fire, T("让物体的影子随火光摇动。", "讓物體的影子隨火光搖動。"),
                        T("火源密集时可能影响流畅度", "火源密集時可能影響流暢度"), s.ToonFireShadows, on => s.ToonFireShadows = on);
                    Choice("景深", "focus", SettingPreview.Depth, T("柔化近景和远景，突出镜头对焦的主体。", "柔化近景和遠景，突出鏡頭對焦的主體。"),
                        null, new[] { T("关闭", "關閉"), T("轻量", "輕量"), T("增强", "增強") },
                        (int)s.DepthOfField, i => s.DepthOfField = (DepthOfFieldQuality)i);
                    if (!s.EnhancedGraphicsActive)
                    {
                        foreach (var item in result)
                            item.Note = reload;
                    }
                    break;
                case SettingsTab.Controls:
                    CameraSpeed();
                    Choice(T("按键提示", "按鍵提示"), "pad", SettingPreview.Prompts, T("自动跟随最近使用的设备显示提示。手动选择不会限制输入设备。", "自動跟隨最近使用的裝置顯示提示。手動選擇不會限制輸入裝置。"),
                        null, new[] { T("自动", "自動"), T("键盘鼠标", "鍵盤滑鼠"), T("手柄", "手把"), T("触屏", "觸控") },
                        (int)s.InputPrompts, i =>
                        {
                            s.InputPrompts = (InputPromptStyle)i;
                            _options.UpdatePreference(s.InputPrompts);
                        });
                    Link(T("按键说明", "按鍵說明"), "game", SettingPreview.Bindings,
                        T("查看探索、菜单与战斗中的按键。图示跟随当前设备，也可以切换预览。", "查看探索、選單與戰鬥中的按鍵。圖示跟隨目前裝置，也可以切換預覽。"),
                        T("查看按键", "查看按鍵"), () => _options.OpenButtonMap());
                    Vibration();
                    break;
                case SettingsTab.Plugins:
                    return ScenePackRows();
                case SettingsTab.Advanced:
                    Choice(T("资源文字", "資源文字"), "box", SettingPreview.Language, T("请选择与原版游戏资源一致的文字版本。", "請選擇與原版遊戲資源一致的文字版本。"),
                        reload, new[] { "简体中文", "繁體中文" }, (int)s.Language, i => s.Language = (Language)i);
                    if (!_isInInitView)
                        Link(T("角色脱困", "角色脫困"), "game", SettingPreview.Recovery, T("检查当前位置，尝试移至附近可通行的地方。", "檢查目前位置，嘗試移至附近可通行的地方。"),
                            T("检查位置", "檢查位置"), RecoverStuckPlayer);
                    bool reloadBeforeLoad = _isInInitView && NeedsSettingsReload;
                    string management = Expansion && _isInInitView ? T("导入原版存档或通关档，管理手动存档。", "匯入原版存檔或通關檔，管理手動存檔。")
                        : T("导入原版存档，或删除手动存档。", "匯入原版存檔，或刪除手動存檔。");
                    Link(T("存档管理", "存檔管理"), "game", SettingPreview.Saves, management,
                        reloadBeforeLoad ? T("待重载", "待重載") : T("管理存档", "管理存檔"),
                        reloadBeforeLoad ? null : BrowseSettingsSaves,
                        reloadBeforeLoad ? T("请先退出设置，重新加载资源。", "請先離開設定，重新載入資源。") : null);
                    Link(T("游戏资源", "遊戲資源"), "mountain", SettingPreview.Data, T("校验或更换原版数据目录，保留现有存档。", "校驗或更換原版資料目錄，保留現有存檔。"),
                        T("管理目录", "管理目錄"), ShowGameDataSettings, reload);
                    break;
            }
            return result;

            void RuntimeInfo() => Choice(T("运行信息", "執行資訊"), "info", SettingPreview.Information, T("简洁模式显示帧率和分辨率，详细模式还会显示内存等信息。", "簡潔模式顯示幀率和解析度，詳細模式還會顯示記憶體等資訊。"),
                null, new[] { T("关闭", "關閉"), T("简洁", "簡潔"), T("详细", "詳細") },
                !s.IsDebugInfoEnabled ? 0 : s.IsDebugInfoDetailed ? 2 : 1, i =>
                {
                    s.IsDebugInfoEnabled = i > 0;
                    s.IsDebugInfoDetailed = i == 2;
                });

            string QualityLabel(UpscalingQuality quality) => quality switch
            {
                UpscalingQuality.Quality => T("质量", "品質"),
                UpscalingQuality.Adaptive => T("动态", "動態"),
                UpscalingQuality.Balanced => "均衡",
                UpscalingQuality.Performance => T("性能", "效能"),
                _ => T("自定义", "自訂")
            };
        }
    }
}
