// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Constants;
    using Engine.Display;
    using Engine.Services;
    using Actor.Controllers;
    using GamePlay;
    using GameSystems.Battle;
    using Input;
    using Settings;
    using TMPro;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.UI;

    public sealed partial class MainMenu
    {
        private enum SettingsCategory
        {
            Graphics, Audio, Controls, Game, Data, Plugins
        }

        private static readonly string[] SettingsCategories = { "画面", "声音", "操作", "游戏", "数据与存档", "插件管理" };

        private static readonly Color SettingsTextColor = NativeMenuView.DefaultTextColor;
        private static readonly Color SettingsValueText = NativeMenuView.DefaultTextColor;
        private static readonly Color SettingsMuted = Color.Lerp(NativeMenuView.DefaultTextColor, NativeMenuSkin.PanelColor, .25f);
        private static readonly Color SettingsLine = new Color(1f, 234 / 255f, 177 / 255f, .28f);
        private static readonly Color SettingsSeparator = new Color(1f, 234 / 255f, 177 / 255f, .18f);

        private SettingsCategory _settingsCategory;
        private bool _settingsEffects;
        private string _settingsFocus;
        private TextMeshProUGUI _settingsRuntimeLabel;
        private Button _settingsUpscalingButton;
        private float _settingsRow;
        private readonly Language _settingsInitialLanguage;
        private bool _settingsSaveBrowser;
        private Action _settingsReadReturn;

        private UpscalingController SettingsUpscaling => ServiceLocator.Instance.Get<RenderingSettingsManager>().Upscaling;

        private void ShowNativeSettingsPage()
        {
            BeginSettingsFrame();
            DrawSettingsCategories();
            string pending = _gameSettings.EnhancedGraphicsActive != _gameSettings.ToonRendering || _settingsInitialLanguage != _gameSettings.Language ||
                _gameSettings.HasPendingGameDataFolderChange() ? "部分选项将在重新启动后生效" : "即时生效 · 关闭时保存";
            SettingsText("Settings save status", pending, new Rect(190, 69, 470, 20), 11, SettingsMuted);
            SettingsText("Settings section", SettingsCategories[(int)_settingsCategory], new Rect(236, 138, 236, 26), 19);
            _settingsRow = 180;
            switch (_settingsCategory)
            {
                case SettingsCategory.Graphics:
                    DrawSettingsGraphics();
                    break;
                case SettingsCategory.Audio:
                    DrawSettingsAudio();
                    break;
                case SettingsCategory.Controls:
                    DrawSettingsControls();
                    break;
                case SettingsCategory.Game:
                    DrawSettingsGame();
                    break;
                case SettingsCategory.Data:
                    DrawSettingsData();
                    break;
                case SettingsCategory.Plugins:
                    DrawScenePacks();
                    break;
            }
            Button focus = _nativeView.Selectables.OfType<Button>().FirstOrDefault(button => _settingsFocus != null && (button.name == _settingsFocus || button.name.StartsWith(_settingsFocus + "：", StringComparison.Ordinal)));
            NativeComplete(focus ?? _nativeView.Selectables.OfType<Button>().First(button => button.name == SettingsCategories[(int)_settingsCategory]));
            _settingsFocus = null;
        }

        private void DrawSettingsCategories()
        {
            string[] descriptions = { "显示 · 清晰度 · 光影", "音乐 · 音效", "视角 · 按键提示", "自动战斗 · 文字版本", "游戏资源 · 存档读取", "导入 · 启停 · 卸载" };
            int count = Scene.Details.ScenePackStore.Current.HasCapabilities ? SettingsCategories.Length : (int)SettingsCategory.Plugins;
            if ((int)_settingsCategory >= count)
            {
                _settingsCategory = SettingsCategory.Graphics;
                _settingsFocus = null;
            }
            for (int i = 0; i < count; i++)
            {
                var category = (SettingsCategory)i;
                Button button = SettingsButton(SettingsCategories[i], new Rect(52, 148 + i * 66, 144, 56), () =>
                {
                    _settingsCategory = category;
                    _settingsFocus = SettingsCategories[(int)category];
                    ShowNativeSettingsPage();
                }, selected: category == _settingsCategory);
                var categoryText = button.GetComponentInChildren<TextMeshProUGUI>();
                categoryText.rectTransform.anchoredPosition = new Vector2(12, -8);
                categoryText.rectTransform.sizeDelta = new Vector2(120, 23);
                categoryText.fontSize = 16;
                categoryText.fontSizeMax = 16;
                categoryText.margin = Vector4.zero;
                categoryText.alignment = TextAlignmentOptions.Midline;
                var categoryHint = SettingsText("Category hint " + i, descriptions[i], new Rect(64, 184 + i * 66, 120, 16), 11,
                    NativeMenuView.DarkTextColor);
                categoryHint.alignment = TextAlignmentOptions.Midline;
            }
        }

        private Button BeginSettingsFrame(Action back = null, bool sidebar = true, string title = "游戏设置", Action closeAction = null)
        {
            NativeBegin(NativeMenuPage.Settings, title, back ?? ExitNativeSettings, navigation: false);
            _settingsRuntimeLabel = null;
            _settingsUpscalingButton = null;
            NativePanel(new Rect(20, 36, 760, 538));
#if PAL3
            var backdrop = _nativeView.Content.GetComponentsInChildren<RectTransform>().Single(rect => rect.name == "Panel backdrop");
            var wash = new GameObject("Settings blue wash", typeof(RectTransform), typeof(Image));
            wash.layer = backdrop.gameObject.layer;
            var washRect = (RectTransform)wash.transform;
            washRect.SetParent(backdrop, false);
            washRect.anchorMin = Vector2.zero;
            washRect.anchorMax = Vector2.one;
            // Cover the native slices' black inner padding, leaving the thin outer stroke visible.
            washRect.offsetMin = Vector2.one * 2f;
            washRect.offsetMax = Vector2.one * -2f;
            var washImage = wash.GetComponent<Image>();
            washImage.color = new Color32(112, 168, 216, 60);
            washImage.raycastTarget = false;
#endif
            SettingsFill("Settings top line", new Rect(52, 116, 696, 1), SettingsLine);
            if (sidebar)
                SettingsFill("Settings divider", new Rect(214, 138, 1, 390), SettingsLine);
            var heading = SettingsText("Settings title", title, new Rect(52, 60, closeAction == null ? 620 : 242, 32), 23);
            if (closeAction != null)
            {
                heading.textWrappingMode = TextWrappingModes.NoWrap;
                heading.overflowMode = TextOverflowModes.Ellipsis;
                heading.richText = false;
            }
            Button close = SettingsButton(back == null ? "关闭设置" : "关闭选项", new Rect(704, 52, 44, 44), closeAction ?? back ?? ExitNativeSettings);
            var glyph = close.GetComponentInChildren<TextMeshProUGUI>();
            glyph.text = "×";
            glyph.fontSize = 26;
            glyph.fontSizeMax = 26;
            glyph.margin = Vector4.zero;
            return close;
        }

        private void ExitNativeSettings()
        {
            try
            {
                _gameSettings.SaveSettings();
            }
            catch (Exception exception)
            {
                NativeMessage("设置保存失败", "设置尚未保存，请重试。\n" + exception.GetBaseException().Message, ShowNativeSettings);
                return;
            }
            _settingsRuntimeLabel = null;
            Action destination = _nativeSettingsReturn ?? (_isInInitView ? ShowNativeTitle : NativeSystemBack);
            destination();
        }

        private void SettingsFill(string name, Rect bounds, Color color)
        {
            Image image = _nativeView.Rect(name, bounds).gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
        }

        private TextMeshProUGUI SettingsText(string name, string text, Rect bounds, int size = 16, Color? color = null) =>
            _nativeView.Text(name, text, bounds, size, color ?? SettingsTextColor);

        private Button SettingsButton(string label, Rect bounds, Action action, bool selected = false, bool enabled = true)
        {
            Button button = NativeButton(label, bounds, NativeClick(action), enabled: enabled);
            NativeMenuSkin.ApplyButton(button, _nativeView.Art);
            ColorBlock colors = button.colors;
            if (selected)
                colors.normalColor = colors.selectedColor;
            button.colors = colors;
            button.targetGraphic.CrossFadeColor(enabled ? colors.normalColor : colors.disabledColor, 0, true, true);
            TextMeshProUGUI text = button.GetComponentInChildren<TextMeshProUGUI>();
            text.fontSize = 16;
            text.fontSizeMax = 16;
            text.margin = new Vector4(8, 3, 8, 3);
            return button;
        }

        private float SettingsRow(string title, string hint)
        {
            float y = _settingsRow;
            float rowHeight = _settingsCategory == SettingsCategory.Graphics && _settingsEffects ? 48 : 52;
            _settingsRow += rowHeight;
            SettingsText(title + " label", title, new Rect(236, y + 6, 300, 22), 16);
            SettingsText(title + " hint", hint, new Rect(236, y + 30, 300, 16), 11, SettingsMuted);
            SettingsFill(title + " separator", new Rect(236, y + rowHeight - 1, 512, 1), SettingsSeparator);
            return y;
        }

        private Button SettingsValue(string title, string hint, string value, Action action, bool enabled = true)
        {
            float y = SettingsRow(title, hint);
            Button button = SettingsButton(title + "：" + value, new Rect(574, y + 8, 174, 34), action, enabled: enabled);
            button.GetComponentInChildren<TextMeshProUGUI>().text = value;
            return button;
        }

        private void SettingsToggle(string title, string hint, Func<bool> get, Action<bool> set, bool enabled = true, bool rebuild = false)
        {
            float y = SettingsRow(title, hint);
            SettingsToggleButton(title, new Rect(574, y + 8, 174, 34), get, set, enabled, rebuild);
        }

        private Button SettingsToggleButton(string title, Rect bounds, Func<bool> get, Action<bool> set, bool enabled = true, bool rebuild = false)
        {
            return SettingsCycleButton(title, bounds, () => get() ? "开启" : "关闭", () => set(!get()), enabled, rebuild);
        }

        private Button SettingsCycleButton(string title, Rect bounds, Func<string> value, Action cycle, bool enabled = true, bool rebuild = false)
        {
            Button button = null;
            button = SettingsButton(title + "：" + value(), bounds, () =>
            {
                cycle();
                if (rebuild)
                {
                    _settingsFocus = title + "：" + value();
                    ShowNativeSettingsPage();
                }
                else
                {
                    string label = value();
                    button.name = title + "：" + label;
                    button.GetComponentInChildren<TextMeshProUGUI>().text = label;
                    button.GetComponent<NativeMenuControl>().Label = button.name;
                }
            }, enabled: enabled);
            button.GetComponentInChildren<TextMeshProUGUI>().text = value();
            return button;
        }

        private void SettingsSlider(string title, string hint, float value, float minimum, float maximum,
            Action<float> changed, Func<float, string> format, string valueName = null, bool applyOnRelease = false)
        {
            float y = SettingsRow(title, hint);
            var label = SettingsText(valueName ?? title + " value", format(value), new Rect(574, y + 5, 174, 16), 12, SettingsValueText);
            label.alignment = TextAlignmentOptions.TopRight;
            _nativeView.Slider(title, new Rect(574, y + 23, 174, 24), value, next =>
            {
                changed(next);
                label.text = format(next);
            }, minimum: minimum, maximum: maximum, preview: applyOnRelease ? next => label.text = format(next) : null);
        }

        private static string FormatResolutionScale(float value)
        {
            float requested = Mathf.Round(value * 100) / 100f;
            float effective = UpscalingPolicy.CustomScale(requested);
            return requested == effective ? requested.ToString("P0") : $"{requested:P0}（实际 {effective:P0}）";
        }

        private void DrawSettingsGraphics()
        {
            SettingsButton("显示与清晰度", new Rect(236, 174, 250, 32), () =>
            {
                _settingsEffects = false;
                _settingsFocus = "显示与清晰度";
                ShowNativeSettingsPage();
            }, selected: !_settingsEffects);
            SettingsButton("视觉效果", new Rect(498, 174, 250, 32), () =>
            {
                _settingsEffects = true;
                _settingsFocus = "视觉效果";
                ShowNativeSettingsPage();
            }, selected: _settingsEffects);
            _settingsRow = 214;
            if (_settingsEffects)
            {
                float y = SettingsRow("画面效果", "切换原版与增强版后，重启游戏生效");
                SettingsCycleButton("画面效果", new Rect(574, y + 8, 174, 34),
                    () => _gameSettings.ToonRendering ? "增强版" : "原版",
                    () => _gameSettings.ToonRendering = !_gameSettings.ToonRendering, rebuild: true);
                if (_gameSettings.ToonRendering)
                {
                    string EffectLabel(EffectQuality mode) => mode switch
                    {
                        EffectQuality.Original => "原版",
                        EffectQuality.Low => "重制 · 低",
                        EffectQuality.Medium => "重制 · 中",
                        EffectQuality.High => "重制 · 高",
                        EffectQuality.ReducedFlash => "重制 · 减弱闪光",
                        _ => "重制 · 极致"
                    };
                    SettingsValue("特效", "调整新播放特效的粒子、烟雾和光照", EffectLabel(_gameSettings.SpellEffects), () =>
                        ShowSettingsChoices("特效", Enum.GetValues(typeof(EffectQuality)).Cast<EffectQuality>().Select(mode =>
                            (EffectLabel(mode), (Action)(() => _gameSettings.SpellEffects = mode), string.Empty)).ToArray()));
                    SettingsToggle("环境光遮蔽", "加深墙角和物体接触处的阴影", () => _gameSettings.ToonContactShadows, v => _gameSettings.ToonContactShadows = v);
                    SettingsToggle("高级水面", "为地图和战场启用波纹、倒影、折射与瀑布水流", () => _gameSettings.ToonWaterReflection, v => _gameSettings.ToonWaterReflection = v);
                    SettingsToggle("雪地足迹", "在雪景地面铺上薄雪，行走和奔跑时留下脚印", () => _gameSettings.ToonSnow, v => _gameSettings.ToonSnow = v);
                    SettingsToggle("火光投影", "动态阴影的运行开销较高", () => _gameSettings.ToonFireShadows, v => _gameSettings.ToonFireShadows = v);
                    bool depthAvailable = _gameSettings.DepthOfFieldAvailable;
                    SettingsValue("景深", depthAvailable ? "柔化近景和远景，突出镜头对焦的主体" : "重启进入增强版后生效，届时可调整",
                        DepthOfFieldLabel(_gameSettings.DepthOfField), () =>
                            ShowSettingsChoices("景深", Enum.GetValues(typeof(DepthOfFieldQuality)).Cast<DepthOfFieldQuality>().Select(mode =>
                                (DepthOfFieldLabel(mode), (Action)(() => _gameSettings.DepthOfField = mode), string.Empty)).ToArray()),
                        enabled: depthAvailable);
                }

                return;
            }
            var upscaling = SettingsUpscaling;
            bool unavailable = !string.IsNullOrEmpty(upscaling.UnavailableReason(_gameSettings.Upscaling));
            UpscalingMethod displayedMethod = unavailable ? upscaling.EffectiveMethod : _gameSettings.Upscaling;
            _settingsUpscalingButton = SettingsValue("超分辨率", unavailable ? "已切换至当前设备可用的方案" : "仅列出当前设备支持的方案",
                upscaling.IsReady ? UpscalingPolicy.Label(displayedMethod) : "正在检测设备", () => ShowSettingsUpscalers(upscaling));
            if (_gameSettings.Upscaling != UpscalingMethod.Native)
            {
                bool adaptive = _displaySettings.Capabilities.Platform == DisplayPlatformKind.Android &&
                    UpscalingPolicy.SupportsAdaptive(displayedMethod);
                var quality = !adaptive && _gameSettings.UpscalingQuality == UpscalingQuality.Adaptive
                    ? UpscalingQuality.Quality : _gameSettings.UpscalingQuality;
                SettingsValue("清晰度", adaptive ? "动态档按帧率调整场景比例" : "质量档控制场景比例", QualityLabel(quality), () =>
                    ShowSettingsChoices("清晰度", Enum.GetValues(typeof(UpscalingQuality)).Cast<UpscalingQuality>()
                        .Where(value => adaptive || value != UpscalingQuality.Adaptive).Select(value =>
                        (QualityLabel(value), (Action)(() => _gameSettings.UpscalingQuality = value), string.Empty)).ToArray()));
                if (_gameSettings.UpscalingQuality == UpscalingQuality.Custom)
                    SettingsSlider("渲染比例", "拖动松开后应用，文字保持清晰", _gameSettings.ResolutionScale, Math.Min(.5f, _gameSettings.ResolutionScale), 1,
                        value => _gameSettings.ResolutionScale = Mathf.Round(value * 100) / 100f, FormatResolutionScale, applyOnRelease: true);
            }
            _nativeVSyncButton = SettingsValue("垂直同步", "减少画面撕裂", NativeVSyncValue(), () =>
                {
                    _gameSettings.VSyncCount = _gameSettings.VSyncCount > 0 ? 0 : 1;
                    _settingsFocus = "垂直同步";
                    ShowNativeSettingsPage();
                }, _displaySettings.Capabilities.CanConfigureVSync);
            string frameRateHint = _displaySettings.Capabilities.Platform == DisplayPlatformKind.IOS
                ? "设置帧率上限，实际帧率由系统调节" : "跟随屏幕或限制最高帧率";
            _nativeFrameRateButton = SettingsValue("帧率上限", frameRateHint, _gameSettings.TargetFrameRate < 0 ? "自动" : _gameSettings.TargetFrameRate + " 帧", () =>
                ShowSettingsChoices("帧率上限", _displaySettings.AvailableRates.Select(rate =>
                    (rate < 0 ? "自动（跟随屏幕）" : rate + " 帧", (Action)(() => _gameSettings.TargetFrameRate = rate), string.Empty)).ToArray()));
            _settingsRuntimeLabel = SettingsText("Upscaling runtime", upscaling.Status(), new Rect(236, 538, 512, 16), 11, SettingsValueText);
        }

        private static string DepthOfFieldLabel(DepthOfFieldQuality mode) => mode switch
        {
            DepthOfFieldQuality.Light => "轻量",
            DepthOfFieldQuality.Enhanced => "增强",
            _ => "关闭",
        };

        private static string QualityLabel(UpscalingQuality quality) => quality switch
        {
            UpscalingQuality.Quality => "质量",
            UpscalingQuality.Adaptive => "动态",
            UpscalingQuality.Balanced => "均衡",
            UpscalingQuality.Performance => "性能",
            _ => "自定义",
        };

        private void ShowSettingsUpscalers(UpscalingController upscaling)
        {
            ShowSettingsChoices("超分辨率", UpscalingPolicy.Methods
                .Where(method => string.IsNullOrEmpty(upscaling.UnavailableReason(method)))
                .Select(method => (UpscalingPolicy.Label(method), (Action)(() => _gameSettings.Upscaling = method), string.Empty)).ToArray());
            if (_displaySettings.Capabilities.Platform == DisplayPlatformKind.Android)
                SettingsText("Scaling hint", "持续战斗建议使用普通缩放。动态清晰度可随帧率调整。", new Rect(112, 488, 576, 18), 12, SettingsMuted);
        }

        private void RefreshSettingsUpscalingValue()
        {
            if (_settingsUpscalingButton == null)
                return;
            var upscaling = SettingsUpscaling;
            UpscalingMethod method = string.IsNullOrEmpty(upscaling.UnavailableReason(_gameSettings.Upscaling))
                ? _gameSettings.Upscaling : upscaling.EffectiveMethod;
            string label = upscaling.IsReady ? UpscalingPolicy.Label(method) : "正在检测设备";
            _settingsUpscalingButton.name = "超分辨率：" + label;
            _settingsUpscalingButton.GetComponent<NativeMenuControl>().Label = _settingsUpscalingButton.name;
            _settingsUpscalingButton.GetComponentInChildren<TextMeshProUGUI>().text = label;
        }

        private void ShowSettingsChoices(string title, (string Label, Action Apply, string Reason)[] choices, int page = 0)
        {
            _settingsFocus = title;
            BeginSettingsFrame(ShowNativeSettings, sidebar: false, title: "游戏设置 - " + title);
            const int pageSize = 8;
            Button firstChoice = null;
            for (int i = page * pageSize; i < Math.Min(choices.Length, (page + 1) * pageSize); i++)
            {
                var choice = choices[i];
                float y = 164 + (i % pageSize) * 40;
                Button button = SettingsButton(choice.Label, new Rect(112, y, 576, 34), () =>
                {
                    choice.Apply();
                    // Only the settings that affect the renderer invalidate it via SettingChangedNotification.
                    SettingsUpscaling.Update();
                    _settingsFocus = title;
                    ShowNativeSettingsPage();
                }, enabled: string.IsNullOrEmpty(choice.Reason));
                if (button.interactable)
                    firstChoice ??= button;
                if (!string.IsNullOrEmpty(choice.Reason))
                    SettingsText("Unavailable " + i, choice.Reason, new Rect(124, y + 39, 552, 16), 11, SettingsMuted);
            }
            _pageBack = ShowNativeSettings;
            if (choices.Length > pageSize)
            {
                SettingsButton("上一页", new Rect(112, 506, 130, 34), () => ShowSettingsChoices(title, choices, page - 1), enabled: page > 0);
                SettingsText("Choices page", $"{page + 1} / {(choices.Length + pageSize - 1) / pageSize}", new Rect(365, 514, 100, 20), 13);
                SettingsButton("下一页", new Rect(558, 506, 130, 34), () => ShowSettingsChoices(title, choices, page + 1), enabled: (page + 1) * pageSize < choices.Length);
            }
            NativeComplete(firstChoice);
        }

        private void DrawSettingsAudio()
        {
            SettingsSlider("音乐音量", "场景与战斗背景音乐", _gameSettings.MusicVolume, 0, 1,
                value => _gameSettings.MusicVolume = value, value => value <= 0 ? "静音" : value.ToString("P0"));
            SettingsSlider("音效音量", "环境与战斗音效", _gameSettings.SfxVolume, 0, 1,
                value => _gameSettings.SfxVolume = value, value => value <= 0 ? "静音" : value.ToString("P0"));
            SettingsText("Audio scope", "音量为 0 即静音。", new Rect(236, 334, 512, 40), 12, SettingsMuted);
        }

        private void DrawSettingsControls()
        {
            SettingsSlider("视角转动速度", "调整键盘与控制器的视角转速", _gameSettings.CameraRotationSpeed, .5f, 2,
                value => _gameSettings.CameraRotationSpeed = value, value => $"{value:0.00}×", "Camera speed value");
            SettingsValue("按键提示", "只改变提示，不限制输入设备", PromptLabel(_gameSettings.InputPrompts), () =>
                ShowSettingsChoices("按键提示", Enum.GetValues(typeof(InputPromptStyle)).Cast<InputPromptStyle>().Select(style =>
                    (PromptLabel(style), (Action)(() => _gameSettings.InputPrompts = style), string.Empty)).ToArray()));
            SettingsToggle("手柄震动", "战斗命中、暴击与剧情震屏时震动", () => _gameSettings.GamepadVibration,
                value => _gameSettings.GamepadVibration = value);
            InputPromptStyle active = _gameSettings.InputPrompts;
            if (active == InputPromptStyle.Automatic)
                active = ServiceLocator.Instance.Get<InputManager>().GetLastActiveInputDevice() is Gamepad
                    ? InputPromptStyle.Gamepad : UnityEngine.Application.isMobilePlatform ? InputPromptStyle.Touch : InputPromptStyle.Keyboard;
            string help = active switch
            {
                InputPromptStyle.Gamepad => "方向键选择分类与选项\n确认键进入选项或调整滑块\n返回键回到上一级",
                InputPromptStyle.Touch => "轻触分类切换设置\n轻触选项，拖动滑块调整\n轻触右上角 × 关闭",
                _ => "点击分类，或用方向键选择\n点击选项或拖动滑块\nEsc 返回上一级",
            };
            var helpLabel = SettingsText("Controls help", help, new Rect(236, 352, 512, 120), 14, SettingsMuted);
            helpLabel.lineSpacing = 10;
        }

        private static string PromptLabel(InputPromptStyle style) => style switch
        {
            InputPromptStyle.Keyboard => "键盘鼠标",
            InputPromptStyle.Gamepad => "控制器",
            InputPromptStyle.Touch => "触屏",
            _ => "自动",
        };

        private void DrawAutomaticBattleSetting(BattleManager battles)
        {
            bool enabled = _gameSettings.IsTurnBasedCombatEnabled;
            const string disabledHint = "请在标题画面「逆天改命」的全局设置中开启战斗";
            if (_isInInitView || !battles.Progress.HasPersonalAutomation)
            {
                SettingsToggle("自动战斗", enabled ? "全队自动行动，也可在队列中单独设置角色" : disabledHint,
                    () => _gameSettings.IsAutomaticCombatEnabled, value => _gameSettings.IsAutomaticCombatEnabled = value, enabled);
                return;
            }

            var team = _teamManager.GetActorsInMenuOrder();
            int automatic = team.Count(actor => (battles.Progress.GetAiProfile(actor) & 32) != 0);
            string status = automatic == 0 ? "仅离队角色自动" : $"{automatic}/{team.Count} 人自动";
            SettingsValue("自动战斗", enabled ? "可切换全队自动、按角色行动或全部手动" : disabledHint,
                _gameSettings.IsAutomaticCombatEnabled ? "开启" : status, () =>
                    ShowSettingsChoices("自动战斗", new[]
                    {
                        ("全部手动（含离队角色）", (Action)(() => battles.SetAutomaticBattle(false)), string.Empty),
                        ("按队列设置行动 · " + status, (Action)(() => _gameSettings.IsAutomaticCombatEnabled = false), string.Empty),
                        ("开启全队自动", (Action)(() => _gameSettings.IsAutomaticCombatEnabled = true), string.Empty),
                    }), enabled: enabled);
        }

        private void DrawSettingsGame()
        {
            var battles = ServiceLocator.Instance.Get<BattleManager>();
            DrawAutomaticBattleSetting(battles);
            SettingsValue("原版数据文字版本", "须与原版数据一致；重启生效", _gameSettings.Language == Language.SimplifiedChinese ? "简体中文" : "繁体中文", () =>
                ShowSettingsChoices("原版数据文字版本", new[]
                {
                    ("简体中文", (Action)(() => _gameSettings.Language = Language.SimplifiedChinese), string.Empty),
                    ("繁体中文", (Action)(() => _gameSettings.Language = Language.TraditionalChinese), string.Empty),
                }));
            SettingsValue("运行信息显示", "在画面角落显示运行状态", !_gameSettings.IsDebugInfoEnabled ? "关闭" : _gameSettings.IsDebugInfoDetailed ? "详细" : "简洁", () =>
                ShowSettingsChoices("运行信息显示", new[] { "关闭", "简洁", "详细" }.Select((label, index) =>
                    (label, (Action)(() =>
                    {
                        _gameSettings.IsDebugInfoEnabled = index > 0;
                        _gameSettings.IsDebugInfoDetailed = index == 2;
                    }), string.Empty)).ToArray()));
            if (!_isInInitView)
                SettingsValue("脱困", "仅在角色被困时移至附近可通行的位置", "检查并脱困", RecoverStuckPlayer);
        }

        private void RecoverStuckPlayer()
        {
            var scene = _sceneManager.GetCurrentScene();
            var players = ServiceLocator.Instance.Get<PlayerActorManager>();
            var movement = scene?.GetActorGameEntity(players.GetPlayerActorId())?.GetComponent<ActorMovementController>();
            string message = _isInInitView || movement == null || _sceneManager.IsLoadingScene ||
                _sceneManager.IsOverworldSuspendedForBattle || _saveManager.IsRestoring ||
                _scriptManager.GetNumberOfRunningScripts() != 0 || !players.IsPlayerInputEnabled() ||
                !players.IsPlayerActorControlEnabled()
                ? "请在可自由行动时使用脱困。"
                : movement.RecoverStuckPlayer(scene);
            NativeMessage("脱困", message, ShowNativeSettingsPage);
        }

        private void ReturnToSettingsFromSaves()
        {
            _settingsSaveBrowser = false;
            _nativeSettingsReturn = _settingsReadReturn;
            _settingsReadReturn = null;
            _settingsCategory = SettingsCategory.Data;
            _settingsFocus = "原版存档";
            ShowNativeSettingsPage();
        }

        private void DrawSettingsData()
        {
            var dataStatus = NativeDescription("Data status", new Rect(236, 180, 512, 158), 13, out var dataScroll);
            dataStatus.color = SettingsMuted;
            dataStatus.text = BuildGameDataStatusSummary();
            ResizeNativeDescription(dataStatus, dataScroll);
            _settingsRow = 354;
            SettingsValue("游戏资源", "校验通过后下次重启生效；保留现有存档", "管理资源目录", () =>
            {
                _settingsFocus = "游戏资源";
                ShowNativeGameDataSettings();
            });
            SettingsValue("原版存档", "进入读取页，选择并确认要读取的存档", "读取／导入存档", () =>
            {
                _settingsReadReturn = _nativeSettingsReturn;
                _settingsSaveBrowser = true;
                ShowNativeSaveSlots(load: true);
            });
            SettingsText("Data separation", "资源目录、存档与插件各自独立。", new Rect(236, 517, 512, 30), 12, SettingsMuted);
        }
    }
}
