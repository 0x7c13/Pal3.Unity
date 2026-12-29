// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Saves
{
    using System;
    using System.Collections.Generic;
    using System.Threading.Tasks;
    using Data;
    using GameSystems.Team;
    using State;
    using UnityEngine;

    internal sealed partial class SaveEditor : IDisposable
    {
        private readonly MainMenu _menu;
        private readonly PlayerProgressManager _progress;
        private readonly GameResourceProvider _resources;
        private readonly SaveManager _saveManager;
        private readonly SaveEditorDraft _editDraft;
        private readonly Stack<EditorPage> _editorPages = new();
        private readonly string _editSource;
        private readonly Texture2D _draftImage;
        private int _editActor;

        private GameSaveSnapshot Editing => _editDraft.Save;

        internal SaveEditor(MainMenu menu, GameSaveSnapshot snapshot, string source, PlayerProgressManager progress,
            GameResourceProvider resources, SaveManager saves)
        {
            _menu = menu;
            _progress = progress;
            _resources = resources;
            _saveManager = saves;
            _editDraft = new SaveEditorDraft(snapshot, progress);
            _editActor = Math.Clamp(snapshot.Player, 0, 4);
            _editSource = source;
            _sections = Sections();
            _titles = Array.ConvertAll(_sections, page => page.Title);
            _icons = Array.ConvertAll(_sections, page => page.Icon);
            _draftImage = SaveScreenshot.Decode(snapshot.Screenshot);
        }

        public void Dispose()
        {
            if (_draftImage != null)
                UnityEngine.Object.Destroy(_draftImage);
        }

        private readonly EditorPage[] _sections;
        private readonly string[] _titles;
        private readonly string[] _icons;
        private int _section;

        internal void Show() => SelectSection(0);

        private void SelectSection(int index)
        {
            _section = index;
            _editorPages.Clear();
            _editorPages.Push(_sections[0]);
            if (index != 0)
                _editorPages.Push(_sections[index]);
            DrawEditor();
        }

        private void EditorBack()
        {
            if (_editorPages.Count > 1)
            {
                _editorPages.Pop();
                if (_editorPages.Count == 1)
                    _section = 0;
                DrawEditor();
            }
            else if (_editDraft.Changes.Count == 0)
                _menu.ShowEditorSources();
            else
                _menu.ConfirmAction("放弃本次修改？原存档不会改变。", "放弃修改", DrawEditor, _menu.ShowEditorSources);
        }

        private async void ConfirmEditorCopy()
        {
            var owner = _menu.LibraryLoading("查找空位", "正在核对可用存档位…", DrawEditor);
            int slot;
            try
            {
                slot = await Task.Run(_saveManager.FirstFreeManualSlot);
            }
            catch (Exception error)
            {
                if (_menu.OwnsLibraryPage(owner))
                    _menu.LibraryMessage("无法查找空位", error.GetBaseException().Message, DrawEditor);
                return;
            }
            if (!_menu.OwnsLibraryPage(owner))
                return;
            if (slot == 0)
            {
                _menu.LibraryMessage("没有空位", "最后一个空位已被占用。草稿仍在，腾出空位后可重试。退出将丢弃草稿。", DrawEditor);
                return;
            }
            _menu.ConfirmAction($"将 {_editDraft.Changes.Count} 次修改另存至 {slot:00} 号位（.save）。\n保留原档，读取新档后生效。\n剧情道具和进度修改可能影响后续剧情。", "另存副本", DrawEditor, () => SaveEditorCopy(slot));
        }

        private async void SaveEditorCopy(int slot)
        {
            // Freeze the draft from confirmation until atomic publication finishes.
            var owner = _menu.LibraryLoading("正在另存副本", $"正在校验并写入 {slot:00} 号位，请勿退出游戏。", null);
            bool Active() => _menu.OwnsLibraryPage(owner);
            try
            {
                await Task.Yield();
                if (!Active())
                    return;
                bool saved = await _saveManager.WriteEditorCopyAsync(slot, Editing, Active);
                if (!Active())
                    return;
                if (!saved)
                {
                    _menu.LibraryMessage("未保存", "存档位已变化或正在读档，请重试。", DrawEditor);
                    return;
                }
            }
            catch (Exception error)
            {
                if (Active())
                    _menu.LibraryMessage("未保存", "请检查修改或存储空间。\n" + error.GetBaseException().Message, DrawEditor);
                return;
            }
            _menu.ClearSaveEditor();
            _menu.LibraryMessage("已另存副本", $"已保存到 {slot:00} 号位。请从「旧的回忆」载入新档。", _menu.ReturnFromEditor);
        }
    }
}
