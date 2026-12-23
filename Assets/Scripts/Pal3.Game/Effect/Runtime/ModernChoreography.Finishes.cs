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
            // These strokes reinforce an existing object, projectile or scripted
            // action. Never take ownership of its path or change the actor state.
            public bool Finish(ModernMotif motif, bool battle)
            {
                if (motif != ModernMotif.Finish)
                {
                    return false;
                }

                if (Supplement(battle))
                    return true;

                if (battle)
                {
                    BattleFinish();
                }
                else
                {
                    SceneFinish();
                }

                return true;
            }

            private void BattleFinish()
            {
                // The 1.5 s spell and 2 s sand item share one definition.
                // Only the spell keeps its side discharges after the main hit.
                if (ModernEffectCatalog.IsElectricSnare(_group, _pal3A, _time - _offset))
                    SustainedSnare();

                float power = _fade * Ramp(_windup, .06f, .69f) * Ramp(_offset, .95f, .12f);
                if (_pal3A ? _group is >= 216 and <= 227 : _group is >= 324 and <= 335)
                {
                    Contact();
                }
                else if (power < .002f)
                {
                    return;
                }
                else if (ModernEffectCatalog.IsMissile(_group, _pal3A))
                {
                    Missile(power);
                }
                else if (_pal3A && _group is >= 139 and <= 148 or >= 240 and <= 245)
                {
                    Remedy(power);
                }
                else if (Matches(384, 94) || _pal3A && _group is 129 or 523 or 907)
                {
                    Restraint(power);
                }
                else if (Matches(360, 101) || _pal3A && _group == 111)
                {
                    bool reverse = _group == 111;
                    float phase = Ramp(_offset, -.29f, .37f);
                    float r = reverse ? .85f - .51f * phase : .31f + phase * .54f;
                    Card(Up * .041f, Radial(_time) * r, Radial(_time + PI * .5f) * r,
                        Ink(reverse ? Ember : Gold, .68f * power), ModernBrush.Seal, phase);
                    if (reverse)
                    {
                        CrescentCut(Up * .53f, _canvas.Right * r, _canvas.Up * r, _time * -4, 5.81f, .14f, Ember, power);
                        return;
                    }

                    for (int i = 0; i < 3; i++)
                    {
                        float radius = Abs(phase - .5f) * 1.33f + .12f;
                        Silk(i * Turn / 3 - _time * 4, .06f, radius, .93f, .21f, Indigo, power * .66f, _flash);
                    }
                }
                else if (_pal3A && _group is 902 or 903)
                {
                    bool evaporate = _group == 903;
                    MistBank(new Color(.145f, .074f, .24f), power, .89f, .49f);
                    for (int i = 0; i < 4; i++)
                    {
                        float u = Repeat(_time * .51f + i * .25f, 1);
                        float r = evaporate ? .42f + u * .69f : 1.21f - u * .87f;
                        CrescentCut(Up * (.08f + .49f * u), Vector3.right * r, Vector3.forward * r + Up * .17f,
                            i * 1.57f - u * 3, 3.44f, .16f, Indigo, power * Sin(PI * u));
                    }
                }
                else if (_pal3A && _group is 920 or 923)
                {
                    if (_group == 920)
                    {
                        Lotus(new Color(1.4f, .24f, .71f), Pearl, power, _windup);
                    }
                    else
                    {
                        Swarm(true, power);
                    }
                }
                else if (_pal3A && _group is 253 or 546 or 527 or 566 or 932 or 936)
                {
                    Ascent(power);
                }
                else if (_pal3A && _group is 533 or 570 or 606 or 937 or 939)
                {
                    Skylight(power);
                }
                else if (_pal3A && _group is 108 or 901 or 904 or 905 or 909 or 612 or 613)
                {
                    GroundBurst(power);
                }
                else if (!_pal3A && _group is 484 or 488 or 494 or 511)
                {
                    Spectre(power);
                }
                else
                {
                    Fracture(power);
                }
            }

            // An open crescent in an arbitrary plane. The belly and the
            // sharpened inner edge travel together, so the tip stays pointed.
            private void CrescentCut(Vector3 centre, Vector3 x, Vector3 y, float start, float sweep,
                float width, Color hue, float power)
            {
                if (power < .002f)
                {
                    return;
                }

                Vector3 last = centre + x * Cos(start) + y * Sin(start);
                Vector3 side = default;
                Color ink = Ink(hue, 0);
                int steps = _canvas.DetailCount(22);
                for (int j = 1; j <= steps; j++)
                {
                    float u = (float)j / steps;
                    float a = start + u * sweep;
                    Vector3 d = x * Cos(a) + y * Sin(a);
                    Vector3 p = centre + d;
                    float body = Sin(PI * u);
                    Vector3 nextSide = d.normalized * (body * width);
                    Color next = Ink(hue, power * body);
                    Strip(last, p, side, nextSide, ink, next, ModernBrush.Silk);
                    Stroke(last, p, .013f, Ink(Pearl, body * power * .87f));
                    last = p;
                    side = nextSide;
                    ink = next;
                }
            }

            private void FacetRay(Vector3 p, Vector3 direction, float width, Color hue, float alpha)
            {
                if (alpha < .002f || direction.sqrMagnitude < .000001f)
                {
                    return;
                }

                Vector3 side = Vector3.Cross(direction, _canvas.Forward).normalized * width;
                Vector3 knee = p + direction * .31f;
                Stroke(p, knee, width * .19f, Ink(hue, alpha), 5f);
                Stroke(knee, p + direction, width, Ink(hue, alpha), .01f);
                Stroke(knee - side * .21f, p + direction, width * .16f, Ink(Pearl, alpha), .02f);
            }

            private void Contact()
            {
                float burst = _fade * Pulse(_offset, .061f, .29f);
                Vector3 p = Up * .46f - _canvas.Forward * .41f;
                int shape = _group - (_pal3A ? 216 : 324);
                Color tint = shape switch
                {
                    1 or 3 or 7 or 10 => Frost,
                    2 or 5 or 8 => Ember,
                    _ => Gold
                };
                float t = Ramp(_offset, -.05f, .16f);
                float reach = .21f + .32f * t;
                Vector3 x = _canvas.Right;
                Vector3 y = _canvas.Up;
                switch (shape)
                {
                    case 0:
                        FacetRay(p - x * reach, x * (2 * reach), .057f, tint, burst);
                        break;
                    case 1:
                    case 8:
                        float s = shape == 1 ? 1 : -1;
                        CrescentCut(p - y * (.22f * s), x * .54f, y * (.24f * s), .3f + .65f * t, 2.28f, .09f, tint, burst);
                        if (shape == 8)
                        {
                            FacetRay(p, y * reach, .087f, Gold, burst);
                        }

                        break;
                    case 2:
                        for (int i = -1; i <= 1; i++)
                        {
                            FacetRay(p + y * (.22f + .08f * i) - x * .22f, (x - y) * reach, .036f, tint, burst);
                        }

                        break;
                    case 3:
                    case 9:
                        for (int i = -1; i <= 1; i += 2)
                        {
                            Vector3 d = shape == 3 ? (x * i + y) * .74f : i == 1 ? x : y;
                            FacetRay(p - d * reach, d * (reach * 2), .048f, tint,
                                _fade * Pulse(_offset - i * .032f, .071f, .25f));
                        }

                        break;
                    case 4:
                        Ripple(Up * .032f, reach, .044f, Ink(tint, burst));
                        Haze(p - y * .22f, reach, .52f, Ink(tint, .58f * burst), t);
                        break;
                    case 5:
                        FacetRay(p + y * .39f, -y * (reach * 1.61f), .105f, tint, burst);
                        break;
                    case 6:
                    case 10:
                        int count = shape == 6 ? 6 : 3;
                        for (int i = 0; i < count; i++)
                        {
                            float a = i * Turn / count + (shape == 6 ? 0 : t * 1.4f);
                            Vector3 d = x * Cos(a) + y * Sin(a);
                            FacetRay(p + d * .061f, d * reach, .053f, tint, burst);
                        }

                        break;
                    case 7:
                        FacetRay(p - (x + y) * reach, (x + y) * (reach * 1.7f), .035f, tint, burst);
                        break;
                    case 11:
                        CrescentCut(p, x * reach, y * (.51f * reach), t * 3, 5.52f, .087f, tint, burst);
                        break;
                }

                Glint(p, .36f, Ink(tint, burst));
                _canvas.Light(p, tint, .31f * burst, 1.03f);
                Spray(p, tint, _offset, 1.13f, 12, _fade);
            }

            private void Missile(float power)
            {
                bool petals = Matches(400, 128);
                bool barb = Matches(344, 113) || Matches(346, 121);
                bool needle = Matches(404, 125) || Matches(405, 118) || _pal3A && _group == 124;
                bool liquid = Matches(402, 122) || Matches(401, 116);
                bool dust = Matches(399, 117);
                bool rock = _pal3A && _group == 127;
                Vector3 p = Up * .42f - _canvas.Forward * .42f;
                Color tone = barb ? Jade : needle || liquid ? Frost : Gold;
                if (Matches(406, 120))
                {
                    // The native nail falls through a pink column. Compress a
                    // ring of fine rays at its foot, then split the ground.
                    float gather = Ramp(_offset, -.53f, 0);
                    float spread = Ramp(_offset, 0, .44f);
                    float flare = power * Pulse(_offset, .58f, .58f);
                    Color edge = new Color(1.4f, .32f, .62f);
                    for (int i = 0; i < 11 && flare > .001f; i++)
                    {
                        Vector3 axis = Radial(Turn * i / 11);
                        Vector3 foot = axis * (.63f - .31f * gather + spread * .53f) + Up * .058f;
                        Vector3 peak = foot + Up * (.23f + Sample(i) * .39f) * (1 - spread);
                        if (spread < .999f)
                            Stroke(foot, peak, .022f, Ink(edge, flare), .07f);
                        if (spread > .001f)
                            Stroke(foot, foot + axis * (.44f * spread), .016f, Ink(Gold, flare), .06f);
                        Glint(foot, .14f, Ink(Pearl, flare));
                    }
                    Spray(Up * .16f, Gold, _offset, 1.56f, 20, power);
                    return;
                }

                if (petals)
                {
                    Swarm(true, power * .72f);
                    return;
                }

                float u = Ramp(_offset, -.08f, .46f);
                float strike = power * Pulse(_offset, .23f, .55f);
                Vector3 x = _canvas.Right;
                Vector3 y = _canvas.Up;
                if (dust || Matches(346, 121))
                {
                    tone = dust ? new Color(1.38f, .17f, .47f) : Jade;
                    MistBank(dust ? new Color(.49f, .16f, .18f) : new Color(.2f, .41f, .06f), power, .37f, .32f);
                    int motes = _canvas.DetailCount(31);
                    for (int i = 0; i < motes; i++)
                    {
                        float age = Repeat(_time * .94f + Sample(i), 1);
                        float a = i * GoldenAngle + age * (dust ? 4.8f : 1.76f);
                        Vector3 d = Radial(a);
                        Vector3 point = p + d * (dust ? .61f - .54f * age : .18f + .22f * Sample(i + 21));
                        point.y += dust ? age * .45f - .26f : .28f * Sin(i + age * 8);
                        float alpha = power * Sin(PI * age);
                        if (dust)
                        {
                            Stroke(point, point + Radial(a - 1.27f) * .093f, .017f, Ink(tone, alpha), .02f);
                        }
                        else
                        {
                            Vector3 wing = d * (.072f * Cos(32 * _time + i));
                            Stroke(point, point + wing + y * .043f, .021f, Ink(Pearl, alpha), .04f);
                            Stroke(point, point - wing + y * .043f, .021f, Ink(Jade, alpha), .04f);
                        }

                        Glow(point, .068f, Ink(tone, alpha));
                    }
                }
                else if (rock)
                {
                    GroundBurst(power);
                    return;
                }
                else if (Matches(402, 122))
                {
                    MistBank(new Color(.34f, .59f, .81f), power, .71f, .62f);
                    for (int i = 0; i < 3; i++)
                    {
                        float r = .21f + u * (.38f + .13f * i);
                        CrescentCut(Up * (.055f + i * u * .28f), x * r, _canvas.Forward * r, i * 2 + u * 5, 4.8f, .11f, Frost, strike);
                    }
                }
                else if (Matches(401, 116))
                {
                    for (int i = 0; i < 14; i++)
                    {
                        Vector3 d = Radial(i * GoldenAngle);
                        Vector3 tip = p + d * (.12f + .51f * u) + Up * (.41f * Sin(PI * u) * Sample(i) - .32f * u);
                        Stroke(tip, tip - d * .13f + Up * (u - .5f) * .21f, .029f, Ink(Frost, strike), .02f);
                        Glint(tip, .117f, Ink(Pearl, strike));
                    }
                }
                else if (_pal3A && _group == 126)
                {
                    tone = Ember;
                    Glow(p, .51f, Ink(Ember, strike));
                    for (int i = 0; i < 4; i++)
                    {
                        Bolt(p, p + Radial(i * 1.61f) * .61f + Up * (Sample(i) - .4f), i * 31, 7, .018f, .089f, Indigo, strike, false);
                    }
                }
                else if (needle || Matches(403, 112))
                {
                    bool nail = Matches(404, 125);
                    bool invisible = Matches(405, 118);
                    int count = nail ? 1 : invisible ? 5 : needle ? 3 : 2;
                    tone = nail ? Jade : Frost;
                    for (int i = 0; i < count; i++)
                    {
                        float dt = _offset - i * .034f;
                        Vector3 d = nail ? -y : (x + y * (invisible ? .21f * (2 - i) : needle ? .31f : -.17f)).normalized;
                        Vector3 tip = p + d * (Ramp(dt, -.17f, .056f) - .78f) + y * ((i - (count - 1) * .5f) * .075f);
                        float alpha = power * Pulse(dt, .19f, .22f);
                        FacetRay(tip - d * .63f, d * .63f, nail ? .077f : needle ? .021f : .045f, tone, alpha);
                        Glint(tip, .131f, Ink(Pearl, alpha));
                    }
                }
                else if (Matches(345, 114) || Matches(397, 119))
                {
                    bool swallow = Matches(345, 114);
                    tone = swallow ? Gold : Indigo;
                    for (int i = 0; i < (swallow ? 2 : 6); i++)
                    {
                        float sign = (i & 1) == 0 ? 1 : -1;
                        float r = swallow ? .45f : .24f + .12f * i;
                        Vector3 axis = swallow ? y * .28f : y * Sin(i * 1.7f) * r + _canvas.Forward * .31f;
                        CrescentCut(p + x * (swallow ? sign * .39f : 0), x * (r * sign), axis,
                            swallow ? 1.39f + u : i + 4 * u, swallow ? 2.69f : 4.1f, .09f, tone, strike);
                        if (swallow)
                        {
                            // Split the hot centre into two retracing, feathered tips.
                            Vector3 tip = p + x * (sign * (.21f + .46f * u)) + y * (.34f * Sin(PI * u));
                            for (int j = 0; j < 4; j++)
                            {
                                Vector3 barbEnd = tip - x * (sign * (.16f + .079f * j)) - y * (.093f * j);
                                Stroke(tip, barbEnd, .026f, Ink(j == 0 ? Pearl : Gold, strike), .032f);
                            }
                            Glint(tip, .21f, Ink(Gold, strike));
                            Haze(tip, .23f, .62f, Ink(new Color(.48f, .21f, .058f), strike * .46f), i + _time);
                        }
                    }
                }
                else
                {
                    int count = barb ? 4 : 5;
                    for (int i = 0; i < count; i++)
                    {
                        float a = Turn * i / count + (barb ? .72f : u * 2.56f);
                        Vector3 d = x * Cos(a) + y * Sin(a);
                        FacetRay(p, d * (.18f + u * .34f), barb ? .077f : .13f, tone, strike);
                        if (barb)
                        {
                            Haze(p + d * .25f, .23f, 1, Ink(Jade, strike * .41f), i + u);
                        }
                    }
                }

                float gleam = Pulse(_offset, .07f, .33f) * _fade;
                Glint(p, .39f, Ink(Pearl, gleam));
                Glow(p, .29f, Ink(tone, gleam * .58f));
                _canvas.Light(p, tone, .27f * gleam, 1.07f);
                Spray(p, tone, _offset, needle ? 1.1f : 1.47f, needle ? 8 : 19, _fade);
            }

            private void Remedy(float power)
            {
                Color tone = _group switch
                {
                    140 or 245 => Ember,
                    139 or 141 or 241 => Frost,
                    142 or 144 or 147 => Indigo,
                    143 or 148 or 240 => Gold,
                    _ => Jade
                };
                Vector3 p = Up * .49f;
                float t = Ramp(_offset, -.46f, .39f);
                float a = _time * 2;
                switch (_group)
                {
                    case 139:
                        // Condensation falls through a crown of blue jets.
                        for (int i = 0; i < 7; i++)
                        {
                            float angle = i * Turn / 7 + a * .44f;
                            Vector3 d = Radial(angle);
                            Vector3 foot = d * .31f + Up * .041f;
                            float h = .49f + .38f * Sample(i) + .31f * Sin(angle * 2);
                            Vector3 tip = foot + Up * h + d * (.19f + .28f * t);
                            Stroke(foot, tip, .113f, Ink(Frost, power * .51f), .01f);
                            Stroke(foot, tip, .017f, Ink(Pearl, power), .01f);
                            Glint(foot, .153f, Ink(Frost, power));
                        }

                        Droplet(p + Up * (.89f - .81f * t), .21f - .13f * t, power);
                        Ripple(Up * .036f, .26f + .61f * t, .032f, Ink(Frost, power));
                        break;
                    case 148:
                        // Ballistic arcs keep the wine spray visibly separate
                        // from the slow, vertical drops of the revival dew.
                        int drops = _canvas.DetailCount(39);
                        for (int i = 0; i < drops; i++)
                        {
                            float u = Repeat(Sample(i) + _time * .78f, 1);
                            Vector3 d = Radial(i * GoldenAngle);
                            float h = .55f + .63f * Sample(i + 9);
                            Vector3 drop = d * (.21f + .64f * u) + Up * (.057f + 4 * h * u * (1 - u));
                            float strength = Sin(u * PI) * power;
                            Vector3 velocity = d * .64f + Up * (4 * h * (1 - u * 2));
                            Glow(drop, .121f, Ink(Gold, strength));
                            Stroke(drop, drop - velocity * .067f, .026f, Ink(Pearl, strength), .021f);
                            if (i % 5 == 0)
                            {
                                Glint(drop, .141f, Ink(Pearl, strength));
                            }
                        }

                        MistBank(new Color(.73f, .34f, .11f), power, .46f, .27f);
                        break;
                    case 140:
                        FireSpiral(power * .91f);
                        for (int i = 0; i < 9; i++)
                        {
                            float u = Repeat(Sample(i) + _time * .88f, 1);
                            Vector3 d = Radial(i * GoldenAngle + u * 2.1f);
                            Vector3 flame = d * (.41f + .16f * u) + Up * (.18f + .64f * u);
                            Card(flame, _canvas.Right * .23f, Up * .39f + d * .16f,
                                Ink(Ember, power * Sin(PI * u) * .57f), ModernBrush.Flame, i + 2 * _time);
                        }

                        break;
                    case 141:
                    case 242:
                    case 243:
                        AntidoteLeaves(power);
                        break;
                    case 142:
                        for (int i = 0; i < 7; i++)
                        {
                            Vector3 d = Radial(Turn * i / 7);
                            Vector3 foot = d * .39f + Up * .041f;
                            float h = (.37f + .59f * Sample(i)) * (.49f + .51f * t);
                            Vector3 tip = foot + (Up + d * .44f) * h;
                            Vector3 seam = foot + (tip - foot) * .51f;
                            Vector3 side = _canvas.Right * .122f;
                            Color core = Ink(new Color(1.06f, .21f, 1.84f), power);
                            Strip(foot, seam, side * .39f, side, Ink(Indigo, power), core, ModernBrush.Silk);
                            Strip(seam, tip, side, Vector3.zero, core, Ink(Pearl, power), ModernBrush.Silk);
                            Stroke(foot, seam + side, .019f, Ink(Indigo, power));
                            Stroke(seam + side, tip, .016f, Ink(Pearl, power), .37f);
                            Stroke(seam - side, tip, .023f, core, .19f);
                            Glint(tip, .157f, Ink(Pearl, power));
                            Glow(foot, .26f, Ink(Indigo, power));
                        }

                        break;
                    case 143:
                        Glow(p, .41f, Ink(Gold, power));
                        Glint(p, .34f, Ink(Pearl, power));
                        for (int i = -1; i <= 1; i += 2)
                        {
                            Vector3 axis = _canvas.Up * (.11f + .39f * t) * i;
                            CrescentCut(p, _canvas.Right * .62f, axis, .1f, 2.94f, .097f, Gold, power);
                            for (int j = 0; j < 9; j++)
                            {
                                float angle = .19f + j * .34f;
                                Vector3 d = _canvas.Right * (.62f * Cos(angle)) + axis * Sin(angle);
                                Stroke(p + d * .19f, p + d, .011f, Ink(Gold, power * .78f), 2.6f);
                                Glow(p + d, .113f, Ink(Pearl, power * .72f));
                            }
                        }

                        break;
                    case 144:
                        AntidoteCoil(power);
                        break;
                    case 146:
                        Card(Up * .053f, Radial(a) * .86f, Radial(a + PI * .5f) * .86f,
                            Ink(Pearl, power * .83f), ModernBrush.Seal, a);
                        for (int i = 0; i < 2; i++)
                        {
                            float angle = a + PI * i;
                            Color pole = i == 0 ? Indigo : Pearl;
                            Vector3 head = p + Radial(angle) * .54f;
                            Glow(head, .26f, Ink(pole, power));
                            Glint(head, .19f, Ink(Pearl, power));
                            CrescentCut(p, Vector3.right * .54f, Vector3.forward * .54f, angle, 2.74f, .111f, pole, power);
                            HealingCurrent(angle, .52f, 1.37f, pole, Frost, power, false);
                        }

                        break;
                    case 145:
                        for (int i = 0; i < 3; i++)
                        {
                            float r = .43f + i * .17f;
                            Vector3 origin = Up * (.19f + i * .29f);
                            CrescentCut(origin, Vector3.right * r, Vector3.forward * r + Up * .23f,
                                i * 2 + 2 * a, 4.71f, .17f, Jade, power);
                            for (int j = 0; j < 7; j++)
                            {
                                float phase = i * 2 + 2 * a + .13f * j;
                                Vector3 point = origin + Radial(phase) * r + Up * (.23f * Sin(phase));
                                Stroke(point, point + Radial(phase - 1.57f) * .17f, .022f, Ink(Frost, power), .04f);
                                Glow(point, .093f, Ink(Jade, power));
                            }
                        }

                        break;
                    case 147:
                    case 241:
                        bool unlock = _group == 241;
                        float radius = unlock ? .35f + .49f * t : .83f - .41f * t;
                        for (int i = 0; i < 4; i++)
                        {
                            Vector3 d = Radial(i * PI * .5f + a);
                            Vector3 foot = d * radius + Up * .074f;
                            Vector3 top = foot + Up * .93f + (unlock ? d * t * .44f : Vector3.zero);
                            FacetRay(foot, top - foot, .117f, tone, power);
                            Glint(foot, .21f, Ink(Pearl, power));
                            if (unlock)
                            {
                                Card(top, _canvas.Right * .19f, _canvas.Up * .19f, Ink(Frost, power * (1 - t)), ModernBrush.Seal, a);
                                Glint(top + d * .21f * t, .18f, Ink(Pearl, power * t));
                            }
                            else
                            {
                                Vector3 next = Radial((i + 1) * PI * .5f + a) * radius;
                                Stroke(foot, next + Up * .074f, .033f, Ink(Gold, power));
                                Stroke(top, next + Up * 1.004f, .021f, Ink(Indigo, power));
                                Glint(top, .19f, Ink(Pearl, power));
                            }
                        }

                        break;
                    case 240:
                        for (int i = -1; i <= 1; i += 2)
                        {
                            Vector3 point = p + _canvas.Right * (.24f * i) - _canvas.Forward * .39f;
                            Bolt(point - Up * .41f, point + Up * .51f, 21 + i, 12, .023f, .053f, Gold, power, true);
                            for (int j = 0; j < 5; j++)
                            {
                                Vector3 start = point + Up * (.17f * j - .32f);
                                Vector3 d = (_canvas.Right * i + Up * .49f) * (.14f + .23f * Sample(j));
                                float pulse = power * Pulse(_offset + .43f - j * .096f, .49f, .66f);
                                Stroke(start, start + d, .032f, Ink(Gold, pulse), .09f);
                                Glint(start + d, .19f, Ink(Pearl, pulse));
                            }
                        }

                        break;
                    case 244:
                        for (int i = 0; i < 4; i++)
                        {
                            float phase = Repeat(.63f * _time + i * .25f, 1);
                            float r = .71f * (1 - phase);
                            Ripple(Up * (.21f + phase * .36f), r, .041f, Ink(Jade, power * Sin(PI * phase)));
                            Glow(p, .49f * phase, Ink(Frost, power * Sin(PI * phase) * .27f));
                        }

                        HealingCurrent(a, .49f, 1.12f, Jade, Pearl, power, true);
                        break;
                    case 245:
                        Vector3 crown = Up * (.97f + .11f * Sin(a));
                        Card(crown, Radial(a) * .58f, Radial(a + PI * .5f) * .58f, Ink(Gold, power), ModernBrush.Seal, a);
                        for (int i = 0; i < 7; i++)
                        {
                            Vector3 point = crown + Radial(i * Turn / 7 + a) * .47f;
                            Stroke(point, point - Up * (.21f + .34f * Sample(i)), .044f, Ink(Ember, power), .02f);
                            Glint(point, .17f, Ink(Gold, power));
                        }

                        Ripple(crown - Up * .13f, .39f, .022f, Ink(Ember, power));
                        break;
                }

                Glint(p, .27f, Ink(Pearl, power * _flash));
                _canvas.Light(p, tone, .29f * power, 1.31f);
            }

            private void AntidoteLeaves(float power)
            {
                bool maple = _group == 141;
                bool vine = _group == 242;
                if (vine)
                {
                    HealingCurrent(_time * 2, .31f, .94f, Jade, Gold, power, true);
                }
                else if (maple)
                {
                    MistBank(new Color(.12f, .33f, .61f), power, .51f, .31f);
                    CrescentCut(Up * .077f, Vector3.right * .71f, Vector3.forward * .71f, _time * 2, 5.37f, .11f, Frost, power);
                }
                else
                {
                    MistBank(new Color(.22f, .45f, .36f), power, .53f, .57f);
                    for (int i = 0; i < 3; i++)
                    {
                        HealingCurrent(_time + i * Turn / 3, .41f, 1.41f, Jade, Gold, power, true);
                    }
                }

                int count = _canvas.DetailCount(vine ? 13 : 19);
                for (int i = 0; i < count; i++)
                {
                    float u = Repeat(Sample(i) + _time * .52f, 1);
                    Vector3 ray = Radial(i * GoldenAngle + u * (vine ? 4 : 2));
                    float r = vine ? .34f : .39f + .24f * Sample(i + 9);
                    Vector3 leaf = ray * (r + .13f * Sin(PI * u)) + Up * (.093f + (maple ? 1 - u : u));
                    float angle = i + 3.81f * u;
                    float size = vine ? .093f : .19f;
                    float alpha = power * Sin(PI * u);
                    for (int j = maple ? -2 : 0; j <= (maple ? 2 : 0); j++)
                    {
                        float turn = angle + j * .69f;
                        Vector3 d = _canvas.Right * Cos(turn) + _canvas.Up * Sin(turn);
                        float scale = size * (1 - Abs(j) * .24f);
                        FacetRay(leaf, d * scale, scale * .21f, maple ? j == 0 ? Gold : Frost : Jade, alpha);
                    }

                    Glow(leaf, size, Ink(maple ? Frost : Jade, alpha * .51f));
                }
            }

            private void AntidoteCoil(float power)
            {
                Vector3 last = default;
                Vector3 side = default;
                Color ink = default;
                int steps = _canvas.DetailCount(58);
                for (int i = 0; i <= steps; i++)
                {
                    float u = (float)i / steps;
                    float a = u * 9.41f + _time * 3;
                    Vector3 d = Radial(a);
                    Vector3 p = d * (.51f + .11f * Sin(a * 2)) + Up * (.074f + .99f * u);
                    Vector3 w = (Up + d * .37f) * (.114f * u);
                    Color next = Ink(Color.Lerp(Indigo, Jade, u * u), power * u);
                    if (i > 0)
                    {
                        Strip(last, p, side, w, ink, next, ModernBrush.Silk);
                        Stroke(last + side, p + w, .018f * u, next);
                    }

                    if (i % 3 == 0)
                    {
                        Glint(p, .14f * u, next);
                    }

                    last = p;
                    side = w;
                    ink = next;
                }

                Glow(last, .28f, Ink(Jade, power));
                Glint(last, .21f, Ink(Pearl, power));
                MistBank(new Color(.19f, .11f, .44f), power, .52f, .34f);
            }

            private void Restraint(float power)
            {
                if (_pal3A && _group == 129)
                {
                    for (int i = 0; i < 4; i++)
                    {
                        float u = Ramp(_windup, .08f * i, .63f + i * .11f);
                        float r = .68f - .37f * u;
                        Vector3 p = Up * (.16f + .19f * i);
                        Ripple(p, r, .039f, Ink(Ember, power));
                        Glint(p + Radial(_time * 6 + i) * r, .18f, Ink(Gold, power));
                    }

                    return;
                }

                bool web = _pal3A && _group == 907;
                bool vine = Matches(384, 94);
                Color tint = vine ? Jade : web ? Frost : Gold;
                float tighten = Ramp(_windup, .29f, 1);
                float reach = web ? .97f - .24f * tighten : .73f;
                for (int i = 0; i < (web ? 10 : 3); i++)
                {
                    float a = web ? Turn * i / 10 : Turn * i / 3;
                    Vector3 last = Radial(a) * reach + Up * .03f;
                    if (web)
                    {
                        Stroke(last, Up * .57f, .006f, Ink(tint, power * .71f));
                        continue;
                    }

                    for (int j = 1; j <= 26; j++)
                    {
                        float u = j / 26f;
                        float radius = .73f - .41f * tighten * u;
                        Vector3 d = Radial(a + (4.71f + 1.15f * tighten) * u);
                        Vector3 p = d * radius + Up * (.03f + u * .83f);
                        Stroke(last, p, .012f, Ink(tint, power * .71f));
                        if (vine && j % 6 == 1)
                        {
                            Stroke(p, p + d * .12f + Up * .077f, .034f, Ink(tint, power), .02f);
                        }

                        if (vine)
                        {
                            Strip(last, p, Up * .039f, Up * .032f, Ink(Jade, power), Ink(Gold, power * .53f), ModernBrush.Silk);
                        }
                        else if (j % 3 == 0)
                        {
                            Glint(p, .096f, Ink(Gold, power));
                        }

                        last = p;
                    }
                }

                if (web)
                {
                    for (int i = 1; i <= 4; i++)
                    {
                        float u = .19f * i;
                        float r = reach * (1 - u);
                        Ripple(Up * (.03f + u * .54f), r, .012f, Ink(Pearl, .61f * power), 10);
                        Glint(Up * (.03f + u * .54f) + Radial(Turn * i * .3f) * r, .13f, Ink(Frost, power));
                    }
                }
            }

            private void Ascent(float power)
            {
                bool phoenix = _group is 527 or 566;
                bool summon = _group is 932 or 936;
                Color tone = phoenix ? Indigo : summon ? Gold : Ember;
                float height = Ramp(_windup, .14f, 1);
                if (summon)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        float r = .91f - .43f * height + i * .081f;
                        Vector3 centre = Up * (.12f + i * .39f);
                        CrescentCut(centre, _canvas.Right * r, _canvas.Forward * r + Up * .41f,
                            3 * _time + i * 2.1f, 5.08f, .13f, Gold, power);
                    }

                    Spray(Up * .51f, Ember, _offset, 2.1f, 29, power);
                }
                else if (phoenix)
                {
                    for (int side = -1; side <= 1; side += 2)
                    {
                        for (int feather = 0; feather < 11; feather++)
                        {
                            float u = feather * .1f;
                            Vector3 basePoint = Up * (.29f + .46f * height) + _canvas.Right * (.19f * side * u);
                            Vector3 end = _canvas.Right * (side * (.41f + .52f * u) * height)
                                + Up * (.39f + height * (.39f + .67f * u * u));
                            FacetRay(basePoint, end - basePoint, .077f, tone, .87f * power);
                            Stroke(basePoint, end, .009f, Ink(Gold, .69f * power), .02f);
                        }
                    }
                }
                else
                {
                    Vector3 last = Radial(_time * 2.37f) * .32f + Up * .041f;
                    int segments = _canvas.DetailCount(49);
                    for (int i = 1; i <= segments; i++)
                    {
                        float u = (float)i / segments;
                        float a = 9.72f * u + _time * 2.37f;
                        Vector3 p = Radial(a) * (.32f + .28f * Sin(PI * u)) + Up * (.041f + 1.61f * u * height);
                        float taper = Sin(PI * u);
                        Stroke(last, p, .081f * taper, Ink(tone, power * .56f));
                        Stroke(last, p, .011f * taper, Ink(Pearl, power * .79f));
                        if (i % 3 == 1)
                        {
                            Glow(p, .072f, Ink(tone, power * taper));
                        }

                        last = p;
                    }
                }

                _canvas.Light(Up * (.22f + height * .53f), tone, power * .31f, 1.63f);
            }

            private void Skylight(float power)
            {
                Color hue = _group == 533 ? Jade : _group is 570 or 606 ? Frost : Gold;
                _canvas.Light(Up * .86f, hue, power * (.17f + .42f * _flash), 1.72f);
                if (_group == 570)
                {
                    Vector3 centre = Up * .67f;
                    Haze(centre, .62f, 1, Ink(new Color(.062f, .068f, .14f), .82f * power), _time);
                    CrescentCut(centre, _canvas.Right * .57f, _canvas.Up * .57f, -_time * 2, 6.19f, .093f, Pearl, power);
                    return;
                }

                if (_group == 606)
                {
                    for (int i = 0; i < 2; i++)
                    {
                        HealingCurrent(_time * 4 + i * PI, .46f, 1.11f, Frost, Pearl, power, false);
                    }

                    return;
                }

                if (_group == 533)
                {
                    Sunbreak(Jade, Pearl, power * .63f, _windup, Ramp(_offset, 0, .57f));
                }
                else
                {
                    Vector3 centre = Up * .69f;
                    for (int i = 0; i < 3; i++)
                    {
                        Vector3 axis = Radial(i * 1.09f + _time);
                        CrescentCut(centre, axis * .69f, Up * .73f, _time + i * 2, 5.94f, .054f, Gold, power);
                    }
                }

                for (int i = 0; i < 19; i++)
                {
                    float u = Repeat(Sample(i) - .63f * _time, 1);
                    Vector3 p = Radial(i * GoldenAngle) * (.26f + .43f * Sample(i + 29));
                    float alpha = Sin(u * PI) * power;
                    Stroke(p + Up * (.031f + u * 1.46f), p + Up * (.37f + u * 1.56f), .026f, Ink(hue, alpha * .72f), .04f);
                    Glint(p + Up * .067f, .107f, Ink(Pearl, alpha * .67f));
                }
            }

            private void GroundBurst(float power)
            {
                float shock = _fade * Pulse(_offset, .073f, .61f);
                float front = Ramp(_offset, -.03f, .49f);
                float radius = .15f + front * .89f;
                if (_group == 108)
                {
                    for (int i = 0; i < 6; i++)
                    {
                        Vector3 d = Radial(Turn * i / 6);
                        Stone(d * .39f + Up * .038f, d * .37f + Up, .21f, .46f * _windup, false, power, i);
                    }

                    Ripple(Up * .18f, .61f, .037f, Ink(Gold, power), 6);
                    return;
                }

                if (_group == 909 || _group == 317)
                {
                    ShearWind(power, front);
                    return;
                }

                if (_group is 904 or 905)
                {
                    for (int i = 0; i < 4; i++)
                    {
                        Vector3 p = Up * (.077f + i * .12f);
                        float r = radius * (1 - i * .13f);
                        CrescentCut(p, Vector3.right * r, Vector3.forward * r, i + front * 5, 4.19f, .092f, Frost, shock);
                    }
                }
                else if (_group is 612 or 613)
                {
                    for (int i = 0; i < 8; i++)
                    {
                        Vector3 p = Up * .044f + Radial(i * PI * .25f) * (.47f + front);
                        FacetRay(p, Up * (.51f + Sample(i)) + p * .33f, .19f, Indigo, power);
                        Haze(p, .49f, 1.3f, Ink(Indigo, power * .46f), _time + i);
                    }
                }
                else if (_group == 479)
                {
                    for (int i = 0; i < 6; i++)
                    {
                        Vector3 d = Radial(i * GoldenAngle);
                        Stone(d * radius + Up * (.12f + .88f * Sin(front * PI)), Up + d, .12f, .26f, false, shock, i);
                    }
                }
                else
                {
                    Card(Up * .047f, Vector3.right * 1.24f, Vector3.forward * 1.24f, Ink(Ember, shock), ModernBrush.Fissure, front);
                }

                Ripple(Up * .026f, radius, .029f, Ink(Gold, shock * .77f));
                for (int i = 0; i < 21; i++)
                {
                    Vector3 d = Radial(i * GoldenAngle);
                    Vector3 p = d * (radius + Sample(i) * .24f);
                    p.y = .044f + .57f * Sample(i + 74) * Sin(front * PI);
                    Stone(p, d + Up, .02f + .05f * Sample(i + 31), .072f, false, shock);
                    Haze(d * radius + Up * .067f, .23f, .61f, Ink(new Color(.46f, .32f, .14f), .54f * shock), i + _time);
                }

                Spray(Up * .16f, Gold, _offset, 1.92f, 28, power);
                _canvas.Light(Up * .26f, Gold, shock * .48f, 1.59f);
            }

            private void Spectre(float power)
            {
                if (_group == 511)
                {
                    for (int i = 0; i < 4; i++)
                    {
                        float u = Repeat(.74f * _time + i * .25f, 1);
                        float alpha = power * Sin(PI * u);
                        Ripple(Up * (.18f + .29f * u), u, .039f, Ink(Indigo, .58f * alpha));
                        CrescentCut(Up * .54f, _canvas.Right * u, _canvas.Up * u, i + _time, 5.7f, .061f, Ember, alpha);
                    }
                }
                else if (_group == 484)
                {
                    CrescentCut(Up * .54f, _canvas.Right * .93f, _canvas.Up * .44f, _time * 6, 4.61f, .073f, Gold, power);
                    Silk(_time * 3, .05f, .58f, .86f, .34f, Gold, power, _flash);
                }
                else if (_group == 488)
                {
                    PeacockTrain(power);
                }
                else
                {
                    for (int i = 0; i <= 22; i++)
                    {
                        float a = .24f + i * (PI - .48f) / 22;
                        Vector3 d = _canvas.Right * Cos(a) + Up * Sin(a);
                        Vector3 p = Up * .24f + d * (.71f + .19f * Sin(_time * 2 + i));
                        Stroke(Up * .29f + d * .21f, p, .028f, Ink(Indigo, .59f * power), .02f);
                        FacetRay(p, d * .42f - Up * .18f, .087f, Indigo, power);
                        Haze(p, .21f, 1.53f, Ink(new Color(.067f, .042f, .092f), power * .47f), i + _time);
                    }
                }
            }

            private void PeacockTrain(float power)
            {
                float spread = Ramp(_windup, .16f, .89f);
                float settle = Ramp(_offset, .09f, .81f);
                Vector3 origin = Up * .11f;
                int count = Max(11, _canvas.DetailCount(19));
                for (int i = 0; i < count; i++)
                {
                    float f = (float)i / (count - 1);
                    float angle = PI * .5f + (f - .5f) * (1.13f + 1.54f * spread);
                    Vector3 d = _canvas.Right * Cos(angle) + _canvas.Up * Sin(angle);
                    Vector3 side = _canvas.Right * Sin(angle) - _canvas.Up * Cos(angle);
                    float length = (.41f + .43f * spread + .22f * Sin(PI * f)) * (i % 2 == 0 ? 1 : .81f);
                    Vector3 edge = origin + d * (length + .16f * settle);
                    Vector3 knee = origin + d * (length * .61f) + side * (.079f * Sin(_time * 3 + i * .43f));
                    Color shaft = Color.Lerp(Frost, Jade, f);
                    Stroke(origin, knee, .014f, Ink(shaft, power));
                    Stroke(knee, edge, .017f, Ink(shaft, power));
                    for (int j = -1; j <= 1; j += 2)
                    {
                        Vector3 barb = knee + side * (.079f * j) + d * .083f;
                        Stroke(knee, barb, .019f, Ink(Jade, power * .69f), .11f);
                        Stroke(barb, edge, .039f, Ink(shaft, power * .69f), .13f);
                    }

                    Vector3 eye = edge + d * .046f;
                    Glow(eye, .144f, Ink(Jade, power * .67f));
                    Color rim = Ink(Gold, power);
                    Color ink = Ink(Jade, power);
                    Color iris = Ink(new Color(.041f, .085f, .46f), power);
                    _canvas.Quad(eye - d * .097f, eye - side * .071f, eye + d * .093f, eye + side * .071f,
                        rim, ink, rim, ink, ModernBrush.Solid);
                    _canvas.Quad(eye - d * .061f, eye - side * .041f, eye + d * .061f, eye + side * .041f,
                        iris, iris, iris, iris, ModernBrush.Solid);
                    Glint(eye + d * .073f, .107f, Ink(Pearl, power * (.49f + .41f * Sin(_time * 4 + i))));
                }

                _canvas.Light(origin + Up * .49f, Jade, .29f * power, 1.61f);
            }

            // Electric restraint and the slowing sand share this effect.
            private void SustainedSnare()
            {
                float power = _fade * Ramp(_offset, -.34f, .19f) * Ramp(_offset, 2.1f, 1.21f);
                if (power < .002f)
                    return;

                float seal = power * Ramp(_offset, .01f, .51f) * Ramp(_offset, 1.88f, .59f);
                Vector3 ground = Up * .051f;
                float turn = _time * .87f + .63f;
                Card(ground, Vector3.right * .81f, Vector3.forward * .81f,
                    Ink(Frost, seal * .88f), ModernBrush.Seal, turn);
                Glow(ground, .79f, Ink(Indigo, seal * .69f));
                for (int i = 0; i < 2; i++)
                {
                    // Leave the central silhouette open. The expansion's
                    // channels lean out further as the charge escapes.
                    float sign = i == 0 ? -1 : 1;
                    Vector3 side = _canvas.Right * sign;
                    float beat = .5f + .5f * Sin(_time * 14.7f + i * 2.31f);
                    float strength = power * (.61f + .39f * beat) * (.59f + .41f * Ramp(_offset, 0, .43f));
                    Vector3 foot = ground + side * (.23f + .052f * Sin(turn * 3 + i));
                    Vector3 tip = foot + Up * (.86f + .27f * beat) + side * (_pal3A ? .63f : .083f);
                    Bolt(foot, tip, 1247 + i * 71, 16, .018f, .24f, Indigo, strength, true);
                    Glow(foot, .33f, Ink(Frost, strength * .68f));
                    Glint(tip, .14f, Ink(Pearl, strength * beat));
                }
            }

            // Charge three grounded contacts in sequence, then discharge
            // through the centre. Keep the actor readable between strikes.
            private void ElectricSnare(float power)
            {
                float gather = Ramp(_windup, .13f, .89f);
                float release = Ramp(_offset, .04f, .71f);
                float radius = .83f - .34f * gather + .33f * release;
                float flash = Pulse(_offset, .16f, .37f);
                float energy = power * (1 - release);
                Vector3 ground = Up * .046f;
                float turn = .87f * _time + .63f * gather;
                Card(ground, Radial(turn) * radius * 1.31f, Radial(turn + PI * .5f) * radius * 1.31f,
                    Ink(Indigo, energy * .89f), ModernBrush.Seal, turn);
                Ripple(ground, radius, .023f, Ink(Frost, energy * .78f), 12);
                Ripple(ground, radius + .18f + .39f * release, .019f, Ink(Indigo, energy * .77f));

                for (int i = 0; i < 3; i++)
                {
                    float beat = _offset + (3 - i) * .17f;
                    float strike = Pulse(beat, .17f, .33f);
                    float charge = energy * (.29f * gather + .71f * strike);
                    if (charge < .002f)
                    {
                        continue;
                    }

                    Vector3 d = Radial(Turn * i / 3 + turn);
                    Vector3 foot = ground + d * radius;
                    Vector3 elbow = foot + Up * (.39f + .21f * Sample(i)) + d * .13f;
                    Vector3 tip = Up * (.93f + .26f * Sample(i + 3)) + d * .33f;
                    Bolt(foot, elbow, 43 * i, 8, .021f, .16f, Indigo, charge, false);
                    Bolt(elbow, tip, 43 * i + 7, 8, .017f, .13f, Indigo, charge, false);
                    Glint(foot, .29f, Ink(Pearl, charge));
                    Glow(foot, .31f, Ink(Frost, charge * .67f));
                    Haze(foot + Up * .091f, .39f, .68f, Ink(Indigo, .32f * charge), i + _time);
                }

                if (flash > .002f)
                {
                    Vector3 high = Up * 2.19f + _canvas.Right * .23f;
                    Vector3 knee = Up * 1.13f - _canvas.Right * .19f;
                    Bolt(high, knee, 474, 10, .028f, .21f, Indigo, power * flash, false);
                    Bolt(knee, ground + _canvas.Right * .16f, 577, 15, .034f, .26f, Indigo, power * flash, true);
                    Glow(knee, .31f, Ink(Frost, power * flash * .47f));
                }

                int grains = _canvas.DetailCount(26);
                for (int i = 0; i < grains; i++)
                {
                    float life = Repeat(Sample(i) + .69f * _time, 1);
                    Vector3 d = Radial(i * GoldenAngle + turn);
                    Vector3 p = ground + d * (radius + .18f * Sample(i + 91)) + Up * (.39f * life);
                    float alpha = energy * gather * Sin(PI * life);
                    Stroke(p, p - Up * .077f, .012f, Ink(Frost, alpha), .04f);
                    Glow(p, .061f, Ink(Pearl, alpha));
                }

                Spray(ground, Frost, _offset, 1.36f, 21, power);
                _canvas.Light(Up * .43f, Indigo, power * (.21f + .57f * flash), 1.38f);
            }

            private void Fracture(float power)
            {
                if (Matches(362, 79))
                {
                    ElectricSnare(power);
                }
                else if (Matches(364, 86))
                {
                    float open = Ramp(_offset, -.09f, .51f);
                    for (int i = 0; i < 13; i++)
                    {
                        Vector3 d = Radial(i * GoldenAngle);
                        Vector3 p = d * (.34f + open * (.25f + .42f * Sample(i))) + Up * (.16f + .63f * Sample(i + 34));
                        FacetRay(p, d * .31f * open + Up * .17f, .071f, Frost, power);
                    }
                }
                else
                {
                    if (_group == 361)
                    {
                        FireSpiral(power);
                        return;
                    }

                    Color tint = Gold;
                    OrbitingCharm(power, _windup, false);
                    for (int i = 0; i < 18; i++)
                    {
                        float u = Repeat(_time * .66f + Sample(i), 1);
                        Vector3 p = Radial(i * GoldenAngle + u * 2) * (.13f + .31f * u) + Up * (.12f + .76f * u);
                        Glint(p, .11f, Ink(tint, power * Sin(PI * u)));
                    }
                }
            }

            private void SceneFinish()
            {
                float power = Ramp(_time, 0, .17f) * _fade;
                if (_pal3A ? _group is 178 or 179 or 194 or 198 or 201 or 283 or 356 : _group is 83 or 175)
                {
                    Color haze = _pal3A ? new Color(.64f, .72f, .69f) : new Color(.36f, .49f, .58f);
                    MistBank(haze, power * .57f, .2f, .22f);
                }
                else if (_pal3A ? _group is 157 or 299 or 318 or 345 or 351 or 365 or 189 or 362 or 373 or 377 or 381 or 385 : _group is 265 or 451)
                {
                    Inscription(power);
                }
                else if (_pal3A && _group is 333 or 335 or 400 or 401)
                {
                    float release = Ramp(_windup, .16f, 1);
                    Vector3 p = Up * (.23f + .68f * release);
                    for (int i = 0; i < 16; i++)
                    {
                        Vector3 d = Radial(i * GoldenAngle + .42f * _time);
                        Vector3 edge = p + d * (.19f + Sample(i) * release);
                        Stroke(p + d * .064f, edge, .009f, Ink(i % 2 == 0 ? Indigo : Ember, power * .47f), .04f);
                        Glint(edge, .066f, Ink(Pearl, power * .6f));
                    }
                }
                else if (_pal3A && _group is 9 or 230 or 314 or 367)
                {
                    SceneElement(ModernMotif.Fire);
                }
                else
                {
                    Drift(power);
                }
            }

            private void MistBank(Color tint, float power, float radius, float size)
            {
                for (int i = 0; i < 15; i++)
                {
                    float age = Repeat(.49f * _time + Sample(i), 1);
                    Vector3 p = Radial(i * GoldenAngle + age * .92f) * (radius * (.56f + .48f * age));
                    p.y = .08f + age * .66f;
                    Haze(p, size, 1.23f, Ink(tint, .43f * power * Sin(PI * age)), i + .51f * _time);
                }
            }

            private void Inscription(float power)
            {
                Color tone = _pal3A && _group is 345 or 351 or 318 ? new Color(1.13f, .26f, 1.12f) : Frost;
                for (int i = 0; i < 5; i++)
                {
                    float a = Turn * i / 5 + _time * .54f;
                    float u = Repeat(.41f * _time + i * .2f, 1);
                    Vector3 p = Radial(a) * .45f + Up * (.056f + u * .43f);
                    Glint(p, .13f, Ink(tone, power * Sin(PI * u) * .84f));
                    Stroke(p, p + Up * .19f, .013f, Ink(tone, power * Sin(PI * u) * .43f), .02f);
                }

                Ripple(Up * .028f, .46f, .014f, Ink(tone, power * .47f));
            }

            private void Drift(float power)
            {
                bool ascending = _pal3A && _group is 407 or 411;
                Color tint = !_pal3A && _group == 275 ? Ember : ascending ? Gold : Jade;
                for (int i = 0; i < 24; i++)
                {
                    float u = Repeat(.41f * _time + Sample(i), 1);
                    float radius = .21f + .49f * (ascending ? u : 1 - u);
                    Vector3 p = Radial(i * GoldenAngle + 1.44f * u) * radius + Up * (.27f + (ascending ? 1.29f : .46f) * u);
                    float alpha = power * Sin(u * PI);
                    Glow(p, .047f, Ink(tint, alpha * .63f));
                    Stroke(p, p + Up * .064f, .007f, Ink(Pearl, .47f * alpha), .12f);
                }
            }
        }
    }
}
