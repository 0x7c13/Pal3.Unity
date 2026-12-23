// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

Shader "Hidden/Pal3/SceneSurfaceDetail"
{
    Properties
    {
        [HideInInspector] _Threshold ("Alpha Cutoff", Float) = 1
        [HideInInspector] _ReceiveLighting ("Receive Lighting", Float) = 1
        [HideInInspector] _DetailStrength ("Grain and relief", Vector) = (1,1,0,0)
        [HideInInspector] _ArtKind ("Surface type", Float) = -1
        [NoScaleOffset] _ArtAtlas ("Surface atlas", 2DArray) = "" {}
        _Habitat ("Habitat", Float) = 8
        [HideInInspector] _FieldOrigin ("Field origin", Vector) = (0,0,0,0)
        [HideInInspector] _FieldScale ("Field scale", Vector) = (1,1,1,0)
        [HideInInspector] _FieldStep ("Field step", Vector) = (1,1,1,0)
        _Walls ("Enclosure", 3D) = "black" {}
        _Finish ("Architectural relief", 2D) = "gray" {}
        _Pattern ("Relief", 2D) = "gray" {}
        _ContactGrid ("Grid", Vector) = (0, 0, 0.003125, 0)
        _ContactStep ("Height step", Float) = 0.5
        _Margins ("Margins", 2D) = "black" {}
        _Contact ("Shelter", 2D) = "black" {}
        [HideInInspector] _SnowField ("Snow", 2D) = "black" {}
        [HideInInspector] _SnowOrigin ("Snow origin", Vector) = (0,0,0,0)
        [HideInInspector] _Powder ("Powder", 2D) = "gray" {}
        [HideInInspector] _SnowTracks ("Footprints", 2D) = "black" {}
        [HideInInspector] _TrackRegion ("Footprint region", Vector) = (0,0,0,0)
        [HideInInspector] _TrackWindow ("Track window", Vector) = (0,0,0,0)
        _MainTex ("Texture", 2D) = "white" {}
        [HideInInspector] _BattleSelection ("Battle selection luminance", Float) = -1
        _TintColor ("Tint Color", Color) = (1, 1, 1, 1)
        _ShadowTex ("Baked Shadow", 2D) = "white" {}
        _HasShadowTex ("Has Baked Shadow", Float) = 0
        _LightmapScale ("Baked Light Scale", Float) = 1.666667
        _ReceiveShadows ("Receive Shadows", Float) = 1
        [HideInInspector] _IsCharacter ("Character", Float) = 0
        [HideInInspector] _UnlitBackground ("Painted background", Float) = 0
        [HideInInspector] _BackgroundBrightness ("Background brightness", Float) = 1
        [HideInInspector] _SourceDiffuseAlpha ("Original POL diffuse alpha", Float) = 1
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        // Keep identical per-material storage across forward, depth, motion and shadow.
        HLSLINCLUDE
        #define PAL3_TOON_MATERIAL_FIELDS \
            float4 _ContactGrid; \
            float _ContactStep; \
            float _Habitat; \
            float _ArtKind; float4 _SnowOrigin; float4 _SnowField_TexelSize; float4 _TrackWindow; float4 _TrackRegion; \
            float4 _FieldOrigin; \
            float4 _FieldScale; \
            float4 _FieldStep; \
            float4 _MainTex_TexelSize; \
            float4 _DetailStrength;
        ENDHLSL

        Pass
        {
            Name "ToonForward"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.5
            #pragma multi_compile_local_fragment _ PAL3_SNOW
            #pragma vertex LandscapeVertex
            #pragma fragment Landscape
            #pragma multi_compile_local_fragment _ PAL3_SURFACE_ART
            #pragma multi_compile_local_fragment _ PAL3_SHELTER
            #pragma multi_compile_local_fragment _ PAL3_DRY_GROUND PAL3_MASONRY PAL3_CRAFT PAL3_PAINT
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #define PAL3_DEFER_TOON_FOG
            #include "Assets/Rendering/Toon/Pal3ToonForward.hlsl"
            #if defined(PAL3_SNOW)
                #include "Snow.hlsl"
            #endif
            #if defined(PAL3_SURFACE_ART)
                #define PAL3_ART_KIND_IN_CBUFFER
                #include "SurfaceArt.hlsl"
            #endif

            #if defined(PAL3_CRAFT)
                TEXTURE2D(_Finish);
                SAMPLER(sampler_Finish);
            #endif
            TEXTURE2D(_Pattern);
            SAMPLER(sampler_Pattern);
            TEXTURE2D(_Contact);
            SAMPLER(sampler_Contact);
            TEXTURE2D(_Margins);
            SAMPLER(sampler_Margins);
            #if defined(PAL3_SHELTER)
                TEXTURE3D(_Walls);
                SAMPLER(sampler_Walls);
            #endif

            half2 Enclosure(float3 p, half3 n)
            {
                #if defined(PAL3_SHELTER)
                    float3 uvw = (p - _FieldOrigin.xyz) * _FieldScale.xyz;
                    float3 stepSize = _FieldScale.xyz * _FieldStep.xyz;
                    float3 offset = n * stepSize;
                    float3 local = uvw + offset * 1.08 + float3(0, stepSize.y * .45, 0);
                    float3 wide = uvw + offset * 1.7 + float3(0, stepSize.y * 1.83, 0);
                    half foot = SAMPLE_TEXTURE3D_LOD(_Walls, sampler_Walls, local.xzy, _FieldStep.w).r;
                    half shelter = SAMPLE_TEXTURE3D_LOD(_Walls, sampler_Walls, wide.xzy, _FieldStep.w + 1).r;
                    return saturate(half2(foot * 2.25, shelter * 3.05));
                #else
                    return 0;
                #endif
            }

            // Use a single neutral, world-aligned grain on turf and the green
            // parts of mixed grass/path tiles. The original painted gradient
            // and lightmap supply the low frequencies on both sides.
            half3 TurfDetail(half3 paint, half4 detail, half4 chips)
            {
                half grain = dot(detail.rga - .5, half3(.15, .20, .32)) + .12 * (chips.a - .5);
                return paint * (1 + _DetailStrength.x * clamp(grain, -.20, .20));
            }

            // Follow the existing paint for the joints. No assumptions about
            // brick size, texture orientation or the location of any building.
            half3 FinishSurface(ToonVaryings v, half3 color, half3 n, half2 enclosure, half3 texel)
            {
                float3 p = v.positionWS;
                float2 q = p.xz + float2(.37, .88) * p.y;
                half4 clouds = SAMPLE_TEXTURE2D(_Pattern, sampler_Pattern, q * .071);
                half4 detail = SAMPLE_TEXTURE2D(_Pattern, sampler_Pattern, q * .38 + clouds.rg * .064);
                half4 chips = SAMPLE_TEXTURE2D(_Pattern, sampler_Pattern, q * .145);
                #if defined(PAL3_PAINT)
                    half slope = 0;
                    half crease = 0;
                #elif defined(PAL3_CRAFT)
                    half slope = 0;
                    half crease = (SAMPLE_TEXTURE2D(_Finish, sampler_Finish, v.uv).r - (128.0 / 255.0)) * 1.18;
                #else
                    float2 delta = _MainTex_TexelSize.xy * float2(1.22, -.93);
                    half3 a = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv + delta).rgb;
                    half3 b = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, v.uv - delta).rgb;
                    half3 gray = half3(.23, .66, .11);
                    half slope = clamp(dot(b - a, gray), -.23, .23);
                    half crease = clamp(dot(texel - (a+b) * .5, gray), -.15, .15);
                #endif
                half height = detail.a - .5;
                half grain = .21 * (detail.g - .5) + .23 * height + .16 * (chips.a - .5);
                half ground = smoothstep(.56, .97, abs(n.y));
                half grass = ground * smoothstep(.02, .20, (texel.g - texel.b) / max(texel.g, .04))
                    * smoothstep(-.12, .08, (texel.g - texel.r) / max(texel.g, .04));
                half3 turf = TurfDetail(color, detail, chips);
                half oldStone = ground * saturate(1 - 4 * (max(texel.r, texel.g) - min(texel.r, texel.g)));
                half crack = oldStone * (1 - smoothstep(.01, .068, chips.b)) * smoothstep(.38, .72, clouds.r);
                half close = 1 - smoothstep(12, 44, distance(_WorldSpaceCameraPos, p));
                half contrast = .92 * crease + .28 * slope + grain * (.68 + .32 * ground) - .16 * crack;
                color *= 1 + _DetailStrength.y * close * clamp(contrast, -.34, .32);
                half variation = smoothstep(.14, .79, clouds.r * .76 + chips.g * .25);
                color *= lerp(half3(.87,.92,.95),half3(1.119,1.068,1.013),variation);
                half patina = smoothstep(.31, .85, .42 * enclosure.x + .46 * enclosure.y + .65 * (variation - .5) + .32 * (detail.g - .5));
                color *= lerp(half3(1,1,1), half3(.77,.88,.72), patina * (.38 + .62 * ground));
                return lerp(color, turf, grass);
            }

            ToonVaryings LandscapeVertex(ToonAttributes input, float3 trim : TEXCOORD2, out half3 edgeData : TEXCOORD6)
            {
                // Legacy meshes can supply UV0 when UV2 is absent.
                edgeData = half3(trim.z == 2 ? trim.x : 0, trim.z == 3 ? trim.xy : half2(0, 0));
                return ToonVertex(input);
            }

            half4 Landscape(ToonVaryings v, half3 edgeData : TEXCOORD6) : SV_Target
            {
                half wear = edgeData.x;
                ToonSurface surface;
                half4 color = ToonFragmentWithSurface(v, surface);
                float3 p = v.positionWS;
                half3 n = SafeNormalize(v.normalWS);
                half2 enclosure = Enclosure(p, n);
                #if defined(PAL3_SHELTER)
                    half attenuation = .30 * enclosure.x + .28 * enclosure.y;
                    half weight = smoothstep(.035, .34, dot(color.rgb, half3(.23,.66,.11)));
                    color.rgb *= lerp(half3(1.052,1.036,1.01),half3(.53,.586,.68),attenuation * 1.54 * (.48 + .52 * weight));
                #endif
                #if defined(PAL3_MASONRY) || defined(PAL3_CRAFT) || defined(PAL3_PAINT)
                    half edge = 1 + max(wear, 0) * (.23 + .19 * saturate(n.y)) + min(wear, 0) * .43;
                    color.rgb = FinishSurface(v, color.rgb, n, enclosure, surface.texel) * edge;
                #else
                #if defined(PAL3_DRY_GROUND)
                    half2 shade = 0;
                #else
                    float2 grid = (p.xz - _ContactGrid.xy) * _ContactGrid.z + .5;
                    float elevation = p.y - _ContactGrid.w;
                    half4 proximity = SAMPLE_TEXTURE2D(_Contact, sampler_Contact, grid);
                    half2 above = elevation - (proximity.ga * 255 - 128) * _ContactStep;
                    half2 shade = proximity.rb * (1 - smoothstep(1.4, 3.7, abs(above)));
                    half4 margins = SAMPLE_TEXTURE2D(_Margins, sampler_Margins, grid);
                    half2 height = abs(elevation - (margins.ga * 255 - 128) * _ContactStep);
                    half2 edge = margins.rb * (1 - smoothstep(.45, 1.55, height));
                #endif
                half4 coarse = SAMPLE_TEXTURE2D(_Pattern, sampler_Pattern, p.xz * .073);
                float2 turf = p.xz + (coarse.rg - .5) * .36;
                half4 soil = SAMPLE_TEXTURE2D(_Pattern, sampler_Pattern, turf * .29);
                half light = 0;
                UNITY_BRANCH
                if (_Habitat == 8)
                {
                    float2 q = p.xz + float2(.37, .88) * p.y;
                    half4 clouds = SAMPLE_TEXTURE2D(_Pattern, sampler_Pattern, q * .071);
                    half4 detail = SAMPLE_TEXTURE2D(_Pattern, sampler_Pattern, q * .38 + clouds.rg * .064);
                    half4 chips = SAMPLE_TEXTURE2D(_Pattern, sampler_Pattern, q * .145);
                    color.rgb = TurfDetail(color.rgb, detail, chips);
                }
                else
                {
                    float2 uv = turf;
                    bool stone = _Habitat == 9 || _Habitat == 11;
                    if (stone)
                    {
                        // Two sheared axes avoid long streaks on cardinal walls.
                        uv = float2(p.x * .83 + p.z * .64, p.y * 1.38 + p.x * .17 - p.z * .09) + (coarse.rg - .5) * .32;
                    }
                    half4 rock = SAMPLE_TEXTURE2D(_Pattern, sampler_Pattern, uv * .156);
                    half4 grain = SAMPLE_TEXTURE2D(_Pattern, sampler_Pattern, uv * .46);
                    half broken = saturate(1.54 * coarse.r + .52 * rock.g - .51);
                    half pores = (grain.g - .5) * .28 + (grain.r - .5) * .23 + (grain.a - .5) * .31;
                    light = smoothstep(.18, .79, soil.r * .52 + coarse.r * .46 + grain.g * .16);
                    if (stone)
                    {
                        half moss = smoothstep(.32, .78, broken + .24 * grain.r + .19 * shade.y - .22);
                        half slot = (1 - smoothstep(.012, .096, rock.b)) * (.42 + .60 * broken);
                        half lip = smoothstep(.046, .12, rock.b) * (1 - smoothstep(.12, .22, rock.b));
                        color.rgb *= lerp(half3(1.02, 1.01, .99), half3(.67, .82, .55), moss * (_Habitat == 11 ? .28 : 1));
                        color.rgb *= .95 + pores + (.105 * lip - .27 * slot) * (1 - moss * .65) + .21 * (rock.r - .5);
                    }
                    else if (_Habitat == 10)
                    {
                        color.rgb *= half3(.73, .91, .99) * (.96 + pores * .6);
                    }
                    else
                    {
                        half gravel = _Habitat == 7 ? .27 : .09;
                        color.rgb *= 1 + pores + (rock.g - .5) * .15 + (smoothstep(.12, .41, grain.b) - .5) * gravel;
                        color.rgb *= lerp(half3(1.04, 1.02, .96), half3(.90, .93, .95), broken);
                    }
                }
                #if !defined(PAL3_DRY_GROUND)
                    // Both sides converge on the same world-space soil and moss.
                    // Retain the painted illumination and the original shadow bands.
                    half h = saturate(soil.r * .74 + soil.g * .35 + .18 * (coarse.r - .5));
                    half rim = smoothstep(.13, .81, edge.x + (h - .52) * .54);
                    half foot = smoothstep(.09, .81, edge.y + (h - .52) * .63);
                    half cover = smoothstep(.30, .72, h + .13 * rim);
                    half3 loam = lerp(half3(1.23, .96, .67), half3(.80, 1.105, .48), cover);
                    half luma = dot(color.rgb, half3(.26, .65, .09));
                    color.rgb = lerp(color.rgb, loam * luma * (.98 + (soil.a - .5) * .31), max(.84 * rim, .72 * foot));
                #endif
                if (_Habitat != 8)
                    color.rgb *= lerp(half3(.82, .87, .91), half3(1.135, 1.08, .99), light);
                color.rgb *= 1 - saturate(.48 * shade.x + .35 * shade.y);
                if (_Habitat != 8)
                {
                    half perspective = smoothstep(20, 84, distance(p, _WorldSpaceCameraPos)) * (1 - _Pal3ToonSceneLighting.x);
                    color.rgb = lerp(color.rgb, half3(.52, .64, .59), perspective * .17);
                }
                #endif
                #if defined(PAL3_SURFACE_ART)
                    color.rgb = ArtGround(color.rgb, p, n, edgeData.yz);
                    color.rgb = ApplySurfaceArt(color.rgb, p, n, v.uv, surface.shadowAttenuation);
                #endif
                #if defined(PAL3_SNOW)
                    ApplySnow(color.rgb, p, n, surface.shadowAttenuation);
                #endif
                color.rgb = lerp(MixFog(color.rgb, v.fogFactor), color.rgb, _Pal3FogReduction);
                color.rgb = ApplyPal3PlaneFog(color.rgb, v.positionWS);
                return color;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ToonDepthVertex
            #pragma fragment ToonDepthFragment
            #include "Assets/Rendering/Toon/Pal3ToonDepth.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ToonDepthVertex
            #pragma fragment ToonDepthFragment
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #define PAL3_TOON_DEPTH_NORMALS
            #include "Assets/Rendering/Toon/Pal3ToonDepth.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ToonShadowVertex
            #pragma fragment ToonShadowFragment
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Assets/Rendering/Toon/Pal3ToonShadow.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "MotionVectors"
            Tags { "LightMode" = "MotionVectors" }
            ColorMask RG
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ToonMotionVertex
            #pragma fragment ToonMotionFragment

            #include "Assets/Rendering/Toon/Pal3ToonMotion.hlsl"
            ENDHLSL
        }

    }
}
