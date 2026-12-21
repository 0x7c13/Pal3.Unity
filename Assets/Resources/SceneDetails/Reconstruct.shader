// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

Shader "Hidden/Pal3/Reconstruct"
{
    Properties
    {
        _MainTex ("Paint", 2D) = "white" {}
        _Brush ("Shared material grain", 2D) = "gray" {}
        _Regions ("Atlas regions", 2D) = "black" {}
    }
    SubShader
    {
        Cull Off
        ZWrite Off
        ZTest Always
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert_img
            #pragma fragment Reconstruct
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            sampler2D _Brush;
            sampler2D _Regions;
            float4 _MainTex_TexelSize;

            #include "SurfaceLibrary.hlsl"

            float Value(float2 uv)
            {
                return dot(tex2Dlod(_MainTex, float4(uv, 0, 0)).rgb, float3(.23, .66, .11));
            }

            float Control(float2 cell)
            {
                return floor(tex2Dlod(_Regions, float4((cell + .5) / float2(32, 74), 0, 0)).r * 255 + .5);
            }

            float Region(float2 uv)
            {
                float2 cell = clamp(floor(uv * 16), 0, 15);
                return Control(float2(cell.x + 16 * fmod(cell.y, 2), floor(cell.y * .5)));
            }

            // One subpixel valley per eight-unit strip. The upper three bits
            // encode support and the lower five locate the joint within its cell.
            float2 Track(float2 pos, float row, float plane)
            {
                float col = floor(pos.x);
                float side = frac(pos.x) < .5 ? -1 : 1;
                float y = clamp(row, 0, 31) + plane;
                float a = Control(float2(col, y));
                float b = Control(float2(clamp(col + side, 0, 31), y));
                float2 qa = float2((frac(pos.x) - frac(a / 32)) * 8 - .125, floor(a / 32) / 7);
                float2 qb = float2((frac(pos.x) - side - frac(b / 32)) * 8 - .125, floor(b / 32) / 7);
                if (col + side < 0 || col + side >= 32)
                {
                    qb.y = 0;
                }
                return qb.y > 0 && (qa.y == 0 || abs(qb.x) < abs(qa.x)) ? qb : qa;
            }

            float Stroke(float2 q, float role, float horizontal, float fleck)
            {
                float gap = q.x;
                float emphasis = q.y;
                if (role == 1)
                {
                    // A broad curved channel and a narrower overlapping lower lip.
                    float u = gap * lerp(.77, 1.12, horizontal);
                    float lip = exp2(-2.6 * (u - 1.15) * (u - 1.15));
                    float roll = exp2(-.54 * (u + 1.6) * (u + 1.6));
                    return emphasis * (.26 * lip + .105 * roll - .37 * exp2(-1.5 * u * u));
                }
                if (role == 4)
                {
                    // A recessed mortar bed with irregular and slightly chipped arrises.
                    float u = gap + .65 * fleck;
                    float edge = abs(u) - 1.28 - .4 * fleck;
                    return emphasis * ((.16 + .055 * sign(u)) * exp2(-3.7 * edge * edge) -
                        .32 * exp2(-1.65 * u * u));
                }
                if (role == 5)
                {
                    // Keep the inlay on opposite sides of the painted sash.
                    float rim = abs(gap) - 1.44;
                    return emphasis * (.155 * exp2(-4.3 * rim * rim) - .245 * exp2(-1.42 * gap * gap));
                }
                float edge = gap - 1.04;
                return emphasis * (.235 * exp2(-2.3 * edge * edge) - .34 * exp2(-2.85 * gap * gap));
            }

            float DrawJoint(float2 pos, float role, float horizontal, float fleck)
            {
                float plane = 8 + 32 * horizontal;
                float row = floor(pos.y - .5);
                float2 a = Track(pos, row, plane);
                float2 b = Track(pos, row + 1, plane);
                float weight = frac(pos.y - .5);
                // Keep staggered ends separate. Interpolate the centre only for
                // connected tracks, so slopes stay continuous without ghost lines.
                if (a.y * b.y > 0 && abs(a.x - b.x) < 2.4)
                {
                    return Stroke(lerp(a, b, weight), role, horizontal, fleck);
                }
                return lerp(Stroke(a, role, horizontal, fleck), Stroke(b, role, horizontal, fleck),
                    smoothstep(.04, .96, weight));
            }

            float4 Reconstruct(v2f_img input) : SV_Target
            {
                float2 uv = input.uv;
                float2 pixel = abs(_MainTex_TexelSize.xy);
                float2 dx = float2(pixel.x, 0);
                float2 dy = float2(0, pixel.y);
                float c = Value(uv);
                float a = Value(uv + 1.22 * dx - .93 * dy);
                float b = Value(uv - 1.22 * dx + .93 * dy);
                float legacy = clamp(c - .5 * (a + b), -.15, .15) + .304 * clamp(b - a, -.23, .23);
                float role = Region(uv);
                // Fade only at a change of material, never across a continuous run.
                float2 cell = frac(uv * 16) - .5;
                float2 across = sign(cell) / 16.0;
                float2 blend = smoothstep(.32, .5, abs(cell));
                float neighborX = Region(uv + float2(across.x, 0));
                float neighborY = Region(uv + float2(0, across.y));
                float boundary = max(role == neighborX ? 0 : blend.x, role == neighborY ? 0 : blend.y);
                float l = Value(uv - dx);
                float r = Value(uv + dx);
                float t = Value(uv - dy);
                float d = Value(uv + dy);
                float2 gradient = float2(r - l, d - t);
                float2 curve = c - .5 * float2(l + r, t + d);
                float local = max(max(l, r), max(t, d)) - min(min(l, r), min(t, d));
                float broad = c - .25 * (Value(uv - dx * 2.6) + Value(uv + dx * 2.6) +
                    Value(uv - dy * 2.6) + Value(uv + dy * 2.6));
                // Pin highlights to the source strokes. Suppress cross-island halos
                // near strong contrast and preserve the original lightmap separately.
                float support = (1 - smoothstep(.24, .49, local)) * smoothstep(.025, .16, c);
                float lift = clamp((curve.x + curve.y) * 1.24 + broad * .53, -.18, .16);
                float bevel = dot(gradient, float2(-.52, -.74)) / (.16 + local);
                float2 grid = pixel * 256;
                float2 s = uv * floor(3.0 / grid + .5);
                float4 pores = tex2Dlod(_Brush, float4(s, 0, 0)) - .5;
                float4 fine = tex2Dlod(_Brush, float4(s.yx + .32, 0, 0)) - .5;
                float grain = pores.g;
                float detail = 0;
                if (role == 1)
                {
                    // Ceramic crests, chipped lips and darker recessed overlaps.
                    float crest = clamp(1.4 * curve.x + .88 * curve.y, -.115, .105);
                    // Follow the painted lip along its tangent. Pull a narrow highlight
                    // out of soft painted ridges without imposing a regular tile pitch.
                    float2 normal = gradient * rsqrt(dot(gradient, gradient) + .00025);
                    float2 along = float2(normal.y, -normal.x) * pixel * 1.15;
                    float lip = .5 * (Value(uv + along) + Value(uv - along));
                    float2 acrossLip = pixel * normal * 1.7;
                    float arc = lip - .5 * (Value(uv + acrossLip) + Value(uv - acrossLip));
                    float soft = 1 - smoothstep(.085, .23, local);
                    detail = crest + .16 * bevel + pores.b * .35 + .08 * fine.a +
                        soft * clamp(1.8 * arc + .65 * (lip - c), -.086, .082);
                }
                else if (role == 2 || role == 3)
                {
                    float fibre = role == 2 ? pores.r : fine.r;
                    float ridge = role == 2 ? curve.y : curve.x;
                    detail = fibre * .64 + .12 * grain + clamp(ridge, -.085, .085) + .08 * bevel;
                }
                else if (role == 4)
                {
                    float seam = smoothstep(.014, .105, abs(broad));
                    detail = .55 * grain + .12 * fine.b + .16 * bevel * seam + .054 * sign(broad) * seam;
                }
                else if (role == 5)
                {
                    // Follow the rails of lattice windows without drawing a new grid.
                    float rail = abs(gradient.x) > abs(gradient.y) ? fine.r : pores.r;
                    detail = .25 * rail + .17 * bevel + .38 * lift;
                }
                else if (role == 6)
                {
                    float cut = saturate(local * 10);
                    detail = .21 * bevel * cut + .31 * lift + .13 * grain;
                }
                else
                {
                    detail = -.53 * lift;
                }
                float transition = (neighborX == 0 || neighborY == 0) ? 0 : .48 * lift;
                float relief = legacy + support * clamp(lerp(lift + detail, transition, boundary), -.29, .29);
                float amount = role == 0 ? legacy : relief;
                if (role >= 1 && role <= 5)
                {
                    float2 pos = uv * 32;
                    float upright = role == 2 ? 0 : DrawJoint(pos, role, 0, grain);
                    float level = role == 3 ? 0 : DrawJoint(pos.yx, role, 1, fine.g);
                    float track = upright + level;
                    // Cut only where the source agrees. Keep highlights off the
                    // bottom of a groove and shadows off a painted crest.
                    float agree = smoothstep(-.12, .015, sign(track) * broad);
                    float ink = track * (.62 + .65 * agree);
                    if (role == 1)
                    {
                        // Model the shoulders of a tile between adjacent grooves.
                        // Keep high frequency glaze streaks elongated down the slope.
                        float2 look = float2(pixel.x * 4.0, 0);
                        float2 course = float2(0, pixel.y * 3.2);
                        float roundness = c - .5 * (Value(uv - look) + Value(uv + look));
                        float overlap = c - .5 * (Value(uv - course) + Value(uv + course));
                        float glaze = tex2Dlod(_Brush, float4(uv.yx * float2(1, 2), 0, 0)).r - .5;
                        ink += clamp(.48 * roundness + .42 * overlap, -.073, .065) + .28 * glaze + .21 * fine.b;
                    }
                    else if (role == 2 || role == 3)
                    {
                        // Alternate long latewood fibres with softer growth bands.
                        float2 board = role == 2 ? uv : uv.yx;
                        float band = role == 2 ? pores.r : fine.r;
                        float slow = tex2Dlod(_Brush, float4(board, 0, 0)).r - .5;
                        float warp = .23 * sin(board.x * 27 + board.y * 15) + .66 * slow;
                        float thread = cos(6.283185 * (board.y * 86 + warp + .26 * band));
                        float ring = pow(saturate(.5 + .5 * thread), 5);
                        ink += (.094 * (.25 - ring) + .32 * band + .29 * slow) *
                            smoothstep(.008, .055, local + abs(broad));
                    }
                    else if (role == 4)
                    {
                        // A broken stone face, with finer grains visible at the lip.
                        float tooth = tex2Dlod(_Brush, float4(uv * 1.95 + .12, 0, 0)).g - .5;
                        float rough = .31 * fine.g + .32 * tooth + .16 * grain;
                        ink += rough * (.35 + .65 * smoothstep(.006, .064, local)) +
                            clamp(.55 * broad, -.055, .048);
                    }
                    else
                    {
                        // Trace non-rectangular window bars along their local normal.
                        // Opposed samples locate the lit shoulder and the inset edge.
                        float2 normal = gradient * rsqrt(dot(gradient, gradient) + .0001);
                        float2 along = float2(-normal.y, normal.x) * pixel * 1.25;
                        float core = .5 * c + .25 * (Value(uv + along) + Value(uv - along));
                        float low = Value(uv - normal * pixel * 2.2);
                        float high = Value(uv + normal * pixel * 2.2);
                        float rail = (core - .5 * (low + high)) / (.045 + abs(high - low));
                        float chamfer = exp2(-27 * rail * rail) * dot(normal, float2(-.58,-.81));
                        float cut = smoothstep(.048, .168, high - low);
                        // Only the narrow bar transition needs a bevel. In the
                        // centre of a pane, a constant fill avoids halo rings.
                        float pane = smoothstep(.1, .54, rail);
                        ink *= .73;
                        ink += .064 * pane * smoothstep(.18, .38, core);
                        ink += cut * (.15 * chamfer + .11 * clamp(rail * 3, -1, 1));
                    }
                    float keep = (1 - boundary) * smoothstep(.018, .11, c) * (1 - smoothstep(.39, .68, local));
                    // Reserve headroom for the hand-painted grain and room lighting.
                    // A smooth shoulder avoids flattened, banded ridges at the cap.
                    float total = amount + ink;
                    float peak = max(abs(total) - .147, 0);
                    float softened = min(abs(total), .147) + .17 * peak / (.17 + peak);
                    amount = lerp(amount, sign(total) * softened, keep);
                }
                if (_Paint > .5)
                {
                    float4 source = tex2Dlod(_MainTex, float4(uv, 0, 0));
                    float3 base = source.rgb * (1 + clamp(.92 * amount, -.34, .32));
                    return float4(Redraw(uv, base), source.a);
                }
                return float4(saturate(128.0 / 255.0 + amount / 1.18), 0, 0, 1);
            }
            ENDHLSL
        }
    }
}
