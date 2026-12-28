// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if UNITY_EDITOR
namespace Pal3.Game.Scene
{
    using System.IO;
    using Engine.Extensions;
    using UnityEngine;

    public sealed partial class GameScene
    {
        // Query original triangles directly. Previewing never creates a physics collider.
        public bool PickDetailSurface(Ray ray, out Vector3 point, out string surface)
        {
            point = default;
            surface = null;
            float distance = float.PositiveInfinity;
            var file = ScenePolyMesh.PolFile;
            for (int node = 0; node < file.Meshes.Length; node++)
            {
                var mesh = file.Meshes[node];
                var positions = mesh.VertexInfo.GameBoxPositions;
                foreach (var part in mesh.Textures)
                {
                    var indices = part.GameBoxTriangles;
                    for (int i = 0; i < indices.Length; i += 3)
                    {
                        Vector3 a = positions[indices[i]].ToUnityPosition();
                        Vector3 u = positions[indices[i + 1]].ToUnityPosition() - a;
                        Vector3 v = positions[indices[i + 2]].ToUnityPosition() - a;
                        Vector3 h = Vector3.Cross(ray.direction, v);
                        float det = Vector3.Dot(u, h);
                        if (Mathf.Abs(det) < .000001f)
                        {
                            continue;
                        }
                        Vector3 s = ray.origin - a;
                        float x = Vector3.Dot(s, h) / det;
                        Vector3 q = Vector3.Cross(s, u);
                        float y = Vector3.Dot(ray.direction, q) / det;
                        float t = Vector3.Dot(v, q) / det;
                        if (x < 0 || y < 0 || x + y > 1 || t <= 0 || t >= distance)
                        {
                            continue;
                        }
                        distance = t;
                        point = ray.GetPoint(t);
                        surface = $"{file.NodeDescriptions[node].Name}  {string.Join(" / ", part.Material.TextureFileNames)}  {point:F2}";
                    }
                }
            }
            return surface != null;
        }

        // Local modelling reference only. OBJ axes are Unity world axes, in Unity units.
        public void ExportSceneReference(string path)
        {
            var file = ScenePolyMesh.PolFile;
            using var writer = new StreamWriter(path);
            int first = 1;
            for (int node = 0; node < file.Meshes.Length; node++)
            {
                var mesh = file.Meshes[node];
                var info = mesh.VertexInfo;
                writer.WriteLine($"o {node}_{file.NodeDescriptions[node].Name}");
                foreach (var vertex in info.GameBoxPositions)
                {
                    var p = vertex.ToUnityPosition();
                    writer.WriteLine(System.FormattableString.Invariant($"v {p.x:R} {p.y:R} {p.z:R}"));
                }
                foreach (var part in mesh.Textures)
                {
                    var names = part.Material.TextureFileNames;
                    writer.WriteLine($"g {string.Join("|", names)}");
                    var indices = part.GameBoxTriangles;
                    for (int i = 0; i < indices.Length; i += 3)
                    {
                        writer.WriteLine($"f {first + indices[i + 2]} {first + indices[i + 1]} {first + indices[i]}");
                    }
                }
                first += info.GameBoxPositions.Length;
            }
        }
    }
}
#endif
