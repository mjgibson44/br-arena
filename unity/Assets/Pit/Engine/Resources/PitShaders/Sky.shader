// Dusk over the desert: a plain gradient, warm where the sun has just gone down and cool opposite,
// with a few stars overhead. The horizon colours are the same ones the terrain hazes towards, so
// sand and sky meet without a seam.
//
// One triangle over the whole screen, on the far plane and drawn after the ground: only the pixels
// where sky shows are shaded.
Shader "Pit/Sky"
{
    SubShader
    {
        Tags { "Queue" = "Geometry+10" "RenderType" = "Opaque" }
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest LEqual

            CGPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            #include "PitFrame.cginc"

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 dir : TEXCOORD0;
            };

            v2f vert(uint vid : SV_VertexID)
            {
                // (-1,-1) (3,-1) (-1,3): a triangle that covers the screen.
                float2 p = float2(float((vid << 1) & 2), float(vid & 2)) * 2.0 - 1.0;
                v2f o;
                o.dir = _PitCamFwd.xyz + _PitCamRight.xyz * (p.x * _PitCamRight.w) + _PitCamUp.xyz * (p.y * _PitCamUp.w);
                // Placed in the world, some way ahead, so that it lands where it should whichever way up
                // this machine draws.
                o.pos = mul(UNITY_MATRIX_VP, float4(_PitCamPos.xyz + o.dir * (_PitCollapse.w * 0.5), 1.0));
                // And then pushed back to exactly as far as anything can be: behind all there is, and
                // not a hair beyond it. (Worked out as a distance instead, it comes out a hair either
                // side, and half the time the whole sky is cut off.)
            #if defined(UNITY_REVERSED_Z)
                o.pos.z = 0.0;
            #else
                o.pos.z = o.pos.w;
            #endif
                return o;
            }

            float skyHash(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float4 frag(v2f i) : SV_Target
            {
                float3 d = normalize(i.dir);
                float h = d.y;
                float s = dot(normalize(d.xz + float2(1e-5, 1e-5)), _PitClip.zw) * 0.5 + 0.5;
                float3 horizon = lerp(_PitFogCool.xyz, _PitFogWarm.xyz, s * s);

                float up = saturate(h);
                float3 col = lerp(horizon, _PitSkyMid.xyz, smoothstep(0.0, 0.3, up));
                col = lerp(col, _PitSkyZenith.xyz, smoothstep(0.18, 0.85, up));

                // No sun in the sky: only the warmth of the dusk on the side the light comes from.
                float sd = max(dot(d, _PitSunDir.xyz), 0.0);
                float sd2 = sd * sd;
                col += float3(1.0, 0.5, 0.22) * (sd2 * sd2 * sd2 * 0.22);

                // A scattering of stars high up.
                if (h > 0.12)
                {
                    float2 g = d.xz / (h + 0.35) * 46.0;
                    float2 cell = floor(g);
                    float r = skyHash(cell);
                    if (r > 0.965)
                    {
                        float2 c = frac(g) - 0.5 - (float2(skyHash(cell + 3.1), skyHash(cell + 7.7)) - 0.5) * 0.6;
                        float star = (1.0 - smoothstep(0.0, 0.09, length(c))) * (r - 0.965) * 28.0;
                        col += float3(0.85, 0.9, 1.0) * star * smoothstep(0.12, 0.5, h);
                    }
                }

                // Below the horizon there is only haze.
                col = lerp(col, horizon * 0.92, 1.0 - smoothstep(-0.12, 0.0, h));
                return float4(col, 1.0);
            }
            ENDCG
        }
    }
}
