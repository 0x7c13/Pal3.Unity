// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using System.Linq;
    using Common;
    using Core.DataReader.Cvd;
    using Core.Primitives;
    using Data;
    using Engine.Extensions;
    using Engine.Services;
    using Rendering.Renderer;
    using Script;
    using State;
    using UnityEngine;

    public sealed partial class StaticOrAnimatedObject
    {
        private NativeType17ObjectRecord _nativeType17Record = new();
        private NativeCvdPlaybackState _nativeType17Model;
        private bool _nativeType17Prepared;
        private double _nativeType17EngineDelta;

        private bool _usesNativeType17;

        internal bool UsesNativeType17
        {
            get => _usesNativeType17;
            private set
            {
                _usesNativeType17 = value;
                NotifyNativeMapChanged();
            }
        }

        internal NativeType17ObjectRecord NativeType17Record
        {
            get
            {
                _nativeType17Record.NonBlocking = ObjectInfo.IsNonBlocking;
                return _nativeType17Record;
            }
        }

        internal NativeCvdPlaybackState NativeType17Playback => _nativeType17Model;

        internal void PrepareNativeType17(GameResourceProvider resources, bool enabled)
        {
            if (_nativeType17Prepared)
                return;
            _nativeType17Prepared = true;
            UsesNativeType17 = enabled;
            if (!enabled)
                return;
            _nativeType17Record = new NativeType17ObjectRecord();
            if (ModelType == SceneObjectModelType.CvdModel)
            {
                _nativeType17Model = new NativeCvdPlaybackState(resources.GetGameResourceFile<CvdFile>(ModelFileVirtualPath));
                // MyMdl.Load obtains bounds at scale0, then returns at scale1.
                _nativeType17Model.Reset(0);
                _nativeType17Model.SetTimeScale(0);
                _nativeType17Model.Update(0);
                _nativeType17Model.Reset(0);
                _nativeType17Model.SetTimeScale(1);
                if (ObjectInfo.GetParameterValue(1) != 0f)
                {
                    _nativeType17Model.SetTimeScale(0);
                    _nativeType17Model.Reset(0);
                    _nativeType17Model.Update(0);
                }
            }
            // Create consumes for every nonempty17 model, not just CVDs that
            // later enter the random body. Hidden objects also pass here.
            if (!string.IsNullOrEmpty(ObjectInfo.Name))
                _nativeType17Record.SubVelocity = new GameBoxVector3(0, NativeType17Random.Next() % 10, 0);
            SynchronizeNativeType17Pose();
        }

        internal void CompleteNativeType17MapCreation()
        {
            if (!UsesNativeType17)
                return;
#if PAL3
            var updatedInfo = ObjectInfo;
            updatedInfo.IsNonBlocking = unchecked((byte)ObjectInfo.Parameters[0]);
            ObjectInfo = updatedInfo;
#elif PAL3A
            var updatedInfo = ObjectInfo;
            updatedInfo.IsNonBlocking = unchecked((byte)(int)ObjectInfo.GetParameterValue(0));
            ObjectInfo = updatedInfo;
#endif
            SynchronizeNativeType17Collision();
        }

        internal bool IsNativeType17ArchiveEligible
        {
            get
            {
#if PAL3
                if (ObjectInfo.ScriptActivated != 0)
                    return true;
#endif
                return ObjectInfo.ScriptMoved != 0 || ObjectInfo.GetParameterValue(1) == 1f;
            }
        }

        internal void CaptureNativeType17State()
        {
            if (!UsesNativeType17 || ServiceLocator.GetExisting<SceneManager>()
                    ?.GetCurrentScene()?.GetSceneObject(ObjectInfo.Id) != this)
                return;
            ServiceLocator.GetExisting<SceneStateManager>()
                ?.SetNativeType17State(SceneInfo, ObjectInfo.Id, NativeType17Record,
                    ObjectInfo, IsActivated, IsNativeType17ArchiveEligible);
        }

        internal void ApplyNativeType17Restore(NativeScriptObjectRestore restore)
        {
            if (!UsesNativeType17 || restore.IgnoreSavedRecord || restore.Type17Record is not { } saved)
                return;
            // A archive dispatcher copies model extra before Info and Sub.
#if PAL3A
            _nativeType17Record.InteractionCount = saved.InteractionCount;
            _nativeType17Record.InteractionState = saved.InteractionState;
            _nativeType17Record.AnimationCompleted = saved.AnimationCompleted;
#endif
            ObjectInfo = restore.RuntimeInfo;
            _nativeType17Record = saved.Copy();
            SynchronizeNativeType17Collision();
#if PAL3A
            if (saved.AnimationCompleted != 0 && _nativeType17Model != null)
            {
                _nativeType17Model.Reset(-1);
                _nativeType17Model.SetTimeScale(0);
            }
#endif
            if (ObjectInfo.GetParameterValue(1) != 0f && saved.SubState == 1 && _nativeType17Model != null)
            {
                _nativeType17Model.Reset(-1);
                _nativeType17Model.SetTimeScale(0);
            }
            if (ObjectInfo.ScriptMoved != 0)
                SetRuntimeMovementPosition(ObjectInfo.GameBoxPosition.ToUnityPosition());
            SynchronizeNativeType17Rotation();
            // Synchronize only samples retained mesh time / cached transform;
            // OnLoad does not perform the Common7 holdLast Update(0).
            SynchronizeNativeType17Pose();
        }

        internal void TickNativeType17Model(double engineDelta)
        {
            if (!UsesNativeType17 || !IsActivated)
                return;
            _nativeType17EngineDelta = engineDelta;
            _nativeType17Model?.Update(engineDelta);
        }

        internal void TickNativeType17Body(float incomingDelta)
        {
            if (!UsesNativeType17 || !IsActivated)
                return;
            if (_nativeType17Model != null && ObjectInfo.GetParameterValue(1) == 0f)
            {
                switch (_nativeType17Record.SubBoxState)
                {
                    case 0:
                    {
                        GameBoxVector3 velocity = _nativeType17Record.SubVelocity;
                        velocity.X += incomingDelta;
                        if (velocity.X >= velocity.Y)
                        {
                            velocity.Y = NativeType17Random.Next() % 10 + 1;
                            velocity.X = 0;
                            _nativeType17Record.SubBoxState = 1;
                            _nativeType17Model.SetTimeScale(2);
                        }
                        _nativeType17Record.SubVelocity = velocity;
                        break;
                    }
                    case 1:
                        _nativeType17Model.SetTimeScale(2);
                        if (_nativeType17Model.ConsumeIsOver())
                        {
                            _nativeType17Record.SubBoxState = 0;
                            _nativeType17Model.Reset(0);
                            _nativeType17Model.SetTimeScale(0);
                        }
                        break;
                }
            }
            switch ((int)ObjectInfo.GetParameterValue(2))
            {
                case 1:
                {
                    _nativeType17Record.SubTime += incomingDelta;
                    Vector3 position = ScriptMovementPosition;
                    position.y = (ObjectInfo.GameBoxPosition.Y + MathF.Sin(_nativeType17Record.SubTime) * 6f).ToUnityYPosition();
                    SetRuntimeMovementPosition(position);
                    break;
                }
                case 2:
                {
                    var updatedInfo = ObjectInfo;
                    updatedInfo.GameBoxYRotation += incomingDelta * 80f;
                    ObjectInfo = updatedInfo;
                }
                    SynchronizeNativeType17Rotation();
                    break;
            }
            SynchronizeNativeType17Pose();
        }

        private void SynchronizeNativeType17Rotation() => SynchronizeNativeRuntimeRotation();

        private void SynchronizeNativeType17Collision()
        {
            if (!UsesNativeType17 || GetGameEntity().IsNullOrDisposed())
                return;
            var colliders = GetGameEntity().GetComponentsInChildren<SceneObjectMeshCollider>();
            if (ObjectInfo.IsNonBlocking == 0)
            {
                if (!colliders.Any(collider => collider.enabled))
                    GetGameEntity().AddComponent<SceneObjectMeshCollider>();
            }
            else
            {
                foreach (var collider in colliders)
                {
                    collider.DisableNativeCollision();
                    collider.Destroy();
                }
            }
        }

        internal void SynchronizeNativeType17Pose()
        {
            if (!UsesNativeType17 || GetGameEntity().IsNullOrDisposed() || GetCvdModelRenderer() is not { } renderer || _nativeType17Model == null)
                return;
            renderer.StopCurrentAnimation();
            _nativeType17Model.Synchronize(renderer);
        }

        internal bool EnqueueNativeType17Interaction(InteractionContext context)
        {
            if (!UsesNativeType17 || context.CurrentScene?.GetSceneObject(ObjectInfo.Id) != this ||
                !ReferenceEquals(ServiceLocator.Instance.GetAllRegisteredServices().OfType<SceneManager>()
                    .FirstOrDefault()?.GetCurrentScene(), context.CurrentScene) ||
                context.StartedByPlayer && context.InitObjectId == ObjectInfo.Id || ObjectInfo.Times == 0)
                return false;
            bool isNull = !HasPendingScriptMovement && _nativeType17Record.SubState == 0;
#if PAL3A
            isNull |= _nativeType17Record.InteractionState == 0;
#endif
            if (!isNull)
                return false;
            EnqueueCommonAnimation(true);
            _nativeType17Record.SubState = 1;
            SwitchCommonHead();
            // Both native handlers reach their own-script tail only after a
            // successful17 interaction.124 and linked callers do not run it.
            if (ObjectInfo.ScriptId > 0 && ObjectInfo.ScriptId != ushort.MaxValue)
                ServiceLocator.Instance.Get<ScriptManager>().AddScript(ObjectInfo.ScriptId);
            return true;
        }

        internal void EnterNativeType17Animation()
        {
            _nativeType17Model?.Reset(0);
            _nativeType17Model?.SetTimeScale(2);
            SynchronizeNativeType17Pose();
        }

        internal bool ConsumeNativeType17IsOver()
        {
            if (_nativeType17Model != null)
                return _nativeType17Model.ConsumeIsOver();
            // Every authored P17 Fx is +3/MXFire. Its inherited native
            // CurrentState starts0 and MXFire never writes it, including
            // ChangeState: IsOver therefore remains false. Dispose/particle
            // lifetime is not the original state==-1 completion contract.
            if (GraphicsEffectType == Core.Contract.Enums.GraphicsEffectType.Fire)
                return false;
            if (GraphicsEffectType != Core.Contract.Enums.GraphicsEffectType.None)
                throw new NotSupportedException("This type17 Fx has no proven native state adapter.");
            // MyMdl's nonanimated POL/none release default returns TRUE.
            return true;
        }

        internal void HoldNativeType17Animation()
        {
            _nativeType17Model?.SetTimeScale(0);
            _nativeType17Model?.Reset(-1);
            _nativeType17Model?.Update(_nativeType17EngineDelta);
            SynchronizeNativeType17Pose();
        }

        internal void OpenNativeType17ScriptAnimation()
        {
            if (_nativeType17Model == null)
                return;
            _nativeType17Model.SetTimeScale(2);
            _nativeType17Model.Reset(0);
            _nativeType17Record.SubState = 2;
            SynchronizeNativeType17Pose();
            PlaySfxIfAny();
        }
    }
}
