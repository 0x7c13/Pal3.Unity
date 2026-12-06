// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GamePlay
{
    using System;
    using System.Collections.Generic;
    using Core.DataReader.Scn;
    using UnityEngine;

    internal static class SavingPointInteractionRules
    {
        internal const float SelectionDistance = 600f / 20f;
        internal const float SpaceDistance = 100f / 20f;
        internal const float ApproachDistance = 48f / 20f;
        internal const float FinalDistance = (24f + 108f) / 20f;

        internal static bool CanSelect(Vector3 player, Vector3 point, int playerLayer, int pointLayer, byte times) =>
            times != 0 && playerLayer == pointLayer && Vector3.Distance(player, point) < SelectionDistance;

        internal static bool IsNearForSpace(Vector3 player, Vector3 point, Vector3 forward)
        {
            Vector3 offset = point - player;
            offset.y = 0;
            // Create destroys the initial model first, leaving its one-GB
            // fallback radius. Save-point FX do not recompute that radius.
            return offset.sqrMagnitude < 10001f / 400f && IsInView(player, point, forward);
        }

        internal static bool IsInView(Vector3 player, Vector3 point, Vector3 forward)
        {
            Vector3 offset = point - player;
            offset.y = 0;
            forward.y = 0;
            return offset.sqrMagnitude <= (435f / 20f) * (435f / 20f) &&
                (offset.sqrMagnitude < (96f / 20f) * (96f / 20f) ||
                    Vector3.Dot(offset.normalized, forward.normalized) > .87f);
        }

        internal readonly struct SpaceCandidate
        {
            internal readonly ScnObjectInfo Info;
            internal readonly bool Active;
            internal readonly Vector3 Position;

            internal SpaceCandidate(ScnObjectInfo info, bool active, Vector3 position)
            {
                Info = info;
                Active = active;
                Position = position;
            }
        }

        internal static bool HasNativeInvestigationFlag(ScnObjectInfo info)
        {
#if PAL3
            return (int)info.Type is 14 or 15 or 16 or 11 or 12 or 19 or 20 or 23 or 24 or 26 or 27 or 41 or 42;
#elif PAL3A
            return (int)info.Type is 14 or 2 or 15 or 16 or 11 or 12 or 19 or 20 or 23 or 24 or 26 or 27 or 41 or 42 or
                45 or 50 or 55 or 57 or 58 or 59;
#endif
        }

        internal static int FindNativeSpaceCandidate(IReadOnlyList<SpaceCandidate> candidates,
            Vector3 player, Vector3 forward, int layer, out float lastDistanceSquared)
        {
            int nearest = -1;
            float minimum = float.PositiveInfinity;
            lastDistanceSquared = float.NaN;
            // Native Scene enumerates allocations in original SCN order. Its
            // final range check intentionally uses the last accepted distance,
            // although its selected object is the nearest allocation.
            for (int index = 0; index < candidates.Count; index++)
            {
                SpaceCandidate candidate = candidates[index];
                if (!candidate.Active || candidate.Info.Times == 0 || candidate.Info.LayerIndex != layer ||
                    !HasNativeInvestigationFlag(candidate.Info) || !IsInView(player, candidate.Position, forward))
                    continue;
                Vector3 offset = candidate.Position - player;
                offset.y = 0;
                lastDistanceSquared = offset.sqrMagnitude;
                if (lastDistanceSquared < minimum)
                {
                    minimum = lastDistanceSquared;
                    nearest = index;
                }
            }
            return nearest;
        }

        internal static bool PassesSavingPointSpaceRange(float lastDistanceSquared) => lastDistanceSquared < 10001f / 400f;

        internal static Vector3 GetApproachTarget(Vector3 player, Vector3 point)
        {
            Vector3 offset = player - point;
            offset.y = 0;
            Vector3 target = point + offset.normalized * ApproachDistance;
            target.y = player.y;
            return target;
        }

        internal static bool IsWithinFinalDistance(Vector3 player, Vector3 point)
        {
            Vector3 offset = player - point;
            offset.y = 0;
            return offset.sqrMagnitude <= FinalDistance * FinalDistance;
        }

        internal static bool CanSelectFromTouch(Vector3 player, Vector3 point, int playerLayer, int pointLayer, byte times) =>
            CanSelect(player, point, playerLayer, pointLayer, times) && IsWithinFinalDistance(player, point);

        // The native line check samples both endpoints, and never searches for
        // an alternative route around a blocked tile.
        internal static bool IsStraightLineClear(Vector2Int from, Vector2Int to, Func<int, int, bool> canGo)
        {
            if (!canGo(from.x, from.y) || !canGo(to.x, to.y))
                return false;
            int x = from.x, y = from.y;
            int dx = Math.Abs(to.x - x), dy = Math.Abs(to.y - y);
            int sx = x < to.x ? 1 : -1, sy = y < to.y ? 1 : -1;
            bool steep = dy > dx;
            int major = steep ? dy : dx, minor = steep ? dx : dy;
            int error = 2 * minor - major;
            for (int step = 1; step <= major; step++)
            {
                if (!canGo(x, y))
                    return false;
                if (error >= 0)
                {
                    if (steep)
                        x += sx;
                    else
                        y += sy;
                    error -= 2 * major;
                }
                if (steep)
                    y += sy;
                else
                    x += sx;
                error += 2 * minor;
            }
            return true;
        }
    }
}
