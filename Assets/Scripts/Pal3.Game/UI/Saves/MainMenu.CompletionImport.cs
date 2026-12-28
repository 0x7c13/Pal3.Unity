// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.UI
{
    using System;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using State;

    public sealed partial class MainMenu
    {
        private bool _importFromInheritance;

        private void ShowOriginalCompletionPicker(bool fromInheritance)
        {
            _importFromInheritance = fromInheritance;
            ShowOriginalProgressPicker(OriginalDocumentKind.Completion);
        }

        private void ReturnFromCompletionImport()
        {
            if (_importFromInheritance)
                ShowCompletionSlot(inherit: true);
            else
                ShowLoadPage();
        }

        private void ShowOriginalCompletionConfirmation(OriginalCompletionRecord record)
        {
            SaveManager.SaveSlotCardData card = _saveManager.GetSlotCardData(SaveManager.CompletionSaveSlotIndex);
            if (!card.Revision.CanVerify || card.Revision.Occupied && !card.Readable)
            {
                LibraryMessage("通关档受保护", "当前98档无法核对或版本不兼容，已保留原有文件。", ReturnFromCompletionImport);
                return;
            }
            string replace = card.Revision.Occupied ? "\n将替换现有98档。" : string.Empty;
            string summary = $"导入后可在“新的故事”中选择继承。\n金钱 {record.Inheritance.Money:N0} · 用时 {PlayTimeTracker.Format(record.Inheritance.PlayTimeSeconds)}{replace}";
            ConfirmAction(summary, "导入通关档", ReturnFromCompletionImport, () =>
            {
                try
                {
                    if (_saveManager.ImportOriginalCompletion(record, card.Revision))
                    {
                        ReturnFromCompletionImport();
                        Pal3.Instance.Execute(new UIDisplayNoteCommand("通关档已导入，可开始新的故事并选择继承。"));
                        return;
                    }
                }
                catch (Exception exception) when (IsInheritanceException(exception))
                {
                    Engine.Logging.EngineLogger.LogWarning($"Unable to import completion archive: {exception.Message}");
                }
                LibraryMessage("导入失败", "98档已变化或无法保存，请重新确认。", ReturnFromCompletionImport);
            });
        }
    }
}
#endif
