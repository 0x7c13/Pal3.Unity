// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

Shader "Pal3/BinkVideo"
{
    Properties
    {
        _MainTex ("Unused", 2D) = "black" {}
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

            TEXTURE2D(_YTex);
            SAMPLER(sampler_YTex);
            TEXTURE2D(_UTex);
            SAMPLER(sampler_UTex);
            TEXTURE2D(_VTex);
            SAMPLER(sampler_VTex);

            CBUFFER_START(UnityPerMaterial)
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

                float2 yUv = min(vidUv * _UvScale.xy, _UvClamp.xy);
                float2 uvUv = min(vidUv * _UvScale.zw, _UvClamp.zw);

                float rawY = SAMPLE_TEXTURE2D(_YTex, sampler_YTex, yUv).r;
                float u = SAMPLE_TEXTURE2D(_UTex, sampler_UTex, uvUv).r - (128.0 / 255.0);
                float v = SAMPLE_TEXTURE2D(_VTex, sampler_VTex, uvUv).r - (128.0 / 255.0);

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
