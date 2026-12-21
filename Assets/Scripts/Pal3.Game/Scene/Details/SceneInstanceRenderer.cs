// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System.Collections.Generic;
    using Unity.Collections;
    using UnityEngine;
    using UnityEngine.Rendering;
    using Model = ScenePackModels.Model;

    public sealed partial class SceneDetailLayer
    {
        // Four aligned float4s, shared with Foliage.shader. All placements have uniform scale.
        private readonly struct InstanceData
        {
            private readonly Vector4 _x;
            private readonly Vector4 _y;
            private readonly Vector4 _z;
            private readonly Vector4 _style;

            internal InstanceData(in Instance item, Matrix4x4 pose, float contactDepth, float fadeEnd)
            {
                _x = pose.GetRow(0);
                _y = pose.GetRow(1);
                _z = pose.GetRow(2);
                _style = new Vector4(item.Tone, item.Wind, item.Model.IsBladePatch ? 1 : 0, fadeEnd > 0 ? -fadeEnd : contactDepth);
            }
        }

        private Material _plants;

        private Material InstancedMaterial(Model model)
        {
            // Alpha also encodes the timber, mineral and rock shading modes.
            // Only specialize meshes whose entire interpolated range is plant pigment.
            if (model.Mineral != null || System.Array.Exists(model.Colors, color => color.a >= 204))
            {
                return MaterialFor(model);
            }
            if (_plants == null)
            {
                _plants = Own(new Material(_material));
                _plants.EnableKeyword("PAL3_PLANT_ONLY");
            }
            return _plants;
        }

        private void PrepareContact()
        {
            _contactMaterial = CreateMaterial("StoneContact");
            _contactMaterial.enableInstancing = true;
            _contactQuad = Own(new Mesh { name = "Stone contact" });
            _contactQuad.vertices = new[]
            {
                new Vector3(-1, 0, -1), new Vector3(-1, 0, 1),
                new Vector3(1, 0, 1), new Vector3(1, 0, -1)
            };
            _contactQuad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            _contactQuad.UploadMeshData(true);
        }

        private void UploadInstances(InstancePages instances, Dictionary<Vector2Int, List<int>> chunks)
        {
            _material.enableInstancing = true;
            _material.EnableKeyword("PAL3_DETAIL_INSTANCED");
            // Large scenes exceed the frame allocator's budget. Release this staging
            // buffer immediately after SetData, including on failed scene builds.
            using var data = new NativeArray<InstanceData>(Instances, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            FillInstances(instances, chunks, data);
            UploadStream(data);
        }

        private void FillInstances(InstancePages instances, Dictionary<Vector2Int, List<int>> chunks, NativeArray<InstanceData> data)
        {
            int index = 0;
            // Adjacent cells of the same prototype occupy consecutive ranges in the buffer.
            // Visible neighbours then need just one draw, without moving any instance data.
            var groups = new Dictionary<Model, List<(List<int> Indices, int Band)>>();
            var cells = new List<Vector2Int>(chunks.Keys);
            cells.Sort((a, b) => a.y == b.y ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
            var byModel = new Dictionary<(Model, int), List<int>>();
            foreach (var cell in cells)
            {
                byModel.Clear();
                foreach (int offset in chunks[cell])
                {
                    ref readonly var item = ref instances[offset];
                    int band = item.Lod?.EndAt(item.Position) ?? 0;
                    if (!byModel.TryGetValue((item.Model, band), out var group))
                    {
                        byModel.Add((item.Model, band), group = new List<int>());
                        if (!groups.TryGetValue(item.Model, out var ranges))
                        {
                            groups.Add(item.Model, ranges = new());
                        }
                        ranges.Add((group, band));
                    }
                    group.Add(offset);
                }
            }
            foreach (var (model, ranges) in groups)
            {
                var mesh = Own(new Mesh { name = "Scene detail prototype" });
                mesh.vertices = model.Positions;
                mesh.colors32 = model.Colors;
                mesh.triangles = model.Indices;
                mesh.RecalculateNormals();
                // Keep the full mesh normals. Recalculating after adding the other
                // index sets would change even the close-up lighting.
                if (model.Medium != null)
                {
                    mesh.subMeshCount = 3;
                    mesh.SetTriangles(model.Medium, 1, false);
                    mesh.SetTriangles(model.Distant, 2, false);
                }
                mesh.UploadMeshData(true);
                var local = mesh.bounds;
                var material = InstancedMaterial(model);
                float diameter = 2 * local.extents.magnitude;
                // Vertex alpha 244 marks the stone kit, shared with the mineral shader.
                bool contact = model.Colors[0].a == 244;
                if (contact && _contactQuad == null)
                {
                    PrepareContact();
                }
                int first = index;
                int firstSlice = _slices.Count;
                List<DetailRoot> roots = model.Medium == null ? null : new();
                foreach (var (group, end) in ranges)
                {
                    int start = index;
                    Bounds combined = default;
                    foreach (int offset in group)
                    {
                        ref readonly var item = ref instances[offset];
                        var pose = item.CreatePose();
                        var center = pose.MultiplyPoint3x4(local.center);
                        var size = diameter * ((Vector3)pose.GetColumn(0)).magnitude;
                        var bounds = new Bounds(center, Vector3.one * size);
                        if (index == start)
                        {
                            combined = bounds;
                        }
                        else
                        {
                            combined.Encapsulate(bounds);
                        }
                        roots?.Add(new DetailRoot(pose, local.size.y));
                        data[index++] = new InstanceData(item, pose, local.extents.z, end);
                    }
                    combined.Expand(.8f);
                    _slices.Add(new Slice(start, group.Count, combined, end));
                    Triangles += group.Count * (model.Indices.Length / 3);
                }
                _batches.Add(new Batch(mesh, material, contact, first, firstSlice, _slices.Count, roots));
            }
            if (index != data.Length)
            {
                throw new System.InvalidOperationException("Incomplete scene detail instance stream.");
            }
            Chunks = chunks.Count;
        }
    }
}
