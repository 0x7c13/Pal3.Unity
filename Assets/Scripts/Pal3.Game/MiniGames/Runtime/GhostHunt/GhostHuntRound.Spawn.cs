// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using System;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Text.RegularExpressions;
    using Engine.Extensions;
    using Scene.SceneObjects;
    using UnityEngine;
    using GameBoxVector3 = Core.Primitives.GameBoxVector3;

    // Native birth/rebirth sampling. Patrol and actor AI own their own draws.
    internal sealed partial class GhostHuntRound
    {
        private GhostHuntSpawn _nativeSpawn;
        private int _nativeOrdinaryTemplateCount;
        private bool _capturedNativePlayerEntry;
        private bool _nativeEntryLogicalYKnown;
        private bool _nativeEntryHeadingCompatible;

        private void RestoreNativePlayerEntryHeading()
        {
            if (!AcceptsCallbacks)
                return;
            if (!_capturedNativePlayerEntry)
            {
                var entry = _screen.Context.CaptureGhostPlayerEntryPose?.Invoke(_screen) ?? default;
                _nativeEntryLogicalYKnown = entry.LogicalYGB.HasValue;
                _nativePlayerYawKnown = entry.NativeYawDegrees.HasValue;
                if (entry.LogicalYGB is { } y)
                {
                    var old = _playerPose.Logical;
                    _playerPose.SetLogical(new GameBoxVector3(old.X, y, old.Z));
                    _nativeEntryLogicalYKnown = true;
                }
                if (entry.NativeYawDegrees is { } yaw)
                    SetNativePlayerYaw(yaw, entry.CompatibleHeading);
                _nativeEntryHeadingCompatible = entry.CompatibleHeading;
                _capturedNativePlayerEntry = true;
            }
            // Every retry restores the Round's actual playing heading; editing
            // cursor changes must not change this persistent player state.
            // Trap RawDirection's X-angle describes a tilted local-up axis,
            // not a player's horizontal forward. Use the same rotation as the
            // actual player body while retaining raw yaw separately.
            _aim = Quaternion.Euler(0f, -_nativePlayerYaw, 0f) * Vector3.forward;
            _aim.y = 0f;
            _aim = _aim.sqrMagnitude > 0f ? _aim.normalized : Vector3.forward;
        }

        private void PrepareNativeSpawnTemplates()
        {
            // 51669D allocates templates only. No Scene actor and no spawn/type
            // rand exists until 516FEE. Shipped LEVELPARAM is6/8/10/12/14.
            _nativeOrdinaryTemplateCount = 6 + 2 * _level;
            var layer = _map.GetLayer(0);
            GameBoxVector3[] exclusions = _fixed.Select(trap => trap.Info.GameBoxPosition).ToArray();
            _nativeSpawn = new GhostHuntSpawn(layer.Width, layer.Height,
                NativeType17Random.Next,
                (x, y) => _map.GetLayer(0).Tiles[x + y * layer.Width].DistanceToNearestObstacle,
                NativeSpawnTileCenter,
                exclusions,
                ReadNativeSpawnFreeRange(),
                SpawnCompatibleDistance);
        }

        private float ReadNativeSpawnFreeRange()
        {
            string text = _screen.Resources.ReadBaseDataText(@"datascript\scene.txt");
            Match line = Regex.Match(text, @"(?m)^[ \t]*FreeRangeL[ \t]+\$([^&\r\n]+)&");
            if (!line.Success || !float.TryParse(line.Groups[1].Value, NumberStyles.Float,
                    CultureInfo.InvariantCulture, out float value) || float.IsNaN(value) || float.IsInfinity(value))
                throw new InvalidDataException("The actual scene.txt FreeRangeL scalar is missing or invalid.");
            return value;
        }

        private GameBoxVector3 NativeSpawnTileCenter(int tileX, int tileY)
        {
            var layer = _map.GetLayer(0);
            float height = tileX >= 0 && tileY >= 0 && tileX < layer.Width && tileY < layer.Height
                ? layer.Tiles[tileX + tileY * layer.Width].GameBoxYPosition : 0f;
            // 409729 retains each multiply/add until its final Single store.
            return new GameBoxVector3(
                (float)(((double)tileX + .5d) * 12d + layer.GameBoxMinWorldPosition.X), height,
                (float)(((double)tileY + .5d) * 12d + layer.GameBoxMinWorldPosition.Z));
        }

        private static double SpawnCompatibleDistance(GameBoxVector3 first, GameBoxVector3 second)
        {
            // 406402 spills all three differences before engine Length. Its A
            // body is absent: this is managed ordinary-sqrt compatibility.
            float dx = first.X - second.X;
            float dy = first.Y - second.Y;
            float dz = first.Z - second.Z;
            return (float)Math.Sqrt((double)dx * dx + (double)dy * dy + (double)dz * dz);
        }

        private void StartNativeGhostActors()
        {
            if (_ghosts.Count != 0)
                throw new InvalidOperationException("Editing templates must not already be live Scene actors.");
            // Current shipped four type definitions contain the GH04 Boss.
            // The generic external definition-table loader is not supplied by
            // this patch; that promotion prerequisite is explicit in handoff.
            _nativeSpawn.ExactStart(_nativeOrdinaryTemplateCount, true,
                position => AddNativeSpawnedGhost(0, position),
                (index, type, position) => AddNativeSpawnedGhost(type, position),
                () =>
                {
                    //517114 restores the one native input channel after actor
                    //creation and before40D3CF selects/copies the player.
                    SetNativeFrameInput(true);
                    _destination = null;
                    // Hidden preserved z10 must not rearm a new-round lock.
                    _throwRemaining = 0;
                    RestoreNativePlayerEntryHeading();
                    //40D5FF enables the selected role0 even when the prior
                    //frame-tail active command had disabled that slot.
                    _nativePlayerActorEnabled = true;
                    // Native stand request keeps an already-current c01 clock.
                    _player.SetAction("c01");
                },
                (index, tile) =>
                {
                    GameBoxVector3 position = NativeSpawnTileCenter(tile.X, tile.Y);
                    _startPosition = position.ToUnityPosition();
                    SetPlayerNativePositionGB(position);
                },
                (index, tile) =>
                {
                    Ghost boss = _ghosts[0];
                    PublishNativeSpawnPosition(boss, NativeSpawnTileCenter(tile.X, tile.Y));
                    // 517196 Stop is after its final start position.
                    StopGhost(boss);
                });
            BeginRecovery();
        }

        private void AddNativeSpawnedGhost(int type, GameBoxVector3 position)
        {
            var actor = _stage.AddCharacter(type == 0 ? "gh04" : $"gh0{type}", type == 0 ? "c01" : "z1", null);
            var ghost = new Ghost
            {
                Type = type,
                Actor = actor,
                Pose = new GhostHuntActorPose(NativeGroundHeight)
            };
            _ghosts.Add(ghost);
            PublishNativeSpawnPosition(ghost, position);
            MiniGameModelStage.SetVisible(actor.Root, true);
            BindNativeAi(ghost);
        }

        private void PublishNativeSpawnPosition(Ghost ghost, GameBoxVector3 position)
        {
            SetGhostNativePositionGB(ghost, position);
        }

        private void RespawnNativeGhost(Ghost ghost)
        {
            PublishNativeSpawnPosition(ghost, _nativeSpawn.StartOrRespawnCandidate());
            // RecoveryC explicitly replaces the anchor. In contrast, the
            // Start-time Boss SetTile413DCA does not touch its Init homeF8/FC.
            if (ghost.Ai != null)
            {
                ghost.Ai.HomeX = ghost.Pose.Logical.X;
                ghost.Ai.HomeZ = ghost.Pose.Logical.Z;
            }
        }

    }
}
#endif
