// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Effect.Runtime
{
    using UnityEngine;
    using static UnityEngine.Mathf;

    internal static partial class ModernChoreography
    {
        // All distances are fractions of the visual's reference height. Sampling is
        // stateless so a seek, a paused frame and a replay produce the same mesh.
        internal static void Draw(ModernCanvas c, ModernMotif motif, float time, float hit, float duration,
            uint seed, int groupId = -1, bool pal3A = false, bool battle = true,
            (Color32 Outer, Color32 Inner)? portalColors = null, bool drawSharedImpact = true)
        {
            var frame = new Frame(c, time, hit, duration, seed, groupId, pal3A, drawSharedImpact);
            if (frame.Story(motif, battle) || frame.Finish(motif, battle))
                return;
            if (battle && frame.Concord())
                return;

            switch (motif)
            {
                case ModernMotif.MonsterEvent:
                    frame.MonsterEvent();
                    break;
                case ModernMotif.Thunder:
                    frame.Storm();
                    break;
                case ModernMotif.Wind:
                case ModernMotif.Blizzard:
                    frame.Gale(motif == ModernMotif.Blizzard);
                    break;
                case ModernMotif.Earth:
                case ModernMotif.Ice:
                    frame.Spikes(motif == ModernMotif.Ice);
                    break;
                case ModernMotif.Fire:
                case ModernMotif.Meteor:
                    frame.Inferno(motif == ModernMotif.Meteor);
                    break;
                case ModernMotif.Water:
                    frame.Tide();
                    break;
                case ModernMotif.Poison:
                case ModernMotif.Spirit:
                    frame.Miasma(motif == ModernMotif.Poison);
                    break;
                case ModernMotif.Heal:
                case ModernMotif.Revive:
                    frame.Bloom(motif == ModernMotif.Revive);
                    break;
                case ModernMotif.Shield:
                    frame.Barrier();
                    break;
                case ModernMotif.Transform:
                case ModernMotif.Revert:
                    frame.Change(motif == ModernMotif.Revert);
                    break;
                case ModernMotif.Coins:
                    frame.Coins();
                    break;
                case ModernMotif.Sword:
                case ModernMotif.Ultimate:
                    frame.Blade(motif == ModernMotif.Ultimate);
                    break;
                case ModernMotif.Bridge:
                case ModernMotif.Portal:
                    frame.Sanctuary(motif == ModernMotif.Bridge, portalColors);
                    break;
                case ModernMotif.Impact:
                    frame.Collision();
                    break;
            }
        }

        private const float Turn = 2 * PI;
        private const float GoldenAngle = 2.39996323f;
        private static readonly Vector3 Up = Vector3.up;
        private static readonly Color Gold = new(1.5f, .69f, .14f);
        private static readonly Color Jade = new(.09f, 1.26f, .66f);
        private static readonly Color Frost = new(.2f, .86f, 1.54f);
        private static readonly Color Ember = new(2f, .22f, .034f);
        private static readonly Color Indigo = new(.35f, .24f, 1.65f);
        private static readonly Color Pearl = new(1.7f, 1.87f, 2f);

        private static Vector3 Radial(float angle) => new(Cos(angle), 0, Sin(angle));

        private const int RippleSegments = 48;
        private static readonly Vector3[] Circle = UnitCircle(RippleSegments);

        private static Vector3[] UnitCircle(int segments)
        {
            var directions = new Vector3[segments + 1];
            for (int i = 0; i <= segments; i++)
                directions[i] = Radial(Turn * i / segments);
            return directions;
        }

        private static Color Ink(Color color, float alpha) =>
            new(color.r, color.g, color.b, Clamp01(alpha));

        private static float Ramp(float x, float a, float b) => SmoothStep(0, 1, InverseLerp(a, b, x));

        private static float Pulse(float x, float rise, float fall) =>
            x < 0 ? Ramp(x, -rise, 0) : Ramp(x, fall, 0);

        private readonly partial struct Frame
        {
            private readonly ModernCanvas _canvas;
            private readonly float _time;
            private readonly float _windup;
            private readonly float _offset;
            private readonly float _flash;
            private readonly float _fade;
            private readonly uint _seed;
            private readonly int _group;
            private readonly bool _pal3A;
            private readonly bool _drawSharedImpact;

            public Frame(ModernCanvas canvas, float time, float hit, float duration, uint seed, int group, bool pal3A, bool drawSharedImpact = true)
            {
                _canvas = canvas;
                _time = time;
                _group = group;
                _pal3A = pal3A;
                _drawSharedImpact = drawSharedImpact;
                _seed = seed;
                _windup = hit > .001f ? Clamp01(time / hit) : 1;
                // Extend only the gathering gesture. Keep the sharp impact and
                // physical after-motion in seconds, independent of spell duration.
                _offset = time - hit;
                _flash = Pulse(_offset, .065f, .21f);
                _fade = duration > 0 ? Ramp(duration - time, 0, Min(.16f, duration * .12f)) : 1;
            }

            private bool Matches(int pal3, int pal3A) => _group == (_pal3A ? pal3A : pal3);

            private float Sample(int index)
            {
                unchecked
                {
                    uint x = _seed + (uint)index * 0x9E3779B9u;
                    x ^= x >> 16;
                    x *= 0x7FEB352Du;
                    x ^= x >> 15;
                    x *= 0x846CA68Bu;
                    x ^= x >> 16;
                    return (x & 0xFFFFFFu) * (1f / 16777216f);
                }
            }

            private void Card(Vector3 p, Vector3 horizontal, Vector3 vertical, Color color, ModernBrush brush, float phase = 0)
            {
                if (color.a < .001f)
                {
                    return;
                }

                _canvas.Quad(p - horizontal - vertical, p + horizontal - vertical, p + horizontal + vertical, p - horizontal + vertical,
                    color, color, color, color, brush, phase);
            }

            private void Haze(Vector3 p, float radius, float aspect, Color color, float phase)
            {
                Card(p, _canvas.Right * radius, _canvas.Up * (radius * aspect), color, ModernBrush.Smoke, phase);
            }

            // Near the ground a billboard intersects the floor and leaves a
            // straight edge. Tip the lower half back onto the horizontal plane.
            private void LowMist(Vector3 p, float radius, float height, Color color, float phase)
            {
                Vector3 side = Vector3.ProjectOnPlane(_canvas.Right, Up);
                if (side.sqrMagnitude < .0001f)
                    side = Vector3.right;
                else
                    side.Normalize();
                Vector3 away = Vector3.Cross(side, Up);
                float lift = Clamp(p.y - .024f, 0, height);
                Vector3 slope = Up * lift + away * Sqrt(Max(0, height * height - lift * lift));
                Card(p, side * radius, slope, color, ModernBrush.Smoke, phase);
            }

            private void FloorGlow(Vector3 p, float radius, Color color)
            {
                Card(p, Vector3.right * radius, Vector3.forward * radius, color, ModernBrush.Spark);
            }

            private void Glow(Vector3 p, float radius, Color color)
            {
                Card(p, _canvas.Right * radius, _canvas.Up * radius, color, ModernBrush.Spark);
            }

            private void Glint(Vector3 p, float radius, Color color)
            {
                Glow(p, radius * .43f, color);
                Card(p, _canvas.Right * radius, _canvas.Up * (radius * .08f), color, ModernBrush.Spark);
                Card(p, _canvas.Right * (radius * .065f), _canvas.Up * (radius * .65f), color, ModernBrush.Spark);
            }

            private void Strip(Vector3 a, Vector3 b, Vector3 wa, Vector3 wb, Color ca, Color cb, ModernBrush brush)
            {
                if (ca.a < .001f && cb.a < .001f)
                {
                    return;
                }

                _canvas.Quad(a - wa, b - wb, b + wb, a + wa, ca, cb, cb, ca, brush);
            }

            private void Stroke(Vector3 a, Vector3 b, float halfWidth, Color color, float endWidth = 1)
            {
                if (color.a < .001f)
                {
                    return;
                }

                Vector3 axis = Vector3.Cross(_canvas.Forward, b - a);
                if (axis.sqrMagnitude < .00000001f)
                    return;
                Vector3 w = axis.normalized * halfWidth;
                Strip(a, b, w, w * endWidth, color, color, ModernBrush.Ribbon);
            }

            private void Ripple(Vector3 centre, float radius, float width, Color color, int segments = RippleSegments)
            {
                if (radius <= 0 || color.a < .001f)
                {
                    return;
                }

                width = Min(width, radius);
                Vector3 previous = Vector3.right;
                for (int i = 1; i <= segments; i++)
                {
                    Vector3 d = segments == RippleSegments ? Circle[i] : Radial(Turn * i / segments);
                    Strip(centre + radius * previous, centre + radius * d, width * previous, width * d,
                        color, color, ModernBrush.Ribbon);
                    previous = d;
                }
            }

            private void Spray(Vector3 centre, Color color, float elapsed, float speed, int count, float strength)
            {
                if (elapsed < 0 || elapsed > 1 || strength <= 0)
                {
                    return;
                }

                for (int i = 0; i < count; i++)
                {
                    float t = elapsed / (.24f + .62f * Sample(i + 33));
                    if (t >= 1)
                    {
                        continue;
                    }

                    float size = .005f + .011f * Sample(i + 97);
                    Vector3 v = Radial(i * GoldenAngle) * (.22f + Sample(i + 61)) + Up * (1.62f * Sample(i) - .33f);
                    Vector3 p = centre + speed * elapsed * (v - Up * elapsed * 1.55f);
                    if (p.y < 0)
                    {
                        continue;
                    }

                    Color c = Ink(Color.Lerp(color, Pearl, t * .53f), (1 - t * t) * strength);
                    Stroke(p, p - (v - Up * elapsed * 3.1f) * (.082f * speed * (1 - t)), size, c, .04f);
                    Glow(p, size * 3.2f, c);
                }
            }
        }
    }
}
