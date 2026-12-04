// Beacons: pillars of light round the rim. Purely additive and all in one mesh, so they cost almost
// nothing.
Shader "Pit/Beacon"
{
    SubShader
    {
        Tags { "Queue" = "Transparent+1" "RenderType" = "Transparent" }
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest Less
            Blend SrcAlpha One, Zero One

            CGPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            #include "PitFrame.cginc"

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 color : TEXCOORD0;
                // xy: which way the surface faces, horizontally; z: 0 at the foot, 1 at the top.
                float3 shape : TEXCOORD1;
                float3 view : TEXCOORD2;
            };

            // uv0: (0 at the foot and 1 at the top, the way the surface faces in x, and in z); uv1: the colour.
            v2f vert(float4 vertex : POSITION, float4 uv0 : TEXCOORD0, float4 uv1 : TEXCOORD1)
            {
                float3 wp = vertex.xyz;
                v2f o;
                o.shape = float3(uv0.y, uv0.z, uv0.x);
                // A pillar goes out when the ground it stands on goes.
                o.color = uv1.rgb * (1.0 - smoothstep(_PitCollapse.x - 6.0, _PitCollapse.x + 6.0, length(wp.xz)));
                o.view = _PitCamPos.xyz - wp;
                o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1.0));
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                // Brightest down the middle and fading to nothing at the edges, so a pillar reads as a soft
                // column of light rather than a solid tube.
                float facing = max(dot(normalize(i.shape.xy), normalize(i.view.xz + float2(1e-5, 1e-5))), 0.0);
                // Bright where it meets the sand, thinning out with height.
                float up = i.shape.z;
                float lift = max(1.0 - up, 0.0);
                float height = lift * sqrt(lift) * (0.55 + 0.45 * exp(-up * 25.0));
                // From far away it is a beacon; standing next to it, it must not white out the view.
                float close = lerp(0.22, 1.0, smoothstep(40.0, 320.0, length(i.view.xz)));
                return float4(i.color * (facing * facing * height * close), 1.0);
            }
            ENDCG
        }
    }
}
