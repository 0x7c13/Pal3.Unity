// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Core.Command.SceCommands;
    using Engine.Services;
    using State;
    using UI.Party;
    using UI.Saves;
    using UI.Toolkit;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.UIElements;

    public sealed partial class MainMenu
    {
        private SaveScreen _saves;

        private void CloseSaves()
        {
            if (_saves != null)
                _saves.Close();
            _saves = null;
        }

        private void ShowLoadPage() => OpenSaves(SavePage.Load);

        private void OpenSaves(SavePage page, string notice = null, int filter = 0, int? initialSlot = null)
        {
            // Reopening a paused menu after saving need not render the same world again.
            var currentView = !_isInInitView ? _saves?.TakeCurrentView() : null;
            // Reuse the paused scene for browsing. CaptureSave renders full resolution on commit.
            var preview = page == SavePage.System && currentView == null && !_isInInitView
                ? _party?.TakeBackdrop() ?? _saves?.TakeBackdrop() : null;
            BeginPage();
            var browser = new SaveBrowser(page, !_isInInitView && _saveManager.CanSave(), CanQuitGame, Expansion,
                UseTraditionalChinese, _isInInitView ? null : CurrentProgress(),
                fromSettings: _settingsSaveBrowser)
            {
                InitialSlot = initialSlot
            };
            if (filter != 0)
                browser.SelectFilter(filter);
            var cards = new Dictionary<int, SaveManager.SaveSlotCardData>();
            PartyMenu navigation = null;
            if (browser.HasSystemPage && HasToolbarSession && _teamManager.GetActorsInMenuOrder().Count > 0)
            {
                navigation = new PartyMenu { Rose = Expansion };
                BindPartyTabs(navigation);
            }
            _saves = SaveScreen.Create(_menuHost, browser, navigation, _inputManager,
                _gameSettings.InputPrompts, CanUseMenu, SaveScreenshot.Decode,
                currentView ?? preview, preview != null, downsample => SaveScreenshot.CurrentView(Pal3.WorldCamera, downsample),
                owner => _ = PopulateSavesAsync(owner, cards, owner.destroyCancellationToken),
                (action, slot) => RunSaveAction(action, slot, cards));
            if (notice != null)
                _saves.Notify(notice);
        }

        private SaveEntry CurrentProgress()
        {
            var (city, scene) = _sceneManager.CurrentSceneAddress;
            int actor = ServiceLocator.GetExisting<GamePlay.PlayerActorManager>()?.GetPlayerActorId() ?? -1;
            string name = _progress.GetName(actor);
            return new SaveEntry
            {
                Location = SceneDisplayName.Get(city, scene),
                Leader = name,
                Level = string.IsNullOrEmpty(name) ? null : _progress.GetLevel(actor),
                Money = _inventory.GetTotalMoney(),
                Seconds = _saveManager.PlayTimeSeconds,
                Date = DateTime.Now
            };
        }

        private async Task PopulateSavesAsync(SaveScreen owner, Dictionary<int, SaveManager.SaveSlotCardData> cards,
            CancellationToken cancellation)
        {
            try
            {
                int[] slots = SaveSlotStore.ManualSlots.Concat(SaveSlotStore.AutoSaveSlots).ToArray();
                // SaveManager bounds worker concurrency. Publish a single sorted list, never move rows under a finger.
                var previews = await Task.WhenAll(slots.Select(slot => _saveManager.ReadListCardAsync(slot, cancellation, false)));
                if (owner == null || owner != _saves || cancellation.IsCancellationRequested)
                    return;

                var entries = new List<SaveEntry>();
                int empty = 0;
                bool protectedSlots = false;
                for (int i = 0; i < slots.Length; i++)
                {
                    int slot = slots[i];
                    var card = _saveManager.ResolveListCard(slot, previews[i], false);
                    if (card.CompletionSave)
                        continue;
                    if (!card.Revision.Occupied)
                    {
                        if (card.CanSaveManual && empty == 0)
                        {
                            empty = slot;
                            cards.Add(slot, card);
                        }
                        continue;
                    }
                    if (!card.Readable)
                    {
                        protectedSlots = true;
                        continue;
                    }
                    cards.Add(slot, card);
                    entries.Add(new SaveEntry
                    {
                        Slot = slot,
                        Automatic = Array.IndexOf(SaveSlotStore.AutoSaveSlots, slot) + 1,
                        Backup = card.RecoveredBackup,
                        Writable = card.CanSaveManual,
                        Location = card.Location,
                        Leader = _progress.GetName(card.LeaderActorId),
                        Level = card.LeaderLevel,
                        Money = card.Money,
                        Date = card.Modified.ToLocalTime(),
                        Seconds = card.PlayTimeSeconds,
                        Picture = card.Screenshot,
                        ReadPreview = token => _saveManager.ReadDisplayPreviewAsync(card, token)
                    });
                }
                owner.Populate(entries, empty, protectedSlots: protectedSlots);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
            }
            catch (Exception error)
            {
                Debug.LogWarning($"Cannot list saves: {error}");
                if (owner != null && owner == _saves)
                    owner.Populate(Array.Empty<SaveEntry>(), 0, failed: true);
            }
        }

        private string SaveChangedMessage => T("存档已变化，请重新选择", "存檔已變更，請重新選擇");

        private void RunSaveAction(SaveAction action, int slot, Dictionary<int, SaveManager.SaveSlotCardData> cards)
        {
            if (_saves == null || !_menuInteractive)
                return;
            switch (action)
            {
                case SaveAction.Back:
                    SystemBack();
                    break;
                case SaveAction.Settings:
                    ShowSettingsFromSavePage(() =>
                    {
                        OpenSaves(SavePage.System);
                        _saves.FocusAction(SaveAction.Settings);
                    });
                    break;
                case SaveAction.ReturnTitle:
                    SaveSettingsOnClose();
                    Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
                    break;
                case SaveAction.Quit:
                    QuitGame();
                    break;
                case SaveAction.Import:
                    ShowOriginalSavePicker();
                    break;
#if PAL3A
                case SaveAction.ImportCompletion:
                    ShowOriginalCompletionPicker(fromInheritance: false);
                    break;
#endif
                case SaveAction.Delete:
                    _deleteReturn = (_saves.ActiveFilter, slot);
                    ShowDeleteSlots();
                    break;
                case SaveAction.Read:
                    var source = cards[slot];
                    LoadSlot(slot, source.Revision.ForSelection(source.RecoveredBackup), _saves.CurrentMouseClick);
                    break;
                case SaveAction.Create:
                case SaveAction.Replace:
                    if (!cards.TryGetValue(slot, out var target))
                        return;
                    bool replace = action == SaveAction.Replace;
                    if (_isInInitView || target.Revision.Occupied != replace || !target.CanSaveManual)
                        return;
                    WithSlotProgress(true, () => WriteSlot(slot, target.Revision.ForSelection(target.RecoveredBackup)));
                    break;
            }
        }

        private void WriteSlot(int slot, SaveSlotStore.SlotRevision revision)
        {
            if (_saveManager.SaveGameStateToSlot(slot, revision, out bool changed, _saves.CurrentView))
            {
                PlayUiFeedbackSfx(SfxSave);
                OpenSaves(SavePage.System,
                    T($"已保存至 {slot:00} 号存档", $"已保存至 {slot:00} 號存檔"));
            }
            else
            {
                OpenSaves(SavePage.System, changed ? SaveChangedMessage : T("无法保存当前进度", "無法保存目前進度"));
            }
        }

        private VisualOverlay _slotProgress;

        private void WithSlotProgress(bool saving, Action operation)
        {
            if (_slotProgress != null)
                return;
            MenuScreen owner = _saves != null ? _saves : _titleScreen;
            Pal3.Instance.StartCoroutine(ShowSlotProgress(owner, saving, operation));
        }

        private IEnumerator ShowSlotProgress(MenuScreen owner, bool saving, Action operation)
        {
            // The menu closes once a load is validated. Keep the veil until scene restoration finishes.
            var overlay = _slotProgress = VisualOverlay.Create(_menuHost, "SlotProgress", 50);
            try
            {
                overlay.Root.pickingMode = PickingMode.Position;
                overlay.Root.style.backgroundColor = (Color)(Expansion
                    ? new Color32(33, 14, 31, 238) : new Color32(7, 21, 36, 238));
                string text = saving ? T("正在保存进度…", "正在儲存進度…") : T("正在读取存档…", "正在讀取存檔…");
                var caption = MenuPage.Add(overlay.Root, new GameLabel(text), default, "word");
                caption.style.color = (Color)new Color32(255, 224, 161, 255);
                caption.style.unityTextAlign = TextAnchor.MiddleCenter;
                overlay.Layout = area =>
                {
                    caption.style.fontSize = Mathf.Min(area.width / 28, area.height / 30);
                    MenuScreen.Place(caption, area.x, area.y, area.width, area.height);
                };
                overlay.Resize();
                // Input can arrive after panel layout. Present a complete frame before synchronous I/O.
                yield return null;
                yield return null;
                if (owner == null || !owner.isActiveAndEnabled || !_menuInteractive || !IsOpen)
                    yield break;
                operation();
                while (overlay != null && _saveManager.IsRestoring)
                    yield return null;
            }
            finally
            {
                if (overlay != null)
                    overlay.Close();
                _slotProgress = null;
            }
        }

        private bool CheckLoadLocation()
        {
            if (_saveManager.CanLoadFromCurrentLocation)
                return true;
            string message = T("当前场景无法读取存档", "目前場景無法讀取存檔");
            if (_saves != null)
                _saves.Notify(message);
            else
                Pal3.Instance.Execute(new UIDisplayNoteCommand(message));
            return false;
        }

        private void LoadSlot(int slot, SaveSlotStore.SlotRevision revision,
            (Mouse Device, Vector2 Position, double Time)? mouseClick)
        {
            if (!CheckLoadLocation())
                return;
            WithSlotProgress(false, () => RestoreSlot(slot, revision, mouseClick));
        }

        private void RestoreSlot(int slot, SaveSlotStore.SlotRevision revision,
            (Mouse Device, Vector2 Position, double Time)? mouseClick)
        {
            if (_saveManager.TryLoadSlot(slot, revision, HideMenu, out bool slotChanged))
            {
                if (mouseClick is { } click)
                    ServiceLocator.GetExisting<GamePlay.PlayerGamePlayManager>()?.RememberLoadClick(click.Device, click.Position, click.Time);
                PlayUiFeedbackSfx(SfxLoad);
                return;
            }

            string message = slotChanged ? SaveChangedMessage : T("存档文件不存在或读取失败", "存檔不存在或讀取失敗");
            OpenSaves(SavePage.Load, message, _saves?.ActiveFilter ?? 0, slot);
        }
    }
}
