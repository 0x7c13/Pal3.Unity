// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

Shader "Hidden/Pal3/SwordInscriptions"
{
    Properties
    {
        _MainTex ("Blade", 2D) = "black" {}
        _Flow ("Wave, synchrony, strike", Vector) = (0, 0, -1, 0)
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _Flow;
            CBUFFER_END

            struct Varyings
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings vert(float4 vertex : POSITION, float2 uv : TEXCOORD0)
            {
                Varyings output;
                output.position = TransformObjectToHClip(vertex.xyz);
                output.uv = uv;
                return output;
            }

            // Only the white strokes in J131 carry light. Purple steel has little green.
            half stroke(float2 uv)
            {
                return SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv).g;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float2 uv = input.uv;
                half3 blade = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv).rgb;
                float x = frac(uv.x * 2) * 256 - 124;
                float along = (uv.y * 256 - 102) / 135;
                if (abs(x) > 22 || along < 0 || along > 1)
                    return half4(blade, 1);

                float2 d = float2(2.5 / 512, 1.5 / 256);
                half aura = (stroke(uv + d) + stroke(uv - d) +
                    stroke(uv + float2(d.x, -d.y)) + stroke(uv - float2(d.x, -d.y))) * .25h;
                half sync = _Flow.y;
                float behind = _Flow.x - along - x * .002;
                half wave = exp2(-abs(behind) * (behind > 0 ? 8 : 27));
                half crest = exp2(-abs(behind) * 49);
                float burst = _Flow.z - along;
                half strike = exp2(-abs(burst) * (burst > 0 ? 5 : 17));
                half gold = smoothstep(.64h, 1.h, sync);
                half3 ink = lerp(half3(.53, .66, .83), half3(.81, .63, 1), sync);
                half3 flame = lerp(half3(.29, .82, 1), half3(1, .69, .23), gold);
                half3 haze = lerp(half3(.12, .45, 1), half3(.61, .24, 1), gold);
                half energy = saturate(wave * (.58h + sync) + strike * 2);
                half3 glyph = lerp(ink, flame, energy) + (crest + strike) * half3(.48, .48, .62);
                half3 light = haze * (aura * (.1h + sync * .32h + energy * (.62h + sync)));
                light += flame * (aura * (crest + strike) * (.4h + sync));
                half mask = 1 - smoothstep(13, 22, abs(x));
                blade += mask * (blade.g * (glyph - 1) + light * (1 - blade.g));
                return half4(saturate(blade), 1);
            }
            ENDHLSL
        }
    }
}
