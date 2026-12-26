// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using Constants;
    using Rendering.Title;
    using State;
    using UI.NativeMenus;
    using UI.Title;
    using UnityEngine;

    public sealed partial class MainMenu
    {
#if PAL3
        private const bool Expansion = false;

#elif PAL3A
        private const bool Expansion = true;

#endif
        // Single rollback boundary. All callers (boot, script, game over and subpages) use it.
        private static readonly bool UseClassicTitle =
            Array.Exists(Environment.GetCommandLineArgs(), arg => arg == "-classic-title");

        private TitlePresenter _title;
        private TitleScreen _titleScreen;
        private ShushanBackdrop _titleBackdrop;
        private SaveManager.SaveSlotCardData _continueCard;
        private bool _titleUnavailable;
        private bool _introShown = Pal3.IsReloading;

        private bool UseTraditionalChinese => _settingsInitialLanguage == Language.TraditionalChinese;

        private string T(string zh, string tw) => UseTraditionalChinese ? tw : zh;

        private bool CanUseToolkitMenu() => _mainMenuCanvasGroup.interactable && IsOpen &&
            _originalSaveCancelFrame != Time.frameCount &&
            !_gameStateManager.IsDebugging && _gameStateManager.GetCurrentState() == GameState.UI;

        private void ShowNativeTitle()
        {
            CloseSaves();
            CloseTitleScreen();
            _nativeSettingsReturn = null;
            if (UseClassicTitle || _titleUnavailable)
            {
                ShowClassicTitle();
                return;
            }

            BeginToolkitPage(NativeMenuPage.Title);
            try
            {
                _title ??= new TitlePresenter(Expansion, CanQuitGame, !_introShown && !_nativeTitleView);
                _introShown = true;
                _titleScreen = TitleScreen.Create(_mainMenuCanvasGroup.transform, _title, Expansion,
                    UseTraditionalChinese, _inputManager,
                    _gameSettings.InputPrompts, CanUseToolkitMenu, RunTitleAction);
                _ = ReadContinueAsync(_titleScreen, _titleScreen.destroyCancellationToken);
                _titleBackdrop = new ShushanBackdrop();
                _titleBackdrop.Load(_partyResources, _gameSettings);
                _titleScreen.ShowLandscape(ResizeTitleBackdrop);
            }
            catch (Exception error)
            {
                FallBackToClassicTitle(error);
            }
        }

        // A resize can also run long after startup, e.g. after resuming on a phone.
        private RenderTexture ResizeTitleBackdrop(int width, int height)
        {
            try
            {
                return _titleBackdrop.Resize(width, height);
            }
            catch (Exception error)
            {
                FallBackToClassicTitle(error);
                return null;
            }
        }

        private void FallBackToClassicTitle(Exception error)
        {
            Debug.LogWarning($"Cannot display Shushan title. Falling back to the classic menu. {error}");
            _titleUnavailable = true;
            CloseTitleScreen();
            ShowClassicTitle();
        }

        private void EndTitleSession()
        {
            CloseSaves();
            CloseTitleScreen();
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
                var (slot, recent) = await _saveManager.MostRecentSlotAsync(cancellation, RecentSlotPolicy.Continue);
                if (owner == null || owner != _titleScreen || cancellation.IsCancellationRequested)
                    return;
                if (recent is { } preview && preview.Revision.CanVerify)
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
            if (_titleScreen == null || !_mainMenuCanvasGroup.interactable)
                return;
            if (action != TitleAction.SaveEditor)
                PlayNativeUiFeedbackSfx(NativeSfxOk);
            switch (action)
            {
                case TitleAction.Continue:
                    if (_continueCard.Readable)
                        LoadSlot(_continueCard.Slot, _continueCard.Revision.ForSelection(_continueCard.RecoveredBackup),
                            _titleScreen.CurrentMouseClick);
                    break;
                case TitleAction.NewGame:
                    NativeNewGame();
                    break;
                case TitleAction.Load:
                    SetupLoadMenuButtons();
                    break;
                case TitleAction.Gallery:
                    ShowNativeGallery();
                    break;
#if PAL3
                case TitleAction.Replay:
                    ShowNativeTitleReplays();
                    break;
                case TitleAction.Credits:
                    ShowNativeCredits();
                    break;
#elif PAL3A
                case TitleAction.Artbook:
                    ShowNativeArtbook();
                    break;
#endif
                case TitleAction.Settings:
                    ShowNativeSettings();
                    break;
                case TitleAction.Quit:
                    NativeQuit();
                    break;
                case TitleAction.SaveEditor:
                    OpenSaveEditor();
                    break;
            }
        }
    }
}
