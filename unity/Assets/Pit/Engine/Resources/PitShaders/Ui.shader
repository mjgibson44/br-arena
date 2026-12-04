// The HUD and the menus: one mesh of coloured triangles in pixels (origin top left, y down), some
// of them cut out of the font's texture.
Shader "Pit/Ui"
{
    SubShader
    {
        Tags { "Queue" = "Overlay" "RenderType" = "Transparent" }
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest Always
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha

            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            // The font's glyphs: how much of each pixel a letter covers is in the alpha.
            sampler2D _PitFontTex;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 color : COLOR0;
                float2 uv : TEXCOORD0;
            };

            v2f vert(float4 vertex : POSITION, float4 color : COLOR, float2 uv : TEXCOORD0)
            {
                v2f o;
                o.pos = mul(UNITY_MATRIX_VP, float4(vertex.xy, 0.0, 1.0));
                o.color = color;
                o.uv = uv;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float4 c = i.color;
                // (A texture coordinate left of 0 says there is no texture: a plain coloured shape.)
                float cover = tex2D(_PitFontTex, i.uv).a;
                c.a *= i.uv.x >= 0.0 ? cover : 1.0;
                return c;
            }
            ENDCG
        }
    }
}
