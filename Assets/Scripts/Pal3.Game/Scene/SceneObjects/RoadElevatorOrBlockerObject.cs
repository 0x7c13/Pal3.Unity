// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Scene.SceneObjects
{
    using System.Collections;
    using Common;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using UnityEngine;
    using Color = Core.Primitives.Color;

    [ScnSceneObject(SceneObjectType.RoadElevatorOrBlocker)]
    public sealed partial class RoadElevatorOrBlockerObject : SceneObject
    {
        private StandingPlatformController _platformController;
        private SceneObjectMeshCollider _meshCollider;

        private int _interactionCount;

        internal int InteractionCount
        {
            get => _interactionCount;
            set
            {
                _interactionCount = value;
                NotifyNativeMapChanged();
            }
        }

        public RoadElevatorOrBlockerObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
            IsPanguDrop = sceneInfo.IsCity("m18") &&
                string.Equals(objectInfo.Name, "_c.cvd", System.StringComparison.OrdinalIgnoreCase);
            var updatedInfo = ObjectInfo;
            updatedInfo.IsNonBlocking = objectInfo.GetParameterValue(5) > 0f ? (byte)1 : (byte)0;
            ObjectInfo = updatedInfo;
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated)
                return GetGameEntity();
            PrepareNativeRoad(resourceProvider);
            IGameEntity entity = base.Activate(resourceProvider, tintColor);
            if (_nativeStateKnown)
                UpdateNativeRoadCollisions();
            else
                ActivateLegacyRoadCollisions(entity);
            return entity;
        }

        private void ActivateLegacyRoadCollisions(IGameEntity entity)
        {
            Bounds bounds = GetMeshBounds();
            bounds.size += new Vector3(.6f, .2f, .6f);
            if (ObjectInfo.Parameters[4] == 1 && ObjectInfo.Parameters[5] == 1)
            {
                if (ObjectInfo.SwitchState == 1 && ModelType == SceneObjectModelType.CvdModel)
                {
                    var renderer = GetCvdModelRenderer();
                    renderer.SetCurrentTime(renderer.GetDefaultAnimationDuration());
                    _meshCollider = entity.AddComponent<SceneObjectMeshCollider>();
                }
            }
            else
            {
                _platformController = entity.AddComponent<StandingPlatformController>();
                _platformController.Init(bounds, ObjectInfo.LayerIndex);
                _meshCollider = entity.AddComponent<SceneObjectMeshCollider>();
                _meshCollider.Init(new Vector3(-.3f, -.8f, -.3f));
            }
        }

        // On both floors of M18 the falling drops close the path and
        // never supply a floor above or below the narrow walkway.
        internal bool IsPanguDrop
        {
            get;
        }

        private void UpdateNativeRoadCollisions()
        {
            if (!_nativeStateKnown || !IsActivated || GetGameEntity().IsNullOrDisposed())
                return;
            bool standing = !IsPanguDrop && RuntimeNonBlocking && InteractionCount > 0 && (InteractionCount & 1) != 0;
            if (!standing && _platformController != null)
            {
                _platformController.Destroy();
                _platformController = null;
            }
            // Native ordinary navigation owns type49 blocking. A raw mesh
            // box extends outside its shrunk/projected allocation footprint.
            // Keep the previous box only for the explicit legacy path.
            if (_meshCollider != null)
            {
                _meshCollider.Destroy();
                _meshCollider = null;
            }
            if (standing && _platformController == null)
            {
                Bounds bounds = GetMeshBounds();
                bounds.center = new Vector3(bounds.center.x, 2f / 20f, bounds.center.z);
                bounds.size = new Vector3(bounds.size.x, 1f, bounds.size.z);
                _platformController = GetGameEntity().AddComponent<StandingPlatformController>();
                _platformController.NativeGroundPassability = QueryNativeRoadStanding;
                // Native GetHeight returns groundInfoY; actor render feet are
                // ground +2GB in A. Never substitute animated mesh.bounds.maxY.
                _platformController.Init(bounds, NativeMapLayer,
                    groundHeightOverride: () => ObjectInfo.GameBoxPosition.Y.ToUnityYPosition() + 2f / 20f);
            }
        }

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => false;

        public override IEnumerator InteractAsync(InteractionContext context)
        {
            EnqueueNativeRoadInteraction(context);
            yield break;
        }

        public override void Deactivate()
        {
            if (_platformController != null)
            {
                _platformController.Destroy();
                _platformController = null;
            }
            if (_meshCollider != null)
            {
                _meshCollider.Destroy();
                _meshCollider = null;
            }
            // Visibility is not ClearChain: hidden motion/actions keep running.
            base.Deactivate();
        }
    }
}
#endif
