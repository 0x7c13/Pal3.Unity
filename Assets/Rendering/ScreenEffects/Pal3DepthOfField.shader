// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

Shader "Hidden/Pal3/DepthOfField"
{
    HLSLINCLUDE
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
    #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

    TEXTURE2D_X(_PalLensBlur);
    TEXTURE2D_X(_PalLensFine);
    TEXTURE2D_X(_PalLensNear);
    float4 _PalLens;
    half4 _PalCurtain;

    // Filter scale at the reference resolution used by DepthOfFieldPass.
    static const float RadiusScale = .805;

    half4 ReadColor(float2 uv)
    {
        return SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv);
    }

    float DistanceFromFocus(float2 uv)
    {
        float z = LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams);
        return (z - _PalLens.x) * _PalLens.y;
    }

    half4 CrossFilter(float2 uv, float radius)
    {
        float2 d = _BlitTexture_TexelSize.xy * (radius * RadiusScale);
        return (ReadColor(uv + d) + ReadColor(uv - d) +
                ReadColor(uv + float2(d.x, -d.y)) + ReadColor(uv + float2(-d.x, d.y))) * .25h;
    }

    // Negative in front of the subject, positive behind it. Keep the middle
    // 30% sharp unless a close foreground object crosses it.
    float SignedRadius(float2 uv)
    {
        float delta = DistanceFromFocus(uv);
        bool nearSide = delta < 0.0;
        float start = nearSide ? 1.34 : 1.55;
        float end = nearSide ? 4.65 : 6.12;
        float edge = smoothstep(.15, .455, abs(uv.y - .5));
        float approach = -delta / max(_PalLens.x * _PalLens.y, .001);
        float coverage = lerp(edge, 1.0, smoothstep(.38, .64, approach));
        float radius = smoothstep(start, end, abs(delta)) * coverage;
        return nearSide ? -radius : radius;
    }

    half4 Low(Varyings i) : SV_Target
    {
        return CrossFilter(i.texcoord, 1.0);
    }

    half4 Hud(Varyings i) : SV_Target
    {
        // Match the curtain already drawn under the HUD. Ignore partial scene alpha from water and particles.
        return half4(lerp(Low(i).rgb, _PalCurtain.rgb, _PalCurtain.a), 1.0h);
    }

    half4 Reduce(Varyings i) : SV_Target
    {
        return (CrossFilter(i.texcoord, .89 * _PalLens.z) * .8h + ReadColor(i.texcoord) * .2h);
    }

    half4 Frost(Varyings i) : SV_Target
    {
        float2 uv = i.texcoord;
        float2 d = _BlitTexture_TexelSize.xy * (_PalLens.z * 2.4);
        half3 soft = (SAMPLE_TEXTURE2D_X(_PalLensBlur, sampler_LinearClamp, uv + float2(d.x, 0)).rgb +
                      SAMPLE_TEXTURE2D_X(_PalLensBlur, sampler_LinearClamp, uv - float2(d.x, 0)).rgb +
                      SAMPLE_TEXTURE2D_X(_PalLensBlur, sampler_LinearClamp, uv + float2(0, d.y)).rgb +
                      SAMPLE_TEXTURE2D_X(_PalLensBlur, sampler_LinearClamp, uv - float2(0, d.y)).rgb) * .25h;
        half4 scene = ReadColor(uv);
        scene.rgb = lerp(scene.rgb, soft * .8h + half3(.012h, .018h, .028h), _PalLens.w);
        return scene;
    }

    half4 Simple(Varyings i) : SV_Target
    {
        float2 uv = i.texcoord;
        half4 sharp = ReadColor(uv);
        half3 blur = SAMPLE_TEXTURE2D_X(_PalLensBlur, sampler_LinearClamp, uv).rgb;
        half radius = SignedRadius(uv);
        sharp.rgb = lerp(sharp.rgb, blur, abs(radius) * (radius < 0 ? .84h : .75h));
        return sharp;
    }

    half BrightWeight(half3 rgb)
    {
        half peak = max(rgb.r, max(rgb.g, rgb.b));
        half light = dot(rgb, half3(.25h, .625h, .125h));
        return smoothstep(.49h, .97h, lerp(light, peak, .30h));
    }

    // Store signed defocus in alpha for both quarter-resolution gathers.
    half4 Fine(Varyings i) : SV_Target
    {
        float2 uv = i.texcoord;
        float2 d = _BlitTexture_TexelSize.xy * .5;
        half3 a = ReadColor(uv + d).rgb;
        half3 b = ReadColor(uv - d).rgb;
        half3 c = ReadColor(uv + float2(d.x, -d.y)).rgb;
        half3 fourth = ReadColor(uv + float2(-d.x, d.y)).rgb;
        half4 w = 1.0h + 1.55h * half4(BrightWeight(a), BrightWeight(b), BrightWeight(c), BrightWeight(fourth));
        half3 rgb = (a * w.x + b * w.y + c * w.z + fourth * w.w) / (w.x + w.y + w.z + w.w);
        return half4(rgb, .5 + .5 * SignedRadius(uv));
    }

    half4 Downsample(Varyings i) : SV_Target
    {
        return CrossFilter(i.texcoord, .62);
    }

    // Opposite pairs keep both gathers centered and stationary across frames.
    static const float2 Disk[16] =
    {
        float2(0.38000, 0.00000),
        float2(-0.38000, 0.00000),
        float2(-0.29352, 0.75495),
        float2(0.29352, -0.75495),
        float2(-0.46454, -0.42556),
        float2(0.46454, 0.42556),
        float2(0.86540, -0.42698),
        float2(-0.86540, 0.42698),
        float2(0.01923, 0.21916),
        float2(-0.01923, -0.21916),
        float2(-0.70571, -0.20544),
        float2(0.70571, 0.20544),
        float2(0.31943, -0.41664),
        float2(-0.31943, 0.41664),
        float2(0.46726, 0.76920),
        float2(-0.46726, -0.76920)
    };

    half4 Aperture(Varyings i) : SV_Target
    {
        float2 uv = i.texcoord;
        half4 center = ReadColor(uv);
        half coc = 2.0h * center.a - 1.0h;
        float extent = coc < 0 ? 2.92 : 2.43;
        float2 stepUV = _BlitTexture_TexelSize.xy * (_PalLens.z * extent * sqrt(abs(coc)));
        half3 rgb = center.rgb;
        half total = 1.0h;
        [unroll]
        for (int j = 0; j < 16; ++j)
        {
            half4 tap = ReadColor(uv + Disk[j] * stepUV);
            half other = tap.a * 2.0h - 1.0h;
            half sameLayer = saturate(1.27h - 1.65h * abs(coc - other));
            half weight = sameLayer * (1.0h + 3.3h * BrightWeight(tap.rgb));
            total += weight;
            rgb += tap.rgb * weight;
        }
        return half4(rgb / total, center.a);
    }

    // Extend only foreground samples whose own disk reaches this pixel.
    // Premultiplication keeps bilinear upsampling from darkening the fringe.
    half4 Foreground(Varyings i) : SV_Target
    {
        float2 stepUV = _BlitTexture_TexelSize.xy * _PalLens.z * 2.75;
        half4 accum = 0;
        [unroll]
        for (int j = 0; j < 16; ++j)
        {
            half4 tap = ReadColor(i.texcoord + Disk[j] * stepUV);
            half reach = saturate(1.0h - 2.0h * tap.a);
            half weight = reach * smoothstep(-.26h, .16h, reach - length(Disk[j]));
            accum += half4(tap.rgb, 1.0h) * weight;
        }
        return accum * .0625h;
    }

    half4 Enhanced(Varyings i) : SV_Target
    {
        float2 uv = i.texcoord;
        half4 result = ReadColor(uv);
        half4 disk = SAMPLE_TEXTURE2D_X(_PalLensBlur, sampler_LinearClamp, uv);
        half3 fine = SAMPLE_TEXTURE2D_X(_PalLensFine, sampler_LinearClamp, uv).rgb;
        half coc = SignedRadius(uv);
        half radius = abs(coc);
        half match = saturate(1.32h - abs(disk.a * 2.0h - 1.0h - coc) * 1.58h);
        half3 soft = lerp(fine, disk.rgb, match * (.37h + .63h * sqrt(radius)));
        half blend = radius * (1.55h - .55h * radius);
        result.rgb = lerp(result.rgb, soft, blend * (coc < 0 ? .995h : .955h));

        half4 layer = SAMPLE_TEXTURE2D_X(_PalLensNear, sampler_LinearClamp, uv);
        half gain = (1.0h - saturate(-coc * 1.35h)) * 1.12h;
        // A narrow gap can be surrounded by near taps. Bound the combined
        // opacity to one while scaling premultiplied color by the same gain.
        gain = min(gain, rcp(max(layer.a, .5h)));
        result.rgb += (layer.rgb - result.rgb * layer.a) * gain;
        return result;
    }
    ENDHLSL

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always

        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Low
            ENDHLSL
        }

        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Reduce
            ENDHLSL
        }

        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Simple
            ENDHLSL
        }

        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Fine
            ENDHLSL
        }

        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Downsample
            ENDHLSL
        }

        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Aperture
            ENDHLSL
        }

        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Foreground
            ENDHLSL
        }

        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Enhanced
            ENDHLSL
        }

        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frost
            ENDHLSL
        }

        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Hud
            ENDHLSL
        }
    }
}
