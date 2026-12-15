// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GamePlay
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Engine.Logging;
    using Script;
    using Vector2Int = UnityEngine.Vector2Int;
    using Vector3 = UnityEngine.Vector3;

    public sealed class PlayerActorManager : IDisposable,
        ICommandExecutor<ActorEnablePlayerControlCommand>,
        ICommandExecutor<PlayerEnableInputCommand>,
        ICommandExecutor<ScenePreLoadingNotification>,
        ICommandExecutor<ResetGameStateCommand>
    {
        private PlayerActorId _playerActor = 0;

#if PAL3A
        internal NativeMainActorPoseState NativePoses => NativeMainActorPoseState.Process;
#endif

        // Control state
        private bool _playerActorControlEnabled = true;
        private bool _playerInputEnabled;
        private readonly HashSet<Guid> _actorControlLockers = new();
        private bool _inputEnabledBeforeScripts;
        private readonly ScriptManager _scripts;
        private readonly List<(PalScriptRunner Owner, bool Enabled)> _scriptInputChanges = new();

        // Position state
        public Vector3? LastKnownPosition
        {
            get; set;
        }

        public Vector2Int? LastKnownTilePosition
        {
            get; set;
        }

        public int? LastKnownLayerIndex
        {
            get; set;
        }

        public PlayerActorManager() : this(null)
        {
        }

        internal PlayerActorManager(ScriptManager scripts)
        {
            _scripts = scripts;
            if (_scripts != null)
                _scripts.ServiceScriptsCanceled += RestoreInputForCanceledScripts;
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            if (_scripts != null)
                _scripts.ServiceScriptsCanceled -= RestoreInputForCanceledScripts;
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        internal event Action<int, int> LeaderSelected;

        private void SelectLeader(PlayerActorId actor, bool reselect = false)
        {
            if (_playerActor == actor && !reselect)
                return;

            int previous = (int)_playerActor;
            _playerActor = actor;
            LeaderSelected?.Invoke(previous, (int)actor);
        }

        public int GetPlayerActorId()
        {
            return (int)_playerActor;
        }

        public bool IsPlayerActorControlEnabled()
        {
            return _playerActorControlEnabled && _actorControlLockers.Count == 0;
        }

        internal bool IsPlayerActorControlEnabledExcept(Guid owner) =>
            _playerActorControlEnabled && _actorControlLockers.All(locker => locker == owner);

        internal void AddControlLocker(Guid owner) => _actorControlLockers.Add(owner);

        internal void RemoveControlLocker(Guid owner) => _actorControlLockers.Remove(owner);

        public bool IsPlayerInputEnabled()
        {
            return _playerInputEnabled;
        }

        public void Execute(PlayerEnableInputCommand command) =>
            SetPlayerInputEnabled(command.Enable != 0, _scripts?.GetCommandCallRoot(command));

#if PAL3A
        internal void ExecuteNativeFrameInput(PlayerEnableInputCommand command) =>
            SetPlayerInputEnabled(command.Enable == 1, _scripts?.GetCommandCallRoot(command));
#endif

        private void SetPlayerInputEnabled(bool enabled, PalScriptRunner owner)
        {
            if (owner == null)
            {
                _scriptInputChanges.Clear();
                _inputEnabledBeforeScripts = enabled;
            }
            else
            {
                // A completed call's most recent change becomes the baseline for newer calls.
                int completed = _scriptInputChanges.FindLastIndex(change => change.Owner.IsCompleted);
                if (completed >= 0)
                {
                    _inputEnabledBeforeScripts = _scriptInputChanges[completed].Enabled;
                    _scriptInputChanges.RemoveRange(0, completed + 1);
                }

                _scriptInputChanges.RemoveAll(change => ReferenceEquals(change.Owner, owner));
                _scriptInputChanges.Add((owner, enabled));
            }

            _playerInputEnabled = enabled;
        }

        private void RestoreInputForCanceledScripts(IReadOnlyList<PalScriptRunner> scripts)
        {
            if (_scriptInputChanges.RemoveAll(change => scripts.Contains(change.Owner)) > 0)
            {
                // Scene loading will apply this value when it binds player control to the destination.
                _playerInputEnabled = _scriptInputChanges.Count > 0
                    ? _scriptInputChanges[^1].Enabled
                    : _inputEnabledBeforeScripts;
            }
        }

        public void Execute(ScenePreLoadingNotification command)
        {
            // Need to set main actor as player actor for non-maze scenes
            if (command.NewSceneInfo.SceneType != SceneType.Maze && _playerActor != 0)
            {
#if PAL3A
                NativePoses.UnprovenSelection((int)_playerActor, 0);
#endif
                SelectLeader(0);
            }
        }

        public void Execute(ResetGameStateCommand command)
        {
            _playerActor = 0;

            _playerActorControlEnabled = true;
            _playerInputEnabled = false;
            _inputEnabledBeforeScripts = false;
            _scriptInputChanges.Clear();
            _actorControlLockers.Clear();

            LastKnownPosition = null;
            LastKnownTilePosition = null;
            LastKnownLayerIndex = null;
        }

#if PAL3A
        // Native CG uses its own current-role binding while the independent
        // stage owns the scene. Normal return selects0 before a real reload;
        // do not dispatch an entity activation cycle into the frozen old scene.
        internal void SelectNativeFrameReturnRoleZero()
        {
            SelectLeader(PlayerActorId.NanGongHuang);
            _playerActorControlEnabled = true;
        }
#endif

        public void Execute(ActorEnablePlayerControlCommand command)
        {
            if (Enum.IsDefined(typeof(PlayerActorId), command.ActorId))
            {
#if PAL3A
                // A20443FCF8 passes copy=true; modern rebinding opts out.
                if (command.CopiesNativePose())
                    NativePoses.CopyRole((int)_playerActor, command.ActorId);
#endif
                // A real 204 reselects the same actor. Binding a freshly
                // created scene entity must not run SetCtrl a second time.
                SelectLeader((PlayerActorId)command.ActorId, reselect: command.CopiesNativePose());
                _playerActorControlEnabled = true;
            }
            else
            {
                EngineLogger.LogWarning($"Cannot set actor [{command.ActorId}] as player actor");
            }
        }
    }
}
