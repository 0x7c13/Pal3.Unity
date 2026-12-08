// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using Engine.Services;
    using GameSystems.Battle;
    using Core.Command.SceCommands;
    using Command.Extensions;
    using Constants;
    using Engine.Utilities;
    using Core.Contract.Enums;
    using TMPro;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.UI;

    public sealed partial class MainMenu
    {
        private Action _nativeSettingsReturn;

        private const string SystemArt = @"ui\gamemainui\system\";

#if PAL3
        // Original SystemUI.cpp:175-198: m_MusicBar keeps default DRAG_LEFT (top=0/thin, bottom=max/thick);
        // m_MusicEffectBar calls SetDir(DRAG_RIGHT) (bottom=0/thin, top=max/thick).
        internal const Slider.Direction NativeMusicVolumeSliderDirection = Slider.Direction.TopToBottom;
        internal const Slider.Direction NativeSfxVolumeSliderDirection = Slider.Direction.BottomToTop;
#elif PAL3A
        // Original PAL3A SystemUI::Create sets DRAG_LEFT on musicbar.tga (top=0/thin, bottom=max/thick)
        // and DRAG_RIGHT on musiceffect.tga (bottom=0/thin, top=max/thick).
        internal const Slider.Direction NativeMusicVolumeSliderDirection = Slider.Direction.TopToBottom;
        internal const Slider.Direction NativeSfxVolumeSliderDirection = Slider.Direction.BottomToTop;
#endif

        private Action NativeSystemBack => _isInInitView ? ShowNativeTitle : HasNativeToolbarSession
            ? () => ShowNativeParty(_nativeActor) : () => CloseServiceMenu();

        private void ShowNativeSystem() => ShowNativeSaveSlots(load: !_saveManager.CanSave());

        private void ShowNativeSaveSlots(bool load) =>
            ShowNativeSaveSlots(load ? NativeSaveMode.Load : NativeSaveMode.Save);

        private void NativeSystemControls(Action returnToPage, Action exit = null)
        {
#if PAL3
            _nativeView.Picture(SystemArt + "Frame.tga", new Rect(670, 38, 114, 505));
            NativeVolumeSlider("音乐", new Rect(691, 56, 34, 308), _gameSettings.MusicVolume,
                value => _gameSettings.MusicVolume = value, "MusicBar.tga", NativeMusicVolumeSliderDirection);
            NativeVolumeSlider("音效", new Rect(737, 136, 34, 308), _gameSettings.SfxVolume,
                value => _gameSettings.SfxVolume = value, "MusicEffect.tga", NativeSfxVolumeSliderDirection);
            _nativeView.Picture(SystemArt + "MusicText.tga", new Rect(684, 368, 56, 24));
            _nativeView.Picture(SystemArt + "MusicEffectText.tga", new Rect(726, 105, 56, 24));
            var exitRect = new Rect(696, 456, 73, 75);
#elif PAL3A
            _nativeView.Picture(@"ui\gamemainui\communal\frame1.tga", new Rect(638, 41, 162, 501));
            NativeVolumeSlider("音乐", new Rect(719, 105, 32, 307), _gameSettings.MusicVolume,
                value => _gameSettings.MusicVolume = value, "musicbar.tga", NativeMusicVolumeSliderDirection);
            NativeVolumeSlider("音效", new Rect(666, 72, 32, 307), _gameSettings.SfxVolume,
                value => _gameSettings.SfxVolume = value, "musiceffect.tga", NativeSfxVolumeSliderDirection);
            _nativeView.Picture(SystemArt + "musictext1.tga", new Rect(707, 417, 56, 24));
            _nativeView.Picture(SystemArt + "musiceffecttext.tga", new Rect(654, 388, 56, 24));
            var exitRect = new Rect(681, 460, 69, 71);
#endif
            NativeButton("离开游戏", exitRect, exit ?? (() => NativeConfirm("返回标题界面？", "离开游戏", returnToPage,
                () =>
                {
                    _gameSettings.SaveSettings();
                    Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
                })), SystemArt + "ExitGame");
            NativeButton("设置", NativeSaveSettingsRect, () =>
            {
                _nativeSettingsReturn = returnToPage;
                ShowNativeSettings();
            });
        }

        private void NativeVolumeSlider(
            string label,
            Rect bounds,
            float value,
            Action<float> changed,
            string art,
            Slider.Direction direction)
        {
            _nativeView.Picture(SystemArt + art, new Rect(bounds.x + 7, bounds.y, bounds.width - 14, bounds.height));
            Slider slider = _nativeView.Slider(label, bounds, value, changed);
            ConfigureNativeVolumeSlider(
                slider,
                direction,
                _nativeView.Art?.Get(@"ui\gamemainui\communal\scroll\scrollbar0.tga"));
        }

        internal static void ConfigureNativeVolumeSlider(Slider slider, Slider.Direction direction, Sprite handleSprite)
        {
            if (slider == null)
            {
                return;
            }

            slider.direction = direction;
            Transform track = slider.transform.Find("Track");
            if (track != null)
            {
                track.gameObject.SetActive(false);
            }

            if (slider.fillRect != null)
            {
                slider.fillRect.gameObject.SetActive(false);
            }

            if (slider.handleRect != null)
            {
                var area = (RectTransform)slider.handleRect.parent;
                area.anchorMin = Vector2.zero;
                area.anchorMax = Vector2.one;
                area.offsetMin = new Vector2(0, 15);
                area.offsetMax = new Vector2(0, -15);
                slider.handleRect.sizeDelta = new Vector2(0, 30);
                var image = slider.handleRect.GetComponent<Image>();
                if (image != null && handleSprite != null)
                {
                    image.sprite = handleSprite;
                }
            }
        }

        private void NativeConfirm(string summary, string action, Action back, Action confirm) =>
            NativeConfirm(summary, action, back, confirm, "取消", false);

        private void NativeConfirm(string summary, string action, Action back, Action confirm,
            string cancelText, bool preferConfirm)
        {
            NativeBegin(NativeMenuPage.Dialog, action, back, navigation: false);
            _nativeView.ActorRequested = null;
            NativePanel(new Rect(165, 168, 470, 264));
            NativeDialogBody(summary, new Rect(195, 195, 410, 145), 21);
            Button accept = NativeButton(action, new Rect(205, 360, 170, 42), confirm);
            Button cancel = NativeButton(cancelText, new Rect(425, 360, 170, 42), back);
            NativeComplete(preferConfirm ? accept : cancel);
        }

        private void ShowNativeSettings()
        {
            Action destination = _nativeSettingsReturn ?? (_isInInitView ? ShowNativeTitle : ShowNativeSystem);
            Action back = () =>
            {
                _gameSettings.SaveSettings();
                destination();
            };
            bool showAudioSliders = _isInInitView;
            Rect panelRect = showAudioSliders ? new Rect(110, 48, 580, 504) : new Rect(110, 64, 580, 450);
            float titleY = showAudioSliders ? 66f : 82f;
            float cameraLabelY = showAudioSliders ? 184f : 128f;
            float cameraSliderY = showAudioSliders ? 181f : 125f;
            float buttonStartY = showAudioSliders ? 224f : 170f;
            float buttonStep = showAudioSliders ? 44f : 46f;
            float backY = showAudioSliders ? 494f : 456f;

            NativeBegin(NativeMenuPage.Settings, "游戏设置", back, navigation: !_isInInitView && HasNativeToolbarSession);
            NativePanel(panelRect);
            _nativeView.Text("Settings title", "游戏设置", new Rect(140, titleY, 520, 34), 25, NativeLight);
            if (showAudioSliders)
            {
                _nativeView.Text("Music label", "音乐", new Rect(145, 108, 90, 28), 20, NativeLight);
                _nativeView.Slider("音乐音量", new Rect(260, 105, 340, 32), _gameSettings.MusicVolume,
                    value => _gameSettings.MusicVolume = value);
                _nativeView.Text("Sound label", "音效", new Rect(145, 146, 90, 28), 20, NativeLight);
                _nativeView.Slider("音效音量", new Rect(260, 143, 340, 32), _gameSettings.SfxVolume,
                    value => _gameSettings.SfxVolume = value);
            }

            _nativeView.Text("Camera speed label", "视角速度", new Rect(145, cameraLabelY, 110, 28), 20, NativeLight);
            var cameraSpeed = _nativeView.Text("Camera speed value", $"{_gameSettings.CameraRotationSpeed:0.00}×",
                new Rect(603, cameraLabelY, 60, 28), 16, NativeLight);
            _nativeView.Slider("视角转动速度", new Rect(260, cameraSliderY, 330, 32), _gameSettings.CameraRotationSpeed, value =>
            {
                _gameSettings.CameraRotationSpeed = value;
                cameraSpeed.text = $"{value:0.00}×";
            }, minimum: .5f, maximum: 2f);
            string DebugLabel() => "调试信息：" + (!_gameSettings.IsDebugInfoEnabled ? "关闭" : _gameSettings.IsDebugInfoDetailed ? "详细" : "精简");
            Button debugButton = null;
            debugButton = NativeButton(DebugLabel(), new Rect(145, buttonStartY, 510, 38), () =>
            {
                if (!_gameSettings.IsDebugInfoEnabled)
                {
                    _gameSettings.IsDebugInfoDetailed = true;
                    _gameSettings.IsDebugInfoEnabled = true;
                }
                else if (_gameSettings.IsDebugInfoDetailed)
                    _gameSettings.IsDebugInfoDetailed = false;
                else
                    _gameSettings.IsDebugInfoEnabled = false;
                _gameSettings.SaveSettings();
                UpdateNativeButtonLabel(debugButton, DebugLabel());
            });
            NativeToggle("回合制战斗", buttonStartY + buttonStep, () => _gameSettings.IsTurnBasedCombatEnabled, value => _gameSettings.IsTurnBasedCombatEnabled = value, height: 38f);
            var battles = ServiceLocator.Instance.Get<BattleManager>();
            NativeToggle("自动战斗", buttonStartY + buttonStep * 2f, () => battles.AutomaticBattleEnabled, value => battles.SetAutomaticBattle(value), height: 38f);
            NativeButton("画面与特效", new Rect(145, buttonStartY + buttonStep * 3f, 510, 38), ShowNativeDisplaySettings);
            string gameDataLabel = _gameSettings.HasPendingGameDataFolderChange()
                ? "游戏数据目录（重启生效）"
                : "游戏数据目录";
            NativeButton(gameDataLabel, new Rect(145, buttonStartY + buttonStep * 4f, 510, 38), ShowNativeGameDataSettings);
            NativeButton("数据版本：" + (_gameSettings.Language == Language.SimplifiedChinese ? "简体中文" : "繁体中文"),
                new Rect(145, buttonStartY + buttonStep * 5f, 510, 38), () =>
                {
                    _gameSettings.Language = _gameSettings.Language == Language.SimplifiedChinese
                        ? Language.TraditionalChinese : Language.SimplifiedChinese;
                    _gameSettings.SaveSettings();
                    NativeMessage("数据版本", "数据版本需要与游戏文件一致，重启游戏后生效。", ShowNativeSettings);
                });
            NativeButton("返回", new Rect(310, backY, 180, 38), () =>
            {
                _gameSettings.SaveSettings();
                back();
            });
            NativeComplete();
        }

        private void NativeToggle(string label, float y, Func<bool> get, Action<bool> set, float height = 40f)
        {
            Button button = null;
            button = NativeButton($"{label}：{(get() ? "开启" : "关闭")}", new Rect(145, y, 510, height), () =>
            {
                set(!get());
                _gameSettings.SaveSettings();
                UpdateNativeButtonLabel(button, $"{label}：{(get() ? "开启" : "关闭")}");
            });
        }

        private static void UpdateNativeButtonLabel(Button button, string label)
        {
            if (button == null)
            {
                return;
            }

            button.name = label;
            TextMeshProUGUI text = button.GetComponentInChildren<TextMeshProUGUI>();
            if (text != null)
            {
                text.text = label;
            }

            if (button.TryGetComponent(out NativeMenuControl control))
            {
                control.Label = label;
            }
        }

        private void ShowNativeDisplaySettings()
        {
            NativeBegin(NativeMenuPage.Settings, "画面与特效", ShowNativeSettings, navigation: false);
            NativePanel(new Rect(110, 32, 580, 505));
            _nativeView.Text("Display title", "画面与特效", new Rect(145, 47, 510, 35), 25, NativeLight);
            NativeToggle("卡通与实时光影（重启生效）", 85, () => _gameSettings.ToonRendering, v => _gameSettings.ToonRendering = v);
            NativeToggle("接触阴影", 128, () => _gameSettings.ToonContactShadows, v => _gameSettings.ToonContactShadows = v);
            NativeToggle("角色光照", 171, () => _gameSettings.ToonCharacterLighting, v => _gameSettings.ToonCharacterLighting = v);
            NativeToggle("增强夜景火光", 214, () => _gameSettings.ToonNightFireBoost, v => _gameSettings.ToonNightFireBoost = v);
            NativeToggle("火光投影", 257, () => _gameSettings.ToonFireShadows, v => _gameSettings.ToonFireShadows = v);
            NativeToggle("泛光", 300, () => _gameSettings.BloomEnabled, v => _gameSettings.BloomEnabled = v);
            NativeToggle("垂直同步", 343, () => _gameSettings.VSyncCount != 0, v => _gameSettings.VSyncCount = v ? 1 : 0);
            Button resolutionButton = null;
            resolutionButton = NativeButton($"渲染分辨率：{_gameSettings.ResolutionScale:P0}", new Rect(145, 386, 510, 40), () =>
            {
                _gameSettings.ResolutionScale = _gameSettings.ResolutionScale > .9f ? .75f : _gameSettings.ResolutionScale > .6f ? .5f : 1;
                _gameSettings.SaveSettings();
                UpdateNativeButtonLabel(resolutionButton, $"渲染分辨率：{_gameSettings.ResolutionScale:P0}");
            });
            int selectedLimit = DisplayFrameRate.SettingsLimit(_gameSettings.TargetFrameRate, UnityEngineUtility.IsHandheldDevice());
            Button rateButton = null;
            rateButton = NativeButton($"刷新率上限：{selectedLimit} Hz", new Rect(145, 429, 510, 40), () =>
            {
                int[] available = DisplayFrameRate.AvailableLimits();
                int current = DisplayFrameRate.SettingsLimit(_gameSettings.TargetFrameRate, UnityEngineUtility.IsHandheldDevice());
                int next = Array.FindIndex(available, value => value > current);
                _gameSettings.TargetFrameRate = available[next >= 0 ? next : 0];
                _gameSettings.SaveSettings();
                int updatedLimit = DisplayFrameRate.SettingsLimit(_gameSettings.TargetFrameRate, UnityEngineUtility.IsHandheldDevice());
                UpdateNativeButtonLabel(rateButton, $"刷新率上限：{updatedLimit} Hz");
            });
            NativeButton("返回", new Rect(310, 484, 180, 36), ShowNativeSettings);
            NativeComplete();
        }

        private void NativeTitleBackground()
        {
            _nativeView.Picture(@"ui\menu\background.tga", new Rect(0, 0, 800, 600));
            _nativeView.Picture(@"ui\menu\ditu.tga", new Rect(0, 0, 800, 600));
        }

        private void ShowNativeTitle()
        {
            _nativeSettingsReturn = null;
            NativeBegin(NativeMenuPage.Title, "标题", null, navigation: false);
            _pageBack = null;
            _nativeView.Picture(@"ui\menu\background.tga", new Rect(0, 0, 800, 600));
            var clouds = _nativeView.Content.gameObject.AddComponent<NativeMenuTitleClouds>();
            int[] distantClouds = { 4, 5, 8, 2, 12, 9, 14, 10 };
            int[] middleClouds = { 1, 16, 13, 11, 4, 5, 9, 8 };
            int[] foregroundClouds = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17 };
#if PAL3
            _nativeView.Picture(@"ui\menu\beijing.tga", new Rect(169, 80, 442, 446));
            clouds.AddLayer(_nativeView, distantClouds, 10, 90, 20, 20);
            _nativeView.Picture(@"ui\menu\mountaina.tga", new Rect(78, 192, 330, 232));
            clouds.AddLayer(_nativeView, middleClouds, 16, 136, 25, 25);
            _nativeView.Picture(@"ui\menu\mountainb.tga", new Rect(556, 204, 54, 115));
            clouds.AddLayer(_nativeView, foregroundClouds, 22, 298, 60, 100);
            _nativeView.Picture(@"ui\menu\log0.tga", new Rect(200, 223, 381, 143));
            _nativeView.Picture(@"ui\menu\ditu.tga", new Rect(0, 0, 800, 600));
            NativeButton("新的故事", new Rect(152, 0, 236, 156), NativeNewGame, @"ui\menu\btn_xindegushi");
            NativeButton("旧的回忆", new Rect(416, 0, 236, 156), SetupLoadMenuButtons, @"ui\menu\btn_jiudehuiyi");
            NativeButton("前尘忆梦", new Rect(59, 175, 128, 256), ShowNativeGallery, @"ui\menu\btn_qianchenyimeng");
            NativeButton("把臂同游", new Rect(585, 179, 128, 256), ShowNativeTitleReplays, @"ui\menu\btn_babitongyou");
            NativeButton("制作群", new Rect(142, 446, 236, 154), ShowNativeCredits, @"ui\menu\btn_zhizuoqun");
            NativeButton("离开游戏", new Rect(410, 446, 236, 154), NativeQuit, @"ui\menu\btn_likaiyouxi");
#elif PAL3A
            _nativeView.Picture(@"ui\menu\beijing.tga", new Rect(185, 87, 430, 430));
            clouds.AddLayer(_nativeView, distantClouds, 10, 90, 20, 20);
            _nativeView.Picture(@"ui\menu\mountaina.tga", new Rect(183, 211, 250, 180));
            clouds.AddLayer(_nativeView, middleClouds, 16, 136, 25, 25);
            clouds.AddLayer(_nativeView, foregroundClouds, 22, 298, 60, 100);
            _nativeView.Picture(@"ui\menu\log0.tga", new Rect(211, 204, 376, 199));
            _nativeView.Picture(@"ui\menu\ditu.tga", new Rect(0, 0, 800, 600));
            NativeButton("新的故事", new Rect(166, 30, 226, 172), NativeNewGame, @"ui\menu\btn_xdgs");
            NativeButton("旧的回忆", new Rect(406, 30, 226, 172), SetupLoadMenuButtons, @"ui\menu\btn_jdhy");
            NativeButton("前尘听梦", new Rect(120, 208, 137, 247), ShowNativeGallery, @"ui\menu\btn_qctm");
            NativeButton("仙剑图目", new Rect(164, 392, 222, 170), ShowNativeArtbook, @"ui\menu\btn_xjtm");
            NativeButton("游戏信息", new Rect(590, 181, 131, 243), ShowNativeSettings, @"ui\menu\btn_yxxx");
            NativeButton("离开游戏", new Rect(406, 423, 226, 172), NativeQuit, @"ui\menu\btn_lkyx");
#endif
            NativeComplete();
        }

        private void NativeNewGame()
        {
#if PAL3
            _gameSettings.Progress.MarkMovie("001");
#elif PAL3A
            _gameSettings.Progress.MarkMovie("PAL3A");
            OfferNativeInheritance();
            return;
#endif
#if PAL3
            Pal3.Instance.Execute(new ResetGameStateCommand());
            HideMenu();
            StartNewGame();
#endif
        }

        private void NativeQuit() => NativeConfirm("离开游戏？", "离开游戏", ShowNativeTitle, () =>
        {
            _gameSettings.SaveSettings();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        });

