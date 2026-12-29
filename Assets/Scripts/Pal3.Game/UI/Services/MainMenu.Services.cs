// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Collections;
    using Command.Extensions;
    using Engine.Services;
    using GameSystems.WorldMap;
    using Script;
    using Script.Waiter;
    using State;

    public sealed partial class MainMenu
    {
        private Action _serviceClosed;
        private readonly Guid _serviceStateLock = Guid.NewGuid();
        private bool _systemMenu;
        private bool _previousSavePermission;
        private bool _partySession;
        private WaitUntilCanceled _serviceWaiter;
        private GameState _serviceReturnState;
        private WaitUntilCanceled _talkWaiter;
        private PalScriptRunner _talkCallback;

        private bool TryOpenSwordTravel()
        {
            var map = ServiceLocator.Instance.Get<WorldMapManager>();
            if (!map.CanShowFlightShortcut || !_gameStateManager.CanResumeGameplay(_serviceStateLock))
                return false;
            HideMenu();
            return _gameStateManager.TryGoToState(GameState.Gameplay) && map.TryOpenForPlayer();
        }

        internal bool IsServiceMenuOpen => _serviceWaiter != null;

#if PAL3
        internal bool IsPawnshopOpen => IsServiceMenuOpen && _serviceSection == MenuSection.Pawnshop;
#endif

        internal bool HasToolbarSession => !IsServiceMenuOpen || _partySession;

        internal bool TryOpenServiceMenu(Action render) => TryOpenServiceMenu(render, waitForScript: true);

        internal bool TryOpenServiceMenu(Action render, bool waitForScript, MenuSection page = MenuSection.Dialog, Action onClosed = null)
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
            IsOpen = true;
            _menuInteractive = true;
            try
            {
                _serviceSection = page;
                // Own music for the whole service, not individual buy/sell/checkout pages.
                if (page is MenuSection.Trade or MenuSection.Pawnshop)
                {
                    IDisposable music = ServiceLocator.GetExisting<Audio.AudioManager>()?.BeginTradeMusic();
                    if (music != null)
                        _serviceClosed += music.Dispose;
                }
                render();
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
            OpenSystemMenu();
            return _systemMenu && IsServiceMenuOpen;
        }

        internal void OpenSystemMenu()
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
                _systemMenu = true;
                _previousSavePermission = _saveManager.SystemMenuAllowsSave;
                _saveManager.SystemMenuAllowsSave = true;
                ShowSystem();
            }, waitForScript: false);
        }

        private void RestoreSavePermission()
        {
            if (!_systemMenu)
                return;
            _saveManager.SystemMenuAllowsSave = _previousSavePermission;
            _systemMenu = false;
        }

        internal WaitUntilCanceled CloseServiceMenu(bool keepWaiting = false, bool resume = true)
        {
            CancelMedicinePresentation();
            WaitUntilCanceled waiter = _serviceWaiter;
            if (waiter == null)
                return null;

            _releaseDocumentPicker?.Invoke(false);
            _gallery?.Cancel();
            _settingsReturn = null;
            _settingsSaveBrowser = false;
            _serviceWaiter = null;
            _partySession = false;
            _gameStateManager.RemoveGamePlayStateLocker(_serviceStateLock);
            RestoreSavePermission();
            EndTitleSession();
            RestoreTitleState();
            SaveSettingsOnClose();
            IsOpen = false;
            _menuInteractive = false;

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

        public void Execute(SceneLeavingCurrentSceneNotification command)
        {
            CancelMedicinePresentation();
#if PAL3A
            _sceneManager.GetCurrentScene()?.CancelNativePaperweightSelection();
            CancelPaperweightMenuSelection();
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
