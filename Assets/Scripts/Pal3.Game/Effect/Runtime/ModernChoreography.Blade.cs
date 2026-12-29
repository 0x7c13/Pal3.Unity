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
            public void Blade(bool ultimate)
            {
                if (_fade <= .001f)
                    return;
                if (!_pal3A && _group == 430)
                    StarfallCloud();
                if (_offset > (ultimate ? 3.3f : 1))
                {
                    return;
                }

                Vector3 cut = (_canvas.Right - .61f * _canvas.Up).normalized;
                Vector3 normal = (_canvas.Up + .61f * _canvas.Right).normalized;
                bool fiveSpirits = !_pal3A && _group == 437 && ultimate;
                Vector3 centre = Up * (fiveSpirits ? .32f : .57f);
                float power = _fade * Ramp(_windup, .04f, .63f);
                bool scarlet = Matches(448, 538);
                bool green = _group == 185;
                bool lunar = Matches(409, 92);
                bool barrage = Matches(382, 558) || _pal3A && _group == 557;
                bool divinity = Matches(396, 599);
                bool tiger = _pal3A && _group is 571 or 572;
                bool cross = Matches(411, 93);
                bool phantom = !_pal3A && _group is 388 or 438;
                Color tint = ultimate || divinity || tiger ? Gold : green ? Jade : scarlet ? Ember : phantom ? Indigo : Frost;
                float energy = power * Ramp(_offset, .74f, .12f);
                if (_pal3A && _group == 587)
                {
                    // The original callbacks place six successive columns, then
                    // the converging pillars. Leave their centres and timing intact.
                    float beat = Pulse(_time - Min(5, FloorToInt(_time * 5)) * .2f - .05f, .05f, .15f);
                    float ring = Ramp(_time, 0, 1.36f);
                    Ripple(Up * .052f, .19f + ring, .023f, Ink(Gold, beat * .67f), 32);
                    _canvas.Light(Up * .37f, Ember, .56f * beat, 1.45f);
                    power *= Ramp(_offset, -.95f, -.11f);
                    if (power < .001f)
                        return;
                }
                if (_pal3A && _group is 571 or 590)
                {
                    // Compress at the caster, then let the other group land the hit.
                    // The caster releases at 3 s, two seconds before the final impact.
                    float gather = tiger ? Ramp(_windup, .2f, 1) : Ramp(_time, .21f, 3);
                    float falloff = tiger ? Ramp(_offset, .16f, -.09f) : Ramp(_time, 3.32f, 2.96f);
                    if (falloff <= 0)
                        return;
                    int strands = tiger ? 3 : 5;
                    for (int i = 0; i < strands; i++)
                    {
                        float angle = Turn * i / strands + _time * 2.4f;
                        float radius = .57f - gather * .39f;
                        Color hue = tiger ? Gold : i % 2 == 0 ? Jade : Ember;
                        Silk(angle, .059f, radius, .63f, .18f, hue, power * falloff * .59f, _flash);
                    }
                    Glow(centre, .27f, Ink(Gold, power * gather * falloff * .83f));
                    return;
                }

                if (ultimate)
                {
                    if (fiveSpirits)
                    {
                        FiveSpiritSurge(centre, cut, normal);
                        SpiritVortex(centre, cut, normal, power);
                        Coda(centre, cut, normal);
                    }

                    for (int i = 0; i < 5; i++)
                    {
                        Color c = i switch
                        {
                            0 => Jade,
                            1 => Ember,
                            2 => Frost,
                            3 => Indigo,
                            _ => Gold
                        };
                        float gather = Ramp(_windup, .16f, .97f);
                        float split = Ramp(_offset, .045f, .83f);
                        float orbit = fiveSpirits ? .58f : .93f;
                        float distance = orbit * (1 - gather) + .39f * split;
                        float alpha = power * Ramp(_offset, .94f, .06f);
                        Vector3 last = default;
                        for (int j = 0; j <= 26; j++)
                        {
                            float u = j / 26f;
                            float a = Turn * i / 5 + 3.7f * _time + u * 2.7f;
                            Vector3 radial = Cos(a) * normal + Sin(a) * _canvas.Forward;
                            Vector3 p = centre + cut * ((u - .5f) * 2.12f) + radial * distance * (1 - .64f * u);
                            if (j > 0)
                            {
                                Stroke(last, p, .037f * u, Ink(c, alpha * u));
                                Stroke(last, p, .009f * u, Ink(Pearl, alpha * u * .71f));
                            }

                            last = p;
                        }

                        Glint(last, .149f, Ink(c, alpha));
                    }
                }
                else if (barrage || divinity)
                {
                    SwordRain(divinity, energy);
                }
                else if (!_pal3A && _group is >= 420 and <= 436)
                {
                    SwordWeave(energy);
                    return;
                }
                else if (lunar || green || scarlet)
                {
                    Crescent(centre, tint, energy, green, scarlet);
                }
                else
                {
                    MartialForms(centre, tint, energy);
                }

                if (!_drawSharedImpact)
                    return;

                bool triple = !_pal3A && _group == 388;
                float light = triple ? 0 : Pulse(_offset, .16f, .49f) * _fade;
                int strokes = lunar || barrage || divinity ? 0 : tiger || phantom ? 3 : cross ? 2 : 1;
                for (int i = 0; i < strokes; i++)
                {
                    float age = triple ? _offset - .3f * i : _offset;
                    float slash = triple ? Pulse(age, .092f, .28f) * _fade : light;
                    if (slash < .001f)
                        continue;

                    float traverse = Ramp(age, triple ? -.11f : -.18f, triple ? .043f : .077f);
                    float tail = Ramp(age, triple ? .018f : .047f, triple ? .28f : .49f);
                    light = Max(light, slash);
                    float offset = tiger || phantom ? (i - 1) * .22f : 0;
                    Vector3 origin = centre + normal * offset;
                    Vector3 direction = (cross || triple) && i == 1 ? normal : cut;
                    float length = tiger ? .87f : 1.47f;
                    Vector3 heel = origin + direction * ((2 * tail - 1) * length);
                    Vector3 tip = origin + direction * ((2 * traverse - 1) * length);
                    Vector3 side = Vector3.Cross(direction, _canvas.Forward);
                    Vector3 waist = Vector3.Lerp(heel, tip, .63f) + side * (.047f * (traverse - tail));
                    Vector3 edge = side * (.08f + .097f * _flash);
                    Color peak = Ink(tint, slash * .93f);
                    Color clear = Ink(tint, 0);
                    Strip(heel, waist, .01f * side, edge, clear, peak, ModernBrush.Silk);
                    Strip(waist, tip, edge, .004f * side, peak, clear, ModernBrush.Silk);
                    Stroke(waist, heel, .022f, Ink(Pearl, slash), .01f);
                    Stroke(waist, tip, .022f, Ink(Pearl, slash), .01f);
                    Glint(tip, .37f, Ink(Pearl, slash));
                }
                Glow(centre, .48f, Ink(Pearl, _flash * _fade));
                Spray(centre, tint, _offset, 2.37f, ultimate ? 64 : 28, _fade);
                _canvas.Light(centre, tint, light, 1.78f);
            }

            // The stage first fills with a rising blue tide. At the cut, a
            // second wave of coloured light breaks away on both sides of it.
            private void FiveSpiritSurge(Vector3 centre, Vector3 cut, Vector3 normal)
            {
                float tide = Pulse(_time - 2.44f, 1.67f, 3.28f) * _fade;
                if (tide > .001f)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        float t = Repeat(_time * .61f + i / 3f, 1);
                        Vector3 p = Up * (.026f + t * .49f);
                        float r = .56f + 1.06f * t;
                        float alpha = tide * Sin(PI * t);
                        Ripple(p, r, .077f, Ink(Frost, alpha * .51f));
                        Ripple(p, r - .077f, .009f, Ink(Pearl, alpha * .66f));
                        LowMist(p, r, r * .36f, Ink(Frost, alpha * .29f), i + _time);
                    }
                }

                float pulse = _fade * Pulse(_offset - .29f, 1.94f, 2.97f);
                if (pulse <= .001f)
                    return;
                int wisps = _canvas.DetailCount(30);
                // Keep the blade clear through impact, then let the two
                // banks of mist catch the light as the columns rise.
                float split = Ramp(_offset, -.29f, 1.37f);
                float veil = pulse * (.38f + .62f * Ramp(_offset, .09f, .71f));
                for (int i = 0; i < wisps; i++)
                {
                    float phase = Sample(i);
                    float t = Repeat(_time * .58f + phase, 1);
                    float d = i % 2 == 0 ? 1 : -1;
                    Vector3 p = centre + cut * ((Sample(i + 83) - .58f) * 2.4f);
                    p += normal * (d * (.30f + .49f * split) * (.63f + .49f * t));
                    Color hue = Color.Lerp(Indigo, ElementColor(i % 5), .72f);
                    float opacity = veil * Sin(PI * t);
                    p.y = Max(p.y, .095f);
                    LowMist(p, .29f + .19f * t, .31f, Ink(hue, opacity * .34f), i + _time);
                    Vector3 ray = normal * d * (.18f + phase * .81f);
                    Stroke(p, p + ray, .056f, Ink(hue, opacity * .51f), 0);
                    Stroke(p, p + ray, .005f, Ink(Pearl, opacity * .62f), 0);
                    Glint(p, .072f, Ink(hue, opacity));
                }

                float echo = _fade * Pulse(_offset - .79f, .62f, 2.30f);
                if (echo < .001f)
                    return;
                for (int i = 0; i < 5; i++)
                {
                    Vector3 p = Radial(i * Turn / 5 + _time * .43f) * (.35f + .45f * split) + Up * .07f;
                    Color hue = ElementColor(i);
                    Vector3 top = p + Up * (1.49f + .36f * Sample(i));
                    Strip(p, top, _canvas.Right * .16f, _canvas.Right * .038f,
                        Ink(hue, echo * .79f), Ink(hue, 0), ModernBrush.Ribbon);
                    FloorGlow(p, .50f, Ink(hue, echo * .61f));
                    Glint(p, .17f, Ink(hue, echo * .71f));
                }
            }

            // Five swept vanes accelerate around a dark eye. Collapse them
            // before the cut so the single white edge has room to read.
            private void SpiritVortex(Vector3 centre, Vector3 cut, Vector3 normal, float power)
            {
                float close = Ramp(_offset, -1.67f, -.11f);
                float build = power * Ramp(_windup, .06f, .46f);
                float veil = build * Ramp(_offset, -.032f, -.31f);
                float radius = (.46f - .14f * _windup) * (1 - .91f * close);
                if (veil > .001f)
                {
                    Card(centre, _canvas.Right * .84f, _canvas.Up * .67f,
                        Ink(new Color(.012f, .009f, .055f), .71f * veil), ModernBrush.Mist);
                    float turn = _time * 1.19f + 3.2f * close;
                    int steps = _canvas.DetailCount(22);
                    for (int i = 0; i < 5; i++)
                    {
                        Color hue = ElementColor(i);
                        float start = turn + i * Turn / 5;
                        float breath = Sin(start * 2 - _time * .83f);
                        float sweep = 1.78f + .22f * breath;
                        Vector3 last = default;
                        Vector3 width = default;
                        Color previous = default;
                        for (int j = 0; j <= steps; j++)
                        {
                            float u = j / (float)steps;
                            float angle = start - sweep * u;
                            Vector3 ray = cut * Cos(angle) + normal * (.72f * Sin(angle));
                            Vector3 p = centre + ray * (radius * (.32f + u * (1.39f + .18f * breath - .37f * close)));
                            float swell = Sin(PI * u);
                            Vector3 edge = ray * (radius * swell * (.17f + .36f * u));
                            Color color = Ink(Color.Lerp(Pearl, hue, Ramp(u, 0, .38f)), veil * swell * .87f);
                            if (j > 0)
                            {
                                Strip(last, p, width, edge, previous, color, ModernBrush.Silk);
                                Stroke(last - width * .37f, p - edge * .37f, .009f * (1 - .74f * close), color);
                            }
                            last = p;
                            width = edge;
                            previous = color;
                        }
                    }

                    int sparks = _canvas.DetailCount(45);
                    for (int i = 0; i < sparks; i++)
                    {
                        float age = Repeat(Sample(i) + _time * (.43f + .33f * Sample(i + 83)), 1);
                        float a = turn + i * GoldenAngle + age * .81f;
                        Vector3 ray = cut * Cos(a) + normal * (.72f * Sin(a));
                        Vector3 p = centre + ray * (radius * (.36f + 1.84f * (1 - age)));
                        Color light = Ink(ElementColor(i % 5), veil * Sin(PI * age));
                        Glow(p, .032f, light);
                        Stroke(p, p + ray * (.12f * age), .005f, light, 0);
                    }
                    Glow(centre, .32f, Ink(Indigo, veil * .71f));
                    Glint(centre, .17f + .27f * close, Ink(Pearl, veil * .84f));
                }

                // The split opens across the blade, then pulls away along it.
                float split = Ramp(_offset, -.07f, .53f);
                float impact = build * Pulse(_offset, .21f, .79f);
                if (impact <= .001f)
                    return;
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    Vector3 end = centre + cut * (sign * 1.29f);
                    Vector3 edge = normal * (sign * (.18f + split * .28f));
                    Color light = Ink(sign > 0 ? Frost : Gold, impact);
                    Strip(centre + edge * split, end, edge, edge * .03f, light, Ink(light, 0), ModernBrush.Silk);
                    Stroke(centre, end, .029f, Ink(Pearl, impact), .02f);
                }
            }

            // The final sword stroke leaves five fading bands of afterimage.
            // Ash follows their trajectories on the absolute cinematic clock.
            private void Coda(Vector3 origin, Vector3 cut, Vector3 normal)
            {
                if (_offset < 0)
                {
                    return;
                }

                float open = Ramp(_offset, 0, .8f);
                float fade = _fade * Ramp(_offset, 3.27f, .51f);
                int count = Max(1, _canvas.Targets.Length);
                for (int i = 0; i < count; i++)
                {
                    Vector3 centre = (_canvas.Targets.Length > 0 ? _canvas.Targets[i] : Vector3.zero) + origin;
                    for (int j = 0; j < 5; j++)
                    {
                        Color hue = j switch
                        {
                            0 => Jade,
                            1 => Frost,
                            2 => Pearl,
                            3 => Gold,
                            _ => Ember
                        };
                        Vector3 gap = normal * ((j - 2) * (.047f * open + .026f * _offset));
                        float opacity = .51f * fade * Ramp(_offset, 1.88f, .09f);
                        Vector3 edge = centre + gap;
                        Vector3 extent = cut * (.39f + .83f * open + .29f * Sin(j));
                        Stroke(edge, edge - extent, .023f, Ink(hue, opacity), .034f);
                        Stroke(edge, edge + extent, .023f, Ink(hue, opacity), .034f);
                        for (int k = 0; k < 10; k++)
                        {
                            int n = i * 99 + j * 10 + k;
                            float age = _offset / (1.09f + 2.17f * Sample(n));
                            if (age >= 1)
                            {
                                continue;
                            }

                            Vector3 drift = Radial(n * GoldenAngle) * (.26f + .74f * Sample(n + 37));
                            Vector3 p = edge + extent * (2 * Sample(n + 47) - 1) + drift * age;
                            p += Up * (age * (.46f + .62f * Sample(n + 60)));
                            float shimmer = .65f + .35f * Cos(_time * 6 + j);
                            float power = fade * Ramp(age, 0, .13f) * (1 - age) * shimmer;
                            Glint(p, .055f + .066f * Sample(n + 72), Ink(hue, power));
                        }
                    }
                }
            }

            private void Crescent(Vector3 centre, Color tint, float energy, bool dew, bool flame)
            {
                if (energy < .001f)
                    return;

                float turn = _time * 2.61f + 2.13f * Ramp(_offset, -.32f, .13f);
                float release = Ramp(_offset, -.09f, .46f);
                float radius = .48f + .28f * _windup + .36f * release;
                for (int layer = 0; layer < 2; layer++)
                {
                    Vector3 last = default;
                    Vector3 lastWidth = default;
                    Color previous = default;
                    float lastArc = 0;
                    for (int i = 0; i <= 32; i++)
                    {
                        float u = i / 32f;
                        float angle = turn + (layer == 0 ? 3.94f : 2.8f) * u + 2.91f * layer;
                        float arc = Max(0, Sin(u * PI)) * (.29f + u);
                        Vector3 d = Radial(angle);
                        Vector3 p = centre + d * radius * (.64f + .43f * u - .18f * layer);
                        p += Up * ((.29f - .43f * layer) * Cos(angle) + .37f * (u - .5f));
                        Vector3 w = (d + Up * .57f) * ((.22f - .096f * layer) * arc);
                        Color hue = Color.Lerp(tint, Pearl, .37f * u * u);
                        Color c = Ink(hue, energy * arc * (1.03f - .56f * layer));
                        if (i > 0)
                        {
                            Strip(last, p, lastWidth, w, previous, c, ModernBrush.Silk);
                            Vector3 a = last + lastWidth * .44f;
                            Vector3 b = p + w * .44f;
                            Vector3 side = Vector3.Cross(_canvas.Forward, b - a).normalized;
                            Vector3 start = side * (.038f * lastArc);
                            Vector3 end = side * (.038f * arc);
                            Strip(a, b, start, end, Ink(tint, previous.a * .81f), Ink(tint, c.a * .81f), ModernBrush.Ribbon);
                            Strip(a, b, start * .21f, end * .21f, Ink(Pearl, previous.a), Ink(Pearl, c.a), ModernBrush.Ribbon);
                        }

                        if (layer == 0 && i > 0 && i % 3 == 0)
                        {
                            Glow(p, .21f, Ink(tint, c.a * .24f));
                            if (flame)
                            {
                                Vector3 axis = Up * (.23f * arc);
                                Card(p + axis, _canvas.Right * .095f, axis, Ink(Ember, c.a), ModernBrush.Flame, _time + u);
                            }
                        }

                        last = p;
                        lastWidth = w;
                        previous = c;
                        lastArc = arc;
                    }
                }

                if (!dew)
                    return;

                // The red dew breaks away from the green blade on a tangent.
                Color ruby = new(1.85f, .018f, .081f);
                for (int i = 0; i < 27; i++)
                {
                    float age = Repeat(Sample(i + 49) + _time * 1.17f, 1);
                    float a = turn + 3.77f - age * (1.92f + Sample(i));
                    Vector3 p = centre + Radial(a) * (radius + age * (.11f + .36f * Sample(i + 95)));
                    p += Up * (.27f * Cos(a) + age * (1.07f * Sample(i + 173) - age));
                    float size = .006f + .019f * Sample(i + 237);
                    float alpha = energy * Sin(PI * age);
                    Glow(p, .094f, Ink(ruby, .46f * alpha));
                    Glow(p, size * 1.7f, Ink(ruby, alpha));
                    Stroke(p, p - Radial(a + PI * .5f) * size * 3.4f, size, Ink(ruby, alpha), .07f);
                    Glow(p + Up * size * .36f, size * .71f, Ink(Pearl, alpha));
                }
            }

            private void SwordRain(bool divinity, float energy)
            {
                if (energy <= .001f)
                {
                    return;
                }

                if (divinity)
                {
                    Card(Up * .042f, Vector3.right, Vector3.forward, Ink(Gold, energy), ModernBrush.Seal, _time);
                    Glow(Up * .23f, .72f, Ink(Gold, energy * _windup));
                }
                int count = divinity ? 1 : 16;
                for (int i = 0; i < count; i++)
                {
                    float angle = GoldenAngle * i + .62f * _time;
                    float delay = divinity ? 0 : Sample(i) * .39f;
                    float drop = Ramp(_offset, -.41f + delay, .01f + delay);
                    float distance = divinity ? 0 : (.42f + .47f * Sample(i)) * (1 - .57f * drop);
                    Vector3 radial = Radial(angle);
                    Vector3 tip = Up * (.045f + (1 - drop) * (.53f + .68f * Sample(i))) + radial * distance;
                    Vector3 axis = divinity ? Up * 1.43f : (.35f * radial + Up) * .55f;
                    Vector3 hilt = tip + axis;
                    Vector3 side = Vector3.Cross(axis, _canvas.Forward);
                    if (side.sqrMagnitude < .001f)
                    {
                        side = _canvas.Right;
                        axis = _canvas.Up * axis.magnitude;
                        hilt = tip + axis;
                    }

                    Vector3 w = side.normalized * (divinity ? .12f : .038f);
                    Color c = Ink(divinity ? Gold : Frost, energy);
                    Color edge = Ink(Pearl, energy);
                    _canvas.Quad(tip, tip, hilt + w, hilt, c, c, c, edge, ModernBrush.Solid);
                    _canvas.Quad(tip, tip, hilt, hilt - w, c, c, edge, Ink(Indigo, energy), ModernBrush.Solid);
                    Stroke(hilt - w * 2.7f, hilt + w * 2.7f, .024f, Ink(Gold, energy));
                    Stroke(hilt, hilt + axis * .23f, .017f, Ink(Gold, energy));
                    Stroke(tip, hilt, w.magnitude * 2.18f, Ink(c, energy * .43f));
                    Glint(tip, .18f, edge);
                    if (drop > .83f)
                    {
                        float wave = Ramp(_offset, delay - .02f, delay + .48f);
                        Ripple(tip, (divinity ? 1.28f : .27f) * wave, .023f, Ink(c, energy * Sin(PI * wave)), divinity ? 48 : 14);
                    }
                }
            }

            public void Collision()
            {
                float burst = Pulse(_offset, .08f, .31f) * _fade;
                Vector3 p = Up * .45f;
                for (int i = 0; i < 9; i++)
                {
                    float a = GoldenAngle * i;
                    Vector3 d = _canvas.Right * Cos(a) + _canvas.Up * Sin(a);
                    float r = .57f * Ramp(_offset, -.037f, .23f);
                    Stroke(p + d * r, p + d * (r + .49f * Sample(i)), .013f, Ink(Gold, burst), 0);
                }
                Glint(p, .64f, Ink(Gold, burst));
                Glint(p, .37f, Ink(Pearl, _flash * _fade));
                Spray(p, Gold, _offset, 2.38f, 29, _fade);
                _canvas.Light(p, Gold, .51f * burst, 1.08f);
            }

            public void Coins()
            {
                if (_fade <= .001f || _offset >= 1.1f)
                    return;

                bool silver = Matches(393, 197);
                bool offering = Matches(354, 203);
                bool fortune = !silver && !offering;
                Color tint = silver ? Frost : fortune ? new Color(1.52f, 1.18f, .23f) : Gold;
                if (fortune)
                {
                    GoldenWake(tint);
                }
                else if (silver)
                {
                    float ring = Ramp(_offset, -.09f, .61f);
                    float energy = _fade * Pulse(_offset, .51f, .61f);
                    Glow(Up * .48f, .78f, Ink(Frost, energy));
                    Ripple(Up * .063f, 1.67f * ring, .057f, Ink(Pearl, energy * Sin(PI * ring)));
                    for (int i = 0; i < 13; i++)
                    {
                        Vector3 p = Radial(i * GoldenAngle) * ring + Up * (.12f + ring * Sample(i));
                        Haze(p, .43f, 1.31f, Ink(Indigo, .41f * energy * ring), _time + i);
                    }
                }
                else
                {
                    float growth = Ramp(_windup, .07f, .77f);
                    Card(Up * .043f, Vector3.right * growth, Vector3.forward * growth,
                        Ink(Gold, growth * _fade * Ramp(_offset, .67f, .04f)), ModernBrush.Seal, _time);
                }

                int count = silver ? 17 : offering ? 7 : 11;
                for (int i = 0; i < count; i++)
                {
                    float phase = Sample(i);
                    float delay = .37f * phase;
                    float gather = Ramp(_windup, delay, 1);
                    float scatter = Max(_offset, 0);
                    float alpha = _fade * Ramp(_windup, delay, delay + .22f) * Ramp(scatter, .74f, .23f);
                    float angle = i * GoldenAngle + _time * 3.61f;
                    float radius = .27f + .52f * (offering ? gather : 1 - gather) + scatter * (1.27f + phase);
                    float height = .19f + Sample(i + 23) * .48f + .18f * Sin(angle) + scatter * (1.22f - scatter * 3.41f);
                    alpha *= Ramp(height, .045f, .14f);
                    if (alpha <= .001f)
                    {
                        continue;
                    }

                    Vector3 p = Up * height + Radial(angle) * radius;
                    Vector3 tangent = Radial(angle - PI * .5f);
                    Vector3 trail = tangent * (.19f + phase * .19f) - Up * scatter * .34f;
                    Stroke(p, p + trail, .047f, Ink(tint, alpha * .29f), 0);
                    Stroke(p, p + trail, .009f, Ink(tint, alpha * .87f), 0);
                    if (silver)
                    {
                        Glow(p, .18f, Ink(Frost, alpha));
                        Glint(p, .17f, Ink(Pearl, alpha));
                        continue;
                    }
                    float flip = _time * (4 + phase * 4) + i;
                    float size = (.029f + .029f * Sample(i + 48)) * Sqrt(alpha);
                    Glow(p, .12f, Ink(tint, alpha * .38f));
                    Coin(p, flip, size, alpha);
                }

                Spray(Up * .49f, tint, _offset, 2.22f, 51, _fade);
                _canvas.Light(Up * .53f, tint, (.23f * _windup + .62f * _flash) * _fade * Ramp(_offset, .74f, .23f), 1.57f);
            }

            // Coins spin out of a gold crescent, tumbling edge-on before
            // scattering into a shower of sunlit dust. Keep the floor clear.
            private void GoldenWake(Color gold)
            {
                float turn = 4.77f * _time;
                float charge = Ramp(_windup, 0, .29f) * Ramp(_offset, .31f, -.14f) * _fade;
                float radius = .91f - .47f * _windup;
                Color straw = new(1.71f, 1.56f, .67f);
                Silk(turn, .12f, radius, .54f, .18f, gold, charge, _flash);
                Silk(turn + PI, .08f, radius * .86f, .36f, .27f, straw, .68f * charge, _flash);
                Glow(Up * .33f, .7f, Ink(gold, .48f * charge));
                float wave = Ramp(_offset, -.23f, .65f);
                Ripple(Up * .054f, 1.29f * wave, .047f, Ink(straw, Sin(PI * wave) * _fade));
                int count = _canvas.DetailCount(43);
                for (int i = 0; i < count; i++)
                {
                    float age = (_offset + .41f - .48f * Sample(i)) / (1 + .16f * Sample(i + 167));
                    if (age <= 0 || age >= 1)
                        continue;
                    float alpha = _fade * Sin(PI * age);
                    Vector3 ray = Radial(i * GoldenAngle);
                    float height = (.36f + .84f * Sample(i + 24)) * 4 * age * (1 - age);
                    Vector3 foot = ray * (.13f + age * (.72f + .84f * Sample(i + 74))) + Up * .044f;
                    Vector3 p = foot + Up * height;
                    if (i % 3 == 0)
                    {
                        Coin(p, i + age * 11f, .047f + .026f * Sample(i + 31), alpha);
                        LowMist(foot + Up * .14f, .44f, .34f, Ink(gold, alpha * .26f), _time + i);
                    }
                    Vector3 tail = ray * .15f + Up * (.61f * (1 - 2 * age));
                    Stroke(p, p - tail, .023f, Ink(gold, alpha), 0);
                    Glint(p, .10f, Ink(straw, alpha * .91f));
                    FloorGlow(foot, .43f, Ink(gold, alpha * .31f));
                }
            }

            private const int CoinSegments = 16;
            private static readonly Vector3[] CoinCircle = UnitCircle(CoinSegments);

            // Shaded brass with a square aperture. Rotate the highlight
            // independently of the embossed lip as the coins tumble.
            private void Coin(Vector3 p, float flip, float size, float alpha)
            {
                if (alpha <= 0)
                    return;
                float roll = .41f * Sin(flip * .68f);
                float xRoll = Cos(roll);
                float yRoll = Sin(roll);
                float facing = Cos(flip);
                Vector3 right = _canvas.Right * xRoll + _canvas.Up * yRoll;
                Vector3 axis = (right * facing + _canvas.Forward * Sin(flip)) * size;
                Vector3 vertical = (_canvas.Up * xRoll - _canvas.Right * yRoll) * size;
                Color bronze = Ink(new Color(.43f, .145f, .019f), alpha);
                Color bevel = Ink(new Color(1.49f, .92f, .31f), alpha);
                Vector3 outer = default;
                Vector3 rim = default;
                Vector3 inner = default;
                Color previous = default;
                for (int i = 0; i <= CoinSegments; i++)
                {
                    float a = Turn * i / CoinSegments;
                    float x = CoinCircle[i].x;
                    float y = CoinCircle[i].z;
                    Vector3 edge = axis * x + vertical * y;
                    Vector3 hole = edge * (.24f / Max(Abs(x), Abs(y)));
                    float reflect = .5f + .5f * Cos(a - flip * 1.7f);
                    Color face = Color.Lerp(bronze, bevel, .12f + .88f * reflect * reflect);
                    Vector3 lip = p + edge * .86f;
                    if (i > 0)
                    {
                        _canvas.Quad(p + inner, p + hole, lip, rim, previous, face, face, previous, ModernBrush.Solid);
                        _canvas.Quad(rim, lip, p + edge, p + outer, bronze, bronze, bevel, bevel, ModernBrush.Solid);
                    }

                    previous = face;
                    rim = lip;
                    outer = edge;
                    inner = hole;
                }

                Glint(p + vertical * .76f, size * 2.64f, Ink(Pearl, alpha * Ramp(Abs(facing), .89f, 1)));
            }
        }
    }
}
