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
    using Core.Contract.Enums;
    using TMPro;
    using UI;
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

        private Action NativeSystemBack => _settingsSaveBrowser ? ReturnToSettingsFromSaves : _isInInitView ? ShowNativeTitle : HasNativeToolbarSession
            ? () => ShowNativeParty(_nativeActor) : () => CloseServiceMenu();

        private void ShowNativeSystem()
        {
            if (UseClassicTitle)
                ShowNativeSaveSlots(load: !_saveManager.CanSave());
            else
                OpenSaves(UI.Saves.SavePage.Archive);
        }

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
            Action leave = exit ?? (() => NativeConfirm("返回标题界面？", "离开游戏", NativeClick(returnToPage),
                NativeClick(() =>
                {
                    _gameSettings.SaveSettings();
                    Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
                })));
            NativeButton("离开游戏", exitRect, NativeClick(leave, NativeSfxPopup), SystemArt + "ExitGame");
        }

        private void ShowSettingsFromSavePage(Action returnToPage)
        {
            _nativeSettingsReturn = returnToPage;
            ShowNativeSettings();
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

        private void ShowNativeSettings() => ShowNativeSettingsPage();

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

        private static void UpdateNativeButtonLabel(Button button, string label, string textValue = null)
        {
            if (button == null)
            {
                return;
            }

            button.name = label;
            TextMeshProUGUI text = button.GetComponentInChildren<TextMeshProUGUI>();
            if (text != null)
            {
                text.text = textValue ?? label;
            }

            if (button.TryGetComponent(out NativeMenuControl control))
            {
                control.Label = label;
            }
        }

        private void ShowNativeDisplaySettings()
        {
            _settingsCategory = SettingsCategory.Graphics;
            _settingsEffects = false;
            ShowNativeSettingsPage();
        }

        private void NativeTitleBackground()
        {
            _nativeView.Picture(@"ui\menu\background.tga", new Rect(0, 0, 800, 600));
            _nativeView.Picture(@"ui\menu\ditu.tga", new Rect(0, 0, 800, 600));
        }

        private void DrawTitleLandscape()
        {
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
#elif PAL3A
            _nativeView.Picture(@"ui\menu\beijing.tga", new Rect(185, 87, 430, 430));
            clouds.AddLayer(_nativeView, distantClouds, 10, 90, 20, 20);
            _nativeView.Picture(@"ui\menu\mountaina.tga", new Rect(183, 211, 250, 180));
            clouds.AddLayer(_nativeView, middleClouds, 16, 136, 25, 25);
            clouds.AddLayer(_nativeView, foregroundClouds, 22, 298, 60, 100);
#endif
        }

        private void ShowClassicTitle()
        {
            _nativeSettingsReturn = null;
            NativeBegin(NativeMenuPage.Title, "标题", null, navigation: false);
            _pageBack = null;
            DrawTitleLandscape();
#if PAL3
            Image logo = _nativeView.Picture(@"ui\menu\log0.tga", new Rect(200, 223, 381, 143));
            _nativeView.Picture(@"ui\menu\ditu.tga", new Rect(0, 0, 800, 600));
            NativeButton("新的故事", new Rect(152, 0, 236, 156), NativeClick(NativeNewGame), @"ui\menu\btn_xindegushi");
            NativeButton("旧的回忆", new Rect(416, 0, 236, 156), NativeClick(SetupLoadMenuButtons), @"ui\menu\btn_jiudehuiyi");
            NativeButton("前尘忆梦", new Rect(59, 175, 128, 256), NativeClick(ShowNativeGallery), @"ui\menu\btn_qianchenyimeng");
            NativeButton("把臂同游", new Rect(585, 179, 128, 256), NativeClick(ShowNativeTitleReplays), @"ui\menu\btn_babitongyou");
            NativeButton("制作群", new Rect(142, 446, 236, 154), NativeClick(ShowNativeCredits), @"ui\menu\btn_zhizuoqun");
            if (CanQuitGame)
                NativeButton("离开游戏", new Rect(410, 446, 236, 154), NativeClick(NativeQuit), @"ui\menu\btn_likaiyouxi");
#elif PAL3A
            Image logo = _nativeView.Picture(@"ui\menu\log0.tga", new Rect(211, 204, 376, 199));
            _nativeView.Picture(@"ui\menu\ditu.tga", new Rect(0, 0, 800, 600));
            // Match the painted slots on the 800x600 frame. Each button's
            // transparent padding is different, even between opposite pairs.
            NativeButton("新的故事", new Rect(164, 12, 226, 172), NativeClick(NativeNewGame), @"ui\menu\btn_xdgs");
            NativeButton("旧的回忆", new Rect(404, 11, 226, 172), NativeClick(SetupLoadMenuButtons), @"ui\menu\btn_jdhy");
            NativeButton("前尘听梦", new Rect(82, 175, 137, 247), NativeClick(ShowNativeGallery), @"ui\menu\btn_qctm");
            NativeButton("仙剑图目", new Rect(166, 423, 222, 170), NativeClick(ShowNativeArtbook), @"ui\menu\btn_xjtm");
            NativeButton("游戏信息", new Rect(579, 179, 131, 243), NativeClick(ShowNativeSettings), @"ui\menu\btn_yxxx");
            if (CanQuitGame)
                NativeButton("离开游戏", new Rect(406, 420, 226, 172), NativeClick(NativeQuit), @"ui\menu\btn_lkyx");
#endif
            if (logo != null)
                logo.gameObject.AddComponent<NativeTitleSaveEditor>().Bind(_nativeView, logo, OpenSaveEditor);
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

        private static bool CanQuitGame => Application.platform is not (RuntimePlatform.IPhonePlayer or RuntimePlatform.WebGLPlayer);

        private void NativeQuit() => NativeConfirm("离开游戏？", "离开游戏", NativeClick(ShowNativeTitle), NativeClick(QuitGame));

        private void QuitGame()
        {
            _gameSettings.SaveSettings();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

#if PAL3
        // Original UICoverFrm::Reset sets m_speed = 22.68f in 800x600 space
        // (PAL3 Source/pal3/gameui/uicoverfrm.cpp:251, UpdateMovie:260).
        internal const float NativeCreditsScrollSpeed = 22.68f;
        internal const float NativeCreditsManualPauseSeconds = 1.5f;

        private void ShowNativeCredits()
        {
            NativeBegin(NativeMenuPage.Title, "制作群", ShowNativeTitle, navigation: false);
            DrawTitleLandscape();
            _nativeView.Picture(@"ui\menu\ditu.tga", new Rect(0, 0, 800, 600));
            // UICoverFrm keeps the animated clouds and scrolls the complete
            // credit sheet between the frame's top (36) and bottom (518).
            var frame = new Rect(220, 36, 394, 482);
            var sheet = new Rect(0, 0, 366, 1024);
            // Leave a blank frame before and after the sheet for the automatic roll.
            float contentHeight = 2 * frame.height + sheet.height;
            ScrollRect scroll = _nativeView.Scroll("Credits", frame, contentHeight, focusScrollbar: true);
            _nativeView.Picture(@"ui\UILib\zzq.tga", new Rect(0, frame.height, sheet.width, sheet.height),
                scroll.content, crop: sheet);
            NativeMenuAutoScroll autoScroll = scroll.gameObject.AddComponent<NativeMenuAutoScroll>();
            autoScroll.Configure(scroll, NativeCreditsScrollSpeed, NativeCreditsManualPauseSeconds, ShowNativeTitle);
            Button backButton = NativeButton("返回", new Rect(640, 530, 130, 44), NativeClick(ShowNativeTitle));
            NativeComplete(backButton);
        }
#endif
    }
}
