// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering.Renderer
{
    using System;
    using System.Collections.Generic;
    using Core.DataReader.Pol;
    using Core.Primitives;
    using Engine.Extensions;
    using UnityEngine;
    using Color32 = UnityEngine.Color32;

    /// <summary>Geometry sharing one material and one local spatial cell within a POL instance.</summary>
    internal sealed class PolMeshBatch
    {
        internal const float CellSize = 32f;
        internal const int MaximumVertices = 65535;
        internal readonly List<Vector3> Positions;
        internal readonly List<Vector3> Normals = new();
        internal readonly List<Color32> Colors = new();
        internal readonly List<Vector2> MainUvs;
        internal readonly List<Vector2> LightmapUvs;
        internal readonly List<int> Triangles;
#if UNITY_EDITOR
        internal readonly List<Dev.Presenters.PolMeshBatchInfoPresenter.SourceGroup> Sources = new();
#endif

        // The first group is often the entire batch, especially for tiles with
        // a unique lightmap. Avoid repeated growth of four parallel arrays.
        internal PolMeshBatch(int vertices = 0, int indices = 0)
        {
            Positions = new List<Vector3>(vertices);
            MainUvs = new List<Vector2>(vertices);
            LightmapUvs = new List<Vector2>(vertices);
            Triangles = new List<int>(indices);
        }

        internal void Clear()
        {
            Positions.Clear();
            Normals.Clear();
            Colors.Clear();
            MainUvs.Clear();
            LightmapUvs.Clear();
            Triangles.Clear();
#if UNITY_EDITOR
            Sources.Clear();
#endif
        }

        // Convert only the referenced vertices, directly into the batch. No temporary
        // arrays are retained by Mesh.SetVertices / SetUVs after the synchronous upload.
        internal void Add(PolMeshIndexMap map, ReadOnlySpan<GameBoxVector3> positions, ReadOnlySpan<GameBoxVector3> normals,
            ReadOnlySpan<GameBoxVector2> mainUvs, ReadOnlySpan<GameBoxVector2> lightmapUvs,
            ReadOnlySpan<Core.Primitives.Color32> colors, bool geometricNormals, bool opaqueVertexAlpha)
        {
            int offset = Positions.Count;
            int normalStart = Normals.Count;
            if (offset == 0)
            {
                int count = map.SourceIndices.Length;
                if ((geometricNormals || !normals.IsEmpty) && Normals.Capacity < count)
                    Normals.Capacity = count;
                if (!colors.IsEmpty && Colors.Capacity < count)
                    Colors.Capacity = count;
            }
            foreach (int source in map.SourceIndices)
            {
                Positions.Add(positions[source].ToUnityPosition());
                if (geometricNormals)
                    Normals.Add(Vector3.zero);
                else if (!normals.IsEmpty)
                    Normals.Add(normals[source].ToUnityNormal());
                if (!colors.IsEmpty)
                {
                    var color = colors[source].ToUnityColor32();
                    // Opaque groups must fade from full coverage, even if they share
                    // source vertices with a blended group that uses authored alpha.
                    if (opaqueVertexAlpha)
                        color.a = byte.MaxValue;
                    Colors.Add(color);
                }
                MainUvs.Add(mainUvs[source].ToUnityVector2());
                LightmapUvs.Add(lightmapUvs[source].ToUnityVector2());
            }
            if (geometricNormals)
                CaptureGroupNormals(map.Triangles, offset, normalStart);

            // GameBox and Unity have opposite winding. Preserve triangle order within each group.
            for (int i = map.Triangles.Length - 1; i >= 0; i--)
                Triangles.Add(offset + map.Triangles[i]);
        }

        // Reconstruct only within the selected material group. Original exports
        // can smooth a level floor into an adjoining painted vertical backdrop.
        private void CaptureGroupNormals(ReadOnlySpan<int> triangles, int offset, int normalStart)
        {
            for (int index = 0; index < triangles.Length; index += 3)
            {
                int a = triangles[index + 2];
                int b = triangles[index + 1];
                int c = triangles[index];
                Vector3 origin = Positions[offset + a];
                Vector3 face = Vector3.Cross(Positions[offset + b] - origin, Positions[offset + c] - origin);
                Normals[normalStart + a] += face;
                Normals[normalStart + b] += face;
                Normals[normalStart + c] += face;
            }
            for (int index = normalStart; index < Normals.Count; index++)
                Normals[index] = Normals[index].normalized;
        }

        internal static bool TryGetCell(PolMeshIndexMap map, ReadOnlySpan<GameBoxVector3> positions, out Vector3Int cell)
        {
            var bounds = new Bounds(positions[map.SourceIndices[0]].ToUnityPosition(), Vector3.zero);
            foreach (int source in map.SourceIndices)
                bounds.Encapsulate(positions[source].ToUnityPosition());
            cell = Vector3Int.FloorToInt(bounds.center / CellSize);
            // Large sections stay separate so batching cannot turn a whole scene into one bound.
            return bounds.size.x <= CellSize && bounds.size.y <= CellSize && bounds.size.z <= CellSize;
        }
    }
}
