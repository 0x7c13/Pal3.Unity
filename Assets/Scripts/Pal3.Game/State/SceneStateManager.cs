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
    using Core.DataReader.Scn;
    using Core.Primitives;

    [UnityEngine.Scripting.Preserve]
    public sealed record SceneObjectStateOverride
    {
        // In-game state overrides
        public bool? IsActivated { get; set; }

        // ScnObjectInfo overrides
        public byte? SwitchState { get; set; }
        public byte? TimesCount { get; set; }
        public byte? LayerIndex { get; set; }
        public GameBoxVector3? GameBoxPosition { get; set; }
        public float? GameBoxYRotation { get; set; }

        // Special object states
        #if PAL3
        public int? BidirectionalPushableObjectState { get; set; }

        public bool? StoryAnimationStarted
        {
            get; set;
        }
        #elif PAL3A
        public byte? ChestState
        {
            get; set;
        }

        public int? ThreePhaseSwitchPreviousState { get; set; }
        public int? ThreePhaseSwitchCurrentState { get; set; }

        public GameBoxVector3? ThreePhaseBridgeMotionOrigin
        {
            get; set;
        }
        #endif

        internal SceneObjectStateOverride Copy() => this with { };

        public ScnObjectInfo ApplyOverrides(ScnObjectInfo objectInfo)
        {
            if (SwitchState.HasValue) objectInfo.SwitchState = SwitchState.Value;
            if (TimesCount.HasValue) objectInfo.Times = TimesCount.Value;
            if (LayerIndex.HasValue) objectInfo.LayerIndex = LayerIndex.Value;
            if (GameBoxPosition.HasValue) objectInfo.GameBoxPosition = GameBoxPosition.Value;
            if (GameBoxYRotation.HasValue) objectInfo.GameBoxYRotation = GameBoxYRotation.Value;
            return objectInfo;
        }

        public IEnumerable<ICommand> ToCommands((string cityName, string sceneName, int objectId) info)
        {
            if (IsActivated.HasValue)
            {
                yield return new SceneSaveGlobalObjectActivationStateCommand(
                    info.cityName, info.sceneName, info.objectId, IsActivated.Value);
            }
            if (SwitchState.HasValue)
            {
                yield return new SceneSaveGlobalObjectSwitchStateCommand(
                    info.cityName, info.sceneName, info.objectId, SwitchState.Value);
            }
            if (TimesCount.HasValue)
            {
                yield return new SceneSaveGlobalObjectTimesCountCommand(
                    info.cityName, info.sceneName, info.objectId, TimesCount.Value);
            }
            if (LayerIndex.HasValue)
            {
                yield return new SceneSaveGlobalObjectLayerIndexCommand(
                    info.cityName, info.sceneName, info.objectId, LayerIndex.Value);
            }
            if (GameBoxPosition.HasValue)
            {
                yield return new SceneSaveGlobalObjectPositionCommand(
                    info.cityName, info.sceneName, info.objectId,
                    GameBoxPosition.Value.X, GameBoxPosition.Value.Y, GameBoxPosition.Value.Z);
            }
            if (GameBoxYRotation.HasValue)
            {
                yield return new SceneSaveGlobalObjectYRotationCommand(
                    info.cityName, info.sceneName, info.objectId, GameBoxYRotation.Value);
            }
            #if PAL3
            if (BidirectionalPushableObjectState.HasValue)
            {
                yield return new SceneSaveGlobalBidirectionalPushableObjectStateCommand(
                    info.cityName, info.sceneName, info.objectId, BidirectionalPushableObjectState.Value);
            }
            #elif PAL3A
            if (ThreePhaseSwitchPreviousState.HasValue && ThreePhaseSwitchCurrentState.HasValue)
            {
                yield return new SceneSaveGlobalThreePhaseSwitchStateCommand(
                    info.cityName, info.sceneName, info.objectId,
                    ThreePhaseSwitchPreviousState.Value, ThreePhaseSwitchCurrentState.Value);
            }
            #endif
        }
    }

    public sealed class SceneStateManager : IDisposable,
        ICommandExecutor<SceneSaveGlobalObjectActivationStateCommand>,
        ICommandExecutor<SceneSaveGlobalObjectSwitchStateCommand>,
        ICommandExecutor<SceneSaveGlobalObjectTimesCountCommand>,
        ICommandExecutor<SceneSaveGlobalObjectLayerIndexCommand>,
        ICommandExecutor<SceneSaveGlobalObjectPositionCommand>,
        ICommandExecutor<SceneSaveGlobalObjectYRotationCommand>,
        #if PAL3
        ICommandExecutor<SceneSaveGlobalBidirectionalPushableObjectStateCommand>,
        #elif PAL3A
        ICommandExecutor<SceneSaveGlobalThreePhaseSwitchStateCommand>,
        #endif
        ICommandExecutor<ResetGameStateCommand>
    {
        private readonly Dictionary<(string cityName, string sceneName, int objectId), SceneObjectStateOverride>
            _sceneObjectStateOverrides = new ();

        private readonly Dictionary<(string City, string Scene, int Id), bool> _monsters = new();

        internal IEnumerable<SavedSceneMonster> CaptureMonsters()
        {
            foreach (var entry in _monsters)
            {
                var (city, scene, id) = entry.Key;
                yield return new SavedSceneMonster { City = city, Scene = scene, Id = id, Active = entry.Value };
            }
        }

        internal void RestoreMonsters(IEnumerable<SavedSceneMonster> monsters)
        {
            _monsters.Clear();
            foreach (SavedSceneMonster state in monsters)
                SetMonsterActivation(state.City, state.Scene, state.Id, state.Active);
        }

        internal void SetMonsterActivation(string city, string scene, int id, bool active) =>
            _monsters[(city.ToLowerInvariant(), scene.ToLowerInvariant(), id)] = active;

        internal bool TryGetMonsterActivation(ScnSceneInfo scene, int id, out bool active) =>
            _monsters.TryGetValue((scene.CityName.ToLowerInvariant(), scene.SceneName.ToLowerInvariant(), id), out active);

        public SceneStateManager()
        {
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        public Dictionary<(string cityName, string sceneName, int objectId), SceneObjectStateOverride> GetSceneObjectStateOverrides()
        {
            return _sceneObjectStateOverrides;
        }

        internal void RestoreOverrides(IEnumerable<SavedSceneObject> items)
        {
            _sceneObjectStateOverrides.Clear();
            foreach (SavedSceneObject item in items)
            {
                var key = (item.City.ToLowerInvariant(), item.Scene.ToLowerInvariant(), item.Id);
                _sceneObjectStateOverrides.Add(key, item.State.Copy());
            }
        }

        public bool TryGetSceneObjectStateOverride(string cityName,
            string sceneName,
            int objectId,
            out SceneObjectStateOverride stateOverride)
        {
            (string, string, int objectId) key = (cityName.ToLowerInvariant(), sceneName.ToLowerInvariant(), objectId);
            if (_sceneObjectStateOverrides.TryGetValue(key, out SceneObjectStateOverride objectStateOverride))
            {
                stateOverride = objectStateOverride;
                return true;
            }
            else
            {
                stateOverride = default;
                return false;
            }
        }

        private void InitKeyIfNotExists((string cityName, string sceneName, int objectId) key)
        {
            _sceneObjectStateOverrides.TryAdd(key, new SceneObjectStateOverride());
        }

#if PAL3A
        internal void SetChestState(ScnSceneInfo scene, int objectId, byte state)
        {
            var key = (scene.CityName.ToLowerInvariant(), scene.SceneName.ToLowerInvariant(), objectId);
            InitKeyIfNotExists(key);
            _sceneObjectStateOverrides[key].ChestState = state;
        }
#endif

        public void Execute(SceneSaveGlobalObjectActivationStateCommand command)
        {
            (string, string, int ObjectId) key = (command.CityName.ToLowerInvariant(), command.SceneName.ToLowerInvariant(), command.ObjectId);
            InitKeyIfNotExists(key);
            _sceneObjectStateOverrides[key].IsActivated = command.IsActivated;
        }

        public void Execute(SceneSaveGlobalObjectSwitchStateCommand command)
        {
            (string, string, int ObjectId) key = (command.CityName.ToLowerInvariant(), command.SceneName.ToLowerInvariant(), command.ObjectId);
            InitKeyIfNotExists(key);
            _sceneObjectStateOverrides[key].SwitchState = command.SwitchState;
        }

        public void Execute(SceneSaveGlobalObjectTimesCountCommand command)
        {
            (string, string, int ObjectId) key = (command.CityName.ToLowerInvariant(), command.SceneName.ToLowerInvariant(), command.ObjectId);
            InitKeyIfNotExists(key);
            _sceneObjectStateOverrides[key].TimesCount = command.TimesCount;
        }

        public void Execute(SceneSaveGlobalObjectLayerIndexCommand command)
        {
            (string, string, int ObjectId) key = (command.CityName.ToLowerInvariant(), command.SceneName.ToLowerInvariant(), command.ObjectId);
            InitKeyIfNotExists(key);
            _sceneObjectStateOverrides[key].LayerIndex = command.LayerIndex;
        }

        public void Execute(SceneSaveGlobalObjectPositionCommand command)
        {
            (string, string, int ObjectId) key = (command.CityName.ToLowerInvariant(), command.SceneName.ToLowerInvariant(), command.ObjectId);
            InitKeyIfNotExists(key);
            _sceneObjectStateOverrides[key].GameBoxPosition =
                new GameBoxVector3(command.GameBoxXPosition, command.GameBoxYPosition, command.GameBoxZPosition);
        }

        public void Execute(SceneSaveGlobalObjectYRotationCommand command)
        {
            (string, string, int ObjectId) key = (command.CityName.ToLowerInvariant(), command.SceneName.ToLowerInvariant(), command.ObjectId);
            InitKeyIfNotExists(key);
            _sceneObjectStateOverrides[key].GameBoxYRotation = command.GameBoxYRotation;
        }

        #if PAL3
        internal void MarkStoryAnimationStarted(ScnSceneInfo scene, int objectId)
        {
            var key = (scene.CityName.ToLowerInvariant(), scene.SceneName.ToLowerInvariant(), objectId);
            InitKeyIfNotExists(key);
            _sceneObjectStateOverrides[key].StoryAnimationStarted = true;
        }

        public void Execute(SceneSaveGlobalBidirectionalPushableObjectStateCommand command)
        {
            (string, string, int ObjectId) key = (command.CityName.ToLowerInvariant(), command.SceneName.ToLowerInvariant(), command.ObjectId);
            InitKeyIfNotExists(key);
            _sceneObjectStateOverrides[key].BidirectionalPushableObjectState = command.State;
        }
        #elif PAL3A
        public void Execute(SceneSaveGlobalThreePhaseSwitchStateCommand command)
        {
            (string, string, int ObjectId) key = (command.CityName.ToLowerInvariant(), command.SceneName.ToLowerInvariant(), command.ObjectId);
            InitKeyIfNotExists(key);
            _sceneObjectStateOverrides[key].ThreePhaseSwitchPreviousState = command.PreviousState;
            _sceneObjectStateOverrides[key].ThreePhaseSwitchCurrentState = command.CurrentState;
        }
        #endif

        public void Execute(ResetGameStateCommand command)
        {
            _sceneObjectStateOverrides.Clear();
            _monsters.Clear();
        }
    }
}