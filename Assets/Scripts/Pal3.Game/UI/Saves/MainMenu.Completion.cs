// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.UI
{
    using Command.Extensions;
    using Core.Command.SceCommands;
    using State;

    public sealed partial class MainMenu
    {
        private bool _completionSaveActive;

        internal bool TryOpenCompletionMenu() => TryOpenServiceMenu(() =>
            LibraryConfirm(T("保存通关进度", "保存通關進度"), T("是否保存通关进度？", "是否保存通關進度？"), () =>
            {
                _completionSaveActive = true;
                ShowCompletionSlot(inherit: false);
            }, () => CloseServiceMenu()), waitForScript: true, page: MenuSection.Dialog,
            onClosed: () => _completionSaveActive = false);

        private void CloseCompletionSaveToSystem()
        {
            _completionSaveActive = false;
            ShowSystem();
        }

        private void ConfirmCompletionExit() => ConfirmAction(T("放弃保存通关进度？", "放棄保存通關進度？"), T("结束保存", "結束保存"),
            () => ShowCompletionSlot(inherit: false), () => CloseServiceMenu());

        private void ConfirmCompletionSlot(SaveManager.SaveSlotCardData card)
        {
            if (!_completionSaveActive || card.Slot != SaveManager.CompletionSaveSlotIndex ||
                !card.Revision.CanVerify || card.Revision.Occupied && !card.Readable)
                return;

            ConfirmAction(FormatSlotConfirmSummary(card, UseTraditionalChinese), T("保存通关档", "保存通關檔"),
                () => ShowCompletionSlot(inherit: false), () =>
                {
                    if (!_completionSaveActive)
                        return;

                    bool saved = _saveManager.SaveCompletionGame(card.Revision, out bool changed);
                    if (saved)
                    {
                        PlayUiFeedbackSfx(SfxSave);
                        // The following script command (147), not this dialog,
                        // is responsible for returning to the title screen.
                        CloseServiceMenu();
                        return;
                    }

                    Pal3.Instance.Execute(new UIDisplayNoteCommand(changed
                        ? T("存档位已变化，请重新确认", "存檔位已變化，請重新確認") : T("通关进度保存失败", "通關進度保存失敗")));
                    ShowCompletionSlot(inherit: false);
                });
        }
    }
}
#endif
