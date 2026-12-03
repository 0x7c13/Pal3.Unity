// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using System;
    using System.Collections.Generic;
    using Core.DataReader.Nav;
    using Core.Primitives;

    // A game-code tree/order with P-source collision compatibility. The A
    // GBENGINE bodies are unavailable; this is not a bit-exact engine claim.
    // All positions, ray origins and lengths use native GameBox units.
    internal sealed class GhostHuntNavProjection
    {
        private readonly Node _root;
        private readonly Func<GameBoxVector3, float> _length;

        internal GhostHuntNavProjection(NavFile nav, Func<GameBoxVector3, float> length = null)
            : this(LayerZero(nav), length)
        {
        }

        internal GhostHuntNavProjection(NavMeshData layer, Func<GameBoxVector3, float> length = null)
        {
            _length = length ?? OrdinarySourceLength;
            GameBoxVector3[] vertices = layer.GameBoxVertices ?? throw new ArgumentException("NAV vertices are missing.");
            ushort[] indices = layer.NativeGameBoxTriangleIndices ??
                throw new ArgumentException("Raw NAV triangle indices are required; visual winding is not a substitute.");
            if (indices.Length % 3 != 0)
                throw new ArgumentException("NAV triangle indices must be triples.");
            foreach (ushort index in indices)
            {
                if (index >= vertices.Length)
                    throw new ArgumentException("NAV triangle index exceeds its vertex buffer.");
            }
            if (indices.Length == 0)
                return;

            var bounds = new Box(vertices[0], vertices[0]);
            foreach (GameBoxVector3 vertex in vertices)
                bounds.Include(vertex);
            bounds.Min.X -= 12;
            bounds.Min.Z -= 12;
            bounds.Max.X += 12;
            bounds.Max.Z += 12;
            _root = new Node(bounds, 0);
            for (int i = 0; i < indices.Length; i += 3)
            {
                // Values are copied; cached resource arrays are never retained
                // or modified, including the display-only winding array.
                var triangle = new Triangle(vertices[indices[i]], vertices[indices[i + 1]], vertices[indices[i + 2]], i / 3);
                _root.PassTriangle(triangle);
            }
        }

        internal bool TryHit(GameBoxVector3 origin, GameBoxVector3 direction, out Hit hit)
        {
            hit = new Hit(default, float.MaxValue, -1);
            bool found = false;
            _root?.Query(origin, direction, _length, ref found, ref hit);
            return found;
        }

        // The owner supplies the SAME camera eye/ray used by the current scene
        // view. PointScrToWorld must accept native NDC, not viewport coordinates.
        internal GameBoxVector3 ProjectTarget(GameBoxVector3 eye, GameBoxVector3 rayOrigin,
            GameBoxVector3 rayDirection, float ndcX, float ndcY, Func<float, float, GameBoxVector3> pointScrToWorld)
        {
            if (pointScrToWorld == null)
                throw new ArgumentNullException(nameof(pointScrToWorld));
            return TryHit(rayOrigin, rayDirection, out Hit hit)
                ? hit.Position
                : FallbackTarget(eye, ndcX, ndcY, pointScrToWorld);
        }

        // The caller's finite screen coordinates produce finite, int-range NDC.
        // 54124C sets x87 truncate-toward-zero; no Clamp or positive-t test.
        internal static GameBoxVector3 FallbackTarget(GameBoxVector3 eye, float ndcX, float ndcY,
            Func<float, float, GameBoxVector3> pointScrToWorld)
        {
            if (pointScrToWorld == null)
                throw new ArgumentNullException(nameof(pointScrToWorld));
            GameBoxVector3 sample = pointScrToWorld((float)(int)ndcX, (float)(int)ndcY);
            GameBoxVector3 direction = sample - eye;
            if (!(Math.Abs(direction.Y) > .00005f))
                return default;
            //514F29..514F4C retains the quotient and multiply/add until each
            // final Single store. Double is an x87-compatible approximation;
            // an intermediate Single can even change the selected NAV tile.
            double parameter = -(double)sample.Y / direction.Y;
            return new GameBoxVector3((float)(sample.X + direction.X * parameter),
                (float)(sample.Y + direction.Y * parameter), (float)(sample.Z + direction.Z * parameter));
        }

        private static NavMeshData LayerZero(NavFile nav)
        {
            if (nav == null)
                throw new ArgumentNullException(nameof(nav));
            if (nav.MeshData == null || nav.MeshData.Length == 0)
                throw new ArgumentException("NAV face layer zero is missing.", nameof(nav));
            return nav.MeshData[0];
        }

        private static float OrdinarySourceLength(GameBoxVector3 delta)
        {
            // P's non-_FASTCODE branch; an engine-specific length backend can
            // be injected without changing native strict-nearest traversal.
            float squared = delta.X * delta.X + delta.Y * delta.Y + delta.Z * delta.Z;
            return (float)Math.Sqrt(squared);
        }

        private static float Dot(GameBoxVector3 a, GameBoxVector3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        private static GameBoxVector3 Cross(GameBoxVector3 a, GameBoxVector3 b) => new(
            a.Y * b.Z - a.Z * b.Y,
            -a.X * b.Z + a.Z * b.X,
            a.X * b.Y - a.Y * b.X);

        private static bool TriangleHit(GameBoxVector3 origin, GameBoxVector3 direction, Triangle triangle,
            out GameBoxVector3 point)
        {
            point = default;
            GameBoxVector3 e1 = triangle.B - triangle.A;
            GameBoxVector3 e2 = triangle.C - triangle.A;
            GameBoxVector3 s = origin - triangle.A;
            GameBoxVector3 p = Cross(direction, e2);
            GameBoxVector3 q = Cross(s, e1);
            float reciprocal = Dot(p, e1);
            if (reciprocal == 0)
                return false;
            reciprocal = 1f / reciprocal;
            float u = Dot(p, s) * reciprocal;
            float v = Dot(q, direction) * reciprocal;
            if (!(u >= 0 && v >= 0 && u + v <= 1f))
                return false;
            point = new GameBoxVector3(
                (1f - u - v) * triangle.A.X + u * triangle.B.X + v * triangle.C.X,
                (1f - u - v) * triangle.A.Y + u * triangle.B.Y + v * triangle.C.Y,
                (1f - u - v) * triangle.A.Z + u * triangle.B.Z + v * triangle.C.Z);
            return true;
        }

        private static float IntersectAxisPlane(float origin, float direction, float coordinate)
        {
            // P compares its float temp with unsuffixed double +/-1e-6.
            return direction < .000001d && direction > -.000001d
                ? float.MaxValue : (coordinate - origin) / direction;
        }

        private static bool BoxHit(GameBoxVector3 origin, GameBoxVector3 direction, Box box)
        {
            float tx1 = IntersectAxisPlane(origin.X, direction.X, box.Max.X);
            float ty1 = IntersectAxisPlane(origin.Y, direction.Y, box.Max.Y);
            float tz1 = IntersectAxisPlane(origin.Z, direction.Z, box.Max.Z);
            // Preserve the source's unusual axis-parallel branch, including
            // its lack of the general branch's farthest>=0 condition.
            if (tx1 == float.MaxValue || ty1 == float.MaxValue || tz1 == float.MaxValue)
            {
                if (tx1 != float.MaxValue)
                    return origin.Y >= box.Min.Y && origin.Y <= box.Max.Y && origin.Z >= box.Min.Z && origin.Z <= box.Max.Z;
                if (ty1 != float.MaxValue)
                    return origin.X >= box.Min.X && origin.X <= box.Max.X && origin.Z >= box.Min.Z && origin.Z <= box.Max.Z;
                return origin.Y >= box.Min.Y && origin.Y <= box.Max.Y && origin.X >= box.Min.X && origin.X <= box.Max.X;
            }
            float tx2 = IntersectAxisPlane(origin.X, direction.X, box.Min.X);
            float ty2 = IntersectAxisPlane(origin.Y, direction.Y, box.Min.Y);
            float tz2 = IntersectAxisPlane(origin.Z, direction.Z, box.Min.Z);
            float nearest = Math.Max(Math.Min(tx1, tx2), Math.Max(Math.Min(ty1, ty2), Math.Min(tz1, tz2)));
            float farthest = Math.Min(Math.Max(tx1, tx2), Math.Min(Math.Max(ty1, ty2), Math.Max(tz1, tz2)));
            return farthest >= 0 && nearest <= farthest;
        }

        internal readonly struct Hit
        {
            internal readonly GameBoxVector3 Position;
            internal readonly float Distance;
            internal readonly int SourceFaceIndex;

            internal Hit(GameBoxVector3 position, float distance, int sourceFaceIndex)
            {
                Position = position;
                Distance = distance;
                SourceFaceIndex = sourceFaceIndex;
            }
        }

        private readonly struct Triangle
        {
            internal readonly GameBoxVector3 A;
            internal readonly GameBoxVector3 B;
            internal readonly GameBoxVector3 C;
            internal readonly int Face;

            internal Triangle(GameBoxVector3 a, GameBoxVector3 b, GameBoxVector3 c, int face)
            {
                A = a;
                B = b;
                C = c;
                Face = face;
            }

            internal Box Bounds()
            {
                var box = new Box(A, A);
                box.Include(B);
                box.Include(C);
                return box;
            }
        }

        private struct Box
        {
            internal GameBoxVector3 Min;
            internal GameBoxVector3 Max;

            internal Box(GameBoxVector3 min, GameBoxVector3 max)
            {
                Min = min;
                Max = max;
            }

            internal void Include(GameBoxVector3 point)
            {
                if (point.X < Min.X)
                    Min.X = point.X;
                if (point.Y < Min.Y)
                    Min.Y = point.Y;
                if (point.Z < Min.Z)
                    Min.Z = point.Z;
                if (point.X > Max.X)
                    Max.X = point.X;
                if (point.Y > Max.Y)
                    Max.Y = point.Y;
                if (point.Z > Max.Z)
                    Max.Z = point.Z;
            }
        }

        private sealed class Node
        {
            private readonly int _level;
            private readonly List<Triangle> _triangles = new();
            private readonly Node[] _children = new Node[4];
            private Box _bounds;

            internal Node(Box bounds, int level)
            {
                _bounds = bounds;
                _level = level;
            }

            internal void PassTriangle(Triangle triangle)
            {
                Box box = triangle.Bounds();
                float width = _bounds.Max.X - _bounds.Min.X;
                float depth = _bounds.Max.Z - _bounds.Min.Z;
                if (box.Max.X - box.Min.X < width / 2f && box.Max.Z - box.Min.Z < depth / 2f && _level < 10)
                {
                    GameBoxVector3 center = (_bounds.Max + _bounds.Min) * .5f;
                    GameBoxVector3 faceCenter = (box.Max + box.Min) * .5f;
                    int index;
                    if (faceCenter.X > center.X)
                    {
                        center.X += width / 4f;
                        if (faceCenter.Z > center.Z)
                        {
                            index = 3;
                            center.Z += depth / 4f;
                        }
                        else
                        {
                            index = 0;
                            center.Z -= depth / 4f;
                        }
                    }
                    else
                    {
                        center.X -= width / 4f;
                        if (faceCenter.Z > center.Z)
                        {
                            index = 2;
                            center.Z += depth / 4f;
                        }
                        else
                        {
                            index = 1;
                            center.Z -= depth / 4f;
                        }
                    }
                    if (_children[index] == null)
                    {
                        var half = new GameBoxVector3(width / 4f, 0, depth / 4f);
                        _children[index] = new Node(new Box(center - half, center + half), _level + 1);
                    }
                    _children[index].PassTriangle(triangle);
                }
                else
                {
                    _triangles.Add(triangle);
                }
                _bounds.Include(triangle.A);
                _bounds.Include(triangle.B);
                _bounds.Include(triangle.C);
            }

            internal void Query(GameBoxVector3 origin, GameBoxVector3 direction, Func<GameBoxVector3, float> length,
                ref bool found, ref Hit hit)
            {
                if (!BoxHit(origin, direction, _bounds))
                    return;
                foreach (Triangle triangle in _triangles)
                {
                    if (!TriangleHit(origin, direction, triangle, out GameBoxVector3 point))
                        continue;
                    float distance = length(point - origin);
                    if (distance < hit.Distance)
                    {
                        found = true;
                        hit = new Hit(point, distance, triangle.Face);
                    }
                }
                for (int i = 0; i < _children.Length; i++)
                    _children[i]?.Query(origin, direction, length, ref found, ref hit);
            }
        }
    }
}
#endif
