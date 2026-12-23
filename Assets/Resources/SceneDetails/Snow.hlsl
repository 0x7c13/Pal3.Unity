// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

TEXTURE2D(_SnowField);
TEXTURE2D(_Powder);
TEXTURE2D(_SnowTracks);
SAMPLER(sampler_Powder);
SAMPLER(sampler_SnowField);
float _Pal3TrackAge;

void ApplySnow(inout half3 ground, float3 p, half3 n, half shadow)
{
    float2 origin = p.y > 26 ? _SnowOrigin.zw : _SnowOrigin.xy;
    float2 uv = (p.xz - origin) * float2(-1, 1) * (_SnowField_TexelSize.xy / .6);
    half2 field = SAMPLE_TEXTURE2D_LOD(_SnowField, sampler_SnowField, uv, 0).rg;
    half coverage = field.x * saturate(2 - abs(p.y - (field.y * 51 - 8)) * 4);
    coverage *= smoothstep(.63, .88, abs(n.y));
    float2 pattern = p.xz * .15;
    float2 dx = ddx(pattern);
    float2 dy = ddy(pattern);
    UNITY_BRANCH
    if (coverage <= 0)
    {
        return;
    }
    half2 grain = SAMPLE_TEXTURE2D_GRAD(_Powder, sampler_Powder, pattern, dx, dy).rg - .5;
    half drift = smoothstep(.14, .79, coverage + grain.x * .77 + grain.y * .23);
    half amount = saturate(coverage * 4) * (.23 * coverage + .68 * drift);
    half light = dot(ground, half3(.24, .66, .10));
    half3 tint = lerp(half3(.61, .74, .95), half3(.91, .96, 1), shadow);
    half3 snow = tint * min(1.06, (.26 + .83 * sqrt(saturate(light))) * (.68 + .32 * shadow));
    snow *= 1 + grain.y * .25 + grain.x * .105;
    ground = lerp(ground, snow, amount);
    float2 local = (p.xz - _TrackWindow.xy) * _TrackWindow.z;
    UNITY_BRANCH
    if (_TrackWindow.w > 0 && all(local >= _TrackRegion.xy) && all(local <= _TrackRegion.zw))
    {
        // Height and remaining lifetime are premultiplied by the sole mask.
        float3 mark = SAMPLE_TEXTURE2D_LOD(_SnowTracks, sampler_SnowField, local + .5, 0).rgb;
        half strength = min(mark.x, max(0, (mark.z - mark.x * _Pal3TrackAge) * 1.5));
        // Match the premultiplied height tolerance to the mask. Allow 0.1
        // units for rounding the height channel to eight bits.
        float error = abs(mark.y * 51 - (p.y + 8) * mark.x);
        half height = saturate(1 + (.1 + mark.x * .4 - error) * 8);
        half alpha = strength * height * saturate(coverage * 2.8);
        half rim = saturate(1 - abs(mark.x - .29) * 4);
        ground *= 1 - alpha * half3(.51, .43, .34) + rim * alpha * .74;
    }
}
