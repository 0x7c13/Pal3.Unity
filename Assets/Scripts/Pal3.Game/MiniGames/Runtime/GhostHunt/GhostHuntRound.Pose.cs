// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using System;
    using Core.DataReader.Nav;
    using Engine.Extensions;
    using UnityEngine;
    using GameBoxVector3 = Core.Primitives.GameBoxVector3;

    internal sealed partial class GhostHuntRound
    {
        private readonly GhostHuntActorPose _playerPose;

        private Vector2Int NativeTilePosition(GameBoxVector3 position)
        {
            var layer = _map.GetLayer(0);
            return new Vector2Int((int)(((double)position.X - layer.GameBoxMinWorldPosition.X) / 12d),
                (int)(((double)position.Z - layer.GameBoxMinWorldPosition.Z) / 12d));
        }

        // 42148B/4213D7/42A9FA, limited to y01's live 57/58 and 60..68.
        // Height queries preserve continuous X/Z and never rewrite owner cells.
        private float NativeGroundHeight(GameBoxVector3 position)
        {
            Vector2Int tilePosition = NativeTilePosition(position);
            if (!_map.TryGetTile(tilePosition, 0, out NavTile tile))
                return 0f;
            byte owner = _owners?.GetOwner(tilePosition) ?? byte.MaxValue;
            bool active = owner < _fixed.Count ? _fixed[owner].Info.InitActive != 0 :
                owner - _fixed.Count < _traps.Count && _traps[owner - _fixed.Count].Active;
            return active && tile.DistanceToNearestObstacle < 2 ? 0f : tile.GameBoxYPosition;
        }

        private void SetPlayerNativePosition(Vector3 position) => SetPlayerNativePositionGB(position.ToGameBoxPosition());

        private void SetPlayerNativePositionGB(GameBoxVector3 position)
        {
            _playerPose.SetNativePosition(position);
            _position = _playerPose.Logical.ToUnityPosition();
            _player.Root.transform.position = _playerPose.Render.ToUnityPosition();
        }

        private void SetGhostNativePosition(Ghost ghost, Vector3 position)
        {
            ghost.SetNativePosition(position);
        }

        private void SetGhostNativePositionGB(Ghost ghost, GameBoxVector3 position)
        {
            ghost.SetNativePositionGB(position);
        }

        internal static bool TryComputeMovementHeading(Vector3 previous, Vector3 current, out float nativeYaw, out Vector3 aim)
        {
            double moveX = (double)current.x - previous.x;
            double moveZ = (double)current.z - previous.z;
            double length = Math.Sqrt(moveX * moveX + moveZ * moveZ);
            if (length == 0d)
            {
                nativeYaw = 0f;
                aim = Vector3.zero;
                return false;
            }
            nativeYaw = Mathf.Atan2((float)-moveX, (float)moveZ) * Mathf.Rad2Deg;
            aim = new Vector3((float)(moveX / length), 0f, (float)(moveZ / length));
            return true;
        }

        private void SetPlayerMovementPosition(Vector3 position)
        {
            Vector3 previousPosition = _position;
            var native = position.ToGameBoxPosition();
            native.Y = _playerPose.Logical.Y;
            _playerPose.SetWanted(native);
            _playerPose.SetLogical(native);
            _playerPose.SyncGroundAndRender();
            _position = _playerPose.Logical.ToUnityPosition();
            _player.Root.transform.position = _playerPose.Render.ToUnityPosition();
            if (TryComputeMovementHeading(previousPosition, position, out float nativeYaw, out Vector3 aim))
            {
                SetNativePlayerYaw(nativeYaw, compatibleHeading: true);
                _aim = aim;
                _player.Root.transform.rotation = Quaternion.Euler(0f, -nativeYaw, 0f);
            }
        }

        private void SetGhostMovementPosition(Ghost ghost, Vector3 position)
        {
            var native = position.ToGameBoxPosition();
            native.Y = ghost.Pose.Logical.Y;
            ghost.Pose.SetWanted(native);
            ghost.Pose.SetLogical(native);
            ghost.Pose.SyncGroundAndRender();
            ghost.Position = ghost.Pose.Logical.ToUnityPosition();
            ghost.Actor.Root.transform.position = ghost.Pose.Render.ToUnityPosition();
        }
    }
}
#endif
