// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.State
{
    using System;
    using System.Collections.Generic;
    using Actor;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Primitives;

    [UnityEngine.Scripting.Preserve]
    public sealed record SceneObjectStateOverride
    {
        // In-game state overrides
        public bool? IsActivated
        {
            get; set;
        }

        // ScnObjectInfo overrides
        public byte? SwitchState
        {
            get; set;
        }

        public byte? TimesCount
        {
            get; set;
        }

        public byte? LayerIndex
        {
            get; set;
        }

        public GameBoxVector3? GameBoxPosition
        {
            get; set;
        }

        // A scripted carrier can be near one end but logically docked at
        // the other. Null lets older saves infer its stop from the live pose.
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public bool? NativeCarrierAtEnd
        {
            get; set;
        }

        // Null preserves older remake snapshots and non-opcode90 position
        // writes. Explicit zero is a native saved flag, not missing metadata.
        public uint? ScriptMoved
        {
            get; set;
        }

        public uint? ScriptActivated
        {
            get; set;
        }

        // Native archive eligibility for the explicit movement metadata. A
        // false live record is useful while moving but is not a saved object.
        public bool? ScriptMovementRecordEligible
        {
            get; set;
        }

#if PAL3A
        // Native SubObj.state, independently of ObjectInfo.siwtch.
        public byte? ScriptMovementSpecialState
        {
            get; set;
        }
#endif

        public float? GameBoxYRotation
        {
            get; set;
        }

        public float? GameBoxXRotation
        {
            get; set;
        }

        // Native lifting platforms remain passable after either endpoint was
        // reached, even when the visual switch later returns to its first state.
        public bool? LiftingPlatformNonBlocking
        {
            get; set;
        }

        public NativeType17ObjectRecord NativeType17Record
        {
            get; set;
        }

        internal bool HasNativeType17State => NativeType17Record != null;

        // Type 24 keeps Times even after pickup. A hidden object can also be
        // unclaimed, so neither its use count nor activation encodes the reward.
        // PAL3 small chests use the same terminal flag (SubObj.state == 2).
        [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
        public bool RewardCollected
        {
            get; set;
        }

        // Special object states
#if PAL3
        public int? BidirectionalPushableObjectState
        {
            get; set;
        }

        public int? RareChestFailures
        {
            get; set;
        }

        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public bool? RareChestCompleted
        {
            get; set;
        }

        public bool? StoryAnimationStarted
        {
            get; set;
        }
#elif PAL3A
        public float? GameBoxZRotation
        {
            get; set;
        }

        // The native interaction block is independent of Info.Times (uses left)
        // and Info.SwitchState. Zero is the initial counter and idle state.
        [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
        public int InteractionCount
        {
            get; set;
        }

        [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
        public int InteractionState
        {
            get; set;
        }

        internal static bool HasInteractionCounter(SceneObjectType type) =>
            type is SceneObjectType.Shakeable or SceneObjectType.ElementSwitch or SceneObjectType.Trap
                or SceneObjectType.Teapot or SceneObjectType.VirtualInvestigationTrigger or SceneObjectType.ToggleSwitch
                or SceneObjectType.PiranhaFlower or SceneObjectType.PaperweightDesk or SceneObjectType.RetractableBlocker
                or SceneObjectType.RotatingWall or SceneObjectType.SectorBridge;

        internal static bool HasInteractionAnimation(ScnObjectInfo info) =>
            info.Type is (SceneObjectType.Shakeable or SceneObjectType.ElementSwitch or SceneObjectType.ToggleSwitch
                or SceneObjectType.PiranhaFlower or SceneObjectType.SectorBridge) &&
            info.Name?.EndsWith(".cvd", StringComparison.OrdinalIgnoreCase) == true;

        public bool? InteractionAnimationCompleted
        {
            get; set;
        }

        // Native type14 model state is independent of Info.switch. Null keeps
        // older remake saves on their explicit switch-only compatibility path.
        public int? DoorInteractionCount
        {
            get; set;
        }

        public int? DoorInteractionState
        {
            get; set;
        }

        public byte? DoorSubState
        {
            get; set;
        }

        public bool? DoorNonBlocking
        {
            get; set;
        }

        public byte? ChestState
        {
            get; set;
        }

        public NativeSceneObjectRecord NativeWaterRecord
        {
            get; set;
        }

        public NativeChestObjectRecord NativeChestRecord
        {
            get; set;
        }

        // Chest and water records contain a complete Info, including zero values
        // that a sparse scene override would usually inherit from the SCN.
        internal void ApplyNativeInfo(ScnObjectInfo info)
        {
            ScriptMovementRecordEligible = true;
            IsActivated = info.InitActive != 0;
            GameBoxPosition = info.GameBoxPosition;
            GameBoxXRotation = info.GameBoxXRotation;
            GameBoxYRotation = info.GameBoxYRotation;
            GameBoxZRotation = info.GameBoxZRotation;
            ScriptActivated = info.ScriptActivated;
            ScriptMoved = info.ScriptMoved;
            LayerIndex = info.LayerIndex;
            SwitchState = info.SwitchState;
            TimesCount = info.Times;
        }

        public int? ThreePhaseSwitchPreviousState
        {
            get; set;
        }

        public int? ThreePhaseSwitchCurrentState
        {
            get; set;
        }

        public NativeThreePhaseObjectRecord NativeThreePhaseRecord
        {
            get; set;
        }

        public GameBoxRect? NativeThreePhaseStoredRect
        {
            get; set;
        }

        internal bool HasNativeThreePhaseState =>
            NativeThreePhaseRecord != null || NativeThreePhaseStoredRect.HasValue;

        public int? RoadMechanismInteractionCount
        {
            get; set;
        }

        // Only these new fields opt a road record into native restoration.
        // Count-only records were also written by older remake versions.
        public int? RoadInteractionState
        {
            get; set;
        }

        public bool? RoadNonBlocking
        {
            get; set;
        }

        internal bool HasNativeRoadState => RoadInteractionState.HasValue || RoadNonBlocking.HasValue;

        internal bool HasCompleteNativeRoadState => HasNativeRoadState &&
            RoadMechanismInteractionCount.HasValue && RoadInteractionState.HasValue &&
            RoadNonBlocking.HasValue && InteractionAnimationCompleted.HasValue &&
            ScriptMovementSpecialState.HasValue;

        public GameBoxVector3? ThreePhaseBridgeMotionOrigin
        {
            get; set;
        }
#endif

#if PAL3
        // Old ARC imports hid completed chests but always retained a failure
        // count, even zero. Explicit script visibility and new hidden, unopened
        // records must survive. Share the same interpretation with import deduplication.
        internal SceneObjectStateOverride ResolveLegacyRareChest() =>
            RareChestFailures.HasValue && !RareChestCompleted.HasValue && IsActivated == false &&
            !ScriptActivated.HasValue && !ScriptMovementRecordEligible.HasValue
                ? this with
                {
                    RareChestCompleted = true,
                    IsActivated = null
                }
                : this;
#endif

        internal SceneObjectStateOverride Copy()
        {
            var copy = this with
            {
            };
            copy.NativeType17Record = NativeType17Record?.Copy();
#if PAL3A
            copy.NativeThreePhaseRecord = NativeThreePhaseRecord?.Copy();
            copy.NativeChestRecord = NativeChestRecord?.Copy();
            copy.NativeWaterRecord = NativeWaterRecord?.Copy();
#endif
            return copy;
        }

        public ScnObjectInfo ApplyOverrides(ScnObjectInfo objectInfo)
        {
            if (SwitchState.HasValue)
                objectInfo.SwitchState = SwitchState.Value;
            if (TimesCount.HasValue)
                objectInfo.Times = TimesCount.Value;
            if (LayerIndex.HasValue)
                objectInfo.LayerIndex = LayerIndex.Value;
            if (GameBoxPosition.HasValue)
                objectInfo.GameBoxPosition = GameBoxPosition.Value;
            if (ScriptMoved.HasValue)
                objectInfo.ScriptMoved = ScriptMoved.Value;
            if (ScriptActivated.HasValue)
                objectInfo.ScriptActivated = ScriptActivated.Value;
            if (GameBoxYRotation.HasValue)
                objectInfo.GameBoxYRotation = GameBoxYRotation.Value;
            if (GameBoxXRotation.HasValue)
                objectInfo.GameBoxXRotation = GameBoxXRotation.Value;
            if (NativeType17Record is { } nativeType17 && objectInfo.Type == SceneObjectType.StaticOrAnimated)
            {
                objectInfo.IsNonBlocking = nativeType17.NonBlocking;
                if (IsActivated.HasValue)
                    objectInfo.InitActive = IsActivated.Value ? (byte)1 : (byte)0;
            }
            // These mechanisms change Info.active independently of command 85.
            // Restore the native value as well as the visible model on re-entry.
#if PAL3
            if (IsActivated.HasValue && objectInfo.Type is SceneObjectType.SpecialSwitch or SceneObjectType.WaterSurfaceRoadBlocker)
                objectInfo.InitActive = IsActivated.Value ? (byte)1 : (byte)0;
#elif PAL3A
            // Native type 25 accepts saved Info only for a positive parameter.
            // This includes the effects hidden directly by type 2 and 27.
            if (IsActivated.HasValue && (objectInfo.Type is SceneObjectType.Trap or SceneObjectType.PiranhaFlower
                or SceneObjectType.AutoTrigger or SceneObjectType.Climbable or SceneObjectType.LiftingPlatform ||
                (objectInfo.Type == SceneObjectType.General && objectInfo.GetParameterValue(0) > 0f)))
                objectInfo.InitActive = IsActivated.Value ? (byte)1 : (byte)0;
            if (NativeWaterRecord != null)
                return NativeObjectInfo.Copy(NativeWaterRecord.Info);
            if (NativeChestRecord != null)
                return NativeChestObjectRecord.CopyInfo(NativeChestRecord.Info);
            if (GameBoxZRotation.HasValue)
                objectInfo.GameBoxZRotation = GameBoxZRotation.Value;
            if (NativeThreePhaseRecord is { } native)
            {
                objectInfo.IsNonBlocking = native.NonBlocking;
                if (objectInfo.Type == SceneObjectType.ThreePhaseBridge)
                {
                    if (ThreePhaseBridgeMotionOrigin is { } origin)
                    {
                        // ScnObjectInfo is a value type containing shared arrays.
                        // Never replace saved origins in the cached SCN resource.
                        var raw = new float[6];
                        for (int i = 0; i < raw.Length; i++)
                            raw[i] = objectInfo.GetParameterValue(i);
                        raw[0] = origin.X;
                        raw[1] = origin.Y;
                        raw[2] = origin.Z;
                        objectInfo.RawParameters = raw;
                        objectInfo.Parameters = (int[])objectInfo.Parameters.Clone();
                        for (int i = 0; i < 3; i++)
                        {
                            // Only the compatibility integer view is bounded;
                            // native bridge consumers retain the exact floats.
                            objectInfo.Parameters[i] = raw[i] <= int.MinValue ? int.MinValue :
                                raw[i] >= int.MaxValue ? int.MaxValue : Convert.ToInt32(raw[i]);
                        }
                    }
                    if (NativeThreePhaseStoredRect is { } rect)
                        objectInfo.TileMapTriggerRect = rect;
                }
            }
#endif
            return objectInfo;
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
        ICommandExecutor<SceneSaveGlobalObjectAnimationCompletedCommand>,
        ICommandExecutor<SceneSaveGlobalObjectRotationCommand>,
#endif
        ICommandExecutor<ResetGameStateCommand>
    {
        private readonly Dictionary<(string cityName, string sceneName, int objectId), SceneObjectStateOverride>
            _sceneObjectStateOverrides = new();

        private readonly Dictionary<(string City, string Scene, int Id), bool> _monsters = new();

        private readonly Dictionary<int, ActorScaleAnimation> _mainActorScales = new();

        internal ActorScaleAnimation GetMainActorScale(int actorId)
        {
            if (!_mainActorScales.TryGetValue(actorId, out ActorScaleAnimation scale))
            {
                scale = new ActorScaleAnimation(1f);
                _mainActorScales.Add(actorId, scale);
            }
            return scale;
        }

        internal void RestoreMainActorScale(int actorId, float scale)
        {
            _mainActorScales[actorId] = new ActorScaleAnimation(scale);
        }

        internal bool? NativeType17Semantics
        {
            get; private set;
        } = true;

        internal bool UseNativeType17 => NativeType17Semantics == true;

        internal LegacySaveCompatibility Compatibility
        {
            get; private set;
        }

        internal void RestoreCompatibility(LegacySaveCompatibility compatibility)
        {
            if (!LegacySaveCompatibilityPolicy.IsAllowed(compatibility))
                throw new ArgumentOutOfRangeException(nameof(compatibility));
            Compatibility = compatibility;
        }

#if PAL3A
        internal bool UseLegacyWaterCheckpoint =>
            (Compatibility & LegacySaveCompatibility.WaterCheckpoint) != 0;
#endif

        internal void RestoreNativeType17Semantics(bool? semantics)
        {
            if (semantics == false)
                throw new ArgumentOutOfRangeException(nameof(semantics));
            NativeType17Semantics = semantics;
        }

#if PAL3A
        internal NativeThreePhaseProcessState NativeThreePhase { get; } = new();

        internal NativeEarthOrbState EarthOrb { get; } = new();

        internal NativeSceneCounterState NativeWater53 { get; } = new();

        // PAL3A SFLB_OnSceneChange clears the fog type but leaves gbFogParam.mode
        // intact, including when ghost hunting reloads the current room.
        internal int NativeFogFalloff
        {
            get; set;
        }

#endif

        internal NativeArchiveQueryLedger NativeArchiveQueries { get; } = new();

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

#if PAL3
        internal static (string City, string Room, int Id) DivineTreeMaster => Scene.ScenePatch.DivineTreeMaster;

        internal bool? NativeDivineTreeFlowersOpen
        {
            get; set;
        }

        internal bool DivineTreeFlowersOpen => NativeDivineTreeFlowersOpen ??
            (!_sceneObjectStateOverrides.TryGetValue(DivineTreeMaster, out var master) || master.SwitchState != 1);

        internal void RemoveSceneObjectStateOverride(ScnSceneInfo scene, int objectId)
        {
            _sceneObjectStateOverrides.Remove((scene.CityName.ToLowerInvariant(), scene.SceneName.ToLowerInvariant(), objectId));
        }
#endif

        internal void ResetTransientTriggerUses(ScnFile file)
        {
            // Old saves kept transient trigger uses and portal visibility.
            // Only repair an ordinary arrival with known history, never a
            // live checkpoint, a moved object or an actual archive row.
            var scene = file.SceneInfo;
            foreach (var info in file.ObjectInfos)
            {
                if (info.Type != SceneObjectType.AutoTrigger)
                    continue;
                var key = (scene.CityName.ToLowerInvariant(), scene.SceneName.ToLowerInvariant(), (int)info.Id);
                if (!_sceneObjectStateOverrides.TryGetValue(key, out var saved) ||
                    saved.ScriptMoved.HasValue || saved.ScriptMovementRecordEligible == true)
                    continue;
                bool spent = info.Times == 1 && saved.TimesCount == 0;
#if PAL3
                // Before ScriptActivated was serialized, IsActivated was the
                // only evidence of command 85. It qualifies a PAL3 trigger.
                if (!spent || saved.IsActivated.HasValue || saved.ScriptActivated > 0)
                    continue;
#elif PAL3A
                // Up to 0.88, command 85 wrote IsActivated even on transient
                // portals. Q04/6002 only opens the current one on arrival.
                bool opened = info.InitActive == 0 && saved.IsActivated == true && !saved.ScriptActivated.HasValue;
                if (!spent && !opened)
                    continue;
#endif
                if (NativeArchiveQueryEligibility.IsEligible(info, scene) ||
                    NativeArchiveQueries.Lookup(scene.CityName, scene.SceneName, info.Id).Status != NativeArchiveQueryStatus.Absent)
                    continue;

                if (spent)
                    saved.TimesCount = null;
#if PAL3A
                if (opened)
                    saved.IsActivated = null;
#endif
                if (saved == new SceneObjectStateOverride())
                    _sceneObjectStateOverrides.Remove(key);
            }
        }

        internal void RestoreOverrides(IEnumerable<SavedSceneObject> items)
        {
            _sceneObjectStateOverrides.Clear();
            foreach (SavedSceneObject item in items)
            {
                var key = (item.City.ToLowerInvariant(), item.Scene.ToLowerInvariant(), item.Id);
                var state = item.State.Copy();
#if PAL3
                state = state.ResolveLegacyRareChest();
#endif
                _sceneObjectStateOverrides.Add(key, state);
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

        internal void SetLiftingPlatformNonBlocking(ScnSceneInfo scene, int objectId, bool value)
        {
            var key = (scene.CityName.ToLowerInvariant(), scene.SceneName.ToLowerInvariant(), objectId);
            InitKeyIfNotExists(key);
            _sceneObjectStateOverrides[key].LiftingPlatformNonBlocking = value;
        }

        internal static bool IsNativeType17ArchiveEligible(ScnObjectInfo info)
        {
            if (info.Type != SceneObjectType.StaticOrAnimated)
                return false;
#if PAL3
            if (info.ScriptActivated != 0 || info.ScriptMoved != 0)
                return true;
#elif PAL3A
            if (info.ScriptMoved != 0)
                return true;
#endif
            return info.GetParameterValue(1) == 1f;
        }

        internal void SetNativeType17State(ScnSceneInfo scene, int objectId,
            NativeType17ObjectRecord record, ScnObjectInfo info, bool active, bool eligible)
        {
            if (!UseNativeType17)
                throw new InvalidOperationException("Legacy type17 sessions do not publish native object records.");
            if (record == null || !record.IsValid())
                throw new ArgumentException("Invalid native type17 logical state.", nameof(record));
            if (info.Id != objectId || info.Type != SceneObjectType.StaticOrAnimated)
                throw new ArgumentException("The native type17 record has the wrong object identity or type.", nameof(info));
            if (eligible != IsNativeType17ArchiveEligible(info))
                throw new ArgumentException("Native type17 archive eligibility must follow the original Info flags and parameter.", nameof(eligible));
            if (!float.IsFinite(info.GameBoxPosition.X) || !float.IsFinite(info.GameBoxPosition.Y) ||
                !float.IsFinite(info.GameBoxPosition.Z) || !float.IsFinite(info.GameBoxXRotation) ||
                !float.IsFinite(info.GameBoxYRotation))
                throw new ArgumentOutOfRangeException(nameof(info));
#if PAL3A
            if (!float.IsFinite(info.GameBoxZRotation))
                throw new ArgumentOutOfRangeException(nameof(info));
#endif
            var key = (scene.CityName.ToLowerInvariant(), scene.SceneName.ToLowerInvariant(), objectId);
            // Archive::SaveScene clears its former object list before adding
            // eligible records. Do not keep an unqualified live override for a
            // future room re-entry merely because it was visible while saving.
            if (!eligible)
            {
                _sceneObjectStateOverrides.Remove(key);
                return;
            }
            InitKeyIfNotExists(key);
            var saved = _sceneObjectStateOverrides[key];
            saved.NativeType17Record = record with
            {
                NonBlocking = info.IsNonBlocking
            };
            saved.IsActivated = active;
            saved.GameBoxPosition = info.GameBoxPosition;
            saved.GameBoxXRotation = info.GameBoxXRotation;
            saved.GameBoxYRotation = info.GameBoxYRotation;
            saved.ScriptActivated = info.ScriptActivated;
            saved.ScriptMoved = info.ScriptMoved;
            saved.ScriptMovementRecordEligible = true;
            saved.LayerIndex = info.LayerIndex;
            saved.SwitchState = info.SwitchState;
            saved.TimesCount = info.Times;
#if PAL3
            saved.StoryAnimationStarted = null;
#elif PAL3A
            saved.GameBoxZRotation = info.GameBoxZRotation;
            saved.ScriptMovementSpecialState = null;
#endif
        }

#if PAL3A
        // These are the live checkpoint fields, not published archive rows.
        // Keep the complete child coherent when common/scalar writers run.
        private static void UpdateNativeWaterInfo(SceneObjectStateOverride saved)
        {
            if (saved.NativeWaterRecord is not { } record)
                return;
            NativeSceneObjectRecord copy = record.Copy();
            ScnObjectInfo info = copy.Info;
            if (saved.IsActivated is { } active && active != (info.InitActive != 0))
                info.InitActive = active ? (byte)1 : (byte)0;
            if (saved.SwitchState is { } value)
                info.SwitchState = value;
            if (saved.TimesCount is { } times)
                info.Times = times;
            if (saved.LayerIndex is { } layer)
                info.LayerIndex = layer;
            if (saved.GameBoxPosition is { } position)
                info.GameBoxPosition = position;
            if (saved.ScriptMoved is { } moved)
                info.ScriptMoved = moved;
            if (saved.ScriptActivated is { } activated)
                info.ScriptActivated = activated;
            if (saved.GameBoxXRotation is { } x)
                info.GameBoxXRotation = x;
            if (saved.GameBoxYRotation is { } y)
                info.GameBoxYRotation = y;
            if (saved.GameBoxZRotation is { } z)
                info.GameBoxZRotation = z;
            if (saved.ScriptMovementSpecialState is { } subState)
            {
                copy.SubObject[0x1C] = subState;
                saved.ScriptMovementSpecialState = null;
            }
            copy.Info = info;
            saved.NativeWaterRecord = copy;
        }

        internal void DiscardNativeWaterCheckpoint(ScnSceneInfo scene, int objectId)
        {
            var key = (scene.CityName.ToLowerInvariant(), scene.SceneName.ToLowerInvariant(), objectId);
            NativeArchiveQueryResult published = NativeArchiveQueries.Lookup(scene.CityName, scene.SceneName, objectId);
            if (published.Status == NativeArchiveQueryStatus.Found && published.Record.Type == 53 &&
                published.Record.RuntimeRecord != null)
            {
                _sceneObjectStateOverrides[key] = published.Record.RuntimeRecord.ToWaterOverride();
            }
            else if (_sceneObjectStateOverrides.TryGetValue(key, out var live) && live.NativeWaterRecord != null)
            {
                // Keep Unknown archive provenance unknown; dropping the live
                // checkpoint never fabricates a known-absent archive record.
                _sceneObjectStateOverrides.Remove(key);
            }
        }

        internal void SetNativeWaterState(ScnSceneInfo scene, int objectId, NativeSceneObjectRecord record)
        {
            if (record == null || !record.IsValid() || (int)record.Info.Type != 53 || record.Info.Id != objectId)
                throw new ArgumentException("Invalid native water record.", nameof(record));
            var key = (scene.CityName.ToLowerInvariant(), scene.SceneName.ToLowerInvariant(), objectId);
            _sceneObjectStateOverrides[key] = record.ToWaterOverride();
        }

        internal void SetNativeDoorState(ScnSceneInfo scene, int objectId, int count, int state,
            byte subState, bool completed, bool nonBlocking)
        {
            var key = (scene.CityName.ToLowerInvariant(), scene.SceneName.ToLowerInvariant(), objectId);
            InitKeyIfNotExists(key);
            var saved = _sceneObjectStateOverrides[key];
            saved.DoorInteractionCount = count;
            saved.DoorInteractionState = state;
            saved.DoorSubState = subState;
            saved.InteractionAnimationCompleted = completed;
            saved.DoorNonBlocking = nonBlocking;
            // Native IfNeedSave accepts every stateful type14 independently
            // of its movement flag or a former position-only eligibility tag.
            saved.ScriptMovementRecordEligible = true;
        }

        internal void SetRoadMechanismInteractionCount(ScnSceneInfo scene, int objectId, int count)
        {
            var key = (scene.CityName.ToLowerInvariant(), scene.SceneName.ToLowerInvariant(), objectId);
            InitKeyIfNotExists(key);
            _sceneObjectStateOverrides[key].RoadMechanismInteractionCount = count;
        }

        internal void SetNativeRoadState(ScnSceneInfo scene, int objectId, int count, int state,
            byte subState, bool completed, bool nonBlocking, GameBoxVector3 currentInfoPosition)
        {
            if (!float.IsFinite(currentInfoPosition.X) || !float.IsFinite(currentInfoPosition.Y) ||
                !float.IsFinite(currentInfoPosition.Z))
                throw new ArgumentOutOfRangeException(nameof(currentInfoPosition));
            var key = (scene.CityName.ToLowerInvariant(), scene.SceneName.ToLowerInvariant(), objectId);
            InitKeyIfNotExists(key);
            var saved = _sceneObjectStateOverrides[key];
            saved.RoadMechanismInteractionCount = count;
            saved.RoadInteractionState = state;
            saved.ScriptMovementSpecialState = subState;
            saved.InteractionAnimationCompleted = completed;
            saved.RoadNonBlocking = nonBlocking;
            saved.GameBoxPosition = currentInfoPosition;
            // Native type49 is always eligible; its actions do not set the
            // independent opcode90 movement flag or Info.switch.
            saved.ScriptMovementRecordEligible = true;
        }

        internal void ApplyEarthOrbReset(ScnSceneInfo info, ScnObjectInfo[] objects)
        {
            if (!EarthOrb.Consume(info))
                return;

            foreach (ScnObjectInfo obj in objects)
            {
                if (obj.Type is not (SceneObjectType.MovableCarrier or SceneObjectType.RotatingWall))
                    continue;

                var key = (info.CityName.ToLowerInvariant(), info.SceneName.ToLowerInvariant(), (int)obj.Id);
                InitKeyIfNotExists(key);
                var state = _sceneObjectStateOverrides[key];
                if (obj.Type == SceneObjectType.MovableCarrier)
                {
                    // Earth Orb runs after OnLoad and resets both the logical
                    // stop and position. Path[0] can differ from SCN Info.pos.
                    state.NativeCarrierAtEnd = null;
                    if (obj.Path.GameBoxWaypoints is { Length: > 0 } path)
                        state.GameBoxPosition = path[0];
                }
                else
                {
                    // Reset all three original angles without clearing the
                    // wall's interaction count, activation or switch state.
                    state.GameBoxXRotation = obj.GameBoxXRotation;
                    state.GameBoxYRotation = obj.GameBoxYRotation;
                    state.GameBoxZRotation = obj.GameBoxZRotation;
                }
            }
        }

        internal void SetNativeThreePhaseState(ScnSceneInfo scene, int objectId,
            NativeThreePhaseObjectRecord record, byte subState, ScnObjectInfo info)
        {
            if (record == null || !record.IsValid())
                throw new ArgumentException("Invalid native three-phase record.", nameof(record));
            if (info.Id != objectId || info.Type is not (SceneObjectType.ThreePhaseBridge or SceneObjectType.ThreePhaseSwitch))
                throw new ArgumentException("The native three-phase record has the wrong object type or identity.", nameof(info));
            if (NativeThreePhase.IsLegacySession)
                throw new InvalidOperationException("Legacy three-phase sessions do not publish native object records.");
            if (!float.IsFinite(info.GameBoxPosition.X) || !float.IsFinite(info.GameBoxPosition.Y) ||
                !float.IsFinite(info.GameBoxPosition.Z) || !float.IsFinite(info.GameBoxXRotation) ||
                !float.IsFinite(info.GameBoxYRotation) || !float.IsFinite(info.GameBoxZRotation))
                throw new ArgumentOutOfRangeException(nameof(info));

            GameBoxVector3? origin = null;
            if (info.Type == SceneObjectType.ThreePhaseBridge)
            {
                origin = new GameBoxVector3(info.GetParameterValue(0), info.GetParameterValue(1), info.GetParameterValue(2));
                if (!float.IsFinite(origin.Value.X) || !float.IsFinite(origin.Value.Y) || !float.IsFinite(origin.Value.Z))
                    throw new ArgumentOutOfRangeException(nameof(info));
            }

            var key = (scene.CityName.ToLowerInvariant(), scene.SceneName.ToLowerInvariant(), objectId);
            InitKeyIfNotExists(key);
            var saved = _sceneObjectStateOverrides[key];
            saved.NativeThreePhaseRecord = record with
            {
                NonBlocking = info.IsNonBlocking
            };
            saved.ScriptMovementSpecialState = subState;
            saved.GameBoxPosition = info.GameBoxPosition;
            saved.GameBoxXRotation = info.GameBoxXRotation;
            saved.GameBoxYRotation = info.GameBoxYRotation;
            saved.GameBoxZRotation = info.GameBoxZRotation;
            saved.SwitchState = info.SwitchState;
            saved.TimesCount = info.Times;
            saved.LayerIndex = info.LayerIndex;
            saved.ScriptMoved = info.ScriptMoved;
            saved.ScriptMovementRecordEligible = true;
            saved.ThreePhaseBridgeMotionOrigin = origin;
            saved.NativeThreePhaseStoredRect = origin.HasValue ? info.TileMapTriggerRect : null;
            saved.ThreePhaseSwitchPreviousState = null;
            saved.ThreePhaseSwitchCurrentState = null;
        }

        internal void RecordInteraction(ScnSceneInfo scene, int objectId)
        {
            var key = (scene.CityName.ToLowerInvariant(), scene.SceneName.ToLowerInvariant(), objectId);
            InitKeyIfNotExists(key);
            var saved = _sceneObjectStateOverrides[key];
            saved.InteractionCount = unchecked(saved.InteractionCount + 1);
            saved.InteractionState = 0;
        }

        public void Execute(SceneSaveGlobalObjectAnimationCompletedCommand command)
        {
            var key = (command.CityName.ToLowerInvariant(), command.SceneName.ToLowerInvariant(), command.ObjectId);
            InitKeyIfNotExists(key);
            _sceneObjectStateOverrides[key].InteractionAnimationCompleted = command.Completed;
        }

        public void Execute(SceneSaveGlobalObjectRotationCommand command)
        {
            var key = (command.CityName.ToLowerInvariant(), command.SceneName.ToLowerInvariant(), command.ObjectId);
            InitKeyIfNotExists(key);
            var state = _sceneObjectStateOverrides[key];
            state.GameBoxXRotation = command.XRotation;
            state.GameBoxYRotation = command.YRotation;
            state.GameBoxZRotation = command.ZRotation;
#if PAL3A
            UpdateNativeWaterInfo(_sceneObjectStateOverrides[key]);
#endif
        }

        internal void SetNativeChestState(ScnSceneInfo scene, int objectId, NativeChestObjectRecord record, ScnObjectInfo info)
        {
            if (record == null || !record.IsValid() || record.Info.Id != objectId || record.Info.Type != info.Type)
                throw new ArgumentException("Invalid native chest record.", nameof(record));
            var key = (scene.CityName.ToLowerInvariant(), scene.SceneName.ToLowerInvariant(), objectId);
            InitKeyIfNotExists(key);
            var saved = _sceneObjectStateOverrides[key];
            saved.NativeChestRecord = record.Copy();
            saved.ChestState = record.SubState;
            saved.ApplyNativeInfo(record.Info);
            saved.ScriptMovementSpecialState = null;
        }

        internal void SetChestState(ScnSceneInfo scene, int objectId, byte state)
        {
            var key = (scene.CityName.ToLowerInvariant(), scene.SceneName.ToLowerInvariant(), objectId);
            InitKeyIfNotExists(key);
            _sceneObjectStateOverrides[key].ChestState = state;
        }
#endif

        internal void MarkRewardCollected(ScnSceneInfo scene, int objectId)
        {
            var key = (scene.CityName.ToLowerInvariant(), scene.SceneName.ToLowerInvariant(), objectId);
            InitKeyIfNotExists(key);
            var saved = _sceneObjectStateOverrides[key];
            saved.RewardCollected = true;
            saved.IsActivated = false;
        }

#if PAL3A
        internal void ForgetScriptActivation(ScnSceneInfo scene, int objectId)
        {
            // Older builds wrote 85 even for transient objects, sometimes
            // without ScriptActivated. A new 85 supersedes that visibility
            // (q02/ht 1301 -> 1302), but must leave unrelated progress alone.
            var key = (scene.CityName.ToLowerInvariant(), scene.SceneName.ToLowerInvariant(), objectId);
            if (!_sceneObjectStateOverrides.TryGetValue(key, out var saved))
                return;
            saved.IsActivated = null;
            saved.ScriptActivated = null;
            if (saved == new SceneObjectStateOverride())
                _sceneObjectStateOverrides.Remove(key);
        }
#endif

        internal void SaveScriptActivation(ScnSceneInfo scene, ScnObjectInfo info)
        {
            Execute(new SceneSaveGlobalObjectActivationStateCommand(
                scene.CityName, scene.SceneName, info.Id, info.InitActive != 0));
            var saved = _sceneObjectStateOverrides[(scene.CityName.ToLowerInvariant(), scene.SceneName.ToLowerInvariant(), info.Id)];
#if PAL3A
            // Complete object records publish their own Info as a unit.
            if (saved.NativeChestRecord != null || saved.NativeWaterRecord != null)
                return;
#endif
            saved.ScriptActivated = info.ScriptActivated;
        }

        public void Execute(SceneSaveGlobalObjectActivationStateCommand command)
        {
            (string, string, int ObjectId) key = (command.CityName.ToLowerInvariant(), command.SceneName.ToLowerInvariant(), command.ObjectId);
            InitKeyIfNotExists(key);
            _sceneObjectStateOverrides[key].IsActivated = command.IsActivated;
#if PAL3
            _sceneObjectStateOverrides[key].ScriptMovementRecordEligible = true;
#endif
#if PAL3A
            UpdateNativeWaterInfo(_sceneObjectStateOverrides[key]);
#endif
        }

        public void Execute(SceneSaveGlobalObjectSwitchStateCommand command)
        {
            (string, string, int ObjectId) key = (command.CityName.ToLowerInvariant(), command.SceneName.ToLowerInvariant(), command.ObjectId);
            InitKeyIfNotExists(key);
            _sceneObjectStateOverrides[key].SwitchState = command.SwitchState;
#if PAL3
            if (key == DivineTreeMaster)
                NativeDivineTreeFlowersOpen = null;
#elif PAL3A
            UpdateNativeWaterInfo(_sceneObjectStateOverrides[key]);
#endif
        }

        public void Execute(SceneSaveGlobalObjectTimesCountCommand command)
        {
            (string, string, int ObjectId) key = (command.CityName.ToLowerInvariant(), command.SceneName.ToLowerInvariant(), command.ObjectId);
            InitKeyIfNotExists(key);
            _sceneObjectStateOverrides[key].TimesCount = command.TimesCount;
#if PAL3A
            UpdateNativeWaterInfo(_sceneObjectStateOverrides[key]);
#endif
        }

        public void Execute(SceneSaveGlobalObjectLayerIndexCommand command)
        {
            (string, string, int ObjectId) key = (command.CityName.ToLowerInvariant(), command.SceneName.ToLowerInvariant(), command.ObjectId);
            InitKeyIfNotExists(key);
            _sceneObjectStateOverrides[key].LayerIndex = command.LayerIndex;
#if PAL3A
            UpdateNativeWaterInfo(_sceneObjectStateOverrides[key]);
#endif
        }

        public void Execute(SceneSaveGlobalObjectPositionCommand command)
        {
            (string, string, int ObjectId) key = (command.CityName.ToLowerInvariant(), command.SceneName.ToLowerInvariant(), command.ObjectId);
            InitKeyIfNotExists(key);
            // A mechanical arrival replaces the imported stop. Script motion
            // goes through SetScriptObjectMovement and keeps the logical stop.
            _sceneObjectStateOverrides[key].NativeCarrierAtEnd = null;
            _sceneObjectStateOverrides[key].GameBoxPosition =
                new GameBoxVector3(command.GameBoxXPosition, command.GameBoxYPosition, command.GameBoxZPosition);
#if PAL3A
            UpdateNativeWaterInfo(_sceneObjectStateOverrides[key]);
#endif
        }

        internal void SetScriptObjectMovement(ScnSceneInfo scene, int objectId, uint scriptMoved,
            GameBoxVector3? position = null, bool? recordEligible = null, bool? carrierAtEnd = null)
        {
            var key = (scene.CityName.ToLowerInvariant(), scene.SceneName.ToLowerInvariant(), objectId);
            InitKeyIfNotExists(key);
            _sceneObjectStateOverrides[key].ScriptMoved = scriptMoved;
            // Subsequent frame samples supply only a position, never a new stop.
            if (carrierAtEnd.HasValue)
                _sceneObjectStateOverrides[key].NativeCarrierAtEnd = carrierAtEnd;
            if (recordEligible.HasValue && _sceneObjectStateOverrides[key].ScriptMovementRecordEligible != true)
                _sceneObjectStateOverrides[key].ScriptMovementRecordEligible = recordEligible;
            if (position.HasValue)
                _sceneObjectStateOverrides[key].GameBoxPosition = position;
#if PAL3A
            UpdateNativeWaterInfo(_sceneObjectStateOverrides[key]);
#endif
        }

#if PAL3A
        internal void SetScriptObjectSpecialState(ScnSceneInfo scene, int objectId, byte state)
        {
            var key = (scene.CityName.ToLowerInvariant(), scene.SceneName.ToLowerInvariant(), objectId);
            InitKeyIfNotExists(key);
            _sceneObjectStateOverrides[key].ScriptMovementSpecialState = state;
#if PAL3A
            UpdateNativeWaterInfo(_sceneObjectStateOverrides[key]);
#endif
        }
#endif

        public void Execute(SceneSaveGlobalObjectYRotationCommand command)
        {
            (string, string, int ObjectId) key = (command.CityName.ToLowerInvariant(), command.SceneName.ToLowerInvariant(), command.ObjectId);
            InitKeyIfNotExists(key);
            _sceneObjectStateOverrides[key].GameBoxYRotation = command.GameBoxYRotation;
#if PAL3A
            UpdateNativeWaterInfo(_sceneObjectStateOverrides[key]);
#endif
        }

#if PAL3
        internal void SetRareChestFailures(ScnSceneInfo scene, int objectId, int failures)
        {
            var key = (scene.CityName.ToLowerInvariant(), scene.SceneName.ToLowerInvariant(), objectId);
            InitKeyIfNotExists(key);
            _sceneObjectStateOverrides[key].RareChestFailures = failures;
        }

        internal void CompleteRareChest(ScnSceneInfo scene, int objectId, int failures)
        {
            SetRareChestFailures(scene, objectId, failures);
            var key = (scene.CityName.ToLowerInvariant(), scene.SceneName.ToLowerInvariant(), objectId);
            _sceneObjectStateOverrides[key].RareChestCompleted = true;
        }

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
            _mainActorScales.Clear();
            NativeType17Semantics = true;
#if PAL3
            NativeDivineTreeFlowersOpen = null;
            Compatibility = LegacySaveCompatibility.None;
#elif PAL3A
            // Reset starts a new story, not a new native process. A missing
            // process counter stays unknown and keeps its explicit old mode.
            Compatibility = NativeWater53.Value.HasValue ? LegacySaveCompatibility.None :
                Compatibility & LegacySaveCompatibility.WaterCheckpoint;
            NativeThreePhase.ResetStoryPolicy();
            NativeFogFalloff = 0;
            EarthOrb.Restore(null);
#endif
            NativeArchiveQueries.Reset();
        }
    }
}
