// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using System;
    using System.Collections.Generic;
    using V = Core.Primitives.GameBoxVector3;

    internal readonly struct GhostHuntAiTile
    {
        internal readonly int X, Y;

        internal GhostHuntAiTile(int x, int y)
        {
            X = x;
            Y = y;
        }
    }

    // A 409096/409287/409340/41CDA6. Cache only lengths/normals; no
    // line-of-sight smoothing, waypoint pruning or ThetaStar adaptation.
    internal sealed class GhostHuntAiPath
    {
        internal V[] Points = Array.Empty<V>();
        internal float[] Lengths = Array.Empty<float>();
        internal V[] Normals = Array.Empty<V>();
        internal float TotalLength;

        internal void Set(V[] points)
        {
            Points = points;
            Lengths = new float[points.Length];
            Normals = new V[points.Length];
            TotalLength = 0f;
            for (int i = 1; i < points.Length; i++)
            {
                V offset = GhostHuntAiMath.Subtract(points[i], points[i - 1]);
                float length = (float)GhostHuntAiMath.Length(offset);
                Lengths[i] = length;
                Normals[i] = GhostHuntAiMath.Scale(offset, (float)(1d / length));
                TotalLength = (float)((double)TotalLength + length);
            }
            if (points.Length > 1)
            {
                Lengths[0] = Lengths[1];
                Normals[0] = Normals[1];
            }
        }

        internal V Project(V point, out float along)
        {
            float best = float.MaxValue, total = 0f;
            along = 0f;
            V chosen = Points.Length > 0 ? Points[0] : new V();
            for (int i = 1; i < Points.Length; i++)
            {
                float projection = GhostHuntAiMath.Dot(Normals[i], GhostHuntAiMath.Subtract(point, Points[i - 1]));
                V candidate;
                if (projection < 0f)
                {
                    projection = 0f;
                    candidate = Points[i - 1];
                }
                else if (projection > Lengths[i])
                {
                    projection = Lengths[i];
                    candidate = Points[i];
                }
                else
                    candidate = GhostHuntAiMath.Add(Points[i - 1], GhostHuntAiMath.Scale(Normals[i], projection));
                float distance = (float)GhostHuntAiMath.Length(GhostHuntAiMath.Subtract(point, candidate));
                if (distance < best)
                {
                    best = distance;
                    chosen = candidate;
                    along = (float)((double)total + projection);
                }
                total = (float)((double)total + Lengths[i]);
            }
            return chosen;
        }

        internal float DistanceAlong(V point)
        {
            Project(point, out float along);
            return along;
        }

        internal V At(float distance)
        {
            if (Points.Length == 0)
                return new V();
            if (distance < 0f)
                return Points[0];
            for (int i = 1; i < Points.Length; i++)
            {
                if (Lengths[i] < distance)
                {
                    distance -= Lengths[i];
                    continue;
                }
                float ratio = distance / Lengths[i];
                return new V((float)((double)Points[i - 1].X + ((double)Points[i].X - Points[i - 1].X) * ratio),
                    (float)((double)Points[i - 1].Y + ((double)Points[i].Y - Points[i - 1].Y) * ratio),
                    (float)((double)Points[i - 1].Z + ((double)Points[i].Z - Points[i - 1].Z) * ratio));
            }
            return Points[Points.Length - 1];
        }
    }

    // Exact game-owned A* ordering/budget contract. Engine sqrt/rounding is
    // explicitly the P-source-compatible managed boundary, not A bit identity.
    internal sealed class GhostHuntAiPlanner
    {
        private static readonly int[] Dx = { 0, 0, -1, 1, -1, 1, 1, -1 };
        private static readonly int[] Dy = { -1, 1, 0, 0, -1, 1, -1, 1 };
        private static readonly float[] Costs = { 1f, 1f, 1.5f, 1.25f, 1f, 1f, 1f, 1f };
        private readonly Func<int, int, bool> _planner;
        private readonly Func<int, int, bool> _ordinary;
        private readonly Func<int, int, byte> _distance;
        private readonly Func<int, int, V> _center;

        internal GhostHuntAiPlanner(Func<int, int, bool> planner, Func<int, int, bool> ordinary,
            Func<int, int, byte> distance, Func<int, int, V> center)
        {
            _planner = planner ?? throw new ArgumentNullException(nameof(planner));
            _ordinary = ordinary ?? throw new ArgumentNullException(nameof(ordinary));
            _distance = distance ?? throw new ArgumentNullException(nameof(distance));
            _center = center ?? throw new ArgumentNullException(nameof(center));
        }

        private sealed class Node
        {
            internal int X, Y;
            internal float G, H, F;
            internal Node Parent;
            internal readonly List<Node> Children = new List<Node>(8);
        }

        private float Cost(int sx, int sy, int x, int y)
        {
            int dx = x - sx, dy = y - sy;
            float length = (float)Math.Sqrt((float)(dx * dx + dy * dy));
            byte distance = _distance(x, y);
            if (distance >= Costs.Length)
                throw new InvalidOperationException("Native NAV distance is outside the eight-entry A* cost table.");
            return (float)((double)length * Costs[distance]);
        }

        // 4216BC uses ordinary role255, not planner or ObjCanRoleGo. It tests
        // the goal twice; the final destination is neither tested nor stored.
        internal GhostHuntAiTile CorrectGoal(GhostHuntAiTile goal, GhostHuntAiTile start)
        {
            GhostHuntAiTile result = goal;
            if (!_ordinary(goal.X, goal.Y))
                return result;
            int x = goal.X, y = goal.Y;
            int ax = Math.Abs(start.X - x), ay = Math.Abs(start.Y - y);
            int sx = start.X >= x ? 1 : -1, sy = start.Y >= y ? 1 : -1;
            bool majorX = ax >= ay;
            int major = majorX ? ax : ay, minor = majorX ? ay : ax;
            int error = minor * 2 - major;
            for (int step = 1; step <= major; step++)
            {
                if (!_ordinary(x, y))
                    return result;
                result = new GhostHuntAiTile(x, y);
                if (error >= 0)
                {
                    if (majorX)
                        y += sy;
                    else
                        x += sx;
                    error -= major * 2;
                }
                if (majorX)
                    x += sx;
                else
                    y += sy;
                error += minor * 2;
            }
            return result;
        }

        internal V[] Find(GhostHuntAiTile start, GhostHuntAiTile goal)
        {
            if (!_planner(start.X, start.Y))
                return Array.Empty<V>();
            if (!_planner(goal.X, goal.Y))
                goal = CorrectGoal(goal, start);
            var open = new List<Node>();
            var closed = new Dictionary<int, Node>();
            var opened = new Dictionary<int, Node>();
            var first = new Node { X = start.X, Y = start.Y, H = Cost(start.X, start.Y, goal.X, goal.Y) };
            first.F = first.H;
            open.Add(first);
            opened.Add(Key(first.X, first.Y), first);
            Node selected = null;
            int timer = 0;
            while (true)
            {
                timer++;
                Node best = open.Count > 0 ? open[0] : null;
                if (best != null)
                {
                    open.RemoveAt(0);
                    opened.Remove(Key(best.X, best.Y));
                    closed[Key(best.X, best.Y)] = best;
                }
                if (best == null || timer > 300)
                    break;
                if (Key(best.X, best.Y) == Key(goal.X, goal.Y))
                {
                    selected = best;
                    break;
                }
                if (selected == null || best.H < selected.H)
                    selected = best;
                for (int direction = 0; direction < 8; direction++)
                {
                    int x = best.X + Dx[direction], y = best.Y + Dy[direction];
                    if (!_planner(x, y))
                        continue;
                    float g = (float)((double)best.G + Cost(best.X, best.Y, x, y));
                    int key = Key(x, y);
                    if (opened.TryGetValue(key, out Node old))
                    {
                        best.Children.Add(old);
                        if (g < old.G)
                        {
                            old.Parent = best;
                            old.G = g;
                            old.F = g + old.H;
                        }
                        // Deliberately do not re-sort the existing OPEN node.
                    }
                    else if (closed.TryGetValue(key, out old))
                    {
                        best.Children.Add(old);
                        if (g < old.G)
                        {
                            old.Parent = best;
                            old.G = g;
                            old.F = g + old.H;
                            Propagate(old);
                        }
                    }
                    else
                    {
                        var next = new Node { X = x, Y = y, Parent = best, G = g, H = Cost(x, y, goal.X, goal.Y) };
                        next.F = next.G + next.H;
                        int index = 0;
                        while (index < open.Count && open[index].F < next.F)
                            index++;
                        open.Insert(index, next);
                        opened.Add(key, next);
                        best.Children.Add(next);
                    }
                }
            }
            if (selected == null)
                return Array.Empty<V>();
            var reversed = new List<Node>();
            for (Node cursor = selected; cursor != null; cursor = cursor.Parent)
                reversed.Add(cursor);
            reversed.Reverse();
            int count = Math.Min(256, reversed.Count);
            if (count <= 1)
                return Array.Empty<V>();
            var points = new V[count];
            for (int i = 0; i < count; i++)
            {
                V center = _center(reversed[i].X, reversed[i].Y);
                points[i] = new V(center.X, 0f, center.Z);
            }
            return points;
        }

        private static int Key(int x, int y) => x + y * 512;

        private void Propagate(Node root)
        {
            var stack = new Stack<Node>();
            PushImprovedChildren(root, stack);
            while (stack.Count > 0)
                PushImprovedChildren(stack.Pop(), stack);
        }

        private void PushImprovedChildren(Node parent, Stack<Node> stack)
        {
            foreach (Node child in parent.Children)
            {
                float g = (float)((double)parent.G + Cost(parent.X, parent.Y, child.X, child.Y));
                if (g >= child.G)
                    continue;
                child.G = g;
                child.F = child.G + child.H;
                child.Parent = parent;
                stack.Push(child);
            }
        }
    }
}
#endif
