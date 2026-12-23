// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

Shader "Pal3/ToonWaterReflection"
{
    Properties
    {
        [HideInInspector] _Threshold ("Alpha Cutoff", Float) = 1
        [HideInInspector] _ReceiveLighting ("Receive Lighting", Float) = 1
        [HideInInspector] _IsCharacter ("Character", Float) = 0
        [HideInInspector] _BattleSelection ("Battle selection luminance", Float) = -1
        [HideInInspector] _WaterZWrite ("Solid surface", Float) = 0
        [HideInInspector] _WaterBow ("Bow XZ and heading XZ", Vector) = (0, 0, 0, 0)
        [HideInInspector] _WakeFrame ("Boat center and heading XZ", Vector) = (0, 0, 0, 0)
        [HideInInspector] _WakeMotion ("Wake strength, travel and turn", Vector) = (0, 0, 0, 0)
        [HideInInspector] _ImpactMap ("Waterfall contact", 2D) = "black" {}
        [HideInInspector] _ImpactRect ("Contact bounds", Vector) = (0, 0, 0, 0)
        [HideInInspector] _ImpactHeight ("Receiving levels", Vector) = (0, 0, 0, 0)
        [HideInInspector] _ImpactScale ("Foam scale per level", Vector) = (0, 0, 0, 0)
        [HideInInspector] _ImpactRadius ("Contact radius", Float) = 0
        _WaterSky ("Sky tint", Color) = (0.48, 0.76, 0.82, 1)
        _WaterWaves ("Frequency, speed, slope, swell", Vector) = (1, 1, 1, 1)
        _WaterEffects ("Foam, gleam, absorption, caustics", Vector) = (1, 1, 1, 1)
        _WavePalette ("Water pigment", Color) = (0, 0.45, 0.4, 1)
        _ReflectionWeight ("Reflection Weight", Range(0, 1)) = 0
        _MainTex ("Texture", 2D) = "white" {}
        _ShadowTex ("Baked Shadow", 2D) = "white" {}
        _HasShadowTex ("Has Baked Shadow", Float) = 0
        _LightmapScale ("Baked Light Scale", Float) = 1.428571
        _Alpha ("Opacity", Range(0, 1)) = 0.5
        _ReceiveShadows ("Receive Shadows", Float) = 1
        [HideInInspector] _UnlitBackground ("Painted background", Float) = 0
        [HideInInspector] _BackgroundBrightness ("Background brightness", Float) = 1
        [HideInInspector] _SourceDiffuseAlpha ("Original POL diffuse alpha", Float) = 1
        [HideInInspector] _TintColor ("Tint Color", Color) = (1, 1, 1, 1)
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-1" }

        Pass
        {
            Name "ToonForward"
            Tags { "LightMode" = "UniversalForward" }
            // Refraction is composited in the fragment shader. All variants return alpha one.
            Blend Off
            ZWrite [_WaterZWrite]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex WaterVertex
            #pragma fragment RippleSurface
            #pragma multi_compile_local_fragment _ PAL3_SOLID_WATER PAL3_SHIP_WATER PAL3_SAILING_WATER
            #if defined(PAL3_SAILING_WATER)
                #define PAL3_SOLID_WATER 1
            #endif
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #define PAL3_TOON_WATER
            #define PAL3_TOON_MATERIAL_FIELDS \
                half4 _WaterSky; \
                half4 _WaterWaves; \
                half4 _WaterEffects; \
                half4 _WavePalette; \
                float4 _WaterBow; \
                float4 _WakeFrame; \
                float4 _WakeMotion; \
                float4 _ImpactRect; \
                float4 _ImpactHeight; \
                float4 _ImpactScale; \
                float _ImpactRadius; \
                float _ReflectionWeight;
            #include "Assets/Rendering/Toon/Pal3ToonForward.hlsl"
            #include "Assets/Rendering/Toon/Pal3WaterCommon.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            TEXTURE2D(_ImpactMap);
            SAMPLER(sampler_ImpactMap);
            TEXTURE2D(_Pal3WaterReflectionTex);
            SAMPLER(sampler_Pal3WaterReflectionTex);

            float4x4 _Pal3WaterReflectionVP;
            float _Pal3WaterTime;

            // Use the existing UV interpolator for the wave frame. The same vertex
            // program binds the frame on the first draw of every material variant.
            ToonVaryings WaterVertex(ToonAttributes input)
            {
                ToonVaryings output = ToonVertex(input);
                float2 offset = output.positionWS.xz - _WaterBow.xy;
                float2 aft = -_WaterBow.zw;
                float2 across = float2(-aft.y, aft.x);
                output.uv = any(aft != 0.0) ? float2(dot(offset, across), dot(offset, aft)) : offset;
                return output;
            }

            #if defined(PAL3_SHIP_WATER)
            // Ship coordinates are in world units. Positive y runs from the bow to the stern.
            half HullFoam(float2 hull, float t, float chop, float noise)
            {
                float aft = hull.y;
                float side = abs(hull.x);
                float hullWidth = lerp(3.35, 5.45, smoothstep(-0.8, 9.5, aft));
                float entry = smoothstep(-1.25, 0.35, aft + 0.55 * chop);
                float edge = side - hullWidth;
                float churn = 0.5 * sin(aft * 1.82 - 4.6 * t + 3.2 * noise) + noise;
                float bow = 1.0 - smoothstep(0.15, 1.42, abs(aft + 0.35 - 0.4 * chop));
                bow *= 1.0 - smoothstep(2.8, 4.15, side);
                float wash = (1.0 - smoothstep(0.1, 1.65, abs(edge - 0.25 + 0.52 * churn)))
                    * entry * (1.0 - smoothstep(36.0, 48.0, aft));
                float wakeDist = side - (3.1 + 0.33 * aft) + 0.9 * chop + 0.52 * churn;
                float wake = (1.0 - smoothstep(0.12, 0.96 + 0.022 * max(aft, 0.0), abs(wakeDist)))
                    * entry * (1.0 - smoothstep(7.0, 51.0, aft));
                float trail = smoothstep(38.0, 44.0, aft) * (1.0 - smoothstep(44.0, 68.0, aft))
                    * (1.0 - smoothstep(1.8, 6.8, side));
                return saturate((bow + wash * 0.82 + wake * 0.92 + trail * 0.62)
                    * smoothstep(0.12, 0.85, noise + 0.16 * churn));
            }
            #endif

            // Mini-game boat (3.68 x 1.62 m). Shade the existing surface so the
            // wake follows sloping channels without a second mesh or depth pass.
            half SailingFoam(float2 position, float chop, float noise)
            {
                float2 delta = position - _WakeFrame.xy;
                float2 heading = _WakeFrame.zw;
                float aft = -dot(delta, heading);
                float side = dot(delta, float2(heading.y, -heading.x));
                float strength = _WakeMotion.x;
                float reach = lerp(2.25, 5.55, strength);
                UNITY_BRANCH
                if (aft < -2.1 || aft >= reach || abs(side) > 1.6 + max(aft, 0.0) * 1.35)
                {
                    return 0.0;
                }

                float behind = max(0.0, aft - 1.15);
                side -= _WakeMotion.z * behind * smoothstep(0.0, 3.6, behind);
                float width = abs(side);
                float travel = _WakeMotion.y;
                float2 flow = float2(side * 10.2, (aft - travel * 0.78) * 6.9);
                float scatter = NoiseWater(flow + float2(flow.y, -flow.x) * 0.5 + 1.4 * noise);
                float breakup = scatter * 0.7 + noise * 0.3;
                float entry = smoothstep(-1.98, -1.38, aft + 0.12 * chop);
                float hull = 0.38 + 0.44 * smoothstep(-1.87, -0.82, aft);
                float rim = width - hull + 0.11 * (breakup - 0.5) + 0.04 * chop;
                float spray = (1.0 - smoothstep(0.015, 0.23, abs(rim))) * (1.0 - smoothstep(0.25, 1.95, aft));
                float fade = 1.0 - smoothstep(0.26 * reach, reach, aft);
                float wing = width - (0.53 + (aft + 1.38) * 0.245) + 0.08 * chop + 0.18 * (breakup - 0.5);
                float crest = 1.0 - smoothstep(0.016, 0.14 + 0.021 * max(aft, 0.0), abs(wing));
                float churn = smoothstep(1.13, 1.97, aft) * (1.0 - smoothstep(0.18, 0.58 + 0.065 * behind, width));
                float mist = (1.0 - smoothstep(0.03, 0.31, abs(wing + 0.14))) * smoothstep(0.56, 0.77, breakup);
                float froth = (spray + crest * 0.87 + churn * 0.46) * smoothstep(0.17, 0.82, breakup);
                return saturate((froth + 0.48 * mist) * entry * fade * (1.33 * strength));
            }

            half WaterfallFoam(float3 pos, float time, float chop, float noise)
            {
                float2 uv = (pos.xz - _ImpactRect.xy) * _ImpactRect.zw;
                UNITY_BRANCH
                if (any(uv < 0.0) || any(uv > 1.0))
                    return 0.0;

                // Q02 has a small basin only 0.4 m above the lower pool.
                float4 tier = step(abs(_ImpactHeight - pos.y), 0.18) * step(0.01, _ImpactScale);
                float scale = dot(tier, _ImpactScale);
                UNITY_BRANCH
                if (scale == 0.0)
                    return 0.0;

                float contact = dot(tier, SAMPLE_TEXTURE2D_LOD(_ImpactMap, sampler_ImpactMap, uv, 0));
                float d = (1.0 - contact) * _ImpactRadius / scale;
                UNITY_BRANCH
                if (d > 3.8)
                    return 0.0;

                float2 p = pos.xz / scale;
                float bubbles = NoiseWater(p * 5.3 + float2(0.8, -1.6) * time + 0.8 * chop);
                float churn = NoiseWater(p * 2.7 + float2(-0.6, 0.83) * time + bubbles);
                float front = d + 0.38 * (churn - 0.5) + 0.15 * chop;
                half froth = (1.0 - smoothstep(0.15, 1.38, front)) *
                    (0.32 + 0.64 * smoothstep(0.19, 0.78, bubbles * 0.6 + churn * 0.4));
                // Broken crests travel away from the line of impact.
                float phase = 6.9 * front - 5.6 * time + 1.3 * noise;
                half crest = smoothstep(0.58, 0.98, sin(phase)) * smoothstep(0.16, 0.68, churn);
                half fade = 1.0 - smoothstep(0.42, 3.8, d);
                return saturate(froth + 0.55 * crest * fade);
            }

            half4 RippleSurface(ToonVaryings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 pos = i.positionWS;
                float2 p = i.uv;
                float3 eye = GetWorldSpaceNormalizeViewDir(pos);
                float2 screenUV = GetNormalizedScreenSpaceUV(i.positionCS);
                float t = _Pal3WaterTime * _WaterWaves.y;
                half refl = saturate((half)_ReflectionWeight);
                float swell = _WaterWaves.w;

                #if defined(PAL3_SHIP_WATER)
                float2 aft = -_WaterBow.zw;
                float2 across = float2(-aft.y, aft.x);
                float2 hull = p;
                p *= _WaterWaves.x;
                p.y -= t * 1.35;
                float2 drift = float2(0.12, 0.46) * t;
                #else
                float2 drift = float2(0.48, 0.24) * t;
                p *= _WaterWaves.x;
                #endif
                float2 x = p - drift;
                float m = NoiseWater(x * 0.46);
                float n = NoiseWater(x * float2(1.12, 2.2) + m * 1.8);
                float k = NoiseWater((p + float2(0.42, -0.24) * t) * float2(0.81, 2.54) + n * 0.4);
                float2 q = p + float2(0.42 * k, 0.60 * m + 0.15 * n);

                // Three gravity-wave components with different wavelengths and phase velocities.
                float3 phase = float3(
                    dot(q, float2(0.68, 1.71)),
                    dot(q, float2(-1.81, 2.84)),
                    dot(q, float2(2.76, 6.95))) - float3(4.25, 5.75, 8.56) * t * 0.48;
                float3 wave;
                float3 slope;
                sincos(phase, wave, slope);
                float h = dot(wave, float3(0.5, 0.34, 0.16));
                float2 grad = float2(
                    dot(slope, float3(0.17, -0.18, 0.09)),
                    dot(slope, float3(0.42, 0.27, 0.22)));
                #if defined(PAL3_SHIP_WATER)
                float longWave = dot(q, float2(0.19, 0.93)) - 1.14 * t + 0.95 * m;
                grad += swell * float2(0.07, 0.34) * cos(longWave);
                grad = across * grad.x + aft * grad.y;
                #else
                float longWave = dot(q, float2(0.43, 0.91)) - t * 1.36 + 1.54 * m;
                grad += swell * float2(0.16, 0.32) * cos(longWave);
                #endif
                grad *= _WaterWaves.z;
                float3 normal = normalize(float3(-grad.x * 0.225, 1.0, -grad.y * 0.225));
                half incidence = saturate(dot(eye, normal));
                half fresnel = (1.0 - incidence) * (1.0 - incidence);

                half3 baked = 1.0;
                if (_HasShadowTex > 0.5)
                {
                    baked = SAMPLE_TEXTURE2D(_ShadowTex, sampler_ShadowTex, i.lightmapUV).rgb * _LightmapScale;
                }
                half3 lighting = ShadeToon(half3(1.0, 1.0, 1.0), baked, i.positionCS, pos, half3(0.0, 1.0, 0.0));

                half3 baseTone = _WavePalette.rgb * _TintColor.rgb;
                half3 sky = _WaterSky.rgb;

                float eyeZ = max(0.001, -TransformWorldToView(pos).z);
                #if defined(PAL3_SHIP_WATER)
                half depth = saturate(0.56 + 0.21 * m - 0.15 * sin(longWave));
                #elif defined(PAL3_SAILING_WATER)
                // Continuous optical depth across the course, independent of the underwater mesh.
                half depth = saturate(0.91 + 0.15 * (m - 0.5) + 0.05 * sin(longWave));
                #elif defined(PAL3_SOLID_WATER)
                half depth = saturate(0.42 + 0.32 * m + 0.14 * (k - 0.5));
                #else
                float under = LinearEyeDepth(SampleSceneDepth(screenUV), _ZBufferParams);
                float waterDepth = max(0.0, under - eyeZ) * max(0.2, eye.y);
                // Let the bed show through farther from shore while deep water still saturates.
                half depth = 1.0 - exp2(-waterDepth * _WaterEffects.z * 0.64);
                #endif

                half3 color = WaterBodyColor(baseTone, depth + 0.075 * h + 0.07 * (m - 0.5));
                color += (0.04 * (k - 0.5) + 0.026 * (m - 0.5)) * _WaterWaves.z;
                half sheen = smoothstep(0.29, 0.34, fresnel + 0.22 * k + 0.05 * h);
                color = lerp(color, sky, saturate(0.048 + 0.39 * fresnel + 0.062 * sheen));

                float2 viewShift = mul((float3x3)UNITY_MATRIX_V, normal - float3(0.0, 1.0, 0.0)).xy;
                UNITY_BRANCH
                if (refl > 0.001)
                {
                    float4 clipPos = mul(_Pal3WaterReflectionVP, float4(pos, 1.0));
                    float2 rippleOffset = viewShift * float2(0.057, 0.108) + (n - 0.5) * _WaterWaves.z * float2(0.002, 0.006);
                    float2 coord = clipPos.xy / max(clipPos.w, 0.001) * 0.5 + 0.5 + rippleOffset;
                    half4 mirror = SAMPLE_TEXTURE2D(_Pal3WaterReflectionTex, sampler_Pal3WaterReflectionTex, coord);
                    // The mirror stores premultiplied color. Only uncovered pixels need sky.
                    half3 reflected = mirror.rgb + sky * (0.83h * (1.0h - mirror.a));
                    half validClip = step(0.001, clipPos.w);
                    half edgeFade = validClip * saturate(16.0 * min(min(coord.x, coord.y), min(1.0 - coord.x, 1.0 - coord.y)));
                    color = lerp(color, reflected / max(0.68, lighting), refl * edgeFade * (0.25 + 0.34 * fresnel));
                    color += half3(0.034, 0.055, 0.057) * refl * _WaterEffects.y * smoothstep(0.73, 0.9, sin(longWave) + 0.31 * h);
                }

                float distFade = 1.0 - smoothstep(39.0, 110.0, eyeZ);
                float ribbon = abs(sin(phase.z * 0.71 + 1.8 * m + 2.2 * k + 0.5 * wave.x));
                float streak = (1.0 - smoothstep(0.04, 0.18 + 0.46 * fwidth(ribbon), ribbon)) *
                    smoothstep(0.50, 0.73, n * 0.61 + k * 0.39);
                float sparkle = smoothstep(0.83, 0.91, 0.55 * k + 0.45 * n + 0.12 * h);
                float sun = smoothstep(0.77, 0.91, 0.6 * n + 0.4 * k + 0.29 * grad.y);

                #if defined(PAL3_SHIP_WATER)
                half crest = smoothstep(0.70, 0.98, 0.52 * sin(longWave) + 0.28 * h + 0.51 * n);
                half foam = HullFoam(hull, t, h, k) + 0.28 * crest;
                #elif defined(PAL3_SAILING_WATER)
                half foam = 0.0;
                UNITY_BRANCH
                if (_WakeMotion.x > 0.0)
                {
                    foam = SailingFoam(pos.xz, h, k);
                }
                #elif defined(PAL3_SOLID_WATER)
                half foam = 0.0;
                #else
                float tide = 0.115 + 0.083 * sin(t * 1.49 + 7.0 * m) + 0.12 * k;
                float foam = (1.0 - smoothstep(0.012, 0.068, abs(waterDepth - tide))) * smoothstep(0.17, 0.74, n + 0.13);
                foam += (1.0 - smoothstep(0.03, 0.14, waterDepth)) * (0.25 + 0.36 * k);
                foam += (1.0 - smoothstep(0.17, 0.56, waterDepth)) * smoothstep(0.61, 0.84, n + 0.12 * wave.y) * 0.45;

                foam *= _WaterEffects.x;
                half wake = 0.0;
                UNITY_BRANCH
                if (_WakeMotion.x > 0.0)
                {
                    wake = SailingFoam(pos.xz, h, k) * smoothstep(0.0, 0.08, waterDepth);
                }
                #endif
                float shine = (0.44 * streak + 0.48 * sparkle + sun * 0.45) * distFade * _WaterEffects.y;
                #if defined(PAL3_SHIP_WATER)
                shine += foam * 0.82;
                #elif defined(PAL3_SAILING_WATER)
                shine += foam * 0.91;
                #elif !defined(PAL3_SOLID_WATER)
                shine += 0.48 * foam * smoothstep(0.27, 0.7, n * 0.75 + 0.28 * k) + 0.91 * wake;
                foam += wake;
                #endif
                #if !defined(PAL3_SHIP_WATER) && !defined(PAL3_SAILING_WATER)
                UNITY_BRANCH
                if (_ImpactRect.z > 0.0)
                {
                    half impact = WaterfallFoam(pos, _Pal3WaterTime, h, k);
                    shine += impact;
                    foam += impact;
                }
                #endif
                color = lerp(color, lerp(sky, half3(0.93, 0.98, 0.94), 0.68), saturate(shine));
                color *= lighting;

                #if !defined(PAL3_SOLID_WATER) && !defined(PAL3_SHIP_WATER)
                half alpha = lerp(0.265, 0.955, depth) * lerp(0.83, 1.03, _Alpha);
                alpha = saturate(alpha + saturate(swell) * 0.07 + 0.29 * fresnel + 0.46 * shine + 0.46 * foam);
                alpha *= saturate(_Alpha * 20.0);

                float2 refractUV = saturate(screenUV + viewShift * (min(0.075, 0.95 / eyeZ) * smoothstep(0.02, 0.64, waterDepth)));
                float z = LinearEyeDepth(SampleSceneDepth(refractUV), _ZBufferParams);
                half3 bottom = SampleSceneColor(z > eyeZ ? refractUV : screenUV);
                float2 s = q * 2.17 + 0.52 * grad;
                float net = sin(s.x + t * 0.65 + sin(s.y)) + sin(s.y - t * 0.53 + sin(s.x)) + sin(0.85 * (s.x + s.y) + 0.39 * t);
                half light = saturate(1.0 - abs(net) * 0.96);
                bottom += lighting * half3(0.10, 0.16, 0.13) * light * light * (1.0 - depth) * _WaterEffects.w;
                color = lerp(bottom, color, alpha);
                #endif

                color = lerp(MixFog(color, i.fogFactor), color, _Pal3FogReduction);
                return half4(ApplyPal3PlaneFog(color, pos), 1.0);
            }
            ENDHLSL
        }
    }
}
