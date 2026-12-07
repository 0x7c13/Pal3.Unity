// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using System.Linq;
    using Core.Contract.Enums;
    using Core.DataReader.Pol;
    using Core.DataReader.Scn;
    using Data;
    using Engine.Extensions;
    using Engine.Services;
    using GameSystems.Minimap;
    using State;
    using UnityEngine;

    public abstract class NativeThreePhaseObject : SceneObject
    {
        private NativeThreePhaseObjectRecord _record = new();
        private int _allocationOrdinal;
        private GameResourceProvider _nativeResources;
        private NativeMinimapObjectMap.NativeObb? _nativeRawBox;

        internal NativeThreePhaseProcessState NativeProcess
        {
            get; private set;
        }

        internal bool IsNativeThreePhase => NativeProcess?.IsLegacySession != true;

        internal NativeThreePhaseObjectRecord NativeThreePhaseRecord => _record with { NonBlocking = ObjectInfo.IsNonBlocking };

        internal int NativeInteractionState
        {
            get => _record.InteractionState;
            set => _record = _record with { InteractionState = value };
        }

        internal int NativePhase
        {
            get => NativeProcess?.ReadPhase(SceneInfo, _allocationOrdinal) ?? 0;
            set => NativeProcess?.WritePhase(SceneInfo, _allocationOrdinal, value);
        }

        protected NativeThreePhaseObject(ScnObjectInfo info, ScnSceneInfo scene)
            : base(CloneParameters(info), scene)
        {
            // Native Create initializes these model types as blocking. The
            // SCN cango byte is replaced before any saved record is copied.
            var updatedInfo = ObjectInfo;
            updatedInfo.IsNonBlocking = 0;
            ObjectInfo = updatedInfo;
        }

        private static ScnObjectInfo CloneParameters(ScnObjectInfo info)
        {
            info.Parameters = info.Parameters?.ToArray();
            info.RawParameters = info.RawParameters?.ToArray();
            return info;
        }

        internal void BindNativeThreePhase(NativeThreePhaseProcessState process, int allocationOrdinal)
        {
            NativeProcess = process;
            _allocationOrdinal = allocationOrdinal;
            NotifyNativeMapChanged();
        }

        internal void PrepareNativeThreePhase(GameResourceProvider resources)
        {
            _nativeResources = resources;
            if (!_nativeRawBox.HasValue && ModelType == SceneObjectModelType.PolModel && !string.IsNullOrEmpty(ModelFileVirtualPath))
                _nativeRawBox = NativeMinimapObjectMap.FromPol(resources.GetGameResourceFile<PolFile>(ModelFileVirtualPath));
        }

        internal bool TryGetNativeRawBox(out NativeMinimapObjectMap.NativeObb box)
        {
            if (!_nativeRawBox.HasValue && _nativeResources != null)
                PrepareNativeThreePhase(_nativeResources);
            box = _nativeRawBox.GetValueOrDefault();
            return _nativeRawBox.HasValue;
        }

        internal void RestoreNativeThreePhaseRecord(SceneObjectStateOverride state)
        {
            if (!IsNativeThreePhase || state?.NativeThreePhaseRecord == null)
                return;
            _record = state.NativeThreePhaseRecord.Copy();
            ScriptMovementSpecialState = state.ScriptMovementSpecialState ?? 0;
            var updatedInfo = ObjectInfo;
            updatedInfo.IsNonBlocking = _record.NonBlocking;
            ObjectInfo = updatedInfo;
        }

        internal void PersistNativeThreePhaseState()
        {
            if (!IsNativeThreePhase)
                return;
            var states = ServiceLocator.Instance.GetAllRegisteredServices().OfType<SceneStateManager>().FirstOrDefault();
            states?.SetNativeThreePhaseState(SceneInfo, ObjectInfo.Id, NativeThreePhaseRecord,
                ScriptMovementSpecialState, ObjectInfo);
        }

        internal void SetNativeAxisPosition(int axis, float value)
        {
            var position = ObjectInfo.GameBoxPosition;
            if (axis == 0)
                position.X = value;
            else if (axis == 1)
                position.Y = value;
            else
                position.Z = value;
            var updatedInfo = ObjectInfo;
            updatedInfo.GameBoxPosition = position;
            ObjectInfo = updatedInfo;
            SetRuntimeMovementPosition(position.ToUnityPosition());
        }

        internal void CaptureNativeAxisOrigin(int axis)
        {
            // The SCN arrays are shared references even though Info is a struct.
            // This instance already owns clones; never mutate the resource cache.
            var updatedInfo = ObjectInfo;
            updatedInfo.RawParameters ??= ObjectInfo.Parameters.Select(value => (float)value).ToArray();
            float value = axis == 0 ? updatedInfo.GameBoxPosition.X : axis == 1 ?
                updatedInfo.GameBoxPosition.Y : updatedInfo.GameBoxPosition.Z;
            updatedInfo.RawParameters[axis] = value;
            updatedInfo.Parameters[axis] = (int)MathF.Round(value);
            ObjectInfo = updatedInfo;
        }

        internal void SetNativeZRotation(float value)
        {
            var updatedInfo = ObjectInfo;
            updatedInfo.GameBoxZRotation = value;
            ObjectInfo = updatedInfo;
            SynchronizeNativeRuntimeRotation();
            PersistNativeThreePhaseState();
        }
    }
}
#endif
