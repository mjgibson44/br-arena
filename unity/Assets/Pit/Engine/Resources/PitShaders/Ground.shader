// The ground. Everything that changes slowly across it is worked out per vertex (the haze, and how
// close the ripples are), leaving the per-pixel work as one texture lookup, a little lighting
// arithmetic, and whichever dynamic lights happen to be on.
//
// All of the shading comes from one texture laid over the whole terrain, so it is the same whatever
// level of detail the geometry underneath is at, and a shadow's edge is a smooth line rather than a
// row of triangle teeth.
Shader "Pit/Ground"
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

            // rg: the normal's x and z; b: how much of the sun gets here; a: how much of a beacon's light.
            sampler2D _PitLightTex;
            // The colour of the nearest beacon, coarsely.
            sampler2D _PitPoolTex;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 world : TEXCOORD0;
                float4 haze : TEXCOORD1;
                // x: 1 close by, 0 from 75 metres; y: how far off; z: how far from the middle of the map.
                float3 misc : TEXCOORD2;
            };

            v2f vert(float4 vertex : POSITION)
            {
                // The vertex holds its offset from the mesh's centre in x and z, and in y how far a
                // skirt vertex hangs below the surface (0 for the surface itself).
                float3 p = vertex.xyz;
                float2 xz = p.xz + _PitClip.xy;
                // Beyond the edge of what is left of the ground, it has sunk: the same smooth step down as the
                // simulation's, so what is drawn is what is stood on.
                float k = saturate((length(xz) - _PitCollapse.x) * _PitCollapse.y);
                float h = PitSampleHeight(xz) - _PitCollapse.z * k * k * (3.0 - 2.0 * k);
                float3 wp = float3(xz.x, h - p.y, xz.y);

                v2f o;
                o.world = wp;
                // Haze towards the horizon, warm on the sunward side.
                float3 toVert = wp - _PitCamPos.xyz;
                float dist = length(toVert);
                float s = dot(toVert.xz, _PitClip.zw) / max(length(toVert.xz), 1e-4) * 0.5 + 0.5;
                o.haze = float4(lerp(_PitFogCool.xyz, _PitFogWarm.xyz, s * s), PitHaze(dist));
                o.misc = float3(max(1.0 - dist / 75.0, 0.0), dist, length(wp.xz));
                o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1.0));
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float closeBy = i.misc.x;
                float dist = i.misc.y;
                float2 uv = i.world.xz * _PitAmbient.w + _PitFogWarm.w;
                // (Taken before anything branches, so the lookup below is sound whichever way it goes.)
                float2 uvDx = ddx(uv);
                float2 uvDy = ddy(uv);

                // Battle royale: how far past the edge of the ground this is (hugely negative when there is no edge).
                float past = i.misc.z - _PitCollapse.x;
                if (past * _PitCollapse.y > 0.3)
                {
                    // Well down into what has fallen: dark, with faint bands across the face of it to fall past,
                    // and the glow of the break dying away from the lip.
                    float3 deep = PIT_ABYSS * (0.82 + 0.18 * sin(i.world.y * 0.55));
                    if (past < 90.0) deep += PIT_EDGE_GLOW * (0.64 * exp(-past / (12.9 + dist * 0.0135)));
                    return float4(lerp(deep, i.haze.rgb, i.haze.a), 1.0);
                }

                float4 baked = tex2Dgrad(_PitLightTex, uv, uvDx, uvDy);
                float2 nxz = baked.rg * 2.0 - 1.0;
                float3 n = float3(nxz.x, sqrt(max(1.0 - dot(nxz, nxz), 0.0)), nxz.y);

                // Low sun with its baked soft shadow, sky light from above, a little from everywhere.
                float3 light = _PitSunColor.xyz * (baked.b * max(dot(n, _PitSunDir.xyz), 0.0)) + _PitSkyColor.xyz * (0.55 + 0.45 * n.y) + _PitAmbient.xyz;
                // Beacons throw a pool of their own colour on the sand around them.
                if (baked.a > 0.004) light += tex2Dlod(_PitPoolTex, float4(uv, 0.0, 0.0)).rgb * baked.a;
                // Sand: one colour, drifting very slightly lighter on crests and darker on steep faces.
                float3 c = lerp(PIT_SAND_DARK, PIT_SAND_LIGHT, saturate(0.5 + (n.y - 0.92) * 4.0)) * light;

                // Wind ripples: barely there, and only close by. Without something on the sand to slide past,
                // there is no sense of how fast you are going.
                if (closeBy > 0.0)
                {
                    float2 p = i.world.xz;
                    float r = sin(dot(p, float2(1.9, 1.1)) + sin(dot(p, float2(-0.16, 0.27))) * 1.7);
                    c *= 1.0 + r * 0.04 * closeBy * closeBy;
                }

                // The break itself. Nearly every pixel is nowhere near it and leaves by the first test.
                float3 l = float3(0.0, 0.0, 0.0);
                if (_PitCollapse.x < 1.0e8)
                {
                    // Lines keep some width on screen however far off they are.
                    float w = 1.3 + dist * 0.0045;
                    if (past > -3.0 * w)
                    {
                        if (past > 0.0)
                        {
                            // Just over the lip: the sand darkening into the drop, under the glow.
                            c = lerp(c, PIT_ABYSS, smoothstep(0.0, 0.3, past * _PitCollapse.y)) * (0.82 + 0.18 * sin(i.world.y * 0.55));
                            l += PIT_EDGE_GLOW * (0.75 * exp(-past / (9.0 + w * 3.0)));
                        }
                        if (past < 3.0 * w)
                        {
                            float e = past / w;
                            l += PIT_EDGE_GLOW * (1.7 * exp(-e * e));
                        }
                    }
                }

                // Dynamic lights: shots and orbs light the sand as they pass.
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
                int ringCount = (int)_PitSkyMid.w;
                for (int b = 0; b < PIT_RINGS; b++)
                {
                    if (b >= ringCount) break;
                    float dr = (distance(i.world, _PitRingPos[b].xyz) - _PitRingPos[b].w) / _PitRingCol[b].w;
                    l += _PitRingCol[b].rgb * exp(-dr * dr);
                }
                c += l * 0.85;
                float m = max(c.r, max(c.g, c.b));
                if (m > 1.0) c = lerp(c / m, float3(1.0, 1.0, 1.0), min((m - 1.0) * 0.4, 0.7));

                return float4(lerp(c, i.haze.rgb, i.haze.a), 1.0);
            }
            ENDCG
        }
    }
}
