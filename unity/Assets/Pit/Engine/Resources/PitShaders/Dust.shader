// Dust hanging in the air. The field is a fixed set of points wrapped around the camera entirely in
// the vertex shader, so it costs one tiny draw call and no per-frame work. Each mote is a line: its
// head, and a tail smeared back by our own motion.
Shader "Pit/Dust"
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

            struct v2f
            {
                float4 pos : SV_POSITION;
                float alpha : TEXCOORD0;
            };

            // The vertex is where in the box the mote is (0...1 each way); the texture coordinate's x is 0
            // for the head and 1 for the tail.
            v2f vert(float4 vertex : POSITION, float2 uv : TEXCOORD0)
            {
                float tail = uv.x;
                float box = _PitSkyZenith.w;
                // Wrap each mote into a box centred on the camera.
                float3 p = (frac(vertex.xyz - _PitDustOffset.xyz) - 0.5) * box;
                float d = length(p);
                v2f o;
                // Fade out towards the edge of the box (so wrapping is never seen) and right at the lens.
                o.alpha = (1.0 - smoothstep(box * 0.3, box * 0.5, d)) * smoothstep(1.0, 5.0, d) * (1.0 - tail * 0.9);
                o.pos = mul(UNITY_MATRIX_VP, float4(_PitCamPos.xyz + p - _PitDustStreak.xyz * tail, 1.0));
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                return float4(1.0, 0.86, 0.7, i.alpha * _PitDustOffset.w);
            }
            ENDCG
        }
    }
}
