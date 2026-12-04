// Bodies: the solids the bots are (see BodyShapes.cs). One draw for each, told where it is, how big,
// which way round and what colour.
//
// It is a light, so no face of it is ever dark; but the low sun picks out one side of it and the
// sky the top, which is what lets the eye read it as solid. Each face pales towards its middle,
// white-hot at heart as the flat shapes were, and its edges are drawn bright, so that the shape
// is plain from a long way off.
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
            // x: how white a hit has just turned it.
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
            };

            float3 Turned(float3 v)
            {
                float4 q = _PitBodyTurn;
                return v + 2.0 * cross(q.xyz, cross(q.xyz, v) + q.w * v);
            }

            v2f vert(float4 vertex : POSITION, float3 normal : NORMAL, float2 uv : TEXCOORD0)
            {
                float3 wp = _PitBodyPosReach.xyz + Turned(vertex.xyz) * _PitBodyPosReach.w;
                v2f o;
                o.world = wp;
                o.normal = Turned(normal);
                // 0 in the middle of a face, 1 on its edge.
                o.rim = uv.x;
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

                col = lerp(col, white, _PitBodyFlash.x);
                return float4(lerp(col, i.haze.rgb, i.haze.a), 1.0);
            }
            ENDCG
        }
    }
}
