// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using UI.Library;
    using UI.Toolkit;

    public sealed partial class MainMenu
    {
        private LibraryScreen _library;
        private GalleryController _gallery;

        internal GalleryController Gallery => _gallery ??= new GalleryController(this, _partyResources, _gameSettings, _gameStateManager);

        internal bool HasMenuHost => _menuHost != null;

        internal void SuspendForGalleryVideo()
        {
            _eventSystem.SetSelectedGameObject(null);
            CloseLibrary();
            IsOpen = false;
            _menuInteractive = false;
        }

        internal void RefreshKeypad(LibraryPage page)
        {
            if (OwnsLibraryPage(page))
                _library.UpdateKeypad();
        }

        internal bool OwnsLibraryPage(LibraryPage owner) => IsOpen && _library != null && _library.Displays(owner);

        internal LibraryPage LibraryLoading(string title, string message, Action back)
        {
            var owner = new LibraryPage(title, back) { Description = message, Status = T("请稍候…", "請稍候…") };
            ShowLibrary(owner);
            return owner;
        }

        internal void ShowLibrary(LibraryPage data)
        {
            if (_library == null)
            {
                BeginPage();
                _library = LibraryScreen.Create(_menuHost, _inputManager,
                    _gameSettings.InputPrompts, CanUseMenu, Expansion, data, traditional: UseTraditionalChinese);
            }
            else
                _library.Show(data);
        }

        private void CloseLibrary()
        {
            _library?.Close();
            _library = null;
        }

        internal void LibraryMessage(string title, string text, Action back)
        {
            var page = new LibraryPage(title, back) { Dialog = true, Description = text };
            page.Add("返回", null, back);
            ShowLibrary(page);
        }

        private void LibraryConfirm(string title, string text, Action confirm, Action back, bool destructive = false, string cancel = "取消", bool preferConfirm = false, Action dismiss = null)
        {
            var page = new LibraryPage(title, dismiss ?? back) { Dialog = true, Description = text };
            page.Index = preferConfirm ? 1 : 0;
            page.Add(cancel, null, back);
            page.Add(destructive ? title is "卸载" or "替换" ? "确认" + title : T("确认删除", "確認刪除") : title, null, confirm).Danger = destructive;
            ShowLibrary(page);
        }

        internal void ConfirmAction(string summary, string action, Action back, Action confirm,
            string cancelText = "取消", bool preferConfirm = false)
        {
            LibraryConfirm(action, summary, confirm, back, action.StartsWith("删除") || action == "卸载" || action == "替换", cancelText, preferConfirm);
        }
    }
}
