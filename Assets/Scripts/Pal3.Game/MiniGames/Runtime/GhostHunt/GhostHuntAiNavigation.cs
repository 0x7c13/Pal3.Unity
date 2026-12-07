// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using System;
    using V = Core.Primitives.GameBoxVector3;

    internal readonly struct GhostHuntAiOwner
    {
        internal readonly bool Active, NonBlocking, BypassPlanner;

        internal GhostHuntAiOwner(bool active, bool nonBlocking, bool bypassPlanner = false)
        {
            Active = active;
            NonBlocking = nonBlocking;
            BypassPlanner = bypassPlanner;
        }
    }

    // The real y01 live map contains only fixed57/58 and purchased60..68.
    // The139 authored walls belong to the separate native wall cache. These
    // policies deliberately do not pretend to implement non-CG49/51/etc rules.
    internal sealed class GhostHuntAiNavigation
    {
        private readonly int _width, _height;
        private readonly Func<int, int, byte> _distance;
        private readonly Func<int, int, float> _heightAt;
        private readonly Func<int, int, GhostHuntAiOwner> _owner;
        private readonly V _minimum;

        internal GhostHuntAiNavigation(int width, int height, V minimum, Func<int, int, byte> distance,
            Func<int, int, float> heightAt, Func<int, int, GhostHuntAiOwner> owner)
        {
            _width = width;
            _height = height;
            _minimum = minimum;
            _distance = distance;
            _heightAt = heightAt;
            _owner = owner;
        }

        internal GhostHuntAiTile Tile(V position) => new GhostHuntAiTile(
            (int)(((double)position.X - _minimum.X) / 12d), (int)(((double)position.Z - _minimum.Z) / 12d));

        internal bool Inside(int x, int y) => x >= 0 && y >= 0 && x < _width && y < _height;

        internal bool Planner(int x, int y, int clearance)
        {
            if (!Inside(x, y))
                return false;
            bool pass = _distance(x, y) >= clearance;
            GhostHuntAiOwner owner = _owner(x, y);
            if (!owner.Active)
                return pass;
            return owner.BypassPlanner || pass && owner.NonBlocking;
        }

        internal bool Ordinary(int x, int y)
        {
            if (!Inside(x, y))
                return false;
            bool pass = _distance(x, y) > 1;
            GhostHuntAiOwner owner = _owner(x, y);
            return owner.Active ? pass && owner.NonBlocking : pass;
        }

        internal bool CanGoto(AiActor actor, V position)
        {
            GhostHuntAiTile point = Tile(position);
            if (!Inside(point.X, point.Y))
                return false;
            if (_owner(point.X, point.Y).Active)
                return true;
            return _distance(point.X, point.Y) < 2 || Math.Abs((double)actor.RenderY - _heightAt(point.X, point.Y)) <= 28d;
        }

        internal bool TryAutoPosition(AiActor actor, V candidate)
        {
            GhostHuntAiTile tile = Tile(candidate);
            bool pass = Planner(tile.X, tile.Y, actor.Clearance);
            if (!pass && actor.CgMarker && actor.Type > 0)
            {
                actor.AlphaMode = true;
                actor.Alpha = 1f;
            }
            else
                actor.AlphaMode = false;
            if (actor.CgMarker && actor.Type > 0)
            {
                if (Inside(tile.X, tile.Y))
                {
                    actor.Pose.SetLogical(candidate);
                    return true;
                }
            }
            else if (pass)
            {
                actor.Pose.SetLogical(candidate);
                return true;
            }
            if (actor.Behavior == 2)
            {
                // Native AutoPosition first409287 computes along-distance,
                // then409340 resamples; do not shortcut to nearest chosen.
                float along = actor.Scratch.Path.DistanceAlong(actor.Pose.Wanted);
                V projected = actor.Scratch.Path.At(along);
                projected.Y = 0f;
                actor.Pose.SetWanted(projected);
                V delta = GhostHuntAiMath.Subtract(projected, actor.Position);
                GhostHuntAiTile point = Tile(projected);
                if (GhostHuntAiMath.Length(delta) > .05f && GhostHuntAiMath.Dot(GhostHuntAiMath.Normalize(delta), actor.Forward) > 0f &&
                    Planner(point.X, point.Y, actor.Clearance) && GhostHuntAiMath.Length(GhostHuntAiMath.Subtract(projected, candidate)) < 12d)
                {
                    actor.Pose.SetLogical(projected);
                    return true;
                }
            }
            return false;
        }

        internal bool CanDirectGo(V from, V to)
        {
            GhostHuntAiTile start = Tile(from), end = Tile(to);
            if (!Ordinary(start.X, start.Y) || !Ordinary(end.X, end.Y))
                return false;
            int x = start.X, y = start.Y, ax = Math.Abs(end.X - x), ay = Math.Abs(end.Y - y);
            int sx = end.X >= x ? 1 : -1, sy = end.Y >= y ? 1 : -1;
            bool majorX = ax >= ay;
            int major = majorX ? ax : ay, minor = majorX ? ay : ax, error = 2 * minor - major;
            for (int step = 1; step <= major; step++)
            {
                if (!Ordinary(x, y))
                    return false;
                if (error >= 0)
                {
                    if (majorX)
                        y += sy;
                    else
                        x += sx;
                    error -= 2 * major;
                }
                if (majorX)
                    x += sx;
                else
                    y += sy;
                error += 2 * minor;
            }
            return true;
        }
    }
}
#endif
