// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Dev
{
    using Command.Extensions;
    using Core.Command.SceCommands;
    using State;
    using UI.NativeMenus;

    public sealed partial class MainMenu
    {
        private bool _completionSaveActive;

        internal bool TryOpenCompletionMenu() => TryOpenServiceMenu(() =>
            NativeConfirm("是否保存通关进度？", "保存通关进度", () => CloseServiceMenu(), () =>
            {
                _completionSaveActive = true;
                _nativeSaveGroup = SaveManager.CompletionSaveSlotIndex / SaveSlotsPerGroup;
                _nativeSelectedSaveSlot = SaveManager.CompletionSaveSlotIndex;
                ShowNativeSaveSlots(NativeSaveMode.Completion);
            }), waitForScript: true, page: NativeMenuPage.Dialog,
            onClosed: () => _completionSaveActive = false);

        private void CloseCompletionSaveToSystem()
        {
            _completionSaveActive = false;
            ShowNativeSystem();
        }

        private void ConfirmCompletionExit() => NativeConfirm("放弃保存通关进度？", "结束保存",
            () => ShowNativeSaveSlots(NativeSaveMode.Completion), () => CloseServiceMenu());

        private void ConfirmCompletionSlot(SaveManager.SaveSlotCardData card)
        {
            if (!_completionSaveActive || card.Slot != SaveManager.CompletionSaveSlotIndex ||
                !card.Revision.CanVerify || card.Revision.Occupied && !card.Readable)
                return;

            NativeConfirm(FormatNativeSlotConfirmSummary(card), "保存通关档",
                () => ShowNativeSaveSlots(NativeSaveMode.Completion), () =>
                {
                    if (!_completionSaveActive)
                        return;

                    bool saved = _saveManager.SaveCompletionGame(card.Revision, out bool changed);
                    if (saved)
                    {
                        PlayNativeUiFeedbackSfx(NativeSfxSave);
                        // The following script command (147), not this dialog,
                        // is responsible for returning to the title screen.
                        CloseServiceMenu();
                        return;
                    }

                    Pal3.Instance.Execute(new UIDisplayNoteCommand(changed
                        ? "存档位已变化，请重新确认" : "通关进度保存失败"));
                    ShowNativeSaveSlots(NativeSaveMode.Completion);
                });
        }
    }
}
#endif
