// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;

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
                RenderServicePage("游戏结束", "胜败乃兵家常事，请重新来过。", Title,
                    new[] { ("返回标题", (Action)Title) });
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
