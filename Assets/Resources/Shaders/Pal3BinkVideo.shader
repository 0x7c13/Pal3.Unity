// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

Shader "Pal3/BinkVideo"
{
    Properties
    {
        _MainTex ("Packed YUV", 2D) = "black" {}
        _YTex ("Y Plane", 2D) = "black" {}
        _UTex ("U Plane", 2D) = "gray" {}
        _VTex ("V Plane", 2D) = "gray" {}
        _UvScale ("UV Scale (Yxy, UVxy)", Vector) = (1, 1, 1, 1)
        _UvClamp ("UV Clamp (Yxy, UVxy)", Vector) = (1, 1, 1, 1)
        _ContentRect ("Content Rect (xMin, yMin, xMax, yMax)", Vector) = (0, 0, 1, 1)
        _ColorRange ("Color Range (0=MPEG, 1=JPEG)", Float) = 0
        _CropRect ("Source Crop (x, y, width, height)", Vector) = (0, 0, 1, 1)
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Overlay" }
        LOD 100

        Pass
        {
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Cull Off
            ZWrite Off
            ZTest Always

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local _ BINK_PACKED
            #pragma target 3.5 BINK_PACKED

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float2 uv : TEXCOORD0;
                float4 vertex : SV_POSITION;
            };

            #if defined(BINK_PACKED)
            TEXTURE2D(_MainTex);
            #else
            TEXTURE2D(_YTex);
            SAMPLER(sampler_YTex);
            TEXTURE2D(_UTex);
            SAMPLER(sampler_UTex);
            TEXTURE2D(_VTex);
            SAMPLER(sampler_VTex);
            #endif

            CBUFFER_START(UnityPerMaterial)
                float4 _PackedLayout;
                float4 _PackedOffsets;
                float4 _UvScale;
                float4 _UvClamp;
                float4 _ContentRect;
                float _ColorRange;
                float4 _CropRect;
            CBUFFER_END

            v2f vert(appdata v)
            {
                v2f o;
                o.vertex = TransformObjectToHClip(v.vertex.xyz);
                o.uv = v.uv;
                return o;
            }

            #if defined(BINK_PACKED)
            float ReadByte(uint address)
            {
                // 1024 RGBA texels per row, matching BinkVideoPlayer.PackedWidth.
                uint texel = address >> 2;
                float4 bytes = LOAD_TEXTURE2D(_MainTex, uint2(texel & 1023u, texel >> 10));
                return bytes[address & 3u];
            }

            float ReadPlane(float2 uv, uint2 size, uint stride, uint offset)
            {
                // Filter within the visible plane, never across padding or plane boundaries.
                float2 pos = clamp(uv * size - 0.5, 0.0, float2(size - 1u));
                uint2 lo = uint2(pos);
                uint2 hi = min(lo + 1u, size - 1u);
                float2 t = frac(pos);
                uint row0 = offset + lo.y * stride;
                uint row1 = offset + hi.y * stride;
                float a = lerp(ReadByte(row0 + lo.x), ReadByte(row0 + hi.x), t.x);
                float b = lerp(ReadByte(row1 + lo.x), ReadByte(row1 + hi.x), t.x);
                return lerp(a, b, t.y);
            }
            #endif

            half4 frag(v2f i) : SV_Target
            {
                if (i.uv.x < _ContentRect.x || i.uv.x > _ContentRect.z ||
                    i.uv.y < _ContentRect.y || i.uv.y > _ContentRect.w)
                {
                    return half4(0.0h, 0.0h, 0.0h, 1.0h);
                }

                float2 rectSize = max(_ContentRect.zw - _ContentRect.xy, float2(1e-5, 1e-5));
                float2 vidUv = (i.uv - _ContentRect.xy) / rectSize;

                // Raw decoded YUV buffers are top-down while Unity Texture2D is bottom-up.
                vidUv.y = 1.0 - vidUv.y;
                vidUv = _CropRect.xy + vidUv * _CropRect.zw;

                #if defined(BINK_PACKED)
                uint2 size = uint2(_PackedLayout.xy);
                uint2 chroma = size >> 1;
                // The game's target matches the cropped frame. Only chroma
                // needs interpolation when one output pixel covers one Y sample.
                float rawY;
                UNITY_BRANCH
                if (_PackedOffsets.z > 0.5)
                {
                    uint2 pixel = min(uint2(vidUv * size), size - 1u);
                    rawY = ReadByte(pixel.y * (uint)_PackedLayout.z + pixel.x);
                }
                else
                {
                    rawY = ReadPlane(vidUv, size, (uint)_PackedLayout.z, 0u);
                }
                float u = ReadPlane(vidUv, chroma, (uint)_PackedLayout.w, (uint)_PackedOffsets.x) - (128.0 / 255.0);
                float v = ReadPlane(vidUv, chroma, (uint)_PackedLayout.w, (uint)_PackedOffsets.y) - (128.0 / 255.0);
                #else
                float2 yUv = min(vidUv * _UvScale.xy, _UvClamp.xy);
                float2 uvUv = min(vidUv * _UvScale.zw, _UvClamp.zw);

                float rawY = SAMPLE_TEXTURE2D(_YTex, sampler_YTex, yUv).r;
                float u = SAMPLE_TEXTURE2D(_UTex, sampler_UTex, uvUv).r - (128.0 / 255.0);
                float v = SAMPLE_TEXTURE2D(_VTex, sampler_VTex, uvUv).r - (128.0 / 255.0);
                #endif

                float3 rgb;
                if (_ColorRange < 0.5)
                {
                    float y = (rawY - (16.0 / 255.0)) * (255.0 / 219.0);
                    rgb.r = y + 1.596027 * v;
                    rgb.g = y - 0.391762 * u - 0.812968 * v;
                    rgb.b = y + 2.017232 * u;
                }
                else
                {
                    rgb.r = rawY + 1.402 * v;
                    rgb.g = rawY - 0.344136 * u - 0.714136 * v;
                    rgb.b = rawY + 1.772 * u;
                }

                return half4(saturate(half3(rgb)), 1.0h);
            }
            ENDHLSL
        }
    }
}
