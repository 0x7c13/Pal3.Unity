// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

// Each library surface occupies an explicit atlas rectangle. Coordinates
// stay in normalized DDS pixels even on rectangular and mirrored meshes.
float _Paint;
float4 _Patterns[16];

float CellTint(float2 cell)
{
    float3 a = frac(float3(cell.xyx) * float3(.1031, .1030, .0973));
    a += dot(a, a.yzx + 33.33);
    return frac((a.x + a.y) * a.z) - .5;
}

float Bell(float x, float width)
{
    float u = x / width;
    return exp2(-u * u);
}

float4 Brush(float2 p)
{
    return tex2Dlod(_Brush, float4(p, 0, 0)) - .5;
}

// Cylindrical caps above concave pans. The overlapping ends follow the
// curvature of the pan; a darker underside separates successive courses.
float Ceramic(float2 q, float2 pitch, float2 p, float4 grain)
{
    float x = frac(q.x + .5) - .5;
    float rim = abs(x);
    float cap = 1 - smoothstep(.138, .183, rim);
    float shape = sqrt(saturate(1 - x * x * 34));
    float pan = saturate((rim - .158) * 2.92);
    float arc = .30 * pan * (2 - pan);
    float row = q.y - arc - .31 * cap + .044 * grain.g;
    float y = frac(row);
    float tile = CellTint(float2(floor(q.x + .5), floor(row)));
    float channel = 1.01 + .34 * pan + .18 * sin(6.283185 * x);
    float ridge = .52 + .57 * shape + .29 * Bell(x + .068, .046);
    float value = lerp(channel, ridge, cap);
    value -= .32 * Bell(rim - .167, .036);
    float edge = (frac(row + .5) - .5) * pitch.y;
    float lip = .36 * Bell(edge + .83, .48) - .56 * Bell(edge - .22, .71);
    value *= 1 + lip - .19 * Bell(y - .102, .13) + tile * .18;
    float streak = Brush(p.yx * float2(.0027, .012)).r;
    float fired = Brush(p * .0024).g;
    return value + .26 * streak + .44 * grain.b + .21 * grain.g + .52 * fired;
}

// Alternating stretchers, a sandy joint, and two differently lit bevels.
float Masonry(float2 q, float2 pitch, float2 p, float4 grain, float aspect)
{
    q.x += .5 * fmod(abs(floor(q.y)), 2);
    float tone = CellTint(floor(q));
    float2 f = frac(q);
    float2 delta = min(f, 1 - f) * pitch * float2(aspect, 1);
    float4 grit = Brush((p + 46 * tone) * .011);
    float chip = .46 * grain.g + .38 * grit.b;
    float d = min(delta.x, delta.y) + chip - .54 * Bell(delta.x - delta.y, 1.55);
    float shade = delta.x < delta.y ? sign(.5 - f.x) : sign(.5 - f.y);
    float bevel = .225 * shade * Bell(d - 1.42, .60);
    float face = 1.12 + tone * .223 + 1.45 * bevel + grit.g * .64 + grain.g * .69;
    face += .14 * grit.a - .14 * smoothstep(.14, .28, abs(grit.b));
    return lerp(.52 + grain.b * .42, face, smoothstep(.32, 1.36, d));
}

