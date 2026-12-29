Shader "Hidden/Pal3/CollectionReveal"
{
    Properties
    {
        _MainTex ("Model", 2D) = "black" {}
        _Sweep ("Sweep", Float) = 0
        _Pulse ("Pulse", Float) = 0
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float _Sweep;
            float _Pulse;

            half4 frag(v2f_img input) : SV_Target
            {
                float2 uv = input.uv;
                half4 col = tex2D(_MainTex, uv);
                float front = _Sweep - uv.y + .023 * sin(uv.x * 21 + _Sweep * 9)
                    + .009 * cos(uv.x * 51 - _Sweep * 12);
                half3 ink = half3(.01, .025, .039) + col.rgb * .035;
                half edge = 1 - smoothstep(.001, .018, abs(front));
                half glow = exp2(-abs(front) * 42);
                col.rgb = lerp(ink, col.rgb, smoothstep(-.008, .024, front))
                    + half3(1, .89, .6) * edge
                    + half3(1, .65, .28) * (glow * .49 + .36 * _Pulse);
                return col;
            }
            ENDCG
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment outline
            #include "UnityCG.cginc"

            sampler2D _MainTex;

            float4 _MainTex_TexelSize;

            half rim(float2 uv, float radius, half center)
            {
                half coverage = 0;
                [unroll]
                for (int i = 0; i < 8; i++)
                {
                    float angle = i * (UNITY_PI / 4);
                    float2 offset = float2(cos(angle), sin(angle)) * radius;
                    coverage += tex2D(_MainTex, uv + offset).a;
                }
                return saturate(abs(center - coverage * .125h) * 3.5h);
            }

            half4 outline(v2f_img input) : SV_Target
            {
                float2 uv = input.uv;
                half mask = tex2D(_MainTex, uv).a;
                float radius = max(.0034, .92 * _MainTex_TexelSize.x);
                half edge = rim(uv, radius, mask);
                half glow = rim(uv, radius * 2.65, mask);
                half3 gold = lerp(half3(1, .52, .13), half3(1, .94, .63), edge);
                return half4(gold, saturate(.14h * mask + .3h * glow + edge));
            }
            ENDCG
        }
    }
}
