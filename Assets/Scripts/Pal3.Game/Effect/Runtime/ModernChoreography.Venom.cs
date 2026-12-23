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
            private void PoisonWeather(float power)
            {
                bool bog = Matches(339, 88);
                bool storm = Matches(378, 81);
                bool fire = Matches(379, 77);
                bool wrath = _pal3A && _group == 76;
                bool rain = Matches(380, 85);
                bool sand = Matches(398, 115);
                bool curse = Matches(363, 74);
                Color poison = new(.64f, 1.21f, .066f);
                Color hue = wrath || sand ? Ember : storm || curse ? new Color(.94f, .16f, 1.64f) : poison;
                Color smoke = Color.Lerp(Color.black, hue, .12f);
                if (curse)
                {
                    float crown = 1.04f - .77f * _windup;
                    for (int i = 0; i < 3; i++)
                    {
                        Vector3 bead = ArcEdge(Up * crown, _time * 1.93f + Turn * i / 3,
                            1.79f, .57f, .39f, .081f, hue, power);
                        Glint(bead, .12f, Ink(hue, power));
                    }
                }
                if (storm)
                {
                    // Three staggered leaders strike the same poisoned ground.
                    for (int i = 0; i < 3; i++)
                    {
                        float pulse = power * Pulse(_offset + .26f - i * .13f, .09f, .23f);
                        if (pulse > .001f)
                        {
                            Bolt(Up * 2.37f + Radial(i * GoldenAngle) * .69f, Up * .07f,
                                i + 42, 17, .024f, .207f, hue, pulse, true);
                            Glint(Up * .12f, .75f, Ink(poison, pulse));
                        }
                    }
                }
                if (curse || fire || wrath || bog)
                {
                    ModernBrush ground = curse ? ModernBrush.Seal : bog ? ModernBrush.Mist : ModernBrush.Fissure;
                    Card(Up * .034f, Vector3.right, Vector3.forward, Ink(hue, .71f * power), ground, _time);
                }
                int count = _canvas.DetailCount(sand || rain ? 66 : 24);
                for (int i = 0; i < count; i++)
                {
                    float u = Repeat(Sample(i) + _time * (sand ? 1.23f : rain ? 1.94f : .56f), 1);
                    float a = i * GoldenAngle;
                    float alpha = power * Sin(u * PI);
                    Vector3 foot = Radial(a) * (.15f + .69f * Sample(i + 79)) + Up * .042f;
                    if (rain || bog)
                    {
                        float splash = Ramp(u, .7f, 1);
                        Vector3 p = foot + Up * (rain ? Max(0, .7f - u) * 2.8f : .14f * Sin(PI * u));
                        float coat = alpha * (1 - splash);
                        if (rain)
                        {
                            Stroke(p, p + Up * .32f, .013f, Ink(poison, coat), .02f);
                        }
                        else
                        {
                            float radius = .033f + .074f * u;
                            Haze(p, radius * 1.51f, 1, Ink(smoke, coat), _time + i);
                            Glow(p + (_canvas.Up - _canvas.Right) * radius * .32f, radius * .42f, Ink(Pearl, coat));
                        }
                        Glow(p, rain ? .069f : .137f, Ink(poison, coat));
                        if (splash > 0)
                        {
                            Ripple(foot, .22f * splash, .014f, Ink(poison, power * Sin(PI * splash)), 14);
                        }
                        continue;
                    }
                    if (sand)
                    {
                        float turn = 8 * u + (i % 2) * PI + .19f * Sample(i + 7) - _time * 2.41f;
                        Vector3 grain = Radial(turn) * (.86f - .69f * u) + Up * (.05f + u + .08f * Sample(i + 9));
                        Vector3 tail = grain + Radial(turn - PI / 2) * .14f - Up * .063f;
                        Stroke(grain, tail, .034f, Ink(Ember, alpha * .51f), .04f);
                        Stroke(grain, tail, .009f, Ink(Gold, alpha), .02f);
                        Glow(grain, .066f, Ink(hue, alpha));
                        continue;
                    }
                    if (fire || wrath)
                    {
                        Vector3 root = wrath ? foot * (1 - .87f * _windup) : foot;
                        Vector3 axis = Up * ((wrath ? .74f : .36f) * (.39f + u));
                        Card(root + axis, _canvas.Right * .21f, axis, Ink(Ember, alpha * .81f), ModernBrush.Flame, _time + i);
                        Glow(root + axis * .47f, .24f, Ink(hue, alpha * .46f));
                        foot = root;
                    }
                    Vector3 drift = Radial(a + 3 * u) * (storm ? .61f * u : .24f);
                    Vector3 cloud = foot + drift + Up * (curse ? 1.29f * (1 - u) : u * (fire || wrath ? 1.48f : .86f));
                    Haze(cloud, .25f + .26f * u, .92f, Ink(smoke, alpha * .75f), _time + i);
                    Glow(cloud - Up * .12f, .24f, Ink(hue, .38f * alpha));
                    Glint(cloud, .073f, Ink(hue, alpha));
                }
                _canvas.Light(Up * .29f, hue, power * (.26f + .45f * _flash), 1.3f);
            }

            private void Brood(float power)
            {
                bool ant = Matches(307, 109) || _pal3A && _group == 256;
                bool nest = _pal3A && _group == 149;
                bool drain = !_pal3A && _group == 389;
                bool eclipse = !_pal3A && _group == 390;
                Color hue = drain ? Ember : eclipse ? Indigo : Gold;
                int count = _canvas.DetailCount(ant || eclipse ? 99 : 52);
                for (int i = 0; i < count; i++)
                {
                    float u = Repeat(Sample(i) + _time * (ant ? .64f : 1.16f), 1);
                    float a = GoldenAngle * i;
                    float alpha = power * Sin(u * PI);
                    float reach = .43f + .62f * Sample(i + 48);
                    Vector3 p;
                    if (ant)
                    {
                        p = Radial(a + .13f * Sin(13 * u)) * (.17f + reach * Max(0, 1 - 2 * u));
                        p += Up * (.047f + Max(0, 2 * u - 1));
                    }
                    else if (nest || drain)
                    {
                        p = Radial(a + 3 * u) * reach * (nest ? u : 1 - u) + Up * (.14f + u);
                    }
                    else
                    {
                        float dive = Ramp(u, .24f, .72f);
                        p = Radial(a + u * 2) * reach * (1 - .8f * dive);
                        p += Up * (.48f + (eclipse ? 1.19f * (1 - dive) : .34f * Sin(a + 8 * u)));
                    }
                    float beat = Abs(Cos(_time * 29 + i));
                    Vector3 wing = _canvas.Right * (ant ? .013f : .008f + .057f * beat);
                    Vector3 body = _canvas.Up * .021f;
                    Color ink = Ink(new Color(.081f, .035f, .026f), alpha);
                    _canvas.Quad(p - wing, p - body, p + wing, p + body, ink, ink, ink, ink, ModernBrush.Solid);
                    Glow(p + body, ant ? .038f : .065f, Ink(hue, alpha));
                    if (!ant)
                    {
                        Vector3 trail = drain || nest ? Radial(a + 3 * u - PI / 2) * (drain ? 1 - u : u) - Up * .46f
                            : Radial(a + u * 2 - .49f) + Up * (eclipse ? 1 : -.43f * Cos(a + u * 8));
                        Stroke(p, p + trail * .18f, .013f, Ink(hue, .87f * alpha), 0);
                    }
                }
                if (nest)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        float t = Repeat(_time * 1.18f + i / 3f, 1);
                        Ripple(Up * (.035f + t * .21f), .46f * t, .033f, Ink(Gold, power * Sin(t * PI)));
                    }
                }
                Vector3 heart = Up * (drain ? 1.14f : nest ? .14f : .48f);
                Glow(heart, .54f, Ink(hue, power * (.27f + .61f * _flash)));
                _canvas.Light(heart, hue, .36f * power, 1.28f);
            }

            private void Spectres(float power)
            {
                bool descend = Matches(311, 540);
                bool prison = Matches(313, 97);
                bool rage = Matches(314, 539);
                bool serpent = !_pal3A && _group == 315;
                bool steal = Matches(348, 98);
                bool escape = !_pal3A && _group == 485;
                bool shroud = !_pal3A && _group == 503;
                bool banner = _pal3A && _group is 304 or 305;
                bool dream = _pal3A && _group == 607;
                bool fate = _pal3A && _group == 578;
                bool slay = _pal3A && _group == 99;
                Color soul = rage || slay ? Ember : serpent || escape || steal ? Jade : new Color(1.04f, .21f, 1.47f);
                float gather = Ramp(_offset, -.49f, .02f);
                float scatter = Ramp(_offset, .015f, .76f);
                bool returnSoul = Matches(342, 545) || !_pal3A && _group == 394;
                int trails = serpent || escape || steal ? 1 : prison ? 6 : banner || fate ? 2 : shroud ? 8 : 4;
                if (prison || rage || banner)
                {
                    Card(Up * .039f, Vector3.right, Vector3.forward, Ink(soul, power),
                        rage ? ModernBrush.Fissure : ModernBrush.Seal, _time);
                }
                for (int i = 0; i < trails; i++)
                {
                    float a = i * Turn / trails + _time * (dream ? .72f : prison ? .94f : 2.81f);
                    Color hue = fate && i == 0 ? Pearl : soul;
                    Vector3 last = default;
                    int segments = _canvas.DetailCount(26);
                    for (int j = 0; j <= segments; j++)
                    {
                        float u = j / (float)segments;
                        float rise = .08f + u * (rage ? .86f : 1.09f);
                        float angle = a + u * (serpent ? 14.3f : 3.57f);
                        float radius = .59f - .43f * gather * u + scatter * (rage ? 1.23f : .26f);
                        if (descend || shroud)
                        {
                            rise = (1 - u) * .91f + .73f * (1 - _windup) + .14f;
                        }
                        if (serpent || prison)
                        {
                            radius = .77f - .47f * gather;
                            angle = prison ? a + (i % 2 == 0 ? u : -u) * 2.14f : angle;
                        }
                        Vector3 p;
                        if (banner)
                        {
                            p = _canvas.Right * ((i - .5f) * .97f + .146f * Sin(_time * 7 + u * 5)) + Up * (1.53f * u);
                        }
                        else if (dream || fate)
                        {
                            p = Radial(angle) * .69f + Up * (.57f + .32f * Sin(angle * 2 + i));
                        }
                        else if (steal || escape)
                        {
                            float reach = steal ? u * (.21f + .94f * gather) : .16f * Sin(angle);
                            p = Up * (.46f + (escape ? .98f : .48f) * u) + _canvas.Right * reach;
                            p += _canvas.Up * (.18f * Sin(PI * u) * Cos(2 * angle));
                        }
                        else if (slay)
                        {
                            p = Up * .52f + (_canvas.Right * Cos(a) + _canvas.Up * Sin(a)) * (1 - u) * 1.26f;
                        }
                        else if (returnSoul)
                        {
                            p = Radial(angle) * (.86f - .69f * u) + Up * (.14f + (1 - u) * .91f + .69f * scatter * u);
                        }
                        else
                        {
                            p = Radial(angle) * radius + Up * rise;
                        }
                        float width = (banner || serpent || steal ? .146f : .081f) * u;
                        if (j > 0)
                        {
                            Stroke(last, p, width, Ink(hue, .54f * power * u));
                            Stroke(last, p, .013f * u, Ink(Pearl, power * u));
                            if (prison && j % 3 == 0)
                            {
                                Vector3 link = Vector3.Cross(p - last, _canvas.Forward).normalized * .042f;
                                Stroke(p - link, p + link, .014f, Ink(Gold, power));
                            }
                        }
                        if (j % 7 == 4)
                        {
                            Haze(p, .26f, 1.21f, Ink(new Color(.09f, .035f, .15f), power * u), _time + i + j);
                        }
                        last = p;
                    }
                    if (!slay || i == 0)
                    {
                        Glint(last, .21f, Ink(hue, power));
                        if (steal || escape || descend || serpent)
                        {
                            Glow(last, .23f, Ink(hue, power * .69f));
                            Glow(last + Up * .019f, .067f, Ink(Pearl, power));
                        }
                    }
                }
                if (rage || slay)
                {
                    Spray(Up * .5f, soul, _offset, 2.59f, 36, power);
                }
                _canvas.Light(Up * .48f, soul, .38f * power, 1.29f);
            }
        }
    }
}
