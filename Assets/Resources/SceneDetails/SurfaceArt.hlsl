// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#ifndef PAL3_SURFACE_ART_INCLUDED
#define PAL3_SURFACE_ART_INCLUDED

TEXTURE2D_ARRAY(_ArtAtlas);
SAMPLER(sampler_ArtAtlas);
#ifndef PAL3_ART_KIND_IN_CBUFFER
    float _ArtKind;
#endif

// Inverse tile widths in metres, in atlas.py order. Keep projections in float
// until sampling so distant world coordinates still resolve individual texels.
static const float ArtRepeats[12] =
{
    1.0 / 1.6, 1.0 / 1.6, 1.0 / 1.4, 1.0 / 2.4,
    1.0 / 4.0, 1.0 / 2.0, 1.0 / 1.6, 1.0 / 1.2,
    1.0 / 1.8, 1.0 / 0.8, 1.0 / 1.2, 1.0 / 1.2
};

half4 ArtSample(float2 uv, int kind)
{
    half4 data = SAMPLE_TEXTURE2D_ARRAY(_ArtAtlas, sampler_ArtAtlas, uv, kind);
    data.rg = data.rg * 2 - 1;
    return data;
}

// Build a world-space offset. Both side projections run along Y so bedding
// lines up across the corners of cliffs. Only stone needs three samples.
void ArtRelief(int kind, float3 world, half3 n, float2 uv, half3 color, inout half3 offset, inout half2 finish)
{
    float3 p = world * ArtRepeats[kind];
    UNITY_BRANCH
    if (kind == 4 || kind == 5)
    {
        half3 weight = n * n;
        weight *= weight;
        weight /= max(dot(weight, half3(1, 1, 1)), .001);
        half4 x = ArtSample(p.zy, kind) * weight.x;
        half4 y = ArtSample(p.xz, kind) * weight.y;
        half4 z = ArtSample(p.xy, kind) * weight.z;
        offset = half3(y.r + z.r, x.g + z.g, x.r + y.g);
        finish = x.ba + y.ba + z.ba;
        return;
    }

    float3 u = float3(1, 0, 0);
    float3 v = float3(0, 0, 1);
    if (kind == 6)
    {
        // Eaves follow the horizontal contour of each planar roof facet.
        float3 face = SafeNormalize(cross(ddx(world), ddy(world)));
        face *= face.y < 0 ? -1 : 1;
        if (abs(face.y) < .999 && dot(face, face) > .5)
        {
            u = SafeNormalize(float3(face.z, 0, -face.x));
            v = cross(u, face);
        }
    }
    else if (kind >= 7 && abs(n.y) < .72)
    {
        // Vertical planks and culms, horizontal brick courses.
        u = abs(n.x) > abs(n.z) ? float3(0, 0, 1) : float3(1, 0, 0);
        v = float3(0, 1, 0);
    }

    float2 coords = float2(dot(p, u), dot(p, v));
    UNITY_BRANCH
    if (kind == 10)
    {
        // Anchor foliage to its moving and sometimes mirrored cards.
        coords = uv;
        float3 dx = ddx(world);
        float3 dy = ddy(world);
        float2 du = ddx(uv);
        float2 dv = ddy(uv);
        float orientation = du.x * dv.y < du.y * dv.x ? -1 : 1;
        u = SafeNormalize(dx * dv.y - dy * du.y) * orientation;
        v = SafeNormalize(dy * du.x - dx * dv.x) * orientation;
    }

    half4 data = ArtSample(coords, kind);
    UNITY_BRANCH
    if (kind == 0 || kind == 3)
    {
        // Let exposed earth show through worn grass and recessed paving.
        // Shared soil coordinates keep the transition continuous across tiles.
        half green = (color.g - color.r) / max(.035, color.g);
        half earth = kind == 0 ? .75 * (1 - smoothstep(-.24, .08, green))
                               : .64 * smoothstep(.055, .20, 1 - data.a);
        data = lerp(data, ArtSample(world.xz * ArtRepeats[1], 1), earth);
    }
    offset = u * data.r + v * data.g;
    finish = data.ba;
}

