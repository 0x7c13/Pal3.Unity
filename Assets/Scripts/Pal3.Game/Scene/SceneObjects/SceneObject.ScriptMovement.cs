// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using Core.Primitives;
    using Engine.Extensions;
    using UnityEngine;

    public abstract partial class SceneObject
    {
        private NativeObjectMovementQueue _scriptMovement;
        private Action<bool> _scriptMovementFill;
        private Action<Vector3> _scriptMovementPersist;

        internal NativeScriptObjectRestore ScriptMovementRestore
        {
            get; set;
        }

        // Also covers a carried object whose record is deliberately deferred
        // until an earlier platform's native OnLoad has updated its old layer.
        internal bool NativeStagedCarriedRestore
        {
            get; set;
        }

        internal bool UsesNativeScriptMovementRestore => ScriptMovementRestore != null || NativeStagedCarriedRestore;

        internal bool IgnoresNativeScriptSavedRecord => ScriptMovementRestore?.IgnoreSavedRecord == true;

        // Native m_pmap is independent of copied ObjectInfo.onlayer. Only an
        // explicit native map transfer changes this effective owner-map layer.
        internal int NativeMapLayer
        {
            get; set;
        }

#if PAL3A
        private byte _scriptMovementSpecialState;

        internal byte ScriptMovementSpecialState
        {
            get => this is StaticOrAnimatedObject { UsesNativeType17: true } animated
                ? animated.NativeType17Record.SubState : UsesNativeChest ? _nativeChest.SubState
                : this is WaterSurfaceObject { UsesNativeWater: true } water ? water.NativeWaterSubState : _scriptMovementSpecialState;
            set
            {
                if (this is StaticOrAnimatedObject { UsesNativeType17: true } animated)
                    animated.NativeType17Record.SubState = value;
                else if (UsesNativeChest)
                    _nativeChest.SubState = value;
                else if (this is WaterSurfaceObject { UsesNativeWater: true } water)
                    water.NativeWaterSubState = value;
                else
                    _scriptMovementSpecialState = value;
            }
        }
#endif

        internal bool HasPendingScriptMovement => _scriptMovement?.HasPendingMovement == true;

        internal Vector3 ScriptMovementPosition => !_sceneObjectGameEntity.IsNullOrDisposed()
            ? _sceneObjectGameEntity.Transform.Position
            : RetainedRuntimePose?.Position ?? ObjectInfo.GameBoxPosition.ToUnityPosition();

        internal void EnqueueScriptMovement(Vector3 offset, float duration, Action<bool> fill, Action<Vector3> persist)
        {
            _scriptMovementFill = fill;
            _scriptMovementPersist = persist;
            ScriptMovementQueue().Enqueue(offset, duration);
        }

        internal void EnqueueScriptMovementDelay(float duration, Action callback) => ScriptMovementQueue().EnqueueDelay(duration, callback);

        private NativeObjectMovementQueue ScriptMovementQueue() =>
            _scriptMovement ??= new NativeObjectMovementQueue(() => ScriptMovementPosition, position =>
            {
                SetRuntimeMovementPosition(position);
                var updatedInfo = ObjectInfo;
                updatedInfo.GameBoxPosition = position.ToGameBoxPosition();
                ObjectInfo = updatedInfo;
                _scriptMovementPersist?.Invoke(position);
            }, clear => _scriptMovementFill?.Invoke(clear),
                () => (this as StaticOrAnimatedObject)?.EnterNativeType17Animation(),
                () => (this as StaticOrAnimatedObject)?.ConsumeNativeType17IsOver() == true,
                () => (this as StaticOrAnimatedObject)?.HoldNativeType17Animation());

        internal void EnqueueCommonAnimation(bool holdLast) => ScriptMovementQueue().EnqueueAnimation(holdLast);

        internal void SwitchCommonHead() => ScriptMovementQueue().OnSwitchCurrentHead();

        internal void TickScriptMovement(float deltaTime)
        {
            // Native hidden objects keep the queue without advancing its clock.
            if (IsActivated && !_sceneObjectGameEntity.IsNullOrDisposed())
                _scriptMovement?.Tick(deltaTime);
        }

        internal void DisposeScriptMovement() => _scriptMovement?.Clear();

        internal void ApplyScriptMovementRestore()
        {
            if (ScriptMovementRestore is not { } restore)
                return;
            if (this is StaticOrAnimatedObject { UsesNativeType17: true } animated)
            {
                animated.ApplyNativeType17Restore(restore);
                return;
            }
            if (restore.IgnoreSavedRecord)
                return;
#if PAL3A
            if (restore.SavedState.NativeChestRecord != null && UsesNativeChest)
            {
                BeginNativeChestRestore(restore);
                return;
            }
#endif
            ObjectInfo = restore.RuntimeInfo;
#if PAL3
            Quaternion restoredRotation = new GameBoxVector3(ObjectInfo.GameBoxXRotation,
                ObjectInfo.GameBoxYRotation, 0f).ToUnityQuaternion();
#elif PAL3A
            Quaternion restoredRotation = new GameBoxVector3(ObjectInfo.GameBoxXRotation,
                ObjectInfo.GameBoxYRotation, ObjectInfo.GameBoxZRotation).ToUnityQuaternion();
#endif
            if (!_sceneObjectGameEntity.IsNullOrDisposed())
                _sceneObjectGameEntity.Transform.Rotation = restoredRotation;
            else if (RetainedRuntimePose is { } retained)
                RetainedRuntimePose = new RuntimePose(retained.Position, restoredRotation, retained.ModelPath);
            // Generic flag0 copies Info but retains the render pose established
            // by Create/MoveTouched or an earlier object's OnLoad.
#if PAL3
            bool changesRender = ObjectInfo.ScriptMoved != 0 || (int)ObjectInfo.Type == 34;
#elif PAL3A
            bool changesRender = (int)ObjectInfo.Type is not (14 or 22) &&
                (ObjectInfo.ScriptMoved != 0 || (int)ObjectInfo.Type is 25 or 49 or 54);
#endif
            if (!restore.IgnoreSavedRecord && changesRender)
                SetRuntimeMovementPosition(restore.RenderPosition.ToUnityPosition());
#if PAL3A
            ScriptMovementSpecialState = restore.SpecialState;
            if (this is LiftingPlatformObject platform && !restore.IgnoreSavedRecord)
            {
                platform.RuntimeNonBlocking = ObjectInfo.IsNonBlocking != 0;
                platform.SyncNativePlatformLayer();
            }
#endif
        }

        internal void SetRuntimeMovementPosition(Vector3 position)
        {
            if (!_sceneObjectGameEntity.IsNullOrDisposed())
                _sceneObjectGameEntity.Transform.Position = position;
            else
            {
#if PAL3
                Quaternion authoredRotation = new GameBoxVector3(ObjectInfo.GameBoxXRotation, ObjectInfo.GameBoxYRotation, 0f).ToUnityQuaternion();
#elif PAL3A
                Quaternion authoredRotation = new GameBoxVector3(ObjectInfo.GameBoxXRotation, ObjectInfo.GameBoxYRotation,
                    ObjectInfo.GameBoxZRotation).ToUnityQuaternion();
#endif
                Quaternion rotation = RetainedRuntimePose?.Rotation ?? authoredRotation;
                RetainedRuntimePose = new RuntimePose(position, rotation, ModelFileVirtualPath);
            }
        }

        internal void SynchronizeNativeRuntimeRotation()
        {
#if PAL3
            Quaternion rotation = new GameBoxVector3(ObjectInfo.GameBoxXRotation, ObjectInfo.GameBoxYRotation, 0f).ToUnityQuaternion();
#elif PAL3A
            Quaternion rotation = new GameBoxVector3(ObjectInfo.GameBoxXRotation, ObjectInfo.GameBoxYRotation,
                ObjectInfo.GameBoxZRotation).ToUnityQuaternion();
#endif
            if (!_sceneObjectGameEntity.IsNullOrDisposed())
                _sceneObjectGameEntity.Transform.Rotation = rotation;
            else
                RetainedRuntimePose = new RuntimePose(ScriptMovementPosition, rotation, ModelFileVirtualPath);
        }
    }
}
