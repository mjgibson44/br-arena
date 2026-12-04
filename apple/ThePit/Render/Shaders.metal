// Every shader in the game.
//
// Colours are written to the screen as they are worked out: nothing here converts to or from
// linear light, and the drawable is not an sRGB one. The numbers in these shaders are display
// values, chosen by eye.
//
// Buffer slots, the same for every draw: 0 the mesh's vertices, 1 the frame's uniforms, 2 the
// per-instance data (for the draws that have instances).

#include <metal_stdlib>
using namespace metal;

#define DLIGHTS 6
#define RINGS 3

struct Frame {
    float4x4 viewProj;
    float4x4 view;
    float4x4 proj;
    float4 camPos;     // w: seconds of play
    float4 camRight;   // w: tan(half the horizontal field of view)
    float4 camUp;      // w: tan(half the vertical field of view)
    float4 camFwd;     // w: fog density
    float4 sunDir;     // w: world x and z of height sample (0, 0)
    float4 sunColor;   // w: samples per metre
    float4 skyColor;   // w: samples per side
    float4 ambient;    // w: world (x, z) to texture coordinates, scale...
    float4 fogWarm;    // w: ...and offset
    float4 fogCool;    // w: how many dynamic lights are on
    float4 skyMid;     // w: how many ground rings are on
    float4 skyZenith;  // w: side of the box of dust motes
    float4 collapse;   // how far out the ground ends, 1 / width of the drop, its depth
    float4 clip;       // xy: where the ground mesh is centred; zw: horizontal direction of the sun
    float4 dustOffset; // xyz: where the camera is in the box of motes (0...1); w: their brightness
    float4 dustStreak; // xyz: how far each mote is smeared by our own motion
    float4 dlPos[DLIGHTS];   // xyz, w radius
    float4 dlColor[DLIGHTS];
    float4 ringPos[RINGS];   // xyz centre, w current radius
    float4 ringCol[RINGS];   // rgb, w band width
    float4 viewport;
    float4 spare;
};

constant float3 SAND_LIGHT = float3(0.9, 0.77, 0.6);
constant float3 SAND_DARK = float3(0.8, 0.64, 0.5);
// Fallen ground, and the glow along the break.
constant float3 ABYSS = float3(0.05, 0.03, 0.1);
constant float3 EDGE_GLOW = float3(1.0, 0.4, 0.1);
// A veil of lit dust hangs over the break, this high.
constant float VEIL_HEIGHT = 45.0;

constexpr sampler bakedSampler(filter::linear, mip_filter::linear, address::clamp_to_edge);
constexpr sampler nearestSampler(filter::nearest, mip_filter::none, address::clamp_to_edge);

// GLSL's mod: the result has the sign of the divisor.
static inline float glmod(float x, float y) {
    return x - y * floor(x / y);
}

// MARK: - The ground

// Raw height of the sample nearest (x, z). Beyond the edge of the map the outermost samples carry
// on for ever, and those are level.
static inline float sampleHeight(texture2d<float, access::read> heightTex, float2 xz, constant Frame &f) {
    float2 cell = clamp(floor((xz - f.sunDir.w) * f.sunColor.w + 0.5), 0.0, f.skyColor.w - 1.0);
    return heightTex.read(uint2(cell)).r;
}

struct GroundOut {
    float4 position [[position]];
    float3 world;
    float4 haze;
    float near;
    float dist;
    float away;
};

