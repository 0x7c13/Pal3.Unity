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

        private string ManualFlightRestriction(ScnSceneInfo info)
        {
#if PAL3
            return info.IsCity("Q14") ? T("鬼界外围不能御剑飞行", "鬼界外圍不能御劍飛行") : null;
#elif PAL3A
            // BigMap 106 and 109 have no return route. Q11 is only entered from Q06 script 2011.
            if (info.IsCity("Q04"))
                return T("里蜀山不能御剑飞行", "裡蜀山不能御劍飛行");
            if (info.IsCity("Q06"))
                return T("京城不能御剑飞行", "京城不能御劍飛行");
            if (info.IsCity("Q11"))
                return T("此处不能御剑飞行", "此處不能御劍飛行");

            // Q02/1123, Q07/1033 and Q10/1050 prohibit leaving at night.
            // Q02/Y is the daytime terrace. Its night variant is YY.
            if ((info.IsCity("Q02") || info.IsCity("Q07") || info.IsCity("Q10")) &&
                info.SceneName.Length > 1 && info.SceneName.EndsWith("y", StringComparison.OrdinalIgnoreCase))
                return T("夜间不能御剑离开此地", "夜間不能御劍離開此地");

            // Q02/1008 shares the temple interior between day and night.
            if (info.Is("Q02", "QN03") && StoryStage is >= 20900 and < 21200 or >= 60400 and < 61100
                or >= 71500 and < 71600 or >= 100400 and < 100700)
                return T("夜间不能御剑离开此地", "夜間不能御劍離開此地");

            // Q03/6002 leaves the exit inactive until the meeting in Q03/2001.
            if (info.IsCity("Q03") && StoryStage is >= 30700 and < 30900)
                return T("暂时不能离开绿萝山", "暫時不能離開綠蘿山");

            // Match the temporary exit locks in Q05/1501 and Q08/1401–1402.
            if (info.IsCity("Q05") && StoryStage is >= 50600 and < 60100)
                return T("胜州诸事未了，暂时不能离开", "勝州諸事未了，暫時不能離開");
            if (info.IsCity("Q08") && StoryStage is >= 90700 and < 91000)
                return T("救温慧要紧，暂时不能离开军营", "救溫慧要緊，暫時不能離開軍營");

            return null;
#endif
        }

        private static int StoryStage =>
            ServiceLocator.Instance.Get<IUserVariableStore<ushort, int>>().Get(ScriptConstants.MainStoryVariableId);

#if PAL3A
        // A shortcut bypasses the route to the exit as well as script 1501.
        // Apply the same region changes only on entry, never in a capability query.
        private void ApplyManualDepartureRegions(ScnSceneInfo info)
        {
            if (info.IsCity("Q10"))
            {
                Execute(new WorldMapEnableRegionCommand(14, 2));
            }
            else if ((info.IsCity("Q05") && StoryStage == 60100) ||
                (info.IsCity("Q02") && StoryStage == 180500))
            {
                // Q02/6027 normally hides both destinations on entering the rear mountain.
                Execute(new WorldMapEnableRegionCommand(0, 0));
                Execute(new WorldMapEnableRegionCommand(1, 0));
            }
            else if (info.IsCity("Q02") && StoryStage >= 21200)
            {
                Execute(new WorldMapEnableRegionCommand(0, 2));
                Execute(new WorldMapEnableRegionCommand(1, 2));
                Execute(new WorldMapEnableRegionCommand(2, 2));
                Execute(new WorldMapEnableRegionCommand(4, 2));
            }
        }
#endif

        private bool CanReturnFromMaze(GameScene scene, ScnSceneInfo info)
        {
            int region = WorldMapDefinition.FindCity(info.CityName);
            if (region < 0 || _regionEnablementInfo.GetValueOrDefault(region) != 2)
                return false;
#if PAL3
            // Respect M22/107 and M23/108, and the mandatory scene on
            // first arrival in M25/1001 before either reunion completes.
            if ((region is 4 or 14 && StoryStage < 110900) || (region == 33 && StoryStage < 151100))
                return false;
#elif PAL3A
            // M06/1401 and 1601 lead back to Shengzhou before the story
            // permits world map travel, even when region 8 is selectable.
            if (region == 8 && StoryStage < 60100)
                return false;
#endif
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
            string blockedMessage = ManualFlightRestriction(info);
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
            return manualDeparture is { } departure && departure.IsCity("Q02") && StoryStage == 30101;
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
                    ApplyManualDepartureRegions(manualDeparture.Value);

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
