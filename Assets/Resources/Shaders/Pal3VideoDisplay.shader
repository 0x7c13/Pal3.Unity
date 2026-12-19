// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

Shader "Hidden/Pal3/VideoDisplay"
{
    Properties
    {
        [PerRendererData] _MainTex ("Movie", 2D) = "black" {}
        _History ("Margins", 2D) = "black" {}
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" }
        Cull Off ZWrite Off ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex Display
            #pragma fragment Picture
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            Texture2D<float4> _History;
            float2 _VideoSize;

            struct DisplayVertex
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 minUv : TEXCOORD1;
                half4 color : COLOR;
            };

            DisplayVertex Display(appdata_full input)
            {
                DisplayVertex output;
                output.pos = UnityObjectToClipPos(input.vertex);
                output.uv = input.texcoord.xy;
                output.color = input.color;
                output.minUv = 0;
                float4 state = _History.Load(int3(0, 0, 0));
                if (state.z < 0 && any(state.xy > 0))
                {
                    // The overlay's centered RawImage already fits the full source.
                    float2 content = _VideoSize - 2 * state.xy;
                    float2 ratio = content / _VideoSize;
                    float2 corner = abs(output.pos.xy / output.pos.w) * ratio;
                    output.pos.xy *= ratio / max(max(corner.x, corner.y), 1e-6);
                    output.uv = (state.xy + input.texcoord.xy * content) / _VideoSize;
                    output.minUv = (state.xy + 0.5) / _VideoSize;
                }
                return output;
            }

            float4 Picture(DisplayVertex input) : SV_Target
            {
                // Clamp only the filter footprint at the boundary; shrinking
                // the vertex UV range would rescale the entire picture.
                float2 uv = clamp(input.uv, input.minUv, 1 - input.minUv);
                return tex2D(_MainTex, uv) * input.color;
            }
            ENDCG
        }
    }
}