// Everything that changes slowly across the ground is worked out per vertex (the haze, and how
// close the ripples are), leaving the per-pixel work as one texture lookup, a little lighting
// arithmetic, and whichever dynamic lights happen to be on.
vertex GroundOut ground_vertex(uint vid [[vertex_id]],
                               const device packed_float3 *positions [[buffer(0)]],
                               constant Frame &f [[buffer(1)]],
                               texture2d<float, access::read> heightTex [[texture(0)]]) {
    // `position` holds the vertex's offset from the mesh's centre in x and z, and in y how far a
    // skirt vertex hangs below the surface (0 for the surface itself).
    float3 p = float3(positions[vid]);
    float2 xz = p.xz + f.clip.xy;
    // Beyond the edge of what is left of the ground, it has sunk: the same smooth step down as the
    // simulation's, so what is drawn is what is stood on.
    float k = clamp((length(xz) - f.collapse.x) * f.collapse.y, 0.0, 1.0);
    float h = sampleHeight(heightTex, xz, f) - f.collapse.z * k * k * (3.0 - 2.0 * k);
    float3 wp = float3(xz.x, h - p.y, xz.y);

    GroundOut o;
    o.world = wp;
    // How far from the middle of the map: what the edge of the ground is measured by.
    o.away = length(wp.xz);
    // Haze towards the horizon, warm on the sunward side.
    float3 toVert = wp - f.camPos.xyz;
    float dist = length(toVert);
    float s = dot(toVert.xz, f.clip.zw) / max(length(toVert.xz), 1e-4) * 0.5 + 0.5;
    o.haze = float4(mix(f.fogCool.xyz, f.fogWarm.xyz, s * s), 1.0 - exp(-pow(dist * f.camFwd.w, 1.5)));
    o.near = max(1.0 - dist / 75.0, 0.0);
    o.dist = dist;
    o.position = f.viewProj * float4(wp, 1.0);
    return o;
}

// All of the shading comes from one texture laid over the whole terrain, so it is the same whatever
// level of detail the geometry underneath is at, and a shadow's edge is a smooth line rather than a
// row of triangle teeth.
fragment float4 ground_fragment(GroundOut in [[stage_in]],
                                constant Frame &f [[buffer(1)]],
                                texture2d<float> lightTex [[texture(1)]],
                                texture2d<float> poolTex [[texture(2)]]) {
    // Battle royale: how far past the edge of the ground this is (hugely negative when there is no edge).
    float past = in.away - f.collapse.x;
    if (past * f.collapse.y > 0.3) {
        // Well down into what has fallen: dark, with faint bands across the face of it to fall past,
        // and the glow of the break dying away from the lip.
        float3 deep = ABYSS * (0.82 + 0.18 * sin(in.world.y * 0.55));
        if (past < 90.0) deep += EDGE_GLOW * (0.64 * exp(-past / (12.9 + in.dist * 0.0135)));
        return float4(mix(deep, in.haze.rgb, in.haze.a), 1.0);
    }
    float2 uv = in.world.xz * f.ambient.w + f.fogWarm.w;
    float4 baked = lightTex.sample(bakedSampler, uv);
    float2 nxz = baked.rg * 2.0 - 1.0;
    float3 n = float3(nxz.x, sqrt(max(1.0 - dot(nxz, nxz), 0.0)), nxz.y);

    // Low sun with its baked soft shadow, sky light from above, a little from everywhere.
    float3 light = f.sunColor.xyz * (baked.b * max(dot(n, f.sunDir.xyz), 0.0)) + f.skyColor.xyz * (0.55 + 0.45 * n.y) + f.ambient.xyz;
    // Beacons throw a pool of their own colour on the sand around them.
    if (baked.a > 0.004) light += poolTex.sample(nearestSampler, uv, level(0.0)).rgb * baked.a;
    // Sand: one colour, drifting very slightly lighter on crests and darker on steep faces.
    float3 c = mix(SAND_DARK, SAND_LIGHT, clamp(0.5 + (n.y - 0.92) * 4.0, 0.0, 1.0)) * light;

    // Wind ripples: barely there, and only close by. Without something on the sand to slide past,
    // there is no sense of how fast you are going.
    if (in.near > 0.0) {
        float2 p = in.world.xz;
        float r = sin(dot(p, float2(1.9, 1.1)) + sin(dot(p, float2(-0.16, 0.27))) * 1.7);
        c *= 1.0 + r * 0.04 * in.near * in.near;
    }

    // The break itself. Nearly every pixel is nowhere near it and leaves by the first test.
    float3 l = float3(0.0);
    if (f.collapse.x < 1.0e8) {
        // Lines keep some width on screen however far off they are.
        float w = 1.3 + in.dist * 0.0045;
        if (past > -3.0 * w) {
            if (past > 0.0) {
                // Just over the lip: the sand darkening into the drop, under the glow.
                c = mix(c, ABYSS, smoothstep(0.0, 0.3, past * f.collapse.y)) * (0.82 + 0.18 * sin(in.world.y * 0.55));
                l += EDGE_GLOW * (0.75 * exp(-past / (9.0 + w * 3.0)));
            }
            if (past < 3.0 * w) {
                float e = past / w;
                l += EDGE_GLOW * (1.7 * exp(-e * e));
            }
        }
    }

    // Dynamic lights: shots and orbs light the sand as they pass.
    int lightCount = int(f.fogCool.w);
    for (int i = 0; i < DLIGHTS; i++) {
        if (i >= lightCount) break;
        float3 d = f.dlPos[i].xyz - in.world;
        float dl = length(d);
        float a = max(0.0, 1.0 - dl / f.dlPos[i].w);
        float ndl = max(dot(n, d / max(dl, 0.001)), 0.0) * 0.7 + 0.3;
        l += f.dlColor[i].rgb * (a * a * ndl);
    }
    int ringCount = int(f.skyMid.w);
    for (int i = 0; i < RINGS; i++) {
        if (i >= ringCount) break;
        float dr = (distance(in.world, f.ringPos[i].xyz) - f.ringPos[i].w) / f.ringCol[i].w;
        l += f.ringCol[i].rgb * exp(-dr * dr);
    }
    c += l * 0.85;
    float m = max(c.r, max(c.g, c.b));
    if (m > 1.0) c = mix(c / m, float3(1.0), min((m - 1.0) * 0.4, 0.7));

    return float4(mix(c, in.haze.rgb, in.haze.a), 1.0);
}

