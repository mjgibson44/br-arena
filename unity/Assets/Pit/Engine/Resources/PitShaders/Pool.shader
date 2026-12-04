// Pools of light on the sand under each orb, drawn a hair above it. Six vertices a pool, with no
// mesh: each finds its pool and its corner from its own number.
Shader "Pit/Pool"
{
    SubShader
    {
        Tags { "Queue" = "Transparent+2" "RenderType" = "Transparent" }
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest Less
            Offset -2, -4
            Blend SrcAlpha One, Zero One

            CGPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            #include "PitFrame.cginc"

            struct PoolInstance
            {
                float4 posSize;
                float4 normal;
                float4 color;
            };
            StructuredBuffer<PoolInstance> _PitPools;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                nointerpolation float3 color : TEXCOORD1;
            };

            v2f vert(uint vid : SV_VertexID)
            {
                float2 corner = PitCorner(vid);
                PoolInstance p = _PitPools[vid / 6];
                // Lying flat on the slope.
                float3 n = p.normal.xyz;
                float3 t = normalize(cross(abs(n.y) < 0.99 ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0), n));
                float3 b = cross(n, t);
                float3 wp = p.posSize.xyz + (t * corner.x + b * corner.y) * p.posSize.w;
                v2f o;
                o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1.0));
                o.uv = corner * 2.0;
                o.color = p.color.rgb;
                return o;
            }

            // A soft round glow: white-hot in the middle, most of it gone by half way out.
            float softGlow(float d)
            {
                if (d < 0.15) return lerp(1.0, 0.85, d / 0.15);
                if (d < 0.45) return lerp(0.85, 0.22, (d - 0.15) / 0.3);
                if (d < 1.0) return lerp(0.22, 0.0, (d - 0.45) / 0.55);
                return 0.0;
            }

            float4 frag(v2f i) : SV_Target
            {
                return float4(i.color, softGlow(length(i.uv)));
            }
            ENDCG
        }
    }
}
