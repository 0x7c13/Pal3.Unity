// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Command.Extensions;
    using Engine.Services;
    using GameSystems.WorldMap;
    using Script;
    using Script.Waiter;
    using State;
    using UnityEngine;
    using UI.NativeMenus;

    public sealed partial class MainMenu
    {
        internal void OpenSwordTravel()
        {
            var map = ServiceLocator.Instance.Get<WorldMapManager>();
            if (!map.CanTravelFromCurrentScene())
                return;
            CloseServiceMenu();
            HideMenu();
            if (_gameStateManager.TryGoToState(GameState.Gameplay))
                map.TryOpenForPlayer();
        }

        private Action _pageBack;
        private Action _serviceClosed;
        private readonly Guid _serviceStateLock = Guid.NewGuid();
        private bool _nativeSystemMenu;
        private bool _previousNativeSavePermission;
        private bool _nativePartySession;
        private WaitUntilCanceled _serviceWaiter;
        private GameState _serviceReturnState;
        private WaitUntilCanceled _talkWaiter;
        private PalScriptRunner _talkCallback;

        internal bool IsServiceMenuOpen => _serviceWaiter != null;

#if PAL3
        internal bool IsPawnshopOpen => IsServiceMenuOpen && _nativeServicePage == NativeMenuPage.Pawnshop;
#endif

        internal bool HasNativeToolbarSession => !IsServiceMenuOpen || _nativePartySession;

        internal bool TryOpenServiceMenu(Action render) => TryOpenServiceMenu(render, waitForScript: true);

        internal bool TryOpenServiceMenu(Action render, bool waitForScript, NativeMenuPage page = NativeMenuPage.Dialog, Action onClosed = null)
        {
            GameState previous = _gameStateManager.GetCurrentState();
            if (IsOpen || _talkWaiter != null || previous is not (GameState.Gameplay or GameState.Cutscene) ||
                !_gameStateManager.TryGoToState(GameState.UI))
            {
                return false;
            }

            _serviceReturnState = waitForScript ? previous : GameState.Gameplay;
            _gameStateManager.AddGamePlayStateLocker(_serviceStateLock);
            _serviceWaiter = new WaitUntilCanceled();
            _serviceClosed = onClosed;
            if (waitForScript)
                Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(_serviceWaiter, interruptsGroup: true));
            _mainMenuCanvasGroup.alpha = 1f;
            _mainMenuCanvasGroup.blocksRaycasts = true;
            _mainMenuCanvasGroup.interactable = true;
            try
            {
                ResetNativeTradeScrollState();
                _nativeServicePage = page;
                // Own music for the whole service, not individual buy/sell/checkout pages.
                if (page is NativeMenuPage.Trade or NativeMenuPage.Pawnshop)
                {
                    IDisposable music = TryGetNativeService<Audio.AudioManager>()?.BeginTradeMusic();
                    if (music != null)
                        _serviceClosed += music.Dispose;
                }
                render();
                // Gameplay interaction and UI submit share the gamepad confirm button.
                GameObject selection = _eventSystem.currentSelectedGameObject;
                _eventSystem.SetSelectedGameObject(null);
                Pal3.Instance.StartCoroutine(FocusNewServiceMenu(_serviceWaiter, selection));
                return true;
            }
            catch
            {
                CloseServiceMenu();
                throw;
            }
        }

        internal bool TryOpenSavingPointMenu()
        {
            if (_isInInitView || IsOpen || _saveManager.IsTitleReplayActive ||
                _gameStateManager.GetCurrentState() != GameState.Gameplay)
                return false;
            OpenNativeSystemMenu();
            return _nativeSystemMenu && IsServiceMenuOpen;
        }

        internal void OpenNativeSystemMenu()
        {
            if (_isInInitView)
                return;

            if (IsOpen)
            {
                HideMenu();
                if (_gameStateManager.GetCurrentState() == GameState.UI)
                    _gameStateManager.TryGoToState(GameState.Cutscene);
            }
            TryOpenServiceMenu(() =>
            {
                _nativeSystemMenu = true;
                _previousNativeSavePermission = _saveManager.NativeSystemSaveEnabled;
                _saveManager.NativeSystemSaveEnabled = true;
                ShowNativeSystem();
            }, waitForScript: false);
        }

        private void RestoreNativeSavePermission()
        {
            if (!_nativeSystemMenu)
                return;
            _saveManager.NativeSystemSaveEnabled = _previousNativeSavePermission;
            _nativeSystemMenu = false;
        }

        private IEnumerator FocusNewServiceMenu(WaitUntilCanceled waiter, GameObject selection)
        {
            yield return null;
            if (ReferenceEquals(_serviceWaiter, waiter) && _eventSystem.currentSelectedGameObject == null &&
                selection != null && selection.activeInHierarchy)
            {
                _eventSystem.SetSelectedGameObject(selection);
            }
        }

        internal WaitUntilCanceled CloseServiceMenu(bool keepWaiting = false, bool resume = true)
        {
            CancelNativeMedicinePresentation();
            WaitUntilCanceled waiter = _serviceWaiter;
            if (waiter == null)
                return null;

            _releaseOriginalSaveReadMenu?.Invoke(false);
            CancelNativeGallerySession();
            ResetNativeTradeScrollState();
            _nativeSettingsReturn = null;
            _settingsSaveBrowser = false;
            _serviceWaiter = null;
            _nativePartySession = false;
            _gameStateManager.RemoveGamePlayStateLocker(_serviceStateLock);
            RestoreNativeSavePermission();
            _settingsReadReturn = null;
            EndTitleSession();
            RestoreNativeTitleState();
            _nativeView?.Hide();
            _pageBack = null;
            _gameSettings.SaveSettings();
            _mainMenuCanvasGroup.alpha = 0f;
            _mainMenuCanvasGroup.blocksRaycasts = false;
            _mainMenuCanvasGroup.interactable = false;

            if (!keepWaiting)
                waiter.CancelWait();

            if (_gameStateManager.GetCurrentState() == GameState.UI &&
                (!resume || !_gameStateManager.TryGoToState(_serviceReturnState)))
            {
                _gameStateManager.TryGoToState(GameState.Cutscene);
            }

            ReleaseServicePresentation();
            return waiter;
        }

        private void ReleaseServicePresentation()
        {
            Action closed = _serviceClosed;
            _serviceClosed = null;
            closed?.Invoke();
        }

        internal void TalkToServiceNpc(uint scriptId)
        {
            WaitUntilCanceled waiter = CloseServiceMenu(keepWaiting: true, resume: false);
            if (waiter == null)
                return;

            _talkWaiter = waiter;
            Pal3.Instance.StartCoroutine(TalkAndResume(scriptId, waiter));
        }

        private IEnumerator TalkAndResume(uint scriptId, WaitUntilCanceled waiter)
        {
            if (!ReferenceEquals(_talkWaiter, waiter))
                yield break;

            try
            {
                if (_scriptManager.TryAddScript(scriptId, false, out _talkCallback))
                {
                    using var completion = new WaitUntilScriptFinished(_talkCallback);
                    yield return completion;
                }
            }
            finally
            {
                if (ReferenceEquals(_talkWaiter, waiter))
                {
                    ClearServiceTalk();
                    if (_gameStateManager.GetCurrentState() == GameState.Cutscene)
                        _gameStateManager.TryGoToState(GameState.Gameplay);
                }
            }
        }

        private void ClearServiceTalk()
        {
            _talkWaiter?.CancelWait();
            _talkWaiter = null;
            _talkCallback = null;
        }

        internal void RenderServiceText(string title, string text, Action back, int page = 0) =>
            NativeRenderServiceText(title, text, back, page);

        internal void RenderServicePage(string title, string description, Action back,
            IEnumerable<(string Text, Action Select)> rows) => NativeRenderServicePage(title, description, back, rows);

        public void Execute(SceneLeavingCurrentSceneNotification command)
        {
            CancelNativeMedicinePresentation();
#if PAL3A
            _sceneManager.GetCurrentScene()?.CancelNativePaperweightSelection();
            CancelNativePaperweightMenuSelection();
#endif
            if (_sceneManager.IsDisposing)
                return;

            if (CloseServiceMenu(keepWaiting: true, resume: false) is { } menuWaiter)
            {
                try
                {
                    _scriptManager.CancelServiceScripts(menuWaiter);
                }
                finally
                {
                    menuWaiter.CancelWait();
                }
            }
            else if (IsOpen && !_isInInitView)
            {
                HideMenu();
                if (_gameStateManager.GetCurrentState() == GameState.UI)
                    _gameStateManager.TryGoToState(GameState.Cutscene);
            }

            if (_talkWaiter != null && !_scriptManager.IsExecutingSceneLoad(_talkCallback))
            {
                try
                {
                    _scriptManager.CancelServiceScripts(_talkWaiter, _talkCallback);
                }
                finally
                {
                    ClearServiceTalk();
                }
            }
        }
    }
}