half3 ApplySurfaceArt(half3 color, float3 world, float3 normal, float2 uv, half shadowVisibility, float artKind)
{
    if (artKind < 0 || artKind > 11)
        return color;

    int kind = (int)artKind;
    float3 toEye = world - _WorldSpaceCameraPos;
    UNITY_BRANCH
    if (dot(toEye, toEye) > 46 * 46)
        return color;
    half3 n = SafeNormalize(normal);
    half3 offset = 0;
    half2 finish = 0;
    ArtRelief(kind, world, n, uv, color, offset, finish);
    half fade = 1 - smoothstep(13, 46, distance(world, _WorldSpaceCameraPos));
    half roughness = finish.x;
    half cavity = saturate(1 - finish.y);
    offset -= n * dot(n, offset);
    half3 micro = SafeNormalize(n + offset * (.95 * fade));

    Light key = GetMainLight();
    half3 light = saturate(key.color * key.distanceAttenuation) * shadowVisibility;
    half3 view = GetWorldSpaceNormalizeViewDir(world);
    half nl = dot(n, key.direction);
    half ml = dot(micro, key.direction);
    if (kind == 10)
    {
        nl = abs(nl);
        ml = abs(ml);
    }

    // Apply just the change in diffuse light. Preserve the original toon
    // bands, local light colours and baked shadows, including black ink.
    half relief = clamp(ml - nl, -.38, .38) * smoothstep(-.35, .32, nl);
    half wet = kind == 1 ? 1 - smoothstep(.47, .68, roughness) : 0;
    half3 paint = color * (1 - fade * (.76 * cavity + .09 * wet));
    paint *= 1 + light * (.83 * relief);
    if (kind == 10)
    {
        half back = saturate(-dot(view, key.direction));
        return paint * (1 + light * half3(.44, .36, .14) * (back * back * back * finish.y * fade));
    }

    if (kind == 9)
    {
        half patina = fade * smoothstep(.14, .36, cavity) * smoothstep(.4, .8, roughness);
        paint *= lerp(half3(1, 1, 1), half3(.69, 1.03, .94), patina);
    }
    if (kind == 11)
    {
        half back = saturate(-dot(view, key.direction));
        paint *= 1 + light * half3(.21, .28, .08) * (back * back * fade * finish.y);
    }

    // A soft-edged highlight, with tighter lobes on polished or damp spots.
    half gloss = saturate(1 - roughness + .23 * wet);
    half nh = saturate(dot(micro, SafeNormalize(view + key.direction)));
    half lobe = smoothstep(.875 + .089 * gloss, .97 + .029 * gloss, nh);
    half spec = lobe * gloss * gloss * smoothstep(.02, .38, ml) * finish.y;
    half value = dot(color, half3(.23, .66, .11));
    half3 reflectance = kind == 9 ? color * .72 : half3(.14, .15, .16) * saturate(value * 5);
    return paint + light * reflectance * (spec * fade);
}

half3 ApplySurfaceArt(half3 color, float3 world, float3 normal, float2 uv, half shadowVisibility)
{
    return ApplySurfaceArt(color, world, normal, uv, shadowVisibility, _ArtKind);
}

// Both sides of a terrain seam approach the same local earth colour. Painted
// shadows survive through luminance. The mask never crosses floors or UV seams.
half3 ArtGround(half3 color, float3 world, half3 n, half2 mask)
{
    float2 uv = world.xz * .36;
    float2 dx = ddx(uv), dy = ddy(uv);
    if (max(mask.x, mask.y) < .025 || _ArtKind > 5)
        return color;
    half4 grain = SAMPLE_TEXTURE2D_ARRAY_GRAD(_ArtAtlas, sampler_ArtAtlas, uv, 1, dx, dy);
    grain.rg = grain.rg * 2 - 1;
    half weight = smoothstep(.26, .94, mask.x + .3 * grain.x + .12 * grain.y);
    half moisture = smoothstep(.08, .85, mask.y + .18 * grain.y);
    half luma = dot(color, half3(.25, .65, .1));
    half3 soil = lerp(half3(.99, 1.06, .73), half3(1.16, .99, .76), saturate(.52 + grain.y));
    // Snow and pale stone retain their cold hue.
    half neutral = saturate((color.b - .76 * color.g) * 8);
    soil = lerp(soil, half3(.96, 1, 1.03), neutral);
    // A curved bank catches a narrow strip of skylight near the grass line.
    // Fade into the wall at different heights rather than painting a stripe.
    half wall = (_ArtKind == 4 || _ArtKind == 5) ? saturate(1 - abs(n.y)) : 0;
    half shoulder = wall * smoothstep(.32, .94, mask.x + .24 * grain.y);
    soil = lerp(soil, half3(.81, 1.09, .55), shoulder * (1 - neutral) * .8);
    half3 worn = luma * soil * (.92 + .21 * grain.x + .24 * shoulder);
    return lerp(color, worn, .71 * weight) * lerp(half3(1,1,1), half3(.64,.73,.74), moisture);
}

#endif
