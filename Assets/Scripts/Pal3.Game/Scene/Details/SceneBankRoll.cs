// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System.Collections.Generic;
    using UnityEngine;

    internal sealed partial class SceneDetailGeometry
    {
        private sealed class BankPoint
        {
            public int Ends;
            public Vector3 Inland;
            public float Limit = .82f;
            public Vector3 Across;
            public Vector3 Drop;
            public bool Open;

            public void Fit(Vector3 p, float amount)
            {
                if (Open || Ends != 2 || Inland.sqrMagnitude < .9f || Limit < .06f)
                    return;
                float radius = amount * Mathf.Min(Limit, .45f + .38f * Mathf.PerlinNoise(p.x * .32f + 42, p.z * .32f + 71));
                Across = Inland.normalized * radius;
                Drop = Vector3.down * radius * .91f;
            }

            public Vector3 Arc(float angle) => Across * (1 - Mathf.Cos(angle)) + Drop * (1 - Mathf.Sin(angle));
        }

        private sealed class BankSide
        {
            public Patch Wall;
            public int A, B, C;
            public int Floors, Walls;
            public Vector3 Inland;
            public bool Lip;
        }

        // Only bridge a manifold grass/rock pair. Keep all UV and lightmap islands
        // separate and pin every endpoint touching a third exposed boundary.
        private static void RoundBanks(List<Patch> tops, List<Patch> walls, float amount)
        {
            var sides = new Dictionary<(Vector3, Vector3), BankSide>();
            var points = new Dictionary<Vector3, BankPoint>();
            BankPoint Point(Vector3 p)
            {
                if (!points.TryGetValue(p, out var pt))
                    points.Add(p, pt = new BankPoint());
                return pt;
            }

            void Inspect(Patch patch, int i, int j, int k, bool top)
            {
                var a = patch.Vertices[i].Position;
                var b = patch.Vertices[j].Position;
                var c = patch.Vertices[k].Position;
                if (!sides.TryGetValue((a, b), out var s) && !sides.TryGetValue((b, a), out s))
                    sides.Add((a, b), s = new BankSide());
                var axis = b - a;
                var depth = Vector3.ProjectOnPlane(c - a, axis);
                float limit = .32f * Mathf.Min(axis.magnitude, depth.magnitude);
                var u = Point(a);
                var v = Point(b);
                u.Limit = Mathf.Min(u.Limit, limit);
                v.Limit = Mathf.Min(v.Limit, limit);
                if (top)
                {
                    s.Floors++;
                    if (Mathf.Abs(depth.y) < depth.magnitude * .34f)
                        s.Inland = depth.normalized;
                }
                else
                {
                    s.Walls++;
                    s.Wall = patch;
                    s.A = i;
                    s.B = j;
                    s.C = k;
                    s.Lip = Mathf.Min(a.y, b.y) - c.y > 1.05f && -depth.y > depth.magnitude * .6f && Mathf.Abs(axis.y) < axis.magnitude * .28f;
                }
            }
            void Visit(List<Patch> patches, bool top)
            {
                foreach (var patch in patches)
                {
                    var f = patch.Faces;
                    for (int i = 0; i < f.Count; i += 3)
                    {
                        Inspect(patch, f[i], f[i + 1], f[i + 2], top);
                        Inspect(patch, f[i + 1], f[i + 2], f[i], top);
                        Inspect(patch, f[i + 2], f[i], f[i + 1], top);
                    }
                }
            }
            Visit(tops, true);
            Visit(walls, false);
            var rolls = new List<BankSide>();
            foreach (var (key, s) in sides)
            {
                var a = points[key.Item1];
                var b = points[key.Item2];
                if (s.Floors == 1 && s.Walls == 1 && s.Lip && s.Inland.sqrMagnitude > .9f)
                {
                    rolls.Add(s);
                    a.Ends++;
                    b.Ends++;
                    a.Inland += s.Inland;
                    b.Inland += s.Inland;
                }
                else if (s.Floors + s.Walls != 2 || s.Floors == 1)
                {
                    a.Open = b.Open = true;
                }
            }
            if (rolls.Count == 0 || rolls.Count > 1600)
                return;
            foreach (var (position, pt) in points)
                pt.Fit(position, amount);
            void Move(List<Patch> patches, bool top)
            {
                foreach (var patch in patches)
                {
                    for (int i = 0; i < patch.Vertices.Count; i++)
                    {
                        var pos = patch.Vertices[i].Position;
                        if (points.TryGetValue(pos, out var pt) && pt.Drop.sqrMagnitude > 0)
                            patch.Move(i, pos + (top ? pt.Across : pt.Drop));
                    }
                }
            }
            // Build the strips separately before moving any of the source vertices.
            var strips = new List<(BankSide, Vertex[], Vertex[])>();
            foreach (var s in rolls)
            {
                var va = s.Wall.Vertices[s.A];
                var vb = s.Wall.Vertices[s.B];
                var vc = s.Wall.Vertices[s.C];
                var a = points[va.Position];
                var b = points[vb.Position];
                if (a.Drop.sqrMagnitude + b.Drop.sqrMagnitude == 0)
                    continue;
                Vertex[] Row(Vertex v, BankPoint pt)
                {
                    var result = new Vertex[4];
                    for (int j = 0; j <= 3; j++)
                    {
                        var d = j == 3 ? pt.Across : j == 0 ? pt.Drop : pt.Arc(j * Mathf.PI / 6);
                        var sample = v.Towards(vc, Mathf.Clamp01(-d.y / (v.Position.y - vc.Position.y)));
                        result[j] = new Vertex(v.Position + d, sample.Uv, sample.Light, v.Color);
                    }
                    return result;
                }
                strips.Add((s, Row(va, a), Row(vb, b)));
            }
            Move(tops, true);
            Move(walls, false);
            foreach (var (s, a, b) in strips)
            {
                var p = s.Wall;
                int start = p.Vertices.Count;
                p.Vertices.AddRange(a);
                p.Vertices.AddRange(b);
                for (int i = 0; i < 3; i++)
                {
                    int u = start + i, v = u + 4;
                    if (a[i].Position != a[i + 1].Position)
                        p.Faces.AddRange(new[] { v, u, u + 1 });
                    if (b[i].Position != b[i + 1].Position)
                        p.Faces.AddRange(new[] { u + 1, v + 1, v });
                }
            }
        }

        private static void WeatherRock(Patch patch)
        {
            var bounds = patch.Filter.sharedMesh.bounds;
            for (int i = 0; i < patch.Vertices.Count; i++)
            {
                var p = patch.Vertices[i].Position;
                var q = p - bounds.center;
                float exposure = Mathf.InverseLerp(bounds.min.y, bounds.center.y, p.y);
                float grain = Mathf.PerlinNoise(p.x * 1.41f + p.y * .8f, p.z * 1.36f);
                patch.Move(i, p + q.normalized * ((grain - .5f) * exposure * Mathf.Min(.19f, bounds.size.y * .16f)));
            }
        }
    }
}
