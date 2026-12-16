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
#if PAL3A
        , ICommandExecutor<GameStateChangedNotification>
#endif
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
#if PAL3A
        private GhostHuntRound _nativeGhostRound;
        private MiniGameScreen _nativeGhostScreen;
#endif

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
            Runtime.IsInputBlocked = () => _states.IsDebugging;
            Runtime.CanOpen = () => states.GetCurrentState() is GameState.Gameplay or GameState.Cutscene;
            Runtime.CaptureOpenFailure = screen =>
            {
                PalScriptRunner caller = _scripts.ExecutingScript?.CallRoot ?? _scripts.ExecutingScript;
                GameObject selection = screen.PreviousSelection;
                return () => RecoverFailedOpen(caller, selection);
            };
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
            bool admitted = Current == null && Runtime.CanOpen?.Invoke() != false;
            PalScriptRunner caller = admitted ? _scripts.ExecutingScript?.CallRoot ?? _scripts.ExecutingScript : null;
            GameObject selection = _events.currentSelectedGameObject;
            _waitForOwner = false;
            try
            {
                open();
            }
            catch
            {
                if (admitted)
                    RecoverFailedOpen(caller, selection);
                throw;
            }
            finally { _waitForOwner = true; }
        }

#if PAL3A
        public void Execute(GameStateChangedNotification notification)
        {
            if (notification.NewState != GameState.Combat || Current == null ||
                !ReferenceEquals(Current, _nativeGhostScreen))
                return;
            MiniGameScreen screen = Current;
            Action completeReturnHandoff = screen.Context.PrepareGhostCombatReturn?.Invoke(screen);
            try
            {
                // A successful native frame6 -> combat frame5 transition
                // destroys CG content, without normal CGClose/world reload.
                screen.Dispose();
            }
            finally
            {
                completeReturnHandoff?.Invoke();
            }
        }

        internal void OpenNativeGhostFrame(Action open) => OpenNativeFrame(open);

        internal void BindNativeGhostRound(MiniGameScreen screen, GhostHuntRound round)
        {
            if (!ReferenceEquals(Current, screen) || !screen.IsOpen)
                return;
            _nativeGhostScreen = screen;
            _nativeGhostRound = round;
            screen.Context.BeginGhostNativeFrame?.Invoke(screen, round);
            _scripts.ContinueCurrentUpdateForNativeFrame(() =>
                ReferenceEquals(Current, screen) && screen.IsOpen &&
                ReferenceEquals(_nativeGhostScreen, screen) && _states.GetCurrentState() == GameState.UI);
        }

        internal bool TryExecuteNativeGhostFrameCommand(ICommand command) =>
            _nativeGhostRound != null && ReferenceEquals(Current, _nativeGhostScreen) &&
            Current.IsOpen && Current.Context.ExecuteGhostNativeFrameCommand?.Invoke(
                Current, _nativeGhostRound, command) == true;
#endif

        private void RecoverFailedOpen(PalScriptRunner caller, GameObject selection)
        {
            // Only the admitted caller owns the failed entry; unrelated scripts
            // must survive and may keep the world in its cutscene state.
            if (caller != null)
                _scripts.CancelServiceScripts(null, caller);
            if (Current != null || _states.GetCurrentState() != GameState.UI)
                return;
            _events.SetSelectedGameObject(selection);
            if (!_states.TryGoToState(GameState.Gameplay))
                _states.TryGoToState(GameState.Cutscene);
        }

        private void Finish(MiniGameScreen screen, bool interrupted, uint callback)
        {
            var waiter = _waiter;
            _waiter = null;
#if PAL3A
            bool nativeGhost = ReferenceEquals(screen, _nativeGhostScreen);
            GhostHuntRound ghostRound = nativeGhost ? _nativeGhostRound : null;
            if (nativeGhost)
            {
                _nativeGhostScreen = null;
                _nativeGhostRound = null;
            }
#endif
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
                try
                {
#if PAL3A
                    if (nativeGhost)
                        screen.Context.EndGhostNativeFrame?.Invoke(screen, ghostRound, interrupted);
#endif
                }
                finally
                {
                    bool returnToWorld = !interrupted;
#if PAL3A
                    returnToWorld &= !nativeGhost || screen.Context.AllowGhostWorldReturn?.Invoke() != false;
#endif
                    if (returnToWorld)
                    {
                        _events.SetSelectedGameObject(_previousSelection);
#if PAL3A
                        GameState returnState = nativeGhost ? GameState.Gameplay : _previousState;
#elif PAL3
                        GameState returnState = _previousState;
#endif
                        if (!_states.TryGoToState(returnState))
                            _states.TryGoToState(GameState.Cutscene);
                    }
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
