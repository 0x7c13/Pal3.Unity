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
            // Resolve matching remedies explicitly. The two works reuse unrelated group numbers.
            private bool DrawElixir(float power)
            {
                int herb = !_pal3A ? _group : _group switch
                {
                    >= 130 and <= 136 => 281 + _group - 130,
                    137 => 350,
                    138 => 293,
                    19 => 356,
                    83 => 289,
                    531 => 347,
                    249 => 249,
                    _ => 0
                };
                if (herb is not (249 or >= 281 and <= 287 or 289 or 293 or 294 or >= 296 and <= 306 or 347 or 350 or 351 or 356 or 432))
                {
                    return false;
                }
                Color lilac = new(1.16f, .41f, 1.54f);
                Color hue = herb switch
                {
                    249 or 282 or 293 or 299 or 351 or 432 => Gold,
                    281 => _pal3A ? new Color(.28f, 1.13f, .19f) : new Color(.065f, 1.05f, .47f),
                    283 or 284 or 297 or 304 or 350 => lilac,
                    286 or 287 or 289 or 294 or 301 or 305 or 347 => Frost,
                    296 or 302 or 303 => Ember,
                    _ => Jade
                };
                float grow = Ramp(_windup, .08f, 1);
                float lift = Ramp(_offset, -.11f, .88f);
                float spin = _time * 2.24f;
                Vector3 heart = Up * (.46f + .44f * lift);
                switch (herb)
                {
                    case 281:
                        if (_pal3A)
                        {
                            HealingGrass(hue, power, grow, lift);
                        }
                        else
                        {
                            HealingCurrent(spin * .62f, .61f, .93f, hue, Pearl, power, false);
                            for (int i = 0; i < _canvas.DetailCount(14); i++)
                            {
                                float age = Repeat(Sample(i) + _time * .48f, 1);
                                Vector3 p = Radial(i * GoldenAngle + age) * (.65f - .36f * grow + age * .21f);
                                p += Up * (.11f + age * .37f + lift * .29f);
                                Haze(p, .47f, .58f, Ink(hue, power * .24f * Sin(PI * age)), i + _time * .53f);
                            }
                            Glint(heart, .49f, Ink(hue, power * (.42f + .48f * _flash)));
                        }
                        break;
                    case 293:
                    case 356:
                    case 432:
                        int lights = herb == 293 ? 9 : 5;
                        Card(Up * .042f, Vector3.right, Vector3.forward, Ink(hue, power), ModernBrush.Seal, _time);
                        for (int i = 0; i < lights; i++)
                        {
                            float a = Turn * i / lights + spin;
                            float orbit = .83f - .64f * grow + .53f * lift;
                            Color element = herb == 293 ? Gold : ElementColor(i);
                            Vector3 p = Radial(a) * orbit + Up * (.32f + .51f * grow + .21f * Cos(a * 2));
                            if (herb == 432)
                            {
                                HealingCurrent(a, orbit, 1.85f, element, Pearl, power, true);
                            }
                            else
                            {
                                Stroke(p, p + Radial(a - PI / 2) * .27f, .036f, Ink(element, power), .03f);
                            }
                            Glint(p, .24f, Ink(element, power));
                        }
                        if (herb == 356)
                        {
                            Lotus(Jade, Pearl, power, grow);
                        }
                        break;
                    case 286:
                    case 301:
                        if (herb == 286)
                        {
                            Lotus(Frost, Pearl, power, grow);
                        }
                        for (int i = 0; i < 7; i++)
                        {
                            Vector3 outward = Radial(i * Turn / 7 + spin * .34f);
                            Vector3 p = outward * (.31f + lift * .39f) + Up * (.18f + lift * Sample(i));
                            Stone(p, Up + outward, .062f, .28f * grow, true, power, i);
                            Glint(p + Up * .16f, .14f, Ink(Pearl, power));
                        }
                        break;
                    case 287:
                    case 289:
                    case 294:
                    case 347:
                    case 249:
                        Dewfall(herb, hue, power);
                        break;
                    case 351:
                    case 300:
                        ArcEdge(heart, spin, Turn, .43f * grow, 1, .12f, Gold, power);
                        ArcEdge(heart, spin + PI, Turn, .43f * grow, 1, .12f, hue, power);
                        if (herb == 351)
                        {
                            Sunbreak(hue, Pearl, power, grow, lift);
                        }
                        break;
                    case 302:
                    case 304:
                    case 305:
                    case 306:
                        ScatterShell(herb, hue, power, grow, lift);
                        break;
                    case 284:
                    case 285:
                    case 350:
                        float radius = .78f - .61f * grow + .48f * lift;
                        Glow(heart, .43f * grow, Ink(hue, power));
                        for (int i = 0; i < 3; i++)
                        {
                            Vector3 gem = ArcEdge(heart, spin + i * Turn / 3, 2.17f, radius, .81f, .11f, hue, power);
                            Glint(gem, .18f, Ink(Pearl, power));
                        }
                        if (herb == 350)
                        {
                            Lotus(hue, Gold, power, grow);
                        }
                        else if (herb == 284)
                        {
                            Spray(heart, hue, _offset, 1.57f, 24, power);
                        }
                        break;
                    default:
                        HerbLeaves(herb, hue, power, grow, lift);
                        break;
                }
                HealingMotes(hue, Pearl, .66f * power, grow, lift, herb is 287 or 289 or 347);
                Glow(heart, .39f, Ink(hue, power * (.37f + .43f * _flash)));
                _canvas.Light(heart, hue, power * (.34f + .33f * _flash), 1.36f);
                return true;
            }

            // New leaves curl in towards the wound. Keep their pale tips
            // separate from the rising motes of the warm mist spell.
            private void HealingGrass(Color hue, float power, float grow, float lift)
            {
                for (int i = 0; i < _canvas.DetailCount(15); i++)
                {
                    float age = Repeat(Sample(i) + _time * .71f, 1);
                    float angle = i * GoldenAngle + age * 1.63f;
                    Vector3 axis = Radial(angle);
                    Vector3 p = axis * ((.41f + .32f * Sample(i + 75)) * (1 - age * .74f));
                    p += Up * (.07f + age * (.53f + .33f * Sample(i + 33)) + lift * .27f);
                    float alpha = power * Sin(PI * age);
                    Vector3 stem = (Up - axis * (age * 1.39f)) * (.086f + .044f * grow);
                    Vector3 side = Radial(angle + PI * .5f) * (.047f * Sin(PI * age));
                    Color baseTone = Ink(hue, alpha);
                    Color tip = Ink(new Color(.83f, 1.43f, .39f), alpha);
                    Color midrib = Color.Lerp(baseTone, tip, .5f);
                    _canvas.Quad(p - stem, p + side, p + stem, p - side, baseTone, midrib, tip, midrib, ModernBrush.Solid);
                    Stroke(p - stem, p + stem, .009f, tip, .12f);
                    Glow(p, .15f, Ink(hue, .47f * alpha));
                }
                Glint(Up * (.61f + lift * .21f), .38f, Ink(hue, power * (.44f + .51f * _flash)));
            }

            private void Dewfall(int herb, Color hue, float power)
            {
                bool nectar = herb == 249;
                bool fountain = herb == 347;
                int drops = herb == 289 ? 1 : nectar ? 6 : 13;
                for (int i = 0; i < drops; i++)
                {
                    float t = drops == 1 ? Ramp(_offset, -.63f, .37f) : Repeat(Sample(i) + _time * (nectar ? .64f : .93f), 1);
                    float fall = Ramp(t, 0, .63f);
                    Vector3 foot = Radial(i * GoldenAngle) * (drops == 1 ? 0 : .63f * Sample(i + 5));
                    Vector3 p = foot + Up * (.089f + 1.38f * (fountain ? fall : 1 - fall));
                    float size = drops == 1 ? .25f : nectar ? .12f : .071f;
                    float alpha = power * Sin(PI * fall);
                    Glow(p, size * 1.71f, Ink(hue, alpha));
                    Glint(p, size, Ink(Pearl, alpha));
                    Stroke(p, p + Up * (fountain ? -.23f : .21f), size * .27f, Ink(hue, alpha), .02f);
                    float wave = Ramp(t, .56f, 1);
                    if (wave > 0 && !fountain)
                    {
                        Ripple(foot + Up * .063f, wave * (drops == 1 ? .93f : .31f), .022f, Ink(hue, power * Sin(PI * wave)), 28);
                    }
                }
                if (herb == 294 || fountain)
                {
                    HealingCurrent(_time * 2, .61f, 1.18f, hue, Pearl, power, fountain);
                    if (herb == 294)
                    {
                        Lotus(hue, Gold, power, _windup);
                    }
                }
            }

            private void ScatterShell(int herb, Color hue, float power, float grow, float lift)
            {
                int count = herb == 305 ? 2 : herb == 306 ? 5 : 8;
                for (int i = 0; i < count; i++)
                {
                    float a = Turn * i / count + .69f * _time;
                    Vector3 p = Radial(a) * (.69f - .42f * grow + lift * .58f) + Up * (.31f + .31f * lift);
                    if (herb == 302)
                    {
                        Card(p, _canvas.Right * .19f, Up * .34f, Ink(hue, power), ModernBrush.Flame, _time + i);
                    }
                    else if (herb == 305)
                    {
                        ArcEdge(p, PI * (1.48f + i), PI, .38f, 1, .16f, hue, power);
                    }
                    else if (herb == 304)
                    {
                        Stone(p, Radial(a) + Up, .071f, .19f, true, power, i);
                    }
                    else
                    {
                        float radius = .53f + .66f * lift;
                        HealingCurrent(a, radius, .87f, ElementColor(i), Jade, power, false);
                        float endpoint = a - 4.86f;
                        p = Radial(endpoint) * (radius * (1 + .11f * Cos(endpoint * 2))) + Up * .905f;
                    }
                    Glint(p, .18f, Ink(hue, power));
                }
            }

            private void HerbLeaves(int herb, Color hue, float power, float grow, float lift)
            {
                bool mist = herb is 283 or 299;
                bool vine = herb is 298 or 296;
                for (int i = 0; i < (vine ? 2 : 1); i++)
                {
                    HealingCurrent(_time * (vine ? 3 : 1.6f) + PI * i,
                        .51f + (herb == 296 ? .48f * lift : 0), herb == 282 ? 1.48f : .87f, hue, Pearl, power, vine);
                }
                for (int i = 0; i < 17; i++)
                {
                    float t = Repeat(Sample(i) + _time * .67f, 1);
                    float a = i * GoldenAngle + t * (vine ? 5.3f : 2.2f);
                    Vector3 p = Radial(a) * (.18f + .47f * Sample(i + 55)) + Up * (.06f + (herb == 303 ? 1 - t : t));
                    float alpha = power * Sin(PI * t);
                    if (mist)
                    {
                        Haze(p, .31f, herb == 299 ? 1.78f : .91f, Ink(hue, alpha * .33f), i + _time);
                    }
                    else
                    {
                        Vector3 axis = (_canvas.Up * Cos(a) + _canvas.Right * Sin(a)) * .073f;
                        Vector3 side = Vector3.Cross(axis, _canvas.Forward) * (.08f + .43f * Abs(Sin(2 * a)));
                        Color baseTone = Ink(hue, alpha);
                        Color tip = Ink(Gold, alpha);
                        _canvas.Quad(p - axis, p + side, p + axis, p - side, baseTone, baseTone, tip, tip, ModernBrush.Solid);
                    }
                }
                if (herb == 297)
                {
                    Card(Up * .034f, Vector3.right, Vector3.forward, Ink(hue, power * grow), ModernBrush.Seal, _time);
                }
            }

            // Two thin shafts flank the seal. Gold climbs first; the cool
            // crest returns to ground as the two orbiting stars fade.
            private void TwinPillars(float power)
            {
                float rise = Ramp(_windup, .05f, .67f);
                float fall = Ramp(_offset, .16f, .97f);
                Color tint = Color.Lerp(Gold, Frost, Ramp(_offset, -.19f, .51f));
                float alpha = power * rise * (1 - fall);
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    Vector3 root = _canvas.Right * (.43f * sign) + Up * .053f;
                    Vector3 top = root + Up * (2.04f * rise * (1 - fall));
                    Vector3 axis = _canvas.Right * .12f;
                    Strip(root, top, axis, axis * .62f, Ink(tint, .72f * alpha), Ink(tint, .18f * alpha), ModernBrush.Ribbon);
                    Stroke(root, top, .019f, Ink(Pearl, .65f * alpha), .39f);
                    Glint(root, .24f, Ink(tint, alpha));
                    Glint(top, .16f, Ink(tint, alpha));
                }
            }

            private void WardSigns(float power, float grow)
            {
                bool spectrum = Matches(386, 95);
                bool sound = Matches(312, 96);
                bool curse = Matches(308, 91);
                bool rope = Matches(309, 110);
                bool seal = !_pal3A && _group == 391;
                bool immunity = Matches(355, 193);
                bool trap = _pal3A && _group is 543 or 595;
                Color hue = trap ? Indigo : sound ? Frost : Gold;
                Vector3 centre = Up * .57f;
                if (spectrum || sound)
                {
                    int waves = spectrum ? 5 : 3;
                    for (int i = 0; i < waves; i++)
                    {
                        float t = Repeat(_time * 1.26f + i / (float)waves, 1);
                        Color arc = spectrum ? ElementColor(i) : Frost;
                        float angle = spectrum ? PI * .72f : Turn * t;
                        ArcEdge(centre, angle, spectrum ? PI * 1.47f : Turn, 1.23f * t, .86f, .15f, arc, power * Sin(PI * t));
                        if (sound)
                        {
                            Ripple(centre, t, .027f, Ink(arc, power * Sin(PI * t)));
                        }
                    }
                }
                else if (curse || rope || seal)
                {
                    if (!rope)
                    {
                        Card(centre, _canvas.Right * (.74f * grow), _canvas.Up * (.74f * grow),
                            Ink(hue, power), ModernBrush.Seal, seal ? 0 : _time);
                    }
                    for (int i = 0; i < 3; i++)
                    {
                        float a = Turn * i / 3 + _time * 2;
                        if (seal)
                        {
                            Vector3 p = Radial(a) * .53f + centre;
                            Stroke(p + Up * .33f, p - Up * .33f, .082f, Ink(Ember, power));
                            Glint(p, .24f, Ink(Gold, power));
                        }
                        else if (rope)
                        {
                            Silk(a, .17f + i * .19f, .87f - .54f * grow, .14f, .17f, hue, power, _flash);
                        }
                        else
                        {
                            Vector3 anchor = Radial(a) * .78f + Up * .083f;
                            Stroke(centre, anchor, .029f, Ink(hue, power));
                            Glint(anchor, .28f, Ink(hue, power));
                        }
                    }
                }
                else
                {
                    bool twin = !_pal3A && _group == 321;
                    if (twin)
                    {
                        TwinPillars(power);
                    }
                    int count = immunity ? 5 : trap ? 6 : twin ? 2 : 4;
                    Card(Up * .038f, Vector3.right, Vector3.forward, Ink(hue, power), ModernBrush.Seal, _time);
                    for (int i = 0; i < count; i++)
                    {
                        float a = Turn * i / count + _time * (trap ? -.51f : 1.47f);
                        float height = trap ? 1.36f * grow : .56f + .26f * Sin(a * 2);
                        Color c = trap ? Indigo : ElementColor(i);
                        Vector3 p = Radial(a) * (trap ? 1.16f - .72f * grow : .57f) + Up * height;
                        if (trap)
                        {
                            Stroke(p, p - Up * height, .093f, Ink(c, power), .16f);
                            if (_group == 595)
                            {
                                Bolt(p, centre, i, 9, .017f, .12f, c, power * _flash, false);
                            }
                        }
                        else if (immunity)
                        {
                            HealingCurrent(a, .67f, 1.08f, c, Gold, power, false);
                        }
                        else
                        {
                            ArcEdge(p, a, 4.37f, .26f, 1, .094f, c, power);
                        }
                        Glint(p, .31f, Ink(c, power));
                    }
                }
                _canvas.Light(centre, hue, .31f * power, 1.3f);
            }
        }
    }
}
