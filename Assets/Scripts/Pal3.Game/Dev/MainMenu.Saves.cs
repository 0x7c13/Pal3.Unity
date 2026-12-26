// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Core.Command.SceCommands;
    using Command.Extensions;
    using State;
    using UI.NativeMenus;
    using UI.Saves;
    using UnityEngine;

    public sealed partial class MainMenu
    {
        private SaveScreen _saves;

        private void CloseSaves()
        {
            if (_saves != null)
                _saves.Close();
            _saves = null;
        }

        private void OpenSaves(SavePage page, string notice = null, bool automatic = false)
        {
            CloseSettings();
            CloseTitleScreen();
            // Reopening a paused menu after saving need not render the same world again.
            var currentView = !_isInInitView ? _saves?.TakeCurrentView() : null;
            CloseSaves();
            BeginToolkitPage(page == SavePage.Save ? NativeMenuPage.Save : NativeMenuPage.Load);
            var browser = new SaveBrowser(page, !_isInInitView && _saveManager.CanSave(), CanQuitGame, Expansion,
                UseTraditionalChinese, _isInInitView ? null : CurrentProgress(),
                fromSettings: _settingsSaveBrowser);
            if (automatic)
                browser.SelectFilter(SaveBrowser.AutomaticFilter);
            var cards = new Dictionary<int, SaveManager.SaveSlotCardData>();
            _saves = SaveScreen.Create(_mainMenuCanvasGroup.transform, browser, _inputManager,
                _gameSettings.InputPrompts, CanUseToolkitMenu, SaveScreenshot.Decode,
                currentView, () => SaveScreenshot.CurrentView(UnityEngine.Camera.main),
                owner => _ = PopulateSavesAsync(owner, cards, owner.destroyCancellationToken),
                (action, slot) => RunSaveAction(action, slot, cards));
            if (notice != null)
                _saves.Notify(notice);
        }

        private SaveEntry CurrentProgress()
        {
            var (city, scene) = _sceneManager.CurrentSceneAddress;
            int actor = TryGetNativeService<GamePlay.PlayerActorManager>()?.GetPlayerActorId() ?? -1;
            string name = _progress.GetName(actor);
            return new SaveEntry
            {
                Location = SaveManager.GetSaveLocation(city, scene),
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
                int[] slots = Enumerable.Range(1, SaveSlotStore.ManualSlotCount).Concat(SaveSlotStore.AutoSaveSlots).ToArray();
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
                    if (!card.Revision.CanVerify)
                    {
                        protectedSlots = true;
                        continue;
                    }
                    if (card.CompletionSave)
                        continue;
                    bool manual = SaveManager.IsManualSaveSlot(slot);
                    if (!card.Revision.Occupied)
                    {
                        if (manual && empty == 0)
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
                        Writable = manual,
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
            if (_saves == null || !_mainMenuCanvasGroup.interactable)
                return;
            switch (action)
            {
                case SaveAction.Back:
                    CloseSaves();
                    NativeSystemBack();
                    break;
                case SaveAction.Settings:
                    ShowSettingsFromSavePage(() => OpenSaves(SavePage.System));
                    break;
                case SaveAction.ReturnTitle:
                    _gameSettings.SaveSettings();
                    Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
                    break;
                case SaveAction.Quit:
                    QuitGame();
                    break;
                case SaveAction.Import:
                    _nativePage = NativeMenuPage.Load;
#if PAL3A
                    _nativeCurrentSaveMode = NativeSaveMode.Load;
#endif
                    ShowOriginalSavePicker();
                    break;
#if PAL3A
                case SaveAction.ImportCompletion:
                    _nativeCurrentSaveMode = NativeSaveMode.Load;
                    ShowOriginalCompletionPicker();
                    break;
                case SaveAction.Delete:
                    ShowNativeSaveSlots(NativeSaveMode.Delete);
                    break;
#endif
                case SaveAction.Read:
                    var source = cards[slot];
                    LoadSlot(slot, source.Revision.ForSelection(source.RecoveredBackup), _saves.CurrentMouseClick);
                    break;
                case SaveAction.Create:
                case SaveAction.Replace:
                    var target = cards[slot];
                    bool replace = action == SaveAction.Replace;
                    if (_isInInitView || target.Revision.Occupied != replace || !target.Revision.CanVerify ||
                        replace && (!target.Readable || target.CompletionSave))
                        return;
                    if (_saveManager.SaveGameStateToSlot(slot, target.Revision.ForSelection(target.RecoveredBackup), out bool changed, _saves.CurrentView))
                    {
                        PlayNativeUiFeedbackSfx(NativeSfxSave);
                        OpenSaves(_settingsSaveBrowser ? SavePage.Save : SavePage.Archive,
                            T($"已保存至 {slot:00} 号存档", $"已保存至 {slot:00} 號存檔"));
                    }
                    else
                    {
                        OpenSaves(SavePage.Save, changed ? SaveChangedMessage : T("无法保存当前进度", "無法保存目前進度"));
                    }
                    break;
            }
        }
    }
}
