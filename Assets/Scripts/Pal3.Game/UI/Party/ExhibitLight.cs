// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using UnityEngine;
    using UnityEngine.UIElements;

    internal static class ExhibitLight
    {
        internal static float Ease(float t) => 1 - Mathf.Pow(1 - Mathf.Clamp01(t), 3);

        private const float Turn = 2 * Mathf.PI;
        internal static readonly Color Amber = new(1, .73f, .32f);
        internal static readonly Color Silk = new(1, .96f, .77f);

        // The two halves use the model's own coordinate system. Crossfade at the
        // sides of the orbit, so the rear arc actually passes behind the mesh.
        internal static void Orbit(MeshGenerationContext context, float d, float t, bool front, Texture glow, Color tint)
        {
            float u = Mathf.Clamp01(t / 1.32f);
            Vector2 center = Vector2.one * (d * .5f);
            if (u < 1)
            {
                float fade = Mathf.Sin(Mathf.PI * u);
                float angle = Turn * (.35f + 1.85f * u);
                Vector2 head = default;
                float brightness = 0;
                for (int strand = -1; strand < 5; strand++)
                {
                    // Soft outer light, ivory core, then four fine, undulating threads.
                    const int steps = 96;
                    var line = new LightStrip(context, steps);
                    float phase = Mathf.Max(0, strand) * .024f;
                    float width = strand < 0 ? 10 : strand == 0 ? 2.3f : 1.15f;
                    float intensity = strand < 0 ? .24f : strand == 0 ? 1 : .48f;
                    for (int i = 0; i <= steps; i++)
                    {
                        float a = i / (float)steps;
                        float theta = angle - 2.38f * (1 - a) + phase;
                        float depth = Mathf.Sin(theta);
                        float x = .302f * Mathf.Cos(theta) * (.85f + .24f * a);
                        float y = .334f - .694f * u + .068f * depth + .18f * (1 - a)
                            + .009f * Mathf.Sin(theta * 8 + phase * 12);
                        head = center + new Vector2(x, y) * d;
                        float side = Mathf.Clamp01(.5f + depth * (front ? 6 : -6));
                        brightness = fade * side * (.55f + .45f * Mathf.Max(0, depth));
                        Color color = strand == 0 ? Silk : tint;
                        color.a = brightness * intensity * Mathf.SmoothStep(0, 1, a * 2);
                        line.Add(head, Mathf.Max(.8f, width * d * .0011f * (.25f + .75f * a)), color);
                    }
                    if (strand == 0)
                    {
                        var tip = new Lights(context, glow, 1);
                        tip.Spark(head, d * .0055f, brightness);
                    }
                }
            }
            if (!front)
                return;
            if (t < 1.8f)
            {
                const int count = 168;
                var motes = new Lights(context, glow, count);
                for (int i = 0; i < count; i++)
                {
                    float p = Mathf.Clamp01((t - .46f * Seed(i, 37)) / 1.22f);
                    float radius = (.04f + .44f * Seed(i, 71)) * Ease(p);
                    float angle = i * 2.4f + p * (1.8f + Seed(i, 53));
                    Vector2 at = center + new Vector2(Mathf.Sin(angle), Mathf.Cos(angle)) * (radius * d);
                    at.y += d * (.22f * (1 - Ease(p)) - .09f * p);
                    float size = (.0015f + Seed(i, 89) * .003f) * d * (1 - p);
                    motes.Spark(at, size, Mathf.Sin(Mathf.PI * p));
                }
            }
            if (t > .88f && t < 2.13f)
                DrawPulse(context, center, t, d, glow);
        }

        internal static float Seed(int i, int stride) => (i * stride % 173) / 173f;

        private static void DrawPulse(MeshGenerationContext context, Vector2 center, float t, float d, Texture glow)
        {
            for (int n = 0; n < 2; n++)
            {
                float k = Mathf.Clamp01((t - .88f - .085f * n) / .88f);
                if (k <= 0 || k >= 1)
                    continue;
                var pen = context.painter2D;
                pen.lineWidth = Mathf.Max(1, d * .00135f);
                pen.strokeColor = new Color(1, .89f, .63f, .68f * (1 - k));
                pen.BeginPath();
                pen.Arc(center, d * (.21f + .34f * Ease(k)), Angle.Degrees(0), Angle.Degrees(360));
                pen.Stroke();
            }

            float p = Mathf.Clamp01((t - .95f) / 1.18f);
            float fade = Mathf.Sin(Mathf.PI * p) * (1 - p);
            const int count = 66;
            var motes = new Lights(context, glow, count);
            for (int i = 0; i < count; i++)
            {
                float angle = i * 2.4f + p * .07f;
                Vector2 ray = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * (d * (.21f + .29f * Ease(p) * Seed(i, 41)));
                float strength = Seed(i, 71);
                var pen = context.painter2D;
                pen.strokeColor = new Color(1, .89f, .65f, fade * strength);
                pen.lineWidth = Mathf.Max(1, d * .0016f * strength);
                pen.BeginPath();
                pen.MoveTo(center + ray);
                pen.LineTo(center + ray * (1 + .11f * Seed(i, 53) * (1 - p)));
                pen.Stroke();
                motes.Spark(center + ray, d * .0028f * strength, fade);
            }
        }

        internal struct LightStrip
        {
            private readonly MeshWriteData _mesh;
            private Vector2 _last;
            private ushort _index;

            internal LightStrip(MeshGenerationContext context, int steps)
            {
                _mesh = context.Allocate((steps + 1) * 3, steps * 12);
                _last = default;
                _index = 0;
            }

            internal void Add(Vector2 point, float width, Color color)
            {
                Vector2 normal = _index == 0 ? Vector2.zero : Vector2.Perpendicular(point - _last).normalized * width;
                _last = point;
                Color transparent = new Color(color.r, color.g, color.b, 0);
                _mesh.SetNextVertex(LightVertex(point - normal, transparent));
                _mesh.SetNextVertex(LightVertex(point, color));
                _mesh.SetNextVertex(LightVertex(point + normal, transparent));
                if (_index > 0)
                {
                    Quad(_mesh, _index - 3, 3);
                    Quad(_mesh, _index - 2, 3);
                }
                _index += 3;
            }
        }

        // One textured mesh per burst. Reuse the stage's radial falloff for both core and halo.
        internal struct Lights
        {
            private readonly MeshWriteData _mesh;
            private ushort _index;

            internal Lights(MeshGenerationContext context, Texture glow, int count)
            {
                _mesh = context.Allocate(8 * count, 12 * count, glow);
                _index = 0;
            }

            internal void Spark(Vector2 at, float size, float opacity)
            {
                Glow(at, size * 4, new Color(1, .73f, .32f, .32f * opacity));
                Glow(at, size * 1.24f, new Color(1, .98f, .84f, opacity));
            }

            private void Glow(Vector2 at, float r, Color color)
            {
                _mesh.SetNextVertex(LightVertex(at + new Vector2(-r, -r), color, Vector2.zero));
                _mesh.SetNextVertex(LightVertex(at + new Vector2(-r, r), color, Vector2.up));
                _mesh.SetNextVertex(LightVertex(at + new Vector2(r, -r), color, Vector2.right));
                _mesh.SetNextVertex(LightVertex(at + new Vector2(r, r), color, Vector2.one));
                Quad(_mesh, _index, 2);
                _index += 4;
            }
        }

        private static Vertex LightVertex(Vector2 point, Color color, Vector2 uv = default) =>
            new()
            {
                position = new Vector3(point.x, point.y, Vertex.nearZ),
                tint = color,
                uv = uv
            };

        private static void Quad(MeshWriteData mesh, int i, int stride)
        {
            mesh.SetNextIndex((ushort)i);
            mesh.SetNextIndex((ushort)(i + stride));
            mesh.SetNextIndex((ushort)(i + 1));
            mesh.SetNextIndex((ushort)(i + 1));
            mesh.SetNextIndex((ushort)(i + stride));
            mesh.SetNextIndex((ushort)(i + stride + 1));
        }
    }
}
