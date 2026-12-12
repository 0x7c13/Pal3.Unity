// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.Algorithm.PathFinding
{
    using System;
    using System.Collections.Generic;
    using PriorityQueue;

    public enum SearchType
    {
        None,
        Start,
        Goal,
        Open,
        Expanded,
        Path
    }

    internal class SearchNode
    {
        public int X
        {
            get; set;
        }

        public int Y
        {
            get; set;
        }

        public bool IsObstacle
        {
            get; set;
        }

        public SearchType SearchType
        {
            get; set;
        }

        public SearchNode Parent
        {
            get; private set;
        }

        private bool _opened;

        public bool Opened
        {
            get => _opened;
            set
            {
                _opened = value;
                if (_opened)
                {
                    _closed = false;
                }
            }
        }

        private bool _closed;

        public bool Closed
        {
            get => _closed;
            set
            {
                _closed = value;
                if (_closed)
                {
                    _opened = false;
                }
            }
        }

        public float GCost { get; set; } = float.MaxValue;

        public float HCost
        {
            get; set;
        }

        public void SetParent(SearchNode parent, float gCost)
        {
            Parent = parent;
            GCost = gCost;
        }

        // GCost + HCost
        public float CalculateFCost()
        {
            return GCost + HCost;
        }
    }

    /// <summary>
    /// Lazy theta* path finding algorithm.
    /// </summary>
    public static class LazyThetaStarPathFinder
    {
        private sealed class SearchGrid
        {
            private readonly SearchNode[,] _nodes;
            private readonly bool[,] _obstacles;
            private readonly float[,] _heuristics;

            internal SearchGrid((int width, int height) size, (int x, int y) goal,
                Func<(int x, int y), bool> isObstacle,
                Func<(int x, int y), (int x, int y), int> heuristicFunc)
            {
                _nodes = new SearchNode[size.width, size.height];
                _obstacles = new bool[size.width, size.height];
                _heuristics = new float[size.width, size.height];
                // Preserve the original eager callback order and per-cell snapshot.
                // Only the mutable search objects are created on demand.
                for (int x = 0; x < size.width; x++)
                {
                    for (int y = 0; y < size.height; y++)
                    {
                        _obstacles[x, y] = isObstacle((x, y));
                        _heuristics[x, y] = heuristicFunc((x, y), goal);
                    }
                }
            }

            internal SearchNode this[int x, int y] => _nodes[x, y] ??= new SearchNode
            {
                X = x,
                Y = y,
                IsObstacle = _obstacles[x, y],
                HCost = _heuristics[x, y]
            };

            internal int GetLength(int dimension) => _nodes.GetLength(dimension);
        }

        public static IList<(int x, int y)> FindPath(
            (int x, int y) from,
            (int x, int y) to,
            (int width, int height) gridSize,
            Func<(int x, int y), bool> isObstacle,
            Func<(int x, int y), (int x, int y), int> heuristicFunc,
            bool requireReachable = false)
        {
            var nodes = new SearchGrid(gridSize, to, isObstacle, heuristicFunc);

            SearchNode startNode = nodes[from.x, from.y];
            startNode.IsObstacle = false;
            startNode.SearchType = SearchType.Start;
            startNode.GCost = 0;

            SearchNode endNode = nodes[to.x, to.y];
            endNode.IsObstacle = false;
            startNode.SearchType = SearchType.Goal;

            return SearchPath(startNode, endNode, nodes, heuristicFunc, requireReachable);
        }

        private static IList<(int x, int y)> SearchPath(SearchNode startNode,
            SearchNode endNode,
            SearchGrid nodes,
            Func<(int x, int y), (int x, int y), int> heuristicFunc,
            bool requireReachable)
        {
            bool reached = false;
            IPriorityQueue<(int x, int y), float> searchQueue = new SimplePriorityQueue<(int x, int y)>();

            AddNodeToQueue(startNode, searchQueue);
            while (searchQueue.Count > 0)
            {
                (int x, int y) currentPosition = searchQueue.Dequeue();
                SearchNode node = GetNode(currentPosition.x, currentPosition.y, nodes);

                if (!(node.X == startNode.X && node.Y == startNode.Y))
                {
                    if (!(requireReachable
                        ? HasClearSegment(node.Parent, node, nodes)
                        : LineOfSight(node.Parent, node, nodes)))
                    {
                        node.SetParent(null, float.MaxValue);

                        List<SearchNode> currentNeighbors = GetNeighbors(node, nodes, requireReachable);
                        for (int i = 0; i < currentNeighbors.Count; i++)
                        {
                            SearchNode neighbor = currentNeighbors[i];
                            if (neighbor.Closed)
                            {
                                float newGCost = neighbor.GCost +
                                             heuristicFunc((neighbor.X, neighbor.Y), (node.X, node.Y));
                                if (newGCost < node.GCost)
                                    node.SetParent(neighbor, newGCost);
                            }
                        }
                    }
                }

                if (node == endNode)
                {
                    reached = node == startNode || node.Parent != null;
                    break;
                }

                node.SearchType = SearchType.Expanded;
                node.Closed = true;

                List<SearchNode> neighbors = GetNeighbors(node, nodes, requireReachable);
                for (int i = 0; i < neighbors.Count; i++)
                {
                    SearchNode neighbor = neighbors[i];
                    if (IsNeighborValid(neighbor))
                    {
                        if (neighbor.Opened == false)
                            neighbor.SetParent(null, float.MaxValue);

                        float oldGCost = neighbor.GCost;
                        ComputeCost(node, neighbor, startNode, heuristicFunc);
                        if (neighbor.GCost < oldGCost)
                        {
                            if (neighbor.Opened == false)
                            {
                                AddNodeToQueue(neighbor, searchQueue);
                            }
                        }
                    }
                }
            }

            if (requireReachable && !reached)
                return Array.Empty<(int x, int y)>();

            List<(int x, int y)> path = new();
            SearchNode lastNode = GetNode(endNode.X, endNode.Y, nodes);
            while (lastNode != null)
            {
                path.Add((lastNode.X, lastNode.Y));
                lastNode.SearchType = SearchType.Path;
                lastNode = lastNode.Parent;
            }

            path.Reverse();
            return path;
        }

        private static bool IsPositionInsideGrid(int x, int y, SearchGrid nodes)
        {
            return (x >= 0 && x < nodes.GetLength(0) && y >= 0 && y < nodes.GetLength(1));
        }

        private static SearchNode GetNode(int x, int y, SearchGrid nodes)
        {
            return IsPositionInsideGrid(x, y, nodes) ? nodes[x, y] : null;
        }

        private static bool IsNeighborValid(SearchNode neighbor)
        {
            return neighbor.Closed == false;
        }

        private static void AddNodeToQueue(SearchNode node, IPriorityQueue<(int x, int y), float> queue)
        {
            queue.Enqueue((node.X, node.Y), node.CalculateFCost());
            node.Opened = true;
            node.SearchType = SearchType.Open;
        }

        private static void ComputeCost(SearchNode currentNode,
            SearchNode nextNode,
            SearchNode startNode,
            Func<(int x, int y), (int x, int y), int> heuristicFunc)
        {
            SearchNode parent = (currentNode.X == startNode.X && currentNode.Y == startNode.Y) ?
                startNode : currentNode.Parent;

            float gCost = parent.GCost + heuristicFunc((parent.X, parent.Y), (nextNode.X, nextNode.Y));
            if (gCost < nextNode.GCost)
            {
                nextNode.SetParent(parent, gCost);
            }
        }

        private static List<SearchNode> GetNeighbors(SearchNode node, SearchGrid nodes, bool requireReachable)
        {
            List<SearchNode> result = new List<SearchNode>();
            (int x, int y) position = (node.X, node.Y);

            bool left = TryAddNode(position, -1, 0, result, nodes);
            bool right = TryAddNode(position, 1, 0, result, nodes);
            bool top = TryAddNode(position, 0, 1, result, nodes);
            bool bottom = TryAddNode(position, 0, -1, result, nodes);

            if (requireReachable ? left && top : left || top)
                TryAddNode(position, -1, 1, result, nodes);
            if (requireReachable ? left && bottom : left || bottom)
                TryAddNode(position, -1, -1, result, nodes);
            if (requireReachable ? right && bottom : right || bottom)
                TryAddNode(position, 1, -1, result, nodes);
            if (requireReachable ? right && top : right || top)
                TryAddNode(position, 1, 1, result, nodes);

            return result;
        }

        private static bool TryAddNode((int x, int y) curtPosition,
            int dx,
            int dy,
            List<SearchNode> result,
            SearchGrid nodes)
        {
            SearchNode node = GetNode(curtPosition.x + dx, curtPosition.y + dy, nodes);

            if (node is { IsObstacle: false })
            {
                result.Add(node);
                return true;
            }

            return false;
        }

        private static bool LineOfSight(SearchNode start, SearchNode end, SearchGrid nodes)
        {
            int x0 = start.X;
            int y0 = start.Y;
            int x1 = end.X;
            int y1 = end.Y;

            int dx = Math.Abs(x1 - x0);
            int dy = Math.Abs(y1 - y0);
            int sx = x0 < x1 ? 1 : -1;
            int sy = y0 < y1 ? 1 : -1;
            int err = dx - dy;

            while (true)
            {
                if (x0 == x1 && y0 == y1)
                {
                    return true;
                }

                SearchNode node = GetNode(x0, y0, nodes);
                if (node is { IsObstacle: true })
                {
                    return false;
                }

                int e2 = 2 * err;
                if (e2 > -dy)
                {
                    err -= dy;
                    x0 += sx;
                }

                if (e2 < dx)
                {
                    err += dx;
                    y0 += sy;
                }
            }
        }

        private static bool HasClearSegment(SearchNode start, SearchNode end, SearchGrid nodes)
        {
            int x = start.X;
            int y = start.Y;
            int dx = Math.Abs(end.X - x);
            int dy = Math.Abs(end.Y - y);
            int stepX = Math.Sign(end.X - x);
            int stepY = Math.Sign(end.Y - y);
            long crossingX = dy;
            long crossingY = dx;

            // Check every cell crossed by the center-to-center segment, including both sides of a corner.
            while (x != end.X || y != end.Y)
            {
                if (crossingX == crossingY && (nodes[x + stepX, y].IsObstacle || nodes[x, y + stepY].IsObstacle))
                    return false;

                bool advanceX = crossingX <= crossingY;
                bool advanceY = crossingY <= crossingX;
                if (advanceX)
                {
                    x += stepX;
                    crossingX += 2L * dy;
                }

                if (advanceY)
                {
                    y += stepY;
                    crossingY += 2L * dx;
                }

                if (nodes[x, y].IsObstacle)
                    return false;
            }

            return true;
        }
    }
}
