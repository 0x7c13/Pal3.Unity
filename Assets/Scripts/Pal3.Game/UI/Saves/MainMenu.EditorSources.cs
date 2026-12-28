// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Collections;
    using System.IO;
    using System.Threading.Tasks;
    using Settings;
    using State;
    using UI.Saves;
    using UI.Toolkit;
    using UnityEngine;

    public sealed partial class MainMenu
    {
        private int _editSourceIndex;
        private SaveEditor _editor;

        internal void ClearSaveEditor()
        {
            _editor?.Dispose();
            _editor = null;
        }

        private void OpenSaveEditor()
        {
            PlayUiFeedbackSfx("wa006");
            _editSourceIndex = 0;
            LoadEditorSources(opening: true);
        }

        internal void ReturnFromEditor()
        {
            ClearSaveEditor();
            ShowTitle();
        }

        internal void ShowEditorSources() => LoadEditorSources(opening: false);

        private async void LoadEditorSources(bool opening)
        {
            ClearSaveEditor();
            var owner = LibraryLoading("逆天改命", "正在加载本地存档…", ReturnFromEditor);
            if (opening)
            {
                var guard = _library.gameObject.AddComponent<EditorInputGuard>();
                _menuInteractive = false;
                guard.StartCoroutine(guard.ResumeInput(this));
            }
            try
            {
                int[] slots = await _saveManager.ListEditorSlotsAsync();
                if (!OwnsLibraryPage(owner))
                    return;
                DrawEditorSources(slots);
            }
            catch (Exception error)
            {
                if (!OwnsLibraryPage(owner))
                    return;
                LibraryMessage("无法读取存档列表", error.GetBaseException().Message, ReturnFromEditor);
            }
        }

        private sealed class EditorInputGuard : MonoBehaviour
        {
            private bool _focused = true;
            private bool _paused;
            private double? _lastSample;
            private double _remaining = 1.0;

            private void OnApplicationPause(bool paused)
            {
                _paused = paused;
                if (paused)
                    _lastSample = null;
            }

            private void OnApplicationFocus(bool focused)
            {
                _focused = focused;
                if (!focused)
                    _lastSample = null;
            }

            internal IEnumerator ResumeInput(MainMenu menu)
            {
                // Count only time with a visible, focused page, starting after its first frame.
                yield return null;
                while (menu._library != null && menu._library.gameObject == gameObject)
                {
                    if (_focused && !_paused)
                    {
                        double now = Time.realtimeSinceStartupAsDouble;
                        _remaining -= now - (_lastSample ?? now);
                        _lastSample = now;
                        if (_remaining <= 0)
                        {
                            menu._menuInteractive = true;
                            break;
                        }
                    }
                    yield return null;
                }
                Destroy(this);
            }
        }

        private void ShowEditorGlobalSettings()
        {
            bool combatEnabled = _gameSettings.IsTurnBasedCombatEnabled;
            bool allowMazeSaving = _gameSettings.AllowMazeSaving;
            var speeds = GameSettings.GameSpeeds;
            int speedIndex = speeds.IndexOf(_gameSettings.GameSpeed);
            void SaveAndReturn()
            {
                if (_gameSettings.TrySaveGlobalSettings(combatEnabled, speeds[speedIndex], allowMazeSaving, out Exception error))
                {
                    ShowEditorSources();
                    return;
                }

                ConfirmAction("保存失败，全局设置保持原值。\n" + error.GetBaseException().Message,
                    "重试保存", ShowEditorSources, SaveAndReturn, "放弃修改", preferConfirm: false);
            }

            void Draw(int index)
            {
                var page = new LibraryPage("全局设置", SaveAndReturn) { Index = index, Status = "所有存档生效   ·   返回时保存" };
                page.Add("开启战斗", combatEnabled ? "开启" : "关闭", () =>
                {
                    combatEnabled = !combatEnabled;
                    Draw(0);
                },
                    "关闭后接触敌人自动判胜，必败战斗除外。", "切换").ValueOnly = true;
                page.Add("游戏速度", $"{speeds[speedIndex]:0.#} 倍", () =>
                {
                    speedIndex = (speedIndex + 1) % speeds.Count;
                    Draw(1);
                },
                    "调整游戏整体速度，默认 1 倍。", "切换").ValueOnly = true;
                page.Add("随时存档", allowMazeSaving ? "开启" : "关闭", () =>
                {
                    allowMazeSaving = !allowMazeSaving;
                    Draw(2);
                },
                    "开启后可在迷宫自由行动时手动存档。", "切换").ValueOnly = true;
                ShowLibrary(page);
            }
            Draw(0);
        }

        private void DrawEditorSources(int[] slots)
        {
            var page = new LibraryPage("逆天改命", ReturnFromEditor)
            {
                Status = $"本地存档   ·   {slots.Length}",
                Index = _editSourceIndex,
                Selected = i => _editSourceIndex = i,
                Description = "暂无本地存档，可打开 .arc 或 .save 文件。修改只写入新副本。"
            };
            page.Tool("打开存档文件", PickEditorDocument);
            page.Tool("全局设置", ShowEditorGlobalSettings);
            ShowSlotLibrary(page, slots, false, (entry, card) =>
            {
                if (!card.Readable || card.CompletionSave)
                    return;
                entry.Verb = "编辑草稿";
                entry.Detail += "\n修改只写入新副本，原档保留。";
                entry.Open = () => StartEditorDraft(entry.Name, active =>
                    _saveManager.OpenEditorSlotAsync(card.Slot, card.Revision.ForSelection(card.RecoveredBackup), active));
            });
        }

        private void PickEditorDocument()
        {
            if (_openOriginalDocuments == null)
                PickLocalEditorFile();
            else
                ShowDocumentSources(OriginalDocumentKind.Save, PickLocalEditorFile, ShowEditorSources, bytes =>
                {
                    if (bytes.Archives != null)
                        LibraryMessage("请选择一个存档", "修改器每次只能编辑一个文件。", ShowEditorSources);
                    else
                        StartEditorDraft(bytes.ArchiveName ?? "外部文件", active => _saveManager.OpenEditorDocumentAsync(bytes.Data, bytes.Screenshot, bytes.ArchiveName, active));
                });
        }

        private void PickLocalEditorFile()
        {
            BrowseDocuments("打开存档副本", OriginalDocumentKind.Save, false, ShowEditorSources, paths =>
            {
                string path = paths[0];
                string name = Path.GetFileName(path);
                StartEditorDraft(name, async active =>
                {
                    var (data, image) = await Task.Run(() => (SaveSlotStore.ReadBounded(path), SaveScreenshot.ReadOriginalSidecar(path)));
                    return await _saveManager.OpenEditorDocumentAsync(data, image, name, active);
                });
            });
        }

        private async void StartEditorDraft(string source, Func<Func<bool>, Task<GameSaveSnapshot>> read)
        {
            var owner = LibraryLoading("打开存档", "正在读取并核对存档…", ShowEditorSources);
            bool Active() => OwnsLibraryPage(owner);
            try
            {
                bool hasSpace = await Task.Run(_saveManager.FirstFreeManualSlot) != 0;
                if (!Active())
                    return;
                if (!hasSpace)
                {
                    LibraryMessage("没有空位", "修改器只另存副本。请先备份并腾出一个普通手动存档位，再开始编辑。", ShowEditorSources);
                    return;
                }
                var snapshot = await read(Active);
                if (!Active())
                    return;
                _editor = new SaveEditor(this, snapshot, source, _progress, _partyResources, _saveManager);
                _editor.Show();
            }
            catch (Exception error)
            {
                if (!Active())
                    return;
                ClearSaveEditor();
                LibraryMessage("无法编辑存档", "请核对作品、格式和版本。\n" + error.GetBaseException().Message, ShowEditorSources);
            }
        }

    }
}
