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
            public void MonsterEvent()
            {
                float power = _fade * Ramp(_time, 0, .18f) * Ramp(_offset, .87f, .13f);
                switch (_group)
                {
                    case 321:
                        Possession(power * .53f, _windup);
                        MistBank(new Color(.57f, .22f, .56f), power, .43f, .28f);
                        break;
                    case 324:
                        Glow(Up * .83f, .23f, Ink(Indigo, power));
                        Ripple(Up * .036f, .59f - .46f * _windup, .037f, Ink(Ember, .66f * power));
                        break;
                    case 325:
                        FireFront(power, _flash);
                        break;
                }
            }

            // Only root groups reach this hook. A callback can move the camera or
            // start dozens of children without triggering a second finale.
            private bool Supplement(bool battle)
            {
                if (!battle)
                {
                    if (_pal3A ? _group is 175 or 176 or 205 or 206 or 209 or 292 or 297 or 424 : _group == 98)
                    {
                        Apparition();
                        return true;
                    }

                    return false;
                }

                if (ModernEffectCatalog.CinematicPeak(_group, _pal3A).HasValue)
                {
                    Finale();
                    return true;
                }

                if (!_pal3A)
                {
                    return false;
                }

                float power = _fade * Ramp(_time, 0, .18f) * Ramp(_offset, .87f, .13f);
                switch (_group)
                {
                    case 559:
                        // The boss retains the animated stone claw. Dust and thin
                        // glowing fractures spread out from its foot.
                        Card(Up * .037f, Vector3.right, Vector3.forward, Ink(Ember, power), ModernBrush.Fissure, _time);
                        MistBank(new Color(.29f, .21f, .16f), power, .62f, .29f);
                        for (int i = 0; i < 8; i++)
                        {
                            Vector3 root = Radial(i * GoldenAngle) * .17f + Up * .033f;
                            Vector3 knee = root + Radial(i * GoldenAngle + .41f) * (.34f * _windup);
                            Vector3 end = knee + Radial(i * GoldenAngle - .32f) * (.51f * _windup);
                            Stroke(root, knee, .016f, Ink(Gold, .61f * power), .66f);
                            Stroke(knee, end, .011f, Ink(Ember, .67f * power), .02f);
                        }

                        break;
                    case 605:
                        TransformationLights();
                        break;
                    case 89:
                    case 90:
                        SwordRain(_group == 90, power);
                        if (_group == 89)
                        {
                            FacetRay(Up * 1.8f, -Up * (1.71f * _windup), .077f, Frost, power);
                        }
                        else
                        {
                            Ripple(Up * .054f, .81f + .46f * _windup, .037f, Ink(Indigo, power));
                        }

                        break;
                    case 281:
                        MistBank(new Color(.41f, .59f, .29f), power, .52f, .41f);
                        HealingCurrent(_time, .31f, .75f, Jade, Gold, power, false);
                        break;
                    case 288:
                        for (int i = 0; i < 5; i++)
                        {
                            float a = Turn * i / 5 + _time;
                            float r = .59f - _windup * .28f;
                            CrescentCut(Up * (.08f + i * .13f), Vector3.right * r, Vector3.forward * r + Up * .21f,
                                a, 2.74f, .071f, ElementColor(i), power);
                        }

                        break;
                    case 290:
                        HealingMotes(Frost, Jade, power, _windup, Ramp(_offset, 0, .57f), true);
                        CloudStep(power, _windup);
                        break;
                    case 295:
                        Lotus(new Color(1.42f, .11f, .32f), Gold, power, _windup);
                        break;
                    case 404:
                        FacetRay(Up * 1.61f, -Up * (1.43f * _windup), .096f, Jade, power);
                        Spray(Up * .16f, Frost, _offset, 1.49f, 17, power);
                        break;
                    case 318:
                        BattleSpirit(power, _windup);
                        break;
                    case 319:
                        GoldenGuard(power, _windup);
                        break;
                    case 352:
                        HealingCurrent(_time * 3, .45f, 1.21f, Frost, Pearl, power, true);
                        break;
                    case 353:
                        HealingMotes(Indigo, Pearl, power, _windup, Ramp(_offset, 0, .57f), true);
                        Ripple(Up * .057f, .22f + _windup * .37f, .028f, Ink(Frost, power));
                        break;
                    case 357:
                        Possession(power, _windup);
                        break;
                    case 594:
                        for (int i = 0; i < 3; i++)
                        {
                            float dt = _offset + .18f * (2 - i);
                            Vector3 p = Up * (.34f + i * .15f);
                            Vector3 slash = _canvas.Right * .54f + _canvas.Up * (i == 1 ? .41f : -.34f);
                            Haze(p, .52f, .76f, Ink(Indigo, power * .31f), i + _time);
                            FacetRay(p - slash, slash * 2, .073f, Frost, power * Pulse(dt, .1f, .32f));
                        }

                        break;
                    case 336:
                        CloudStep(power, _windup);
                        break;
                    case 337:
                        MistBank(new Color(.46f, .32f, .21f), power, .72f, .48f);
                        ShearWind(power, _windup);
                        break;
                    case 343:
                    case 368:
                    case 369:
                    case 370:
                    case 371:
                    case 372:
                    case 420:
                    case 421:
                    case 424:
                    case 425:
                        ChargedStrike(power);
                        break;
                    case 367:
                        FireFront(power, _flash);
                        break;
                    case 373:
                    case 427:
                        Fracture(true, power, Ramp(_offset, 0, .61f));
                        if (_group == 427)
                        {
                            FireSpiral(power);
                        }

                        break;
                    case 374:
                    case 428:
                        Ripple(Up * .036f, .21f + .51f * _windup, .027f, Ink(Frost, power));
                        for (int i = 0; i < 17; i++)
                        {
                            bool ice = _group == 428;
                            float u = Repeat(Sample(i) + _time * (ice ? 1.28f : 1.89f), 1);
                            Vector3 p = Radial(i * GoldenAngle) * (.21f + .51f * Sample(i + 9)) + Up * (.043f + 1.91f * (1 - u));
                            float alpha = power * Sin(PI * u);
                            if (ice)
                            {
                                Stone(p, Up, .053f, .26f, true, alpha, i);
                            }
                            else
                            {
                                Stroke(p, p + Up * .47f, .018f, Ink(Frost, alpha), .04f);
                            }
                        }

                        break;
                    case 376:
                    case 479:
                    case 317:
                        GroundBurst(power);
                        break;
                    case 377:
                        Mountain(1.71f * (1 - _windup), _windup, power);
                        break;
                    case 349:
                        Fracture(false, power, Ramp(_offset, 0, .57f));
                        break;
                    case 400:
                        Swarm(true, power);
                        break;
                    case 422:
                        FireFront(power, _flash);
                        ShearWind(power, _windup);
                        break;
                    case 423:
                        ShearWind(power, _windup);
                        GroundBurst(power);
                        break;
                    case 426:
                        Card(Up * .051f, Vector3.right * .82f, Vector3.forward * .82f, Ink(Ember, power), ModernBrush.Fissure, _time);
                        CrescentCut(Up * (.37f + _windup * .69f), _canvas.Right * .43f, _canvas.Up * .43f,
                            .58f, 4.6f, .14f, Gold, power);
                        break;
                    case 480:
                        CrescentCut(Up * .41f, Vector3.right, Vector3.forward + Up * .41f, _time * 4, 4.71f, .12f, Ember, power);
                        for (int i = 0; i < 7; i++)
                        {
                            float u = Ramp(_offset, -.73f + .054f * i, .05f + .054f * i);
                            Vector3 p = Radial(GoldenAngle * i) * (.19f + .67f * Sample(i)) + Up * .054f;
                            Vector3 v = Up * 2.1f + _canvas.Right * .87f;
                            Vector3 head = p + (1 - u) * v;
                            Stroke(head, head + v * .48f, .071f, Ink(Ember, Sin(u * PI) * power), .02f);
                            Glow(head, .19f, Ink(Gold, Sin(u * PI) * power));
                        }

                        GroundBurst(power);
                        break;
                    default:
                        return false;
                }

                return true;
            }

            // The in-battle transformation cue has a short, fixed cut.
            // Let the two necklaces rise from the feet before the cut away.
            private void TransformationLights()
            {
                float power = _fade * Ramp(_time, .012f, .21f) * Ramp(_time, ModernEffectCatalog.TransformationEnd, 1.21f);
                if (power < .002f)
                {
                    return;
                }

                float grow = Ramp(_time, .11f, .83f);
                float release = Ramp(_time, .84f, 1.71f);
                float flash = Pulse(_time - .81f, .21f, .37f);
                float height = .21f + .91f * grow + .29f * release;
                float radius = .69f - .22f * grow + .34f * release;
                Color lilac = new(1.09f, .29f, 1.51f);
                Card(Up * .039f, Vector3.right * .87f, Vector3.forward * .87f,
                    Ink(lilac, .74f * power), ModernBrush.Seal, _time);
                Ripple(Up * .046f, radius, .021f, Ink(Frost, power));
                int steps = Max(14, _canvas.DetailCount(36));
                for (int i = 0; i < 2; i++)
                {
                    Vector3 previous = default;
                    Vector3 width = default;
                    Color ink = default;
                    for (int j = 0; j <= steps; j++)
                    {
                        float u = (float)j / steps;
                        float a = i * PI + _time * 3.31f + u * (PI + 4.1f * grow);
                        Vector3 d = Radial(a);
                        float waist = .14f * Sin(PI * u);
                        Vector3 point = d * (radius - waist) + Up * (.054f + height * u);
                        float wave = Sin(PI * u);
                        Vector3 w = (Up + d * .52f) * (.094f * wave);
                        Color tint = Color.Lerp(Frost, lilac, u * u);
                        Color next = Ink(tint, power * wave * .76f);
                        if (j > 0)
                        {
                            Strip(previous, point, width, w, ink, next, ModernBrush.Silk);
                            Stroke(previous, point, .013f, Ink(Pearl, power * wave));
                        }

                        if ((j & 1) == 0)
                        {
                            float light = .61f + .39f * Cos(7 * _time + j);
                            Glow(point, .173f, Ink(Frost, power * light));
                            Glint(point, .124f, Ink(Pearl, power * light));
                        }

                        previous = point;
                        width = w;
                        ink = next;
                    }
                }

                Vector3 centre = Up * .53f;
                Haze(centre, .43f, 1.72f, Ink(lilac, .36f * power), _time);
                Glow(centre, .56f, Ink(Frost, flash * power));
                Spray(centre, Frost, _time - .81f, 1.29f, 21, power);
                _canvas.Light(centre, Frost, (.26f + .54f * flash) * power, 1.46f);
            }

            private void ChargedStrike(float power)
            {
                if (power < .002f)
                {
                    return;
                }

                bool water = _group is 421 or 424;
                bool fire = _group is 371 or 425;
                bool wide = _group is 370 or 372;
                bool sword = _group is 420 or 425;
                int count = _group switch
                {
                    343 => 5,
                    368 or 421 => 1,
                    369 or 424 => 2,
                    370 => 7,
                    372 => 4,
                    _ => 3
                };
                Color tone = fire ? Ember : water ? Frost : Indigo;
                if (water)
                {
                    HealingMotes(Frost, Pearl, power, _windup, Ramp(_offset, 0, .44f), true);
                    Ripple(Up * .047f, .81f * _windup, .036f, Ink(Frost, power));
                }
                else if (fire)
                {
                    FireSpiral(power * .81f);
                }

                if (sword)
                {
                    FacetRay(Up * 1.89f, -Up * (1.73f * _windup), .114f, Gold, power);
                    if (_group == 420)
                    {
                        ShearWind(power, _windup);
                    }
                }

                Vector3 centre = Up * .49f;
                float brightest = 0;
                for (int i = 0; i < count; i++)
                {
                    float a = Turn * i / count;
                    Vector3 d = Radial(a);
                    // Stagger the lead-in and land the last fork exactly at impact.
                    float lead = (count - 1 - i) * (wide ? .069f : .041f);
                    float strike = power * Pulse(_offset + lead, .21f, .36f);
                    bool scatter = i == count - 1 && _offset >= 0 && _offset <= 1;
                    if (strike < .002f && !scatter)
                        continue;

                    Vector3 foot = d * (wide ? .79f : .21f) + Up * .077f;
                    Vector3 head = centre + Up * (wide ? 2.4f : 1.72f) + d * .51f;
                    if (_group == 343)
                    {
                        foot = centre;
                        head = centre + (_canvas.Right * Cos(a) + _canvas.Up * Sin(a)) * .49f;
                    }
                    else if (_group is 372 or 425)
                    {
                        head = centre + Up * .47f;
                        foot = d * .93f + Up * .091f;
                    }

                    // Sparks outlive the last fork. Do not cut their flight short.
                    if (scatter)
                        Spray(foot, tone, _offset, .83f, 17, power);
                    if (strike < .002f)
                        continue;

                    float spread = _group == 343 ? .077f : wide ? .26f : .18f;
                    Bolt(head, foot, 37 * i, wide ? 23 : 14, .026f, spread, tone, strike, wide || count == 1);
                    if (i == count - 1)
                    {
                        Haze(foot + Up * .091f, .42f, .59f, Ink(tone, .38f * strike), _time);
                    }

                    Glint(foot, .25f, Ink(Pearl, strike));
                    brightest = Max(brightest, strike);
                }

                _canvas.Light(centre, tone, .43f * brightest, 1.47f);
            }

            // Four small scripted cues. Keep their original face or chest
            // anchors clear. The surrounding glints follow the camera plane.
            private void JewelLight()
            {
                bool halo = _group == 209;
                bool veil = _group == 297;
                bool blue = _group == 205;
                Vector3 centre = Up * (veil ? .946f : halo ? .676f : .61f);
                // Three staggered callbacks each run for 4.5s, beyond the
                // short audio marker that supplies the root duration.
                float fade = halo ? Ramp(_time, 4.71f, 3.9f) : _fade;
                float power = fade * Ramp(_time, 0, halo ? .68f : .12f);
                if (power < .001f)
                {
                    return;
                }

                if (veil)
                {
                    for (int i = 0; i < 29; i++)
                    {
                        float u = Repeat(Sample(i) + .49f * _time, 1);
                        float x = (u - .5f) * 1.08f;
                        float alpha = power * Sin(PI * u) * (.36f + .47f * Sample(i + 32));
                        Vector3 p = centre + _canvas.Right * x + _canvas.Up * (.11f * Sin(Turn * u + i));
                        Color tint = i % 2 == 0 ? new Color(1.25f, .28f, .56f) : Pearl;
                        Glow(p, .099f, Ink(tint, .63f * alpha));
                        Stroke(p, p - _canvas.Right * .092f, .012f, Ink(tint, alpha), .03f);
                    }

                    return;
                }

                if (halo)
                {
                    for (int i = 0; i < 5; i++)
                    {
                        Vector3 last = default;
                        for (int j = 0; j <= 16; j++)
                        {
                            float t = j / 16f;
                            float a = i * Turn / 5 + 1.48f * _time + t * 1.07f;
                            Vector3 ray = _canvas.Right * Cos(a) + _canvas.Up * Sin(a);
                            Vector3 p = centre + ray * (.36f + .083f * Sin(3 * a + _time))
                                + _canvas.Forward * (.17f * Sin(2 * a));
                            if (j > 0)
                            {
                                Stroke(last, p, .019f, Ink(ElementColor(i), t * power * .88f));
                            }

                            last = p;
                        }

                        Glint(last, .13f, Ink(Pearl, power));
                    }

                    return;
                }

                int count = blue ? 4 : 8;
                for (int i = 0; i < count; i++)
                {
                    float a = Turn * i / count + PI * .25f + (blue ? 0 : .57f * _time);
                    float u = Ramp(_time, 0, blue ? .63f : 1.05f);
                    Vector3 ray = _canvas.Right * Cos(a) + _canvas.Up * Sin(a);
                    Vector3 tip = centre + ray * (.09f + (.42f + .13f * Sample(i)) * u);
                    Color tint = blue || i % 2 == 0 ? Frost : Pearl;
                    Stroke(centre, tip, .042f, Ink(tint, power * .84f), .026f);
                    Glint(tip, .124f, Ink(tint, power));
                }

                Glow(centre, .31f, Ink(Pearl, power * .52f));
            }

            private void FireSpiral(float power)
            {
                // The original flame fills the core. Curl the hot edge away
                // from it and let the smoke catch the last few embers.
                float open = Ramp(_offset, -.34f, .49f);
                for (int i = 0; i < 3; i++)
                {
                    float angle = Turn * i / 3 + _time * 3.8f;
                    Vector3 last = Radial(angle) * .39f + Up * .033f;
                    for (int j = 1; j < 18; j++)
                    {
                        float u = j / 18f;
                        Vector3 radial = Radial(angle - u * 4.2f);
                        Vector3 p = radial * (.39f + .27f * Sin(PI * u) + .26f * open * u) + Up * (.033f + u * 1.24f);
                        float alpha = power * Sin(PI * u);
                        Stroke(last, p, .052f, Ink(Ember, alpha * .76f));
                        Stroke(last, p, .011f, Ink(Gold, alpha));
                        if (j % 4 == 0)
                            Glint(p, .12f, Ink(Gold, alpha));
                        last = p;
                    }
                }

                Vector3 centre = Up * .59f;
                Spray(centre, Gold, _offset, 1.31f, 22, power);
                _canvas.Light(centre, Ember, power * .41f, 1.44f);
            }

            private void Apparition()
            {
                if (_pal3A && _group is 205 or 209 or 292 or 297)
                {
                    JewelLight();
                    return;
                }

                bool silhouette = !_pal3A;
                bool ember = _group == 206;
                bool twin = _group is 175 or 176;
                float strength = _fade * Ramp(_time, 0, .14f);
                float h = silhouette ? .61f : twin ? .11f : _group == 424 ? .27f : .59f;
                Color hue = silhouette || ember ? Ember : twin ? Gold : Frost;
                Vector3 centre = Up * h;
                if (_group == 424)
                {
                    Spray(centre, hue, _time, .77f, 15, strength);
                    Glow(centre, .26f, Ink(hue, .53f * strength * Ramp(_time, .48f, .05f)));
                    return;
                }

                if (twin)
                {
                    Ripple(Up * .036f, .067f + .31f * Ramp(_time, 0, .83f), .016f, Ink(hue, strength * .53f));
                }

                for (int i = 0; i < (silhouette ? 27 : 13); i++)
                {
                    float u = Repeat(Sample(i) + _time * (ember ? 1.57f : .69f), 1);
                    float angle = GoldenAngle * i + u * (_group == 176 ? -3 : 3);
                    Vector3 p = centre + Radial(angle) * (.08f + u * (twin ? .32f : .19f));
                    p.y += silhouette ? (u - .5f) * .93f : .24f * u;
                    float alpha = strength * Sin(PI * u);
                    if (silhouette || ember)
                    {
                        Stroke(p, p + Up * .105f, .008f, Ink(hue, alpha * .74f), .04f);
                    }

                    Glint(p, .058f, Ink(hue, .62f * alpha));
                }
            }

            // Warp each filament in three dimensions and keep a dark trailing
            // edge. It remains legible against the original white detonation.
            private void SpiralCuts(Vector3 centre, float pulse, float open)
            {
                bool abyss = _group == 449;
                bool flourish = _group == 969;
                bool mirage = _group == 978;
                int count = abyss ? 4 : flourish ? 7 : mirage ? 5 : 3;
                Color shadow = abyss ? new Color(.056f, .012f, .14f) : new Color(.024f, .071f, .14f);
                float turn = _offset * (abyss ? -2.1f : flourish ? 1.4f : 2.3f);
                for (int i = 0; i < count; i++)
                {
                    float progress = flourish
                        ? Ramp(_offset, -.61f + i * .108f, -.38f + i * .108f)
                        : Ramp(_offset, -1.43f + i * .14f, -.39f + i * .12f);
                    float alpha = pulse * progress;
                    if (alpha < .003f)
                    {
                        continue;
                    }

                    float start = Turn * i / count + turn;
                    Color tint = abyss ? i % 2 == 0 ? Indigo : Gold : flourish ? i % 2 == 0 ? Ember : Gold
                        : mirage ? new Color(1.03f, .24f, 1.51f) : i == 1 ? Frost : Jade;
                    Vector3 previous = default;
                    Vector3 width = default;
                    Color ink = default;
                    for (int j = 0; j <= 34; j++)
                    {
                        float t = j / 34f;
                        float wave = Sin(PI * t);
                        float a = start + (abyss ? 4.62f : flourish ? 1.19f : 3.03f) * (t - progress);
                        float radius = abyss ? 2.27f - 1.74f * t : flourish ? .39f + 1.24f * t : 1.48f + .4f * wave;
                        radius *= .79f + .21f * progress + .39f * open;
                        Vector3 direction = Radial(a);
                        Vector3 p = centre + direction * radius;
                        p.y += .126f + (abyss ? 1.27f * (1 - t) : .72f + .67f * Sin(2 * a + i));
                        Vector3 w = (direction + Up * .48f) * ((abyss ? .224f : .161f) * wave);
                        Color colour = Ink(tint, alpha * (.34f + .57f * wave));
                        if (j > 0)
                        {
                            Color dim = Ink(shadow, alpha * (abyss ? .76f : .52f));
                            Strip(previous, p, width, w, dim, dim, ModernBrush.Solid);
                            Strip(previous, p, width * 1.76f, w * 1.76f, ink, colour, ModernBrush.Ribbon);
                            Stroke(previous + width * .84f, p + w * .84f, .026f, Ink(Pearl, alpha * wave));
                            if (j % 6 == 1)
                            {
                                Glint(p + w, .127f, Ink(tint, alpha * wave));
                            }
                        }

                        previous = p;
                        width = w;
                        ink = colour;
                    }

                    Glint(previous, .28f, Ink(Pearl, alpha));
                }
            }

            private void DescendingBlades(Vector3 centre, float pulse, float open)
            {
                bool single = _group == 440;
                int count = single ? 1 : 9;
                for (int i = 0; i < count; i++)
                {
                    float phase = i / (float)count;
                    float descent = Ramp(_offset, -.77f + phase * .36f, -.16f + phase * .34f);
                    float angle = Turn * phase + .93f * _offset;
                    Vector3 radial = Radial(angle);
                    float height = (1 - descent) * 1.36f;
                    float reach = single ? .18f : 1.37f + .52f * open;
                    Vector3 foot = centre + radial * reach + Up * (.1f + height);
                    Vector3 axis = single ? (Up + _canvas.Right * .39f) * 2.29f : Up * 1.23f + radial * .37f;
                    Vector3 end = foot + axis;
                    Vector3 side = Vector3.Cross(axis, _canvas.Forward);
                    side = (side.sqrMagnitude < .001f ? _canvas.Right : side.normalized) * (single ? .175f : .078f);
                    Color silver = Ink(Pearl, .87f * pulse);
                    Color blue = Ink(Frost, .82f * pulse);
                    Color shade = Ink(new Color(.035f, .094f, .29f), .94f * pulse);
                    _canvas.Quad(foot, foot, end + side, end, blue, blue, silver, blue, ModernBrush.Solid);
                    _canvas.Quad(foot, foot, end, end - side, blue, shade, shade, blue, ModernBrush.Solid);
                    Stroke(foot, end, single ? .39f : .14f, Ink(Indigo, .43f * pulse));
                    Stroke(foot, end + side, .018f, silver);
                    Stroke(end - side * 2.41f, end + side * 2.41f, .047f, Ink(Gold, pulse));
                    Stroke(end, end + axis * .19f, .042f, silver);
                    Glint(end, single ? .37f : .18f, silver);
                    Glint(foot, .33f, Ink(Frost, descent * pulse));
                }

                Ripple(centre + Up * .056f, (single ? .64f : 1.41f) + .57f * open, .049f, Ink(Frost, .7f * pulse));
            }

            // The main game's camera puts the target in the upper left.
            // Sweep down the floor and fold the nearer wing in perspective.
            // The overhead expansion shot has space for a full rising fan.
            private void Phoenix(Vector3 centre, float pulse, float open)
            {
                float scale = _pal3A ? 1.64f : .78f;
                float lift = Ramp(_offset, -1.57f, -.26f);
                float strike = Pulse(_offset, .31f, .37f);
                Vector3 origin = centre + Up * (_pal3A ? .71f : .42f);
                // Preserve projected size on a pitched camera, but bound the
                // depth of the fan on flatter cuts. The mesh is double-sided.
                Vector3 floor = Vector3.Cross(Up, _canvas.Right).normalized;
                Vector3 sweep = _pal3A ? _canvas.Up : floor / Max(.51f, Vector3.Dot(floor, -_canvas.Up));
                float seal = scale * (.89f + .37f * lift + .54f * open);
                Card(centre + Up * .053f, Vector3.right * seal, Vector3.forward * seal,
                    Ink(Frost, pulse * (.36f + .28f * strike)), ModernBrush.Seal, _time);

                int feathers = Max(7, _canvas.DetailCount(11));
                int steps = Max(6, _canvas.DetailCount(9));
                for (int wing = -1; wing <= 1; wing += 2)
                {
                    Vector3 side = _canvas.Right * wing;
                    float span = _pal3A ? 1f : wing < 0 ? .68f : .91f;
                    Vector3 last = origin;
                    for (int i = 0; i < feathers; i++)
                    {
                        float f = (float)i / (feathers - 1);
                        float unfurl = Ramp(_offset - .39f * f, -1.64f, -.65f);
                        float bend = Sin(PI * f);
                        Vector3 root = origin + scale * (side * (.09f + .67f * f) * span + sweep * (.11f + .48f * f + .17f * bend));
                        float reach = (.32f + 1.34f * f + .17f * bend + .048f * Sin(i * 2.7f)) * (.45f + .55f * unfurl);
                        float tilt = _pal3A ? 1.53f * f * f + .59f * lift - .78f * open - .87f
                            : 1.47f - 1.39f * f + .41f * open - .18f * lift;
                        Vector3 edge = root + scale * (side * (reach * span) + sweep * tilt);
                        Vector3 bow = scale * (sweep * (_pal3A ? .41f : -.29f) - side * (.12f * f));
                        Stroke(last, root, .063f * scale, Ink(Gold, pulse));
                        last = root;
                        PhoenixFeather(root, edge, bow, side, sweep, f, scale, pulse, steps);
                        if (i % 3 == 1)
                        {
                            Glint(edge, .17f * scale, Ink(Gold, pulse));
                        }

                        float age = Repeat(_time * .96f + Sample(i + 13 * wing), 1);
                        Vector3 spark = edge + scale * (sweep * (.35f * age) + side * (.087f * Sin(i + age * PI)));
                        Glow(spark, scale * .081f, Ink(Gold, pulse * Sin(PI * age)));
                    }

                    Vector3 contact = centre + side * (.31f * scale) + Up * .073f;
                    Vector3 leader = origin + scale * (side * (1.88f * span) + sweep * (1.26f - .48f * open));
                    float charge = pulse * (.43f * lift + .57f * strike);
                    Bolt(leader, contact, wing + 10, 22, scale * (.019f + .023f * strike), scale * .31f, Frost, charge, true);
                    Glow(contact, .39f * scale, Ink(Frost, charge));
                }
            }

            private void PhoenixFeather(Vector3 root, Vector3 edge, Vector3 bow, Vector3 side,
                Vector3 sweep, float f, float scale, float pulse, int steps)
            {
                Vector3 previous = root;
                Vector3 width = default;
                Color tint = Color.Lerp(Ember, Gold, f);
                Color shade = Ink(new Color(.19f, .016f, .056f), .88f * pulse);
                Color quill = Ink(new Color(.94f, .14f, .034f), .87f * pulse);
                Color vein = Ink(Gold, .49f * pulse);
                Color tip = Ink(tint, .37f * pulse);
                // Normalize in the projected wing plane, before compensating for pitch.
                Vector2 axis = new Vector2(.47f + .53f * f, _pal3A ? f - .47f : 1 - f).normalized;
                Vector3 normal = sweep * axis.x - side * axis.y;
                for (int j = 1; j <= steps; j++)
                {
                    float t = (float)j / steps;
                    float wave = Sin(PI * t);
                    Vector3 p = Vector3.Lerp(root, edge, t) + bow * wave;
                    Vector3 w = normal * (scale * wave * (.22f - .083f * t));
                    _canvas.Quad(previous - width, p - w, p + w, previous + width,
                        shade, shade, quill, quill, ModernBrush.Solid);
                    Stroke(previous + width, p + w, .032f * scale, Ink(tint, pulse * (.37f + t * .51f)));
                    Strip(previous, p, width, w, vein, tip, ModernBrush.Silk);
                    previous = p;
                    width = w;
                }
            }

            private void EarthSplit(Vector3 centre, float pulse, float open)
            {
                float spread = Ramp(_offset, -.77f, .16f);
                if (spread < .001f)
                {
                    return;
                }

                Vector3 foot = centre + Up * .063f;
                for (int i = 0; i < 9; i++)
                {
                    float angle = Turn * i / 9 + Sample(i) * .27f;
                    Vector3 last = foot;
                    for (int j = 1; j <= 10; j++)
                    {
                        float u = j * .1f;
                        Vector3 d = Radial(angle + .24f * (Sample(i * 16 + j) - .5f));
                        Vector3 p = foot + d * ((1.57f + .87f * Sample(i + 27)) * u * spread);
                        float size = .086f * (1.08f - u);
                        Vector3 w = Radial(angle + 1.57f) * size;
                        Color dark = Ink(new Color(.061f, .017f, .084f), .79f * pulse);
                        Strip(last, p, w * 1.34f, w, dark, dark, ModernBrush.Solid);
                        Stroke(last, p, size, Ink(Ember, .83f * pulse));
                        if (j % 3 == 1)
                        {
                            Vector3 shard = p + Up * (.61f * Sin(open * PI) * Sample(i + j));
                            Stone(shard, Up + d * .52f, .077f, .17f, false, pulse * spread);
                        }

                        last = p;
                    }
                }
            }

            // Fold three sheets of water up out of the pool. The crests peel
            // away as spray before the original vertical torrent takes over.
            private void ReversedCascade(Vector3 centre, float pulse, float open)
            {
                float gather = Ramp(_offset, -1.56f, -.17f);
                float foam = pulse * Ramp(_offset, .08f, -.36f);
                if (foam < .002f)
                {
                    return;
                }

                Vector3 pool = centre + Up * .044f;
                float radius = 1.19f + .31f * gather + .27f * open;
                Color deep = new(.023f, .19f, .57f);
                Card(pool, Vector3.right * radius, Vector3.forward * radius,
                    Ink(Frost, .49f * foam), ModernBrush.Fissure, _time * 3);
                int steps = Max(13, _canvas.DetailCount(24));
                for (int i = 0; i < 3; i++)
                {
                    float phase = Turn * i / 3 - _time * 3.39f;
                    float height = .89f + .32f * i + .76f * gather;
                    Vector3 last = pool + Radial(phase) * (radius + .071f * Sin(_time * 6 + i));
                    Vector3 width = default;
                    Color previous = Ink(Frost, 0);
                    for (int j = 1; j <= steps; j++)
                    {
                        float u = (float)j / steps;
                        float swell = Sin(PI * u);
                        float curl = Sin(u * 17 + _time * 6 + i);
                        Vector3 d = Radial(phase - u * 3.97f);
                        Vector3 p = pool + d * (radius - .46f * swell + .071f * curl)
                            + Up * (height * u + .074f * swell * curl);
                        Vector3 w = (Up - d * .31f) * (swell * (.29f + .067f * curl));
                        Color current = Ink(Frost, foam * swell * .89f);
                        Color baseInk = Ink(deep, .47f * current.a);
                        Color rim = Ink(Frost, .31f * current.a);
                        _canvas.Quad(last - width, p - w, p + w, last + width,
                            Ink(deep, .47f * previous.a), baseInk, rim, Ink(Frost, .31f * previous.a), ModernBrush.Solid);
                        Strip(last, p, width, w, previous, current, ModernBrush.Silk);
                        Stroke(last + width, p + w, .026f, Ink(Pearl, Min(previous.a, current.a) * .81f));
                        if (j % 3 == 1)
                        {
                            float age = Repeat(_time * 1.69f + Sample(i * 31 + j), 1);
                            Vector3 tip = p + w + (d * .31f + Up * .51f) * age;
                            Droplet(tip, .047f, current.a * Sin(PI * age));
                        }

                        last = p;
                        width = w;
                        previous = current;
                    }
                }
            }

            private void Finale()
            {
                // Limit the added layer to the last flourish of a camera cut.
                bool blast = _group == 7;
                if (_offset < (blast ? -.5f : -2.14f) || _offset > 1.08f)
                {
                    return;
                }

                Vector3 centre = Vector3.zero;
                foreach (Vector3 target in _canvas.Targets)
                {
                    centre += target;
                }

                centre /= Max(1, _canvas.Targets.Length);
                // Give the original poses room before the contact, then let the
                // edge of the strike carry the afterglow instead of a flat flash.
                float pulse = _fade * Pulse(_offset, blast ? .48f : 2.1f, 1.07f);
                if (!blast)
                    pulse *= .47f + .53f * Ramp(_offset, -.87f, -.065f);
                if (pulse < .002f)
                {
                    return;
                }

                float open = Ramp(_offset, -.082f, .67f);
                bool wings = Matches(443, 1014);
                bool lotus = Matches(441, 985);
                bool seal = Matches(444, 1020) || Matches(446, 880) || _group is 445 or 447;
                bool star = _group == 998;
                bool cascade = _group == 1009;
                bool fissure = Matches(442, 993);
                Color tone = wings || blast ? Ember : lotus ? new Color(1.49f, .18f, .57f)
                    : fissure || Matches(444, 1020) || _group == 449 ? Indigo
                    : seal || star || _group == 969 ? Gold : Frost;
                Vector3 focus = centre + Up * .61f;
                float approach = Ramp(_offset, -1.31f, -.03f);
                if (blast || fissure)
                {
                    Card(centre + Up * .052f, Vector3.right * 1.76f, Vector3.forward * 1.76f, Ink(tone, pulse), ModernBrush.Fissure, _time);
                    if (blast)
                    {
                        for (int i = 0; i < 8; i++)
                        {
                            Vector3 d = Radial(i * PI * .25f);
                            Vector3 root = centre + d * (.41f + open) + Up * .076f;
                            FacetRay(root, d * .39f + Up * (.69f + Sample(i)), .21f, Ember, pulse);
                            Glow(root, .51f, Ink(Gold, pulse));
                        }
                    }

                    if (fissure)
                    {
                        EarthSplit(centre, pulse, open);
                    }

                    for (int i = 0; i < 12; i++)
                    {
                        Vector3 d = Radial(GoldenAngle * i);
                        Vector3 p = centre + d * (.18f + open * (.46f + .49f * Sample(i))) + Up * .077f;
                        Haze(p, .23f, .87f, Ink(new Color(.39f, .16f, .12f), .38f * pulse), _time + i);
                        Stroke(p, p + Up * (.27f + .52f * Sample(i + 31)), .052f, Ink(tone, pulse * .53f), .02f);
                    }
                }
                else if (wings)
                {
                    Phoenix(centre, pulse, open);
                }
                else if (Matches(440, 962))
                {
                    DescendingBlades(centre, pulse, open);
                    if (_group == 440)
                    {
                        Haze(focus, .94f, 1.71f, Ink(Indigo, pulse * .48f), _time);
                        FacetRay(focus + Up * 1.72f, -Up * (2.2f * approach), .19f, Ember, pulse);
                    }
                    else
                    {
                        CrescentCut(focus, Vector3.right * 1.29f, Vector3.forward + Up * .71f, approach * 4, 5.21f, .15f, Frost, pulse);
                    }
                }
                else if (star)
                {
                    for (int i = 0; i < 4; i++)
                    {
                        Vector3 d = Radial(i * .89f + _time);
                        float r = 1.46f - approach * .71f + open;
                        Vector3 axis = Up * (r * .97f) + Radial(i * .89f + _time + PI * .5f) * .49f;
                        float a = _time * 3 + i;
                        CrescentCut(focus, d * r, axis, a, 5.81f, .092f, Gold, pulse);
                        Glint(focus + d * (r * Cos(a)) + axis * Sin(a), .34f, Ink(Pearl, pulse));
                    }

                    Glow(focus, .93f, Ink(Gold, pulse * .61f));
                }
                else if (Matches(446, 880))
                {
                    Card(centre + Up * .074f, Vector3.right * 1.71f, Vector3.forward * 1.71f, Ink(Gold, pulse), ModernBrush.Seal, _time);
                    for (int i = 0; i < 6; i++)
                    {
                        float a = i * Turn / 6 + _time;
                        Vector3 p = centre + Radial(a) * (1.24f - approach + open) + Up * .14f;
                        FacetRay(p, Up * (1.47f + Sample(i)) + Radial(a) * .37f, .16f, Gold, pulse);
                        Haze(p, .54f, 1.61f, Ink(Indigo, pulse * .44f), i + _time);
                    }
                }
                else if (seal)
                {
                    int points = _group == 445 ? 10 : _group == 447 ? 5 : 8;
                    float size = _pal3A ? 1.79f : 1.37f;
                    float radius = size * (.76f + .54f * (1 - pulse) + .73f * open);
                    Ripple(centre + Up * .065f, radius, .029f * size, Ink(tone, .51f * pulse));
                    for (int i = 0; i < points; i++)
                    {
                        float angle = Turn * i / points + _time * .59f;
                        Vector3 a = centre + Radial(angle) * radius + Up * .076f;
                        Vector3 b = centre + Radial(angle + Turn * (points == 5 ? 2 : 3) / points) * radius + Up * .076f;
                        Stroke(a, b, .022f * size, Ink(tone, pulse * .72f));
                        if (_group == 445)
                        {
                            FacetRay(a + Up * 1.11f, focus - a - Up * 1.11f, .091f, tone, pulse);
                        }
                        else if (_group == 447)
                        {
                            Glow(a, .48f, Ink(ElementColor(i), pulse));
                            FacetRay(a, Up * (1.31f + open), .11f, ElementColor(i), pulse);
                        }
                        else
                        {
                            Bolt(a + Up * (1.73f + Sample(i)), a, i + 7, 11, .031f, .126f, Indigo, pulse, false);
                        }
                        Glint(a, .17f * size, Ink(Pearl, pulse));
                    }
                }
                else if (lotus || cascade)
                {
                    if (cascade)
                    {
                        ReversedCascade(centre, pulse, open);
                    }
                    else if (_group == 441)
                    {
                        for (int side = -1; side <= 1; side += 2)
                        {
                            Vector3 p = focus + _canvas.Right * (side * (1.38f - approach * 1.18f + open));
                            Glow(p, .51f, Ink(side == 1 ? Jade : tone, pulse));
                            Glint(p, .39f, Ink(Pearl, pulse));
                        }
                    }
                    else
                    {
                        for (int i = 0; i < 8; i++)
                        {
                            Vector3 d = Radial(Turn * i / 8 + _time);
                            CrescentCut(focus + d * .61f, d * .52f, Up * .41f, .23f, 5.61f, .08f, tone, pulse);
                        }
                    }

                    int petals = _canvas.DetailCount(43);
                    for (int i = 0; i < petals; i++)
                    {
                        float u = Repeat(Sample(i) + _time * (cascade ? 1.11f : .48f), 1);
                        float angle = GoldenAngle * i + u * 3;
                        Vector3 p = centre + Radial(angle) * (.36f + Sample(i + 41) * .65f);
                        p.y += .094f + (cascade ? 1 - u : u) * 1.46f;
                        Vector3 d = cascade ? Up * .41f : Radial(angle + 1.57f) * .14f + Up * .067f;
                        float power = Sin(u * PI) * pulse;
                        Stroke(p, p + d, cascade ? .019f : .039f, Ink(tone, power), .04f);
                        Glint(p, .081f, Ink(Pearl, power));
                    }
                }
                else
                {
                    SpiralCuts(centre, pulse, open);
                    if (_group == 449)
                    {
                        Haze(focus, 1.47f, 1.29f, Ink(new Color(.051f, .016f, .1f), .83f * pulse), _time);
                        Glow(focus, .61f, Ink(Indigo, pulse));
                    }
                    else if (_group == 969)
                    {
                        for (int i = -1; i <= 1; i += 2)
                        {
                            Vector3 p = focus + _canvas.Right * (i * .94f);
                            Card(p, _canvas.Right * .58f, _canvas.Up * .58f, Ink(Ember, pulse), ModernBrush.Seal, _time * i);
                        }
                    }
                    else
                    {
                        int cuts = _group == 439 ? 4 : 2;
                        for (int i = 0; i < cuts; i++)
                        {
                            float beat = Pulse(_offset + .23f * i, .1f, .28f);
                            Vector3 axis = _canvas.Right * 1.43f + Up * ((i % 2 == 0 ? 1 : -1) * .76f);
                            FacetRay(focus - axis, axis * 2, .14f, cuts == 4 ? Jade : Indigo, beat * pulse);
                        }
                    }
                }

                float wave = Ramp(_offset, -.04f, .46f);
                Ripple(centre + Up * .039f, .16f + 1.31f * wave, .041f - .032f * wave, Ink(tone, pulse * Ramp(_offset, -.04f, 0) * (1 - wave)));
                Glint(focus, .45f, Ink(Pearl, pulse * _flash));
                Spray(centre + Up * .36f, tone, _offset, 1.61f, 36, pulse);
                _canvas.Light(centre + Up * .51f, tone, .34f * pulse, 1.94f);
            }
        }
    }
}
