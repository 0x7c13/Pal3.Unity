// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

Shader "Hidden/Pal3/Panorama"
{
    Properties
    {
        _MainTex ("Scene", 2D) = "black" {}
        _Map ("Explored terrain", 2D) = "black" {}
    }

    SubShader
    {
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest Always

            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            sampler2D _Map;

            half4 frag(v2f_img input) : SV_Target
            {
                half4 map = tex2D(_Map, input.uv);
                half3 scene = tex2D(_MainTex, input.uv).rgb;
                half ground = smoothstep(0.045h, 0.28h, max(map.r, map.g));
                half edge = smoothstep(0.1h, 0.42h, map.r - map.b);
                half3 color = lerp(scene * 0.65h, scene, ground);
                color = lerp(color, map.rgb, 0.12h + edge * 0.52h);
                return half4(color, smoothstep(0.02h, 0.9h, map.a));
            }
            ENDCG
        }
    }
}
