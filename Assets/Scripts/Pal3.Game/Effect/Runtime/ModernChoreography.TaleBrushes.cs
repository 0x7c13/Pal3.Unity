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
        private readonly partial struct Frame
        {
            private static readonly Color Orchid = new(1.32f, .18f, 1.04f);
            private static readonly Color Vermilion = new(1.64f, .042f, .078f);
            private static readonly Color AmberDust = new(.52f, .31f, .15f);

            private float Presence => _fade * Ramp(_time, 0, .107f);

            // Flatten the trailing edge as a spirit crosses the floor. The two
            // handednesses wind in opposite directions, even on the way down.
            private void SoulWake(Color tint, int count, float rise, float reach, float twists)
            {
                for (int i = 0; i < _canvas.DetailCount(count); i++)
                {
                    float head = Repeat(_time * .72f + i * .618f, 1);
                    float speed = twists * Turn;
                    Vector3 prev = default;
                    Vector3 edge = default;
                    Color shade = default;
                    for (int j = 0; j <= 14; j++)
                    {
                        float v = 1 - j / 14f;
                        float u = Max(0, head - .38f * v);
                        float y = rise > 0 ? u : 1 - u;
                        Vector3 d = Radial(i * GoldenAngle + speed * u + .38f * _time);
                        Vector3 p = d * (reach * (.35f + .65f * Sin(PI * y))) + Up * (.05f + Abs(rise) * y);
                        float a = Presence * Sin(PI * head) * (1 - v);
                        Color c = Ink(Color.Lerp(tint, Pearl, .45f * (1 - v)), a);
                        Vector3 w = (Up + d * .6f) * (.014f + .06f * Sin(PI * v));
                        if (j > 0)
                        {
                            Strip(prev, p, edge, w, shade, c, ModernBrush.Ribbon);
                        }
                        prev = p;
                        edge = w;
                        shade = c;
                    }

                    Glint(prev, .17f, shade);
                    Glow(prev, .22f, Ink(tint, shade.a * .64f));
                }
            }

            // Fluted meridians grow from the foot of the cage and lock
            // together at the crown. Negative height peels the cage open.
            private void Vault(Color tint, int ribs, float radius, float height)
            {
                float t = Ramp(_time, 0, .52f);
                for (int i = 0; i < ribs; i++)
                {
                    float angle = Turn * i / ribs + _time * .54f;
                    Vector3 prev = Up * .04f;
                    for (int j = 1; j <= 12; j++)
                    {
                        float u = j / 12f * (height > 0 ? t : 1 - .86f * t);
                        Vector3 p = Radial(angle + u * .53f) * (radius * Sin(PI * u)) +
                            Up * (.04f + Abs(height) * (.5f - .5f * Cos(PI * u)));
                        Stroke(prev, p, .013f, Ink(tint, Presence * (.3f + .41f * Sin(PI * u))));
                        if (j == 9 || j == 12)
                        {
                            Glow(p, .074f, Ink(tint, Presence * .67f));
                        }
                        prev = p;
                    }
                }
            }

            private void SoulLens(Color tint, float height, float size, bool gather)
            {
                Vector3 origin = Up * height;
                float beat = .7f + .23f * Cos(5 * _time);
                Glow(origin, size * .66f, Ink(tint, Presence * beat));
                Glint(origin, size * .45f, Ink(Pearl, Presence));
                for (int i = 0; i < _canvas.DetailCount(25); i++)
                {
                    float t = Repeat(.88f * _time + Sample(i), 1);
                    float u = gather ? 1 - t : t;
                    Vector3 d = Radial(i * GoldenAngle - u * 2);
                    Vector3 p = origin + (d + Up * (Sample(61 + i) - .5f)) * (u * size);
                    Color c = Ink(tint, Sin(PI * u) * Presence);
                    Glow(p, .047f, c);
                    Stroke(p, p + (gather ? 1 : -1) * (d + Radial(i * GoldenAngle - u * 2 - PI / 2)) * .122f, .011f, c, .06f);
                }

                _canvas.Light(origin, tint, .24f * Presence * beat, 1.35f * size);
            }

            // An instantaneous contact front outruns the fragments.
            private void Shatter(Color tint, float height, float delay, float size)
            {
                float t = _time - delay;
                if (t < 0 || t >= .89f)
                    return;
                float s = Ramp(t, 0, .47f);
                Vector3 centre = Up * height;
                float light = _fade * (1 - Ramp(t, 0, .45f));
                Glint(centre, size * .9f, Ink(tint, light));
                Ripple(Up * .03f, size * s, .06f - .05f * s, Ink(tint, light), 32);
                _canvas.Light(centre, tint, light * .51f, 1.82f * size);
                for (int i = 0; i < _canvas.DetailCount(32); i++)
                {
                    float u = Clamp01(t * (1.14f + Sample(i) * .97f));
                    float a = Sin(PI * Sqrt(u)) * _fade;
                    Vector3 d = Radial(i * GoldenAngle);
                    Vector3 p = centre + size * (d * (u * (.35f + Sample(i + 99))) +
                        Up * (u * (1.75f * Sample(38 + i) - 1.3f * u)));
                    if (p.y < .01f)
                        continue;
                    Vector3 w = .028f * size * (Up + d * Sin(i + 11 * u));
                    Vector3 velocity = d * (.35f + Sample(i + 99)) + Up * (1.75f * Sample(38 + i) - 2.6f * u);
                    Strip(p, p - .11f * size * velocity, w, Vector3.zero, Ink(tint, a), Ink(Pearl, a * .17f), ModernBrush.Glow);
                    Glow(p, .065f, Ink(tint, a * .54f));
                }
            }

            private void GroundInk(Color tint, float radius, float spin, bool crack = false)
            {
                float r = radius * Ramp(_time, 0, .28f);
                Vector3 centre = Up * .038f;
                Card(centre, Vector3.right * r, Vector3.forward * r,
                    Ink(tint, .78f * Presence), crack ? ModernBrush.Fissure : ModernBrush.Seal, _time * spin);
                for (int i = 0; i < 6; i++)
                {
                    Vector3 p = centre + Radial(_time * spin + Turn * i / 6) * (.77f * r);
                    float a = Presence * (.5f + .48f * Cos(3 * _time + 2 * i));
                    Glow(p, .134f, Ink(tint, a));
                    Stroke(p, p + Up * (.04f + .26f * a), .023f, Ink(tint, a), .02f);
                }
            }

            private void DriftBank(Color tint, float radius, float lift, float curl)
            {
                for (int i = 0; i < _canvas.DetailCount(21); i++)
                {
                    float t = Repeat(_time * (.49f + .26f * Sample(i)) + Sample(87 + i), 1);
                    Vector3 d = Radial(i * GoldenAngle + curl * t);
                    Vector3 p = d * (radius * (.26f + t * .66f)) + Up * (.06f + t * lift);
                    float a = Sin(PI * t) * Presence;
                    Haze(p, .16f + radius * .27f * t, 1.18f, Ink(tint, a * .47f), _time * .72f + i);
                    if (i % 3 == 0)
                    {
                        Glow(p, .21f, Ink(tint, a * .38f));
                        Glint(p + d * .085f, .093f, Ink(tint, a));
                    }
                }
            }

            // Tapered blades rotate along their shafts and show a narrow
            // luminous spine when their broad face turns away from the eye.
            private void Plumes(Color tint, int count, float fan, float drop)
            {
                for (int i = 0; i < _canvas.DetailCount(count); i++)
                {
                    float u = Repeat(.56f * _time + Sample(i), 1);
                    float a = Presence * Sin(PI * u);
                    float angle = i * GoldenAngle + u * 1.72f;
                    Vector3 d = Radial(angle);
                    float spin = 9 * u + i;
                    Vector3 axis = (d * Cos(spin) + Up * Sin(spin)) * (.073f + .084f * Sample(73 + i));
                    Vector3 width = Radial(angle + PI / 2) * (.048f * Cos(i + u * 8));
                    Vector3 p = d * (fan * (.27f + u * .72f)) + Up * (.06f + (drop > 0 ? 1 - u : u) * Abs(drop));
                    Color c = Ink(tint, a * .75f);
                    Color rim = Ink(Pearl, a * .37f);
                    Strip(p - axis, p, Vector3.zero, width, rim, c, ModernBrush.Glow);
                    Strip(p, p + axis, width, Vector3.zero, c, rim, ModernBrush.Glow);
                    Stroke(p - axis, p + axis, .008f, Ink(Pearl, a), .12f);
                    Glow(p, .132f, Ink(tint, a * .42f));
                }
            }

            private void FlameWreath(int count, float radius, float height)
            {
                for (int i = 0; i < _canvas.DetailCount(count); i++)
                {
                    float u = Repeat(_time * 1.21f + Sample(i), 1);
                    Vector3 d = Radial(i * GoldenAngle + 2.3f * u);
                    Vector3 p = d * radius * (1 - .39f * u) + Up * (.1f + u * height);
                    float a = Presence * Sin(PI * u);
                    Card(p, _canvas.Right * .166f, Up * .26f + d * .084f, Ink(Ember, a * .91f), ModernBrush.Flame, i + 3 * _time);
                    Glow(p - Up * .073f, .186f, Ink(Gold, a));
                }
            }

            private void ArcLock(int branches, float radius, float height)
            {
                bool overhead = height > 1.25f;
                for (int i = 0; i < branches; i++)
                {
                    float phase = Repeat(_time * 3.73f + i * .61f, 1);
                    float power = Presence * (.29f + .71f * Pulse(phase - .19f, .19f, .57f));
                    Vector3 d = Radial(i * Turn / branches);
                    Vector3 source = Up * height;
                    if (overhead)
                    {
                        // Independent descending channels, with a hand-off
                        // from the brightest stroke to the next one.
                        source += Radial(i * GoldenAngle + .54f) * (.33f + .56f * Sample(i + 17));
                        source.y *= .84f + .33f * Sample(i + 7);
                    }

                    Vector3 impact = d * radius + Up * .055f;
                    Bolt(source, impact, i * 71 + 49, overhead ? 21 : 11, overhead ? .017f : .013f,
                        overhead ? height * .24f : radius * .32f, Frost, power, overhead && phase < .49f);
                    Glow(impact, .217f, Ink(Indigo, power));
                }
            }

            private void FiveSeats(float radius, float spin)
            {
                for (int i = 0; i < 5; i++)
                {
                    float t = Ramp(_time, i * .041f, .34f + i * .041f);
                    float angle = i * Turn / 5 + _time * spin;
                    Vector3 p = Radial(angle) * (radius * t) + Up * .061f;
                    Color c = Ink(ElementColor(i), Presence * t);
                    Ripple(p, .13f * t, .012f, c, 16);
                    Glint(p + Up * (.08f + .05f * Sin(4 * _time + i)), .182f, c);
                    Stroke(p, Up * .055f + Radial(angle + 2 * Turn / 5) * (t * radius), .009f, c, .05f);
                }
            }

            private void Wings(bool unfold)
            {
                float f = Ramp(_time, .03f, .84f);
                float span = unfold ? f : 1 - f;
                for (int side = -1; side <= 1; side += 2)
                {
                    for (int i = 0; i < 10; i++)
                    {
                        float a = i * .12f + .97f * (1 - span) - .36f;
                        Vector3 axis = _canvas.Right * (side * Cos(a)) + Up * Sin(a);
                        Vector3 from = Up * .56f + axis * .14f;
                        Vector3 tip = from + axis * ((.52f + .42f * span) * (.46f + i * .064f));
                        Color c = Ink(unfold ? ElementColor(i / 2) : Frost, Presence * (.35f + .37f * span));
                        Stroke(from, tip, .063f, c, 0);
                        Stroke(tip, from, .011f, Ink(Pearl, c.a), .08f);
                        Glow(tip, .11f, c);
                    }
                }
            }

            private void SuspendedOrb(float height, float radius)
            {
                Vector3 centre = Up * height;
                Haze(centre, radius * 1.37f, 1.04f, Ink(new Color(.075f, .02f, .063f), Presence), _time);
                for (int i = -1; i <= 1; i++)
                {
                    float tilt = .79f * i + _time * .49f;
                    Vector3 axis = _canvas.Right * Cos(tilt) + _canvas.Up * Sin(tilt);
                    Vector3 normal = _canvas.Up * Cos(tilt) - _canvas.Right * Sin(tilt);
                    Vector3 breadth = normal * .48f + _canvas.Forward * .87f;
                    Vector3 previous = centre + axis * radius;
                    for (int j = 1; j <= 24; j++)
                    {
                        float a = j * Turn / 24;
                        Vector3 p = centre + radius * (axis * Cos(a) + breadth * Sin(a));
                        float strength = Presence * (.42f + .29f * Cos(a - 3 * _time));
                        Stroke(previous, p, .014f, Ink(i == 0 ? Ember : Vermilion, strength));
                        previous = p;
                    }
                }
            }

            private void Fetters(Color tint, float radius, float height = .63f)
            {
                float taut = Ramp(_time, .1f, .67f);
                for (int i = 0; i < 4; i++)
                {
                    Vector3 d = Radial(PI * .5f * i + .61f);
                    Vector3 prev = Up * height;
                    for (int j = 1; j <= 13; j++)
                    {
                        float t = j / 13f;
                        float sag = Sin(t * PI) * .26f * (1 - taut);
                        Vector3 p = d * (radius * t) + Up * (Lerp(height, .06f, t) - sag);
                        Stroke(prev, p, j % 2 == 1 ? .024f : .011f, Ink(tint, Presence));
                        Glow(p, .066f, Ink(Gold, Presence * Pulse(t - taut, .33f, .12f)));
                        prev = p;
                    }
                    Glint(prev, .169f, Ink(tint, Presence * taut));
                }
            }

            private void Talons(Color tint, float delay)
            {
                for (int i = -1; i <= 1; i++)
                {
                    float t = _time - delay - .036f * i;
                    float a = Presence * Pulse(t, .13f, .29f);
                    if (a <= 0)
                        continue;
                    Vector3 origin = Up * .61f + _canvas.Right * (i * .146f);
                    Vector3 axis = _canvas.Right * .32f - Up * .41f;
                    Vector3 p = origin + axis * (2 * Ramp(t, -.13f, .1f) - 1);
                    Stroke(p, origin - axis, .064f, Ink(tint, a), .02f);
                    Glint(p, .25f, Ink(Pearl, a));
                }
            }

            private void PetalCup(Color tint, float radius)
            {
                float spread = Ramp(_time, .1f, .72f);
                int petals = 5 + _canvas.DetailCount(6);
                for (int i = 0; i < petals; i++)
                {
                    float a = Turn * i / petals + _time * .43f;
                    Vector3 d = Radial(a);
                    Vector3 tangent = Radial(a + PI / 2);
                    Vector3 prev = Up * .053f;
                    Vector3 w = default;
                    for (int j = 1; j <= 9; j++)
                    {
                        float t = j / 9f;
                        Vector3 p = Up * .053f + radius * t * (d * (.41f + .59f * spread) + Up * (.72f - .54f * spread + .39f * t * t));
                        Vector3 edge = tangent * (.19f * radius * Sin(PI * t));
                        Color c = Ink(Color.Lerp(tint, Pearl, t * t), Presence * (.23f + .41f * t));
                        Strip(prev, p, w, edge, c, c, ModernBrush.Ribbon);
                        // Sunward edge only, so the petals read as a whorl.
                        Stroke(prev + w, p + edge, .009f, c);
                        prev = p;
                        w = edge;
                    }
                    Glow(prev, .141f, Ink(tint, Presence * spread));
                }
            }

            private void Spring(float height)
            {
                for (int i = 0; i < _canvas.DetailCount(28); i++)
                {
                    float t = Repeat(.92f * _time + Sample(i), 1);
                    Vector3 d = Radial(GoldenAngle * i);
                    Vector3 p = d * (t * (.43f + .37f * Sample(i + 41))) + Up * (.04f + 4 * t * (1 - t) * height * (.53f + .42f * Sample(i + 27)));
                    Droplet(p, .043f, Presence * Sin(PI * t));
                    // The previous drop makes contact as this one takes off.
                    if (t < .23f && _time * .92f >= t)
                    {
                        Ripple(d * (.43f + .37f * Sample(i + 41)) + Up * .041f, .51f * t, .009f,
                            Ink(Frost, Presence * Sin(PI * t / .23f)), 12);
                    }
                }
            }

            private void CupOrbit(int direction)
            {
                float t = Ramp(_time, 0, .52f);
                Vector3 p = Up * (.54f + Sin(PI * t) * .27f) + Radial(direction * t * 4.6f) * .47f;
                Glint(p, .24f, Ink(Gold, Presence));
                for (int i = 1; i <= 15; i++)
                {
                    float u = Ramp(_time - .023f * i, 0, .52f);
                    Vector3 q = Up * (.54f + Sin(PI * u) * .27f) + Radial(direction * u * 4.6f) * .47f;
                    Stroke(p, q, .032f, Ink(Pearl, Presence * (1 - i / 16f)));
                    if (u <= 0)
                        break;
                    p = q;
                }
            }

            private void MirrorSweep()
            {
                float t = Ramp(_time, .04f, .57f);
                Vector3 p = Up * .56f + _canvas.Right * (.69f * t - .35f);
                Card(p, _canvas.Right * .057f, Up * .48f + _canvas.Right * .19f,
                    Ink(Frost, Sin(PI * t) * Presence), ModernBrush.Spark);
                Glint(p, .47f, Ink(Pearl, Sin(PI * t) * Presence));
            }
        }
    }
}
