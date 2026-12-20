// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using UI.NativeMenus;
    using UnityEngine;
    using TMPro;

    public sealed partial class MainMenu
    {
        private bool _nativeTitleView;
        private bool _previousInitView;
        private bool _nativeGameOverView;

        internal bool IsInInitView => _isInInitView;

        internal bool SuspendsScripts => (IsOpen || NativeGalleryVideoActive) && (!_isInInitView || _nativeTitleView) && !_nativeGameOverView;

        internal void OpenNativePartyView()
        {
            TryOpenServiceMenu(() =>
            {
                _nativePartySession = true;
                ShowPartyMenu();
            }, waitForScript: false);
        }

        internal void OpenNativeTitleView()
        {
            TryOpenServiceMenu(() =>
            {
                _nativeTitleView = true;
                _previousInitView = _isInInitView;
                _isInInitView = true;
                SetupMainMenuButtons();
                Pal3.Instance.Execute(new PlayScriptMusicCommand(AudioConstants.ThemeMusicName, -1));
            }, waitForScript: false);
        }

        internal void OpenNativeLoadingView() => TryOpenServiceMenu(() =>
            RenderServicePage("载入中", null, () => CloseServiceMenu(), Array.Empty<(string, Action)>()), waitForScript: false);

        internal void OpenNativeGameOverView()
        {
            TryOpenServiceMenu(() =>
            {
                _nativeGameOverView = true;
                void Title() => Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
                NativeMenuView view = NativeBegin(NativeMenuPage.Dialog, "游戏结束", Title, navigation: false, opaqueBackdrop: true);
                if (view.Picture(@"ui\GameOver\di.tga", new Rect(297.6f, 60, 204.8f, 480), crop: new Rect(0, 0, 256, 600)) == null)
                    view.Text("Game over", "游戏结束", new Rect(300, 240, 200, 50), 32, NativeLight)
                        .alignment = TextAlignmentOptions.Center;
                NativeComplete(NativeButton("返回标题", new Rect(300, 540, 200, 40), Title));
            }, waitForScript: false);
        }

        private void RestoreNativeTitleState()
        {
            if (_nativeTitleView)
                _isInInitView = _previousInitView;
            _nativeTitleView = _nativeGameOverView = false;
        }
    }
}
