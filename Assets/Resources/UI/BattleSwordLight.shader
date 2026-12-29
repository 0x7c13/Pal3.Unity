Shader "Hidden/Pal3/BattleSwordLight"
{
    Properties
    {
        _MainTex ("Sword", 2D) = "black" {}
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
            float4 _MainTex_TexelSize;

            // Bake a narrow enamel rim before reducing the model to HUD size.
            half4 frag(v2f_img input) : SV_Target
            {
                float2 uv = input.uv;
                // The original gauge has a short grip. Keep the pommel and guard intact,
                // compress only the wrapped shaft and give the blade the recovered space.
                if (uv.y > .14)
                    uv.y = .24 + (uv.y - .14) * (.76 / .86);
                else if (uv.y > .052)
                    uv.y = .052 + (uv.y - .052) * (.188 / .088);

                half4 sword = tex2D(_MainTex, uv);
                float2 d = _MainTex_TexelSize.xy * 2.5;
                half outside = 1 - min(
                    min(tex2D(_MainTex, uv + float2(d.x, 0)).a, tex2D(_MainTex, uv - float2(d.x, 0)).a),
                    min(tex2D(_MainTex, uv + float2(0, d.y)).a, tex2D(_MainTex, uv - float2(0, d.y)).a));
                half3 edge = lerp(half3(.39, .21, .84), half3(.64, .86, 1), uv.y);
                sword.rgb = lerp(saturate(sword.rgb * 1.65 + half3(.024, .008, .065)),
                    edge, outside * .86);
                return sword;
            }
            ENDCG
        }
    }
}
