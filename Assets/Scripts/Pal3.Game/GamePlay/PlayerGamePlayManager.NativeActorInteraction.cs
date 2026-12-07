// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GamePlay
{
    using System.Collections.Generic;
    using Actor.Controllers;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Services;
    using Scene;
    using UnityEngine;

    public partial class PlayerGamePlayManager
    {
        private NativeActorInteractionGeometry _nativeActorGeometry;

        private IEnumerable<(int Id, bool Npc)> NativeActorSelectionOrder(GameScene scene)
        {
            var info = scene.GetSceneInfo();
            var source = _resourceProvider.GetGameResourceFile<ScnFile>(FileConstants.GetScnFileVirtualPath(info.CityName, info.SceneName));
            foreach (var npc in source.NpcInfos)
                yield return (npc.Id, true);
            // Both native GetSelRole loops visit only the five party actors;
            // the enum also includes the flying companion at ID 5.
            for (int actor = 0; actor < 5; actor++)
                if (actor != _playerActorManager.GetPlayerActorId())
                    yield return (actor, false);
        }

        private (int Id, IGameEntity Entity)? SelectNativeInteractionActor(Ray? ray = null)
        {
            GameScene scene = _sceneManager.GetCurrentScene();
            _nativeActorGeometry ??= new NativeActorInteractionGeometry(_resourceProvider);
            Plane[] planes = _cameraManager.GetInteractionFrustumPlanes();
            Vector3 player = _playerActorGameEntity.Transform.Position;
            Vector3 camera = _cameraManager.GetCameraTransform().Position;
            Vector3 forward = _playerActorGameEntity.Transform.Forward;
            int layer = _playerActorMovementController.GetCurrentLayerIndex();
            (int Id, IGameEntity Entity)? selected = null;
            float minimum = float.PositiveInfinity;
            foreach (var candidate in NativeActorSelectionOrder(scene))
            {
                IGameEntity entity = scene.GetActorGameEntity(candidate.Id);
                if (entity.IsNullOrDisposed() || entity.GetComponent<ActorController>() is not { IsActive: true } controller ||
                    entity.GetComponent<ActorActionController>() is not { } action ||
                    !_nativeActorGeometry.TryGetBounds(controller.GetActor(), action, initial: false, out var bounds) ||
                    candidate.Npc && !NativeActorInteractionGeometry.IsInCameraView(bounds, entity, planes))
                    continue;
                Vector3 position = entity.Transform.Position;
                if (ray is { } pointer)
                {
                    if (!NativeActorInteractionGeometry.RayHits(bounds, position, pointer))
                        continue;
                }
                else if (candidate.Npc)
                {
                    if (entity.GetComponent<ActorMovementController>().GetCurrentLayerIndex() != layer ||
                        !IsNativeNpcInSpaceView(scene, layer, player, position, forward))
                        continue;
                }
                else if (!SavingPointInteractionRules.IsInView(player, position, forward))
                    continue;

                float distance = Vector3.Distance(ray.HasValue ? camera : player, position);
                if (distance < minimum)
                {
                    selected = (candidate.Id, entity);
                    minimum = distance;
                }
            }
            if (!ray.HasValue && selected is { } nearest)
            {
                var controller = nearest.Entity.GetComponent<ActorController>();
                var action = nearest.Entity.GetComponent<ActorActionController>();
                if (!_nativeActorGeometry.TryGetBounds(controller.GetActor(), action, initial: true, out var initial) ||
                    minimum - initial.Radius > 54f / 20f)
                    return null;
            }
            return selected;
        }

        private bool IsNativeNpcInSpaceView(GameScene scene, int layer, Vector3 player, Vector3 target, Vector3 forward)
        {
            Vector3 offset = target - player;
            offset.y = 0;
            forward.y = 0;
            float length = offset.magnitude;
            if (length > 435f / 20f)
                return false;
#if PAL3
            const float near = 24f / 20f;
#elif PAL3A
            const float near = 72f / 20f;
#endif
            if (length < near)
                return true;
            if (Vector3.Dot(offset.normalized, forward.normalized) <= .87f)
                return false;
            Tilemap map = scene.GetTilemap();
#if PAL3
            var navigation = ServiceLocator.Instance.Get<GameSystems.Minimap.MinimapManager>().GetInteractionNavigationMap(scene);
            if (navigation == null)
                return false;
            navigation.Refresh();
            return SavingPointInteractionRules.IsStraightLineClear(map.GetTilePosition(player, layer), map.GetTilePosition(target, layer),
                (x, y) => navigation.CanGoTile(layer, x, y));
#elif PAL3A
            var navigation = ServiceLocator.Instance.Get<GameSystems.Minimap.MinimapManager>().GetInteractionObjectMap(scene);
            return navigation != null && SavingPointInteractionRules.IsStraightLineClear(map.GetTilePosition(player, layer), map.GetTilePosition(target, layer),
                (x, y) => map.TryGetTile(new Vector2Int(x, y), layer, out var tile) && navigation.CanGoMovementTile(layer, x, y, tile.DistanceToNearestObstacle));
#endif
        }

        private void InteractWithSelectedNativeActor((int Id, IGameEntity Entity) selected)
        {
            var actor = selected.Entity.GetComponent<ActorController>().GetActor();
            // Selection precedes TalkTo's rejection. An unresponsive/combat NPC
            // still consumes the investigation; it cannot fall through to a point.
            if (actor.Info.Type == ActorType.CombatNpc || actor.GetScriptId() == ScriptConstants.InvalidScriptId)
                return;
            StartInteraction(InteractWithActorAsync(selected.Id, selected.Entity));
        }
    }
}
