// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using Core.DataReader.Cvd;
    using Core.DataReader.Pol;
    using Core.DataReader.Nav;
    using Engine.Extensions;
    using UnityEngine;

    internal sealed partial class GhostHuntRound
    {
        private byte _lastFixedOwner = byte.MaxValue;

        private GhostHuntGeometry.Box TrapBounds(int type, string path)
        {
            if (_modelBounds.TryGetValue(type, out GhostHuntGeometry.Box bounds))
                return bounds;
            bounds = type == 4 ? GhostHuntGeometry.ReadCvd(_screen.Resources.GetGameResourceFile<CvdFile>(path),
                _screen.Resources.Catalog.FileSystem.ReadAllBytes(path)) :
                GhostHuntGeometry.ReadPol(_screen.Resources.GetGameResourceFile<PolFile>(path));
            _modelBounds.Add(type, bounds);
            return bounds;
        }

        private static float TrapYRotation(Trap trap) => trap.NativeYaw;

        private static void ApplyTrapRotation(Trap trap)
        {
            // GameBox object bounds and draw pose apply X then Y; Z is not
            // consumed by the native purchased-trap hit-box constructor.
            trap.Model.transform.rotation = Quaternion.Euler(0, -TrapYRotation(trap), 0) * Quaternion.Euler(trap.XRotation, 0, 0);
        }

        private void RebuildOwners()
        {
            _owners = new GhostHuntGeometry.OwnerGrid(_map);
            _lastFixedOwner = byte.MaxValue;
            for (int i = 0; i < _fixed.Count; i++)
            {
                FixedTrap trap = _fixed[i];
                _owners.WriteFixed((byte)i, trap.Bounds, trap.Model.transform.position,
                    trap.Info.GameBoxXRotation, trap.Info.GameBoxYRotation);
            }
        }

        private void WriteTrapOwner(Trap trap)
        {
            int allocation = _fixed.Count + _traps.IndexOf(trap);
            _owners.UpdatePurchased((byte)allocation, 60 + trap.Type, trap.Position, ref trap.Rects);
        }

        private bool TrapHitsActor(Trap trap, Ghost ghost) => GhostHuntGeometry.Intersects(
            GhostHuntGeometry.ObjectBox(trap.Bounds, trap.Position, trap.XRotation, TrapYRotation(trap)),
            GhostHuntGeometry.ActorBox(GhostHuntGeometry.ReadActor(ghost.Actor.Model), ghost.Pose.Render.ToUnityPosition()));

        private bool TrapMotionBlocked(Vector3 current, Vector3 candidate, out Vector3 impact)
        {
            impact = current;
            if (!_map.IsTilePositionInsideTileMap(_map.GetTilePosition(current, 0), 0))
                return true;
            return GhostHuntGeometry.TryHitWalls(_walls, current, candidate, out impact);
        }

        private bool CanCarryActor(Ghost ghost, Vector3 position)
        {
            if (!_map.TryGetTile(position, 0, out NavTile tile))
                return false;
            return tile.IsWalkable() && tile.DistanceToNearestObstacle >= ghost.Clearance;
        }

        private void ScanFixedContact(Vector3 position)
        {
            byte owner = _owners.GetOwner(position);
            bool sameOwner = owner == _lastFixedOwner;
            if (owner < _fixed.Count)
            {
                FixedTrap trap = _fixed[owner];
                if (!sameOwner && !trap.Busy && IsFixedTrapReady(_absoluteClock, trap.CompletedAt))
                {
                    _screen.Context.PlaySound?.Invoke("wd050"); // 42A4D9, native57/58 admission only.
                    trap.Busy = true;
                    trap.Started = false;
                }
            }
            _lastFixedOwner = owner;
        }

        private void ScanTrapContacts()
        {
            ScanFixedContact(_playerPose.Wanted.ToUnityPosition());
            foreach (Ghost ghost in _ghosts)
            {
                ScanFixedContact(ghost.Pose.Wanted.ToUnityPosition());
                byte owner = _owners.GetOwner(NativeTilePosition(ghost.Pose.Wanted));
                int index = owner - _fixed.Count;
                if (index < 0 || index >= _traps.Count || ghost.Type != 0 && ghost.Recovery.Busy)
                    continue;
                Trap trap = _traps[index];
                if (trap.Active && _owners.TouchesPurchased(trap.Rects.Additional, ghost.Pose.Render.ToUnityPosition()))
                {
                    trap.NativeNonBlocking = ghost.CanTriggerTrap;
                    if (trap.NativeNonBlocking)
                        QueueTrap(trap, ghost, false, 0);
                }
            }
        }
    }
}
#endif
