// Sprites: everything that is simply "a light", and the bodies of the orbs. Six vertices a sprite,
// with no mesh: each finds its sprite and its corner from its own number.
//
// One shader, blended two ways (see PitRenderer.cs): added to what is there for the glows, drawn
// over it for the bodies, so that each keeps its colour whatever is behind it.
//
// Four shapes, told apart by the alpha they are asked for with. A glow fades smoothly from its
// centre to nothing at its edge. A disc (alpha above 1) is solid nearly to its edge: a ball of light
// with a definite size, white-hot in the middle and its own colour towards the rim. A ring (above 3)
// is a thin band. A polygon (above 10, which also says which) is a disc with corners.
Shader "Pit/Sprite"
{
    Properties
    {
        // 1 (One) to add, 10 (OneMinusSrcAlpha) to draw over.
        _PitDstBlend ("Destination blend", Float) = 1
    }
    SubShader
    {
        Tags { "Queue" = "Transparent+4" "RenderType" = "Transparent" }
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest Less
            Blend SrcAlpha [_PitDstBlend], Zero One

            CGPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            #include "PitFrame.cginc"

            struct SpriteInstance
            {
                float4 posSize;
                float4 color;
            };
            StructuredBuffer<SpriteInstance> _PitSprites;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                nointerpolation float4 color : TEXCOORD1;
            };

            v2f vert(uint vid : SV_VertexID)
            {
                float2 corner = PitCorner(vid);
                SpriteInstance p = _PitSprites[vid / 6];
                // Always facing the eye.
                float4 mv = mul(UNITY_MATRIX_V, float4(p.posSize.xyz, 1.0));
                mv.xy += corner * p.posSize.w;
                v2f o;
                o.pos = mul(UNITY_MATRIX_P, mv);
                o.uv = corner * 2.0;
                o.color = p.color;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float d = length(i.uv);
                float4 c = i.color;
                if (c.a > 9.0)
                {
                    float kind = floor((c.a - 10.0) * 0.5);
                    float sides = kind < 0.5 ? 3.0 : kind < 2.5 ? 4.0 : kind < 3.5 ? 5.0 : kind < 4.5 ? 6.0 : 8.0;
                    float seg = 6.2831853 / sides;
                    // (A corner points straight up, except on the square, which sits flat.)
                    float ang = atan2(i.uv.x, i.uv.y) + (kind > 0.5 && kind < 1.5 ? 0.7853982 : 0.0);
                    float q = d * cos(PitMod(ang, seg) - seg * 0.5) / cos(seg * 0.5);
                    return float4(lerp(float3(1.0, 1.0, 1.0), c.rgb, 0.78 + 0.22 * q), (c.a - 10.0 - kind * 2.0) * (1.0 - smoothstep(0.84, 0.97, q)));
                }
                else if (c.a > 3.0)
                {
                    float band = smoothstep(0.74, 0.84, d) * (1.0 - smoothstep(0.9, 1.0, d));
                    return float4(c.rgb, (c.a - 3.0) * band);
                }
                else if (c.a > 1.0)
                {
                    float edge = 1.0 - smoothstep(0.8, 1.0, d);
                    return float4(lerp(float3(1.0, 1.0, 1.0), c.rgb, 0.5 + 0.5 * d * d), (c.a - 1.0) * edge);
                }
                float a = 1.0 - smoothstep(0.0, 1.0, d);
                return float4(c.rgb, c.a * a * a);
            }
            ENDCG
        }
    }
}
