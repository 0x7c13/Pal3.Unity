// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using System;
    using System.Collections.Generic;
    using Core.Primitives;
    using UnityEngine;

    // Placement owns three independent native rectangles. Input supplies the
    // editing cursor; model hit boxes do not determine purchase eligibility.
    internal sealed partial class GhostHuntRound
    {
        private Trap _placingTrap;

        private GameBoxRect PlacementRect(Vector3 position)
        {
            Vector2Int tile = _map.GetTilePosition(position, 0);
            return new GameBoxRect(tile.x - 1, tile.y - 1, tile.x + 1, tile.y + 1);
        }

        private bool PlacementAllowed(Vector3 position)
        {
            GameBoxRect candidate = PlacementRect(position);
            var layer = _map.GetLayer(0);
            if (candidate.Left < 0 || candidate.Top < 0 ||
                candidate.Right >= layer.Width || candidate.Bottom >= layer.Height)
                return false;
            for (int y = candidate.Top; y <= candidate.Bottom; y++)
                for (int x = candidate.Left; x <= candidate.Right; x++)
                {
                    if (!_map.TryGetTile(new Vector2Int(x, y), 0, out var tile) ||
                        tile.DistanceToNearestObstacle < 2)
                        return false;
                }
            if (_owners.GetOwner(new Vector2Int(candidate.Left, candidate.Top)) != GhostHuntGeometry.EmptyOwner ||
                _owners.GetOwner(new Vector2Int(candidate.Left, candidate.Bottom)) != GhostHuntGeometry.EmptyOwner ||
                _owners.GetOwner(new Vector2Int(candidate.Right, candidate.Top)) != GhostHuntGeometry.EmptyOwner ||
                _owners.GetOwner(new Vector2Int(candidate.Right, candidate.Bottom)) != GhostHuntGeometry.EmptyOwner)
                return false;
            // Native fixed 57/58 D4 is all zero after Create. Empty/default is
            // still an inclusive rectangle at (0,0), so do not skip it by IsEmpty.
            foreach (FixedTrap fixedTrap in _fixed)
                if (ContainsPlacementCorner(default, candidate))
                    return false;
            // No Active filter: 51501A traverses every live scene allocation.
            foreach (Trap trap in _traps)
                if (ContainsPlacementCorner(trap.Rects.Additional, candidate))
                    return false;
            return true;
        }

        private static bool ContainsPlacementCorner(GameBoxRect existing, GameBoxRect candidate) =>
            existing.IsPointInsideRect(candidate.Left, candidate.Top) ||
            existing.IsPointInsideRect(candidate.Left, candidate.Bottom) ||
            existing.IsPointInsideRect(candidate.Right, candidate.Top) ||
            existing.IsPointInsideRect(candidate.Right, candidate.Bottom);

        private void BeginPlacement(Trap trap)
        {
            int index = _traps.IndexOf(trap);
            if (index < 0 || !ReferenceEquals(_traps[_traps.Count - 1], trap))
                throw new InvalidOperationException("A newly purchased trap must be the last scene allocation.");
            byte allocation = checked((byte)(_fixed.Count + index));
            // Native Create writes C4 once. Common clear/fill would additionally
            // clear the default (0,0) slots and write D4 for 61/63, which is wrong here.
            trap.Rects = new GhostHuntGeometry.PurchasedRects { Current = PlacementRect(trap.Position) };
            _owners.WriteRect(allocation, trap.Rects.Current);
            // Generated Info.rotate starts at zero for every purchased type.
            trap.NativeYaw = 0f;
            trap.Direction = Vector3.forward;
            _aim = trap.Direction;
            ApplyTrapRotation(trap);
            if (trap.Type >= 4)
            {
                trap.Rects.Additional = trap.InfoRect;
                return;
            }
            _placingTrap = trap;
            // Direction preview begins only after the cursor leaves the first
            // placement rectangle (515BF8).
            _hint.text = trap.Type is 0 or 2
                ? "移到机关外选择朝向，再按确认。取消布置可退款，切换机关不退款。"
                : "选好触发位置再按确认。取消布置可退款，切换机关不退款。";
        }

        private bool ConfirmPendingPlacement()
        {
            Trap trap = _placingTrap;
            if (trap == null)
                return false;
            // A pending operation consumes this Primary even on invalid terrain;
            // it must not fall through and purchase a second object.
            if (!PlacementAllowed(_position))
            {
                _hint.text = "此位置不能作为触发位置，请选择空旷区域。";
                return true;
            }
            UpdatePendingPlacementDirection(_position);
            if (trap.Type is 0 or 2)
            {
                // Wood keeps the first position/rect; the second cursor chooses
                // direction only. There is no Common writer on this branch.
                trap.Rects.Additional = trap.InfoRect;
            }
            else
            {
                trap.InfoRect = PlacementRect(_position);
                trap.Rects.Additional = trap.InfoRect;
                // Gun/stone edit confirmation explicitly invokes 42CE61 after
                // copying the selected rect; C4 remains at the model position.
                WriteTrapOwner(trap);
            }
            _placingTrap = null;
            _hint.text = "机关已布置。";
            return true;
        }

        private void UpdatePendingPlacementDirection(Vector3 cursorPosition)
        {
            Trap trap = _placingTrap;
            if (trap == null)
                return;
            Vector2Int tile = _map.GetTilePosition(cursorPosition, 0);
            if (trap.InfoRect.IsPointInsideRect(tile.x, tile.y))
                return;
            Vector3 cursorCenter = Ground(cursorPosition);
            Vector3 direction = cursorCenter - trap.Position;
            direction.y = 0;
            if (direction.sqrMagnitude == 0)
                return;
            trap.NativeYaw = GhostHuntTrapAngles.EditingYaw(trap.Position, cursorCenter);
            // This horizontal direction is only the editing UI's facing cursor.
            // The moving object's three-dimensional direction is generated later.
            trap.Direction = direction.normalized;
            _aim = trap.Direction;
            ApplyTrapRotation(trap);
        }

        internal static Vector3 MoveBoundedEditingCursor(Vector3 position, Vector2 direction, float speed, float delta,
            float minX, float maxX, float minZ, float maxZ, Func<Vector3, float> groundY)
        {
            if (direction.sqrMagnitude <= 0f || delta <= 0f)
                return position;
            Vector3 target = position + new Vector3(direction.x, 0f, direction.y);
            Vector3 proposed = Vector3.MoveTowards(position, target, speed * delta);
            Vector3 clamped = new(Mathf.Clamp(proposed.x, minX, maxX), position.y, Mathf.Clamp(proposed.z, minZ, maxZ));
            clamped.y = groundY(clamped);
            return clamped;
        }

        private void GetEditingMapBounds(out float minX, out float maxX, out float minZ, out float maxZ)
        {
            var layer = _map.GetLayer(0);
            Vector3 first = _map.GetWorldPosition(new Vector2Int(0, 0), 0);
            Vector3 last = _map.GetWorldPosition(new Vector2Int(layer.Width - 1, layer.Height - 1), 0);
            minX = Math.Min(first.x, last.x);
            maxX = Math.Max(first.x, last.x);
            minZ = Math.Min(first.z, last.z);
            maxZ = Math.Max(first.z, last.z);
        }

        private Vector3 ClampEditingPosition(Vector3 position)
        {
            GetEditingMapBounds(out float minX, out float maxX, out float minZ, out float maxZ);
            return new Vector3(Mathf.Clamp(position.x, minX, maxX), position.y, Mathf.Clamp(position.z, minZ, maxZ));
        }

        private Vector3 MoveEditingCursor(Vector3 position, Vector2 direction, float delta)
        {
            GetEditingMapBounds(out float minX, out float maxX, out float minZ, out float maxZ);
            return MoveBoundedEditingCursor(position, direction, 15f, delta, minX, maxX, minZ, maxZ,
                candidate => Ground(candidate).y);
        }

        private void RotateAim()
        {
            if (!_editing && (_fixedControls || !_nativePlayerActorEnabled || _finished || _confirmEditingExit))
                return;
            _aim = Quaternion.Euler(0, 90, 0) * _aim;
            if (!_editing)
                SetNativePlayerYaw(_nativePlayerYaw - 90f, _nativeEntryHeadingCompatible);
            if (!_editing || _placingTrap == null)
                return;
            // Pointer and directional controls feed the same second-step cursor
            // and eligibility check; rotating never confirms an invalid region.
            _position = Ground(ClampEditingPosition(_placingTrap.Position + _aim * 1.8f));
            UpdatePendingPlacementDirection(_position);
        }

        private bool CancelPendingPlacement()
        {
            Trap trap = _placingTrap;
            if (trap == null)
                return false;
            int index = _traps.Count - 1;
            // Begin/reset clears the reference. A stale operation must not remove
            // another allocation or issue a refund after its object was replaced.
            if (index < 0 || !ReferenceEquals(_traps[index], trap))
            {
                _placingTrap = null;
                return true;
            }
            if (!_inventory.TryApplyInventoryChanges(new Dictionary<int, long>(), Prices[trap.Type]))
            {
                _hint.text = "当前金钱无法容纳退款，请先完成布置。";
                return true;
            }
            _refundableTrapSpend -= Prices[trap.Type];
            ClearEditingTrapRects(index, trap);
            _stage.Remove(trap.Model);
            _traps.RemoveAt(index);
            _placingTrap = null;
            // 515BDA refunds the wallet, but does not subtract Edit+74. Keep the
            // observed original cancellation accounting boundary, unlike Delete.
            _hint.text = "已取消本件布置并退还费用。";
            return true;
        }

        private void DiscardPendingPlacementOnTypeChange()
        {
            Trap trap = _placingTrap;
            if (trap == null)
                return;
            int index = _traps.Count - 1;
            if (index >= 0 && ReferenceEquals(_traps[index], trap))
            {
                ClearEditingTrapRects(index, trap);
                _stage.Remove(trap.Model);
                _traps.RemoveAt(index);
            }
            // Native type selection deletes its unfinished last object without
            // refunding the wallet or reducing the recorded purchase expense.
            _placingTrap = null;
        }

        private void DeleteTrapInEditing()
        {
            if (!AcceptsCallbacks || ConsumedResultInput || !_editing || _finished ||
                _confirmEditingExit || _placingTrap != null)
                return;
            byte owner = _owners.GetOwner(_position);
            int index = owner - _fixed.Count;
            if (owner == GhostHuntGeometry.EmptyOwner || index < 0 || index >= _traps.Count)
                return;
            Trap deleted = _traps[index];
            if (!_inventory.TryApplyInventoryChanges(new Dictionary<int, long>(), Prices[deleted.Type]))
                return;
            _trapSpend -= Prices[deleted.Type];
            _refundableTrapSpend -= Prices[deleted.Type];
            ClearEditingTrapRects(index, deleted);
            _stage.Remove(deleted.Model);
            _traps.RemoveAt(index);
            // Stable allocation shift. Native deletion writes only these two
            // rectangles for each shifted object; never rebuild fixed/model OBBs.
            for (int shifted = index; shifted < _traps.Count; shifted++)
            {
                byte allocation = checked((byte)(_fixed.Count + shifted));
                Trap trap = _traps[shifted];
                _owners.WriteRect(allocation, trap.InfoRect);
                _owners.WriteRect(allocation, trap.Rects.Current);
            }
        }

        private void ClearEditingTrapRects(int index, Trap trap)
        {
            byte allocation = checked((byte)(_fixed.Count + index));
            _owners.WriteRect(allocation, trap.InfoRect, true);
            _owners.WriteRect(allocation, trap.Rects.Current, true);
            _lastFixedOwner = byte.MaxValue;
        }
    }
}
#endif
