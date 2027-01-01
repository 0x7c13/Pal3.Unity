// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using Rendering.Title;
    using State;
    using UI.Title;
    using UnityEngine;

    public sealed partial class MainMenu
    {
#if PAL3
        internal const bool Expansion = false;

#elif PAL3A
        internal const bool Expansion = true;

#endif
        private CreditsScreen _credits;
        private TitlePresenter _title;
        private TitleScreen _titleScreen;
        private ShushanBackdrop _titleBackdrop;
        private SaveManager.SaveSlotCardData _continueCard;
        private bool _introShown = Pal3.IsReloading;

        internal bool ReturningToTitle
        {
            get; set;
        }

        internal bool ReloadOnReturn => NeedsSettingsReload;

        internal TitleScreen ActiveTitle => _titleScreen;

        internal void AbortTitleReturn()
        {
            IsOpen = false;
            _menuInteractive = false;
            _isInInitView = false;
            _title = null;
            if (CloseServiceMenu(resume: false) == null)
                ClosePages();
        }

        internal void ShowTitle()
        {
            _settingsReturn = null;
            BeginPage();
            _title ??= new TitlePresenter(Expansion, !_introShown && !_titleView);
            _introShown = true;
            _titleScreen = TitleScreen.Create(_menuHost, _title, Expansion,
                UseTraditionalChinese, _inputManager,
                _gameSettings.InputPrompts, CanUseMenu, RunTitleAction);
            _ = ReadContinueAsync(_titleScreen, _titleScreen.destroyCancellationToken);
            if (ReturningToTitle || (!_title.Intro && _sceneManager.CollectionPending))
                Pal3.Instance.ShowStaticTitle(_titleScreen);
            else
                _titleScreen.ShowLandscape(ResizeTitleBackdrop);
        }

        internal RenderTexture ResizeTitleBackdrop(int width, int height)
        {
            try
            {
                if (_titleBackdrop == null)
                {
                    _titleBackdrop = new ShushanBackdrop();
                    _titleBackdrop.Load(_partyResources, _gameSettings);
                }
                return _titleBackdrop.Resize(width, height);
            }
            catch (Exception error)
            {
                _titleBackdrop?.Dispose();
                _titleBackdrop = null;
                Debug.LogWarning($"Title landscape unavailable: {error.Message}");
                return null;
            }
        }

        private void EndTitleSession()
        {
            ClosePages();
            // Back can arrive in MenuScreen.LateUpdate after the world camera check.
            _sceneManager.SetMenuCameraSuspended(false);
            _title = null;
        }

        private void CloseTitleScreen()
        {
            if (_titleScreen != null)
            {
                _titleScreen.Close();
                _titleScreen = null;
            }
            _titleBackdrop?.Dispose();
            _titleBackdrop = null;
            _continueCard = default;
        }

        private async Task ReadContinueAsync(TitleScreen owner, CancellationToken cancellation)
        {
            try
            {
                var (slot, recent) = await _saveManager.MostRecentSlotAsync(cancellation);
                if (owner == null || owner != _titleScreen || cancellation.IsCancellationRequested)
                    return;
                if (recent is { } preview)
                {
                    var card = _saveManager.ResolveListCard(slot, preview, inheritanceOnly: false);
                    if (card.Readable && !card.CompletionSave)
                    {
                        _continueCard = card;
                        string time = PlayTimeTracker.Format(card.PlayTimeSeconds, includeSeconds: false);
                        string index = SaveSlotStore.IsAutoSaveSlot(slot)
                            ? T("自动", "自動")
                            : slot.ToString("00");
                        owner.SetContinue($"{card.Location}  ·  {index}  ·  {time}");
                        return;
                    }
                }
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                return;
            }
            catch (Exception error)
            {
                Debug.LogWarning($"Continue preview unavailable: {error.Message}");
            }
            if (owner != null && owner == _titleScreen)
                owner.SetContinue(null);
        }

        private void RunTitleAction(TitleAction action)
        {
            if (_titleScreen == null || !_menuInteractive)
                return;
            UiSound.Play(action switch
            {
                TitleAction.Continue or TitleAction.NewGame => UiCue.Confirm,
                TitleAction.Back => UiCue.Back,
                _ => UiCue.Open
            });
            switch (action)
            {
                case TitleAction.Continue:
                    if (_continueCard.Readable)
                        LoadSlot(_continueCard.Slot, _continueCard.Revision.ForSelection(_continueCard.RecoveredBackup),
                            _titleScreen.CurrentMouseClick);
                    break;
                case TitleAction.NewGame:
                    NewGame();
                    break;
                case TitleAction.Load:
                    ShowLoadPage();
                    break;
                case TitleAction.Gallery:
                    Gallery.ShowVideos();
                    break;
#if PAL3
                case TitleAction.Replay:
                    ShowTitleReplays();
                    break;
#elif PAL3A
                case TitleAction.Artbook:
                    Gallery.ShowArtbook();
                    break;
#endif
                case TitleAction.Settings:
                    ShowSettings();
                    break;
                case TitleAction.Quit:
                    ConfirmQuit();
                    break;
                case TitleAction.Credits:
                    BeginPage();
                    _credits = CreditsScreen.Create(_menuHost, _inputManager, _gameSettings.InputPrompts,
                        Expansion, UseTraditionalChinese, CanUseMenu, ShowTitle, OpenSaveEditor);
                    break;
            }
        }
    }
}
