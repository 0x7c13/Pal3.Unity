// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

Shader "Hidden/Pal3/VideoMargins"
{
    Properties
    {
        _MainTex ("Source", 2D) = "black" {}
        _History ("Margins", 2D) = "black" {}
    }

    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        CGINCLUDE
        #include "UnityCG.cginc"

        Texture2D<float4> _MainTex;
        Texture2D<float4> _History;
        float4 _MainTex_TexelSize;
        float2 _VideoSize;
        // X counts distinct frames, Y is zero for a surface rebind.
        float2 _Samples;

        // Pending history holds four distances to visible pixels. Once decided,
        // XY are the safe symmetric insets, Z is negative and W is the original inset.
        float4 History()
        {
            return _Samples.x == 1 && _Samples.y > 0 ? 65504.0 : _History.Load(int3(0, 0, 0));
        }

        float4 Scan(v2f_img input) : SV_Target
        {
            int2 start = int2(input.pos.xy) * 8;
            int2 end = min(start + 8, int2(_VideoSize));
            float4 history = History();
            // After confirmation only the remaining margins can expand the picture.
            if (history.z < 0 && all(start >= history.xy) && all(end <= _VideoSize - history.xy))
                return 65504.0;

            float4 nearest = 65504.0;
            for (int y = start.y; y < end.y; y++)
            {
                for (int x = start.x; x < end.x; x++)
                {
                    float3 rgb = _MainTex.Load(int3(x, y, 0)).rgb;
                    #ifdef UNITY_COLORSPACE_GAMMA
                    const float black = 12.0 / 255.0;
                    #else
                    const float black = 0.00367651;
                    #endif
                    if (any(rgb > black))
                    {
                        float2 p = float2(x, y);
                        nearest = min(nearest, float4(p, _VideoSize - p - 1));
                    }
                }
            }
            return nearest;
        }

        float4 ReduceBlock(int2 start)
        {
            int2 end = min(start + 8, int2(_MainTex_TexelSize.zw));
            float4 nearest = 65504.0;
            for (int y = start.y; y < end.y; y++)
            {
                for (int x = start.x; x < end.x; x++)
                    nearest = min(nearest, _MainTex.Load(int3(x, y, 0)));
            }
            return nearest;
        }

        float4 Reduce(v2f_img input) : SV_Target
        {
            return ReduceBlock(int2(input.pos.xy) * 8);
        }

        float4 Decide(v2f_img input) : SV_Target
        {
            float4 previous = History();
            float4 frame = ReduceBlock(int2(0, 0));
            const float4 full = float4(0, 0, -1, -1);
            // Transcoding can introduce ringing a few rows into the matte.
            // Reveal those pixels immediately, but keep the rest of the matte.
            // Anything deeper (subtitles, aspect changes) restores the full
            // frame permanently. Measure from the original edge to avoid drift.
            if (previous.z < 0)
            {
                float2 safe = min(previous.xy, min(frame.xy, frame.zw));
                if (max(safe.x, safe.y) < max(2.0, previous.w - 4.0))
                    return full;
                return float4(safe, -1, previous.w);
            }

            float4 margins = min(previous, frame);
            float2 nearEdge = min(margins.xy, margins.zw);
            float2 farEdge = max(margins.xy, margins.zw);
            if (all(nearEdge < 2))
                return full;

            // Keep the largest supporting inset beside the frame count.
            // Comparing only adjacent frames mistakes a gradual fade for
            // a stable matte as each new edge can move by up to two pixels.
            float3 evidence = _Samples.x == 1 && _Samples.y > 0 ? 0 : _History.Load(int3(1, 0, 0)).xyz;
            if (any(previous - margins > 2) || any(evidence.yz - nearEdge > 2))
                evidence = 0;
            if (_Samples.y > 0 && frame.x < 65504.0 && all(frame - margins <= 2))
            {
                evidence.x++;
                evidence.yz = max(evidence.yz, min(frame.xy, frame.zw));
            }
            if (input.pos.x >= 1)
                return float4(evidence, 0);

            // Match BinkVideoLayout: full span on the other axis, symmetric
            // within two pixels, at most one quarter per side. Keep the smaller
            // inset on both sides so the tolerance never eats into the picture.
            if (evidence.x >= 6)
            {
                if (farEdge.x <= 1 && nearEdge.y >= 2 && farEdge.y <= _VideoSize.y * 0.25 &&
                    farEdge.y - nearEdge.y <= 2)
                    return float4(0, nearEdge.y, -1, nearEdge.y);
                if (farEdge.y <= 1 && nearEdge.x >= 2 && farEdge.x <= _VideoSize.x * 0.25 &&
                    farEdge.x - nearEdge.x <= 2)
                    return float4(nearEdge.x, 0, -1, nearEdge.x);
            }
            return _Samples.x >= 90 ? full : margins;
        }
        ENDCG

        Pass
        {
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert_img
            #pragma fragment Scan
            ENDCG
        }

        Pass
        {
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert_img
            #pragma fragment Reduce
            ENDCG
        }

        Pass
        {
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert_img
            #pragma fragment Decide
            ENDCG
        }
    }
}