// Bend the grain as it approaches the knot rather than stamping knots over it.
// p.x is across the boards. Use the atlas scale so wear stays sub-board sized.
float Timber(float2 p, float width, float offset, float seed)
{
    float plank = p.x / width - offset;
    float index = floor(plank);
    float f = frac(plank);
    float variation = CellTint(float2(index, seed));
    float station = p.y / 143 + variation;
    float chance = CellTint(float2(index + seed, floor(station) + 23));
    float knotMask = smoothstep(-.22, .23, chance);
    float2 local = float2((frac(station) - .5) * 143, (f - .5 - .47 * variation) * width);
    float size = clamp(width * .103, 1.12, 3.18);
    float2 eye = float2(local.x * .39, local.y + .07 * local.x) / size;
    float r = length(eye);
    float bend = eye.y * rsqrt(.12 + eye.y * eye.y) * Bell(r, 2.36) * knotMask;
    float along = p.y + 152 * variation;
    float wave = sin(.046 * along + 20 * variation);
    float across = (f - .5) * width + wave * .81 + .43 * sin(.11 * along + 6 * f);
    across -= 2.29 * bend;
    float2 uv = float2(along, across + index * 19 + seed);
    float grain = Brush(uv * float2(.0019, .0092)).r;
    float scratch = Brush(uv * float2(.0051, .018)).r;
    float cathedral = length(float2(across + width * variation, 6 + 5.2 * sin(.025 * along + variation * 26)));
    float phase = 1.84 * cathedral + 2.55 * grain + .48 * wave;
    float rings = cos(phase);
    float value = 1.064 + .19 * variation + .87 * grain + .79 * scratch;
    value += .106 * rings - .243 * pow(saturate(rings), 6);
    float heart = .67 + .083 * sin(r * 9) + .23 * smoothstep(.36, 1.53, r);
    value = lerp(value, heart, knotMask * (1 - smoothstep(.52, 1.86, r)));

    float4 wear = Brush(float2(p.y * .0031, p.x * .018));
    float seam = (frac(plank + .5) - .5) * width + .31 * wear.r;
    float lip = min(1, width * .072);
    float w = seam / lip;
    float bevel = .49 * Bell(w - 1.29, .56) - .15 * Bell(w + 1.54, .77);
    float edge = .78 * Bell(w, .64) + .14 * Bell(w, 1.72);
    return max(.24, value * (1 - edge) + bevel * (.93 + wear.g * 1.28));
}

float3 UnpackPigment(float lo, float hi)
{
    return float3(floor(hi / 8), fmod(hi, 8) * 8 + floor(lo / 32), fmod(lo, 32))
        / float3(31, 63, 31);
}

float BarDistance(float2 q, float2 pitch, float kind)
{
    if (kind == 5)
    {
        float2 scale = float2(1.73205, 1);
        float2 a = (frac(q + .5) - .5) * scale;
        float2 b = (frac(q) - .5) * scale;
        float2 v = abs(dot(a, a) < dot(b, b) ? a : b);
        return (.5 - max(v.y, dot(v, float2(.8660254, .5)))) * pitch.y;
    }
    if (kind == 7)
    {
        q = float2(q.x + q.y, q.x - q.y) * .5;
        pitch *= 1.414214;
    }
    float2 d = abs(frac(q + .5) - .5) * pitch;
    return min(d.x, d.y);
}

float3 Lattice(float2 q, float2 pitch, float2 panel, float kind, float mask, float3 dark,
    float3 light, float4 grain, inout float coverage)
{
    if (kind == 5 && mask > 0)
    {
        // Leave the gilded centre strips, pendants and bosses in the original paint.
        float x = abs(frac((panel.x - .5) / .54) - .5);
        float aperture = smoothstep(.015, .031, abs(panel.x - .5)) * smoothstep(.025, .051, x);
        if (mask == 2)
        {
            float boss = length(float2(x, (panel.y - .38) * .53));
            aperture *= smoothstep(.134, .161, boss) * smoothstep(.122, .147, x + max(.54 - panel.y, 0));
        }
        coverage *= aperture;
    }
    if (mask == 8)
    {
        // Openwork has a bright wooden rail in front of a dark void.
        float3 hole = dark;
        dark = light;
        light = hole;
    }
    float size = min(pitch.x, pitch.y);
    float width = clamp(size * (kind == 6 ? .10 : .084), .68, 2.15);
    float bar = BarDistance(q, pitch, kind);
    float back = BarDistance(q - float2(.66, .86) * width / pitch, pitch, kind);
    float normal = clamp((back - bar) / width, -1, 1);
    float relief = Bell(bar - width * .69, width * .32);
    float3 timber = dark * (.80 + .29 * grain.r + .48 * relief * normal);
    timber += dark * .30 * Bell(bar, width * .41);
    timber += light * (.46 * relief * saturate(normal) + .026 * Bell(bar, width * .64));
    float shade = 1 - .34 * Bell(back, width * 1.32) - .15 * Bell(bar, width * 1.64);
    float3 paper = light * (1.09 + .17 * grain.a + .056 * grain.g) * shade;
    return lerp(timber, paper, smoothstep(width - .29, width + .29, bar));
}

