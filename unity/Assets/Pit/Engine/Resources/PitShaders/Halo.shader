// Halos: the two soft glows round one body, a wide one and a close one. Twelve vertices, with no
// mesh. Drawn just before the body they belong to, which then covers the middle of them: the glow
// is seen round a body, not across the front of it.
Shader "Pit/Halo"
{
    SubShader
    {
        Tags { "Queue" = "Transparent+3" "RenderType" = "Transparent" }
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

            // xyz: the middle of the body.
            float4 _PitHaloPos;
            float4 _PitHaloColor;
            // x, y: the size and strength of the wide glow; z, w: of the close one.
            float4 _PitHaloGlow;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                nointerpolation float strength : TEXCOORD1;
            };

            v2f vert(uint vid : SV_VertexID)
            {
                float2 corner = PitCorner(vid);
                float2 glow = vid < 6 ? _PitHaloGlow.xy : _PitHaloGlow.zw;
                // Always facing the eye.
                float4 mv = mul(UNITY_MATRIX_V, float4(_PitHaloPos.xyz, 1.0));
                mv.xy += corner * glow.x;
                v2f o;
                o.pos = mul(UNITY_MATRIX_P, mv);
                o.uv = corner * 2.0;
                o.strength = glow.y;
                return o;
            }

            // (The sprite shader's glow: fading smoothly from its centre to nothing at its edge.)
            float4 frag(v2f i) : SV_Target
            {
                float a = 1.0 - smoothstep(0.0, 1.0, length(i.uv));
                return float4(_PitHaloColor.rgb, i.strength * a * a);
            }
            ENDCG
        }
    }
}
