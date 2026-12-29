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
            public bool Story(ModernMotif motif, bool battle)
            {
                if (battle)
                {
                    if (ModernEffectCatalog.IsElementWheel(_group, _pal3A))
                    {
                        ElementWheel(_group - 102);
                        return true;
                    }

                    return false;
                }

                if (Ritual())
                    return true;

                Tale();
                SceneDetails();
                switch (motif)
                {
                    case ModernMotif.Dream:
                        Dream();
                        break;
                    case ModernMotif.Mandala:
                        Mandala();
                        break;
                    case ModernMotif.Wraith:
                        Wraith();
                        break;
                    case ModernMotif.Flare:
                        Flare();
                        break;
                    case ModernMotif.Thunder:
                    case ModernMotif.Fire:
                    case ModernMotif.Wind:
                    case ModernMotif.Heal:
                    case ModernMotif.Earth:
                    case ModernMotif.Poison:
                        SceneElement(motif);
                        break;
                    default:
                        return false;
                }

                return true;
            }

            private static Color ElementColor(int element) => element switch
            {
                0 => Frost,
                1 => Ember,
                2 => Indigo,
                3 => Jade,
                _ => Gold
            };

            // The five spirit wheel changes the field. Five fixed-order seats
            // gather into one attribute before its front spreads across the floor.
            private void ElementWheel(int element)
            {
                float energy = _fade * Ramp(_windup, 0, .39f);
                float gather = Ramp(_windup, .56f, 1);
                float spread = Ramp(_offset, -.1f, .94f);
                Color active = ElementColor(element);
                WheelRelease(element, energy, gather, spread);
                float rotation = Turn * (.8f * gather - element * .2f);
                float radius = .62f - .46f * gather + spread;
                Ripple(Up * .024f, radius, .035f, Ink(active, energy * .69f));
                for (int i = 0; i < 5; i++)
                {
                    bool selected = element == i;
                    Color tint = Color.Lerp(ElementColor(i), active, gather);
                    float angle = rotation + Turn * i / 5;
                    float alpha = energy * (selected ? .94f : .63f * (1 - spread));
                    Vector3 p = Radial(angle) * radius + Up * .089f;
                    Vector3 next = Radial(angle + Turn / 5) * radius + Up * .089f;
                    Stroke(p, next, .009f, Ink(tint, .57f * alpha));
                    Ripple(p, selected ? .158f : .081f, .015f, Ink(tint, alpha), 24);
                    Glint(p, selected ? .31f : .14f, Ink(tint, alpha));
                    Vector3 focus = Up * (.51f + .33f * spread);
                    Stroke(p, focus, selected ? .027f : .013f, Ink(tint, alpha * gather), 0);
                }

                for (int i = 0; i < 20; i++)
                {
                    float u = Repeat(Sample(i) + .88f * _time, 1);
                    float a = GoldenAngle * i + u * 1.25f;
                    Vector3 p = Radial(a) * (.28f + spread * .73f + .36f * Sample(i + 31));
                    float alpha = energy * Sin(PI * u);
                    switch (element)
                    {
                        case 0:
                            Droplet(p + Up * (u * .83f), .041f, alpha);
                            Ripple(p + Up * .025f, .21f * u, .014f, Ink(active, alpha * .59f), 16);
                            break;
                        case 1:
                            Vector3 axis = Up * (.12f + .22f * gather * u);
                            Card(p + axis, _canvas.Right * .14f, axis, Ink(active, alpha * .71f), ModernBrush.Flame, i + _time);
                            Glow(p + axis * 2, .059f, Ink(Gold, alpha));
                            break;
                        case 2:
                            if (i % 4 == 0)
                            {
                                Bolt(p + .08f * Up, Up * .54f, i * 76, 11, .018f, .09f, active, alpha, false);
                            }

                            break;
                        case 3:
                            Vector3 leaf = p + Up * (.12f + .95f * u);
                            Vector3 axis2 = Radial(a + .5f * PI);
                            Stroke(leaf, leaf - axis2 * .39f, .017f, Ink(active, alpha), .03f);
                            Card(leaf, axis2 * .054f, Up * (.018f * Sin(Turn * u)), Ink(Jade, alpha), ModernBrush.Solid);
                            break;
                        case 4:
                            Stone(p + Up * (.13f + .21f * u), Radial(a) + Up, .052f, .079f, false, alpha);
                            break;
                    }
                }

                _canvas.Light(Up * .54f, active, energy * (.28f + .39f * _flash), 1.84f);
            }

            // Match the iris heights of the original memory grids in both games.
            private void Dream()
            {
                bool returning = Matches(278, 389);
                Color tint = _pal3A ? new Color(1.46f, .16f, .18f) : Frost;
                Vector3 centre = Up * (_pal3A ? 1.35f : .81f);
                float energy = _fade * Ramp(_time, 0, .49f);
                float direction = returning ? -1 : 1;
                for (int i = 0; i < 46; i++)
                {
                    float phase = Repeat(_time * .29f + Sample(i), 1);
                    float age = returning ? phase : 1 - phase;
                    float radius = .28f + age * (.43f + .72f * Sample(i + 61));
                    float a = GoldenAngle * i + phase * direction * 2.67f;
                    Vector3 ray = _canvas.Right * Cos(a) + _canvas.Up * Sin(a);
                    Vector3 p = centre + ray * radius + _canvas.Forward * (age * .72f);
                    float alpha = Sin(PI * age) * energy;
                    if (i < 13)
                    {
                        Haze(p, .39f, .86f, Ink(tint, .14f * alpha), i + _time * .43f);
                    }

                    Stroke(p, p - ray * (.26f * direction), .009f, Ink(tint, .39f * alpha), .09f);
                    Glint(p, .068f, Ink(Pearl, .64f * alpha));
                }

                _canvas.Light(centre, tint, energy * .18f, 1.51f);
            }

            private void Mandala()
            {
                bool seals = _pal3A && _group is 91 or 172 or 173 or 570;
                float growth = Ramp(_time, 0, .62f);
                float power = growth * _fade;
                float direction = _group is 260 or 173 ? -1 : 1;
                int count = seals ? 12 : 5;
                float radius = (seals ? .81f : 1.17f) * growth;
                Card(Up * .041f, Vector3.right * radius, Vector3.forward * radius,
                    Ink(seals ? Jade : Frost, .62f * power), ModernBrush.Seal, direction * _time * .39f);
                for (int i = 0; i < count; i++)
                {
                    float angle = Turn * i / count + _time * direction * .62f;
                    Vector3 radial = Radial(angle);
                    float height = seals ? .25f + .41f * Repeat(.46f * _time + .25f * i, 1) : .036f;
                    Vector3 p = radial * ((seals ? .53f : .91f) * growth) + Up * height;
                    Color tint = seals ? i % 2 == 0 ? Frost : Jade : ElementColor(i);
                    float alpha = power * (.56f + .21f * Sin(_time * 4 - angle));
                    if (seals)
                        alpha *= Sin(PI * Repeat(.46f * _time + .25f * i, 1));
                    Glint(p, .17f, Ink(tint, alpha));
                    if (!seals)
                    {
                        Ripple(p, .092f, .011f, Ink(tint, alpha), 20);
                    }

                    for (int j = 0; j < 5; j++)
                    {
                        float u = Repeat(_time * .59f + Sample(5 * i + j), 1);
                        Vector3 q = p + radial * (.069f * Sin(PI * u)) + Up * (.71f * u);
                        Stroke(q, q + Up * (.13f * direction), .007f, Ink(tint, alpha * Sin(PI * u)), .02f);
                    }
                }

                _canvas.Light(Up * .34f, Frost, power * .19f, 1.37f);
            }

            private void Wraith()
            {
                bool converge = Matches(266, 323);
                bool free = Matches(270, 322);
                Color core = converge ? Ember : free ? Frost : new Color(1, .05f, .74f);
                float power = _fade * Ramp(_time, 0, .23f);
                // M14 hands the wraith from each party member to You Niang after two seconds.
                // Keep the spiral close to its actor and let the original sprites finish alone.
                bool transfer = _pal3A && (free || converge);
                if (transfer && free)
                    power *= 1 - Ramp(_time, 1.45f, 2f);
                if (power <= 0)
                    return;
                for (int i = 0; i < 13; i++)
                {
                    float phase = Repeat(.43f * _time + Sample(i), 1);
                    float u = converge ? 1 - phase : phase;
                    float a = GoldenAngle * i + u * 2.1f;
                    float radius = transfer ? .08f + .12f * Sin(PI * u) : .18f + .33f * Sin(PI * u);
                    Vector3 p = Radial(a) * radius + Up * (.06f + 1.16f * u);
                    float alpha = power * Sin(PI * u);
                    Haze(p, .24f, 1.4f, Ink(new Color(.078f, .018f, .117f), .49f * alpha), _time * .53f + i);
                    Glow(p, .064f, Ink(core, alpha * .66f));
                    Vector3 last = p;
                    for (int k = 1; k <= 9; k++)
                    {
                        float t = k / 9f;
                        float trail = (converge ? 1 : -1) * t;
                        Vector3 q = Radial(a + trail * .67f) * radius;
                        q.y = Max(.018f, p.y + trail * .35f);
                        Stroke(last, q, .019f * (10 - k) / 9f, Ink(core, alpha * .49f), (9 - k) / (10f - k));
                        last = q;
                    }
                }
            }

            // Callback groups may keep drawing well after their one-second
            // sound marker. Use the visible child's envelope in those cases.
            private void SceneDetails()
            {
                if (_pal3A)
                {
                    return;
                }

                float power = _fade * Ramp(_time, 0, .16f);
                switch (_group)
                {
                    case 12:
                    case 15:
                        FallingRings();
                        break;
                    case 98:
                    case 263:
                    case 314:
                        DriftingCinders(power);
                        break;
                    case 240:
                    case 454:
                        SkyTrails();
                        break;
                    case 339:
                        VenomPool();
                        break;
                }
            }

            private void FallingRings()
            {
                bool gold = _group == 12;
                float power = Ramp(_time, 0, .31f) * _fade;
                Color tint = gold ? Gold : Frost;
                for (int i = 0; i < 3; i++)
                {
                    float u = Repeat(_time * .57f - i / 3f, 1);
                    float h = gold ? 1.62f : .032f;
                    float radius = .24f + .87f * u;
                    float alpha = power * Sin(PI * u);
                    Vector3 centre = Up * h;
                    Ripple(centre, radius, .027f, Ink(tint, .61f * alpha));
                    for (int j = 0; j < 6; j++)
                    {
                        float angle = Turn * j / 6 + _time * 1.7f + i;
                        Vector3 p = centre + Radial(angle) * radius;
                        Vector3 tail = Radial(angle - .28f) * radius + Up * (h + .08f);
                        Stroke(p, tail, .014f, Ink(tint, alpha), .03f);
                        Glint(p, .138f, Ink(tint, alpha * .81f));
                    }
                }
            }

            private void DriftingCinders(float power)
            {
                bool blue = _group == 314;
                bool shock = _group == 263;
                bool rising = _group == 98;
                if (blue)
                {
                    power = Ramp(_time, 0, .43f) * Ramp(_time, 4, 3.1f);
                }

                Color hue = blue ? Frost : shock ? Pearl : rising ? Ember : Gold;
                Color smoke = blue ? new Color(.089f, .24f, .34f) : new Color(.21f, .19f, .31f);
                for (int i = 0; i < 27; i++)
                {
                    float u = Repeat(_time * (shock ? .96f : .58f) + Sample(i), 1);
                    float angle = i * GoldenAngle + u * (rising ? 4.6f : 1.76f);
                    float alpha = power * Sin(PI * u);
                    float radius = shock ? .29f + .69f * u : .23f + Sample(i + 57) * .43f;
                    Vector3 p = Radial(angle) * radius + Up * (.13f + u * (rising ? 1.62f : .99f));
                    if (i < 8 && !rising)
                    {
                        Haze(p, blue ? .34f : .24f, 1.22f, Ink(smoke, alpha * (blue ? .51f : .27f)), _time + i);
                    }

                    Vector3 d = Radial(angle + PI * .5f) * .08f + Up * (rising ? .27f : .074f);
                    Stroke(p, p - d, .014f, Ink(hue, .76f * alpha), .03f);
                    Glint(p, .092f + Sample(i + 89) * .057f, Ink(hue, alpha));
                }
            }

            private void SkyTrails()
            {
                bool fan = _group == 454;
                float power = Ramp(_time, 0, .19f) * (fan ? Ramp(_time, 3, 2.31f) : Ramp(_time, 2.08f, 1.32f));
                if (power < .001f)
                {
                    return;
                }

                Color tint = fan ? Gold : Frost;
                for (int i = 0; i < 16; i++)
                {
                    Vector3 d = Radial(Turn * i / 16);
                    Vector3 p = default;
                    float angle = i * GoldenAngle;
                    float age = Repeat(_time * .74f + Sample(i), 1);
                    float strength = fan ? power * Sin(PI * age) : power;
                    for (int j = 0; j <= 16; j++)
                    {
                        float u = j / 16f;
                        float t = Max(0, _time - (1 - u) * .45f);
                        Vector3 next;
                        if (fan)
                        {
                            float f = age * (.59f + .41f * u);
                            next = Radial(angle + .91f * f) * (.14f + 1.71f * f) + Up * (1.33f - 1.21f * f);
                        }
                        else
                        {
                            // Follow the horizontal focus and launch velocity
                            // of the sixteen beams as they leave the actor.
                            Vector3 focus = new Vector3(-2.97f, 0, 2.97f);
                            Vector3 launch = new Vector3(.81f, 1.62f, -.81f);
                            next = d * (1.08f * Cos(t)) + focus * (1 - Cos(t)) + launch * Sin(t);
                        }

                        if (j > 0)
                        {
                            Stroke(p, next, .035f * u, Ink(tint, strength * u * .82f), .91f);
                        }

                        p = next;
                    }

                    Glint(p, .21f, Ink(Pearl, .81f * strength));
                }
            }

            private void VenomPool()
            {
                float power = Ramp(_time, 0, .27f) * Ramp(_time, 3.47f, 2.43f);
                Color venom = new Color(.54f, 1.21f, .093f);
                Color mist = new Color(.133f, .32f, .059f);
                if (power < .001f)
                {
                    return;
                }

                for (int i = 0; i < 29; i++)
                {
                    float u = Repeat(.57f * _time + Sample(i), 1);
                    float a = GoldenAngle * i + .36f * u;
                    Vector3 foot = Radial(a) * (.29f + .58f * Sample(i + 43)) + Up * .147f;
                    float size = .036f + .053f * Sample(i + 31);
                    float alpha = power * Sin(PI * u);
                    Vector3 p = foot + Up * (size + .37f * u * u);
                    if (i < 11)
                    {
                        Haze(p, .34f, .89f + u, Ink(mist, alpha * .53f), i + .59f * _time);
                    }

                    if (i % 3 == 0)
                    {
                        Ripple(foot, .27f * u, .016f, Ink(venom, alpha * .66f), 20);
                    }

                    Card(p, _canvas.Right * size, _canvas.Up * size, Ink(mist, .93f * alpha), ModernBrush.Mist);
                    Glow(p, size * 1.31f, Ink(venom, .53f * alpha));
                    Glint(p + (_canvas.Up - _canvas.Right) * (size * .32f), size * .74f, Ink(Pearl, alpha));
                }

                _canvas.Light(Up * .29f, venom, power * .21f, 1.43f);
            }

            private void Flare()
            {
                bool shock = _pal3A ? _group is 181 or 182 or 186 or 359 : _group is 14 or 262 or 263 or 450 or 456;
                bool pillar = _group == 254 || (_pal3A ? _group is 29 or 289 or 316 : _group is 6 or 453 or 455 or 458);
                bool warm = _group == 254 || (_pal3A ? _group is 170 or 289 : _group is 12 or 256 or 455 or 456);
                Color tint = warm ? Gold : _pal3A && _group is 359 or 404 ? Jade : Frost;
                float height = _pal3A ? _group is 181 or 182 ? .21f : _group == 187 ? .88f : .57f
                    : _group == 12 ? 1.62f : _group == 224 ? .68f : .46f;
                Vector3 centre = Up * height;
                float fade = _fade * Ramp(_time, 0, .13f);
                if (shock)
                {
                    float age = _time - .09f;
                    if (age < 0)
                        return;
                    Spray(centre, tint, age, 1.33f, 24, fade * .8f);
                    Glint(centre, .49f, Ink(Pearl, fade * Ramp(age, .26f, 0)));
                }
                else
                {
                    bool mote = _pal3A
                        ? _group is 170 or 171 or 174 or 177 or 202 or 217 or 257 or 281 or 285 or 287
                        : _group is 224 or 257 or 331 or 332;
                    if (_pal3A && _group == 316)
                    {
                        // The pale cylinder carries two rising ribbons of light.
                        for (int side = 0; side < 2; side++)
                        {
                            float turn = _time * 2.43f + side * PI;
                            Vector3 previous = Radial(turn) * .57f;
                            for (int step = 1; step <= 32; step++)
                            {
                                float u = step / 32f;
                                Vector3 point = Radial(turn - u * Turn) * (.57f + u * .15f) + Up * (u * 2.19f);
                                float alpha = fade * Sin((step - .5f) / 32f * PI);
                                Stroke(previous, point, .032f, Ink(side == 0 ? Gold : Frost, alpha));
                                if (step % 4 == 0)
                                    Glint(point, .117f, Ink(Pearl, alpha));
                                previous = point;
                            }
                        }
                    }

                    int count = pillar ? 24 : mote ? 22 : 14;
                    if (mote)
                    {
                        if (!_pal3A)
                        {
                            centre = Up * (_group == 257 ? .61f : .68f);
                            height = centre.y;
                        }

                        if (_pal3A && _group == 170)
                        {
                            tint = new Color(1.48f, .19f, .68f);
                        }

                        if (_pal3A && _group == 287)
                        {
                            tint = Gold;
                        }
                    }

                    for (int i = 0; i < count; i++)
                    {
                        float u = Repeat(_time * .73f + Sample(i), 1);
                        Vector3 p = Radial(i * GoldenAngle + u) * (.16f + .23f * Sample(i + 29));
                        p.y = pillar ? .07f + 1.29f * u : height + (u - .46f) * .52f;
                        float alpha = fade * Sin(PI * u) * .53f;
                        if (mote)
                        {
                            Color hue = !_pal3A && _group is 224 or 332 && i % 2 == 0 ? Jade : tint;
                            Vector3 drift = Radial(i * GoldenAngle + u + .5f * PI);
                            Stroke(p, p - drift * .12f - Up * .061f, .013f, Ink(hue, alpha), .03f);
                            Glint(p, .118f, Ink(hue, alpha * 1.26f));
                        }
                        else
                        {
                            Stroke(p, p + Up * (pillar ? .26f : .047f), .008f, Ink(tint, alpha), .13f);
                            Glow(p, .038f, Ink(tint, alpha));
                        }
                    }

                    Glint(centre, .34f, Ink(tint, fade * .43f * Pulse(_offset, .47f, .64f)));
                }

                _canvas.Light(centre, tint, (shock ? .26f * Ramp(_time - .09f, .39f, 0) : .12f) * fade, 1.12f);
            }

            private void SceneElement(ModernMotif motif)
            {
                float power = _fade * Ramp(_time, 0, .19f);
                if (motif == ModernMotif.Wind)
                {
                    Color tint = _pal3A && _group is 330 or 331 ? Indigo : Jade;
                    Silk(_time * 3.14f, .093f, .63f, .76f, .21f, tint, power * .61f, .04f);
                }
                else if (motif == ModernMotif.Thunder)
                {
                    for (int i = 0; i < 4; i++)
                    {
                        Vector3 d = Radial(GoldenAngle * i + .86f * _time);
                        Bolt(d * .23f + Up * .08f, d * .4f + Up * .91f, i * 83, 11, .009f, .057f, Indigo, power * .76f, false);
                    }

                    _canvas.Light(Up * .54f, Indigo, .29f * power, 1.13f);
                }
                else if (motif == ModernMotif.Fire)
                {
                    for (int i = 0; i < 26; i++)
                    {
                        float u = Repeat(.53f * _time + Sample(i), 1);
                        Vector3 p = Radial(i * GoldenAngle + u) * (.14f + .38f * Sample(i + 36)) + Up * (.024f + 1.16f * u);
                        float alpha = power * Sin(PI * u);
                        if (i < 6)
                        {
                            Haze(p, .21f, 1.49f, Ink(new Color(.43f, .12f, .054f), .31f * alpha), _time + i);
                        }

                        Glow(p, .047f, Ink(Ember, alpha));
                        Stroke(p, p - Up * .067f, .007f, Ink(Gold, .78f * alpha), .06f);
                    }

                    _canvas.Light(Up * .36f, Ember, .26f * power, 1.49f);
                }
                else if (motif == ModernMotif.Heal)
                {
                    for (int i = 0; i < 23; i++)
                    {
                        float u = Repeat(.63f * _time + Sample(i), 1);
                        Vector3 p = Radial(i * GoldenAngle + u * 2) * .35f + Up * (.04f + .92f * u);
                        Droplet(p, .031f, Sin(PI * u) * power);
                    }

                    Ripple(.032f * Up, .46f, .017f, Ink(Jade, .54f * power));
                }
                else
                {
                    Color tint = motif == ModernMotif.Poison ? new Color(.27f, .42f, .035f) : new Color(.45f, .29f, .19f);
                    for (int i = 0; i < 13; i++)
                    {
                        float u = Repeat(.51f * _time + Sample(i), 1);
                        Vector3 p = Radial(i * GoldenAngle) * (.13f + .53f * u) + Up * (.049f + .22f * u);
                        Haze(p, .24f, .79f, Ink(tint, .41f * Sin(PI * u) * power), _time + i);
                    }
                }
            }
        }
    }
}