float3 Redraw(float2 uv, float3 original)
{
    float2 p = uv * 256;
    float3 output = original;
    [loop]
    for (int i = 0; i < 4; i++)
    {
        float4 a = _Patterns[i * 4];
        float4 b = _Patterns[i * 4 + 1];
        float4 c = _Patterns[i * 4 + 2];
        float4 d = _Patterns[i * 4 + 3];
        float2 hi = float2(a.w, b.x) + 1;
        float2 lo = a.yz;
        float2 border = min(p - lo, hi - p);
        if (a.x > 0 && min(border.x, border.y) > 0)
        {
            float2 pitch = b.yz * .5;
            float2 origin = float2(b.w, c.x) / 255;
            float2 q = p / pitch - origin;
            float3 tint = c.yzw / 255;
            float coverage = smoothstep(0, 2.2, min(border.x, border.y)) * d.x / 255;
            float4 grain = Brush(p * .013 + d.w * .031);
            float3 source = tex2Dlod(_MainTex, float4(uv, 0, 0)).rgb;
            float2 reach = min(float2(4, 4), border * .85) / 256;
            float3 wash = .25 * (tex2Dlod(_MainTex, float4(uv + reach, 0, 0)).rgb +
                tex2Dlod(_MainTex, float4(uv - reach, 0, 0)).rgb +
                tex2Dlod(_MainTex, float4(uv + reach * float2(-1, 1), 0, 0)).rgb +
                tex2Dlod(_MainTex, float4(uv + reach * float2(1, -1), 0, 0)).rgb);
            float3 color;
            if (a.x == 1)
            {
                float3 pigment = lerp(tint, wash, .35);
                float3 weights = float3(.24, .65, .11);
                float3 painted = source * (dot(pigment, weights) / max(.06, dot(source, weights)));
                color = lerp(pigment, painted, .38) * Ceramic(q, pitch, p, grain);
            }
            else if (a.x == 2)
            {
                // Snap full-width bonds to a whole repeat to avoid a drifting seam.
                if (d.z == 4)
                {
                    // The source omits a quarter turn on upright paving.
                    // Its descriptor already stores the local bond pitch.
                    q = p.yx / pitch - origin;
                }
                float repeats = round(256 / pitch.x);
                if (d.z != 4 && lo.x == 0 && hi.x == 256 && abs(repeats * pitch.x - 256) < 2.5)
                {
                    q.x = uv.x * repeats - origin.x;
                    q.y = abs(pitch.y - pitch.x) < .5 ? uv.y * repeats - origin.y : q.y;
                }
                color = lerp(tint, wash, .34) * Masonry(q, pitch, p, grain, d.z == 2 ? 2 : 1);
            }
            else if (a.x <= 4)
            {
                float wood = a.x == 3 ? Timber(p, pitch.x, origin.x, d.w)
                    : Timber(p.yx, pitch.y, origin.y, d.w);
                color = lerp(lerp(wash, source, .69), tint, .084) * wood;
            }
            else
            {
                float3 dark = UnpackPigment(c.y, c.z);
                float3 light = UnpackPigment(c.w, d.w);
                color = Lattice(q, pitch, (p - lo) / (hi - lo), a.x, d.z - 128, dark, light, grain, coverage);
                coverage *= step(128, d.z);
                // Keep the painted mullion and gold bosses visible in the aperture.
                // Restore only the existing brush edges, including on unlit panels.
                float frame = saturate((d.x / 255 - coverage) * 1.25) * step(128, d.z);
                output += clamp(source - wash, -.19, .19) * (.37 * frame);
            }
            output = lerp(output, color, coverage);
        }
    }
    return output;
}
