// Shells: the bubble a blast covers. A unit sphere, drawn once for each shell there is (there are
// never more than a few).
Shader "Pit/Shell"
{
    SubShader
    {
        Tags { "Queue" = "Transparent+5" "RenderType" = "Transparent" }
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

            float4 _PitShellPosRadius;
            // a: opacity.
            float4 _PitShellColor;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float rim : TEXCOORD0;
            };

            v2f vert(float4 vertex : POSITION)
            {
                // A unit sphere: each vertex is its own normal.
                float3 n = vertex.xyz;
                float4 mv = mul(UNITY_MATRIX_V, float4(_PitShellPosRadius.xyz + n * _PitShellPosRadius.w, 1.0));
                float3 vn = normalize(mul((float3x3)UNITY_MATRIX_V, n));
                v2f o;
                // Nearly clear face-on, bright at the rim.
                o.rim = 1.0 - abs(dot(vn, normalize(-mv.xyz)));
                o.pos = mul(UNITY_MATRIX_P, mv);
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                return float4(_PitShellColor.rgb, _PitShellColor.a * (0.12 + 0.88 * i.rim * i.rim * i.rim));
            }
            ENDCG
        }
    }
}
