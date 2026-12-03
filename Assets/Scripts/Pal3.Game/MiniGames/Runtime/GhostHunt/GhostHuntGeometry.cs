// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using Core.DataReader.Cvd;
    using Core.DataReader.Mv3;
    using Core.DataReader.Pol;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Engine.Extensions;
    using GameSystems.Minimap;
    using Scene;
    using UnityEngine;

    // Public-facing positions/sizes are Unity units; cached resource geometry and
    // collision calculations retain native GB coordinates. No renderer bounds.
    internal static class GhostHuntGeometry
    {
        internal const byte EmptyOwner = byte.MaxValue;
        private const float Units = 20f;
        private static readonly Matrix4x4 Mirror = Matrix4x4.Scale(new Vector3(-1f, 1f, 1f));
        // 519BED constructs these faces itself; its order/winding differs from
        // SceneObj.GetPoints used by the general navigation rasterizer.
        private static readonly Vector3[][] Faces =
        {
            new[] { new Vector3(-1, 1, 1), new Vector3(1, 1, 1), new Vector3(1, -1, 1), new Vector3(-1, -1, 1) },
            new[] { new Vector3(1, 1, 1), new Vector3(1, 1, -1), new Vector3(1, -1, -1), new Vector3(1, -1, 1) },
            new[] { new Vector3(1, 1, -1), new Vector3(-1, 1, -1), new Vector3(-1, -1, -1), new Vector3(1, -1, -1) },
            new[] { new Vector3(-1, 1, -1), new Vector3(-1, 1, 1), new Vector3(-1, -1, 1), new Vector3(-1, -1, -1) },
            new[] { new Vector3(-1, 1, -1), new Vector3(1, 1, -1), new Vector3(1, 1, 1), new Vector3(-1, 1, 1) },
            new[] { new Vector3(1, -1, -1), new Vector3(-1, -1, -1), new Vector3(-1, -1, 1), new Vector3(1, -1, 1) }
        };

        internal readonly struct Box
        {
            internal readonly Vector3 NativeSize;
            internal readonly Matrix4x4 NativeTransform;

            internal Vector3 Size => NativeSize / Units;
            internal Vector3 Center => ToUnity(NativeTransform.MultiplyPoint3x4(Vector3.zero));

            internal Matrix4x4 Transform
            {
                get
                {
                    Matrix4x4 result = Mirror * NativeTransform * Mirror;
                    result.m03 /= Units;
                    result.m13 /= Units;
                    result.m23 /= Units;
                    return result;
                }
            }

            internal Box(Vector3 unitySize, Matrix4x4 unityTransform)
            {
                NativeSize = unitySize * Units;
                NativeTransform = Mirror * unityTransform * Mirror;
                NativeTransform.m03 *= Units;
                NativeTransform.m13 *= Units;
                NativeTransform.m23 *= Units;
            }

            private Box(Vector3 nativeSize, Matrix4x4 nativeTransform, bool native)
            {
                NativeSize = nativeSize;
                NativeTransform = nativeTransform;
            }

            internal static Box FromNative(Vector3 size, Matrix4x4 transform) => new(size, transform, true);
        }

        internal struct PurchasedRects
        {
            // Native SceneObj +C4 and +D4. The caller owns when Additional changes.
            internal GameBoxRect Current;
            internal GameBoxRect Additional;
        }

        internal readonly struct Wall
        {
            internal readonly int SourceObjectId;
            internal readonly Box Bounds;

            internal Wall(int sourceObjectId, Box bounds)
            {
                SourceObjectId = sourceObjectId;
                Bounds = bounds;
            }
        }

        internal static Box ReadPol(PolFile file)
        {
            NativeMinimapObjectMap.NativeObb box = NativeMinimapObjectMap.FromPol(file) ??
                throw new InvalidDataException("The ghost-hunt POL has no native model bounds.");
            return Box.FromNative(box.Size, box.Transform);
        }

        internal static Box ReadCvd(CvdFile file, byte[] bytes)
        {
            NativeMinimapObjectMap.NativeObb box = NativeMinimapObjectMap.FromCvd(file, bytes) ??
                throw new InvalidDataException("The ghost-hunt CVD has no native model bounds.");
            return Box.FromNative(box.Size, box.Transform);
        }

        internal static Box ReadActor(Mv3File file)
        {
            if (file.Meshes.Length == 0)
                throw new InvalidDataException("The ghost-hunt action has no native actor bounds.");
            Vector3 min = new(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            Vector3 max = new(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
            foreach (Mv3Mesh mesh in file.Meshes)
            {
                min = Vector3.Min(min, ToVector(mesh.GameBoxBoundsMin));
                max = Vector3.Max(max, ToVector(mesh.GameBoxBoundsMax));
            }
            return Box.FromNative(max - min, Matrix4x4.Translate((min + max) * .5f));
        }

        internal static Box ObjectBox(Box raw, Vector3 position, float xDegrees, float yDegrees) =>
            Box.FromNative(raw.NativeSize, Matrix4x4.Translate(ToNative(position)) *
                AxisRotation(yDegrees, 1) * AxisRotation(xDegrees, 0) * raw.NativeTransform);

        internal static Box ActorBox(Box action, Vector3 position)
        {
            Vector3 size = action.NativeSize;
            size.x *= .6f;
            return Box.FromNative(size, Matrix4x4.Translate(ToNative(position)) * action.NativeTransform);
        }

        internal static float StandingRadius(Box standing) =>
            .4f * MathF.Sqrt(standing.NativeSize.x * standing.NativeSize.x +
                standing.NativeSize.z * standing.NativeSize.z) / Units;

        internal static int StandingClearance(Box standing, bool isMainActor = false)
        {
            if (isMainActor)
                return 2;
            float radius = .4f * MathF.Sqrt(standing.NativeSize.x * standing.NativeSize.x +
                standing.NativeSize.z * standing.NativeSize.z);
            // Role.Create finishes by clamping the cached NAV clearance to
            // [2,6], after truncating its radius-derived candidate.
            return Math.Clamp((int)Math.Max(1f, radius / 12f - 1f), 2, 6);
        }

        // PAL3 gbOBBox::IsColOBB rejects six face axes. Its cross-axis separation
        // branch returns TRUE, so adding a standard nine-axis rejection changes
        // its result. PAL3A calls that engine API; its engine body is unavailable.
        internal static bool Intersects(Box a, Box b)
        {
            Vector3 delta = b.NativeTransform.MultiplyPoint3x4(Vector3.zero) -
                a.NativeTransform.MultiplyPoint3x4(Vector3.zero);
            for (int axis = 0; axis < 3; axis++)
            {
                if (Separated(a, b, axis, delta) || Separated(b, a, axis, delta))
                    return false;
            }
            return true;
        }

        private static bool Separated(Box a, Box b, int axis, Vector3 delta)
        {
            Vector3 normal = a.NativeTransform.GetColumn(axis);
            float radius = a.NativeSize[axis] * .5f;
            for (int i = 0; i < 3; i++)
                radius += Math.Abs(Vector3.Dot(normal, b.NativeTransform.GetColumn(i))) * b.NativeSize[i] * .5f;
            return Math.Abs(Vector3.Dot(normal, delta)) > radius;
        }

        internal sealed class OwnerGrid
        {
            private readonly Tilemap _map;
            private readonly byte[][] _owners;

            internal OwnerGrid(Tilemap map)
            {
                _map = map ?? throw new ArgumentNullException(nameof(map));
                _owners = new byte[map.GetLayerCount()][];
                for (int layer = 0; layer < _owners.Length; layer++)
                {
                    var nav = map.GetLayer(layer);
                    _owners[layer] = new byte[checked(nav.Width * nav.Height)];
                    Array.Fill(_owners[layer], EmptyOwner);
                }
            }

            internal byte GetOwner(Vector3 position, int layer = 0)
            {
                if (layer < 0 || layer >= _owners.Length)
                    return EmptyOwner;
                Vector2Int tile = _map.GetTilePosition(position, layer);
                return GetOwner(tile, layer);
            }

            internal byte GetOwner(Vector2Int tile, int layer = 0)
            {
                if (layer < 0 || layer >= _owners.Length || !_map.IsTilePositionInsideTileMap(tile, layer))
                    return EmptyOwner;
                return _owners[layer][tile.x + tile.y * _map.GetLayer(layer).Width];
            }

            internal void WriteFixed(byte allocationIndex, Box raw, Vector3 position,
                float xDegrees, float yDegrees, bool clear = false, int layer = 0)
            {
                CheckOwner(allocationIndex);
                if (layer < 0 || layer >= _owners.Length)
                    return;
                Vector3 size = raw.NativeSize;
                size.x -= 36f;
                size.z -= 36f;
                Box box = ObjectBox(Box.FromNative(size, raw.NativeTransform), position, xDegrees, yDegrees);
                var cells = new HashSet<int>();
                NativeMinimapObjectMap.AddObb(cells, new NativeMinimapObjectMap.NativeObb(
                    box.NativeSize, box.NativeTransform), _map.GetLayer(layer));
                foreach (int cell in cells)
                    _owners[layer][cell] = clear ? EmptyOwner : allocationIndex;
            }

            internal void WriteRect(byte allocationIndex, GameBoxRect rect, bool clear = false, int layer = 0)
            {
                CheckOwner(allocationIndex);
                if (layer < 0 || layer >= _owners.Length)
                    return;
                var nav = _map.GetLayer(layer);
                for (int y = Math.Max(0, rect.Top); y <= Math.Min(nav.Height - 1, rect.Bottom); y++)
                    for (int x = Math.Max(0, rect.Left); x <= Math.Min(nav.Width - 1, rect.Right); x++)
                        _owners[layer][x + y * nav.Width] = clear ? EmptyOwner : allocationIndex;
            }

            internal void UpdatePurchased(byte allocationIndex, int nativeType, Vector3 position,
                ref PurchasedRects stored, int layer = 0)
            {
                if (nativeType < 60 || nativeType > 68)
                    throw new ArgumentOutOfRangeException(nameof(nativeType));
                if (layer < 0 || layer >= _owners.Length)
                    return;
                WriteRect(allocationIndex, stored.Current, true, layer);
                WriteRect(allocationIndex, stored.Additional, true, layer);
                Vector2Int tile = _map.GetTilePosition(position, layer);
                stored.Current = new GameBoxRect(tile.x - 1, tile.y - 1, tile.x + 1, tile.y + 1);
                WriteRect(allocationIndex, stored.Current, layer: layer);
                if (nativeType == 61 || nativeType == 63)
                    WriteRect(allocationIndex, stored.Additional, layer: layer);
            }

            internal bool TouchesPurchased(GameBoxRect rect, Vector3 renderPosition, int layer = 0)
            {
                if (layer < 0 || layer >= _owners.Length)
                    return false;
                Vector2Int tile = _map.GetTilePosition(renderPosition, layer);
                return tile.x + 1 >= rect.Left && tile.x - 1 <= rect.Right &&
                    tile.y + 1 >= rect.Top && tile.y - 1 <= rect.Bottom;
            }

            private static void CheckOwner(byte allocationIndex)
            {
                if (allocationIndex == EmptyOwner)
                    throw new ArgumentOutOfRangeException(nameof(allocationIndex));
            }
        }

        internal static Wall[] ReadWalls(ScnFile scene, Tilemap map)
        {
            var walls = new List<Wall>();
            foreach (ScnObjectInfo info in scene.ObjectInfos)
            {
                if ((int)info.Type != 0 || info.GetParameterValue(0) != 10f)
                    continue;
                GameBoxRect rect = info.TileMapTriggerRect;
                Vector2Int tile = new((rect.Right - rect.Left) / 2 + rect.Left,
                    (rect.Bottom - rect.Top) / 2 + rect.Top);
                var nav = map.GetLayer(0);
                Vector3 center = new(nav.GameBoxMinWorldPosition.X + (tile.x + .5f) * 12f,
                    map.TryGetTile(tile, 0, out var floor) ? floor.GameBoxYPosition : 0f,
                    nav.GameBoxMinWorldPosition.Z + (tile.y + .5f) * 12f);
                Vector3 size = new(Math.Abs(rect.Right - rect.Left) * 12f + 12f,
                    600f, Math.Abs(rect.Bottom - rect.Top) * 12f + 12f);
                walls.Add(new Wall(info.Id, Box.FromNative(size, Matrix4x4.Translate(center))));
            }
            return walls.ToArray();
        }

        internal static bool TryHitWalls(IReadOnlyList<Wall> walls, Vector3 start, Vector3 end, out Vector3 point)
        {
            Vector3 from = ToNative(start);
            Vector3 to = ToNative(end);
            foreach (Wall wall in walls)
            {
                Box box = wall.Bounds;
                foreach (Vector3[] face in Faces)
                {
                    Vector3 a = box.NativeTransform.MultiplyPoint3x4(Vector3.Scale(face[0], box.NativeSize) * .5f);
                    Vector3 b = box.NativeTransform.MultiplyPoint3x4(Vector3.Scale(face[1], box.NativeSize) * .5f);
                    Vector3 c = box.NativeTransform.MultiplyPoint3x4(Vector3.Scale(face[2], box.NativeSize) * .5f);
                    Vector3 d = box.NativeTransform.MultiplyPoint3x4(Vector3.Scale(face[3], box.NativeSize) * .5f);
                    if (TryTriangle(from, to, a, b, c, out Vector3 hit) ||
                        TryTriangle(from, to, a, c, d, out hit))
                    {
                        point = ToUnity(hit);
                        return true;
                    }
                }
            }
            point = default;
            return false;
        }

        private static bool TryTriangle(Vector3 from, Vector3 to, Vector3 a, Vector3 b, Vector3 c,
            out Vector3 hit)
        {
            Vector3 normal = Vector3.Cross(b - a, a - c);
            float t = Vector3.Dot(from - a, normal) / Vector3.Dot(from - to, normal);
            if (!(t >= 0f && t <= 1f))
            {
                hit = default;
                return false;
            }
            hit = from * (1f - t) + to * t;
            // Original uses from-hit, not the triangle normal. Preserve t==0's
            // zero-vector acceptance instead of silently using a standard test.
            Vector3 delta = from - hit;
            Vector3 va = from - a;
            Vector3 vb = from - b;
            Vector3 vc = from - c;
            return Vector3.Dot(delta, Vector3.Cross(va, vb)) >= 0f &&
                Vector3.Dot(delta, Vector3.Cross(vb, vc)) >= 0f &&
                Vector3.Dot(delta, Vector3.Cross(vc, va)) >= 0f;
        }

        private static Matrix4x4 AxisRotation(float degrees, int axis)
        {
            float radians = degrees * (MathF.PI / 180f);
            float cosine = MathF.Cos(radians);
            float sine = MathF.Sin(radians);
            Matrix4x4 result = Matrix4x4.identity;
            int a = (axis + 1) % 3;
            int b = (axis + 2) % 3;
            result[a, a] = cosine;
            result[a, b] = -sine;
            result[b, a] = sine;
            result[b, b] = cosine;
            return result;
        }

        private static Vector3 ToVector(GameBoxVector3 value) => new(value.X, value.Y, value.Z);

        private static Vector3 ToNative(Vector3 value) => new(-value.x * Units, value.y * Units, value.z * Units);

        private static Vector3 ToUnity(Vector3 value) => new(-value.x / Units, value.y / Units, value.z / Units);
    }
}
#endif
