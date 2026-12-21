// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

Shader "Pal3/Stone Contact"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-100" "RenderType" = "Transparent" }
        Pass
        {
            Tags { "LightMode" = "UniversalForwardOnly" }
            ZWrite Off
            Cull Off
            Blend DstColor Zero
            ColorMask RGB
            Offset -1, -1
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Resources/Shaders/Pal3PlaneFog.hlsl"
            #include "Assets/Rendering/Toon/Pal3DetailInstance.hlsl"

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half2 radius : TEXCOORD0;
                float planeFog : TEXCOORD1;
            };

            Varyings Vert(float3 positionOS : POSITION, uint id : SV_InstanceID)
            {
                InstanceData item = VisibleInstance(id);
                float3x3 basis = float3x3(item.x.xyz, item.y.xyz, item.z.xyz);
                float3 origin = float3(item.x.w, item.y.w, item.z.w);
                // Follow the supporting face. Recover the plane from the buried pivot.
                float radius = length(basis[0]);
                float3 p = origin + mul(basis, float3(positionOS.x, 0, positionOS.z * item.style.w) * 1.57);
                p.y += radius * .055 + .001;
                Varyings output;
                output.positionCS = TransformWorldToHClip(p);
                output.radius = positionOS.xz;
                output.planeFog = dot(float4(p, 1), _Pal3PlaneFog);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half r = dot(input.radius, input.radius);
                half occlusion = 1 - smoothstep(.07h, 1.h, r);
                occlusion *= 1 - saturate(input.planeFog);
                return half4(1 - half3(.42, .41, .38) * occlusion, 1);
            }
            ENDHLSL
        }
    }
}
