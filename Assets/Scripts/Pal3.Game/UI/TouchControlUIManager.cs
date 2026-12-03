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
        private readonly FieldControlView _view;
        private readonly bool _isTouchSupported;
        private bool _keyboardOrGamepad;
        private bool _sceneReady;

        public TouchControlUIManager(GameResourceProvider resources, SceneManager sceneManager,
            GameStateManager state, PlayerActorManager player, Canvas touchControlUI)
        {
            _sceneManager = sceneManager;
            _state = state;
            _player = player;
            _sceneReady = sceneManager.GetCurrentScene() != null;
            _view = new FieldControlView(resources, touchControlUI);
#if UNITY_EDITOR
            _isTouchSupported = true;
#else
            _isTouchSupported = UnityEngineUtility.IsHandheldDevice();
#endif
            _view.InteractionArea.Clicked += Interact;
            _view.MenuButton.onClick.AddListener(OpenMenu);
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        private bool CanUseFieldControls => _sceneReady && _sceneManager.GetCurrentScene() != null &&
            _state.GetCurrentState() == GameState.Gameplay && !_state.IsDebugging &&
            _player.IsPlayerActorControlEnabled() && _player.IsPlayerInputEnabled();

        public void Update()
        {
            // Native UISceneFrm also suppresses rendering when RoleCtrl is disabled.
            // Poll control lockers, which can change without a game-state transition.
            bool visible = CanUseFieldControls;
            if (visible)
            {
                int actor = _player.GetPlayerActorId();
                _view.SetActor(actor, _sceneManager.GetCurrentScene().GetActor(actor)?.Name);
            }
            _view.SetVisible(visible, visible && _isTouchSupported && !_keyboardOrGamepad);
            _view.UpdateLayout();
        }

        internal bool AllowsCameraDrag(Vector2 startPosition) => CanUseFieldControls &&
            startPosition.x >= Screen.width * .5f && !_view.IsOverMenu(startPosition);

        private void Interact()
        {
            if (CanUseFieldControls)
                Pal3.Instance.Execute(new PlayerInteractionRequest());
        }

        private void OpenMenu()
        {
            if (CanUseFieldControls)
                Pal3.Instance.Execute(new ToggleMainMenuRequest { ActorId = _player.GetPlayerActorId() });
        }

        public void Execute(GameStateChangedNotification command) => Update();

        public void Execute(ActorEnablePlayerControlCommand command) => Update();

        public void Execute(PlayerEnableInputCommand command) => Update();

        public void Execute(ActiveInputDeviceChangedNotification notification)
        {
            _keyboardOrGamepad = notification.Device is Keyboard or Mouse or Gamepad;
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
            _view.InteractionArea.Clicked -= Interact;
            _view.MenuButton.onClick.RemoveListener(OpenMenu);
            _view.SetVisible(false, false);
            _view.Dispose();
        }
    }
}