// MARK: - The sky

struct SkyOut {
    float4 position [[position]];
    float3 dir;
};

// One triangle over the whole screen, at the far plane: only the pixels where sky shows are shaded.
vertex SkyOut sky_vertex(uint vid [[vertex_id]], constant Frame &f [[buffer(1)]]) {
    float2 p = float2(float((vid << 1) & 2), float(vid & 2)) * 2.0 - 1.0;
    SkyOut o;
    o.position = float4(p, 1.0, 1.0);
    o.dir = f.camFwd.xyz + f.camRight.xyz * (p.x * f.camRight.w) + f.camUp.xyz * (p.y * f.camUp.w);
    return o;
}

static inline float skyHash(float2 p) {
    p = fract(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return fract(p.x * p.y);
}

// Dusk over the desert: a plain gradient, warm where the sun has just gone down and cool opposite,
// with a few stars overhead. The horizon colours are the same ones the terrain hazes towards, so
// sand and sky meet without a seam.
fragment float4 sky_fragment(SkyOut in [[stage_in]], constant Frame &f [[buffer(1)]]) {
    float3 d = normalize(in.dir);
    float h = d.y;
    float2 az = f.clip.zw;
    float s = dot(normalize(d.xz + float2(1e-5)), az) * 0.5 + 0.5;
    float3 horizon = mix(f.fogCool.xyz, f.fogWarm.xyz, s * s);

    float up = clamp(h, 0.0, 1.0);
    float3 col = mix(horizon, f.skyMid.xyz, smoothstep(0.0, 0.3, up));
    col = mix(col, f.skyZenith.xyz, smoothstep(0.18, 0.85, up));

    // No sun in the sky: only the warmth of the dusk on the side the light comes from.
    float sd = max(dot(d, f.sunDir.xyz), 0.0);
    float sd2 = sd * sd;
    col += float3(1.0, 0.5, 0.22) * (sd2 * sd2 * sd2 * 0.22);

    // A scattering of stars high up.
    if (h > 0.12) {
        float2 g = d.xz / (h + 0.35) * 46.0;
        float2 cell = floor(g);
        float r = skyHash(cell);
        if (r > 0.965) {
            float2 c = fract(g) - 0.5 - (float2(skyHash(cell + 3.1), skyHash(cell + 7.7)) - 0.5) * 0.6;
            float star = (1.0 - smoothstep(0.0, 0.09, length(c))) * (r - 0.965) * 28.0;
            col += float3(0.85, 0.9, 1.0) * star * smoothstep(0.12, 0.5, h);
        }
    }

    // Below the horizon there is only haze.
    col = mix(col, horizon * 0.92, 1.0 - smoothstep(-0.12, 0.0, h));
    return float4(col, 1.0);
}

// MARK: - The veil over the break (battle royale)

struct VeilOut {
    float4 position [[position]];
    float up;
    float thick;
    float phase;
    float fade;
};

vertex VeilOut veil_vertex(uint vid [[vertex_id]],
                           const device float4 *verts [[buffer(0)]],
                           constant Frame &f [[buffer(1)]],
                           texture2d<float, access::read> heightTex [[texture(0)]]) {
    // A unit circle (x, z), scaled out to the edge, standing on the lip of the break. y is 0 at the
    // foot and 1 at the top; w is the angle round.
    float4 v = verts[vid];
    float2 xz = v.xz * f.collapse.x;
    float3 wp = float3(xz.x, sampleHeight(heightTex, xz, f) - 4.0 + v.y * VEIL_HEIGHT, xz.y);
    VeilOut o;
    o.up = v.y;
    // Thicker here, thinner there along the break (in metres round it), and drifting upwards.
    float along = v.w * f.collapse.x;
    o.thick = 0.4 * sin(along * 0.19 + sin(along * 0.043) * 4.0);
    o.phase = along * 0.07 - f.camPos.w * 1.2;
    o.fade = 0.5 * exp(-pow(distance(wp, f.camPos.xyz) * f.camFwd.w, 1.5));
    o.position = f.viewProj * float4(wp, 1.0);
    return o;
}

fragment float4 veil_fragment(VeilOut in [[stage_in]]) {
    float body = (1.0 - in.up) * (1.0 - in.up);
    return float4(EDGE_GLOW * (body * in.fade * (0.6 + in.thick * sin(in.up * 6.0 + in.phase))), 1.0);
}

// MARK: - Beacons: pillars of light round the rim

struct BeaconVertex {
    float4 position; // w: 0 at the foot, 1 at the top
    float4 normal;   // xy: which way the surface faces, horizontally
    float4 color;
};

struct BeaconOut {
    float4 position [[position]];
    float3 color;
    float2 normal;
    float3 view;
    float up;
};

vertex BeaconOut beacon_vertex(uint vid [[vertex_id]],
                               const device BeaconVertex *verts [[buffer(0)]],
                               constant Frame &f [[buffer(1)]]) {
    BeaconVertex v = verts[vid];
    BeaconOut o;
    o.up = v.position.w;
    o.normal = v.normal.xy;
    float3 wp = v.position.xyz;
    // A pillar goes out when the ground it stands on goes.
    o.color = v.color.rgb * (1.0 - smoothstep(f.collapse.x - 6.0, f.collapse.x + 6.0, length(wp.xz)));
    o.view = f.camPos.xyz - wp;
    o.position = f.viewProj * float4(wp, 1.0);
    return o;
}

fragment float4 beacon_fragment(BeaconOut in [[stage_in]]) {
    // Brightest down the middle and fading to nothing at the edges, so a pillar reads as a soft
    // column of light rather than a solid tube.
    float facing = max(dot(normalize(in.normal), normalize(in.view.xz + float2(1e-5))), 0.0);
    // Bright where it meets the sand, thinning out with height.
    float lift = max(1.0 - in.up, 0.0);
    float height = lift * sqrt(lift) * (0.55 + 0.45 * exp(-in.up * 25.0));
    // From far away it is a beacon; standing next to it, it must not white out the view.
    float near = mix(0.22, 1.0, smoothstep(40.0, 320.0, length(in.view.xz)));
    return float4(in.color * (facing * facing * height * near), 1.0);
}

// MARK: - Pools of light on the sand under each orb

struct PoolInstance {
    float4 posSize;
    float4 normal;
    float4 color;
};

struct PoolOut {
    float4 position [[position]];
    float2 uv;
    float3 color [[flat]];
};

vertex PoolOut pool_vertex(uint vid [[vertex_id]], uint iid [[instance_id]],
                           constant Frame &f [[buffer(1)]],
                           const device PoolInstance *instances [[buffer(2)]]) {
    float2 corner = float2(float(vid & 1), float((vid >> 1) & 1)) - 0.5;
    PoolInstance p = instances[iid];
    // Lying flat on the slope.
    float3 n = p.normal.xyz;
    float3 t = normalize(cross(fabs(n.y) < 0.99 ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0), n));
    float3 b = cross(n, t);
    float3 wp = p.posSize.xyz + (t * corner.x + b * corner.y) * p.posSize.w;
    PoolOut o;
    o.position = f.viewProj * float4(wp, 1.0);
    o.uv = corner * 2.0;
    o.color = p.color.rgb;
    return o;
}

