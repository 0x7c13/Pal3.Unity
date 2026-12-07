// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Scene.SceneObjects
{
    using System.Linq;
    using Common;
    using Engine.Core.Abstraction;
    using Engine.Services;
    using GameSystems.Minimap;
    using UnityEngine;

    public sealed partial class ThreePhaseBridgeObject
    {
        internal void InitializeNativeStoredRect(GameScene scene, MinimapManager map)
        {
            if (IsNativeThreePhase && map != null && map.TryGetNativeThreePhaseStoredRect(scene, ObjectInfo.Id, out var rect))
            {
                var updatedInfo = ObjectInfo;
                updatedInfo.TileMapTriggerRect = rect;
                ObjectInfo = updatedInfo;
            }
        }

        internal void WriteNativeThreePhaseFootprint(GameScene scene, MinimapManager map)
        {
            if (map != null && map.UpdateNativeThreePhaseFootprint(scene, ObjectInfo.Id,
                    ObjectInfo.TileMapTriggerRect, out var next))
            {
                var updatedInfo = ObjectInfo;
                updatedInfo.TileMapTriggerRect = next;
                ObjectInfo = updatedInfo;
            }
            PersistNativeThreePhaseState();
        }

        private void ActivateNativeThreePhaseStanding(IGameEntity entity)
        {
            if (ObjectInfo.GetParameterValue(5) > 0f)
                return;
            _standingPlatformController = entity.AddComponent<StandingPlatformController>();
            _standingPlatformController.Init(GetMeshBounds(), ObjectInfo.LayerIndex,
                groundHeightOverride: () => NativeStandingHeight(entity.Transform.Position));
            _standingPlatformController.GroundHeightAtPosition = NativeStandingHeight;
            _standingPlatformController.NativeGroundPassability = position =>
            {
                var manager = ServiceLocator.Instance.GetAllRegisteredServices().OfType<SceneManager>().FirstOrDefault();
                GameScene scene = manager?.GetCurrentScene();
                var map = ServiceLocator.Instance.GetAllRegisteredServices().OfType<MinimapManager>().FirstOrDefault()
                    ?.GetNativeObjectOwnershipMap(scene);
                if (map == null || scene?.GetSceneObject(ObjectInfo.Id) != this)
                    return (false, false);
                Vector2Int tile = scene.GetTilemap().GetTilePosition(position, ObjectInfo.LayerIndex);
                if (!map.TryGetObjectOwnerId(ObjectInfo.LayerIndex, tile.x, tile.y, out int id) || id != ObjectInfo.Id ||
                    !scene.GetTilemap().TryGetTile(position, ObjectInfo.LayerIndex, out var data))
                    return (false, false);
                return (true, map.CanGoMovementTile(ObjectInfo.LayerIndex, tile.x, tile.y, data.DistanceToNearestObstacle));
            };
        }

        private float NativeStandingHeight(Vector3 position)
        {
            var scene = ServiceLocator.Instance.GetAllRegisteredServices().OfType<SceneManager>().FirstOrDefault()?.GetCurrentScene();
            var map = ServiceLocator.Instance.GetAllRegisteredServices().OfType<MinimapManager>().FirstOrDefault()
                ?.GetNativeObjectOwnershipMap(scene);
            return map?.GetGroundHeight(ObjectInfo.LayerIndex, position) + 2f / 20f ?? position.y;
        }
    }
}
#endif
