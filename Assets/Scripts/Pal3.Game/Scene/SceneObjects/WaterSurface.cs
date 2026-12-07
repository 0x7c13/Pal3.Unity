// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using System.Collections;
    using Common;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Engine.Animation;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Services;
    using State;

    using Vector3 = UnityEngine.Vector3;

    [ScnSceneObject(SceneObjectType.WaterSurface)]
    public sealed class WaterSurfaceObject : SceneObject
    {
        private GameScene _nativeScene;
        private NativeSceneCounterState _process;
        private NativeSceneObjectRecord _nativeRecord;
        private NativeWaterMotion _motion;
        private GameScene _legacyScene;
        private object _legacyOwner;

        internal bool UsesLegacyWaterCheckpoint => _legacyScene != null;

        internal bool UsesNativeWater => _nativeRecord != null;

        internal int NativeInteractionState => _nativeRecord?.InteractionState ?? 0;

        internal bool HasNativeWaterMotion => _motion != null;

        internal byte NativeWaterSubState
        {
            get => _nativeRecord.SubObject[0x1C];
            set => _nativeRecord.SubObject[0x1C] = value;
        }

        public WaterSurfaceObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
        }

        internal void BindNativeWater(GameScene scene, NativeSceneCounterState process)
        {
            if (_nativeScene != null || _legacyScene != null)
                throw new InvalidOperationException("A water allocation is already bound.");
            _nativeScene = scene ?? throw new ArgumentNullException(nameof(scene));
            _process = process ?? throw new ArgumentNullException(nameof(process));
            ProjectNativeWaterHeight();
            _nativeRecord = new NativeSceneObjectRecord
            {
                Info = NativeObjectInfo.Copy(ObjectInfo),
                SubObject = new byte[36],
            };
        }

        internal void BindLegacyWaterCheckpoint(GameScene scene)
        {
            if (_nativeScene != null || _legacyScene != null)
                throw new InvalidOperationException("A water allocation is already bound.");
            _legacyScene = scene ?? throw new ArgumentNullException(nameof(scene));
        }

        private void ProjectNativeWaterHeight()
        {
            int count = _process.RequireValue();
            double offset = (double)count * ObjectInfo.GetParameterValue(1);
            float height = (float)(ObjectInfo.GetParameterValue(0) < 0f
                ? (double)ObjectInfo.GameBoxPosition.Y - offset
                : (double)ObjectInfo.GameBoxPosition.Y + offset);
            var updatedInfo = ObjectInfo;
            updatedInfo.GameBoxPosition.Y = height;
            ObjectInfo = updatedInfo;
            SetRuntimeMovementPosition(ObjectInfo.GameBoxPosition.ToUnityPosition());
        }

        internal NativeSceneObjectRecord CaptureNativeWaterRecord()
        {
            if (_nativeRecord == null)
                throw new InvalidOperationException("The native water allocation has not been bound.");
            NativeSceneObjectRecord result = _nativeRecord.Copy();
            result.Info = NativeObjectInfo.Copy(ObjectInfo);
            return result;
        }

        internal void RestoreNativeWaterRecord(NativeSceneObjectRecord saved)
        {
            if (_nativeRecord == null || saved == null || !saved.IsValid() ||
                (int)saved.Info.Type != 53 || saved.Info.Id != ObjectInfo.Id)
                throw new ArgumentException("Invalid native water record.", nameof(saved));
            CancelNativeWaterActions();
            _nativeRecord = saved.Copy();
            ObjectInfo = NativeObjectInfo.Copy(saved.Info);
            // Native OnLoad applies this to the saved Info itself. Neither
            // SceneOut nor SaveScene normalizes the already moved position.
            ProjectNativeWaterHeight();
            SynchronizeNativeRuntimeRotation();
        }

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => UsesLegacyWaterCheckpoint;

        public override IEnumerator InteractAsync(InteractionContext context)
        {
            if (UsesLegacyWaterCheckpoint)
            {
                yield return InteractLegacyWaterCheckpointAsync(context);
                yield break;
            }
            // Direct player interaction is touch1. Linked/124 dispatch uses
            // touch2, which is the only native type53 admission.
            if (!context.StartedByPlayer || context.InitObjectId != ObjectInfo.Id)
                EnqueueNativeWaterInteraction(context);
            yield break;
        }

        private IEnumerator InteractLegacyWaterCheckpointAsync(InteractionContext context)
        {
            GameScene scene = _legacyScene;
            IGameEntity entity = GetGameEntity();
            bool HasCurrentAllocation() => scene != null &&
                ReferenceEquals(context.CurrentScene, scene) && IsActivated && !entity.IsNullOrDisposed() &&
                ReferenceEquals(GetGameEntity(), entity) && scene.ContainsNativeAllocation(this) &&
                ReferenceEquals(scene.GetSceneObject(ObjectInfo.Id), this) &&
                ReferenceEquals(ServiceLocator.GetExisting<SceneManager>()?.GetCurrentScene(), scene);
            if (_legacyOwner != null || !HasCurrentAllocation())
                yield break;

            object owner = new();
            _legacyOwner = owner;
            bool IsCurrent() => ReferenceEquals(owner, _legacyOwner) && HasCurrentAllocation();
            IEnumerator animation = null;
            try
            {
                if (!IsInteractableBasedOnTimesCount() || !IsCurrent())
                    yield break;
                PlaySfxIfAny();
                if (!IsCurrent())
                    yield break;

                // Old remake v2 animated only the runtime transform: fixed four Unity units,
                // three game seconds, Sine. It saved hidden state, not Info.Y or a global count.
                Vector3 destination = entity.Transform.Position + new Vector3(0f, -4f, 0f);
                animation = entity.Transform.MoveAsync(destination, 3f, AnimationCurveType.Sine);
                bool completed = false;
                while (IsCurrent())
                {
                    // Drive the actual engine iterator so ownership is checked before every write,
                    // including its final pose and extra terminal yield. Do not duplicate its curve.
                    if (!animation.MoveNext())
                    {
                        completed = true;
                        break;
                    }
                    yield return animation.Current;
                }
                if (completed && IsCurrent())
                    ChangeAndSaveActivationState(false);
            }
            finally
            {
                try
                {
                    (animation as IDisposable)?.Dispose();
                }
                finally
                {
                    if (ReferenceEquals(owner, _legacyOwner))
                        _legacyOwner = null;
                }
            }
        }

        internal void EnqueueNativeWaterInteraction(InteractionContext context)
        {
            if (_nativeRecord == null || !ReferenceEquals(context.CurrentScene, _nativeScene) ||
                !_nativeScene.ContainsNativeAllocation(this) || ObjectInfo.Times == 0 ||
                _nativeRecord.InteractionState != 0)
                return;
            // Validate the genuine process state before accepting any work.
            // A legacy snapshot with missing metadata must not invent zero.
            _process.RequireValue();
            var motion = new NativeWaterMotion(ObjectInfo.GetParameterValue(0), ObjectInfo.GetParameterValue(1));
            _nativeRecord.InteractionState = 1;
            _motion = motion;
            // Sound is dispatched synchronously by InterAct; the motion's
            // first callback waits for the next actual object-action update.
            PlaySfxIfAny();
            PersistNativeWaterState();
        }

        internal void TickNativeWaterActions(GameScene scene, float objectDelta)
        {
            if (_motion == null || !ReferenceEquals(scene, _nativeScene) || !scene.ContainsNativeAllocation(this))
                return;
            _process.RequireValue();
            GameBoxVector3 position = ObjectInfo.GameBoxPosition;
            bool finished = _motion.Advance(ref position, objectDelta);
            var updatedInfo = ObjectInfo;
            updatedInfo.GameBoxPosition = position;
            ObjectInfo = updatedInfo;
            SetRuntimeMovementPosition(position.ToUnityPosition());
            if (finished)
            {
                // Native terminal ordering: correct/write position, increment
                // the process DWORD, clear busy, then finish the action.
                _process.CompleteMotion();
                _nativeRecord.InteractionState = 0;
                _motion = null;
            }
            PersistNativeWaterState();
        }

        internal void CancelNativeWaterActions()
        {
            _motion = null;
            // A retired iterator must neither hide a replacement nor clear a newer legacy owner.
            _legacyOwner = null;
        }

        internal void PersistNativeWaterState() => _nativeScene?.PersistNativeWaterState(this);
    }
}
#endif