// A soft round glow: white-hot in the middle, most of it gone by half way out.
static inline float softGlow(float d) {
    if (d < 0.15) return mix(1.0, 0.85, d / 0.15);
    if (d < 0.45) return mix(0.85, 0.22, (d - 0.15) / 0.3);
    if (d < 1.0) return mix(0.22, 0.0, (d - 0.45) / 0.55);
    return 0.0;
}

fragment float4 pool_fragment(PoolOut in [[stage_in]]) {
    return float4(in.color, softGlow(length(in.uv)));
}

// MARK: - Dust hanging in the air

struct DustOut {
    float4 position [[position]];
    float alpha;
};

// The field is a fixed set of points wrapped around the camera entirely in the vertex shader, so it
// costs one tiny draw call and no per-frame work. Each mote is a line: its head, and a tail smeared
// back by our own motion.
vertex DustOut dust_vertex(uint vid [[vertex_id]],
                           const device float4 *seeds [[buffer(0)]],
                           constant Frame &f [[buffer(1)]]) {
    float4 s = seeds[vid]; // xyz: where in the box; w: 0 for the head, 1 for the tail
    float box = f.skyZenith.w;
    // Wrap each mote into a box centred on the camera.
    float3 p = (fract(s.xyz - f.dustOffset.xyz) - 0.5) * box;
    float d = length(p);
    DustOut o;
    // Fade out towards the edge of the box (so wrapping is never seen) and right at the lens.
    o.alpha = (1.0 - smoothstep(box * 0.3, box * 0.5, d)) * smoothstep(1.0, 5.0, d) * (1.0 - s.w * 0.9);
    o.position = f.viewProj * float4(f.camPos.xyz + p - f.dustStreak.xyz * s.w, 1.0);
    return o;
}

