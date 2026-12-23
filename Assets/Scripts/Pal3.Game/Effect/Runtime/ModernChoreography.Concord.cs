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
            // Battle only. Keep composite spells separate from the identically
            // numbered story effects. Shared primitives have no timing of their own.
            public bool Concord()
            {
                float power = Ramp(_windup, .03f, .57f) * _fade * Ramp(_offset, .91f, .16f);
                if (!_pal3A)
                {
                    switch (_group)
                    {
                        case 415:
                            RazorSquall(power, false);
                            return true;
                        case 416:
                            Storm();
                            LightningChain(power, false);
                            return true;
                        case 417:
                            SnowRosette(power);
                            return true;
                        case 418:
                            Beacon(power);
                            return true;
                        case 419:
                        case 513:
                            StoneTrap(power, _group == 513);
                            return true;
                        case 421:
                            Tide();
                            Silk(-_time * 4, .09f, .83f, .92f, .16f, Jade, power, _flash);
                            return true;
                        case 422:
                            RazorSquall(power, true);
                            return true;
                        case 493:
                            FireSites(power, 5);
                            return true;
                    }
                }
                else
                {
                    switch (_group)
                    {
                        case 107:
                            HeartFlame(power);
                            return true;
                        case 529:
                        case 567:
                            WaterArrows(power);
                            return true;
                        case 534:
                            ThunderBell(power);
                            return true;
                        case 900:
                            RockSpears(power);
                            return true;
                        case 915:
                        case 919:
                            CraneFlight(power);
                            return true;
                        case 926:
                        case 927:
                            LightningChain(power, true);
                            return true;
                        case 941:
                        case 948:
                            FireBreath(power);
                            return true;
                    }
                }

                if (Matches(371, 71))
                {
                    FireSites(power, 3);
                    Storm();
                    return true;
                }

                // Layer these two over Inferno. The spiral or falling core
                // leads into the shared plume and ember simulation.
                if (Matches(475, 72))
                {
                    Pyre(power);
                    PyreAfterglow();
                }
                else if (Matches(480, 73))
                {
                    // One sinking star at the heart of the smaller meteor shower.
                    float altitude = 1 - Ramp(_offset, -.79f, .013f);
                    Vector3 core = Up * (.19f + 1.84f * altitude) - _canvas.Right * (.73f * altitude);
                    float glow = power * Ramp(_offset, -.99f, -.63f) * Ramp(_offset, .22f, .027f);
                    Stone(core, Up, .31f, .36f, false, glow, 89);
                    Glow(core, .9f, Ink(Ember, glow));
                    Glint(core, .71f, Ink(Gold, glow));
                    Spray(core, Gold, _offset, 2.5f, 38, glow);
                }
                return false;
            }

            // A low brazier kindles first. Three separate funnels then draw
            // fire up into the suspended seal, tearing free on impact.
            private void Pyre(float power)
            {
                if (power < .001f)
                    return;

                float surge = Pulse(_offset, .38f, .55f);
                float open = Ramp(_offset, -.13f, .48f);
                float radius = .46f + .32f * Ramp(_windup, .02f, .64f) + .36f * open;
                float lift = Ramp(_windup, .09f, .72f);
                float ceiling = .12f + 1.04f * lift + .38f * open;
                Vector3 crown = Up * ceiling;
                Card(Up * .036f, Vector3.right * radius, Vector3.forward * radius,
                    Ink(Gold, power * .86f), ModernBrush.Seal, _time * .73f);
                Card(crown, Vector3.right * radius, Vector3.forward * radius,
                    Ink(Gold, power * lift * (.67f + .31f * surge)), ModernBrush.Seal, -_time);
                Vector3 updraft = Vector3.Lerp(Up, _canvas.Up, .24f);
                int count = _canvas.DetailCount(27);
                for (int i = 0; i < count; i++)
                {
                    Vector3 d = Radial(Turn * i / count + .53f * _time);
                    float flicker = .5f + .5f * Sin(6.7f * _time + i * GoldenAngle);
                    Vector3 half = updraft * (.064f + .13f * flicker) + Vector3.Cross(d, Up) * .061f;
                    Vector3 foot = d * (.88f * radius) + Up * .021f;
                    Card(foot + half, _canvas.Right * .14f, half, Ink(Ember, power * (.54f - .28f * lift)),
                        ModernBrush.Flame, _time + i);
                }

                for (int i = 0; i < 3; i++)
                {
                    float rise = Ramp(_windup, .12f + i * .086f, .56f + i * .086f);
                    float angle = Turn * i / 3 + .84f * _time + .51f * open;
                    Vector3 direction = Radial(angle);
                    Vector3 foot = direction * (.43f - .24f * surge) + Up * (.026f + .37f * open);
                    float height = rise * (ceiling + .46f * surge);
                    float strength = power * rise;
                    if (strength < .001f)
                        continue;

                    Vector3 drift = direction * (.21f + .53f * open);
                    FlameJet(foot, Up * height + drift, .26f + .12f * surge,
                        strength * (.74f - .23f * surge), 418 + i);
                    PyreFunnel(foot, angle, height, strength, drift);
                }
                Spray(crown, Gold, _offset + .04f, 1.81f, _canvas.DetailCount(36), power);
            }

            // The suspended seal bursts into a wall of rays. Ripples travel
            // farther than the flame, leaving a bright hexagonal imprint.
            private void PyreAfterglow()
            {
                float power = _fade * Ramp(_offset, .02f, .48f) * Ramp(_offset, 1.79f, 1.09f);
                if (power < .002f)
                    return;

                float spread = Ramp(_offset, .23f, 1.43f);
                float radius = .67f + .56f * spread;
                float curtain = power * Pulse(_offset - .59f, .57f, .76f);
                Vector3 centre = Up * .052f;
                Card(centre, Vector3.right * radius, Vector3.forward * radius,
                    Ink(Gold, power), ModernBrush.Seal, .81f * _time);
                FloorGlow(centre, radius * 1.62f, Ink(Gold, power * .79f));
                for (int i = 0; i < 3; i++)
                {
                    float wave = Ramp(_offset, .12f + i * .24f, 1.14f + i * .27f);
                    float size = .49f + 1.97f * wave;
                    float alpha = power * Sin(PI * wave);
                    Ripple(centre, size, .21f, Ink(Ember, alpha * .39f), 6);
                    Ripple(centre, size, .061f, Ink(Gold, alpha * .69f), 6);
                    Ripple(centre, size - .043f, .023f, Ink(Gold, alpha * .93f), 6);
                }

                int count = _canvas.DetailCount(27);
                for (int i = 0; i < count; i++)
                {
                    float angle = Turn * i / count + .24f * spread;
                    Vector3 d = Radial(angle);
                    Vector3 p = centre + d * radius * .76f;
                    float seed = Sample(617 + i);
                    float ray = curtain * (.31f + .43f * seed);
                    Vector3 end = p + Up * (1.09f + 1.67f * seed) + d * (.11f + .48f * spread);
                    Stroke(p, end, .019f, Ink(Gold, ray), .22f);
                    Stroke(p, end, .12f, Ink(Ember, ray * .45f), .43f);
                    if (i % 3 == 0)
                    {
                        FlameJet(p, Up * (.34f + seed * .61f) + d * .41f, .22f, power * .71f, i);
                        LowMist(p + d * .31f + Up * .13f, .47f, .32f,
                            Ink(new Color(.91f, .32f, .064f), .46f * power), _time + i);
                    }

                    float age = Repeat(seed + _time * .83f, 1);
                    Vector3 ember = p + (end - p) * age;
                    Glint(ember, .094f, Ink(Gold, power * Sin(PI * age)));
                }
                _canvas.Light(centre + Up * .62f, Gold, power * .89f, 2.47f);
            }

            private void PyreFunnel(Vector3 foot, float angle, float height, float strength, Vector3 drift)
            {
                int segments = 16 + _canvas.DetailCount(18);
                bool drawRim = _canvas.DetailCount(3) > 1;
                Vector3 previous = foot;
                Vector3 width = default;
                Color prior = default;
                for (int i = 1; i <= segments; i++)
                {
                    float u = (float)i / segments;
                    float phase = angle + 7.2f * u - _time * 6.7f;
                    float flare = u * u;
                    float curl = .045f + .23f * flare + .054f * u * Sin(phase * 2);
                    Vector3 radial = Radial(phase);
                    Vector3 p = foot + Up * (u * height) + drift * flare + radial * curl;
                    float profile = Sin(PI * u);
                    Vector3 edge = (Up + radial * .49f) * (.148f * profile);
                    Color tint = Color.Lerp(Ember, Gold, .49f + .47f * Sin(phase));
                    Color color = Ink(tint, profile * strength * .86f);
                    Strip(previous, p, width, edge, prior, color, ModernBrush.Silk);
                    if (drawRim)
                    {
                        Strip(previous + width, p + edge, width * .11f, edge * .11f, prior, color, ModernBrush.Ribbon);
                    }
                    previous = p;
                    width = edge;
                    prior = color;
                }
            }

            // Each wheel carries its seal at the field origin. Its charge
            // takes a different path to the centre before the seal releases.
            private void WheelRelease(int element, float energy, float gather, float spread)
            {
                float strength = energy * (1 - spread);
                float power = strength * (.61f + .39f * gather);
                switch (element)
                {
                    case 0:
                        for (int i = 0; i < 36; i++)
                        {
                            float t = Repeat(.66f * _time + Sample(i + 71), 1);
                            Vector3 direction = Radial(i * GoldenAngle + .9f * t);
                            Vector3 p = direction * (.83f * (1 - t)) + Up * (.79f * Sin(PI * t));
                            Droplet(p, .028f + .039f * t, power * Sin(PI * t));
                            Stroke(p, p + direction * .11f + Up * (-.28f * Cos(PI * t)), .023f, Ink(Frost, power * Sin(PI * t)), .03f);
                        }
                        Ripple(Up * .033f, .92f * (1 - gather), .037f, Ink(Pearl, power));
                        break;
                    case 1:
                        for (int i = 0; i < 7; i++)
                        {
                            Vector3 d = Radial(i * Turn / 7 - _time * 1.9f);
                            Vector3 p = d * (.67f - gather * .47f);
                            FlameJet(p, Up * (.58f + _flash * .57f) + d * (.34f - .61f * gather), .17f, power, i);
                        }
                        Spray(Up * .43f, Gold, _offset, 2.38f, 42, energy);
                        break;
                    case 2:
                        for (int i = 0; i < 3; i++)
                        {
                            Vector3 p = Radial(i * Turn / 3 - 1.46f * _time) * (.71f - .63f * gather);
                            Bolt(Up * .53f, p + Up * 1.97f, 180 + i * 79, 32, .014f, .24f, Indigo,
                                power * (.61f + .32f * Sin(7 * _time + i)), true);
                        }
                        Glint(Up * .53f, .57f, Ink(Frost, power * gather));
                        break;
                    case 3:
                        for (int i = 0; i < 3; i++)
                            Silk(i * Turn / 3 + 5.1f * _time, .17f, .89f - .26f * gather, .49f, .24f,
                                i == 1 ? Pearl : Jade, power, gather);
                        break;
                    case 4:
                        for (int i = 0; i < 8; i++)
                        {
                            Vector3 d = Radial(i * Turn / 8);
                            float h = .21f + .26f * Ramp(_windup, i * .07f, .48f + i * .07f);
                            Vector3 p = d * (.58f - .24f * spread);
                            Stone(p + Up * (.61f * h), Up - d * .37f, .13f, h, false, power, 613 + i);
                            Haze(p + Up * .13f, .32f, .71f, Ink(new Color(.38f, .22f, .16f), power * .64f), i + _time);
                        }
                        Fracture(false, power, spread);
                        break;
                }
            }

            private void RazorSquall(float power, bool burning)
            {
                Color hue = burning ? Ember : Jade;
                if (burning)
                {
                    // Wrap the flying fire tips around a low, continuous base.
                    float lift = Ramp(_offset, -.21f, .44f);
                    Vector3 floor = Up * .051f;
                    Glow(floor, .89f, Ink(Ember, .49f * power));
                    for (int i = 0; i < 2; i++)
                    {
                        float angle = _time * 4.1f + i * PI;
                        Vector3 centre = floor + Up * (.17f * i + .28f * lift);
                        Vector3 axis = _canvas.Right * (.73f + .26f * lift);
                        Vector3 tilt = Vector3.Cross(_canvas.Right, Up) * .65f + Up * .26f;
                        CrescentCut(centre, axis, tilt, angle, 3.43f, .18f, Gold, power * .76f);
                    }
                }
                for (int i = 0; i < 6; i++)
                {
                    float t = Repeat(.83f * _time + i / 6f, 1);
                    float strength = power * Sin(PI * t);
                    float angle = GoldenAngle * i + t * 5.4f;
                    float radius = .95f - .62f * t + _flash * .43f;
                    float y = burning ? t * .87f : .21f + .5f * Sample(i);
                    Silk(angle, y, radius, burning ? .56f : .09f, (i % 2 == 0 ? .31f : -.31f), hue, strength, .71f);
                    Vector3 p = Radial(angle) * radius + Up * y;
                    if (burning)
                    {
                        Vector3 tangent = Radial(angle + PI * .5f);
                        FlameJet(p, Up * .47f + tangent * .39f, .22f, strength, i);
                        for (int j = 0; j < 5; j++)
                        {
                            float age = Repeat(_time * 1.36f + Sample(5 * i + j), 1);
                            Vector3 spark = p - tangent * (.72f * age) + Up * (age * Sample(5 * i + j + 48) * .36f);
                            Stroke(spark, spark - tangent * .13f, .011f, Ink(Gold, strength * Sin(PI * age)), 0);
                        }
                    }
                    else
                    {
                        Stroke(p, p + Radial(angle + 1.51f) * .61f, .028f, Ink(Pearl, strength), .01f);
                        Glint(p, .17f, Ink(Pearl, strength));
                    }
                }
                Spray(Up * .35f, hue, _offset, 2.1f, 46, _fade);
                _canvas.Light(Up * .57f, hue, power * (.31f + _flash), 2);
            }

            private void LightningChain(float power, bool running)
            {
                int count = Max(1, _canvas.Targets.Length);
                Vector3 previous = -_canvas.Right * 1.55f + Up * (running ? .36f : 1.36f);
                for (int i = 0; i < count; i++)
                {
                    Vector3 target = _canvas.Targets.Length > 0 ? _canvas.Targets[i] : Vector3.zero;
                    Vector3 contact = target + Up * .39f;
                    float travel = Ramp(_windup, .13f + .51f * i / count, .13f + .51f * (i + 1) / count);
                    if (travel <= .001f)
                        break;
                    Vector3 tip = Vector3.Lerp(previous, contact, travel);
                    float surge = Pulse(_offset - .06f * (i % 3), .113f, .25f);
                    Color hue = running ? Frost : Indigo;
                    float strength = power * travel * (.61f + surge);
                    Bolt(previous, tip, 467 + i * 83, 32, .013f, .19f, hue, strength, true);
                    Glint(tip, .26f + .24f * surge, Ink(Pearl, strength));
                    if (running)
                    {
                        Bolt(tip, tip + Up * 1.94f + _canvas.Right * .39f, 321 + i, 64, .019f, .26f, Indigo, surge * power, true);
                        Card(target + Up * .045f, Vector3.right * .71f, Vector3.forward * .71f,
                            Ink(Frost, strength * Ramp(travel, .81f, 1)), ModernBrush.Fissure, _time);
                        if (_drawSharedImpact)
                            Spray(contact, Frost, _offset, 1.46f, count > 3 ? 8 : 16, power * travel);
                    }
                    previous = contact;
                }
            }

            private void SnowRosette(float power)
            {
                Vector3 core = Up * (.69f - .43f * Ramp(_offset, -.31f, 0));
                float shatter = Ramp(_offset, 0, .65f);
                for (int i = 0; i < 6; i++)
                {
                    float angle = i * Turn / 6 + .61f * _time;
                    Vector3 d = _canvas.Right * Cos(angle) + _canvas.Up * Sin(angle);
                    Vector3 side = Vector3.Cross(d, _canvas.Forward);
                    Vector3 root = core + d * (.073f + shatter);
                    float length = .47f * Ramp(_windup, .1f, .75f);
                    Stroke(root, root + d * length, .024f, Ink(Frost, power), .13f);
                    for (int j = -1; j <= 1; j += 2)
                        Stroke(root + d * (.48f * length), root + (d * .78f + j * side * .31f) * length,
                            .015f, Ink(Pearl, power), .08f);
                    Glint(root + d * length, .14f, Ink(Pearl, power));
                    Vector3 ray = Radial(i * Turn / 6);
                    Stone(ray * (.33f + shatter * .41f) + Up * .21f, Up + ray, .086f, .37f, true,
                        power * Ramp(_offset, -.17f, .07f), i);
                }
                for (int i = 0; i < 55; i++)
                {
                    float u = Repeat(Sample(i) + .38f * _time, 1);
                    Vector3 p = Radial(GoldenAngle * i + u) * Sample(90 + i) + Up * ((1 - u) * 1.58f);
                    Glow(p, .028f + .046f * Sample(234 + i), Ink(Pearl, power * Sin(PI * u)));
                }
                Glow(core, .74f, Ink(Frost, power * (.38f + _flash)));
                Spray(core, Pearl, _offset, 1.63f, 43, power);
            }

            private void StoneTrap(float power, bool closing)
            {
                float progress = Ramp(_offset, -.44f, .15f);
                for (int i = 0; i < 12; i++)
                {
                    float u = i / 11f;
                    Vector3 ray = Radial(i * Turn / 12 + (closing ? progress * .94f : 0));
                    float lift = closing ? progress : Ramp(_windup, .27f + .43f * u, .54f + .43f * u);
                    Vector3 basePoint = closing ? ray * (.99f - lift * .69f) :
                        _canvas.Right * (1.79f * u - .9f) + Vector3.Cross(_canvas.Right, Up) * (.29f * Sin(13 * u));
                    float h = (.21f + .39f * Sample(i)) * lift;
                    Vector3 axis = closing ? Up - ray * .69f : Up + ray * .34f;
                    if (lift > .001f)
                        Stone(basePoint + axis * (.54f * h), axis, .137f, h, false, power, i * 71);
                    Haze(basePoint + Up * (.16f + Max(_offset, 0) * .4f), .35f, .75f,
                        Ink(new Color(.34f, .21f, .11f), power * lift * .67f), _time + i);
                    Stroke(basePoint, basePoint + axis * h, .041f, Ink(Gold, lift * power), .04f);
                }
                Fracture(false, power, Ramp(_offset, .24f, .83f));
                Spray(Up * .19f, Gold, _offset, 2.6f, 41, power);
            }

            private void FlameJet(Vector3 source, Vector3 axis, float width, float power, int seed)
            {
                Vector3 side = Vector3.Cross(_canvas.Forward, axis);
                Vector3 span = (side.sqrMagnitude > 1e-8f ? side.normalized : _canvas.Right) * width;
                Vector3 mid = source + .5f * axis;
                Card(mid, span, .5f * axis, Ink(Ember, power), ModernBrush.Flame, _time + seed);
                Card(source + .31f * axis, span * .59f, .31f * axis, Ink(Gold, .87f * power), ModernBrush.Flame, _time + seed);
                Haze(mid + .49f * axis, width * 1.43f, 1.29f, Ink(new Color(.16f, .052f, .043f), .53f * power), _time + seed);
            }

            private void Beacon(float power)
            {
                for (int i = 0; i < 8; i++)
                {
                    float phase = Repeat(.91f * _time + Sample(i), 1);
                    Vector3 d = Radial(GoldenAngle * i);
                    Vector3 p = d * (.36f * (1 - phase)) + Up * (.66f * phase);
                    float strength = power * Sin(PI * phase) * .79f;
                    FlameJet(p, Up * (.84f + _flash * .47f) + d * .19f, .21f, strength, i);
                    Glint(p, .14f, Ink(Gold, strength));
                }
                FireFront(power, _flash);
                _canvas.Light(Up * .61f, Ember, power * (.51f + _flash), 2.15f);
            }

            private void FireSites(float power, int count)
            {
                Vector3 prior = Radial(-Turn / count) * .66f + Up * .047f;
                for (int i = 0; i < count; i++)
                {
                    Vector3 d = Radial(Turn * i / count);
                    Vector3 p = d * .66f + Up * .047f;
                    float t = Ramp(_windup, i * .097f, .35f + i * .097f);
                    float strength = power * t;
                    Stroke(prior, Vector3.Lerp(prior, p, t), .023f, Ink(Gold, strength));
                    FlameJet(p, Up * (.58f + .48f * _flash) - d * .32f, .23f, strength, i);
                    Glow(p, .36f, Ink(Ember, strength));
                    Spray(p, Gold, _offset, 1.8f, 9, strength);
                    prior = p;
                }
                if (count == 5)
                {
                    Card(Up * .031f, Vector3.right, Vector3.forward, Ink(Ember, power), ModernBrush.Seal, _time);
                    FlameJet(Up * .04f, Up * 1.44f, .43f, power * Pulse(_offset, .31f, .71f), 70);
                    _canvas.Light(Up * .42f, Ember, power * (.29f + _flash), 1.92f);
                }
            }

            private void HeartFlame(float power)
            {
                float beat = Pow(.5f + .5f * Cos(_time * 10), 4);
                Vector3 heart = Up * .47f;
                Glow(heart, .26f + .19f * beat, Ink(Ember, power));
                for (int i = 0; i < 17; i++)
                {
                    float t = Repeat(_time * .71f + i / 17f, 1);
                    Vector3 p = heart + Radial(i * GoldenAngle + 4 * t) * ((1 - t) * .53f) + Up * (.24f * Sin(i) * (1 - t));
                    Glow(p, .071f, Ink(Gold, power * Sin(t * PI)));
                }
                FlameJet(heart - Up * .13f, Up * (.45f + beat * .25f), .19f, power, 17);
                Spray(heart, Ember, _offset, 1.25f, 28, power);
                _canvas.Light(heart, Ember, (.39f + .41f * beat) * power, 1.36f);
            }

            private void WaterArrows(float power)
            {
                for (int i = -2; i <= 2; i++)
                {
                    float t = Ramp(_windup, .11f * Abs(i), .76f + .11f * Abs(i));
                    Vector3 aim = Up * .46f;
                    Vector3 axis = (_canvas.Right * .91f - Up * (.61f + .19f * i)).normalized;
                    Vector3 point = aim - axis * ((1 - t * t) * 1.24f);
                    float alpha = power * Ramp(t, 0, .11f) * Ramp(_offset, .19f, -.013f);
                    Stroke(point, point - axis * .68f, .044f, Ink(Frost, alpha), .015f);
                    Stroke(point, point - axis * .44f, .012f, Ink(Pearl, alpha), .07f);
                    Droplet(point, .071f, alpha);
                    Glint(point, .14f, Ink(Frost, alpha));
                }
                float spread = Ramp(_offset, -.21f, .59f);
                Ripple(.04f * Up, spread * .79f, .028f, Ink(Frost, power));
                Spray(.46f * Up, Frost, _offset, 2.1f, 37, power);
            }

            private void ThunderBell(float power)
            {
                Vector3 p = Up * .48f;
                for (int i = 0; i < 4; i++)
                {
                    float t = Repeat(.94f * _time + .25f * i, 1);
                    float alpha = power * Sin(PI * t);
                    float r = .14f + .83f * t;
                    Vector3 last = p + _canvas.Right * r;
                    for (int j = 1; j <= 28; j++)
                    {
                        float angle = j * Turn / 28;
                        Vector3 edge = p + (_canvas.Right * Cos(angle) + _canvas.Up * Sin(angle)) * r;
                        Stroke(last, edge, .014f, Ink(Indigo, alpha));
                        last = edge;
                    }
                    Vector3 direction = Radial(i * GoldenAngle + t);
                    Bolt(p, p + direction * r, i * 77, 16, .009f, .12f, Frost, alpha, false);
                }
                Bolt(p, Up * 2.33f, 741, 64, .019f, .28f, Indigo, power * Pulse(_offset, .23f, .38f), true);
                Glint(p, .44f + _flash * .36f, Ink(Pearl, power));
                Spray(p, Indigo, _offset, 1.43f, 32, power);
            }

            private void RockSpears(float power)
            {
                for (int i = 0; i < 5; i++)
                {
                    float t = Ramp(_windup, .09f + i * .14f, .4f + i * .14f);
                    if (t <= .001f)
                        continue;
                    Vector3 p = _canvas.Right * (.32f * (i - 2)) + Radial(i * GoldenAngle) * .18f;
                    Vector3 axis = (Up + _canvas.Right * .43f).normalized;
                    float h = t * (.41f + .24f * Sample(i));
                    Stone(p + axis * (.62f * h), axis, .13f, h, false, power, 456 + i);
                    Glint(p + axis * (1.6f * h), .17f, Ink(Gold, power * t));
                    Haze(p + Up * .14f, .35f, .71f, Ink(new Color(.41f, .23f, .11f), power * t), _time + i);
                    Spray(p, Gold, _offset + (4 - i) * .061f, 1.85f, 12, power);
                }
                Fracture(false, power, Ramp(_offset, .07f, .71f));
            }

            private void CraneFlight(float power)
            {
                for (int i = 0; i < 9; i++)
                {
                    float t = Repeat(_time * .68f + i / 9f, 1);
                    float alpha = power * Sin(PI * t);
                    Vector3 p = _canvas.Right * (t * 2.43f - 1.24f) + Up * (.14f + .8f * Sample(i) + .23f * t);
                    float flap = Sin(_time * 9 + i);
                    // The inner stroke widens into the outer feather.
                    for (int j = -1; j <= 1; j += 2)
                    {
                        Vector3 elbow = p + Up * (j * (.073f + flap * .05f)) - _canvas.Right * .094f;
                        Vector3 tip = elbow + Up * (j * (.05f + flap * .079f)) - _canvas.Right * .15f;
                        Stroke(p, elbow, .019f, Ink(Pearl, alpha), 1.36f);
                        Stroke(elbow, tip, .026f, Ink(Jade, alpha), .014f);
                    }
                    Stroke(p, p - _canvas.Right * .43f, .021f, Ink(Frost, alpha * .43f), .017f);
                }
                Silk(-_time * 3.6f, .06f, .85f, .74f, .18f, Jade, power, _flash);
                Spray(Up * .46f, Pearl, _offset, 1.75f, 44, power);
            }

            private void FireBreath(float power)
            {
                for (int i = 0; i < 12; i++)
                {
                    float t = Repeat(_time * 1.19f + Sample(i), 1);
                    Vector3 axis = _canvas.Right * .96f + Up * ((Sample(i + 30) - .36f) * t);
                    Vector3 p = Up * .34f - _canvas.Right * 1.2f + axis * (t * 1.6f);
                    FlameJet(p, axis * .8f, .081f + .21f * t, power * Sin(PI * t), i);
                    Glow(p, .17f, Ink(Gold, power * Sin(PI * t)));
                }
                if (!_drawSharedImpact)
                    return;

                Spray(Up * .32f, Gold, _offset, 2.03f, 41, power);
                _canvas.Light(Up * .38f, Ember, power * (.42f + _flash), 2.3f);
            }
        }
    }
}
