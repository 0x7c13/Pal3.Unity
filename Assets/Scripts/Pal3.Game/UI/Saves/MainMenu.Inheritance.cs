// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.UI
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Engine.Logging;
    using State;
    using UnityEngine;

    public sealed partial class MainMenu
    {
        private void OfferInheritance()
        {
            if (!_gameSettings.Progress.HasFinished)
            {
                BeginNewGame(null);
                return;
            }
            SaveManager.CompletionAvailability available;
            bool backup;
            try
            {
                available = _saveManager.InspectCompletion(out _, out _, out backup);
                if (available == SaveManager.CompletionAvailability.Missing)
                {
                    _gameSettings.Progress.SetGameFinished(false);
                    BeginNewGame(null);
                    return;
                }
            }
            catch (Exception exception) when (IsInheritanceException(exception))
            {
                EngineLogger.LogWarning($"Unable to inspect completion record: {exception.Message}");
                available = SaveManager.CompletionAvailability.Unreadable;
                backup = false;
            }
            if (available == SaveManager.CompletionAvailability.Unreadable)
            {
                LibraryConfirm(T("不继承开始", "不繼承開始"), T("通关档无法读取，是否不继承开始新的故事？", "通關檔無法讀取，是否不繼承開始新的故事？"), () => BeginNewGame(null), ShowTitle);
                return;
            }

            string message = T("是否继承通关档中的部分道具、金钱与记录？", "是否繼承通關檔中的部分道具、金錢與記錄？") + (backup ? T("\n将使用可读取的备份通关档。", "\n將使用可讀取的備份通關檔。") : string.Empty);
            void Yes()
            {
                ShowCompletionSlot(inherit: true);
            }
            ShowInheritanceChoice(message, T("继承通关进度", "繼承通關進度"), T("不继承", "不繼承"), Yes, () => BeginNewGame(null), ShowTitle);
        }

        private void ShowInheritanceChoice(string message, string yesLabel, string noLabel, Action yes, Action no, Action dismiss = null) =>
            LibraryConfirm(yesLabel, message, yes, no, cancel: noLabel, preferConfirm: true, dismiss: dismiss);

        private void BeginNewGame(NewGameInheritance inheritance)
        {
            _gameSettings.Progress.MarkMovie("PAL3A");
            Pal3.Instance.Execute(new ResetGameStateCommand());
            // Native initial items precede partial inheritance and filtering.
            _inventory.RestoreInventory(200, new Dictionary<int, int> { [6201] = 3, [6205] = 3 });
            if (inheritance != null)
                _saveManager.ApplyNewGameInheritance(inheritance);
            HideMenu();
            StartNewGame();
        }

        private void ConfirmInheritedSlot(SaveManager.SaveSlotCardData card)
        {
            if (card.Slot != SaveManager.CompletionSaveSlotIndex || !card.CompletionSave || !card.Readable)
                return;
            ShowInheritanceChoice(FormatSlotConfirmSummary(card, UseTraditionalChinese), T("继承并开始", "繼承並開始"), "取消", () =>
                {
                    try
                    {
                        if (_saveManager.TryPrepareInheritance(card.Revision, out var prepared))
                        {
                            BeginNewGame(prepared);
                            return;
                        }
                    }
                    catch (Exception exception) when (IsInheritanceException(exception))
                    {
                        EngineLogger.LogWarning($"Unable to read completion inheritance: {exception.Message}");
                    }
                    LibraryMessage(T("通关继承", "通關繼承"), T("通关档已变化或无法读取，请返回标题重新选择。", "通關檔已變化或無法讀取，請返回標題重新選擇。"), ShowTitle);
                }, () => ShowCompletionSlot(inherit: true));
        }

        private static bool IsInheritanceException(Exception exception) => exception is IOException or InvalidDataException or
            UnauthorizedAccessException or ArgumentException or OverflowException or UnityException or PlayerPrefsException;
    }
}
#endif
