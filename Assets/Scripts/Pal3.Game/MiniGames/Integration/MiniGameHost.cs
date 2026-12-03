// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.MiniGames
{
    using System;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Data;
    using global::Pal3.Game.MiniGames;
    using Script;
    using Script.Waiter;
    using State;
    using TMPro;
    using UnityEngine;
    using UnityEngine.EventSystems;

    // The only owner of story waits and state transitions. Detached sessions do not use it.
    internal sealed class MiniGameHost : IDisposable,
        ICommandExecutor<ResetGameStateCommand>, ICommandExecutor<SceneLeavingCurrentSceneNotification>
    {
        internal readonly MiniGameRuntimeHost Runtime;
        internal readonly GlobalProgress Progress;
        private readonly MiniGameData _data;
        private readonly GameStateManager _states;
        private readonly ScriptManager _scripts;
        private readonly EventSystem _events;
        private readonly Guid _locker = Guid.NewGuid();
        private WaitUntilCanceled _waiter;
        private bool _waitForOwner = true;
        private GameState _previousState;
        private GameObject _previousSelection;

        internal MiniGameScreen Current => Runtime.Current;

        internal MiniGameHost(GameResourceProvider resources, GameStateManager states, ScriptManager scripts,
            TMP_FontAsset font, EventSystem events, MiniGameContext context, GlobalProgress progress = null)
        {
            Progress = progress;
            _states = states;
            _scripts = scripts;
            _events = events;
            _data = new MiniGameData(resources.DataRoot, resources.Codepage);
            Runtime = new MiniGameRuntimeHost(_data, font, events, context);
            Runtime.CanOpen = () => states.GetCurrentState() is GameState.Gameplay or GameState.Cutscene;
            Runtime.Opened = screen =>
            {
                _previousState = states.GetCurrentState();
                _previousSelection = screen.PreviousSelection;
                _waiter = new WaitUntilCanceled();
                if (_waitForOwner)
                    Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(_waiter, interruptsGroup: true));
                states.AddGamePlayStateLocker(_locker);
                states.TryGoToState(GameState.UI);
            };
            Runtime.Closed = Finish;
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        internal void OpenNativeFrame(Action open)
        {
            _waitForOwner = false;
            try
            {
                open();
            }
            finally { _waitForOwner = true; }
        }

        private void Finish(MiniGameScreen screen, bool interrupted, uint callback)
        {
            var waiter = _waiter;
            _waiter = null;
            try
            {
                if (interrupted)
                    _scripts.CancelServiceScripts(waiter);
                else if (callback != 0 && _scripts.TryAddScript(callback, false, out _))
                    _states.TryGoToState(GameState.Cutscene);
            }
            finally
            {
                _states.RemoveGamePlayStateLocker(_locker);
                waiter?.CancelWait();
                if (!interrupted)
                {
                    _events.SetSelectedGameObject(_previousSelection);
                    if (!_states.TryGoToState(_previousState))
                        _states.TryGoToState(GameState.Cutscene);
                }
            }
        }

        public void Execute(ResetGameStateCommand command) => Current?.Dispose();

        public void Execute(SceneLeavingCurrentSceneNotification command) => Current?.Dispose();

        public void Dispose()
        {
            try
            {
                Runtime.Dispose();
            }
            finally
            {
                _data.Dispose();
                CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
            }
        }
    }
}
