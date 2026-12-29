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
            public void Gale(bool snow)
            {
                bool single = Matches(336, 40);
                bool dust = Matches(337, 43);
                bool tempest = Matches(365, 44) || (!_pal3A && _group == 414);
                float gather = Ramp(_windup, 0, single ? .36f : .58f);
                float release = Ramp(_offset, -.12f, .67f);
                float power = gather * Ramp(_offset, .96f, .16f) * _fade;
                if (power > .001f)
                {
                    // Narrow funnel, low rolling dust front, or a storm covering
                    // the formation. At impact the foot opens and the crown shreds.
                    float cut = Pulse(_offset, .19f, .35f);
                    float foot = single ? .11f : dust ? .34f : .22f;
                    float rim = single ? .66f : dust ? 1.03f : tempest ? .72f : .92f;
                    float height = single ? 1.37f : dust ? .39f : tempest ? .81f : .92f;
                    float angle = _time * (single ? 6.9f : 4.7f) + 2.73f * release;
                    var wind = new Vortex(angle, foot + release * .39f,
                        rim * (.61f + .39f * gather + .29f * release), height * (.47f + .53f * gather));
                    Color tint = snow ? Frost : dust ? new Color(.34f, 1.06f, .79f) : single ? new Color(.55f, 1.17f, 1.05f) : Jade;
                    WindDust(wind, power, dust, snow);
                    if (tempest)
                    {
                        float gust = !_pal3A && _group == 365
                            ? Max(Pulse(_time - .8f, .14f, .28f), Pulse(_time - 1.9f, .14f, .28f))
                            : cut;
                        ShearWind(power, gust);
                        Ripple(Up * .057f, .72f + .38f * release, .035f, Ink(Pearl, power * gust * .74f));
                    }

                    int crests = tempest ? 3 : dust ? 6 : 8;
                    float brightness = tempest ? .36f : dust ? .61f : .84f;
                    for (int i = 0; i < crests; i++)
                    {
                        float phase = i * GoldenAngle + .28f * Sin(_time * 2.7f + i);
                        float start = Sample(i + 54) * .59f;
                        float span = Min(1 - start, .31f + .39f * Sample(i + 33));
                        if (i == 0)
                        {
                            start = 0;
                            span = 1;
                        }

                        WindCrest(wind, phase, start, span, tint, power * brightness * (i == 0 ? 1 : .69f), cut);
                    }

                    WindDebris(wind, power, snow, dust || tempest, tint);
                    Glow(Up * .11f, .58f, Ink(tint, power * (.31f + .32f * cut)));
                    _canvas.Light(Up * .38f, tint, power * (.2f + .47f * cut), 1.74f);
                }

                if (snow)
                    Spikes(true, true);
            }

            // All three layers share a bent axis. The inward pinch above the
            // root breaks up the otherwise rigid silhouette of a rotating cone.
            private readonly struct Vortex
            {
                private readonly float _angle;
                private readonly float _foot;
                private readonly float _rim;
                private readonly float _height;

                public Vortex(float angle, float foot, float rim, float height)
                {
                    _angle = angle;
                    _foot = foot;
                    _rim = rim;
                    _height = height;
                }

                public Vector3 SamplePoint(float u, float phase, float scale, out Vector3 normal)
                {
                    float theta = _angle + phase + 12.1f * u;
                    normal = Radial(theta);
                    float radius = Lerp(_foot, _rim, u * (.48f + .52f * u));
                    float swell = .047f * Sin(theta * 3 - _angle) + .083f * Sin(theta + 5 * u);
                    Vector3 axis = Radial(_angle * .39f + 4 * u) * (.19f * u);
                    return axis + Up * (.034f + _height * u) + normal * (radius * scale * (1 + swell));
                }
            }

            private void WindDust(Vortex wind, float power, bool dust, bool snow)
            {
                if (!_canvas.DrawsMist || power <= 0)
                    return;

                Color shade = dust ? new Color(.055f, .19f, .16f) : new Color(.031f, .132f, .19f);
                Color sun = snow ? Frost : dust ? new Color(.59f, .91f, .74f) : new Color(.39f, .74f, .75f);
                Card(.018f * Up, Vector3.right * .74f, Vector3.forward * .74f, Ink(shade, power * .77f), ModernBrush.Mist);
                for (int i = 0; i < 32; i++)
                {
                    float age = Repeat(Sample(i + 63) + _time * (.46f + .29f * Sample(i)), 1);
                    bool ground = i < 14;
                    float u = ground ? .16f * age : age;
                    float distance = ground ? 1.22f + 1.23f * age : .78f + .21f * Sample(i + 21);
                    Vector3 p = wind.SamplePoint(u, i * GoldenAngle - age * 9, distance, out Vector3 d);
                    float size = (.22f + .17f * Sample(i + 89)) * (ground ? 1 : .65f + u * .54f);
                    float alpha = power * Sin(PI * age);
                    float light = .44f + .32f * Vector3.Dot(d, _canvas.Right) + .23f * u;
                    if (dust && ground)
                    {
                        LowMist(p, size, size * .39f, Ink(new Color(.56f, .46f, .33f), .32f * alpha), _time + i);
                    }
                    else
                    {
                        Haze(p, size, ground ? .48f : .71f, Ink(Color.Lerp(shade, sun, light), .61f * alpha), _time * 1.54f + i);
                    }
                }
            }

            private void WindCrest(Vortex wind, float phase, float start, float span, Color tint, float power, float cut)
            {
                int steps = Max(1, CeilToInt(56 * span));
                float radius = 1 + .18f * Sin(phase);
                Vector3 last = default;
                Vector3 lastW = default;
                Color lastColor = default;
                for (int j = 0; j <= steps; j++)
                {
                    float t = j / (float)steps;
                    float u = start + span * t;
                    float shape = Sin(PI * t);
                    Vector3 p = wind.SamplePoint(u, phase, radius, out Vector3 n);
                    float wave = Sin(phase + 11 * u + _time * 3);
                    Vector3 w = (Up + n * (.61f + .44f * wave)) * (shape * (.054f + .076f * u + .045f * cut));
                    float light = .5f + .5f * Vector3.Dot(_canvas.Right, n);
                    Color c = Ink(Color.Lerp(tint, Pearl, .67f * light), power * shape * (.51f + cut * .32f + wave * .21f));
                    if (j > 0)
                    {
                        Strip(last, p, lastW, w, lastColor, c, ModernBrush.Silk);
                        Vector3 edge = .062f * w;
                        Vector3 prevEdge = .062f * lastW;
                        Strip(last + lastW, p + w, prevEdge, edge, lastColor, c, ModernBrush.Ribbon);
                    }

                    last = p;
                    lastW = w;
                    lastColor = c;
                }
            }

            // The great gale shears down through the formation. Anchor the
            // final pair to impact rather than to a repeating emission period.
            private void ShearWind(float power, float cut)
            {
                for (int i = 0; i < 7; i++)
                {
                    bool finisher = i < 2;
                    float age = finisher ? .64f + _offset * 1.74f : Repeat(_time * 1.42f + i * .2f, 1);
                    if (age <= 0 || age >= 1)
                        continue;

                    float side = i % 2 == 0 ? 1 : -1;
                    Vector3 across = side * _canvas.Right;
                    Vector3 point = finisher ? Vector3.zero : .59f * Radial(i * GoldenAngle);
                    float size = finisher ? 1.08f : .53f + .25f * Sample(22 + i);
                    float energy = power * Sin(PI * age) * (finisher ? 1 : .77f);
                    Vector3 last = default;
                    Vector3 lastW = default;
                    Color lastColor = default;
                    for (int j = 0; j <= 32; j++)
                    {
                        float u = j / 32f;
                        float path = age * 1.58f - u * .96f;
                        float shape = Sin(PI * u);
                        float x = 1.36f * path - .67f;
                        float height = .062f + 1.46f * (1 - path) * (1 - path);
                        Vector3 p = point + size * (across * x + Up * height + .19f * Radial(i + path * PI));
                        Vector3 w = (across * (1 - path) + Up * .52f) * (shape * size * (.18f + .053f * cut));
                        Color c = Ink(Color.Lerp(Pearl, Jade, u), energy * shape * Ramp(height, 2, .79f));
                        if (j > 0)
                        {
                            Strip(last, p, lastW, w, lastColor, c, ModernBrush.Silk);
                            Strip(last - lastW, p - w, lastW * .11f, w * .11f, lastColor, c, ModernBrush.Ribbon);
                        }

                        last = p;
                        lastW = w;
                        lastColor = c;
                    }
                }
            }

            private void WindDebris(Vortex wind, float power, bool snow, bool leaves, Color tint)
            {
                for (int i = 0; i < 68; i++)
                {
                    float t = Repeat(_time * (.61f + .87f * Sample(i)) + Sample(i + 101), 1);
                    float alpha = Sin(PI * t) * power;
                    if (snow && i % 3 != 0)
                    {
                        Vector3 flake = Radial(i * GoldenAngle) + _canvas.Right * (2 * t - 1) + Up * (1.41f - t);
                        Stroke(flake, flake - (_canvas.Right - Up * .42f) * .123f, .008f, Ink(Pearl, alpha), .1f);
                        Glow(flake, .043f, Ink(Frost, alpha));
                        continue;
                    }

                    Vector3 p = wind.SamplePoint(t, i * GoldenAngle - t * 9.4f, 1 + Sample(i + 47), out Vector3 d);
                    Vector3 forward = Vector3.Cross(d, Up) + Up * .21f;
                    if (leaves && i % 3 == 0)
                    {
                        Vector3 spine = forward * (.022f + .033f * Sample(i + 57));
                        Vector3 side = (Up * Cos(t * 17) + d * Sin(t * 17)) * .019f;
                        Color top = Ink(Color.Lerp(Jade, Pearl, .37f), alpha);
                        Color bottom = Ink(new Color(.055f, .32f, .16f), alpha);
                        Color vein = Color.Lerp(top, bottom, .43f);
                        _canvas.Quad(p - spine, p + side, p + spine, p - side, vein, top, vein, bottom, ModernBrush.Solid);
                        continue;
                    }

                    Color c = Ink(Color.Lerp(tint, Pearl, Sample(i + 61)), alpha);
                    Stroke(p, p - forward * (.034f + .13f * Sample(i + 19)), .008f, c, .05f);
                    Glow(p, .015f + .018f * Sample(i + 11), c);
                }
            }

            // A rolled silk edge crossing the view produces a travelling specular
            // accent while the broad translucent face keeps the centre clear.
            private void Silk(float angle, float h, float radius, float lift, float slope,
                Color color, float power, float cut)
            {
                if (power < .001f)
                {
                    return;
                }

                Vector3 last = default;
                Vector3 lastW = default;
                Color lastColor = default;
                for (int j = 0; j <= 40; j++)
                {
                    float u = j / 40f;
                    float shape = Sin(PI * u);
                    float a = angle + u * 4.32f;
                    float twist = 4.15f * u + angle * .44f;
                    Vector3 d = Radial(a);
                    float y = h + u * lift + slope * Sin(a);
                    Vector3 p = d * (radius * (.56f + u * .57f)) + Up * Max(.028f, y);
                    Vector3 w = (Up * Cos(twist) + d * Sin(twist)) * (shape * (.086f + .069f * cut));
                    Color c = Ink(Color.Lerp(color, Pearl, .61f * Abs(Cos(twist))), power * shape * (.39f + .36f * cut));
                    if (j > 0)
                    {
                        Strip(last, p, lastW, w, lastColor, c, ModernBrush.Silk);
                        Strip(last + lastW, p + w, lastW * .1f, w * .1f, lastColor, c, ModernBrush.Ribbon);
                    }

                    last = p;
                    lastW = w;
                    lastColor = c;
                }
            }

            public void Tide()
            {
                bool rain = Matches(374, 58);
                float surge = Pulse(_offset, .45f, .68f);
                float power = Ramp(_windup, .02f, .63f) * Ramp(_offset, 1, .13f) * _fade;
                float r = .39f + .36f * _windup;

                Color pool = new(.067f, .49f, 1.24f);
                Card(Up * .018f, Vector3.right * 1.13f, Vector3.forward * 1.13f,
                    Ink(pool, power * (.54f + .29f * surge)), ModernBrush.Fissure, _time * 4);
                for (int i = 0; i < 3; i++)
                {
                    Silk(i * Turn / 3 + _time * 2.5f, .06f, r, .26f + .58f * surge, .1f, Frost, power * .53f, surge);
                }

                if (power < .001f)
                    return;

                // Raindrops leave lingering ripples. The cold front arrives
                // behind the rain and flash-freezes the original victim.
                for (int i = 0; i < (rain ? 121 : 77); i++)
                {
                    float t = Repeat(Sample(i + 12) + _time * (rain ? 1.34f : .92f), 1);
                    Vector3 d = Radial(i * GoldenAngle);
                    Vector3 ground = d * (.11f + .83f * Sample(i));
                    float alpha = power * Sin(t * PI);
                    if (rain)
                    {
                        if (t >= .69f)
                        {
                            float age = (t - .69f) / .31f;
                            if (i % 3 == 0)
                                Ripple(ground + Up * .027f, .026f + .16f * age, .012f, Ink(Frost, power * (1 - age)), 14);
                            continue;
                        }

                        Vector3 stream = Up - _canvas.Right * .14f;
                        Vector3 tip = ground + stream * ((.69f - t) * 2.47f);
                        Stroke(tip, tip + stream * (.14f + Sample(i + 41) * .33f), .006f, Ink(Frost, alpha * .84f), .06f);
                        Droplet(tip, .009f + .016f * Sample(i + 22), alpha);
                    }
                    else
                    {
                        float h = 4 * t * (1 - t) * (.21f + .74f * Sample(i + 72));
                        Droplet(Up * h + ground * t, .019f + .018f * Sample(i + 22), alpha);
                    }
                }

                if (rain)
                {
                    float freeze = Pulse(_offset - .19f, .32f, .63f) * _fade;
                    for (int i = 0; i < 18; i++)
                    {
                        Vector3 d = Radial(i * GoldenAngle + _time * .71f);
                        float age = Repeat(.64f * _time + Sample(i), 1);
                        Haze(d * (.41f + .47f * age) + Up * (.12f + .26f * age), .39f, .84f,
                            Ink(new Color(.21f, .59f, .87f), .31f * Sin(PI * age) * power), _time + i);
                        if (i < 7 && freeze > .01f)
                        {
                            float height = (.43f + .63f * Sample(i + 4)) * freeze;
                            Stone(d * .27f + Up * height * .39f, Up + .19f * d, .17f * freeze, height, true, freeze, i);
                        }
                    }

                    Spray(Up * .59f, Frost, _offset - .28f, 1.32f, 46, _fade);
                }

                _canvas.Light(Up * .38f, Frost, power * (.35f + .44f * surge), 1.74f);
            }

            private void Droplet(Vector3 p, float radius, float alpha)
            {
                Vector3 right = _canvas.Right * radius;
                Vector3 up = _canvas.Up * radius;
                Card(p, right, up * 1.24f, Ink(new Color(.02f, .11f, .32f), alpha), ModernBrush.Mist);
                Glow(p + up * .45f - right * .29f, .75f * radius, Ink(Pearl, alpha));
                Glow(p - up * .58f, radius, Ink(Frost, alpha));
            }

            // T051 starts a new stone every 50 ms. PAL3 has two at 100 ms.
            // The four wd223 contacts precede the single battle work marker.
            private void Rockfall()
            {
                // The four rock impacts start slightly later in the expansion.
                float flight = _pal3A ? .28f : .24f;
                float flash = 0;
                for (int i = 0; i < (_pal3A ? 7 : 8); i++)
                {
                    float age = _time - (i == 7 ? .1f : .05f * i);
                    if (age < 0 || age > .9f)
                        continue;

                    float contact = age - flight;
                    float fall = Min(age / flight, 1);
                    Vector3 radial = Radial(i * GoldenAngle);
                    Vector3 point = radial * (i == 0 ? 0 : .32f + .35f * Sample(i + 41));
                    float size = .105f + .082f * Sample(i + 25);
                    float opacity = Ramp(age, 0, .041f) * Ramp(contact, .12f, .01f);
                    if (opacity > 0)
                    {
                        Vector3 centre = point + Up * (size + (1 - fall * fall) * (1.64f + .49f * Sample(i)));
                        Vector3 axis = Up + radial * Sin(age * 13 + i) * .71f;
                        Stroke(centre, centre + Up * (.21f + .37f * fall), size * .61f, Ink(Gold, opacity * .51f), 0);
                        Stone(centre, axis, size, size * 1.16f, false, opacity, i);
                    }

                    if (contact < 0)
                        continue;

                    float burst = Pulse(contact, .02f, .16f) * (i % 2 == 0 ? 1 : .54f);
                    flash = Max(flash, burst);
                    FloorGlow(point + Up * .041f, .47f, Ink(Gold, burst * .84f));
                    Glint(point + Up * .095f, .32f, Ink(Pearl, burst));
                    LowMist(point + radial * (.37f * contact) + Up * (.06f + .24f * contact),
                        .17f + .63f * contact, .14f + .36f * contact,
                        Ink(new Color(.63f, .43f, .24f), .75f * Ramp(contact, .69f, .08f)), _time + i);

                    for (int j = 0; j < 4; j++)
                    {
                        int key = 4 * i + j;
                        float t = contact / (.25f + .38f * Sample(key + 89));
                        if (t >= 1)
                            continue;

                        Vector3 d = Radial(key * GoldenAngle);
                        Vector3 chip = point + d * (.06f + .52f * t) + Up * (t * (1 - t) * (.65f + Sample(key)));
                        Stone(chip, Up + d * Sin(9 * t), .027f, .038f, false, Ramp(t, 1, .61f), key);
                    }
                }

                Spray(Up * .13f, Gold, _time - flight - .27f, 1.47f, 19, _fade);
                _canvas.Light(Up * .37f, Gold, .59f * flash, 1.58f);
            }

            public void Spikes(bool ice, bool snow = false, bool ritual = false)
            {
                bool crush = !ice && Matches(377, 65);
                if (!ice && (Matches(478, 61) || Matches(479, 62)))
                {
                    Rockfall();
                    return;
                }

                bool lance = Matches(375, 84);
                bool earth = Matches(376, 60);
                Color light = ice ? Frost : Gold;
                bool cluster = Matches(373, 55);
                float grow = cluster ? Ramp(_time, .05f, .49f) : Ramp(_windup, .32f, .94f);
                float settle = Ramp(_offset, .19f, .83f);
                float power = (crush ? Ramp(_time, 0, .18f) : Ramp(_windup, .025f, .43f)) * _fade;
                float pulse = Pulse(_offset, .44f, .68f);
                float crackRadius = .4f + .79f * grow + .31f * settle;
                Card(Up * .028f, Vector3.right * crackRadius, Vector3.forward * crackRadius,
                    Ink(light, power * (.46f + .48f * pulse) * (1 - settle)), ModernBrush.Fissure, _time);
                Glow(Up * .18f, .67f + .28f * grow, Ink(light, power * (.27f + .37f * pulse) * (1 - settle)));
                if (crush)
                {
                    float drop = Ramp(_time, .07f, .43f);
                    float fall = 1.85f * (1 - drop * drop);
                    float opacity = power * Ramp(_time, 1.81f, .93f);
                    Mountain(fall * .57f, Ramp(_time, 0, .22f) * Ramp(_time, 2.12f, 1.14f), opacity);
                    MountainFront(power, fall * .57f);
                }

                int count = snow || ritual ? 7 : crush ? 0 : cluster ? 9 : 11;
                System.Span<int> order = stackalloc int[count];
                System.Span<float> depths = stackalloc float[count];
                System.Span<Vector3> positions = stackalloc Vector3[count];
                for (int i = 0; i < count; i++)
                {
                    float radius = cluster ? .13f + .22f * Sample(i) : .29f + Sample(i + 6) * .44f;
                    if (ritual)
                        radius *= .69f;

                    Vector3 p = Radial(i * GoldenAngle) * radius;
                    if (lance)
                        p = i == 0 ? Vector3.zero : Radial(Turn * i / (count - 1)) * .49f;

                    positions[i] = p;
                    QueueDepth(order, depths, i, p);
                }

                for (int k = 0; k < count; k++)
                {
                    int i = order[k];
                    Vector3 p = positions[i];
                    Vector3 outward = p.normalized;
                    if (cluster)
                    {
                        float descent = _time - Sample(i) * .13f;
                        float fall = Ramp(descent, .02f, .48f);
                        float length = .22f + .21f * Sample(i + 57);
                        Vector3 centre = p + Up * (length + 1.92f * (1 - fall * fall) - .48f * settle);
                        Stone(centre, -Up - outward * .24f, .111f, length, true, power * (1 - settle), i);
                        FloorGlow(p + Up * .035f, .39f, Ink(Frost, power * Pulse(descent - .48f, .09f, .41f)));
                        continue;
                    }

                    float size;
                    if (lance)
                        size = (i == 0 ? 1.28f : .69f + .31f * Sample(i)) * Ramp(_time, .5f + .045f * (i % 3), 1.07f);
                    else if (earth)
                        size = (.37f + .56f * Sample(i + 57)) * Ramp(_time - .14f * (i % 3), .45f, .7f);
                    else
                        size = (.29f + Sample(i + 57) * .81f) * Ramp(grow, .56f * Sample(i), 1);

                    if (size < .0001f)
                        continue;

                    if (ritual)
                    {
                        Vector3 lift = Up * (.13f + .16f * Sin(PI * grow) + .069f * Sin(_time * 4 + i));
                        Stone(p + lift, Up + outward * grow, .089f * size, .13f * size, false, power * (1 - settle), i);
                        continue;
                    }

                    float alpha = power * (1 - settle);
                    float lean = .18f + .39f * Sample(i + 78);
                    Vector3 dir = (Up + outward * lean).normalized;
                    if (size > .02f)
                    {
                        Vector3 centre = p + dir * (size * (.31f - .89f * settle));
                        Stone(centre, dir, Min(ice ? .146f : .196f, size * .34f), size * .76f, ice, alpha, i);
                        Glow(p + Up * .081f, .25f, Ink(light, alpha * grow * .48f));
                    }
                }

                Fracture(ice, power, settle);
                Spray(Up * .23f, light, _offset, 2.2f, 44, _fade);
                _canvas.Light(Up * .48f, light, power * (.39f * (1 - settle) + .52f * _flash), 1.76f);
            }

            // Air leaks past the suspended rim. At contact a broken gold lip
            // runs ahead of the much slower billows of dislodged loess.
            private void MountainFront(float power, float altitude)
            {
                float draw = power * Ramp(_time, .02f, .18f) * Ramp(altitude, 0, .43f);
                float burst = power * Pulse(_time - .45f, .13f, .51f);
                float roll = power * Pulse(_time - .62f, .23f, .81f);
                if (draw + burst + roll < .001f)
                    return;

                float advance = Clamp01((_time - .39f) / .62f);
                float front = .89f + 1.31f * advance * (2 - advance);
                float age = Ramp(_time, .41f, 1.43f);
                int count = _canvas.DetailCount(39);
                for (int i = 0; i < count; i++)
                {
                    Vector3 d = Radial(i * GoldenAngle);
                    float seed = Sample(76 + i);
                    if (draw > .001f)
                    {
                        float t = Repeat(_time * 1.39f + seed, 1);
                        Vector3 p = d * (.87f + .36f * Sample(49 + i)) + Up * (altitude * (1 - t));
                        Stroke(p, p + Up * (.23f * altitude * t), .009f, Ink(Gold, draw * Sin(PI * t) * .83f), 0);
                    }

                    if (burst + roll < .001f)
                        continue;

                    Vector3 tangent = Vector3.Cross(d, Up);
                    Vector3 edge = d * (front + .13f * seed) + Up * .052f;
                    float reach = .17f + seed * .29f;
                    Color rim = Ink(Color.Lerp(Gold, Pearl, .36f), burst * (.31f + .53f * seed));
                    Stroke(edge, edge + tangent * reach, .021f, rim, .02f);
                    Stroke(edge, edge - d * (.16f + reach), .033f, Ink(Gold, burst * seed * .66f), 0);
                    Vector3 dust = edge - d * (.39f * advance) + Up * (.29f * age * seed);
                    Color shade = Color.Lerp(new Color(.32f, .15f, .054f), new Color(.91f, .69f, .39f), seed);
                    Haze(dust, .32f + .29f * age, .36f + .29f * seed, Ink(shade, roll * .69f), i + age * 1.84f);
                }
            }

            // The cracks open at the strike and race outwards. Each slab
            // tips away from the crater as its own fracture reaches it.
            private void StarQuake(float burn)
            {
                float collapse = Ramp(_windup, .37f, 1);
                float radius = 1.34f - .94f * collapse;
                float heat = burn * Ramp(_offset, .04f, -.12f);
                Card(.019f * Up, Vector3.right * radius, Vector3.forward * radius,
                    Ink(Ember, heat * .88f), ModernBrush.Fissure, _time);
                Glow(.04f * Up, radius * 1.32f, Ink(Ember, heat * .72f));
                if (_offset < -.04f || _offset > 1.21f)
                    return;

                for (int i = 0; i < 8; i++)
                {
                    float seed = Sample(i + 81);
                    Vector3 d = Radial(Turn * i / 8 + .29f * seed);
                    Vector3 tangent = Vector3.Cross(d, Up);
                    float age = _offset + .04f - .08f * seed;
                    float reach = 1.42f + .57f * Sample(i + 46);
                    Vector3 last = Up * .035f + d * .21f;
                    for (int j = 1; j <= 6; j++)
                    {
                        float u = j / 6f;
                        float t = age - u * .32f;
                        if (t <= 0)
                            break;

                        float skew = .34f * (Sample(i * 7 + j) - .5f);
                        Vector3 tip = Up * .035f + d * (.21f + reach * u) + tangent * skew;
                        Vector3 p = Vector3.Lerp(last, tip, Clamp01(t * 18.75f));
                        float glow = _fade * Ramp(t, .74f, 0) * (1 - .44f * u);
                        Stroke(last, p, .072f, Ink(Ember, glow * .56f), .54f);
                        Stroke(last, p, .019f, Ink(Gold, glow), .41f);
                        last = p;
                    }

                    float heave = Pulse(age - .28f, .19f, .64f);
                    if (heave < .001f)
                        continue;

                    float lift = (.36f + .43f * seed) * heave;
                    Vector3 shelf = d * (.28f * reach + .23f + .18f * heave);
                    Stone(shelf + Up * (.39f * lift), Up + d * (.33f + .71f * heave),
                        .14f + .09f * seed, lift, false, heave * _fade, i);
                    Haze(shelf + d * .21f + Up * (.21f * heave), .48f, .64f,
                        Ink(new Color(.39f, .15f, .069f), heave * _fade * .56f), i + age);
                }
            }

            // The shockwave outruns the heavier chips. Leave the mist to
            // settle after the last shard has dropped below ground.
            private void Fracture(bool ice, float power, float settle)
            {
                Color dust = ice ? new Color(.41f, .67f, 1.15f) : new Color(.71f, .44f, .21f);
                float swell = Ramp(_offset, -.19f, .61f);
                float force = Pulse(_offset - .12f, .51f, .92f);
                int clouds = _canvas.DetailCount(24);
                int fragments = _canvas.DetailCount(45);
                for (int i = 0; i < fragments; i++)
                {
                    Vector3 d = Radial(i * GoldenAngle);
                    if (i < clouds)
                    {
                        float age = Repeat(Sample(i + 103) + .56f * _time, 1);
                        float a = power * Sin(PI * age);
                        Vector3 p = d * (.24f + .43f * age + .57f * swell) + Up * (.054f + .32f * age);
                        Haze(p, .31f + .16f * age, .49f + .39f * Sample(i), Ink(dust, a * (.18f + .25f * force)), _time + i);
                    }

                    float t = (_offset + .14f - Sample(i + 52) * .24f) / (.43f + .57f * Sample(i));
                    if (t < 0 || t > 1)
                        continue;
                    Vector3 chip = d * (.19f + (.31f + .89f * Sample(i + 24)) * t);
                    chip.y = 4 * t * (1 - t) * (.18f + .83f * Sample(i + 34));
                    Vector3 spin = Up * Cos(9 * t + i) + d * Sin(9 * t + i);
                    float width = .012f + .041f * Sample(i + 65);
                    float alpha = power * Sin(PI * t);
                    Stone(chip, spin, width, width * (ice ? 2.06f : 1.19f), ice, alpha, i);
                    Glow(chip, width * 1.58f, Ink(ice ? Frost : Gold, alpha * (1 - settle) * .55f));
                }
            }

            // Broad base, steep shoulders and offset summit. Ridges break the
            // silhouette and mineral veins follow the descending rock strata.
            private void Mountain(float altitude, float growth, float opacity)
            {
                if (opacity < .001f)
                {
                    return;
                }

                const int Slices = 20;
                Vector3 axis = _canvas.Right;
                // Positive sine points away from the camera. Emit the far
                // half first so the near face stays visible during the fade.
                Vector3 view = Vector3.Cross(axis, Up);
                Vector3 ground = Up * (altitude + .015f);
                Vector3 summit = ground + (Up * 1.56f - axis * .23f) * growth;
                float hover = Ramp(altitude, .02f, .83f);
                // A low cloud bank reveals the silhouette while it is suspended.
                Glow(ground + Up * .65f, 1.97f, Ink(new Color(.24f, .53f, .45f), opacity * .49f));
                Card(Up * .041f, Vector3.right * 1.74f, Vector3.forward * 1.74f,
                    Ink(Gold, hover * opacity * .64f), ModernBrush.Seal, _time * .37f);
                Vector3 root = ground - Up * (.42f * growth);
                for (int i = 0; i < 4; i++)
                {
                    float x = i % 2 == 0 ? -1 : 1;
                    Vector3 peak = ground + (axis * (x * (.58f + .17f * i)) + view * .22f + Up * .45f) * growth;
                    Stone(peak, Up + axis * (x * .19f), .33f * growth,
                        (i == 0 ? .68f : i == 1 ? .89f : .46f) * growth, false, opacity, i);
                }
                for (int i = 0; i < Slices; i++)
                {
                    float a = Turn * i / Slices;
                    float b = Turn * (i + 1) / Slices;
                    Vector3 d = axis * Cos(a) + view * Sin(a);
                    Vector3 e = axis * Cos(b) + view * Sin(b);
                    Vector3 foot = ground + (d * (.95f + .34f * Sample(i)) + Up * (.23f * Sample(i + 73) - .16f)) * growth;
                    Vector3 next = ground + (e * (.95f + .34f * Sample((i + 1) % Slices)) + Up * (.23f * Sample((i + 1) % Slices + 73) - .16f)) * growth;
                    Vector3 ledge = Vector3.Lerp(foot, summit, .31f + .45f * Sample(i + 31)) + growth * d * .11f;
                    Vector3 end = Vector3.Lerp(next, summit, .31f + .45f * Sample((i + 1) % Slices + 31)) + growth * e * .11f;
                    float light = (.42f - .24f * Cos(a)) * (.64f + Sample(i + 61));
                    Color shade = Ink(new Color(.085f, .047f, .041f), opacity);
                    Color stone = Ink(Color.Lerp(shade, new Color(.46f, .34f, .215f), light), opacity);
                    Color cap = Ink(Color.Lerp(stone, new Color(.21f, .41f, .236f), .84f), opacity);
                    Color moss = Ink(Color.Lerp(shade, cap, .34f + .54f * Sample(i + 51)), opacity);
                    _canvas.Quad(root, root, next, foot, shade, shade, stone, shade, ModernBrush.Mineral);
                    _canvas.Quad(foot, next, end, ledge, shade, stone, cap, stone, ModernBrush.Mineral);
                    Vector3 spur = (ledge + end) * .5f + growth * (.16f * d + Up * (.08f + .37f * Sample(i + 116)));
                    _canvas.Quad(ledge, end, spur, spur, stone, moss, cap, cap, ModernBrush.Mineral);
                    _canvas.Quad(ledge, spur, summit, summit, moss, cap, moss, moss, ModernBrush.Mineral);
                    _canvas.Quad(spur, end, summit, summit, cap, moss, cap, cap, ModernBrush.Mineral);
                    Stroke(foot, ledge, .013f, Ink(Gold, opacity * _flash * .8f), .16f);
                    Stroke(ledge, summit, .005f, Ink(Gold, opacity * .27f), .03f);
                }

                int motes = _canvas.DetailCount(19);
                for (int i = 0; i < motes; i++)
                {
                    Vector3 d = Radial(i * GoldenAngle + _time * .46f);
                    float age = Repeat(Sample(i + 22) + _time * .62f, 1);
                    Vector3 shelf = ground + d * growth * (.78f + .49f * age);
                    Vector3 mist = shelf + Up * (.04f + .57f * Sample(i + 47));
                    Color cloud = Color.Lerp(new Color(.36f, .53f, .51f), new Color(.86f, .62f, .29f), _flash);
                    float strength = opacity * Sin(PI * age);
                    Haze(mist, .61f, .38f, Ink(cloud, .54f * strength), i + _time * .8f);
                    Vector3 grit = shelf + Up * (.17f - .54f * age);
                    Stone(grit, Up + d, .047f, .076f, false, strength * hover, i);
                    Glow(grit + Up * .097f, .072f, Ink(Gold, strength * hover * .64f));
                }
            }

            // Build two rings and a cap. Traverse the back facets first so the
            // front bevels survive the transparent pass without depth writes.
            private void Stone(Vector3 p, Vector3 axis, float radius, float height, bool ice, float opacity, int seed = 0)
            {
                if (opacity < .001f)
                {
                    return;
                }

                axis.Normalize();
                Vector3 side = Vector3.Cross(axis, _canvas.Forward);
                side = side.sqrMagnitude < .00001f ? _canvas.Right : side.normalized;
                Vector3 front = Vector3.Cross(axis, side).normalized;
                ModernBrush face = ice ? ModernBrush.Solid : ModernBrush.Mineral;
                Color shade = ice ? new Color(.013f, .085f, .38f) : new Color(.074f, .036f, .017f);
                Color lit = ice ? Frost : new Color(.68f, .41f, .21f);
                Vector3 basePoint = p - axis * (.69f * height);
                Vector3 apex = p + axis * height + side * (radius * (Sample(seed + 217) - .5f));
                bool chip = radius < .064f;
                float bevel = chip || height < radius * 1.54f ? .59f : ice ? .024f : .18f;
                Color glow = ice ? Pearl : Gold;
                for (int j = 0; j < 6; j++)
                {
                    int i = j switch
                    {
                        0 => 1,
                        1 => 0,
                        4 => 5,
                        5 => 4,
                        _ => j
                    };
                    // First three wedges have negative dot with front.
                    float a = i * Turn / 6 - PI;
                    float b = a + Turn / 6;
                    int k = 11 * seed + i;
                    int m = 11 * seed + (i + 1) % 6;
                    Vector3 r0 = (front * Sin(a) + side * Cos(a)) * (radius * (.68f + .53f * Sample(k)));
                    Vector3 r1 = (front * Sin(b) + side * Cos(b)) * (radius * (.68f + .53f * Sample(m)));
                    Vector3 q0 = p + r0 + axis * ((.05f + .49f * Sample(k + 164)) * height);
                    Vector3 q1 = p + r1 + axis * ((.05f + .49f * Sample(m + 164)) * height);
                    float highlight = .5f + .39f * Cos(a + .85f) + .23f * (Sample(k + 69) - .5f);
                    Color edge = Ink(Color.Lerp(shade, lit, highlight), opacity * (ice ? .5f : .98f));
                    Color foot = Ink(Color.Lerp(shade, glow, ice ? .09f : .21f), edge.a * .96f);
                    Color cap = Ink(Color.Lerp(edge, ice ? Pearl : lit, .36f), edge.a);
                    Vector3 top0 = apex + r0 * bevel;
                    Vector3 top1 = apex + r1 * bevel;
                    _canvas.Quad(basePoint + r0, basePoint + r1, q1, q0, foot, foot, edge, edge, face);
                    _canvas.Quad(q0, q1, top1, top0, edge, edge, cap, cap, face);
                    _canvas.Quad(apex, apex, top0, top1, cap, cap, cap, cap, face);
                    if (ice && !chip && axis.y < 0)
                    {
                        Vector3 heel = basePoint - axis * (.7f * radius);
                        Color frost = Ink(Pearl, opacity * .55f);
                        _canvas.Quad(heel, heel, basePoint + r1, basePoint + r0, frost, frost, edge, edge, face);
                    }

                    if (!chip && j >= 3)
                    {
                        Color vein = Ink(glow, opacity * (.25f + .49f * Sample(k + 179)));
                        Stroke(q0, top0, ice ? .007f : .004f, vein, .14f);
                        Stroke(basePoint + r0, q0, .011f, vein, .21f);
                        if (ice)
                            Glint(q0, .13f * highlight, Ink(Pearl, opacity * highlight));
                    }
                }
            }
        }
    }
}
