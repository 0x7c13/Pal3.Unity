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
    using Engine.Logging;
#if PAL3
    using Engine.Services;
#endif
    using GamePlay;
    using GameSystems.Battle;
    using Scene;

    using CapsuleCollider = UnityEngine.CapsuleCollider;
    using Quaternion = UnityEngine.Quaternion;
    using Vector2 = UnityEngine.Vector2;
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
        private const float TEAM_FORMATION_DISTANCE = 2.5f;
        private const float TEAM_WALK_RADIUS = 13f;

        private readonly PlayerActorManager _playerActorManager;
        private readonly SceneManager _sceneManager;
        private readonly GameResourceProvider _resources;

        private readonly Dictionary<PlayerActorId, ElementPosition> _formation = new();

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

        private static readonly float[] ActorSpawnPositionDirectionInDegrees =
        {
            40f,
            -40f,
            0f,
            -80f,
            80f,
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

        private static readonly float[] ActorSpawnPositionDirectionInDegrees =
        {
            -40f,
            40f,
            0f,
            -80f,
            80f,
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

        internal void RestoreFormation(Dictionary<int, int> formation)
        {
            _formation.Clear();
            foreach ((int actor, int position) in formation)
                _formation.Add((PlayerActorId)actor, (ElementPosition)position);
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

            Vector2Int playerTile = tilemap.GetTilePosition(playerActor.Transform.Position, currentNavLayer);
            IReadOnlyList<PlayerActorId> team = GetActorsInTeam();
            var obstacles = scene.GetAllActiveActorBlockingTilePositions(currentNavLayer,
                team.Select(actor => (int)actor).Append(playerActorId).ToArray());
            var assignedTiles = new HashSet<Vector2Int>(obstacles) { playerTile };
            var occupiedEntryTiles = scene.GetAllActiveActorBlockingTilePositions(currentNavLayer,
                new[] { playerActorId });
            var leaderAction = playerActor.GetComponent<ActorActionController>();
            CapsuleCollider leaderCollider = leaderAction.GetCollider();
            HashSet<Vector2Int> leaderReachable = tilemap.GetReachableFormationTiles(playerTile, playerTile,
                currentNavLayer, TEAM_WALK_RADIUS, obstacles);
            if (leaderCollider != null)
            {
                Vector3 leaderPosition = playerActor.Transform.Position;
                float clearance = leaderCollider.radius * 2f;
                for (int x = -2; x <= 2; x++)
                {
                    for (int y = -2; y <= 2; y++)
                    {
                        var neighbor = playerTile + new Vector2Int(x, y);
                        Vector3 position = tilemap.GetWorldPosition(neighbor, currentNavLayer);
                        float dx = leaderPosition.x - position.x;
                        float dz = leaderPosition.z - position.z;
                        if (dx * dx + dz * dz < clearance * clearance)
                            assignedTiles.Add(neighbor);
                    }
                }
            }

            int index = 0;

            foreach (PlayerActorId actor in team.Where(actor => (int)actor != playerActorId))
            {
                IGameEntity actorEntity = scene.GetActorGameEntity((int)actor);
                if (actorEntity == null)
                    continue;

                Vector3 destination = CalculateFormationPosition(playerActor.Transform, index++);
                Vector2Int desiredTile = tilemap.GetTilePosition(destination, currentNavLayer);
                var movement = actorEntity.GetComponent<ActorMovementController>();
                var controller = actorEntity.GetComponent<ActorController>();
                movement.CancelMovement();
                // Native TeamOpen always stages companions at the leader before spreading out.
                // A visible actor may still carry a stale position from an earlier scene or cutscene.
                movement.SetNavLayer(currentNavLayer);
                actorEntity.Transform.Position = playerActor.Transform.Position;
                controller.IsActive = true;
                Vector2Int? target = FindFormationTile(desiredTile, leaderReachable, assignedTiles, radius: 2) ??
                    FindFormationTile(playerTile, leaderReachable, assignedTiles, radius: 8);
                if (!target.HasValue)
                {
                    Pal3.Instance.Execute(new ActorStopActionAndStandCommand((int)actor));
                    continue;
                }

                Vector2Int? entry = FindFormationEntryTile(tilemap, currentNavLayer, playerActor.Transform,
                    playerTile, target.Value, assignedTiles, occupiedEntryTiles, obstacles);
                if (entry is Vector2Int entryTile)
                {
                    occupiedEntryTiles.Add(entryTile);
                    actorEntity.Transform.Position = tilemap.GetWorldPosition(entryTile, currentNavLayer);
                }

                assignedTiles.Add(target.Value);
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

        private static Vector2Int? FindFormationTile(Vector2Int desired, HashSet<Vector2Int> reachable,
            HashSet<Vector2Int> assigned, int radius)
        {
            // Search nearby offsets in distance order so allies choose distinct walkable tiles.
            for (int distance = 0; distance <= radius; distance++)
            {
                for (int x = -distance; x <= distance; x++)
                {
                    int y = distance - Math.Abs(x);
                    Vector2Int candidate = desired + new Vector2Int(x, y);
                    if (reachable.Contains(candidate) && !assigned.Contains(candidate))
                        return candidate;

                    candidate = desired + new Vector2Int(x, -y);
                    if (y != 0 && reachable.Contains(candidate) && !assigned.Contains(candidate))
                        return candidate;
                }
            }
            return null;
        }

        private static Vector2Int? FindFormationEntryTile(Tilemap tilemap, int layer, ITransform leader,
            Vector2Int leaderTile, Vector2Int target, HashSet<Vector2Int> assignedTiles,
            HashSet<Vector2Int> occupiedEntryTiles, HashSet<Vector2Int> obstacles)
        {
            Vector2Int offset = target - leaderTile;
            int steps = Math.Max(Math.Abs(offset.x), Math.Abs(offset.y));
            Vector2Int previous = leaderTile;
            Vector2Int? entry = null;

            // Require an open corridor to the slot so a follower never appears across a wall.
            bool IsClear(Vector2Int tile) =>
                !obstacles.Contains(tile) && tilemap.TryGetTile(tile, layer, out var navTile) && navTile.IsWalkable();

            for (int step = 1; step <= steps; step++)
            {
                Vector2Int tile = leaderTile + Vector2Int.RoundToInt((Vector2)offset * ((float)step / steps));
                if (!IsClear(tile) ||
                    !IsClear(new Vector2Int(tile.x, previous.y)) ||
                    !IsClear(new Vector2Int(previous.x, tile.y)))
                {
                    return null;
                }

                if (!entry.HasValue && step < steps && !assignedTiles.Contains(tile) &&
                    !occupiedEntryTiles.Contains(tile))
                {
                    Vector3 delta = tilemap.GetWorldPosition(tile, layer) - leader.Position;
                    if (Vector3.Dot(delta, leader.Forward) < 0f)
                    {
                        entry = tile;
                    }
                }

                previous = tile;
            }

            return entry;
        }

        private Vector3 CalculateFormationPosition(ITransform playerActorTransform, int indexInTeam)
        {
            float directionInDegrees = ActorSpawnPositionDirectionInDegrees[indexInTeam];
            return playerActorTransform.Position +
                   Quaternion.AngleAxis(directionInDegrees, Vector3.up) *
                   -playerActorTransform.Forward *
                   TEAM_FORMATION_DISTANCE;
        }

        public void Execute(TeamCloseCommand command) => CloseTeam();

        private void CloseTeam(bool stageHiddenCompanions = false)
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
            var obstacles = scene.GetAllActiveActorBlockingTilePositions(layer,
                team.Select(actor => (int)actor).Append(playerActorId).ToArray());
            var leaderAction = playerActor.GetComponent<ActorActionController>();
            var takenEntryTiles = stageHiddenCompanions
                ? scene.GetAllActiveActorBlockingTilePositions(layer, new[] { playerActorId })
                : null;
            int index = 0;

            foreach (PlayerActorId actor in team.Where(actor => (int)actor != playerActorId))
            {
                int formationIndex = index++;
                IGameEntity entity = scene.GetActorGameEntity((int)actor);
                if (entity == null)
                    continue;

                var movement = entity.GetComponent<ActorMovementController>();
                var controller = entity.GetComponent<ActorController>();
                if (!controller.IsActive)
                {
                    if (takenEntryTiles == null)
                        continue;

                    Vector2Int formation = tilemap.GetTilePosition(
                        CalculateFormationPosition(playerActor.Transform, formationIndex), layer);
                    Vector2Int? entry = FindFormationEntryTile(tilemap, layer, playerActor.Transform,
                        target, formation, obstacles, takenEntryTiles, obstacles);
                    if (entry is not Vector2Int entryTile)
                        continue;

                    takenEntryTiles.Add(entryTile);
                    movement.SetNavLayer(layer);
                    entity.Transform.Position = tilemap.GetWorldPosition(entryTile, layer);
                    controller.IsActive = true;
                }

                if (movement.GetCurrentLayerIndex() == layer &&
                    tilemap.TryGetTile(entity.Transform.Position, layer, out _) &&
                    tilemap.TryGetTile(target, layer, out var tile) && tile.IsWalkable() &&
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
                    _formation.Add(actorId, slot);
                    return;
                }
            }
        }

        public void RemoveActor(PlayerActorId actorId)
        {
            if (!_formation.Remove(actorId))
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
                if (updateWorldMovement)
                    RemoveActor(actor);
                else
                    _formation.Remove(actor);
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
            _formation.Clear();
        }
    }
}
