// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Data;
    using Engine.Utilities;
    using GamePlay;
    using Input;
    using Scene;
    using State;
    using UnityEngine;
    using UnityEngine.InputSystem;

    public sealed class TouchControlUIManager : IDisposable,
        ICommandExecutor<GameStateChangedNotification>,
        ICommandExecutor<ActiveInputDeviceChangedNotification>,
        ICommandExecutor<ActorEnablePlayerControlCommand>,
        ICommandExecutor<PlayerEnableInputCommand>,
        ICommandExecutor<SceneLeavingCurrentSceneNotification>,
        ICommandExecutor<ScenePreLoadingNotification>,
        ICommandExecutor<ScenePostLoadingNotification>,
        ICommandExecutor<ResetGameStateCommand>
    {
        private readonly SceneManager _sceneManager;
        private readonly GameStateManager _state;
        private readonly PlayerActorManager _player;
        private readonly GameSystems.Team.PlayerProgressManager _progress;
        private readonly FieldControlView _view;

        internal Field.FieldHud Hud => _view.Hud;

        private readonly bool _isTouchSupported;
        private SaveManager _saveManager;
        private bool _keyboardOrGamepad;
        private bool _sceneReady;

        public TouchControlUIManager(GameResourceProvider resources, SceneManager sceneManager,
            GameStateManager state, PlayerActorManager player, GameSystems.Team.PlayerProgressManager progress,
            Transform owner)
        {
            _sceneManager = sceneManager;
            _state = state;
            _player = player;
            _progress = progress;
            _sceneReady = sceneManager.GetCurrentScene() != null;
#if UNITY_EDITOR
            _isTouchSupported = true;
#else
            _isTouchSupported = UnityEngineUtility.IsHandheldDevice();
#endif
            _view = new FieldControlView(resources, owner, _isTouchSupported);
            _state.DebugStateLeft += _view.InteractionArea.Cancel;
            _view.InteractionArea.Clicked += Interact;
            _view.Joystick.Tapped += TapSavingPoint;
            _view.MenuButton.Clicked += OpenMenu;
            _view.MenuButton.Held = OpenLeaderPicker;
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        private bool IsTitleReplayActive =>
            (_saveManager ??= Engine.Services.ServiceLocator.GetExisting<SaveManager>())?.IsTitleReplayActive == true;

        private bool CanUseFieldControls => _sceneReady && _sceneManager.GetCurrentScene() != null &&
            _state.GetCurrentState() == GameState.Gameplay && !_state.IsDebugging &&
            _player.IsPlayerActorControlEnabled() && _player.IsPlayerInputEnabled();

        private bool CanUseFieldMenu
        {
            get
            {
                if (IsTitleReplayActive)
                    return false;
                if (CanUseFieldControls)
                    return true;
#if PAL3
                return _sceneReady && !_state.IsDebugging &&
                    Engine.Services.ServiceLocator.GetExisting<GameSystems.MiniGames.SailingMiniGame>()?.CanOpenMenu == true;
#elif PAL3A
                return false;
#endif
            }
        }

        public void Update()
        {
            // Native UISceneFrm also suppresses rendering when RoleCtrl is disabled.
            // Poll control lockers, which can change without a game-state transition.
            bool visible = CanUseFieldMenu;
            if (visible)
            {
                int actor = _player.GetPlayerActorId();
                int identity = actor;
#if PAL3A
                if (identity == 5)
                    identity = 2;
#endif
                _view.SetActor(identity);
                bool hasActor = _progress.TryGetActor(identity, out _);
#if PAL3
                _view.SetLeaderPoison(hasActor ? _progress.GetFieldPoison(identity) : null);
#endif
                if (hasActor)
                {
                    var vitals = _progress.GetFieldVitals(identity);
                    _view.SetVitals(vitals.Hp, vitals.MaxHp, vitals.Magic, vitals.MaxMagic);
                }
                else
                    _view.SetVitals(0, 0, 0, 0);
                if (_progress.TryGetActiveFieldEffects(out var effects, out float remaining))
                    _view.SetFieldEffects(effects, remaining, GameSystems.Team.PlayerProgressManager.FieldEffectsDuration);
                else
                    _view.SetFieldEffects(GameSystems.Team.PlayerProgressManager.FieldEffects.None, 0f,
                        GameSystems.Team.PlayerProgressManager.FieldEffectsDuration);
            }
            else
            {
                _view.SetFieldEffects(GameSystems.Team.PlayerProgressManager.FieldEffects.None, 0f,
                    GameSystems.Team.PlayerProgressManager.FieldEffectsDuration);
            }
            _view.SetVisible(visible, CanUseFieldControls && _isTouchSupported && !_keyboardOrGamepad);
            _view.UpdateLayout();
        }

        private bool CanUseClimbCameraDrag => _sceneReady && _sceneManager.GetCurrentScene() != null &&
            _state.GetCurrentState() == GameState.Cutscene && !_state.IsDebugging &&
            _player.IsPlayerActorControlEnabled() && _player.IsPlayerInputEnabled();

        internal bool AllowsCameraDrag(Vector2 startPosition, bool allowDuringClimbCutscene = false) =>
            (CanUseFieldControls || (allowDuringClimbCutscene && CanUseClimbCameraDrag)) &&
            startPosition.x >= Screen.width * .5f && !(CanUseFieldMenu && _view.IsOverMenu(startPosition));

        private void TapSavingPoint(Vector2 origin)
        {
            if (CanUseFieldControls && !IsTitleReplayActive)
                Engine.Services.ServiceLocator.GetExisting<PlayerGamePlayManager>()?.TapNearbySavingPoint(origin);
        }

        private void Interact()
        {
            if (CanUseFieldControls)
                Pal3.Instance.Execute(new PlayerInteractionRequest { PreferNearbySavingPoint = true });
        }

        private void OpenLeaderPicker(PointerFrame hold)
        {
            if (CanUseFieldControls && !IsTitleReplayActive)
                Engine.Services.ServiceLocator.GetExisting<UI.MainMenu>()?.OpenLeaderPicker(_player, hold);
        }

        private void OpenMenu()
        {
            if (CanUseFieldMenu)
                Pal3.Instance.Execute(new ToggleMainMenuRequest { ActorId = _player.GetPlayerActorId() });
        }

        public void Execute(GameStateChangedNotification command) => Update();

        public void Execute(ActorEnablePlayerControlCommand command) => Update();

        public void Execute(PlayerEnableInputCommand command) => Update();

        public void Execute(ActiveInputDeviceChangedNotification notification)
        {
            _keyboardOrGamepad = notification.Device is Mouse || InputManager.IsNavigationDevice(notification.Device);
            Update();
        }

        public void Execute(ScenePreLoadingNotification command)
        {
            _sceneReady = false;
            Update();
        }

        public void Execute(SceneLeavingCurrentSceneNotification command)
        {
            // Release the virtual input device before scene actor components are disabled.
            _sceneReady = false;
            Update();
        }

        public void Execute(ScenePostLoadingNotification command)
        {
            _sceneReady = true;
            Update();
        }

        public void Execute(ResetGameStateCommand command)
        {
            _sceneReady = false;
            Update();
        }

        public void Dispose()
        {
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
            _state.DebugStateLeft -= _view.InteractionArea.Cancel;
            _view.InteractionArea.Clicked -= Interact;
            _view.Joystick.Tapped -= TapSavingPoint;
            _view.MenuButton.Clicked -= OpenMenu;
            _view.MenuButton.Held = null;
            _view.SetVisible(false, false);
            _view.Dispose();
        }
    }
}
