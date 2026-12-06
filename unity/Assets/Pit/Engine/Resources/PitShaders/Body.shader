// Bodies: the solids the bots are (see BodyShapes.cs). One draw for each, told where it is, how big,
// which way round and what colour.
//
// It is a light, so no face of it is ever dark; but the low sun picks out one side of it and the
// sky the top, which is what lets the eye read it as solid. Each face pales towards its middle,
// white-hot at heart as the flat shapes were, and its edges are drawn bright, so that the shape
// is plain from a long way off.
//
// As it loses health it cracks, all over alike (each body its own web of cracks, the same each
// time). They are faint and fine to begin with, and darken and widen steadily the whole way down
// to no health at all; past half, finer cracks come in between them the same way, and the light
// inside begins to burn through the deepest.
// They are fixed to the body and turn with it, and heal away as its health comes back.
Shader "Pit/Body"
{
    SubShader
    {
        Tags { "Queue" = "Geometry" "RenderType" = "Opaque" }
        Pass
        {
            // (Both sides: every one of these is closed and has no dents, so the depth test alone
            // leaves just the faces towards the eye, whichever way round the triangles go.)
            Cull Off
            ZWrite On
            ZTest Less

            CGPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            #include "PitFrame.cginc"

            // xyz: its middle; w: how far its corners are from that.
            float4 _PitBodyPosReach;
            // Which way round it is: a quaternion.
            float4 _PitBodyTurn;
            // rgb: its colour; a: how much of it the haze leaves.
            float4 _PitBodyColor;
            // x: how white a hit has just turned it; y: how much of its health it has lost (0...1);
            // z: how many of a ball's radius one unit of it is; w: which cracks it gets.
            float4 _PitBodyFlash;

            // How much of a face, from its edge in, is the bright line along that edge.
            static const float PIT_BODY_EDGE = 0.085;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 world : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float rim : TEXCOORD2;
                float4 haze : TEXCOORD3;
                // Where on it this is, in its own frame (so that the cracks turn with it), in a ball's radii.
                float3 local : TEXCOORD4;
            };

            float3 Turned(float3 v)
            {
                float4 q = _PitBodyTurn;
                return v + 2.0 * cross(q.xyz, cross(q.xyz, v) + q.w * v);
            }

            float3 Hash3(float3 p)
            {
                p = frac(p * float3(0.1031, 0.1030, 0.0973));
                p += dot(p, p.yxz + 33.33);
                return frac((p.xxy + p.yxx) * p.zyx);
            }

            float Hash1(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.zyx + 31.32);
                return frac((p.x + p.y) * p.z);
            }

            // How far `x` is from the nearest wall between cells of a broken lattice, and which two
            // cells that wall lies between (the cracks are where those walls meet the surface).
            float CellWall(float3 x, out float3 a, out float3 b)
            {
                float3 p = floor(x);
                float3 f = x - p;
                float3 mr = 0;
                float3 mb = 0;
                float md = 8.0;
                [unroll] for (int k = -1; k <= 1; k++)
                [unroll] for (int j = -1; j <= 1; j++)
                [unroll] for (int i = -1; i <= 1; i++)
                {
                    float3 g = float3(i, j, k);
                    float3 r = g + 0.1 + 0.8 * Hash3(p + g) - f;
                    float d = dot(r, r);
                    if (d < md) { md = d; mr = r; mb = g; }
                }
                md = 8.0;
                float3 nb = mb;
                [unroll] for (int k2 = -1; k2 <= 1; k2++)
                [unroll] for (int j2 = -1; j2 <= 1; j2++)
                [unroll] for (int i2 = -1; i2 <= 1; i2++)
                {
                    float3 g = mb + float3(i2, j2, k2);
                    float3 r = g + 0.1 + 0.8 * Hash3(p + g) - f;
                    float3 to = r - mr;
                    if (dot(to, to) > 1e-5)
                    {
                        float d = dot(0.5 * (mr + r), normalize(to));
                        if (d < md) { md = d; nb = g; }
                    }
                }
                a = p + mb;
                b = p + nb;
                return md;
            }

            // How much of a crack is here (0...1), and in `core` how much of the heart of one, for
            // cracks `scale` to a ball's radius that come in as `damage` goes from `start` up: all
            // over it alike, darker and wider all the way to 1.
            float Cracks(float3 at, float scale, float damage, float start, float width, float seed, out float core)
            {
                float3 a;
                float3 b;
                float3 x = at * scale + seed;
                float wall = CellWall(x, a, b) / scale;
                // How far along it is, from nothing at `start` to everything with no health left: it
                // never stops short, so that every bit of health lost shows. (Some pieces of wall are
                // a little ahead of the others, by chance.)
                float along = saturate((damage - start) / (1.0 - start));
                float strength = pow(along, 0.7 + 0.3 * Hash1(a + b + seed));
                float w = width * (0.3 + 0.7 * along * sqrt(along));
                float aa = max(fwidth(wall), 1e-5);
                float seam = (1.0 - smoothstep(w - aa, w + aa, wall)) * saturate(w / aa);
                core = (1.0 - smoothstep(w * 0.22 - aa, w * 0.22 + aa, wall)) * saturate(w * 0.22 / aa) * strength;
                return seam * strength;
            }

            v2f vert(float4 vertex : POSITION, float3 normal : NORMAL, float2 uv : TEXCOORD0)
            {
                float3 wp = _PitBodyPosReach.xyz + Turned(vertex.xyz) * _PitBodyPosReach.w;
                v2f o;
                o.world = wp;
                o.normal = Turned(normal);
                // 0 in the middle of a face, 1 on its edge.
                o.rim = uv.x;
                o.local = vertex.xyz * _PitBodyFlash.z;
                // The haze it fades into: the ground's, warm on the sunward side.
                float3 toBody = _PitBodyPosReach.xyz - _PitCamPos.xyz;
                float s = dot(toBody.xz, _PitClip.zw) / max(length(toBody.xz), 1e-4) * 0.5 + 0.5;
                o.haze = float4(lerp(_PitFogCool.xyz, _PitFogWarm.xyz, s * s), 1.0 - _PitBodyColor.a);
                o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1.0));
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float3 n = normalize(i.normal);
                float3 toEye = normalize(_PitCamPos.xyz - i.world);
                float facing = saturate(dot(n, toEye));
                float3 c = _PitBodyColor.rgb;
                float3 white = float3(1.0, 1.0, 1.0);

                float sun = saturate(dot(n, _PitSunDir.xyz));
                float lit = 0.54 + 0.31 * sun + 0.15 * (0.5 + 0.5 * n.y);
                float3 col = c * lit;

                // White-hot at heart, and the more so the more squarely the face is seen.
                // (Squared, so that it dies away smoothly towards the edges, with no crease where the
                // triangles of a face meet.)
                float inward = 1.0 - i.rim;
                float heart = inward * inward * facing * facing;
                col = lerp(col, white, 0.5 * heart);

                // The edges, no finer than a pixel: further off than that they fade instead.
                float w = max(fwidth(i.rim), 1e-5);
                float edge = smoothstep(1.0 - PIT_BODY_EDGE - w, 1.0 - PIT_BODY_EDGE + w, i.rim) * saturate(PIT_BODY_EDGE / w);
                col = lerp(col, lerp(c, white, 0.7), edge * 0.9);

                // Cracks, for health lost: dark, and white-hot down the middle of the deepest.
                float damage = _PitBodyFlash.y;
                if (damage > 0.0)
                {
                    float seed = _PitBodyFlash.w;
                    float core;
                    float fineCore;
                    float big = Cracks(i.local, 2.3, damage, 0.0, 0.045, seed * 7.3, core);
                    float fine = Cracks(i.local, 5.2, damage, 0.5, 0.022, seed * 3.1 + 17.0, fineCore);
                    // (These come in more slowly still.)
                    float late = saturate((damage - 0.5) / 0.5);
                    fine *= 0.85 * late;
                    fineCore *= late;
                    float crack = max(big, fine);
                    col = lerp(col, c * 0.12, crack * 0.92);
                    float burn = saturate((damage - 0.6) / 0.4);
                    col = lerp(col, lerp(c, white, 0.6), max(core, fineCore * 0.5) * burn * 0.8);
                }

                col = lerp(col, white, _PitBodyFlash.x);
                return float4(lerp(col, i.haze.rgb, i.haze.a), 1.0);
            }
            ENDCG
        }
    }
}
