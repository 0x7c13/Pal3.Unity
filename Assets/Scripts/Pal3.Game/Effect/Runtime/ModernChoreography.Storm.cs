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
            public void Storm()
            {
                bool forks = Matches(370, 54);
                bool ignition = Matches(371, 71);
                bool strike = Matches(369, 51);
                bool dome = Matches(372, 53);
                Color corona = ignition ? Ember : strike ? new Color(.055f, .51f, 1.9f) : new Color(.28f, .094f, 1.83f);
                float gather = Ramp(_windup, 0, .59f);
                float power = _fade * gather * Ramp(_offset, .56f, .27f);
                float discharge = Pulse(_offset, .086f, .18f);
                float returnStroke = Pulse(_offset - .19f, .041f, .11f);
                float surge = discharge + .53f * returnStroke;
                // The early strokes are on the sound clock, independent of the damage tick.
                if (strike)
                {
                    float volley = Pulse(_time, .04f, .16f) + Pulse(_time - (_pal3A ? .2f : .1f), .04f, .16f)
                        + Pulse(_time - (_pal3A ? .5f : .3f), .04f, .16f) + Pulse(_time - (_pal3A ? .7f : .5f), .04f, .16f);
                    surge = Max(surge, Min(volley, 1));
                    power = Max(power * .42f, surge * _fade);
                }
                else if (dome)
                {
                    float release = Pulse(_time - (_pal3A ? 1.5f : 1.6f), .1f, .32f);
                    surge = Max(surge, release);
                    Vector3 core = Up * (1.21f - .92f * Ramp(_time, 1.36f, 1.77f));
                    Glow(core, .51f, Ink(Indigo, power));
                    Glint(core, .34f + .39f * release, Ink(Pearl, power));
                }
                else if (Matches(368, 50))
                {
                    surge = Max(surge, Pulse(_time - .12f, .12f, .41f));
                    power = Max(power, surge * _fade);
                }
                if (dome)
                {
                    for (int i = 0; i < 5; i++)
                    {
                        float phase = Repeat(.72f * _time + .2f * i, 1);
                        float radius = .91f * Cos(PI * phase * .5f);
                        Ripple(Up * phase, radius, .012f, Ink(corona, .49f * power * Sin(phase * PI)), 32);
                    }
                }

                int targets = _canvas.Targets.Length;
                int channels = targets > 1 ? targets : forks ? 3 : 1;
                if (forks)
                    RollingThunder(corona);

                float reach = Max(surge, Ramp(_windup, .16f, .86f));
                if (dome)
                    reach *= Ramp(_time, 1.31f, 1.5f);
                for (int i = 0; i < channels; i++)
                {
                    int key = 800 + i * 997;
                    Vector3 centre = targets > i ? _canvas.Targets[i] : Vector3.zero;
                    Vector3 ground = centre + Up * .063f;
                    bool primary = i == 0 || targets > 1;
                    if (primary)
                    {
                        Thunderhead(ground, key, corona, ignition, power, surge);
                    }

                    // A faint searching leader touches the target just ahead of the return stroke.
                    Vector3 foot = ground + Up * (1.52f * (1 - reach));
                    float lean = forks && targets <= 1 ? (i - 1) * 1.27f : .89f * Cos(4.7f * i + .81f);
                    Vector3 sky = centre + Up * (2.52f + .45f * Sample(key)) + _canvas.Right * (lean + (strike ? 1.37f : 0));
                    float charge = reach * (.53f + .25f * Sin(11 * _time + i)) + .82f * surge;
                    float width = (.011f + .011f * surge) * (primary ? 1 : .64f);
                    Bolt(foot, sky, key, channels > 2 ? 32 : 64, width, .18f + .16f * reach, corona, power * charge, true);
                    if (channels == 1)
                    {
                        Vector3 fork = centre + Up * 2.1f - _canvas.Right * 1.27f;
                        Bolt(foot, fork, key + 1707, 32, .012f, .28f, corona, power * charge * .74f, true);
                    }
                }

                _canvas.Light(Up * .68f, Color.Lerp(corona, Pearl, .32f), power * (.07f + .8f * surge), 2.24f);
            }

            // Nine Heavens sweeps a fan of early downstrokes across the formation.
            // These are visual precursors only. The main stroke still owns the hit.
            private void RollingThunder(Color corona)
            {
                for (int i = 0; i < 9; i++)
                {
                    float onset = _pal3A
                        ? i switch
                        {
                            0 => 0,
                            1 => .3f,
                            2 => .4f,
                            3 => .6f,
                            4 => 1.4f,
                            _ => 1.5f + (i - 5) * .037f
                        }
                        : i switch
                        {
                            0 => 0,
                            1 => .2f,
                            2 => .3f,
                            3 => .5f,
                            _ => .8f + (i - 4) * .037f
                        };
                    float phase = _time - onset;
                    if (phase < 0 || phase > .32f)
                        continue;

                    float pulse = Pulse(phase - .067f, .067f, .214f) * _fade;
                    Vector3 foot = Radial(GoldenAngle * i) * (.59f + Sample(233 + i) * .51f) + Up * .073f;
                    Vector3 sky = foot + Up * 2.41f - _canvas.Right * (1.38f + Sample(i));
                    Bolt(foot, sky, 7800 + i * 240, 32, .018f, .25f, corona, pulse, true);
                    Glow(foot + Up * .069f, .31f, Ink(Gold, pulse));
                    Glow(foot + Up * .19f, .42f, Ink(corona, .58f * pulse));
                    Glint(foot, .23f, Ink(Pearl, pulse));
                    Haze(foot + Up * phase, .19f + phase * .34f, .73f,
                        Ink(new Color(.16f, .15f, .26f), Sin(PI * phase / .32f) * .46f * _fade), _time + i);
                }
            }

            private void Thunderhead(Vector3 ground, int key, Color corona, bool ignition, float power, float surge)
            {
                float elapsed = Max(0, _offset);
                float expansion = 1 - Exp(-6 * elapsed);
                float smoke = Ramp(_offset, -.045f, .12f) * Ramp(_offset, 1.1f, .26f);
                float wind = Ramp(_offset, -.04f, -.28f);
                Color ash = Color.Lerp(new Color(.087f, .071f, .14f), corona, surge * .43f);
                Color plasma = ignition ? Gold : Frost;
                bool crowded = _canvas.Targets.Length > 2;
                for (int i = 0; i < (crowded ? 7 : 12); i++)
                {
                    Vector3 edge = Radial(i * GoldenAngle + Sample(key + i)) * (.37f + .49f * Sample(key + i + 40));
                    float lift = .086f + .62f * Sample(key + i + 90);
                    Vector3 cloud = ground + edge * (.31f + .84f * expansion) + Up * (elapsed * lift);
                    float size = .14f + .21f * expansion + .14f * Sample(key + i + 12);
                    Haze(cloud, size, .62f + lift, Ink(ash, smoke * _fade * .52f), i + _time * .83f);

                    if (ignition)
                    {
                        Vector3 axis = Up * (.13f + lift * .41f);
                        Card(ground + edge + axis, _canvas.Right * .2f, axis, Ink(Ember, power * .79f), ModernBrush.Flame, _time + i);
                    }

                    float u = Repeat(_time * 1.4f + Sample(key + i + 65), 1);
                    Vector3 wisp = ground + edge * (1 - .54f * u) + Up * (.024f + 1.64f * u * lift);
                    Glow(wisp, .066f, Ink(plasma, power * wind * Sin(PI * u)));
                    if (i % (crowded ? 3 : 2) == 0)
                    {
                        Vector3 source = ground + edge * (.57f * wind);
                        Vector3 tip = Vector3.Lerp(ground + edge * (.66f + expansion) + Up * (.09f * lift), wisp, wind);
                        float arc = wind * Sin(PI * u) * .79f + surge * .83f;
                        Bolt(source, tip, key + 500 + i * 30, crowded ? 8 : 16, .008f, .104f, corona, arc * power, false);
                    }
                }

                // A creeping ground discharge remains visible outside the hit flash.
                float spread = .64f + .57f * expansion;
                float trail = Ramp(_offset, -.073f, .088f) * Ramp(_offset, .91f, .24f);
                Card(ground, Vector3.right * spread, Vector3.forward * spread,
                    Ink(corona, _fade * (.23f * power + .68f * trail)), ModernBrush.Fissure, _time + key % 11);
                float radius = .41f + .38f * surge;
                Card(ground, Vector3.right * radius, Vector3.forward * radius, Ink(corona, power * .52f), ModernBrush.Spark);
                Vector3 contact = ground + Up * .27f;
                Glow(contact, .84f, Ink(corona, power * (.17f + .41f * surge)));
                Card(contact, _canvas.Right * 1.13f, _canvas.Up * .065f, Ink(plasma, .71f * power * surge), ModernBrush.Spark);
                Glint(contact, .41f, Ink(Pearl, power * surge));
                Spray(ground, plasma, _offset, 2.02f + .55f * Sample(key + 21), crowded ? 64 / _canvas.Targets.Length : 43, _fade * Ramp(_offset, 0, .046f));
                Spray(ground, Gold, _offset - .054f, 1.24f + .53f * Sample(key + 34), crowded ? 34 / _canvas.Targets.Length : 23, _fade * Ramp(_offset, .054f, .13f));
            }

            // A flash holds its leaders still. The tip advances between discharges,
            // but each return stroke takes a different path through the air.
            private void Bolt(Vector3 start, Vector3 end, int index, int steps, float width,
                float jitter, Color corona, float power, bool branch)
            {
                Vector3 span = end - start;
                if (power < .002f || span.sqrMagnitude < .00001f)
                    return;

                int segments = steps > 32 ? 18 : steps > 16 ? 13 : steps > 8 ? 7 : 5;
                float floor = Min(start.y, end.y) - .015f;
                Vector3 side = Vector3.Cross(_canvas.Forward, span);
                side = side.sqrMagnitude > .00001f ? side.normalized : _canvas.Right;
                int flash = FloorToInt(_time * 5.6f + Sample(index + 13));
                int key = unchecked(index + flash * 131);
                float spread = Min(jitter, span.magnitude * .22f);
                float sign = Sample(index + 85) < .5f ? -1 : 1;
                Vector3 previous = start;
                float lastWidth = width;
                float lastAlpha = power;
                for (int i = 1; i <= segments; i++)
                {
                    float t = i / (float)segments;
                    Vector3 point = end;
                    if (i < segments)
                    {
                        // Long conducting runs punctuated by a short, steep
                        // dogleg. No spline interpolation or averaged tangents.
                        float u = (i + .86f * (Sample(key + i) - .5f)) / segments;
                        float elbow = sign * (.095f + .32f * Sample(key + i + 31));
                        float drift = .79f * (Sample(index + i / 3 + 61) - .5f);
                        float depth = .36f * (Sample(key + i + 57) - .5f);
                        point = start + span * u + spread * (side * (elbow + drift) + _canvas.Forward * depth);
                        point.y = Max(floor, point.y);
                        if (Sample(key + i + 90) > .31f)
                            sign = -sign;
                    }

                    float fade = branch ? 1 - .27f * t : 1 - t * t;
                    float thickness = width * fade * (.81f + .34f * Sample(index + 138 + i));
                    Vector3 cross = Vector3.Cross(_canvas.Forward, point - previous);
                    Vector3 normal = cross.sqrMagnitude > 1e-8f ? cross.normalized : side;
                    Vector3 a = normal * lastWidth;
                    Vector3 b = normal * thickness;
                    float alpha = power * fade;
                    Strip(previous, point, a * 4.1f, b * 4.1f, Ink(corona, .44f * lastAlpha),
                        Ink(corona, .44f * alpha), ModernBrush.Ribbon);
                    Strip(previous, point, a, b, Ink(Pearl, lastAlpha), Ink(Pearl, alpha), ModernBrush.Ribbon);
                    if (i < segments)
                        Glow(point, 1.57f * thickness, Ink(Pearl, .89f * alpha));

                    if (branch && i < segments && i % 3 == 2 && Sample(key + 162 + i) > .21f)
                    {
                        Glow(point, width * 8.1f + .083f, Ink(corona, .24f * alpha));
                        Vector3 fork = side * (sign * (.21f + .59f * Sample(key + i + 161)));
                        float fall = Min(point.y - floor, .16f + .61f * Sample(key + i + 182));
                        Bolt(point, point + fork - Up * fall, index + 202 + i * 97, segments > 13 ? 16 : 8,
                            .43f * width, .13f, corona, power * .86f, false);
                    }

                    previous = point;
                    lastWidth = thickness;
                    lastAlpha = alpha;
                }
            }

            // Insertion sort over tiny, stack-owned batches. Equal-depth
            // neighbours retain their emission order as the camera moves.
            private void QueueDepth(System.Span<int> order, System.Span<float> depths, int i, Vector3 position)
            {
                float depth = Vector3.Dot(position, _canvas.Forward);
                depths[i] = depth;
                int j = i;
                while (j > 0 && depths[order[j - 1]] < depth)
                {
                    order[j] = order[j - 1];
                    j--;
                }
                order[j] = i;
            }

            public void Inferno(bool meteor)
            {
                bool sea = Matches(473, 49);
                bool vortex = Matches(475, 72);
                bool triad = Matches(476, 47);
                bool eruption = Matches(480, 73);
                bool candle = Matches(367, 45);
                float gather = candle ? Ramp(_time, 0, .24f) : Ramp(_windup, .08f, 1);
                // PAL3 opens with wind and ignition together. Let the fire
                // race across the floor before the main pillars rise.
                bool fireGust = sea && !_pal3A;
                if (fireGust)
                    gather = Max(gather, .64f * Ramp(_time, 0, .36f));
                float sustain = _fade * Ramp(_offset, 1.27f, .18f);
                float burn = gather * sustain;
                float surge = Pulse(_offset, .26f, .49f);
                if (candle)
                {
                    float ignition = Pulse(_time - .09f, .09f, .36f);
                    if (_pal3A)
                        ignition += Pulse(_time - .4f, .08f, .34f) + Pulse(_time - .9f, .08f, .34f) + Pulse(_time - 1.4f, .08f, .34f);
                    surge = Max(surge, ignition);
                }
                else if (sea && _pal3A)
                {
                    float wave = Ramp(_time, .11f, 1.36f);
                    Ripple(Up * .042f, 1.6f * wave, .058f, Ink(Gold, Sin(PI * wave) * .84f));
                    Card(Up * .81f, _canvas.Right * .16f, Up * .81f,
                        Ink(Gold, Pulse(_time - .3f, .23f, .66f)), ModernBrush.Flame, _time);
                }
                int count = sea ? _canvas.DetailCount(23) : triad ? 12 : candle ? 7 : 13;
                if (meteor)
                {
                    Comets();
                }

                if (eruption)
                {
                    StarQuake(burn);
                }

                // Fractures open under pressure before the gas ignites. Drive
                // their afterglow separately so the last embers outlive the flame.
                float ground = (meteor ? Ramp(_offset, -.12f, .04f) : gather) * _fade;
                float spread = (sea || eruption ? 1.47f : candle ? .56f : .91f) * (.61f + .39f * gather);
                Card(Up * .026f, Vector3.right * spread, Vector3.forward * spread,
                    Ink(Ember, ground * (.51f + .44f * surge)), ModernBrush.Fissure, _time);
                if (sea)
                {
                    FireFront(burn, surge);
                }
                else if (candle)
                {
                    CinderWreath(sustain);
                }

                float firstFlame = _pal3A ? .5f : 0;
                float triadRadius = 0;
                if (triad)
                {
                    triadRadius = .29f + .86f * Ramp(_time, .4f, 1.38f);
                    float flare = Pulse(_time - firstFlame, .12f, .54f);
                    FloorGlow(Up * .039f, .81f, Ink(Gold, .45f * burn + .41f * sustain * flare));
                }

                System.Span<int> order = stackalloc int[count];
                System.Span<float> depths = stackalloc float[count];
                System.Span<Vector3> directions = stackalloc Vector3[count];
                for (int i = 0; i < count; i++)
                {
                    float a = triad ? i * Turn / 12 + .28f * _time : GoldenAngle * i;
                    directions[i] = Radial(a + (vortex ? _time * 3 : 0));
                    QueueDepth(order, depths, i, directions[i] * (triad ? 1 : Sqrt((i + 1f) / count)));
                }

                for (int k = 0; k < count; k++)
                {
                    int i = order[k];
                    float distance = triad ? triadRadius : Sqrt((i + 1f) / count);
                    Vector3 radial = directions[i];
                    Vector3 basePoint = radial * (distance * (sea ? 1.02f : candle ? .31f : .53f));
                    float seed = Sample(i) * Turn;
                    float height = (.48f + .54f * Sample(i + 40)) * (.16f + .59f * gather + .68f * surge);
                    float flame = Ramp(_windup, distance * .58f, distance * .59f + .41f);
                    if (fireGust)
                        flame = Max(flame, Pulse(_time - .68f * distance, .16f, .59f));
                    if (meteor)
                    {
                        flame *= Ramp(_offset, -.16f, .01f);
                    }

                    height *= flame * (1 - .24f * distance) * Ramp(_offset, 1.54f, .11f);
                    float width = (.137f + .102f * Sample(i + 83)) * (.5f + .5f * flame);
                    float amplitude = (.62f + .23f * Sin(seed + 9 * _time)) * sustain * flame * (sea ? .73f : .84f);
                    if (triad)
                    {
                        float ignition = firstFlame + (i % 3) * .5f;
                        float plume = Pulse(_time - ignition, .12f, .54f);
                        amplitude = Max(amplitude, sustain * plume);
                        // The first PAL3 burst precedes the spreading flame front.
                        height = Max(height * (.91f + .75f * plume), .57f * plume);
                    }

                    if (candle)
                    {
                        height *= 1.23f;
                    }
                    // Break the front into staggered, rising plumes.
                    float burst = Pulse(_offset + .24f - distance * .36f, .21f, .45f);
                    height *= .86f + .39f * burst;
                    Vector3 start = basePoint + Up * .016f;
                    Vector3 drift = radial * (.23f * Sin(_time * 6 + seed)) + (vortex ? Vector3.Cross(radial, Up) * .61f : Vector3.zero);
                    if (sea)
                    {
                        height *= 1.23f + .23f * Sin(seed + _time * 7);
                        width *= 1.7f;
                        amplitude *= .95f;
                        drift += radial * (.38f * surge) + _canvas.Right * (.31f * Sin(_time * 4 + seed));
                    }
                    if (height > .015f)
                    {
                        Vector3 axis = (Up + drift) * (.5f * height);
                        Vector3 span = _canvas.Right * width;
                        Haze(start + axis * 1.25f, width * 1.35f, 1.52f, Ink(new Color(.135f, .037f, .025f), amplitude * .72f),
                            seed + _time * .69f);
                        Card(start + axis, span, axis, Ink(Ember, amplitude), ModernBrush.Flame, _time + seed);
                        Card(start + axis * .62f, .54f * span, axis * .62f, Ink(Gold, amplitude * .76f), ModernBrush.Flame, _time + seed);
                        Glow(start + axis * .43f, width, Ink(Ember, amplitude * .55f));
                    }

                    if (i % 2 == 1)
                    {
                        float smoke = Ramp(_offset, -.78f, .21f) * Ramp(_offset, 1.8f, .36f) * _fade;
                        Vector3 p = start + Up * (height * .68f + Max(0, _offset) * .58f) + drift;
                        Color ash = Color.Lerp(new Color(.047f, .04f, .061f), new Color(.54f, .125f, .043f), amplitude);
                        Haze(p, .33f, 1.32f, Ink(ash, smoke * .55f), seed + _time * .49f);
                    }
                }

                float lift = gather * _fade * Ramp(_offset, 1.62f, .24f);
                int sparks = _canvas.DetailCount(sea ? 142 : candle ? 51 : 84);
                for (int i = 0; i < sparks; i++)
                {
                    float x = Repeat(Sample(i) + _time * (.46f + .74f * Sample(i + 41)), 1);
                    float turn = i * GoldenAngle + x * (vortex ? 4f : 1.26f);
                    Vector3 direction = Radial(turn);
                    float r = (.15f + .59f * Sample(i + 55) + .27f * x) * spread;
                    float h = (1.11f + .85f * Sample(i + 82)) * (candle ? .8f : 1);
                    Vector3 p = direction * r + Up * (x * h);
                    float size = .003f + .008f * Sample(i + 192);
                    float intensity = Sin(PI * x) * lift * (.52f + .48f * Sample(i + 92));
                    Vector3 drift = Up * h + Vector3.Cross(direction, Up) * r * (vortex ? 4 : 1.26f);
                    Stroke(p, p - drift * (.018f + .041f * Sample(i + 17)), size, Ink(Gold, intensity), 0);
                    Glow(p, size * 4, Ink(Ember, intensity * .78f));
                }

                Spray(Up * .14f, Gold, _offset, sea ? 2.73f : 1.53f, sea ? 73 : 33, _fade);
                _canvas.Light(Up * (.21f + .25f * surge), Ember, burn * (.39f + .37f * surge), 1.95f);
            }

            // Ignite broken arcs of fire around the single target. A handful
            // of larger cinders drift outward and cool as the core burns down.
            private void CinderWreath(float sustain)
            {
                float power = sustain * Ramp(_windup, .014f, .39f);
                if (power < .002f)
                    return;

                float spread = Ramp(_offset, -.61f, .63f);
                float radius = .39f + .17f * _windup + .38f * spread;
                int count = _canvas.DetailCount(27);
                for (int i = 0; i < count; i++)
                {
                    float seed = Sample(i + 173);
                    float age = Repeat(seed + _time * (.77f + .33f * Sample(i + 9)), 1);
                    Vector3 d = Radial(GoldenAngle * i + .64f * age);
                    Vector3 p = d * (radius * (.61f + age * .53f)) + Up * (.04f + age * age * (.62f + seed * .67f));
                    float strength = power * Sin(PI * age);
                    Vector3 half = (Up + d * (.61f * age)) * (.12f + seed * .19f);
                    Card(p + half, _canvas.Right * (.12f + .08f * seed), half,
                        Ink(Ember, strength * .94f), ModernBrush.Flame, i + _time);
                    Glow(p, .16f, Ink(Color.Lerp(Gold, Ember, age), strength * .53f));
                    if (i % 3 == 0)
                    {
                        Haze(p + half, .31f, .82f, Ink(new Color(.81f, .18f, .031f), strength * .34f), i + _time);
                    }
                }
                Glow(Up * .17f, radius * 1.18f, Ink(Ember, power * .43f));
            }

            private void FireFront(float power, float surge)
            {
                float front = Ramp(_offset, -.27f, .57f);
                float wave = _fade * Pulse(_offset - .13f, .38f, .64f);
                Vector3 centre = Up * .016f;
                Card(centre, Vector3.right * 1.44f, Vector3.forward * 1.44f,
                    Ink(new Color(.22f, .026f, .014f), power * .69f), ModernBrush.Mist);

                // Two overlapping low flame fronts bridge the taller peaks.
                // The pressure wave pushes flying ash beyond the leading edge.
                int count = _canvas.DetailCount(36);
                for (int i = 0; i < count; i++)
                {
                    float phase = Sample(i + 41);
                    float angle = GoldenAngle * i + .26f * Sin(phase * Turn + _time);
                    Vector3 radial = Radial(angle);
                    float radius = .18f + .71f * Sqrt((i + .59f) / count);
                    float advance = .57f + .43f * Ramp(_windup, .31f, .97f);
                    Vector3 root = centre + radial * (radius * advance);
                    float heat = power * (.31f + .11f * Sin(_time * 7.61f + i));
                    Vector3 axis = (Up + radial * (.23f + .57f * front)) * (.081f + .116f * phase + .057f * surge);
                    Card(root, radial * .48f, Vector3.Cross(radial, Up) * .42f, Ink(Ember, heat * .78f), ModernBrush.Spark);
                    Card(root + axis, _canvas.Right * .36f, axis, Ink(Ember, heat), ModernBrush.Flame, _time * 1.43f + i);
                    if (wave > .002f)
                    {
                        Vector3 edge = centre + radial * (.33f + front * (.76f + .32f * phase));
                        Vector3 tangent = Vector3.Cross(radial, Up);
                        Haze(edge + Up * (.047f + .21f * front * phase), .263f, .54f,
                            Ink(new Color(.33f, .17f, .079f), wave * .41f), i + _time * 1.37f);
                        Stroke(edge - tangent * .126f, edge + tangent * .16f, .014f,
                            Ink(Gold, wave * (.16f + .26f * phase)), .09f);
                        Vector3 ash = edge + radial * .094f + Up * (.083f + .56f * phase * Sin(PI * front));
                        Stroke(ash, ash - radial * .072f, .006f, Ink(Ember, wave));
                    }
                }
            }

            private void Comets()
            {
                for (int i = 0; i < 9; i++)
                {
                    float t = _offset - (i == 0 ? 0 : Sample(i) * .36f);
                    if (t <= -.82f || t > 1 || _fade <= 0)
                        continue;
                    float opacity = Pulse(t, .82f, .1f) * _fade;
                    Vector3 velocity = (_canvas.Right * -.47f + Up) * 3.1f;
                    Vector3 p = Radial(i * GoldenAngle) * (.26f + .54f * Sample(i + 19)) - velocity * Min(0, t);
                    float tail = Ramp(t, .1f, 0);
                    Stroke(p, p + velocity * (.43f * tail), .094f, Ink(Ember, opacity), .02f);
                    Stroke(p, p + velocity * (.22f * tail), .041f, Ink(Gold, opacity), .02f);
                    Glow(p, .26f, Ink(Ember, opacity));
                    Glint(p, .18f, Ink(Pearl, opacity));
                    Spray(p, Gold, t, 1.5f, 6, _fade);
                }
            }
        }
    }
}