fragment float4 dust_fragment(DustOut in [[stage_in]], constant Frame &f [[buffer(1)]]) {
    return float4(1.0, 0.86, 0.7, in.alpha * f.dustOffset.w);
}

// MARK: - Sprites: everything that is simply "a light"

struct SpriteInstance {
    float4 posSize;
    float4 color;
};

struct SpriteOut {
    float4 position [[position]];
    float2 uv;
    float4 color [[flat]];
};

vertex SpriteOut sprite_vertex(uint vid [[vertex_id]], uint iid [[instance_id]],
                               constant Frame &f [[buffer(1)]],
                               const device SpriteInstance *instances [[buffer(2)]]) {
    float2 corner = float2(float(vid & 1), float((vid >> 1) & 1)) - 0.5;
    SpriteInstance p = instances[iid];
    // Always facing the eye.
    float4 mv = f.view * float4(p.posSize.xyz, 1.0);
    mv.xy += corner * p.posSize.w;
    SpriteOut o;
    o.position = f.proj * mv;
    o.uv = corner * 2.0;
    o.color = p.color;
    return o;
}

// Four shapes from one shader, told apart by the alpha they are asked for with. A glow fades
// smoothly from its centre to nothing at its edge. A disc (alpha above 1) is solid nearly to its
// edge: a ball of light with a definite size, white-hot in the middle and its own colour towards
// the rim. A ring (above 3) is a thin band. A polygon (above 10, which also says which) is a disc
// with corners.
fragment float4 sprite_fragment(SpriteOut in [[stage_in]]) {
    float d = length(in.uv);
    float4 c = in.color;
    if (c.a > 9.0) {
        float kind = floor((c.a - 10.0) * 0.5);
        float sides = kind < 0.5 ? 3.0 : kind < 2.5 ? 4.0 : kind < 3.5 ? 5.0 : kind < 4.5 ? 6.0 : 8.0;
        float seg = 6.2831853 / sides;
        // (A corner points straight up, except on the square, which sits flat.)
        float ang = atan2(in.uv.x, in.uv.y) + (kind > 0.5 && kind < 1.5 ? 0.7853982 : 0.0);
        float q = d * cos(glmod(ang, seg) - seg * 0.5) / cos(seg * 0.5);
        return float4(mix(float3(1.0), c.rgb, 0.78 + 0.22 * q), (c.a - 10.0 - kind * 2.0) * (1.0 - smoothstep(0.84, 0.97, q)));
    } else if (c.a > 3.0) {
        float band = smoothstep(0.74, 0.84, d) * (1.0 - smoothstep(0.9, 1.0, d));
        return float4(c.rgb, (c.a - 3.0) * band);
    } else if (c.a > 1.0) {
        float edge = 1.0 - smoothstep(0.8, 1.0, d);
        return float4(mix(float3(1.0), c.rgb, 0.5 + 0.5 * d * d), (c.a - 1.0) * edge);
    }
    float a = 1.0 - smoothstep(0.0, 1.0, d);
    return float4(c.rgb, c.a * a * a);
}

// MARK: - Shells: the bubble a blast covers

struct ShellInstance {
    float4 posRadius;
    float4 color; // a: opacity
};

struct ShellOut {
    float4 position [[position]];
    float rim;
    float4 color [[flat]];
};

vertex ShellOut shell_vertex(uint vid [[vertex_id]], uint iid [[instance_id]],
                             const device packed_float3 *positions [[buffer(0)]],
                             constant Frame &f [[buffer(1)]],
                             const device ShellInstance *instances [[buffer(2)]]) {
    // A unit sphere: each vertex is its own normal.
    float3 n = float3(positions[vid]);
    ShellInstance s = instances[iid];
    float4 mv = f.view * float4(s.posRadius.xyz + n * s.posRadius.w, 1.0);
    float3 vn = normalize((f.view * float4(n, 0.0)).xyz);
    ShellOut o;
    // Nearly clear face-on, bright at the rim.
    o.rim = 1.0 - fabs(dot(vn, normalize(-mv.xyz)));
    o.color = s.color;
    o.position = f.proj * mv;
    return o;
}

fragment float4 shell_fragment(ShellOut in [[stage_in]]) {
    return float4(in.color.rgb, in.color.a * (0.12 + 0.88 * in.rim * in.rim * in.rim));
}
