// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using UI.Toolkit;
    using UnityEngine;

    public sealed partial class MainMenu
    {
        private bool _titleView;
        private bool _previousInitView;
        private bool _gameOverView;
        private GameOverScreen _gameOver;

        internal bool IsInInitView => _isInInitView;

        internal bool SuspendsScripts => (IsOpen || _gallery?.VideoActive == true) && (!_isInInitView || _titleView) && !_gameOverView;

        internal void OpenPartyView()
        {
            TryOpenServiceMenu(() =>
            {
                _partySession = true;
                ShowPartyStatus(_selectedActor);
            }, waitForScript: false);
        }

        internal void OpenTitleView()
        {
            TryOpenServiceMenu(() =>
            {
                _titleView = true;
                _previousInitView = _isInInitView;
                _isInInitView = true;
                ShowDefaultPage();
                Pal3.Instance.Execute(new PlayScriptMusicCommand(AudioConstants.ThemeMusicName, -1));
            }, waitForScript: false);
        }

        internal void OpenLoadingView() => TryOpenServiceMenu(() =>
            ShowService(new Services.ServiceMenu { Page = MenuSection.Dialog, Title = "载入中", Back = () => CloseServiceMenu() }), waitForScript: false);

        internal void OpenGameOverView()
        {
            TryOpenServiceMenu(() =>
            {
                _gameOverView = true;
                void Title() => Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
                BeginPage();
                _gameOver = GameOverScreen.Create(_menuHost, _inputManager,
                    _gameSettings.InputPrompts, CanUseMenu, Expansion,
                    MenuAssets.Get(@"ui\GameOver\di.tga", crop: new Rect(0, 0, 256, 600)), Title);
            }, waitForScript: false);
        }

        private void RestoreTitleState()
        {
            if (_titleView)
                _isInInitView = _previousInitView;
            _titleView = _gameOverView = false;
        }
    }
}
