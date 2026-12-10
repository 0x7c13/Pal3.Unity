// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3

namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using System.Collections;
    using Common;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Services;
    using State;

    using Bounds = UnityEngine.Bounds;
    using Color = Core.Primitives.Color;
    using Vector3 = UnityEngine.Vector3;

    [ScnSceneObject(SceneObjectType.DivineTreeFlower)]
    public sealed class DivineTreeFlowerObject : SceneObject
    {
        private StandingPlatformController _platformController;

        private readonly SceneStateManager _sceneStateManager;

        public DivineTreeFlowerObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
            _sceneStateManager = ServiceLocator.Instance.Get<SceneStateManager>();
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated) return GetGameEntity();

            bool isFlowerInOpenState;

            // The flower object state is controlled by the master flower located
            // in the scene m16 4
            if (_sceneStateManager.TryGetSceneObjectStateOverride(
                    "m16", "4", 22, out SceneObjectStateOverride state) &&
                state.SwitchState == 1)
            {
                isFlowerInOpenState = false;
                ModelFileVirtualPath = ModelFileVirtualPath.Replace("1.pol", "2.pol",
                    StringComparison.OrdinalIgnoreCase);
            }
            else
            {
                isFlowerInOpenState = true;
                ModelFileVirtualPath = ModelFileVirtualPath.Replace("2.pol", "1.pol",
                    StringComparison.OrdinalIgnoreCase);
            }

            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

            // Add a standing platform controller to the flower if it is in the open state
            if (isFlowerInOpenState)
            {
                const float nativeTileSize = 12f;
                Bounds modelBounds = GetPolyModelRenderer().GetMeshBounds();
                float tileSize = nativeTileSize.ToUnityDistance();
                // Original FillMapRect pads the unrotated model OBB by 1.5
                // tiles, truncates each dimension, then writes a tile circle.
                int radius = Math.Min((int)(modelBounds.size.x / tileSize + 1.5f),
                    (int)(modelBounds.size.z / tileSize + 1.5f)) / 2;
                var tilemap = ServiceLocator.Instance.Get<SceneManager>().GetCurrentScene().GetTilemap();
                // Include whole boundary cells and the offset between the
                // model center and its cell center, even after model rotation.
                float triggerSize = 2f * (radius + 1.5f) * tileSize;
                Bounds bounds = new()
                {
                    center = new Vector3(modelBounds.center.x, -1f, modelBounds.center.z),
                    size = new Vector3(triggerSize, 2f, triggerSize),
                };

                _platformController = sceneObjectGameEntity.AddComponent<StandingPlatformController>();
                // Native ground uses the flower's position, not the top of
                // its detection box. Keep the existing foot-contact inset.
                _platformController.Init(bounds, ObjectInfo.LayerIndex,
                    groundHeightOverride: () => sceneObjectGameEntity.Transform.Position.y - 0.05f);
                _platformController.StandablePositionPredicate = position =>
                {
                    if (!IsActivated || sceneObjectGameEntity.IsNullOrDisposed())
                        return false;
                    var transform = sceneObjectGameEntity.Transform;
                    Vector3 center = transform.Position + transform.Rotation * modelBounds.center;
                    var centerTile = tilemap.GetTilePosition(center, ObjectInfo.LayerIndex);
                    var tile = tilemap.GetTilePosition(position, ObjectInfo.LayerIndex);
                    return tilemap.IsTilePositionInsideTileMap(tile, ObjectInfo.LayerIndex) &&
                        (tile - centerTile).sqrMagnitude <= radius * radius;
                };
            }

            return sceneObjectGameEntity;
        }

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
            yield break;
        }

        public override void Deactivate()
        {
            if (_platformController != null)
            {
                _platformController.Destroy();
                _platformController = null;
            }

            base.Deactivate();
        }
    }
}

#endif
