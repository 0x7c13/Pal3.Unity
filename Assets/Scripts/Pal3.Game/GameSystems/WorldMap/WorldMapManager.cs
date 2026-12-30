// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.WorldMap
{
    using System;
    using UI.Field;
    using System.Collections.Generic;
    using Actor.Controllers;
    using Audio;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Utilities;
    using Data;
    using Engine.Services;
    using GamePlay;
    using Input;
    using Script;
    using Scene;
    using State;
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
            GameResourceProvider resources)
        {
            _eventSystem = Requires.IsNotNull(eventSystem, nameof(eventSystem));
            _gameStateManager = Requires.IsNotNull(gameStateManager, nameof(gameStateManager));
            _sceneManager = Requires.IsNotNull(sceneManager, nameof(sceneManager));
            _inputManager = Requires.IsNotNull(inputManager, nameof(inputManager));
            _scriptManager = Requires.IsNotNull(scriptManager, nameof(scriptManager));
            _resources = Requires.IsNotNull(resources, nameof(resources));
            _playerInputActions = inputManager.GetPlayerInputActions();
            _playerInputActions.Gameplay.ToggleWorldMap.performed += ToggleWorldMapOnPerformed;
            _playerInputActions.UI.ToggleWorldMap.performed += ToggleWorldMapOnPerformed;
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            Hide(restoreMusic: false);
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
            _playerInputActions.Gameplay.ToggleWorldMap.performed -= ToggleWorldMapOnPerformed;
            _playerInputActions.UI.ToggleWorldMap.performed -= ToggleWorldMapOnPerformed;
        }

        private void ToggleWorldMapOnPerformed(InputAction.CallbackContext _) => ToggleWorldMap();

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

        private string T(string simplified, string traditional) => _resources.Codepage == 950 ? traditional : simplified;

        private bool CanReturnFromMaze(GameScene scene, ScnSceneInfo info)
        {
            int region = WorldMapDefinition.FindCity(info.CityName);
            if (region < 0 || _regionEnablementInfo.GetValueOrDefault(region) != 2)
                return false;
            if (scene.Patch.BlockMazeReturn(region))
                return false;
            int player = ServiceLocator.Instance.Get<PlayerActorManager>().GetPlayerActorId();
            var movement = scene.GetActorGameEntity(player)?.GetComponent<ActorMovementController>();
            return movement != null && WorldMapDefinition.IsMazeLanding(region, info,
                movement.GetCurrentLayerIndex(), movement.GetTilePosition());
        }

        internal bool CanTravelFromCurrentScene(bool notify = true) => CanTravelFromCurrentScene(out _, notify);

        internal bool CanTravelFromCurrentScene(out bool restrictedByScene, bool notify)
        {
            var scene = _sceneManager.GetCurrentScene();
            restrictedByScene = false;
            if (scene == null)
                return false;

            var info = scene.GetSceneInfo();
            string blockedMessage = scene.Patch.ManualFlightRestriction(_resources.Codepage == 950);
            bool blockedByMaze = info.SceneType == SceneType.Maze && !CanReturnFromMaze(scene, info);
            restrictedByScene = blockedByMaze || blockedMessage != null;
            if (!HasPlayerMapControl() || _gameStateManager.GetCurrentState() == GameState.Combat || blockedByMaze)
                return false;
#if PAL3
            if (!ServiceLocator.Instance.Get<GameSystems.Special.CraftingManager>().SwordSkillEnabled)
                return false;
#endif
            if (blockedMessage != null && notify)
                Pal3.Instance.Execute(new UIDisplayNoteCommand(blockedMessage));
            return blockedMessage == null;
        }

        internal bool TryOpenForPlayer()
        {
            if (_gameStateManager.GetCurrentState() != GameState.Gameplay || !CanTravelFromCurrentScene())
                return false;
            Show(_sceneManager.GetCurrentScene().GetSceneInfo());
            return _isVisible;
        }

        internal bool CanShowFlightShortcut => CanTravelFromCurrentScene(notify: false) &&
            MapUnlocked(_sceneManager.GetCurrentScene().GetSceneInfo());

        private bool MapUnlocked(ScnSceneInfo? manualDeparture)
        {
            if (_regionEnablementInfo.Count > 0)
                return true;
#if PAL3A
            // Q02/2022 unlocks the exit after Wen Hui's dialogue. The first
            // regions are populated by 1501 only when the player actually departs.
            return manualDeparture is { } departure && ScenePatch.For(departure).UnlockBeforeDeparture;
#elif PAL3
            return false;
#endif
        }

        private void Show(ScnSceneInfo? manualDeparture = null)
        {
            if (_isVisible)
                return;
            if (!MapUnlocked(manualDeparture))
            {
                Pal3.Instance.Execute(new UIDisplayNoteCommand(T("大地图尚未开启", "大地圖尚未開啟")));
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
                if (manualDeparture.HasValue)
                    ScenePatch.For(manualDeparture.Value).ApplyManualDepartureRegions(this);

                // 0x44F2E4 resets the blink on open. 0x44F2A1 tests each enabled region,
                // independently of whether it was marked new by a script.
                _newRegions.Clear();
                foreach ((int region, int state) in _regionEnablementInfo)
                    if (state > 0)
                        _newRegions.Add(region);
#endif
                _view = WorldMapView.Create(_inputManager, _resources, _regionEnablementInfo, _newRegions,
                    _sceneManager.GetCurrentScene()?.GetSceneInfo().CityName,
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
            string name = _view.RegionName(region);
            if (_regionEnablementInfo.GetValueOrDefault(region) != 2)
                _view.ShowDialog(T("现在不能前往", "現在不能前往") + name + "。");
            else
            {
                _view.ShowDialog($"要前往{name}" + T("吗？", "嗎？"), () =>
                {
                    if (_isVisible && _regionEnablementInfo.GetValueOrDefault(region) == 2)
                        _view.BeginFlight(region);
                    else
                        _view?.DismissDialog();
                });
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
            if (_view?.IsFlying == true)
                return;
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
            if (wasVisible)
                _sceneManager.SetMenuCameraSuspended(false);
#if PAL3
            _restoreMapNavigation?.Invoke();
            _restoreMapNavigation = null;
#endif
            _view?.Close();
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
            if (InputManager.IsNavigationDevice(command.Device) && _gameStateManager.GetCurrentState() == GameState.UI)
                _view?.RestoreNavigationFocus();
        }

        public void Execute(GameSwitchToMainMenuCommand command) => Hide();
    }
}
