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
            public void Bloom(bool revive)
            {
                float power = Ramp(_windup, .03f, .47f) * _fade * Ramp(_offset, 1.1f, .37f);
                if (power < .001f)
                {
                    return;
                }

                if (DrawElixir(power))
                {
                    return;
                }
                bool cleanse = Matches(352, 46);
                bool chain = Matches(288, 59);
                bool blood = Matches(295, 67);
                bool mist = Matches(280, 41);
                bool rain = Matches(353, 56);
                bool earth = Matches(349, 64);
                bool sun = revive && Matches(291, 68);
                bool water = revive ? !sun : rain || chain;
                Color tint = sun || cleanse || earth ? Gold : blood ? Ember : water ? Frost : Jade;
                Color edge = water ? new Color(.56f, 1.8f, 1.6f) : new Color(2f, 1.56f, .45f);
                Color shade = water ? new Color(.044f, .035f, .25f) : blood || sun || cleanse
                    ? new Color(.22f, .045f, .02f) : new Color(.013f, .14f, .12f);
                float gather = Ramp(_windup, .12f, 1);
                float release = Ramp(_offset, -.09f, .75f);
                float crest = power * Pulse(_offset, .26f, .57f);

                // The shaded skirts anchor the spell even over a bright formation.
                for (int i = 0; i < 7; i++)
                {
                    float a = GoldenAngle * i + _time * .91f;
                    float r = revive ? .83f + .12f * release : .73f - .41f * gather + .54f * release;
                    Vector3 p = Radial(a) * r * (.5f + .62f * Sample(i));
                    p += Up * (.12f + .084f * Cos(3f * a + i) + release * .21f);
                    Haze(p, revive ? .61f : .47f, .6f, Ink(shade, power * .47f), i + _time * .67f);
                    Glow(p + Up * .04f, .44f, Ink(tint, power * .14f));
                }

                if (mist)
                {
                    for (int i = 0; i < 6; i++)
                    {
                        float t = Repeat(_time * .65f + i / 6f, 1);
                        Vector3 p = Radial(i * GoldenAngle + t) * (.41f - .29f * t) + Up * (.11f + .71f * t);
                        Haze(p, .35f + .18f * t, .71f, Ink(new Color(.51f, 1.07f, .87f), power * Sin(PI * t) * .49f), i + t);
                    }
                }
                else if (rain)
                {
                    for (int i = 0; i < _canvas.DetailCount(23); i++)
                    {
                        float t = Repeat(_time * 1.53f + Sample(i), 1);
                        Vector3 p = Radial(i * GoldenAngle) * (.21f + .52f * Sample(i + 33));
                        Vector3 tip = p + Up * (1.53f * (1 - t));
                        Stroke(tip, tip + Up * .28f, .012f, Ink(edge, power * Sin(PI * t)), 0);
                        FloorGlow(p + Up * .039f, .14f, Ink(edge, power * Ramp(t, .84f, 1)));
                    }
                }
                else if (earth)
                {
                    float ring = Ramp(_time, _pal3A ? .43f : .91f, 1.58f);
                    Ripple(Up * .037f, .31f + ring, .034f, Ink(Gold, power * Sin(PI * ring)));
                    Card(Up * .039f, Vector3.right, Vector3.forward, Ink(Gold, power * .69f), ModernBrush.Seal, .21f * _time);
                }
                else if (sun)
                {
                    Sunbreak(tint, edge, power, gather, release);
                }
                else if (revive)
                {
                    Lotus(tint, edge, power, gather);
                    if (Matches(292, 57))
                    {
                        // Two water rings follow the paired revival cues.
                        for (int i = 0; i < 2; i++)
                        {
                            float t = Ramp(_offset - i * .14f, -.05f, .69f);
                            Ripple(Up * .045f, .29f + t * 1.12f, .026f, Ink(edge, power * Sin(PI * t)));
                        }
                    }
                }

                if (chain)
                {
                    DistributeHealing(tint, edge, power);
                }

                int streams = sun || rain || mist ? 0 : chain && _canvas.Targets.Length == 0 ? 5 : revive ? 3 : 2;
                for (int i = 0; i < streams; i++)
                {
                    float angle = Turn * i / streams + _time * 2.29f + Sample(i + 60) * .62f;
                    float radius = revive ? .94f - .26f * gather + .19f * release : .95f - .56f * gather + .38f * release;
                    float height = .81f + .38f * Sample(i) + release * .57f;
                    if (revive || chain)
                    {
                        height *= .51f + .57f * release;
                    }
                    HealingCurrent(angle, radius, height, tint, edge, power, cleanse);
                }

                // Narrow shafts only break through as the gathered energy lifts.
                float rays = power * Pulse(_offset, .4f, .84f) * (revive ? .78f : 1f);
                int shafts = rays < .001f || sun ? 0 : 13;
                for (int i = 0; i < shafts; i++)
                {
                    float h = (.35f + Sample(i + 31)) * (revive ? 1.49f : .87f);
                    Vector3 p = Radial(GoldenAngle * i + _time) * (.09f + .4f * Sample(i + 15));
                    Vector3 w = _canvas.Right * (.012f + .086f * Sample(i + 43));
                    Color c = Ink(i % 4 == 0 ? edge : tint, rays * (.17f + .22f * Sample(i)));
                    Strip(p + Up * .04f, p + Up * h, w, w * .66f, c, Ink(c, 0), ModernBrush.Ribbon);
                }

                Vector3 heart = Up * (revive ? .14f + .81f * release : .19f + .28f * gather + .57f * release);
                Glow(heart, .59f, Ink(tint, crest * .41f));
                Glint(heart, .33f, Ink(Pearl, crest));
                Card(heart, _canvas.Right * 1.15f, _canvas.Up * .046f, Ink(edge, _flash * power), ModernBrush.Spark);
                HealingMotes(tint, edge, power, gather, release, water);
                _canvas.Light(heart, tint, .37f * power + .58f * crest, 1.72f);
            }

            private void Sunbreak(Color tint, Color edge, float power, float gather, float release)
            {
                float radius = .93f - .43f * gather + .54f * release;
                float descent = Ramp(_windup, .14f, .88f);
                float strike = Pulse(_offset, .39f, .68f);
                Vector3 floor = Up * .036f;
                Card(floor, Vector3.right * 1.06f, Vector3.forward * 1.06f,
                    Ink(edge, power * .94f), ModernBrush.Seal, _time * .46f);
                for (int i = 0; i < 39; i++)
                {
                    float angle = i * GoldenAngle + _time * .47f;
                    float distance = .28f + .72f * Sample(i + 19);
                    Vector3 basePoint = floor + Radial(angle) * (radius * distance);
                    float gap = (1f - descent) * (.29f + 1.51f * Sample(i + 37));
                    Vector3 low = basePoint + Up * gap;
                    Vector3 high = basePoint + Up * (2.71f + 1.83f * Sample(i + 72));
                    Vector3 w = _canvas.Right * (.016f + .093f * Sample(i + 53));
                    float glimmer = .64f + .36f * Sin(5f * _time + i);
                    Color c = Ink(i % 3 == 0 ? edge : tint, power * glimmer * (.22f + strike * .36f));
                    Strip(low, high, w, w * 1.31f, c, Ink(c, 0), ModernBrush.Ribbon);
                    Glow(low, .13f, c);

                    float t = Repeat(Sample(i + 7) - _time * .91f, 1);
                    Vector3 spark = Vector3.Lerp(low, high, t);
                    Stroke(spark, spark + Up * .29f, .007f, Ink(edge, power * Sin(t * PI)), .07f);
                }
            }

            // Healing currents travel from the formation to individual allies.
            // A stationary trace marks the path while a crest runs along it.
            private void DistributeHealing(Color tint, Color edge, float power)
            {
                float crest = Ramp(_offset, -.54f, .14f);
                for (int i = 0; i < 5; i++)
                {
                    float wave = Ramp(_windup, .15f + i * .11f, .56f + i * .11f);
                    Ripple(Up * (.052f + i * .029f), .13f + .88f * wave, .018f,
                        Ink(Color.Lerp(tint, edge, i * .25f), power * Sin(PI * wave) * .76f), 24);
                }
                foreach (Vector3 target in _canvas.Targets)
                {
                    Vector3 centre = target + Up * (.15f + .2f * crest);
                    Glow(centre, .39f, Ink(tint, power * crest * .73f));
                    Glint(centre, .19f, Ink(edge, power * crest));
                    Vector3 side = Vector3.Cross(Up, target);
                    if (side.sqrMagnitude < .01f)
                    {
                        continue;
                    }

                    side.Normalize();
                    Vector3 previous = Up * .24f;
                    Vector3 previousWidth = default;
                    Color ink = Ink(tint, 0);
                    for (int j = 1; j <= 24; j++)
                    {
                        float u = j / 24f;
                        float bow = Sin(u * PI);
                        Vector3 p = target * u + Up * (.24f - .09f * u + .35f * bow);
                        p += side * (bow * .24f * Cos(4f * u + 2f * _time));
                        float wave = Pulse(u - crest, .39f, .12f);
                        Color c = Ink(Color.Lerp(tint, edge, wave), power * bow * (.34f + .64f * wave));
                        Vector3 width = Up * (.046f + .061f * wave);
                        Strip(previous, p, previousWidth, width, ink, c, ModernBrush.Silk);
                        previous = p;
                        previousWidth = width;
                        ink = c;
                    }
                }
            }

            private void HealingCurrent(float angle, float radius, float height, Color tint, Color edge, float power, bool cleanse)
            {
                Vector3 previous = default;
                Vector3 width = default;
                Color ink = default;
                const int steps = 24;
                for (int i = 0; i <= steps; i++)
                {
                    float u = i / (float)steps;
                    float a = angle - 4.86f * u;
                    float swell = Sin(PI * u);
                    float r = radius * (1f - .47f * swell + .11f * Cos(a * 2f)) + (cleanse ? .32f * u : 0);
                    Vector3 p = Radial(a) * r + Up * (.035f + height * u * u);
                    Vector3 w = (Up * Cos(u * PI * .5f) + Radial(a) * Sin(u * PI * .5f)) * (.135f * swell);
                    Color c = Ink(Color.Lerp(tint, edge, u * u), power * swell * .63f);
                    if (i > 0)
                    {
                        Strip(previous, p, width, w, ink, c, ModernBrush.Silk);
                        Strip(previous + width * .42f, p + w * .42f, width * .062f, w * .062f,
                            ink, c, ModernBrush.Ribbon);
                    }

                    previous = p;
                    width = w;
                    ink = c;
                }
            }

            private void Lotus(Color tint, Color edge, float power, float gather)
            {
                // Stagger the outer and inner whorls so a bud becomes a
                // floating flower, then dissolves from the outside in.
                for (int i = 0; i < 13; i++)
                {
                    bool inner = i >= 8;
                    float a = i * Turn / (inner ? 5 : 8) + _time * .36f;
                    float age = _offset + (inner ? -.16f : 0) - .12f * Sample(i);
                    float unfold = Ramp(age, -.58f, .21f);
                    float alpha = power * Ramp(age, .79f, .34f);
                    if (alpha < .001f)
                    {
                        continue;
                    }
                    Vector3 previous = Up * .045f;
                    Vector3 width = default;
                    Color ink = Ink(tint, 0);
                    Vector3 rim = Radial(a + PI * .5f);
                    const int steps = 18;
                    for (int j = 1; j <= steps; j++)
                    {
                        float u = j / (float)steps;
                        float bow = Sin(u * PI);
                        float r = (.47f + .57f * unfold + .12f * bow) * u;
                        float h = u * (.47f * gather - .36f * unfold + .17f * u * u);
                        Vector3 p = Up * .045f + (Radial(a) * r + Up * h) * (inner ? .7f : 1);
                        Vector3 w = rim * ((inner ? .19f : .26f) * bow);
                        Color c = Ink(Color.Lerp(tint, edge, u * u), alpha * (.15f + .43f * u));
                        // With tapered petals, interpolating texture bands across each
                        // triangle pulls the crest into a zigzag near the tip. Carry
                        // both edges in geometry and let the interior diffuse.
                        Strip(previous, p, width, w, ink, c, ModernBrush.Ribbon);
                        Vector3 fine = rim * .018f;
                        Strip(previous + width, p + w, fine, fine, ink, c, ModernBrush.Ribbon);
                        Strip(previous - width, p - w, fine, fine, ink, c, ModernBrush.Ribbon);
                        previous = p;
                        width = w;
                        ink = c;
                    }

                    Glow(previous, .079f, Ink(edge, alpha * .73f));
                }
            }

            private void HealingMotes(Color tint, Color edge, float power, float gather, float release, bool water)
            {
                for (int i = 0; i < 76; i++)
                {
                    float phase = Repeat(_time * (.39f + .38f * Sample(i + 91)) + Sample(i), 1);
                    float a = i * GoldenAngle + 3.75f * phase;
                    float r = .19f + Sample(i + 41) * (.78f - .52f * gather + .71f * release);
                    float y = .06f + phase * (1.04f + .52f * Sample(i + 110)) + release * .32f;
                    if (water)
                    {
                        y *= .52f + .56f * release;
                        r += .21f * (1f - release);
                    }

                    Vector3 p = Radial(a) * r + Up * y;
                    float alpha = power * Sin(PI * phase) * (.72f + .28f * Cos(_time * 8f + i));
                    float size = .009f + .024f * Sample(i + 73);
                    Color c = Ink(i % 3 == 0 ? tint : edge, alpha);
                    if (size > .021f)
                    {
                        Glow(p, size * 3.1f, Ink(tint, .33f * alpha));
                    }

                    if (i % 9 == 0)
                    {
                        Glint(p, size * 3.8f, Ink(edge, alpha * .69f));
                    }
                    else if (water && i % 5 == 0)
                    {
                        Droplet(p, size * 1.39f, alpha);
                    }
                    else
                    {
                        Glow(p, size, c);
                        Vector3 tail = (Radial(a - PI * .5f) * r - Up * .39f) * size;
                        Stroke(p, p + tail * 4f, size * .36f, c, .02f);
                    }
                }
            }

            public void Change(bool human)
            {
                float u = Ramp(_windup, 0, 1);
                float unfurl = human ? 1 - u : u;
                float alpha = _fade * Ramp(_offset, .89f, .033f) * Ramp(_windup, 0, .08f);
                Color c = human ? Gold : new Color(1.42f, .19f, .044f);
                for (int i = 0; i < 22; i++)
                {
                    float angle = GoldenAngle * i + .31f * Sin(_time * 3 + i);
                    Vector3 d = Radial(angle);
                    Vector3 p = d * (.13f + (.25f + .34f * Sample(i)) * unfurl) + Up * (.31f + Sample(i + 29) * .36f);
                    Vector3 q = p + Up * (.26f * unfurl) + d * (unfurl * .18f);
                    Haze(q, .17f + .15f * unfurl, 1.34f, Ink(Color.Lerp(new Color(.092f, .034f, .11f), c, .35f * _flash), .55f * alpha),
                        i + _time * .83f);
                    Stroke(p, q + Up * .14f, .012f, Ink(c, alpha * .83f), 0);
                }

                for (int i = 0; i < 4; i++)
                {
                    Silk(Turn * i * .25f + 3.43f * unfurl, .046f, .24f + .37f * unfurl,
                        .84f + .28f * unfurl, .19f, c, .69f * alpha, _flash);
                }

                Ripple(Up * .024f, .16f + .68f * unfurl, .029f, Ink(c, alpha));
                Spray(Up * .52f, c, _offset, 1.38f, 32, _fade);
                _canvas.Light(Up * .67f, c, alpha * (.38f + .49f * _flash), 1.51f);
            }

            public void Barrier()
            {
                float grow = Ramp(_windup, .04f, .97f);
                float power = _fade * grow * Ramp(_offset, 1.21f, .21f);
                if (power < .001f)
                {
                    return;
                }

                bool sound = Matches(312, 96);
                bool spectrum = Matches(386, 95);
                bool formation = _pal3A && _group is 556 or 548 or 543 or 595;
                bool bind = Matches(308, 91) || Matches(309, 110) || !_pal3A && _group == 391;
                if (formation && _group is 548 or 556)
                {
                    // The five elements rise from the seal, then draw together
                    // into the pillar as the spirit returns to the wheel.
                    float pull = Ramp(_offset, -.48f, .24f);
                    float radius = .84f - .51f * pull;
                    Card(Up * .034f, Vector3.right, Vector3.forward, Ink(Gold, power), ModernBrush.Seal, _time * .58f);
                    for (int i = 0; i < 5; i++)
                    {
                        float angle = i * Turn / 5 + 1.57f * _time;
                        Color element = ElementColor(i);
                        HealingCurrent(angle, radius, .71f + 1.6f * pull, element, Gold, .83f * power, false);
                        Glint(Radial(angle) * radius + Up * .08f, .22f, Ink(element, power));
                    }
                    Glow(Up * (.32f + pull), .57f, Ink(Gold, power * pull));
                    _canvas.Light(Up * .53f, Gold, power * .39f, 1.41f);
                    return;
                }

                if (sound || spectrum || formation || bind || Matches(355, 193) || !_pal3A && _group is 321 or 322)
                {
                    WardSigns(power, grow);
                    return;
                }
                if (!_pal3A && _group == 317)
                {
                    HealingCurrent(_time * 2.78f, .68f, 1.47f, Jade, Pearl, power, true);
                    HealingMotes(Jade, Pearl, power, grow, Ramp(_offset, 0, .71f), false);
                }
                else if (Matches(316, 42))
                {
                    CloudStep(power, grow);
                }
                else if (Matches(318, 52))
                {
                    BattleSpirit(power, grow);
                }
                else if (Matches(358, 78) || Matches(359, 80))
                {
                    ThunderWard(power, grow, Matches(359, 80));
                }
                else if (Matches(357, 70))
                {
                    Possession(power, grow);
                }
                else if (Matches(319, 63))
                {
                    GoldenGuard(power, grow);
                }
                else
                {
                    OrbitingCharm(power, grow, Matches(323, 82));
                }
            }

            private void CloudStep(float power, float grow)
            {
                Color breeze = new(.16f, 1.37f, 1.09f);
                float lift = Ramp(_offset, -.31f, .76f);
                float spin = _time * 3.31f + lift * 2.8f;
                for (int i = 0; i < 5; i++)
                {
                    float h = .06f + .14f * i + .57f * lift;
                    Silk(spin + GoldenAngle * i, h, .79f - .28f * grow + .24f * lift,
                        .53f, .17f, i % 2 == 0 ? breeze : Frost, power, .69f);
                }

                // Long, curling vanes ride the updraft. Their tips turn over
                // at different heights instead of circling in a rigid plane.
                for (int i = 0; i < 62; i++)
                {
                    float t = Repeat(_time * (.72f + .26f * Sample(i)) + Sample(i + 74), 1);
                    float angle = i * GoldenAngle + t * 5.8f;
                    float radius = .42f + .42f * Sample(i + 64) - .16f * Sin(PI * t);
                    Vector3 p = Radial(angle) * radius + Up * (.061f + t * (1.16f + .38f * lift));
                    Vector3 tail = -Radial(angle + .5f * PI) * .18f - Up * .085f;
                    float alpha = power * Sin(PI * t);
                    if (i % 4 == 0)
                    {
                        Vector3 w = Vector3.Cross(_canvas.Forward, tail).normalized * (.021f + .014f * Cos(6 * angle));
                        Vector3 knee = p + tail * .61f + Up * .028f;
                        Color ink = Ink(breeze, .73f * alpha);
                        Strip(p, knee, default, w, Ink(Pearl, alpha), ink, ModernBrush.Ribbon);
                        Strip(knee, p + tail, w, default, ink, Ink(Jade, 0), ModernBrush.Ribbon);
                    }
                    else
                    {
                        Stroke(p, p + tail * .36f, .009f, Ink(breeze, alpha), 0);
                    }

                    Glow(p, .047f, Ink(Pearl, alpha * .59f));
                    if (i < 14)
                    {
                        Haze(Radial(angle) * radius + Up * .12f, .43f, .46f,
                            Ink(new Color(.26f, .73f, .76f), alpha * .42f), i + _time);
                    }
                }

                _canvas.Light(Up * .38f, breeze, .54f * power, 1.42f);
            }

            private void BattleSpirit(float power, float grow)
            {
                float thrust = Ramp(_offset, -.18f, .22f);
                float release = Ramp(_offset, .11f, .87f);
                Color red = new(1.49f, .055f, .015f);
                Vector3 centre = Up * .49f;
                // Sweep two flanks of sword light up behind the actual weapon.
                for (int side = -1; side <= 1; side += 2)
                {
                    for (int i = 0; i < 4; i++)
                    {
                        float angle = side * (.29f + .19f * i + .34f * release);
                        Vector3 d = _canvas.Right * Sin(angle) + _canvas.Up * Cos(angle);
                        Vector3 w = (_canvas.Right * Cos(angle) - _canvas.Up * Sin(angle)) * (.071f - .009f * i);
                        Vector3 root = centre + _canvas.Forward * .24f + _canvas.Right * (side * .17f);
                        Vector3 tip = root + d * ((.21f + .36f * grow + .61f * thrust) * (1 - .14f * i));
                        Color c = Ink(i == 0 ? Gold : Ember, power * (.59f + .36f * _flash));
                        Strip(root, tip, w * 2.4f, default, Ink(red, .36f * power), c, ModernBrush.Silk);
                        Strip(root, tip, w, default, c, Ink(Pearl, power), ModernBrush.Ribbon);
                        if (i == 0)
                        {
                            Glint(tip, .086f + .12f * _flash, c);
                        }
                        else
                        {
                            Glow(tip, .039f + .031f * _flash, c);
                        }
                    }
                }

                for (int i = 0; i < 46; i++)
                {
                    float t = Repeat(Sample(i) + _time * (.94f + .79f * Sample(i + 43)), 1);
                    float a = i * GoldenAngle;
                    Vector3 p = Radial(a) * (.35f + .39f * Sample(i + 17)) + Up * (.052f + t * t * 1.42f);
                    Color c = Ink(Color.Lerp(Gold, red, t), power * Sin(PI * t));
                    Stroke(p, p - Up * t * .36f, .012f, c, .01f);
                    Glow(p, .068f, c);
                }

                Spray(centre, Gold, _offset, 1.83f, 57, power);
                Glow(centre, .71f, Ink(Ember, .63f * power));
                _canvas.Light(centre, Ember, .81f * power, 1.69f);
            }

            private void ThunderWard(float power, float grow, bool wall)
            {
                Color violet = new(.63f, .28f, 1.78f);
                float r = (wall ? .6f : .88f) * (.36f + .64f * grow);
                for (int i = 0; i < 7; i++)
                {
                    float a = Turn * i / 7 + _time * .94f;
                    float arc = power * (.64f + .32f * Cos(12f * _time + i));
                    Vector3 p = Radial(a) * r + Up * .046f;
                    Vector3 end = wall ? p + Up * 1.27f : Radial(a + .93f) * r + Up * .39f;
                    Bolt(p, end, 79 * i, 16, .013f, .11f, violet, arc, false);
                    Glow(p, .28f, Ink(violet, power));
                }

                Card(Up * .034f, Vector3.right * r, Vector3.forward * r,
                    Ink(violet, power), ModernBrush.Seal, _time);
                _canvas.Light(Up * .38f, violet, .49f * power, 1.48f);
            }

            private void Possession(float power, float grow)
            {
                Color curse = new(1.43f, .07f, .61f);
                for (int i = 0; i < 20; i++)
                {
                    float t = Repeat(Sample(i) + .71f * _time, 1);
                    Vector3 p = Radial(i * GoldenAngle - t * 3.4f) * (1.06f - .84f * t);
                    Haze(p + Up * (.16f + .41f * t), .58f, .84f,
                        Ink(new Color(.092f, .014f, .16f), power * Sin(PI * t) * .73f), _time + i);
                }

                for (int i = 0; i < 4; i++)
                {
                    HealingCurrent(_time * -3 + i * PI * .5f, .93f - .42f * grow,
                        1.43f, Indigo, curse, power, true);
                }

                for (int i = 0; i < 46; i++)
                {
                    float t = Repeat(Sample(i + 79) + .83f * _time, 1);
                    Vector3 d = Radial(i * GoldenAngle + 2.8f * t);
                    Vector3 p = d * (1.06f - .86f * t) + Up * (.14f + .74f * t * t);
                    Color ink = Ink(i % 3 == 0 ? Ember : curse, power * Sin(PI * t));
                    Glow(p, .063f, ink);
                    Stroke(p, p + d * .091f - Up * .12f, .013f, ink, 0);
                }

                Glow(Up * .51f, .48f, Ink(curse, power * .66f));
                _canvas.Light(Up * .51f, curse, .67f * power, 1.37f);
            }

            private void GoldenGuard(float power, float grow)
            {
                float close = Ramp(_offset, -.29f, .34f);
                float radius = .82f - .31f * close;
                for (int i = 0; i < 8; i++)
                {
                    float a = Turn * i / 8 + _time * .61f;
                    Vector3 normal = Radial(a);
                    Vector3 tangent = Radial(a + PI * .5f);
                    Vector3 p = normal * radius + Up * (.19f + .42f * grow);
                    float strength = power * (.73f + .23f * Cos(3f * a));
                    Card(p, tangent * .26f, Up * .34f, Ink(Gold, strength), ModernBrush.Seal, a);
                    Card(p, tangent * .24f, Up * .32f, Ink(new Color(.85f, .44f, .07f), strength * .31f), ModernBrush.Mist);
                    Glow(p, .29f, Ink(Gold, strength * .47f));
                    Glint(p + Up * .31f, .094f, Ink(Pearl, strength));
                }

                for (int i = 0; i < 51; i++)
                {
                    float t = Repeat(Sample(i + 74) + .83f * _time, 1);
                    Vector3 p = Radial(i * GoldenAngle + t) * (radius + .19f * Sample(i + 7)) + Up * (.07f + .93f * t);
                    Color c = Ink(Gold, power * Sin(PI * t));
                    Glow(p, .048f, c);
                    Stroke(p, p - Up * .093f, .009f, c, 0);
                }

                Silk(2f * _time, .068f, radius * 1.39f, .24f, .19f, Gold, power, close);
                _canvas.Light(Up * .51f, Gold, .57f * power, 1.5f);
            }

            private void OrbitingCharm(float power, float grow, bool mirror)
            {
                Color tint = mirror ? Frost : Gold;
                for (int i = 0; i < 4; i++)
                {
                    float a = i * PI * .5f + _time * 2.41f;
                    float r = .91f - .39f * grow;
                    Silk(a, .17f, r, .7f, .26f, tint, power, grow);
                    Vector3 p = Radial(a) * r + Up * (.61f + .32f * Cos(a));
                    if (mirror)
                    {
                        Droplet(p, .052f, power);
                        Glow(p, .21f, Ink(Frost, power * .51f));
                        Ripple(p, .12f + .038f * Sin(a), .021f, Ink(Jade, power * .74f), 24);
                    }
                    else
                    {
                        Glint(p, .18f, Ink(tint, power));
                    }
                }

                HealingMotes(tint, mirror ? Jade : Pearl, power * .74f, grow, Ramp(_offset, 0, .87f), mirror);
                _canvas.Light(Up * .61f, tint, .5f * power, 1.46f);
            }

            public void Miasma(bool poison)
            {
                float power = _fade * Ramp(_windup, .04f, .65f) * Ramp(_offset, 1.27f, .18f);
                if (power < .001f)
                {
                    return;
                }
                if (_pal3A && _group is 535 or 575)
                {
                    Swarm(true, power);
                    if (_group == 535)
                    {
                        Lotus(Ember, Gold, power * .68f, _windup);
                    }
                    else
                    {
                        Spray(Up * .53f, Ember, _offset, 1.69f, 24, _fade);
                    }
                }
                else if (_pal3A ? _group is 100 or 109 or 256 or 149 : _group is 307 or 387 or 389 or 390)
                {
                    Brood(power);
                }
                else if (poison || Matches(363, 74) || _pal3A && _group == 76)
                {
                    PoisonWeather(power);
                }
                else
                {
                    Spectres(power);
                }
            }

            private void Swarm(bool petal, float power)
            {
                Color pigment = petal ? new Color(1.15f, .093f, .26f) : new Color(.041f, .022f, .084f);
                for (int i = 0; i < 81; i++)
                {
                    float u = Repeat(Sample(i) + _time * .64f, 1);
                    float a = i * GoldenAngle + u * 4.2f;
                    Vector3 p = Radial(a) * (.21f + (.71f - .57f * _windup) * Sample(i + 45));
                    p += Up * (.14f + .93f * (petal ? 1 - u : u));
                    Vector3 wing = _canvas.Right * (.048f * Cos(_time * (petal ? 3 : 22) + i));
                    Vector3 length = _canvas.Up * (petal ? .031f : .016f);
                    Color c = Ink(pigment, power * Sin(u * PI));
                    _canvas.Quad(p - wing, p - length, p + wing, p + length, c, c, c, c, ModernBrush.Solid);
                    Glow(p + length, .024f, Ink(petal ? Pearl : Gold, c.a));
                }
            }

            // A moving rim of grazing light frames the floor inscription.
            // The outer cone stays translucent so the exit remains readable.
            private void PortalRim(float breath, Color baseHue, Color crestHue)
            {
                int rays = _canvas.DetailCount(36);
                float rotation = .24f * _time;
                for (int i = 0; i < rays; i++)
                {
                    float a = i * Turn / rays + rotation;
                    Vector3 d = Radial(a);
                    Vector3 tangent = Vector3.Cross(Up, d);
                    float sweep = .5f + .5f * Cos(3 * a - 2.08f * _time);
                    float crest = .5f + .5f * Cos(7 * a + 1.67f * _time);
                    float h = .29f + .39f * sweep + .13f * crest;
                    Vector3 foot = d * .73f + Up * .035f;
                    Vector3 tip = foot + (Up + d * .43f) * h;
                    Color hue = Color.Lerp(baseHue, crestHue, sweep);
                    float strength = breath * (.13f + .23f * sweep + .13f * crest);
                    Strip(foot, tip, tangent * .125f, tangent * .24f,
                        Ink(hue, strength), Ink(hue, 0), ModernBrush.Ribbon);
                    if (i % 3 == 0)
                    {
                        Glow(foot, .21f, Ink(crestHue, strength));
                        Strip(foot, tip, tangent * .017f, tangent * .005f,
                            Ink(Pearl, strength * .77f), Ink(crestHue, 0), ModernBrush.Ribbon);
                    }
                }
            }

            public void Sanctuary(bool bridge, (Color32 Outer, Color32 Inner)? portalColors)
            {
                Color c = bridge ? Frost : Indigo;
                Color rim = new(1.45f, .29f, .047f);
                Color crest = Gold;
                Color highlight = Frost;
                if (!bridge && portalColors is { } cones)
                {
                    // Keep each transport's two native hues at the brightness of the luminous strokes.
                    rim = (Color)cones.Outer * 1.45f;
                    highlight = (Color)cones.Inner * 1.5f;
                    crest = Color.Lerp(rim, highlight, .32f);
                    c = Color.Lerp(rim, highlight, .56f);
                }
                float breath = (.74f + .18f * Sin(_time * 2.1f)) * _fade;
                for (int i = 0; i < 24; i++)
                {
                    float u = Repeat(_time * .34f + Sample(i), 1);
                    float a = GoldenAngle * i + .33f * _time;
                    Vector3 d = Radial(a);
                    Vector3 p = d * (.72f + .24f * Sample(i + 30)) + Up * (.027f + .16f * u);
                    Haze(p, .21f, .44f, Ink(c, .16f * Sin(u * PI) * _fade), _time * .38f + i);
                    Vector3 mote = p + Up * (u * (bridge ? .073f : .83f));
                    Glint(mote, .078f, Ink(Pearl, .71f * Sin(u * PI) * _fade));
                }

                Ripple(Up * .017f, .78f, .014f, Ink(c, .48f * breath));
                if (bridge)
                {
                    for (int i = 0; i < 2; i++)
                    {
                        float angle = .37f * _time + i * PI;
                        Vector3 centre = Radial(angle) * .39f + Up * .018f;
                        Glow(centre, .15f, Ink(i == 0 ? Pearl : Frost, .52f * breath));
                        Vector3 last = centre - Radial(angle) * .39f;
                        for (int j = 1; j <= 24; j++)
                        {
                            Vector3 p = centre - Radial(angle + PI * j / 24) * .39f;
                            Stroke(last, p, .013f, Ink(c, .54f * breath));
                            last = p;
                        }
                    }
                }
                else
                {
                    PortalRim(breath, rim, crest);
                    GroundInk(c, .87f, -.43f);
                    for (int i = 0; i < 3; i++)
                    {
                        float t = Repeat(.57f * _time + i / 3f, 1);
                        Vector3 cusp = Radial(i * Turn / 3 - 2.74f * t) * (.77f - .43f * t) + Up * (.06f + t * t);
                        Glint(cusp, .174f, Ink(highlight, breath * Sin(PI * t)));
                    }

                    Silk(_time * 1.42f, .02f, .81f, 1.31f, .23f, highlight, breath * .58f, 0);
                    Silk(PI + _time * 1.42f, .02f, .81f, 1.31f, .23f, c, breath, 0);
                }
            }
        }
    }
}
