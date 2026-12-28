// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Team
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Actor.Controllers;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.Contract.Constants;
    using Data;
    using Core.Utilities;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Logging;
#if PAL3
    using Engine.Services;
#endif
    using GamePlay;
    using GameSystems.Battle;
    using Scene;
    using Scene.SceneObjects.Common;

    using CapsuleCollider = UnityEngine.CapsuleCollider;
    using Vector2Int = UnityEngine.Vector2Int;
    using Vector3 = UnityEngine.Vector3;

    public sealed partial class TeamManager : IDisposable,
        ICommandExecutor<TeamOpenCommand>,
        ICommandExecutor<SceneLeavingCurrentSceneNotification>,
        ICommandExecutor<ScriptFinishedRunningNotification>,
        ICommandExecutor<TeamCloseCommand>,
        ICommandExecutor<TeamOpenOnSceneChangeCommand>,
        ICommandExecutor<TeamCloseOnSceneChangeCommand>,
        ICommandExecutor<TeamSetFormationCommand>,
        ICommandExecutor<TeamAddOrRemoveActorCommand>,
        ICommandExecutor<TeamSetMembershipCommand>,
#if PAL3A
        ICommandExecutor<TeamAddOrRemoveActorSilentlyCommand>,
#endif
        ICommandExecutor<ResetGameStateCommand>
    {
        private const float TEAM_WALK_RADIUS = 13f;
        private const float TEAM_ROLE_RADIUS = .6f; // Original ROLE_RADIUS is 12 GameBox units.

        private readonly PlayerActorManager _playerActorManager;
        private readonly SceneManager _sceneManager;
        private readonly GameResourceProvider _resources;

        private readonly Dictionary<PlayerActorId, ElementPosition> _formation = new();
        private readonly Dictionary<int, int> _inactiveFormation = new();

#if PAL3
        // Original PAL3 StateUI / MainPropUI / MainEquipUI / MagicUI / DealUI iterate m_inteam[0..4] by fixed identity.
        private static readonly PlayerActorId[] NativeMenuActorOrder =
        {
            PlayerActorId.JingTian,
            PlayerActorId.XueJian,
            PlayerActorId.LongKui,
            PlayerActorId.ZiXuan,
            PlayerActorId.ChangQing,
        };
#elif PAL3A
        // Original PAL3A StateUI::SwitchUIRender (0x0049ec1e..0x0049ed6a) iterates m_inteam[0..4] by fixed identity.
        private static readonly PlayerActorId[] NativeMenuActorOrder =
        {
            PlayerActorId.NanGongHuang,
            PlayerActorId.WenHui,
            PlayerActorId.WangPengXu,
            PlayerActorId.XingXuan,
            PlayerActorId.LeiYuanGe,
        };
#endif

        public TeamManager(PlayerActorManager playerActorManager, SceneManager sceneManager, GameResourceProvider resources)
        {
            _playerActorManager = Requires.IsNotNull(playerActorManager, nameof(playerActorManager));
            _sceneManager = Requires.IsNotNull(sceneManager, nameof(sceneManager));
            _resources = Requires.IsNotNull(resources, nameof(resources));
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            EndSceneTransition(cancel: true);
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        public bool IsActorInTeam(PlayerActorId actorId)
        {
            return _formation.ContainsKey(actorId);
        }

        public IReadOnlyList<PlayerActorId> GetActorsInTeam() =>
            _formation.OrderBy(member => member.Value).Select(member => member.Key).ToArray();

        public IReadOnlyList<PlayerActorId> GetActorsInMenuOrder()
        {
            if (_formation.Count == 0)
            {
                return Array.Empty<PlayerActorId>();
            }

            var ordered = new List<PlayerActorId>(_formation.Count);
            for (int i = 0; i < NativeMenuActorOrder.Length; i++)
            {
                PlayerActorId actor = NativeMenuActorOrder[i];
                if (_formation.ContainsKey(actor))
                {
                    ordered.Add(actor);
                }
            }

            return ordered;
        }

        public ElementPosition GetFormationPosition(PlayerActorId actor) => _formation[actor];

#if PAL3A
        internal int? ProtectionTarget
        {
            get; set;
        }
#endif

        internal void InitializeNewGameFormation()
        {
#if PAL3A
            ProtectionTarget = null;
#endif
            _formation.Clear();
            _formation.Add(0, ElementPosition.AllyWind);
            _inactiveFormation.Clear();

            // The original initializes byLineup for all five roles before anyone else joins.
#if PAL3
            _inactiveFormation[(int)PlayerActorId.XueJian] = (int)ElementPosition.AllyEarth;
            _inactiveFormation[(int)PlayerActorId.LongKui] = (int)ElementPosition.AllyWater;
            _inactiveFormation[(int)PlayerActorId.ZiXuan] = (int)ElementPosition.AllyFire;
            _inactiveFormation[(int)PlayerActorId.ChangQing] = (int)ElementPosition.AllyThunder;
#elif PAL3A
            // PAL3A 0x40A48D stores one-based slots in each player record.
            _inactiveFormation[(int)PlayerActorId.WenHui] = (int)ElementPosition.AllyFire;
            _inactiveFormation[(int)PlayerActorId.WangPengXu] = (int)ElementPosition.AllyThunder;
            _inactiveFormation[(int)PlayerActorId.XingXuan] = (int)ElementPosition.AllyEarth;
            _inactiveFormation[(int)PlayerActorId.LeiYuanGe] = (int)ElementPosition.AllyWater;
#endif
        }

        internal Dictionary<int, int> CaptureInactiveFormation() =>
            _inactiveFormation.Count == 0 ? null : new Dictionary<int, int>(_inactiveFormation);

        internal void RestoreParty(Dictionary<int, int> formation, Dictionary<int, int> inactive)
        {
            _inactiveFormation.Clear();
            if (inactive != null)
            {
                foreach ((int actor, int slot) in inactive)
                    if (ActorConstants.MainActorCombatActorIdMap.ContainsKey((PlayerActorId)actor))
                        _inactiveFormation.Add(actor, slot);
            }
            RestoreFormation(formation);
        }

        // Battle settlement replaces only active slots. A full checkpoint goes through RestoreParty.
        internal void RestoreFormation(Dictionary<int, int> formation)
        {
            _formation.Clear();
            foreach ((int actor, int position) in formation)
            {
                if (!ActorConstants.MainActorCombatActorIdMap.ContainsKey((PlayerActorId)actor))
                    continue;
                _inactiveFormation.Remove(actor);
                _formation.Add((PlayerActorId)actor, (ElementPosition)position);
            }
        }

        public bool TrySetFormationPosition(PlayerActorId actor, ElementPosition position)
        {
            if (position is < ElementPosition.AllyWater or > ElementPosition.AllyCenter ||
                !_formation.TryGetValue(actor, out ElementPosition previous))
                return false;

            PlayerActorId? occupant = _formation.Where(member => member.Value == position)
                .Select(member => (PlayerActorId?)member.Key).FirstOrDefault();
            if (occupant.HasValue)
                _formation[occupant.Value] = previous;

            _formation[actor] = position;
            return true;
        }

        public void Execute(TeamSetFormationCommand command) =>
            TrySetFormationPosition((PlayerActorId)command.ActorId, (ElementPosition)command.Position);

        public void Execute(TeamOpenOnSceneChangeCommand command) => StartSceneTransition(open: true);

        public void Execute(TeamCloseOnSceneChangeCommand command) => StartSceneTransition(open: false);

        public void Execute(TeamOpenCommand command)
        {
            int playerActorId = _playerActorManager.GetPlayerActorId();
            GameScene scene = _sceneManager.GetCurrentScene();
            IGameEntity playerActor = scene?.GetActorGameEntity(playerActorId);
            if (playerActor == null)
                return;

            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(playerActorId));
            int currentNavLayer = playerActor.GetComponent<ActorMovementController>().GetCurrentLayerIndex();

            Tilemap tilemap = scene.GetTilemap();

            Vector3 origin = playerActor.Transform.Position;
            Vector2Int playerTile = tilemap.GetTilePosition(origin, currentNavLayer);

            // PlayerMgr::TeamOpen assigns slots by role ID, independent of the battle formation.
            PlayerActorId[] team = _formation.Keys.OrderBy(id => (int)id).ToArray();
            var solids = new List<SceneObjectMeshCollider>();
            var obstacles = GetTeamObstacles(scene, currentNavLayer, team, playerActorId, solids);
            var assignedTiles = new HashSet<Vector2Int>(obstacles) { playerTile };
            var leaderAction = playerActor.GetComponent<ActorActionController>();
            CapsuleCollider leaderCollider = leaderAction.GetCollider();
            bool CanWalk(Vector3 start, Vector3 end) =>
                tilemap.HasDirectTeamRoute(currentNavLayer, start, end, obstacles) && ClearOfSolids(start, end);

            bool ClearOfSolids(Vector3 start, Vector3 end)
            {
                foreach (var solid in solids)
                {
                    if (solid.BlocksFormationRoute(start, end))
                        return false;
                }
                return true;
            }

            Vector3 Grounded(Vector3 point)
            {
                if (tilemap.TryGetTile(point, currentNavLayer, out var floor) && floor.IsWalkable())
                    point.y = floor.GameBoxYPosition.ToUnityYPosition();
                return point;
            }

            Vector3 entry = Grounded(origin - playerActor.Transform.Forward * TEAM_ROLE_RADIUS);
            var spreadOrigin = playerTile;
            if (tilemap.TryGetTile(playerTile, currentNavLayer, out var leaderFloor) &&
                leaderFloor.HasGround() && !leaderFloor.IsWalkable())
            {
                // Preserve the scripted leader pose. Only the companions'
                // starting point moves to the nearest clear area.
                bool CanEnter(Vector2Int cell) =>
                    tilemap.CanEnterFormation(currentNavLayer, origin, cell, obstacles, scene.MaxWalkingStep) &&
                    ClearOfSolids(origin, tilemap.GetWorldPosition(cell, currentNavLayer));

                spreadOrigin = FindFormationTile(playerTile, CanEnter, obstacles, radius: 2) ?? playerTile;
                entry = tilemap.GetWorldPosition(spreadOrigin, currentNavLayer);
            }
            else if (!CanWalk(origin, entry))
                entry = origin;

            HashSet<Vector2Int> leaderReachable = null;
            if (leaderCollider != null)
            {
                float clearance = leaderCollider.radius * 2f;
                for (int x = -2; x <= 2; x++)
                {
                    for (int y = -2; y <= 2; y++)
                    {
                        var neighbor = playerTile + new Vector2Int(x, y);
                        Vector3 position = tilemap.GetWorldPosition(neighbor, currentNavLayer);
                        float dx = origin.x - position.x;
                        float dz = origin.z - position.z;
                        if (dx * dx + dz * dz < clearance * clearance)
                            assignedTiles.Add(neighbor);
                    }
                }
            }

            // Two distinct NAV cells can be just one role radius apart. Check the
            // actual standing positions, including off-centre authored offsets.
            var occupiedSlots = new List<Vector3>(team.Length) { origin };
            float spacing = 2f * (TEAM_ROLE_RADIUS + UnityEngine.Physics.defaultContactOffset);
            bool HasRoom(Vector3 position)
            {
                foreach (Vector3 slot in occupiedSlots)
                {
                    float dx = slot.x - position.x;
                    float dz = slot.z - position.z;
                    if (dx * dx + dz * dz < spacing * spacing)
                        return false;
                }
                return true;
            }

            bool CanSpreadTo(Vector3 position) => HasRoom(position) && CanWalk(entry, position);

            bool HasDirectRoute(Vector2Int tile) => CanSpreadTo(tilemap.GetWorldPosition(tile, currentNavLayer));

            int index = 0;
            foreach (PlayerActorId actor in team.Where(actor => (int)actor != playerActorId))
            {
                IGameEntity actorEntity = scene.GetActorGameEntity((int)actor);
                if (actorEntity == null)
                    continue;

                Vector3 destination = Grounded(origin + SceneTransitionOffset(playerActor.Transform.Rotation, index++, 1));
                Vector2Int desiredTile = tilemap.GetTilePosition(destination, currentNavLayer);
                var movement = actorEntity.GetComponent<ActorMovementController>();
                var controller = actorEntity.GetComponent<ActorController>();
                movement.CancelMovement();
                movement.SetNavLayer(currentNavLayer);

                // Walk from a shared point one role radius behind the leader. Keep the exact
                // local offset so that the next scripted move starts at the authored position.
                Vector2Int? target = desiredTile;
                if (assignedTiles.Contains(desiredTile) || !CanSpreadTo(destination))
                {
                    // Prefer a nearby visible slot over walking around a wall to the far side.
                    target = FindFormationTile(desiredTile, HasDirectRoute, assignedTiles, radius: 2) ??
                        FindFormationTile(playerTile, HasDirectRoute, assignedTiles, radius: 8);
                    if (target.HasValue)
                        destination = tilemap.GetWorldPosition(target.Value, currentNavLayer);
                }

                if (target.HasValue)
                {
                    assignedTiles.Add(target.Value);
                    occupiedSlots.Add(destination);
                    actorEntity.Transform.Position = entry;
                    controller.IsActive = true;
                    movement.SpreadFromLeader(destination, leaderAction);
                    continue;
                }

                // Around a tight corner the only reachable slots may require a path.
                actorEntity.Transform.Position = spreadOrigin == playerTile ? origin : entry;
                controller.IsActive = true;
                leaderReachable ??= tilemap.GetReachableFormationTiles(spreadOrigin, playerTile,
                    currentNavLayer, TEAM_WALK_RADIUS, obstacles);
                // In a confined space prefer a distinct reachable cell to stacking
                // at the leader if no full-width slot remains.
                target = FindFormationTile(playerTile, tile => leaderReachable.Contains(tile) &&
                    HasRoom(tilemap.GetWorldPosition(tile, currentNavLayer)), assignedTiles, radius: 8) ??
                    FindFormationTile(playerTile, leaderReachable.Contains, assignedTiles, radius: 8);
                if (!target.HasValue)
                {
                    Pal3.Instance.Execute(new ActorStopActionAndStandCommand((int)actor));
                    continue;
                }

                assignedTiles.Add(target.Value);
                occupiedSlots.Add(tilemap.GetWorldPosition(target.Value, currentNavLayer));
                movement.MoveForTeam(target.Value, obstacles, leaderAction, hideOnArrival: false);
            }

#if PAL3
            if (IsActorInTeam(PlayerActorId.XueJian))
            {
                scene.GetActorGameEntity((int)PlayerActorId.HuaYing)?
                    .GetComponent<ActorMovementController>().SetNavLayer(currentNavLayer);
            }
#endif
        }

        private static HashSet<Vector2Int> GetTeamObstacles(GameScene scene, int layer,
            IReadOnlyList<PlayerActorId> team, int leaderId, List<SceneObjectMeshCollider> solids = null)
        {
#if PAL3
            const int followerId = (int)PlayerActorId.HuaYing;
#elif PAL3A
            const int followerId = (int)PlayerActorId.TaoZi;
#endif
            var excluded = team.Select(actor => (int)actor).Append(leaderId);
            // A flying follower can still be visible for a frame after its target rejoins
            // the leader. Its ground projection must not seal a narrow exit.
            if (scene.GetActorGameEntity(followerId)?.GetComponent<HuaYingController>()?.IsFollowingTarget == true)
                excluded = excluded.Append(followerId);

            var obstacles = scene.GetAllActiveActorBlockingTilePositions(layer, excluded.ToArray());
            var map = scene.GetTilemap();
            var origin = scene.GetActorGameEntity(leaderId).Transform.Position;
            var leaderTile = map.GetTilePosition(origin, layer);
            map.AddFormationCliffs(obstacles, layer, leaderTile, TEAM_WALK_RADIUS, scene.MaxWalkingStep);

            // Scripted companions have kinematic bodies. Include the actual solid
            // footprints in the same snapshot used for direct walks and detours.
            UnityEngine.Physics.SyncTransforms();
            foreach (var obj in scene.GetSceneObjects())
            {
                if (!obj.IsActivated || obj.ObjectInfo.LayerIndex != layer)
                    continue;
                var solid = obj.GetGameEntity().GetComponent<SceneObjectMeshCollider>();
                if (solid != null && solid.AddFormationObstacles(map, obstacles, layer, origin, TEAM_WALK_RADIUS))
                    solids?.Add(solid);
            }
            obstacles.Remove(leaderTile);
#if PAL3A
            map.AddClosedTeamSurfaces(layer, obstacles);
#endif
            return obstacles;
        }

        private static Vector2Int? FindFormationTile(Vector2Int desired, Func<Vector2Int, bool> reachable,
            HashSet<Vector2Int> assigned, int radius)
        {
            // Search nearby offsets in distance order so allies choose distinct walkable tiles.
            for (int distance = 0; distance <= radius; distance++)
            {
                for (int x = -distance; x <= distance; x++)
                {
                    int y = distance - Math.Abs(x);
                    Vector2Int candidate = desired + new Vector2Int(x, y);
                    if (!assigned.Contains(candidate) && reachable(candidate))
                        return candidate;

                    candidate = desired + new Vector2Int(x, -y);
                    if (y != 0 && !assigned.Contains(candidate) && reachable(candidate))
                        return candidate;
                }
            }
            return null;
        }

        public void Execute(TeamCloseCommand command)
        {
            int playerActorId = _playerActorManager.GetPlayerActorId();
            GameScene scene = _sceneManager.GetCurrentScene();
            IGameEntity playerActor = scene?.GetActorGameEntity(playerActorId);
            if (playerActor == null)
                return;

            Vector3 playerPosition = playerActor.Transform.Position;
            Tilemap tilemap = scene.GetTilemap();
            int layer = playerActor.GetComponent<ActorMovementController>().GetCurrentLayerIndex();
            Vector2Int target = tilemap.GetTilePosition(playerPosition, layer);

            IReadOnlyList<PlayerActorId> team = GetActorsInTeam();
            var obstacles = GetTeamObstacles(scene, layer, team, playerActorId);
            var leaderAction = playerActor.GetComponent<ActorActionController>();

            foreach (PlayerActorId actor in team.Where(actor => (int)actor != playerActorId))
            {
                IGameEntity entity = scene.GetActorGameEntity((int)actor);
                if (entity == null)
                    continue;

                var movement = entity.GetComponent<ActorMovementController>();
                var controller = entity.GetComponent<ActorController>();
                if (!controller.IsActive)
                    continue;

                if (movement.GetCurrentLayerIndex() == layer &&
                    tilemap.TryGetTile(entity.Transform.Position, layer, out _) &&
                    tilemap.TryGetTile(target, layer, out var tile) && tile.IsWalkable() && !obstacles.Contains(target) &&
                    Vector3.Distance(playerPosition, entity.Transform.Position) <= TEAM_WALK_RADIUS)
                    movement.MoveForTeam(target, obstacles, leaderAction, hideOnArrival: true);
                else
                    Pal3.Instance.Execute(new ActorActivateCommand((int)actor, 0));
            }
        }

        public void AddActor(PlayerActorId actorId)
        {
            if (!ActorConstants.MainActorCombatActorIdMap.ContainsKey(actorId) || IsActorInTeam(actorId))
                return;

            for (var slot = ElementPosition.AllyWater; slot <= ElementPosition.AllyCenter; slot++)
            {
                if (!_formation.ContainsValue(slot))
                {
                    // Scripted re-entry takes the first free position even if the absent role had a saved slot.
                    _inactiveFormation.Remove((int)actorId);
                    _formation.Add(actorId, slot);
                    return;
                }
            }
        }

        public void RemoveActor(PlayerActorId actorId) => RemoveMember(actorId, true);

        private void RemoveMember(PlayerActorId actorId, bool updateWorldMovement)
        {
            if (!_formation.Remove(actorId, out ElementPosition position))
                return;
            _inactiveFormation[(int)actorId] = (int)position;
            if (!updateWorldMovement)
                return;

            _sceneManager.GetCurrentScene()?.GetActorGameEntity((int)actorId)?
                .GetComponent<ActorMovementController>()?.CancelTeamMovement();
        }

        public void Execute(TeamSetMembershipCommand command)
        {
            Execute(new TeamAddOrRemoveActorCommand(command.ActorId, command.IsIn));
        }

        public void Execute(TeamAddOrRemoveActorCommand command)
        {
            SetMembership(command.ActorId, command.IsIn, notify: true);
        }

#if PAL3A
        internal void SetNativeFrameMembership(int actorId, int isIn, bool notify)
        {
            SetMembership(actorId, isIn, notify, updateWorldMovement: false);
        }
#endif

        private void SetMembership(int actorId, int isIn, bool notify, bool updateWorldMovement = true)
        {
            if (!Enum.IsDefined(typeof(PlayerActorId), actorId))
            {
                EngineLogger.LogError("Cannot add non-player actor to the team");
                return;
            }

            PlayerActorId actor = (PlayerActorId)actorId;

#if PAL3
            if (actor == PlayerActorId.HuaYing)
#elif PAL3A
            if (actor == PlayerActorId.TaoZi)
#endif
            {
                EngineLogger.LogError($"{actor} cannot be added to the team");
                return;
            }

            bool inTeam = isIn != 0;
            if (inTeam)
            {
                AddActor(actor);
            }
            else
            {
                RemoveMember(actor, updateWorldMovement);
            }

#if PAL3
            // PlayerMgr::PushMsg drops messages during a fade-out, even for scripted party changes.
            if (ServiceLocator.GetExisting<Camera.CameraManager>()?.IsScreenFadedOut == true)
                return;
#endif
            if (notify)
            {
                string name = _resources.GetCombatActorInfos()[ActorConstants.MainActorCombatActorIdMap[actor]].Name;
                Pal3.Instance.Execute(new UIDisplayHeadMessageCommand($"{name}{(inTeam ? "加入" : "离开")}队伍"));
            }
        }

#if PAL3A
        public void Execute(TeamAddOrRemoveActorSilentlyCommand command)
        {
            SetMembership(command.ActorId, command.IsIn, notify: false);
        }
#endif

        public void Execute(ResetGameStateCommand command)
        {
            EndSceneTransition(cancel: true);
#if PAL3A
            ProtectionTarget = null;
#endif
            _formation.Clear();
            _inactiveFormation.Clear();
        }
    }
}
