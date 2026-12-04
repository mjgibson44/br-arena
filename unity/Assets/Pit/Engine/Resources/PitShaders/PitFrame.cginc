// What every shader of a frame is told: see PitRenderer.cs, which sets all of it once a frame.
//
// Colours are written to the screen as they are worked out: nothing here converts to or from
// linear light (the project is set to the Gamma colour space, so neither does Unity). The numbers
// in these shaders are display values, chosen by eye.
//
// Everything is in the simulation's own coordinates (y up, right-handed), with no model matrix:
// a vertex's world position goes straight through UNITY_MATRIX_VP.

#ifndef PIT_FRAME_INCLUDED
#define PIT_FRAME_INCLUDED

#define PIT_DLIGHTS 6
#define PIT_RINGS 3

float4 _PitCamPos;     // w: seconds of play
float4 _PitCamRight;   // w: tan(half the horizontal field of view)
float4 _PitCamUp;      // w: tan(half the vertical field of view)
float4 _PitCamFwd;     // w: fog density
float4 _PitSunDir;     // w: world x and z of height sample (0, 0)
float4 _PitSunColor;   // w: samples per metre
float4 _PitSkyColor;   // w: samples per side
float4 _PitAmbient;    // w: world (x, z) to texture coordinates, scale...
float4 _PitFogWarm;    // w: ...and offset
float4 _PitFogCool;    // w: how many dynamic lights are on
float4 _PitSkyMid;     // w: how many ground rings are on
float4 _PitSkyZenith;  // w: side of the box of dust motes
float4 _PitCollapse;   // how far out the ground ends, 1 / width of the drop, its depth, how far off the sky is drawn
float4 _PitClip;       // xy: where the ground mesh is centred; zw: horizontal direction of the sun
float4 _PitDustOffset; // xyz: where the camera is in the box of motes (0...1); w: their brightness
float4 _PitDustStreak; // xyz: how far each mote is smeared by our own motion
float4 _PitDlPos[PIT_DLIGHTS];   // xyz, w radius
float4 _PitDlColor[PIT_DLIGHTS];
float4 _PitRingPos[PIT_RINGS];   // xyz centre, w current radius
float4 _PitRingCol[PIT_RINGS];   // rgb, w band width

// Heights, exactly as the simulation has them: read one sample at a time.
Texture2D<float4> _PitHeightTex;

static const float3 PIT_SAND_LIGHT = float3(0.9, 0.77, 0.6);
static const float3 PIT_SAND_DARK = float3(0.8, 0.64, 0.5);
// Fallen ground, and the glow along the break.
static const float3 PIT_ABYSS = float3(0.05, 0.03, 0.1);
static const float3 PIT_EDGE_GLOW = float3(1.0, 0.4, 0.1);
// A veil of lit dust hangs over the break, this high.
static const float PIT_VEIL_HEIGHT = 45.0;

// GLSL's mod: the result has the sign of the divisor.
float PitMod(float x, float y)
{
    return x - y * floor(x / y);
}

// Raw height of the sample nearest (x, z). Beyond the edge of the map the outermost samples carry
// on for ever, and those are level.
float PitSampleHeight(float2 xz)
{
    float2 cell = clamp(floor((xz - _PitSunDir.w) * _PitSunColor.w + 0.5), 0.0, _PitSkyColor.w - 1.0);
    return _PitHeightTex.Load(int3(int2(cell), 0)).r;
}

// How much the haze has taken of something this far off: 1 - exp(-(distance * density) ^ 1.5).
float PitHaze(float dist)
{
    float q = dist * _PitCamFwd.w;
    return 1.0 - exp(-q * sqrt(q));
}

// Which corner of a square the nth vertex of its two triangles is: (0,0) (1,0) (0,1), (1,1) (0,1) (1,0),
// less a half, so the square is centred.
float2 PitCorner(uint vertexId)
{
    uint v = vertexId % 6;
    uint q = v < 3 ? v : 6 - v;
    return float2(float(q & 1), float((q >> 1) & 1)) - 0.5;
}

#endif
