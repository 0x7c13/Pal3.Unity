// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using System.Linq;
    using Constants;
    using Engine.Services;
    using Actor.Controllers;
    using GamePlay;
    using TMPro;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.UI;

    public sealed partial class MainMenu
    {
        private static readonly Color SettingsTextColor = NativeMenuView.DefaultTextColor;
        private static readonly Color SettingsValueText = NativeMenuView.DefaultTextColor;
        private static readonly Color SettingsMuted = Color.Lerp(NativeMenuView.DefaultTextColor, NativeMenuSkin.PanelColor, .25f);
        private static readonly Color SettingsLine = new Color(1f, 234 / 255f, 177 / 255f, .28f);
        private static readonly Color SettingsSeparator = new Color(1f, 234 / 255f, 177 / 255f, .18f);

        private string _settingsFocus;
        private readonly Language _settingsInitialLanguage;
        private bool _settingsSaveBrowser;

        private Button BeginSettingsFrame(Action back, bool sidebar, string title, Action closeAction = null)
        {
            NativeBegin(NativeMenuPage.Settings, title, back, navigation: false);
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
            Button close = SettingsButton("关闭选项", new Rect(704, 52, 44, 44), closeAction ?? back);
            var glyph = close.GetComponentInChildren<TextMeshProUGUI>();
            glyph.text = "×";
            glyph.fontSize = 26;
            glyph.fontSizeMax = 26;
            glyph.margin = Vector4.zero;
            return close;
        }

        // A saved directory may already have failed over at startup. Only retry on a new selection.
        private bool _reloadDataFolder;

        private bool NeedsSettingsReload => _gameSettings.ToonRendering != _gameSettings.EnhancedGraphicsActive ||
            _gameSettings.Language != _settingsInitialLanguage || _reloadDataFolder;

        private void ExitNativeSettings()
        {
            try
            {
                _gameSettings.SaveSettings();
            }
            catch (Exception exception)
            {
                NativeMessage("设置保存失败", "设置尚未保存，请重试。\n" + exception.GetBaseException().Message, ResumeSettings);
                return;
            }

            if (!NeedsSettingsReload)
                LeaveSettings();
            else if (_isInInitView)
                Pal3.Instance.Reload();
            else
                _options.ConfirmReload(LeaveSettings, Pal3.Instance.Reload);
        }

        private void LeaveSettings()
        {
            Action destination = _nativeSettingsReturn;
            _nativeSettingsReturn = null;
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

        private Button SettingsButton(string label, Rect bounds, Action action, bool enabled = true)
        {
            Button button = NativeButton(label, bounds, NativeClick(action), enabled: enabled);
            NativeMenuSkin.ApplyButton(button, _nativeView.Art);
            ColorBlock colors = button.colors;
            button.targetGraphic.CrossFadeColor(enabled ? colors.normalColor : colors.disabledColor, 0, true, true);
            TextMeshProUGUI text = button.GetComponentInChildren<TextMeshProUGUI>();
            text.fontSize = 16;
            text.fontSizeMax = 16;
            text.margin = new Vector4(8, 3, 8, 3);
            return button;
        }

        private Button SettingsToggleButton(string title, Rect bounds, Func<bool> get, Action<bool> set) =>
            SettingsCycleButton(title, bounds, () => get() ? "开启" : "关闭", () => set(!get()));

        private Button SettingsCycleButton(string title, Rect bounds, Func<string> value, Action cycle, bool rebuild = false)
        {
            Button button = null;
            button = SettingsButton(title + "：" + value(), bounds, () =>
            {
                cycle();
                if (rebuild)
                {
                    _settingsFocus = title + "：" + value();
                    ShowScenePacks();
                }
                else
                {
                    string label = value();
                    UpdateNativeButtonLabel(button, title + "：" + label, label);
                }
            });
            button.GetComponentInChildren<TextMeshProUGUI>().text = value();
            return button;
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
            NativeMessage("脱困", message, ResumeSettings);
        }

        private void ReturnToSettingsFromSaves()
        {
            _settingsSaveBrowser = false;
            ResumeSettings();
        }
    }
}
