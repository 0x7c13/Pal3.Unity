// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Effect
{
    using Engine.Extensions;
    using Runtime;
    using UnityEngine;
    using static UnityEngine.Mathf;

    // Draw in the owner's local space. A sloping save platform carries its
    // orbit with it, and the upright flame still follows its own local anchor.
    internal static class WorldEffectStrokes
    {
        // Pal3 updates the gameplay camera in LateUpdate at the default order.
        internal const int AfterCamera = 100;

        private const float GoldenAngle = 2.39996323f;

        internal static ModernCanvas Create(GameObject owner, EffectResources resources) =>
            ModernEffects.Enabled && resources.GetModernMaterial() is { } material
                ? new ModernCanvas(owner, material, 1f, false)
                : null;

        private static void Card(ModernCanvas canvas, Vector3 position, Vector3 x, Vector3 y,
            Color color, ModernBrush brush, float phase = 0)
        {
            canvas.Quad(position - x - y, position + x - y, position + x + y, position - x + y,
                color, color, color, color, brush, phase);
        }

        internal static void Flame(ModernCanvas canvas, Camera camera, NativeWorldFireProfile profile, float time, float visibility)
        {
            canvas.Begin(camera);
            if (visibility > 0)
            {
                float height = profile.FlameHeightGB.ToUnityDistance();
                float width = profile.FlameWidthGB.ToUnityDistance();
                Vector3 origin = profile.Anchor.ToUnityPosition();
                Vector3 across = canvas.Right * width;
                Vector3 rise = canvas.Up * height;
                float flicker = .06f * Sin(8.4f * time) + .03f * Sin(13f * time);
                Vector3 bend = flicker * across;
                if (profile.IsLampOrCandle)
                {
                    Card(canvas, origin + rise * .48f + bend, across * .48f, rise * (.51f + flicker) + bend,
                        new Color(1.45f, .31f, .05f, visibility * .3f), ModernBrush.Flame, time * 1.6f);
                    Card(canvas, origin + rise * .29f, across * .13f, rise * .26f + bend,
                        new Color(1.93f, 1.23f, .39f, visibility * (.64f + flicker)), ModernBrush.Spark);
                }
                else
                {
                    // NativeWorldFireRenderer owns the animated flame and its
                    // silhouette. Let small warm embers peel off its shoulders.
                    Card(canvas, origin + rise * .21f + bend * .5f, across * .42f, rise * .28f,
                        new Color(1.57f, .66f, .13f, visibility * (.43f + flicker)), ModernBrush.Spark);
                    int count = canvas.DetailCount(6);
                    for (int i = 0; i < count; i++)
                    {
                        float phase = i * GoldenAngle;
                        float clock = time * (.71f + .18f * Sin(phase)) + i * .618f;
                        float age = Repeat(clock, 1);
                        float drift = Sin(phase + Floor(clock) * 1.87f);
                        float x = drift * (.074f + age * .16f) + .034f * Sin(phase + 6f * age);
                        float y = .24f + age * (.58f + .16f * drift);
                        Vector3 p = origin + rise * y + across * x;
                        Color spark = new(1.83f, 1.19f - age * .73f, .18f, visibility * .79f * Sin(age * PI));
                        Card(canvas, p, across * .019f, rise * .026f + across * (.009f * drift), spark, ModernBrush.Spark);
                    }
                }
            }
            canvas.End();
        }

        internal static void Fog(ModernCanvas canvas, Camera camera, float time, float density)
        {
            canvas.Begin(camera);
            if (density <= 0)
            {
                canvas.End();
                return;
            }

            // The existing emitter is a broad, rose-coloured bank. The darker
            // underside curls back into its edge rather than filling the floor.
            Vector3 center = PoisonFogEffect.CollisionBounds.center;
            for (int i = 0; i < 9; i++)
            {
                float angle = i * GoldenAngle + .49f * time;
                float lift = .5f + .5f * Sin(angle);
                Vector3 p = center + new Vector3(2.05f * Cos(angle), -.36f + lift * 1.37f, .62f * Sin(2 * angle));
                float radius = 1.19f + .21f * Sin(time * .76f + 2 * i);
                Color tint = Color.Lerp(new Color(.085f, .019f, .16f), new Color(.81f, .115f, .39f), lift);
                tint.a = .56f * density;
                Card(canvas, p, canvas.Right * radius, canvas.Up * .96f, tint, ModernBrush.Smoke, time * .48f + 4 * i);
            }

            for (int i = 0; i < 6; i++)
            {
                float age = Repeat(.23f * time + i * .618f, 1);
                float x = (.5f - age) * 4.2f;
                Vector3 lower = center + new Vector3(x, -.51f + .26f * Sin(4 * age), .71f * Cos(i));
                Card(canvas, lower, canvas.Right * 1.23f, canvas.Up * .51f,
                    new Color(.17f, .035f, .23f, density * Sin(PI * age) * .71f), ModernBrush.Smoke, 2 * i - time * .67f);
            }

            for (int i = 0; i < 24; i++)
            {
                float age = Repeat(time * (.23f + i % 3 * .06f) + .618f * i, 1);
                float angle = i * GoldenAngle + 1.4f * age + .26f * time;
                Vector3 p = center + new Vector3(2.14f * Cos(angle), 2.87f * age - .99f, Sin(angle));
                float size = .034f + .034f * Sin(age * PI);
                if (i % 4 == 0)
                {
                    Vector3 bud = p + canvas.Right * (.095f * Cos(angle * 3)) - Vector3.up * .12f;
                    Card(canvas, bud, canvas.Right * size * .56f, canvas.Up * size * .56f,
                        new Color(1.23f, .52f, .84f, density * Sin(age * PI)), ModernBrush.Spark);
                }

                Card(canvas, p, canvas.Right * size, canvas.Up * size,
                    new Color(1.54f, .48f, 1.16f, density * Sin(age * PI)), ModernBrush.Spark);
            }
            canvas.End();
        }

        internal static void SavePoint(ModernCanvas canvas, Camera camera, float time, Vector3 stone)
        {
            canvas.Begin(camera);
            float alignment = Pow(Abs(Cos(2.92f * time)), 8f);
            Card(canvas, stone, canvas.Right * (.82f + alignment * .57f), canvas.Up * .09f,
                new Color(1.95f, 1.48f, .69f, .19f + .59f * alignment), ModernBrush.Spark);
            Card(canvas, stone, canvas.Right * .51f, canvas.Up * .51f,
                new Color(1.64f, .76f, .19f, .35f + .32f * alignment), ModernBrush.Spark);
            for (int orbit = 0; orbit < 2; orbit++)
            {
                float direction = orbit == 0 ? 1f : -1f;
                float angle = direction * time * 1.46f + orbit * PI;
                Vector3 last = default;
                Vector3 lastEdge = default;
                Color lastTint = default;
                const int segments = 26;
                for (int i = 0; i <= segments; i++)
                {
                    float u = (float)i / segments;
                    float a = angle + u * 3.71f;
                    float radius = .93f + .21f * u;
                    float y = direction * .39f * Sin(a + .54f * time);
                    Vector3 p = stone + new Vector3(Cos(a) * radius, y, Sin(a) * radius);
                    float stroke = Sin(PI * u);
                    Vector3 edge = (.012f + .039f * stroke) * canvas.Up;
                    Color tint = new(1.71f, 1.06f, .34f, .78f * stroke);
                    if (i > 0)
                    {
                        canvas.Quad(last - lastEdge, p - edge, p + edge, last + lastEdge,
                            lastTint, tint, tint, lastTint, ModernBrush.Ribbon);
                    }
                    if (i == segments / 2)
                    {
                        Card(canvas, p, canvas.Right * .12f, canvas.Up * .27f,
                            new Color(2f, 1.6f, .72f, .97f), ModernBrush.Spark);
                    }
                    last = p;
                    lastEdge = edge;
                    lastTint = tint;
                }
            }

            // Give each new mote a fresh direction and reach. Change course
            // only between lifetimes, where the trace has faded completely.
            int count = canvas.DetailCount(22);
            for (int i = 0; i < count; i++)
            {
                float phase = (i + 1) * GoldenAngle;
                float clock = .5f + .5f * Sin(phase * 2.71f) + time * (.36f + .13f * Cos(phase));
                float age = Repeat(clock, 1);
                float cycle = Floor(clock);
                float seed = phase + cycle * 1.93f;
                float angle = seed + .36f * age + .17f * Sin(4.2f * age + phase);
                float radius = .86f + .24f * Cos(seed) + age * (.33f + .24f * Sin(2 * seed));
                float height = .13f + age * (2.47f + .61f * Cos(phase - cycle));
                Vector3 p = new(radius * Cos(angle), height, radius * Sin(angle));
                float size = .036f + .009f * Sin(seed * 2.79f);
                float brightness = Sin(PI * age) * (.75f + .17f * Cos(8 * age + phase));
                Card(canvas, p, canvas.Right * size, canvas.Up * (size * 1.62f),
                    new Color(1.85f, .97f, .25f, brightness), ModernBrush.Spark);
            }
            canvas.End();
        }
    }
}
