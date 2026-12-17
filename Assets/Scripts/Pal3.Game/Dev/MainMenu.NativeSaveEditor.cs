// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Settings;
    using SimpleFileBrowser;
    using State;
    using TMPro;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.UI;

    public sealed partial class MainMenu
    {
        internal Func<double> EditorInputClock { get; set; } = () => Time.realtimeSinceStartupAsDouble;

        private SaveEditorDraft _editDraft;

        private GameSaveSnapshot Editing => _editDraft.Save;

        private readonly Stack<EditorPage> _editorPages = new();
        private int _editActor;
        private int _editSourcePage;
        private string _editSource;

        private void ClearSaveEditor()
        {
            _editDraft = null;
            _editorPages.Clear();
            _editRows.Clear();
        }

        private void OpenSaveEditor()
        {
            PlayNativeUiFeedbackSfx("wa006");
            _editSourcePage = 0;
            LoadEditorSources(opening: true);
        }

        private void ReturnFromEditor()
        {
            ClearSaveEditor();
            ShowNativeTitle();
        }

        private bool OwnsEditorPage(Transform owner) =>
            owner != null && IsOpen && owner == _nativeView?.Content;

        private Button BeginEditorSources()
        {
            var close = BeginSettingsFrame(ReturnFromEditor, false, "逆天改命");
            SettingsText("Motto", "天命可违，因果自负。", new Rect(184, 64, 465, 30), 19, new Color32(247, 210, 142, 255));
            return close;
        }

        private void ShowEditorSources() => LoadEditorSources(opening: false);

        private async void LoadEditorSources(bool opening)
        {
            ClearSaveEditor();
            var close = BeginEditorSources();
            var owner = _nativeView.Content;
            SettingsText("Scanning", "正在查找本地存档…", new Rect(52, 126, 420, 25));
            NativeComplete(close);
            // The viewport survives the transition from the scan to the list or error dialog.
            EditorInputGuard guard = null;
            if (opening)
            {
                guard = _nativeView.Viewport.gameObject.AddComponent<EditorInputGuard>();
                guard.BlockPage(this);
                Pal3.Instance.StartCoroutine(guard.ResumeInput(this));
            }
            try
            {
                int[] slots = await Task.Run(() => Enumerable.Range(0, SaveSlotStore.ManualSlotCount + 1)
                    .Where(_saveManager.SaveSlotExists).OrderByDescending(_saveManager.GetSaveSlotLastWriteTime).ToArray());
                if (!OwnsEditorPage(owner))
                    return;
                DrawEditorSources(slots);
            }
            catch (Exception error)
            {
                if (!OwnsEditorPage(owner))
                    return;
                NativeMessage("无法读取存档列表", error.GetBaseException().Message, ReturnFromEditor);
            }
            if (guard != null)
                guard.BlockPage(this);
        }

        private sealed class EditorInputGuard : MonoBehaviour
        {
            private CanvasGroup _page;
            private bool _focused = true;
            private bool _paused;
            private double? _lastSample;
            private double _remaining = 1.0;

            internal void BlockPage(MainMenu menu)
            {
                // Destroy is deferred. A scan can finish in the same frame as the guard.
                if (_remaining <= 0)
                    return;

                // Let the backdrop own pointer-down even if the release happens after unlock.
                _page = menu._nativeView.Content.gameObject.AddComponent<CanvasGroup>();
                _page.blocksRaycasts = false;
                menu._mainMenuCanvasGroup.interactable = false;
                menu._eventSystem.SetSelectedGameObject(null);
            }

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
                while (_page != null && menu.OwnsEditorPage(_page.transform))
                {
                    if (_focused && !_paused)
                    {
                        double now = menu.EditorInputClock();
                        _remaining -= now - (_lastSample ?? now);
                        _lastSample = now;
                        if (_remaining <= 0)
                        {
                            _page.blocksRaycasts = true;
                            Destroy(_page);
                            menu._mainMenuCanvasGroup.interactable = true;
                            menu._nativeView.RefreshNavigation();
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

                NativeConfirm("保存失败，全局设置保持原值。\n" + error.GetBaseException().Message,
                    "重试保存", ShowEditorSources, SaveAndReturn, "放弃修改", preferConfirm: false);
            }

            BeginSettingsFrame(SaveAndReturn, false, "全局设置");
            SettingsText("Scope hint", "适用于所有存档，返回时保存", new Rect(192, 66, 460, 24), 14, SettingsMuted);

            float y = 136;
            Rect AddRow(string title, string hint)
            {
                SettingsText(title + " label", title, new Rect(52, y, 510, 24));
                SettingsText(title + " hint", hint, new Rect(52, y + 28, 510, 24), 14, SettingsMuted);
                var bounds = new Rect(574, y + 4, 174, 42);
                SettingsFill(title + " separator", new Rect(52, y + 60, 696, 1), SettingsSeparator);
                y += 76;
                return bounds;
            }

            var first = SettingsToggleButton("开启战斗", AddRow("开启战斗", "关闭后秒杀接触到的敌人，战斗自动判胜（除必败战斗以外）"),
                () => combatEnabled, value => combatEnabled = value);
            SettingsCycleButton("游戏速度", AddRow("游戏速度", "点击切换游戏整体速度，默认 1 倍"),
                () => FormattableString.Invariant($"{speeds[speedIndex]:0.#} 倍"),
                () => speedIndex = (speedIndex + 1) % speeds.Count);
            SettingsToggleButton("随时存档", AddRow("随时存档", "开启后可在迷宫自由行动时手动存档，默认仅限存档点"),
                () => allowMazeSaving, value => allowMazeSaving = value);
            NativeComplete(first);
        }

        private void DrawEditorSources(int[] slots)
        {
            BeginEditorSources();
            SettingsButton("全局设置", new Rect(540, 55, 146, 40), ShowEditorGlobalSettings);
            const int pageSize = 5;
            int pages = Math.Max(1, (slots.Length + pageSize - 1) / pageSize);
            _editSourcePage = Math.Clamp(_editSourcePage, 0, pages - 1);
            void Turn(int delta)
            {
                _editSourcePage = (_editSourcePage + delta + pages) % pages;
                DrawEditorSources(slots);
            }
            SettingsText("Source count", $"本地存档  ·  {slots.Length}    按最近保存排序", new Rect(52, 126, 420, 25));
            SettingsText("Source hint", "选择存档后另存到空位，原档保留。", new Rect(52, 152, 420, 24), 14, SettingsMuted);
            Button external = SettingsButton("打开 .arc / .save 文件", new Rect(506, 131, 242, 44), PickEditorDocument);
            if (slots.Length == 0)
                SettingsText("No saves", "暂无本地存档，可从文件打开原版或复刻版存档。", new Rect(180, 300, 500, 32), 18);
            int row = 0;
            Button first = null;
            foreach (int slot in slots.Skip(_editSourcePage * pageSize).Take(pageSize))
            {
                int y = 188 + row++ * 58;
                string title = slot == 0 ? "自动存档" : $"存档 {slot:00}";
                Action select = null;
                var button = SettingsButton(title, new Rect(52, y, 696, 49), () => select());
                Pal3.Instance.StartCoroutine(FillEditorSlot(slot, title, button, action => select = action));
                first ??= button;
            }
            EditorPager(_editSourcePage, pages, Turn);
            NativeComplete(first ?? external);
        }

        private IEnumerator FillEditorSlot(int slot, string title, Button button, Action<Action> bind)
        {
            var owner = _nativeView.Content;
            var label = button.GetComponentInChildren<TextMeshProUGUI>();
            label.text = title + "      正在核对…";
            bool selected = false;
            bind(() =>
            {
                selected = true;
                ShowOriginalImportLoadingDialog("打开存档", "正在核对所选存档…", ShowEditorSources);
                owner = _nativeView.Content;
            });

            using var cancellation = new CancellationTokenSource();
            var read = _saveManager.ReadListCardAsync(slot, cancellation.Token, false);
            yield return new WaitUntil(() => read.IsCompleted || !OwnsEditorPage(owner));
            if (!OwnsEditorPage(owner))
            {
                cancellation.Cancel();
                yield break;
            }
            var card = _saveManager.ResolveListCard(slot, read.IsCompletedSuccessfully ? read.Result : SaveSlotStore.UnavailableListPreview, false);
            if (selected)
            {
                Open();
                yield break;
            }
            label.text = card.Readable
                ? $"{title}     {card.Location}     {card.Money:N0} 文     {card.Modified:yyyy/MM/dd HH:mm}{(card.RecoveredBackup ? " · 备份" : "")}"
                : title + "     无法读取，请检查作品和版本";
            bind(Open);

            void Open()
            {
                if (!card.Readable || card.CompletionSave)
                {
                    NativeMessage("无法编辑", card.CompletionSave ? "通关继承记录受保护。" : "存档损坏或版本不兼容。", ShowEditorSources);
                    return;
                }
                StartEditorDraft(title + (card.RecoveredBackup ? " 备份" : ""),
                    active => _saveManager.OpenEditorSlotAsync(slot, card.Revision.ForSelection(card.RecoveredBackup), active), selected);
            }
        }

        private void PickEditorDocument()
        {
            if (_openOriginalDocuments == null)
                PickLocalEditorFile();
            else
                ShowDocumentSources(OriginalDocumentKind.Save, PickLocalEditorFile, ShowEditorSources, bytes =>
                {
                    if (bytes.Archives != null)
                        NativeMessage("请选择一个存档", "修改器每次只能编辑一个文件。", ShowEditorSources);
                    else
                        StartEditorDraft(bytes.ArchiveName ?? "外部文件", active => _saveManager.OpenEditorDocumentAsync(bytes.Data, bytes.Screenshot, bytes.ArchiveName, active));
                });
        }

        private void PickLocalEditorFile()
        {
            if (FileBrowserIsBusy())
                return;
            _mainMenuCanvasGroup.interactable = false;
            _eventSystem.SetSelectedGameObject(null);
            FileBrowser.SetFilters(false, new FileBrowser.Filter("存档", ".arc", ".save"));
            if (!FileBrowser.ShowLoadDialog(paths =>
            {
                if (!Release())
                    return;
                string path = paths[0];
                string name = Path.GetFileName(path);
                StartEditorDraft(name, async active =>
                {
                    var (data, image) = await Task.Run(() => (SaveSlotStore.ReadBounded(path), SaveScreenshot.ReadOriginalSidecar(path)));
                    return await _saveManager.OpenEditorDocumentAsync(data, image, name, active);
                });
            }, () =>
            {
                if (Release())
                    ShowEditorSources();
            }, FileBrowser.PickMode.Files, title: "选择一个 .arc 或 .save 存档", loadButtonText: "编辑"))
            {
                Release();
                ShowEditorSources();
                return;
            }
            _releaseOriginalSaveReadMenu = fromBack =>
            {
                if (!fromBack || !FileBrowser.TryDismissNavigationPopup())
                    FileBrowser.HideDialog(invokeCancelCallback: true);
            };
            FileBrowser.FocusFileList("Tab / 肩键切换控件");

            bool Release()
            {
                _releaseOriginalSaveReadMenu = null;
                _mainMenuCanvasGroup.interactable = true;
                return IsOpen;
            }
        }

        private async void StartEditorDraft(string source, Func<Func<bool>, Task<GameSaveSnapshot>> read, bool waiting = false)
        {
            if (!waiting)
                ShowOriginalImportLoadingDialog("打开存档", "正在读取并核对存档…", ShowEditorSources);
            var owner = _nativeView.Content;
            bool Active() => OwnsEditorPage(owner);
            try
            {
                bool hasSpace = await Task.Run(_saveManager.FirstFreeManualSlot) != 0;
                if (!Active())
                    return;
                if (!hasSpace)
                {
                    NativeMessage("没有空位", "修改器只另存副本。请先备份并腾出一个普通手动存档位，再开始编辑。", ShowEditorSources);
                    return;
                }
                var snapshot = await read(Active);
                if (!Active())
                    return;
                _editDraft = new SaveEditorDraft(snapshot, _progress);
                _editSource = source;
                _editActor = Math.Clamp(Editing.Player, 0, 4);
                _editorPages.Clear();
                EditorPush("逆天改命", EditorHome);
            }
            catch (Exception error)
            {
                if (!Active())
                    return;
                ClearSaveEditor();
                NativeMessage("无法编辑存档", "请核对作品、格式和版本。\n" + error.GetBaseException().Message, ShowEditorSources);
            }
        }

        private void EditorBack()
        {
            if (_editorPages.Count > 1)
            {
                _editorPages.Pop();
                DrawEditor();
            }
            else if (_editDraft.Changes.Count == 0)
                ShowEditorSources();
            else
                NativeConfirm("放弃本次修改？原存档不会改变。", "放弃修改", DrawEditor, ShowEditorSources);
        }

        private async void ConfirmEditorCopy()
        {
            ShowOriginalImportLoadingDialog("查找空位", "正在核对可用存档位…", DrawEditor);
            var owner = _nativeView.Content;
            int slot;
            try
            {
                slot = await Task.Run(_saveManager.FirstFreeManualSlot);
            }
            catch (Exception error)
            {
                if (OwnsEditorPage(owner))
                    NativeMessage("无法查找空位", error.GetBaseException().Message, DrawEditor);
                return;
            }
            if (!OwnsEditorPage(owner))
                return;
            if (slot == 0)
            {
                NativeMessage("没有空位", "最后一个空位已被占用。草稿仍在，腾出空位后可重试。退出将丢弃草稿。", DrawEditor);
                return;
            }
            NativeConfirm($"将 {_editDraft.Changes.Count} 次修改另存至 {slot:00} 号位（.save）。\n保留原档，读取新档后生效。\n剧情道具和进度修改可能影响后续剧情。", "另存副本", DrawEditor, () => SaveEditorCopy(slot));
        }

        private async void SaveEditorCopy(int slot)
        {
            // Freeze the draft from confirmation until atomic publication finishes.
            NativeBegin(NativeMenuPage.Dialog, "正在另存副本", null, navigation: false);
            var owner = _nativeView.Content;
            NativePanel(new Rect(165, 168, 470, 264));
            NativeDialogBody($"正在保存到 {slot:00} 号位，请勿退出游戏。", new Rect(195, 195, 410, 95), 21);
            _nativeView.LoadingIndicator("EditorSaving", new Rect(195, 310, 410, 40), "正在校验并写入副本…");
            NativeComplete();
            _mainMenuCanvasGroup.interactable = false;
            bool Active() => OwnsEditorPage(owner);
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
                    NativeMessage("未保存", "存档位已变化或正在读档，请重试。", DrawEditor);
                    return;
                }
            }
            catch (Exception error)
            {
                if (Active())
                    NativeMessage("未保存", "请检查修改或存储空间。\n" + error.GetBaseException().Message, DrawEditor);
                return;
            }
            ClearSaveEditor();
            _nativeSelectedSaveSlot = slot;
            _nativeSaveGroup = slot / SaveSlotsPerGroup;
            NativeMessage("已另存副本", $"已保存到 {slot:00} 号位。请从「旧的回忆」载入新档。", ReturnFromEditor);
        }
    }
}
