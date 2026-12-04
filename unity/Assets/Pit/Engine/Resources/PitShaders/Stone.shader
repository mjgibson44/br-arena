// What is built on the ground: towers, decks, walls and ramps, all in one mesh (see
// StructureMesh.cs). Lit as the sand is, by the low sun and the sky, and by whatever shots pass;
// laid in courses, so that there is something to judge size and speed by; and hazed with distance
// as the ground is. Trim in a team's colour gives off a little light of its own.
Shader "Pit/Stone"
{
    SubShader
    {
        Tags { "Queue" = "Geometry" "RenderType" = "Opaque" }
        Pass
        {
            Cull Off
            ZWrite On
            ZTest Less

            CGPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            #include "PitFrame.cginc"

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 world : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float2 uv : TEXCOORD2;
                float4 tint : TEXCOORD3;
                float4 haze : TEXCOORD4;
            };

            v2f vert(float4 vertex : POSITION, float3 normal : NORMAL, float2 uv : TEXCOORD0, float4 tint : TEXCOORD1)
            {
                float3 wp = vertex.xyz;
                v2f o;
                o.world = wp;
                o.normal = normal;
                o.uv = uv;
                o.tint = tint;
                float3 toVert = wp - _PitCamPos.xyz;
                float s = dot(toVert.xz, _PitClip.zw) / max(length(toVert.xz), 1e-4) * 0.5 + 0.5;
                o.haze = float4(lerp(_PitFogCool.xyz, _PitFogWarm.xyz, s * s), PitHaze(length(toVert)));
                o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1.0));
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float3 n = normalize(i.normal);
                // How many metres of the face one pixel covers, taken before anything is cut into courses.
                float px = max(length(fwidth(i.uv)), 1e-4);

                // Courses: long blocks on a wall, each row half a block along from the one below;
                // square slabs on anything walked on.
                bool level = abs(n.y) > 0.5;
                float2 size = level ? float2(4.5, 4.5) : float2(4.2, 2.1);
                float2 q = i.uv / size;
                float row = floor(q.y);
                if (!level) q.x += 0.5 * PitMod(row, 2.0);
                float2 cell = floor(q);
                float2 f = frac(q);
                float2 edge = min(f, 1.0 - f) * size;
                // A joint a hand wide, no finer than a pixel: further off than that it fades instead.
                float joint = (1.0 - smoothstep(0.05, 0.05 + px * 1.2, min(edge.x, edge.y))) * saturate(0.07 / px);
                // No two blocks quite the same.
                float h = frac(sin(dot(cell, float2(12.9898, 78.233))) * 43758.5453);
                float plain = 1.0 - saturate(i.tint.a * 4.0);
                float3 c = i.tint.rgb * (1.0 + (h - 0.5) * 0.2 * plain) * (1.0 - 0.34 * joint);

                // (Stone takes less of the evening's red than the sand does: it is grey in any
                // light, and that is what tells it from the dune behind it.)
                float sunGrey = dot(_PitSunColor.xyz, float3(0.3, 0.5, 0.2));
                float3 sun = lerp(_PitSunColor.xyz, float3(sunGrey, sunGrey, sunGrey), 0.6);
                float3 light = sun * max(dot(n, _PitSunDir.xyz), 0.0) + _PitSkyColor.xyz * (0.55 + 0.45 * n.y) + _PitAmbient.xyz;
                // What the sunlit sand throws back up at it: without this the side away from the
                // sun is a hole in the picture.
                light += _PitSunColor.xyz * float3(0.16, 0.11, 0.11) * (1.0 - 0.6 * max(n.y, 0.0));
                c *= light;
                // Its own light, if it has any.
                c += i.tint.rgb * i.tint.a;

                // Shots and orbs light it as they pass, as they do the sand.
                float3 l = float3(0.0, 0.0, 0.0);
                int lightCount = (int)_PitFogCool.w;
                for (int a = 0; a < PIT_DLIGHTS; a++)
                {
                    if (a >= lightCount) break;
                    float3 d = _PitDlPos[a].xyz - i.world;
                    float dl = length(d);
                    float reach = max(0.0, 1.0 - dl / _PitDlPos[a].w);
                    float ndl = max(dot(n, d / max(dl, 0.001)), 0.0) * 0.7 + 0.3;
                    l += _PitDlColor[a].rgb * (reach * reach * ndl);
                }
                c += l * 0.85 * i.tint.rgb;
                float m = max(c.r, max(c.g, c.b));
                if (m > 1.0) c = lerp(c / m, float3(1.0, 1.0, 1.0), min((m - 1.0) * 0.4, 0.7));

                return float4(lerp(c, i.haze.rgb, i.haze.a), 1.0);
            }
            ENDCG
        }
    }
}