#if PAL3
        // Original UICoverFrm::Reset sets m_speed = 22.68f in 800x600 space
        // (PAL3 Source/pal3/gameui/uicoverfrm.cpp:251, UpdateMovie:260).
        internal const float NativeCreditsScrollSpeed = 22.68f;
        internal const float NativeCreditsManualPauseSeconds = 1.5f;

        private void ShowNativeCredits()
        {
            NativeBegin(NativeMenuPage.Title, "制作群", ShowNativeTitle, navigation: false);
            NativeTitleBackground();
            Sprite sprite = _nativeView.Art.Get(@"ui\UILib\zzq.tga", 1);
            float height = sprite != null && sprite.rect.width > 0f
                ? sprite.rect.height * 284f / sprite.rect.width
                : 300f;
            ScrollRect scroll = _nativeView.Scroll("Credits", new Rect(236, 162, 328, 300), height + 24f, focusScrollbar: true);
            _nativeView.Picture(@"ui\UILib\zzq.tga", new Rect(11, 12, 284, height), scroll.content, trim: true);
            NativeMenuAutoScroll autoScroll = scroll.gameObject.AddComponent<NativeMenuAutoScroll>();
            autoScroll.Configure(scroll, NativeCreditsScrollSpeed, NativeCreditsManualPauseSeconds);
            Button backButton = NativeButton("返回", new Rect(640, 530, 130, 44), ShowNativeTitle);
            NativeComplete(backButton);
        }
#endif
    }
}
