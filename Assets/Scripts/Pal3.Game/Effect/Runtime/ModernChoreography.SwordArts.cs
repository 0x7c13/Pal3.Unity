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
            // Camera-plane arcs keep the cutting edge legible at a steep battle camera angle.
            private Vector3 ArcEdge(Vector3 centre, float start, float sweep, float radius, float aspect,
                float width, Color hue, float power)
            {
                Vector3 last = default;
                Vector3 previous = default;
                Color edge = default;
                int steps = _canvas.DetailCount(28);
                for (int i = 0; i <= steps; i++)
                {
                    float t = i / (float)steps;
                    float angle = start - (1 - t) * sweep;
                    Vector3 radial = _canvas.Right * Cos(angle) + _canvas.Up * (aspect * Sin(angle));
                    float pressure = Sin(t * PI) * (.29f + .71f * t);
                    Vector3 p = centre + radial * radius;
                    Vector3 w = radial * (width * pressure);
                    Color c = Ink(hue, power * pressure);
                    if (i > 0)
                    {
                        Strip(last, p, previous, w, edge, c, ModernBrush.Silk);
                        Stroke(last + previous * .44f, p + w * .44f, .014f * pressure, Ink(Pearl, power * pressure));
                    }
                    last = p;
                    previous = w;
                    edge = c;
                }
                return last;
            }

            private void SwordWeave(float energy)
            {
                if (energy < .001f)
                {
                    return;
                }
                Vector3 heart = Up * .53f;
                if (_group == 424 || _group == 435)
                {
                    RestoreFormation(_group == 435, energy);
                    return;
                }
                float open = Ramp(_offset, -.09f, .68f);
                float spin = _time * 2.72f + 1.71f * open;
                float radius = 1.08f - .58f * _windup + .65f * open;
                switch (_group)
                {
                    case 420: // Wind bends around the charge.
                        HealingCurrent(spin, radius, 1.68f, Jade, Pearl, energy, true);
                        HealingCurrent(spin + PI, radius, 1.33f, Jade, Frost, energy, true);
                        SwordDischarge(Frost, energy, true);
                        break;
                    case 423:
                        ArcEdge(heart, spin, 4.8f, radius, .58f, .23f, Jade, energy);
                        FractureRing(false, false, energy);
                        break;
                    case 425:
                        Crescent(heart, Ember, energy, false, true);
                        SwordDischarge(Gold, energy, true);
                        break;
                    case 426:
                        Vector3 moon = Up * (.34f + .77f * _windup);
                        Glow(moon, .67f, Ink(Gold, .64f * energy));
                        ArcEdge(moon, PI + spin * .33f, 5.64f, .43f, 1, .19f, Gold, energy);
                        FractureRing(false, true, energy);
                        break;
                    case 427:
                        FractureRing(true, true, energy);
                        ArcEdge(heart, spin, PI, radius, 1, .26f, Ember, energy);
                        ArcEdge(heart, spin + PI, PI, radius, 1, .26f, Frost, energy);
                        break;
                    case 428:
                        // Crystals accrete over the ground before the frozen rain.
                        for (int i = 0; i < 15; i++)
                        {
                            float age = Repeat(Sample(i) + .57f * _time, 1);
                            float gather = Ramp(_offset, -.83f, -.27f);
                            Vector3 crystal = Radial(i * GoldenAngle + spin * .53f) * (.91f - .53f * age);
                            crystal += Up * (.12f + age * 1.17f + gather * .67f);
                            float alpha = energy * Sin(age * PI) * (1 - gather);
                            Stone(crystal, Up, .041f, .16f * age, true, alpha, i);
                            Glint(crystal, .17f, Ink(Frost, alpha));
                        }
                        FractureRing(true, false, energy);
                        Spray(heart, Frost, _offset, 3.29f, 37, energy);
                        break;
                    case 429:
                        FractureRing(false, true, energy);
                        SwordDischarge(Ember, energy, false);
                        break;
                    case 430:
                        for (int i = 0; i < 3; i++)
                        {
                            Vector3 star = ArcEdge(heart, spin + i * Turn / 3, 2.19f, radius, .61f, .12f, Gold, energy);
                            Glint(star, .26f, Ink(Pearl, energy));
                        }
                        SevenStars(heart, energy);
                        break;
                    case 431:
                        BladeFan(heart, 8, 1, Indigo, energy, false);
                        break;
                    case 433:
                        Card(Up * .038f, Vector3.right, Vector3.forward, Ink(Gold, energy), ModernBrush.Seal, _time);
                        for (int i = 0; i < 3; i++)
                        {
                            float a = spin * .4f + Turn * i / 3;
                            Vector3 gem = Radial(a) * radius + Up * .079f;
                            Vector3 next = Radial(a + Turn / 3) * radius + Up * .079f;
                            Stroke(gem, next, .023f, Ink(Gold, energy));
                            Stroke(gem, gem + Up * (1.44f * _windup), .088f, Ink(ElementColor(i), energy), 0);
                            Glint(gem, .32f, Ink(Pearl, energy));
                        }
                        break;
                    case 434:
                        for (int i = 0; i < 2; i++)
                        {
                            Color hue = i == 0 ? Gold : Indigo;
                            Vector3 origin = heart + _canvas.Right * ((2 * i - 1) * .86f * (1 - _windup));
                            Vector3 tip = ArcEdge(origin, spin + PI * i, 4.31f, radius * (1 - .24f * i), 1, .26f, hue, energy);
                            Glow(origin, .43f, Ink(hue, energy));
                            Glint(tip, .31f, Ink(Pearl, energy));
                        }
                        break;
                    case 436:
                        ReverseGravity(energy);
                        SwordRain(true, energy);
                        for (int i = 0; i < 5; i++)
                        {
                            HealingCurrent(spin + i * Turn / 5, radius, 1.67f, ElementColor(i), Pearl, energy, true);
                        }
                        break;
                }

                Color fire = _group switch
                {
                    420 or 423 => Jade,
                    425 or 427 or 429 => Ember,
                    428 => Frost,
                    431 or 434 => Indigo,
                    _ => Gold
                };
                float impact = Pulse(_offset, .16f, .43f) * energy;
                if (_group is 420 or 423 or 425 or 430 or 431)
                {
                    Vector3 direction = (_canvas.Right + _canvas.Up * (_group == 425 ? .71f : -.46f)).normalized;
                    float reach = Ramp(_offset, -.19f, .07f);
                    float end = Ramp(_offset, .042f, .38f);
                    Vector3 point = heart + direction * (2.86f * (reach - .5f));
                    Vector3 basePoint = heart + direction * (2.86f * (end - .5f));
                    Stroke(point, basePoint, .067f, Ink(fire, impact), 0);
                    Stroke(point, basePoint, .016f, Ink(Pearl, impact), 0);
                    Glint(point, .27f, Ink(fire, impact));
                }
                Spray(heart, fire, _offset, 1.78f, 26, energy);
                _canvas.Light(heart, fire, impact * .58f, 1.19f);
            }

            // A low mist gathers inward before the seven blades strike. The
            // amber crests rise behind them, roll apart and cool to celadon.
            private void StarfallCloud()
            {
                float power = Pulse(_offset - .18f, 1.87f, 2.17f) * _fade;
                if (power < .001f)
                    return;

                float surge = Ramp(_offset, -.17f, .91f);
                float draw = Ramp(_offset, -1.67f, -.06f);
                float heat = Pulse(_offset - .26f, .87f, 1.57f);
                Color light = Color.Lerp(Jade, new Color(1.67f, 1.16f, .37f), .43f + .57f * heat);
                int count = _canvas.DetailCount(31);
                for (int i = 0; i < count; i++)
                {
                    float age = Repeat(Sample(i) + .47f * _time, 1);
                    Vector3 ray = Radial(i * GoldenAngle + .49f * draw + .27f * surge);
                    float radius = .21f + .69f * (1 - draw) + .73f * surge + .45f * age;
                    float height = .13f + age * (.17f + .84f * Sample(i + 22)) * (.56f + surge);
                    Vector3 p = ray * radius + Up * height;
                    float alpha = power * Sin(PI * age);
                    Color fog = Color.Lerp(new Color(.13f, .41f, .39f), light, .23f + .57f * heat * Sample(i + 45));
                    LowMist(p, .43f + .31f * age, .39f + .22f * age, Ink(fog, alpha * .42f), _time + i);
                    Glow(p, .22f, Ink(light, alpha * .18f));
                    if (i % 3 == 0)
                    {
                        Vector3 axis = Up * (.78f + Sample(i + 133)) + ray * .33f;
                        Stroke(p, p + axis, .113f, Ink(light, alpha * .48f), .02f);
                        Glint(p + axis * age, .11f, Ink(Pearl, alpha));
                    }
                }
                FloorGlow(Up * .061f, 1.58f, Ink(light, power * .63f));
                _canvas.Light(Up * .65f, light, power * .77f, 2.04f);
            }

            // Set seven sword points along a shallow arch above the targets.
            // The outside pair strikes first. The centre blade lingers longest.
            private void SevenStars(Vector3 heart, float energy)
            {
                float gather = Ramp(_windup, .17f, .87f);
                Vector3 previous = default;
                float previousAlpha = 0;
                for (int i = -3; i <= 3; i++)
                {
                    float delay = .062f * (3 - Abs(i));
                    float fire = Ramp(_offset, -.31f + delay, -.02f + delay);
                    float open = Ramp(_windup, .06f + delay, .54f + delay);
                    if (open <= 0 || energy <= 0)
                    {
                        previousAlpha = 0;
                        continue;
                    }
                    float angle = i * (.21f + .19f * open);
                    Vector3 spoke = _canvas.Right * Sin(angle) + _canvas.Up * Cos(angle);
                    // The close-up frames the formation to the right of centre.
                    // Lean the fan into the free space; strike the actual centre.
                    Vector3 seat = heart - _canvas.Right * .19f + spoke * (.77f - .17f * gather + .049f * Abs(i));
                    Vector3 ray = (seat - heart).normalized;
                    Vector3 wing = Vector3.Cross(ray, _canvas.Forward);
                    float strength = energy * open;
                    float link = strength * (1 - fire);
                    if (i > -3)
                    {
                        Stroke(previous, seat, .006f, Ink(Gold, Min(previousAlpha, link) * .57f));
                    }
                    previousAlpha = link;
                    previous = seat;
                    Vector3 point = Vector3.LerpUnclamped(seat, heart, 1.34f * fire);
                    float flare = Sin(PI * fire);
                    Vector3 tail = point + ray * (.26f + .34f * flare);
                    float alpha = strength * (1 - fire * fire);
                    Color core = Ink(Pearl, alpha);
                    Color gilt = Ink(Gold, alpha);
                    Vector3 barb = point + ray * .17f;
                    Vector3 edge = wing * (.027f + .022f * flare);
                    Strip(point, barb, Vector3.zero, edge, core, gilt, ModernBrush.Glow);
                    Strip(barb, tail, edge, Vector3.zero, gilt, Ink(Ember, 0), ModernBrush.Glow);
                    Stroke(barb - wing * .078f, barb + wing * .078f, .012f, gilt);
                    Stroke(barb, tail, .009f, core, .12f);
                    Stroke(point, tail, .13f, Ink(Gold, alpha * .64f), .11f);
                    Glint(point, .14f + .21f * flare, core);
                    float burst = strength * Pulse(_offset - delay, .09f, .45f);
                    Stroke(heart - ray * (.78f * fire), seat, .034f, Ink(Gold, burst), .07f);
                    Glint(seat, .21f, Ink(Gold, burst));
                    float scatter = Ramp(_offset, delay, delay + .59f);
                    Vector3 spark = heart - ray * (.93f * scatter) + wing * (.19f * Sin(PI * scatter));
                    Stroke(spark, spark + ray * .27f, .018f, Ink(Gold, burst * scatter), 0);
                    Glint(spark, .16f, Ink(Pearl, burst * scatter));
                }
            }

            // Shards rise against the falling sword, then get thrown sideways
            // by the impact. Leave the shaft clear between the two currents.
            private void ReverseGravity(float energy)
            {
                float release = Ramp(_offset, -.06f, .55f);
                int count = _canvas.DetailCount(30);
                Vector3 depth = Vector3.Cross(_canvas.Right, Up);
                for (int i = 0; i < count; i++)
                {
                    float age = Repeat(Sample(i) + _time * (.43f + .32f * Sample(i + 113)), 1);
                    float sign = i % 2 == 0 ? 1 : -1;
                    Vector3 side = _canvas.Right * sign;
                    float x = .32f + (.24f + .45f * Sample(i + 42)) * (1 - age);
                    Vector3 p = side * (x + release * .79f) + Up * (.04f + age * age * 1.41f);
                    p += depth * (.57f * (Sample(i + 84) - .5f));
                    Vector3 path = (Up * (age + .41f) + side * (release - .28f)).normalized;
                    float size = .013f + .019f * Sample(i + 73);
                    float alpha = energy * Sin(PI * age) * Ramp(age, release * .48f, release * .48f + .14f);
                    if (alpha < .001f)
                        continue;
                    Color hue = i % 3 == 0 ? Frost : Gold;
                    if (i % 5 == 1)
                    {
                        Stone(p, path, size, size * 1.72f, false, alpha, i);
                    }
                    Stroke(p, p - path * (size * (4 + 11 * age)), .012f, Ink(hue, alpha), 0);
                    Glow(p, size * 2.7f, Ink(hue, alpha));
                }
                float force = energy * Pulse(_offset, .12f, .63f);
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    Vector3 foot = _canvas.Right * (sign * (.19f + release));
                    Haze(foot + Up * .12f, .68f, .39f, Ink(Gold, force * .58f), _time + sign);
                    Stroke(foot, foot + Up * (1.21f - release), .14f, Ink(Frost, force * .83f), 0);
                }
            }

            // Both rites target allies. Water charges four raised wards. The
            // resurrection rite uncoils two opposite currents into each body.
            private void RestoreFormation(bool revive, float energy)
            {
                float turn = _time * 1.37f;
                float lift = Ramp(_offset, -.28f, .57f);
                if (revive)
                {
                    // Keep the native star unobscured as it climbs through the counter-rotating wisps.
                    for (int i = 0; i < 2; i++)
                    {
                        float sign = 1 - i * 2;
                        Color hue = i == 0 ? Frost : Indigo;
                        Vector3 centre = Up * (.37f + .54f * lift);
                        Vector3 tip = ArcEdge(centre, turn * sign, 5.33f * sign,
                            (.89f - .17f * i) * (1 - .58f * lift), .68f, .23f, hue, energy);
                        Glow(tip, .37f, Ink(hue, energy));
                        Glint(tip, .29f, Ink(Pearl, energy));
                    }
                    for (int i = 0; i < _canvas.Targets.Length; i++)
                    {
                        Vector3 p = _canvas.Targets[i] + Up * .04f;
                        Ripple(p, .23f + .37f * lift, .019f, Ink(Gold, energy * _windup));
                        Stroke(p, p + Up * (1.68f * lift), .096f, Ink(Gold, energy * lift), 0);
                        Glint(p + Up * lift, .37f, Ink(Pearl, energy * lift));
                    }
                }
                else
                {
                    for (int i = 0; i < 4; i++)
                    {
                        float u = Repeat(.82f * _time + .25f * i, 1);
                        Ripple(Up * (.04f + .17f * Sin(PI * u)), u * 1.13f, .042f, Ink(Frost, energy * Sin(PI * u)));
                        Vector3 p = Radial(turn + i * PI / 2) * .76f + Up * .041f;
                        Vector3 orb = p + Up * (.31f + .27f * Cos(turn * 2 + i) + .51f * lift);
                        float pulse = energy * Pulse(_offset + .38f - i * .12f, .22f, .34f);
                        if (pulse > .001f)
                        {
                            Bolt(p, orb, i * 41, 11, .013f, .089f, Indigo, pulse, false);
                        }
                        Glow(orb, .19f, Ink(Frost, energy));
                        Glint(orb, .13f, Ink(Pearl, energy));
                    }
                }
                _canvas.Light(Up * .38f, revive ? Gold : Frost, .46f * energy, 1.57f);
            }

            private void SwordDischarge(Color hue, float energy, bool horizontal)
            {
                for (int i = 0; i < 3; i++)
                {
                    float pulse = Pulse(_offset + .23f - i * .151f, .11f, .19f);
                    if (pulse > .001f)
                    {
                        Vector3 start = horizontal
                            ? Up * (.27f + i * .32f) + _canvas.Right * (i == 1 ? -1.31f : 1.31f)
                            : Up * 2.24f + Radial(i * GoldenAngle) * .63f;
                        Vector3 end = horizontal ? Up * 1.13f - start : Up * .084f;
                        Bolt(start, end, i + 173, 21, .023f, .18f, hue, pulse * energy, true);
                        Glint(end, .37f, Ink(hue, pulse * energy));
                    }
                }
            }

            private void FractureRing(bool ice, bool burn, float energy)
            {
                Card(Up * .038f, Vector3.right, Vector3.forward, Ink(ice && !burn ? Frost : Ember, energy),
                    ice && !burn ? ModernBrush.Mist : ModernBrush.Fissure, _time);
                int count = _canvas.DetailCount(13);
                for (int i = 0; i < count; i++)
                {
                    float delay = Sample(i + 12) * .29f;
                    float t = Ramp(_offset, delay - .36f, delay + .08f);
                    float release = Ramp(_offset, delay, .81f);
                    Vector3 radial = Radial(i * GoldenAngle);
                    Vector3 p = radial * (.18f + .49f * Sample(i + 13) + .27f * release);
                    float height = .19f + .39f * Sample(i);
                    bool fall = ice && !burn;
                    if (!fall && t < .001f)
                    {
                        continue;
                    }
                    p += Up * (.065f + (fall ? 1.96f * (1 - t) : .58f * t * (1 - release)));
                    Stone(p, (fall ? -Up : Up) + radial * .54f, .10f, height, ice, energy * (fall ? Ramp(_offset, delay - .59f, delay - .27f) : t), i);
                    if (burn)
                    {
                        Vector3 flame = Up * height * (1.33f - release);
                        Card(p + flame, _canvas.Right * .27f, flame, Ink(Ember, energy * t), ModernBrush.Flame, _time + i);
                    }
                    Haze(p, .34f, 1, Ink(ice ? Frost : new Color(.22f, .078f, .029f), .48f * energy * t), i + _time);
                }
            }

            private void BladeFan(Vector3 centre, int count, float spread, Color hue, float energy, bool converge)
            {
                for (int i = 0; i < count; i++)
                {
                    float t = Ramp(_offset, -.33f + i * .051f, .009f + i * .051f);
                    float a = PI * (i + .21f) / count + spread * Sample(i) * 2;
                    Vector3 d = _canvas.Right * Cos(a) + _canvas.Up * Sin(a);
                    Vector3 p = centre + d * (1.37f * (converge ? 1 - t : 1 - 2 * t));
                    Vector3 tail = p + d * (.53f + t * .68f);
                    float alpha = energy * (.34f * (1 - t) + .88f * Sin(PI * t));
                    Stroke(p, tail, .083f, Ink(hue, alpha), .01f);
                    Stroke(p, tail, .017f, Ink(Pearl, alpha), 0);
                    Glint(p, .25f, Ink(hue, alpha));
                }
            }

            private void MartialForms(Vector3 centre, Color hue, float energy)
            {
                if (energy < .001f)
                {
                    return;
                }
                float spin = 2.47f * _time + Ramp(_offset, -.31f, .22f) * 2.14f;
                if (!_pal3A && _group is 395 or 506 or 412 || _pal3A && _group is 554 or 560)
                {
                    bool split = !_pal3A && _group == 395 || _pal3A && _group == 554;
                    int count = split ? 12 : _pal3A ? 4 : _group == 412 ? 5 : 9;
                    BladeFan(centre, count, split ? 0 : 1, split ? Gold : Indigo, energy, split);
                    if (split)
                    {
                        FractureRing(false, false, energy);
                    }
                    else if (_group is 412 or 560)
                    {
                        Card(Up * .038f, Vector3.right, Vector3.forward, Ink(Indigo, energy), ModernBrush.Seal, _time);
                    }
                    return;
                }
                if (Matches(407, 924) || _pal3A && _group == 925)
                {
                    Vector3 tip = ArcEdge(centre, spin, 3.41f, .72f, .51f, .14f, Frost, energy);
                    Vector3 blade = (_canvas.Up * (.51f * Cos(spin)) - _canvas.Right * Sin(spin)).normalized;
                    Stroke(tip, tip + blade * .72f, .036f, Ink(Pearl, energy), .39f);
                    Stroke(tip, tip + blade * .81f, .073f, Ink(Frost, energy * .63f), 0);
                    Glint(tip, .19f, Ink(Frost, energy));
                    return;
                }

                bool tiger = _pal3A && _group == 572;
                bool cross = Matches(411, 93);
                bool evil = !_pal3A && _group == 512;
                int arcs = tiger || !_pal3A && _group == 388 ? 3 : cross ? 2 : !_pal3A && _group == 438 ? 5 : 1;
                for (int i = 0; i < arcs; i++)
                {
                    float angle = tiger ? -1.16f : cross ? spin + i * PI / 2 : spin - i * .69f;
                    Vector3 origin = centre + _canvas.Right * (tiger ? .19f * (i - 1) : 0);
                    float delay = _offset + .19f - i * .061f;
                    float pressure = energy * Pulse(delay, .43f, .47f);
                    if (pressure < .001f)
                    {
                        continue;
                    }
                    Color arc = evil ? Ember : hue;
                    Vector3 tip = ArcEdge(origin, angle, tiger ? 2.34f : 4.16f,
                        .53f + .36f * Ramp(delay, -.15f, .27f), tiger ? 1.31f : .78f, .17f, arc, pressure);
                    Glint(tip, .31f, Ink(arc, pressure));
                }
                if (evil || _pal3A && _group is 577 or 579)
                {
                    SwordDischarge(evil ? Ember : hue, energy, evil);
                }
            }
        }
    }
}
