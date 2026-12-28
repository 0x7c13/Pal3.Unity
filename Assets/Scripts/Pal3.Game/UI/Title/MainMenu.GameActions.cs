// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using State;
    using UnityEngine;

    public sealed partial class MainMenu
    {
        private void NewGame()
        {
#if PAL3
            _gameSettings.Progress.MarkMovie("001");
            Pal3.Instance.Execute(new ResetGameStateCommand());
            HideMenu();
            StartNewGame();
#elif PAL3A
            OfferInheritance();
#endif
        }

        private static bool CanQuitGame => Application.platform is not (RuntimePlatform.IPhonePlayer or RuntimePlatform.WebGLPlayer);

        private void ConfirmQuit()
        {
            string title = T("退出游戏", "退出遊戲");
            if (!CanQuitGame)
            {
                string hint = Application.platform == RuntimePlatform.IPhonePlayer
                    ? T("从屏幕底部向上轻扫，或按主屏幕按钮返回主屏幕。", "從螢幕底部向上輕掃，或按主畫面按鈕返回主畫面。")
                    : T("关闭当前浏览器标签页即可退出游戏。", "關閉目前的瀏覽器分頁即可退出遊戲。");
                LibraryMessage(title, hint, ShowTitle);
                return;
            }
            LibraryConfirm(title, T("确定要退出游戏吗？", "確定要退出遊戲嗎？"),
                QuitGame, ShowTitle);
        }

        private void QuitGame()
        {
            SaveSettingsOnClose();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void StartNewGame()
        {
            // Init main story progress
            _userVariableStore.Set(ScriptConstants.MainStoryVariableId, 0);

            // Add init script
            _scriptManager.AddScript(ScriptConstants.InitScriptId);

            _teamManager.InitializeNewGameFormation();

#if PAL3A // Add initial task
            Pal3.Instance.Execute(new TaskOpenCommand(TaskConstants.InitTaskId));
#endif

            _gameStateManager.TryGoToState(GameState.Cutscene);
        }
    }
}
