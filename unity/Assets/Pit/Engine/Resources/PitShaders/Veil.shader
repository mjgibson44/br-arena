// The veil over the break (battle royale): lit dust standing over the edge of what is left of the
// ground. One strip round the whole edge, a unit circle whose vertices find the ground for themselves.
Shader "Pit/Veil"
{
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" }
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest Less
            // Light added to what is there; what is on screen stays opaque.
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
                // x: 0 at the foot, 1 at the top; y: how thick; z: phase; w: fade with distance.
                float4 veil : TEXCOORD0;
            };

            // The vertex is on a unit circle (x, z), with y 0 at the foot and 1 at the top; the texture
            // coordinate's x is the angle round.
            v2f vert(float4 vertex : POSITION, float2 uv : TEXCOORD0)
            {
                float2 xz = vertex.xz * _PitCollapse.x;
                float3 wp = float3(xz.x, PitSampleHeight(xz) - 4.0 + vertex.y * PIT_VEIL_HEIGHT, xz.y);
                // Thicker here, thinner there along the break (in metres round it), and drifting upwards.
                float along = uv.x * _PitCollapse.x;
                v2f o;
                o.veil.x = vertex.y;
                o.veil.y = 0.4 * sin(along * 0.19 + sin(along * 0.043) * 4.0);
                o.veil.z = along * 0.07 - _PitCamPos.w * 1.2;
                o.veil.w = 0.5 * (1.0 - PitHaze(distance(wp, _PitCamPos.xyz)));
                o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1.0));
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float up = i.veil.x;
                float body = (1.0 - up) * (1.0 - up);
                return float4(PIT_EDGE_GLOW * (body * i.veil.w * (0.6 + i.veil.y * sin(up * 6.0 + i.veil.z))), 1.0);
            }
            ENDCG
        }
    }
}
