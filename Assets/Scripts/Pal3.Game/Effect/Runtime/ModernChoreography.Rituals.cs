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
            // A short root task often launches several seconds of child effects.
            // Sample the gesture over that span without extending the script clock.
            private bool Ritual()
            {
                switch (_pal3A, _group)
                {
                    case (_, 254):
                        EmberGate();
                        return true;
                    case (false, 257):
                    case (true, 174):
                    case (false, 256):
                    case (false, 452):
                        PetalOffering();
                        return true;
                    case (false, 468):
                    case (true, 170):
                        Transfiguration();
                        return true;
                    case (false, 467):
                        Dissolve();
                        return true;
                    case (false, 262):
                        SwordStrike();
                        return true;
                    case (false, 376):
                        new Frame(_canvas, _time * .64f, 1.39f, 2.52f, _seed, _group, _pal3A).Spikes(false, ritual: true);
                        return true;
                    case (false, 337):
                    case (true, 40):
                        new Frame(_canvas, _time * .68f, 1.87f, 2.96f, _seed, _group, _pal3A).Gale(false);
                        return true;
                    case (false, 368 or 369):
                    case (true, 50):
                        new Frame(_canvas, _time, _group == 369 ? 1.19f : .82f, 2.22f, _seed, _group, _pal3A).Storm();
                        return true;
                    default:
                        return false;
                }
            }

            private void EmberGate()
            {
                float open = Ramp(_time, 0, .42f);
                float power = open * Ramp(_time, 2.41f, 1.67f);
                if (power <= .001f)
                    return;
                float pull = Ramp(_time, .56f, 1.81f);
                float radius = .74f * open * (1 - .32f * pull);
                Vector3 centre = Up * .034f;
                Card(centre, Vector3.right * .97f, Vector3.forward * .97f,
                    Ink(new Color(.036f, .005f, .024f), power), ModernBrush.Mist);
                Card(centre, Vector3.right * 1.11f, Vector3.forward * 1.11f,
                    Ink(Ember, power * .67f), ModernBrush.Fissure, _time);
                Card(centre, Vector3.right * radius, Vector3.forward * radius,
                    Ink(Gold, power), ModernBrush.Seal, .48f * _time);
                int count = _canvas.DetailCount(28);
                for (int i = 0; i < count; i++)
                {
                    float a = i * GoldenAngle - .64f * _time;
                    Vector3 d = Radial(a);
                    Vector3 p = centre + d * (radius * (.74f + .22f * Sample(i)));
                    float u = Repeat(Sample(i + 31) + _time * .97f, 1);
                    float lift = Sin(PI * u) * (.17f + .36f * pull) * (.46f + Sample(i));
                    Vector3 axis = Up * lift + Radial(a + PI * .5f) * .082f - d * (.29f * lift);
                    Card(p + axis, _canvas.Right * .143f, axis, Ink(Ember, power * .81f),
                        ModernBrush.Flame, i + 1.24f * _time);
                    Glow(p, .22f, Ink(Ember, .42f * power));
                    Vector3 spark = p + Up * (u * 1.62f) - d * (.39f * u * u);
                    Stroke(spark, spark - Up * (.03f + .16f * Sample(i + 47)), .006f,
                        Ink(Gold, power * Sin(PI * u)), .12f);
                }
                for (int i = 0; i < 3; i++)
                {
                    HealingCurrent(_time * 3.62f + Turn * i / 3, radius, .52f + pull * 1.74f,
                        Ember, Gold, power * .73f, false);
                }

                Glow(Up * (.38f + pull), .78f, Ink(Ember, power * pull * .66f));
                _canvas.Light(Up * .41f, Ember, power * .67f, 1.96f);
            }

            private void PetalOffering()
            {
                bool field = _group == 452;
                float span = field ? 4.72f : _group == 257 ? 1f : _pal3A ? 2f : 2.49f;
                float age = Clamp01(_time / span);
                float power = Ramp(age, 0, .21f) * Ramp(age, 1, .69f);
                if (power <= .001f)
                    return;
                float lift = Ramp(age, .28f, .89f);
                Color glow = field ? new Color(1.61f, .12f, .64f) : _group == 256 ? Gold : Jade;
                Color tip = field ? new Color(1.52f, .67f, 1.59f) : new Color(1.36f, 1.71f, .37f);
                Vector3 heart = Up * (field ? .19f + .69f * lift : .39f + .42f * lift);
                if (field)
                {
                    new Frame(_canvas, age * 1.67f, .72f, 1.74f, _seed, _group, _pal3A).Lotus(glow, tip, power, 1);
                    for (int i = 0; i < 3; i++)
                        HealingCurrent(_time * 1.89f + Turn * i / 3, .98f, 1.19f + .43f * lift, glow, tip, power * .68f, true);
                }
                Glow(heart, field ? .64f : .33f, Ink(glow, power * .72f));
                Glint(heart, .23f, Ink(tip, power * Pulse(age - .59f, .24f, .29f)));
                int count = _canvas.DetailCount(field ? 88 : 49);
                for (int i = 0; i < count; i++)
                {
                    float phase = Sample(i);
                    float u = Repeat(phase + age * (1.19f + .43f * Sample(i + 71)), 1);
                    float a = GoldenAngle * i + 2.83f * u + age * 3;
                    float r = (.3f + .69f * Sample(i + 101)) * (field ? 1.13f : .41f);
                    Vector3 p = Radial(a) * r * (1 - .51f * Sin(PI * age));
                    p += Up * (field ? .09f + u * 1.37f : .28f + u * .66f);
                    float alpha = power * Sin(PI * u);
                    if (field && i % 3 == 0)
                    {
                        Vector3 axis = (.046f + .049f * phase) * (Radial(a + 1.53f) + Up * (.47f + .72f * Sin(9 * u)));
                        Vector3 w = _canvas.Right * .027f + Up * (.021f * Cos(8 * u));
                        Strip(p - axis, p, Vector3.zero, w, Ink(glow, alpha * .38f), Ink(tip, alpha), ModernBrush.Silk);
                        Strip(p, p + axis, w, Vector3.zero, Ink(tip, alpha), Ink(glow, alpha), ModernBrush.Silk);
                    }
                    if (i % 7 == 0)
                        Glint(p, .096f, Ink(tip, alpha));
                    else
                        Glow(p, .014f + .038f * phase, Ink(i % 4 == 0 ? Jade : glow, alpha));
                }
                _canvas.Light(heart, glow, power * .39f, 1.22f);
            }

            private void Transfiguration()
            {
                // Two wakes exchange colours as the soul changes hands.
                float age = _time / (_pal3A ? 1.23f : 1.91f);
                float power = Ramp(age, 0, .16f) * Ramp(age, 1, .55f);
                if (power <= .001f)
                    return;
                float shift = Ramp(age, .17f, .71f);
                Color cold = _pal3A ? Jade : Frost;
                Color hot = _pal3A ? new Color(1.5f, .13f, .69f) : new Color(1.95f, .036f, .046f);
                Color light = Color.Lerp(cold, hot, shift);
                float spin = 6.81f * age;
                for (int i = 0; i < 4; i++)
                {
                    bool rises = i % 2 == 0;
                    float phase = rises ? shift : 1 - shift;
                    HealingCurrent(spin + i * PI * .5f, .29f + .49f * phase, .74f + .77f * phase,
                        rises ? hot : cold, Pearl, power * (.19f + .77f * phase), false);
                }

                Card(Up * .041f, Vector3.right * .78f, Vector3.forward * .78f, Ink(light, power), ModernBrush.Fissure, age);
                Glow(Up * .55f, .92f, Ink(light, power * .74f));
                Spray(Up * .53f, light, _time - .32f, 1.19f, 48, power);
                _canvas.Light(Up * .52f, light, power * .55f, 1.5f);
            }

            private void Dissolve()
            {
                float power = Ramp(_time, 0, .63f) * _fade;
                if (power <= .001f)
                    return;
                Color core = new(.53f, .064f, 1.36f);
                Vector3 heart = Up * 1.05f;
                Glow(heart, .46f, Ink(core, .5f * power));
                int count = _canvas.DetailCount(42);
                for (int i = 0; i < count; i++)
                {
                    float u = Repeat(Sample(i) + _time * (.36f + .43f * Sample(i + 52)), 1);
                    float a = GoldenAngle * i + u * 2.7f;
                    float spread = .31f + .63f * Sample(i + 123);
                    Vector3 p = heart + Radial(a) * (u * spread) + Up * (u * (.75f * Sample(i + 37) - .68f));
                    float alpha = power * Sin(PI * u);
                    if (i % 3 == 0)
                    {
                        Haze(p, .22f, .84f, Ink(new Color(.103f, .026f, .17f), .61f * alpha), _time + i);
                        Vector3 last = p;
                        for (int j = 1; j <= 12; j++)
                        {
                            float t = j / 12f;
                            Vector3 next = Vector3.Lerp(p, heart, t) + Radial(a + PI * .5f) * (Sin(PI * t) * u * .24f);
                            Stroke(last, next, .013f * (1.05f - t), Ink(core, alpha * .65f), .81f);
                            last = next;
                        }
                    }
                    Glow(p, .05f, Ink(i % 2 == 0 ? core : Frost, alpha));
                }
                _canvas.Light(heart, core, power * .39f, 1.47f);
            }

            private void SwordStrike()
            {
                float age = _time - .69f;
                if (age < -.06f || age > 1f)
                    return;
                float heat = Pulse(age, .06f, .77f);
                Vector3 p = Up * .052f;
                Card(p, Vector3.right * .67f, Vector3.forward * .67f, Ink(Ember, heat), ModernBrush.Fissure, age);
                Glow(p, .44f, Ink(Ember, heat));
                Glint(p, .58f, Ink(Gold, Pulse(age, .056f, .19f)));
                Spray(p, Gold, age, 1.91f, 51, _fade);
                _canvas.Light(p + Up * .12f, Ember, heat * .71f, 1.33f);
            }
        }
    }
}
