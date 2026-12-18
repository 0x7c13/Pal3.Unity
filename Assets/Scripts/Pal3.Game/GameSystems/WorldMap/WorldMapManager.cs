// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.WorldMap
{
    using System;
    using System.Collections.Generic;
    using Audio;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.Utilities;
    using Data;
    using Engine.Services;
    using GamePlay;
    using Input;
    using Script;
    using Scene;
    using State;
    using TMPro;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;

    public sealed class WorldMapManager : IDisposable,
        ICommandExecutor<WorldMapEnableRegionCommand>,
        ICommandExecutor<ResetGameStateCommand>,
        ICommandExecutor<GameSwitchToMainMenuCommand>,
        ICommandExecutor<SceneLeavingCurrentSceneNotification>,
        ICommandExecutor<ToggleWorldMapRequest>,
        ICommandExecutor<ActiveInputDeviceChangedNotification>
    {
        private readonly EventSystem _eventSystem;
        private readonly GameStateManager _gameStateManager;
        private readonly InputManager _inputManager;
        private readonly PlayerInputActions _playerInputActions;
        private readonly ScriptManager _scriptManager;
        private readonly SceneManager _sceneManager;
        private readonly GameResourceProvider _resources;
        private readonly TMP_FontAsset _font;
        private readonly Guid _stateLockerGuid = Guid.NewGuid();
        private readonly Dictionary<int, int> _regionEnablementInfo = new();
        private readonly HashSet<int> _newRegions = new();
        private WorldMapView _view;
        private bool _isVisible;
        private string _previousScriptMusic;
        private int _previousScriptMusicLoop;
#if PAL3
        private Action _restoreMapNavigation;
#endif

        public WorldMapManager(EventSystem eventSystem, GameStateManager gameStateManager,
            SceneManager sceneManager, InputManager inputManager, ScriptManager scriptManager,
            GameResourceProvider resources, CanvasGroup legacyCanvas, GameObject legacyButton, GameObject legacyBackground)
        {
            _eventSystem = Requires.IsNotNull(eventSystem, nameof(eventSystem));
            _gameStateManager = Requires.IsNotNull(gameStateManager, nameof(gameStateManager));
            _sceneManager = Requires.IsNotNull(sceneManager, nameof(sceneManager));
            _inputManager = Requires.IsNotNull(inputManager, nameof(inputManager));
            _scriptManager = Requires.IsNotNull(scriptManager, nameof(scriptManager));
            _resources = Requires.IsNotNull(resources, nameof(resources));
            _font = legacyButton.GetComponentInChildren<TextMeshProUGUI>().font;
            legacyCanvas.alpha = 0;
            legacyCanvas.interactable = legacyCanvas.blocksRaycasts = false;
            legacyBackground.GetComponent<CanvasGroup>().alpha = 0;
            _playerInputActions = inputManager.GetPlayerInputActions();
            _playerInputActions.Gameplay.ToggleWorldMap.performed += ToggleWorldMapOnPerformed;
            _playerInputActions.UI.ToggleWorldMap.performed += ToggleWorldMapOnPerformed;
            _playerInputActions.UI.ExitCurrentShowingMenu.performed += HideWorldMapOnPerformed;
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            Hide(restoreMusic: false);
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
            _playerInputActions.Gameplay.ToggleWorldMap.performed -= ToggleWorldMapOnPerformed;
            _playerInputActions.UI.ToggleWorldMap.performed -= ToggleWorldMapOnPerformed;
            _playerInputActions.UI.ExitCurrentShowingMenu.performed -= HideWorldMapOnPerformed;
        }

        private void ToggleWorldMapOnPerformed(InputAction.CallbackContext _) => ToggleWorldMap();

        private void HideWorldMapOnPerformed(InputAction.CallbackContext _)
        {
            if (_isVisible && !_view.CancelDialog())
                CloseForPlayer();
        }

        public bool IsVisible() => _isVisible;

        public Dictionary<int, int> GetRegionEnablementInfo() => _regionEnablementInfo;

        internal void RestoreRegionEnablement(Dictionary<int, int> values)
        {
            _regionEnablementInfo.Clear();
            _newRegions.Clear();
            foreach ((int region, int state) in values)
                _regionEnablementInfo.Add(region, state);
            _view?.Refresh();
        }

        private void ToggleWorldMap()
        {
            if (_sceneManager.GetCurrentScene() == null)
                return;
            if (_isVisible)
                CloseForPlayer();
            else if (_gameStateManager.GetCurrentState() == GameState.Gameplay)
                TryOpenForPlayer();
        }

        private static bool HasPlayerMapControl()
        {
            PlayerActorManager player = ServiceLocator.GetExisting<PlayerActorManager>();
            return player == null || (player.IsPlayerInputEnabled() && player.IsPlayerActorControlEnabled());
        }

        internal bool CanTravelFromCurrentScene(bool notify = true) => CanTravelFromCurrentScene(out _, notify);

        internal bool CanTravelFromCurrentScene(out bool restrictedByScene, bool notify)
        {
            var scene = _sceneManager.GetCurrentScene();
            restrictedByScene = false;
            if (scene == null)
                return false;

            var info = scene.GetSceneInfo();
            restrictedByScene = info.SceneType == SceneType.Maze;
#if PAL3
            bool inGhostCity = info.IsCity("Q14");
            restrictedByScene |= inGhostCity;
#endif
            if (!HasPlayerMapControl() || _gameStateManager.GetCurrentState() == GameState.Combat || info.SceneType == SceneType.Maze)
                return false;
#if PAL3
            if (!ServiceLocator.Instance.Get<GameSystems.Special.CraftingManager>().SwordSkillEnabled)
                return false;
            if (inGhostCity)
            {
                if (notify)
                    Pal3.Instance.Execute(new UIDisplayNoteCommand("鬼界外围不能御剑飞行"));
                return false;
            }
#endif
            return true;
        }

        internal bool TryOpenForPlayer()
        {
            if (_gameStateManager.GetCurrentState() != GameState.Gameplay || !CanTravelFromCurrentScene())
                return false;
            Show();
            return _isVisible;
        }

        private void Show()
        {
            if (_isVisible)
                return;
            if (_regionEnablementInfo.Count == 0)
            {
                Pal3.Instance.Execute(new UIDisplayNoteCommand("大地图尚未开启"));
                return;
            }
            if (!_gameStateManager.TryGoToState(GameState.UI))
                return;
            _gameStateManager.AddGamePlayStateLocker(_stateLockerGuid);
            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(ActorConstants.PlayerActorVirtualID));
            var audio = ServiceLocator.Instance.Get<AudioManager>();
            _previousScriptMusic = audio.CheckpointScriptMusic;
            _previousScriptMusicLoop = audio.CheckpointScriptMusicLoop;
            try
            {
#if PAL3
                _restoreMapNavigation = _inputManager.ReserveUiRightStick(_eventSystem);
#elif PAL3A
                // 0x44F2E4 resets the blink on open. 0x44F2A1 tests each enabled region,
                // independently of whether it was marked new by a script.
                _newRegions.Clear();
                foreach ((int region, int state) in _regionEnablementInfo)
                    if (state > 0)
                        _newRegions.Add(region);
#endif
                _view = new WorldMapView(_resources, _font, _eventSystem, _regionEnablementInfo, _newRegions,
                    _sceneManager.GetCurrentScene()?.GetSceneInfo().CityName,
                    () => _inputManager.GetLastActiveInputDevice() == Mouse.current,
                    _inputManager.GetLastActiveInputDevice() is Keyboard or Gamepad,
                    SelectRegion, Arrive, CloseForPlayer);
                _isVisible = true;
#if PAL3
                Pal3.Instance.Execute(new PlayScriptMusicCommand("PI01", 0));
#elif PAL3A
                Pal3.Instance.Execute(new PlayScriptMusicCommand("P01", 0));
#endif
            }
            catch
            {
                Hide();
                RestoreGameState();
                throw;
            }
        }

        private void SelectRegion(int region)
        {
            if (!_isVisible || _view.IsFlying || _view.HasDialog)
                return;
            string name = WorldMapConstants.WorldMapRegions[region];
            if (_regionEnablementInfo.GetValueOrDefault(region) != 2)
                _view.ShowDialog($"现在不能前往{name}。");
            else
            {
                Action answerAccepted = null;
#if PAL3
                answerAccepted = () => Pal3.Instance.Execute(new PlaySfxCommand("wa001", 1));
#endif
                _view.ShowDialog($"要前往{name}吗？", () =>
                {
                    if (_isVisible && _regionEnablementInfo.GetValueOrDefault(region) == 2)
                        _view.BeginFlight(region);
                    else
                        _view?.DismissDialog();
                }, answerAccepted);
            }
        }

        private void Arrive(int region)
        {
            if (!_isVisible)
                return;
            Hide(restoreMusic: false);
            Pal3.Instance.Execute(new StopScriptMusicCommand());
            _scriptManager.AddScript((uint)(100 + region), true);
            RestoreGameState();
        }

        private void CloseForPlayer()
        {
#if PAL3A
            // The map shortcut can still fire while the dialog owns input.
            if (_view?.IsDialogInputLocked == true)
                return;
#endif
            Hide();
            RestoreGameState();
        }

        private void RestoreGameState()
        {
            if (!_gameStateManager.TryGoToState(GameState.Gameplay))
                _gameStateManager.TryGoToState(GameState.Cutscene);
        }

        private void Hide(bool restoreMusic = true)
        {
            bool wasVisible = _isVisible;
            _isVisible = false;
#if PAL3
            _restoreMapNavigation?.Invoke();
            _restoreMapNavigation = null;
#endif
            _view?.Dispose();
            _view = null;
            _gameStateManager.RemoveGamePlayStateLocker(_stateLockerGuid);
            if (wasVisible && restoreMusic)
            {
                ServiceLocator.Instance.Get<AudioManager>().RestoreScriptMusic(_previousScriptMusic, _previousScriptMusicLoop);
            }
            _previousScriptMusic = null;
        }

        public void Execute(WorldMapEnableRegionCommand command)
        {
            if (command.Region < 0 || command.Region >= WorldMapDefinition.Regions.Length || command.EnablementFlag < 0 || command.EnablementFlag > 2)
                return;
#if PAL3
            // UIGameFrm::SetBigMapElement marks every positive assignment, including repeated values.
            bool blink = command.EnablementFlag > 0;
#elif PAL3A
            bool blink = command.EnablementFlag > _regionEnablementInfo.GetValueOrDefault(command.Region);
#endif
            if (blink)
            {
                _newRegions.Add(command.Region);
                _view?.RestartRegionBlink();
            }
            else if (command.EnablementFlag == 0)
                _newRegions.Remove(command.Region);
            _regionEnablementInfo[command.Region] = command.EnablementFlag;
            _view?.Refresh();
        }

        public void Execute(ResetGameStateCommand command)
        {
            Hide(restoreMusic: false);
            _regionEnablementInfo.Clear();
            _newRegions.Clear();
        }

        public void Execute(SceneLeavingCurrentSceneNotification command) => Hide(restoreMusic: false);

        internal void ShowScriptView() => Show();

        internal void CloseScriptView() => Hide();

        public void Execute(ToggleWorldMapRequest command) => ToggleWorldMap();

        public void Execute(ActiveInputDeviceChangedNotification command)
        {
            if (command.Device is Keyboard or Gamepad && _gameStateManager.GetCurrentState() == GameState.UI)
                _view?.RestoreNavigationFocus();
        }

        public void Execute(GameSwitchToMainMenuCommand command) => Hide();
    }
}
