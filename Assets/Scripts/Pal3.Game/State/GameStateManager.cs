// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.State
{
    using System;
    using System.Collections.Generic;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Utilities;
    using Engine.Logging;
    using Input;
    using Script;

    public sealed class GameStateManager : IDisposable,
        ICommandExecutor<PlayerEnableInputCommand>,
        ICommandExecutor<GameStateChangeRequest>,
        ICommandExecutor<DialogueRenderingStartedNotification>,
        ICommandExecutor<ScriptFinishedRunningNotification>,
        ICommandExecutor<ScriptFailedToRunNotification>,
        ICommandExecutor<GameSwitchToMainMenuCommand>,
        ICommandExecutor<ResetGameStateCommand>
    {
        private GameState _previousState;
        private GameState _currentState;
        private readonly InputManager _inputManager;
        private readonly ScriptManager _scriptManager;
        private bool _isDebugging;
        private readonly HashSet<Guid> _gamePlayStateLockers = new();

        public GameStateManager(InputManager inputManager, ScriptManager scriptManager)
        {
            _inputManager = Requires.IsNotNull(inputManager, nameof(inputManager));
            _scriptManager = Requires.IsNotNull(scriptManager, nameof(scriptManager));
            _previousState = GameState.UI; // Initial state
            _currentState = GameState.UI; // Initial state
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        public GameState GetCurrentState()
        {
            return _currentState;
        }

        /// <summary>
        /// Add a locker to prevent the game from entering GamePlay state.
        /// </summary>
        public void AddGamePlayStateLocker(Guid lockerId)
        {
            _gamePlayStateLockers.Add(lockerId);
        }

        public void RemoveGamePlayStateLocker(Guid lockerId)
        {
            _gamePlayStateLockers.Remove(lockerId);
        }

        internal Func<bool> HoldsCombatState
        {
            get; set;
        }

        // A service menu releases its own lock on close. Check the other owners before dismissing it.
        internal bool CanResumeGameplay(Guid? releasing = null) =>
            (_gamePlayStateLockers.Count == 0 ||
             releasing is Guid id && _gamePlayStateLockers.Count == 1 && _gamePlayStateLockers.Contains(id)) &&
            _scriptManager.GetNumberOfRunningScripts() == 0;

        public bool TryGoToState(GameState newState)
        {
            if (_currentState == newState)
                return true;
            bool hasActiveBattle = HoldsCombatState?.Invoke() == true;
            if ((_currentState == GameState.Combat && hasActiveBattle) ||
                (newState == GameState.Combat && !hasActiveBattle))
                return false;

            if (newState == GameState.Gameplay && !CanResumeGameplay())
                return false;

            EngineLogger.Log($"Goto State: {newState.ToString()}");

            GameState previousState = _currentState;
            _previousState = previousState;
            _currentState = newState;
            long generation = ++TransitionGeneration;
            UpdateInputManagerState();
            if (generation == TransitionGeneration)
                Pal3.Instance.Execute(new GameStateChangedNotification(previousState, newState, generation));

            return true;
        }

        internal GameState PreviousState => _previousState;

        internal long TransitionGeneration
        {
            get; private set;
        }

        public void GoToPreviousState()
        {
            TryGoToState(_previousState);
        }

        private void UpdateInputManagerState()
        {
            if (!_isDebugging)
                ReconcileInputManagerState();
        }

        private void ReconcileInputManagerState()
        {
            // Disable can synchronously invoke action cancellation handlers.
            // A nested state/debug transition owns the final enabled map.
            long generation;
            bool debugging;
            do
            {
                generation = TransitionGeneration;
                debugging = _isDebugging;
                _inputManager.SwitchCurrentActionMap(debugging ? GameState.Debug : _currentState);
            }
            while (generation != TransitionGeneration || debugging != _isDebugging);
        }

        internal bool IsDebugging => _isDebugging;

        internal long DebugExitGeneration
        {
            get; private set;
        }

        internal event Action DebugStateLeft;

        public void EnterDebugState()
        {
            _isDebugging = true;
            ReconcileInputManagerState();
        }

        public void LeaveDebugState()
        {
            if (!_isDebugging)
            {
                ReconcileInputManagerState();
                return;
            }

            _isDebugging = false;
            DebugExitGeneration++;
            DebugStateLeft?.Invoke();
            ReconcileInputManagerState();
        }

        public void Execute(PlayerEnableInputCommand command)
        {
            if (command.Enable == 0)
            {
                TryGoToState(GameState.Cutscene);
            }
            else
            {
                TryGoToState(GameState.Gameplay);
            }
        }

        public void Execute(GameStateChangeRequest request)
        {
            TryGoToState(request.NewState);
        }

        public void Execute(DialogueRenderingStartedNotification command)
        {
            if (_currentState != GameState.Combat)
                TryGoToState(GameState.Cutscene);
        }

        public void Execute(ScriptFinishedRunningNotification notification)
        {
            if (!notification.IsCanceled)
                TryGoToState(GameState.Gameplay);
        }

        public void Execute(ScriptFailedToRunNotification notification)
        {
            TryGoToState(GameState.Gameplay);
        }

        public void Execute(GameSwitchToMainMenuCommand command)
        {
            Pal3.Instance.Execute(new ResetGameStateCommand());
        }

        public void Execute(ResetGameStateCommand command)
        {
            _gamePlayStateLockers.Clear();
        }
    }
}
