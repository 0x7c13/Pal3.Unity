// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System;
    using System.Collections.Generic;
    using UnityEngine;

    internal sealed partial class SceneDetailForest
    {
        private const int TrunkSides = 18;
        private const int TrunkRows = 6;
        private const int TrunkFaces = 12;
        private const int RebuiltTrunk = -2;
        private const int WoodBranch = -3;

        // The neutral atlas tint is 197 on each channel. Apply the same relative
        // shift to the fork and to the small supports between trunk and canopy.
        private static Color32 WoodTint(Color32 tint, byte red, byte green, byte blue) => new(
            (byte)(tint.r * red / 197), (byte)(tint.g * green / 197), (byte)(tint.b * blue / 197), 0);

        private static Color32 ForkTint(Color32 tint) => WoodTint(tint, 141, 121, 103);

        private static Vector3 BarkMidpoint(Vector3 a, Vector3 b, Dictionary<Vector3, Vector3> normals)
        {
            var d = b - a;
            var na = normals[a].normalized;
            var nb = normals[b].normalized;
            var offset = (nb * Vector3.Dot(d, nb) - na * Vector3.Dot(d, na)) * .135f;
            return (a + b) * .5f + Vector3.ClampMagnitude(offset, d.magnitude * .095f);
        }

        // S1 and S2 have a triangular foot, waist and fork. UV seams split the
        // vertices, so identify each ring by position before replacing any faces.
        private static void RoundTrunk(Geometry mesh, Vector3[] p, Vector2[] uv, int start, int count,
            int[] parts, Dictionary<Vector3, Vector3> normals, Color32 tint)
        {
            Span<Vector3> rings = stackalloc Vector3[9];
            Span<int> sizes = stackalloc int[3];
            sizes.Clear();
            Span<int> lower = stackalloc int[TrunkFaces];
            int faces = 0;
            for (int i = start; i < start + count; i += 3)
            {
                if (parts[i / 3] >= 0 || (uv[i].y >= .17f && uv[i + 1].y >= .17f && uv[i + 2].y >= .17f))
                {
                    continue;
                }
                if (faces == lower.Length)
                {
                    return;
                }
                lower[faces++] = i / 3;
                for (int j = i; j < i + 3; j++)
                {
                    int ring = uv[j].y < .05f ? 0 : uv[j].y < .17f ? 1 : 2;
                    var points = rings.Slice(3 * ring, sizes[ring]);
                    if (points.IndexOf(p[j]) >= 0)
                    {
                        continue;
                    }
                    if (points.Length == 3)
                    {
                        return;
                    }
                    rings[3 * ring + sizes[ring]++] = p[j];
                }
            }
            if (faces != lower.Length || sizes[0] != 3 || sizes[1] != 3 || sizes[2] != 3)
            {
                return;
            }

            var foot = (rings[0] + rings[1] + rings[2]) / 3;
            var waist = (rings[3] + rings[4] + rings[5]) / 3;
            var fork = (rings[6] + rings[7] + rings[8]) / 3;
            float height = fork.y - foot.y;
            float radius = (Vector3.Distance(waist, rings[3]) + Vector3.Distance(waist, rings[4]) + Vector3.Distance(waist, rings[5])) / 3;
            if (radius < .1f || height < radius || waist.y <= foot.y || waist.y >= fork.y)
            {
                return;
            }
            // Source triangles can visit the three corners in either order.
            // Reverse only the indices so the bark coordinates and root ridges stay fixed.
            float winding = Vector3.Cross(rings[7] - rings[6], rings[8] - rings[6]).y;
            if (Mathf.Abs(winding) < .00001f)
            {
                return;
            }
            var forkColor = ForkTint(tint);
            foreach (int face in lower)
            {
                parts[face] = RebuiltTrunk;
            }
            for (int i = start; i < start + count; i += 3)
            {
                if (parts[i / 3] == -1)
                {
                    parts[i / 3] = WoodBranch;
                }
            }

            // Stitch the top to the exact curved midpoints of the original fork.
            // A shared strip below it rounds the shaft, then flares into uneven roots.
            const int sides = TrunkSides;
            const int rows = TrunkRows;
            int first = mesh.Points.Count;
            float phase = Mathf.Repeat(foot.x * .37f + foot.z * .53f, 6.28f);
            for (int i = 0; i <= sides; i++)
            {
                int side = i % sides;
                int edge = side / 6;
                var a = rings[6 + edge];
                var b = rings[6 + (edge + 1) % 3];
                var mid = BarkMidpoint(a, b, normals);
                float step = side % 6 / 3f;
                var top = step < 1 ? Vector3.Lerp(a, mid, step) : Vector3.Lerp(mid, b, step - 1);
                var ray = top - fork;
                ray.y = 0;
                ray.Normalize();
                float angle = side * (2 * Mathf.PI / sides);
                float ridge = Mathf.Max(0, Mathf.Cos(angle * 6 + .48f * Mathf.Sin(angle * 2 + phase)));
                float root = ridge * (.49f + .19f * Mathf.Sin(phase + angle * 2));
                float width = .86f + .047f * Mathf.Sin(angle * 3 + phase);
                var collar = Vector3.Lerp(waist, fork, .76f) + ray * (radius * width * .87f);
                float u = (float)i / sides;
                int column = mesh.Points.Count;
                Add(foot + ray * (radius * (1.04f + root)) - Vector3.up * (.045f * height), 0, .56f);
                Add(Vector3.Lerp(foot, waist, .26f) + ray * (radius * (.96f + root * .69f)), .08f, .68f);
                Add(waist + ray * (radius * (width + root * .25f)), .27f, .82f);
                Add(Vector3.Lerp(waist, fork, .39f) + ray * (radius * (width * .93f + root * .07f)), .54f, .9f);
                Add(collar, .82f, .83f);
                mesh.Points.Add(top);
                mesh.UV.Add(new Vector3(u, .479f, 3));
                mesh.Colors.Add(forkColor);

                void Add(Vector3 point, float v, float light)
                {
                    float shade = light * (.91f + .15f * ridge);
                    mesh.Points.Add(point);
                    mesh.UV.Add(new Vector3(u, .019f + v * .46f, 3));
                    mesh.Colors.Add(new Color32((byte)(tint.r * shade), (byte)(tint.g * shade * .85f), (byte)(tint.b * shade * .73f), 0));
                }

                if (column == first)
                {
                    continue;
                }
                for (int j = column; j < column + rows - 1; j++)
                {
                    if (winding > 0)
                    {
                        mesh.Triangle(j - rows, j, j + 1);
                        mesh.Triangle(j - rows, j + 1, j - rows + 1);
                    }
                    else
                    {
                        mesh.Triangle(j - rows, j + 1, j);
                        mesh.Triangle(j - rows, j - rows + 1, j + 1);
                    }
                }
            }
        }
    }
}
