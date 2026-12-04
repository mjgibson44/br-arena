// Visual effects. Everything here is made of light: bursts, rings, motes and the dynamic lights
// that let shots illuminate the ground they pass over. There is no smoke, fire or scorching
// anywhere. This file only works out what there is to draw; whatever owns the graphics card draws it.
//
// Nothing here allocates once a match is under way: every list is an array made once.

using System;
using System.Runtime.InteropServices;
using Pit.Sim;

namespace Pit.App
{
    /// <summary>Four floats, laid out as the shaders read them.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Float4
    {
        public float X;
        public float Y;
        public float Z;
        public float W;

        public Float4(float x, float y, float z, float w)
        {
            X = x;
            Y = y;
            Z = z;
            W = w;
        }

        public Float4(double x, double y, double z, double w)
        {
            X = (float)x;
            Y = (float)y;
            Z = (float)z;
            W = (float)w;
        }
    }

    /// <summary>
    /// What the sprite shader is given for each sprite: where and how big, and its colour. The alpha
    /// also says which shape it is (see the sprite shader).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct SpriteInstance
    {
        public Float4 PosSize;
        public Float4 Color;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ShellInstance
    {
        public Float4 PosRadius;
        /// <summary>a: opacity</summary>
        public Float4 Color;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PoolInstance
    {
        public Float4 PosSize;
        public Float4 Normal;
        public Float4 Color;
    }

    public struct Rgba
    {
        public double R;
        public double G;
        public double B;
        public double A;

        public Rgba(double r, double g, double b, double a)
        {
            R = r;
            G = g;
            B = b;
            A = a;
        }
    }

    /// <summary>
    /// Short-lived sprites, and the sprites that are drawn for one frame only. All of them go to the
    /// screen in one draw call, however many there are.
    /// </summary>
    public sealed class ParticleSystem
    {
        private struct Particle
        {
            public float X, Y, Z;
            public float Vx, Vy, Vz;
            public float Life;
            public float MaxLife;
            public float Size0;
            public float Size1;
            public Float4 Color0;
            public Float4 Color1;
            public float Gravity;
            /// <summary>Fraction of velocity lost per second.</summary>
            public float Drag;
        }

        public readonly int Max;
        private readonly Particle[] particles;
        private int count;
        /// <summary>Sprites to draw this frame only.</summary>
        private readonly SpriteInstance[] frame;
        private int frameCount;
        /// <summary>What to draw, as of the last Update(): the first InstanceCount of these.</summary>
        public readonly SpriteInstance[] Instances;
        public int InstanceCount;

        public ParticleSystem(int max)
        {
            Max = max;
            particles = new Particle[max];
            frame = new SpriteInstance[max];
            Instances = new SpriteInstance[max];
        }

        public int ActiveCount
        {
            get { return count; }
        }

        /// <summary>A sprite that lives for `life` seconds, going from its first size and colour to its second.</summary>
        public void Spawn(double x, double y, double z, double vx, double vy, double vz, double life, double size0, double size1, Rgba color0, Rgba color1, double gravity = 0, double drag = 0)
        {
            if (count >= Max) return;
            Particle p;
            p.X = (float)x;
            p.Y = (float)y;
            p.Z = (float)z;
            p.Vx = (float)vx;
            p.Vy = (float)vy;
            p.Vz = (float)vz;
            p.Life = (float)life;
            p.MaxLife = (float)life;
            p.Size0 = (float)size0;
            p.Size1 = (float)size1;
            p.Color0 = new Float4(color0.R, color0.G, color0.B, color0.A);
            p.Color1 = new Float4(color1.R, color1.G, color1.B, color1.A);
            p.Gravity = (float)gravity;
            p.Drag = (float)drag;
            particles[count++] = p;
        }

        /// <summary>The same, ending in its own colour at no strength at all.</summary>
        public void Spawn(double x, double y, double z, double vx, double vy, double vz, double life, double size0, double size1, Rgba color0)
        {
            Spawn(x, y, z, vx, vy, vz, life, size0, size1, color0, new Rgba(color0.R, color0.G, color0.B, 0));
        }

        /// <summary>
        /// Draw one glow this frame, in the same draw call as the particles. This is how everything
        /// that is simply "a light" gets on screen (orbs, halos, shots). Call before Update().
        /// </summary>
        public void Sprite(double x, double y, double z, double size, double r, double g, double b, double a)
        {
            Push(x, y, z, size, r, g, b, a > 1 ? 1 : a);
        }

        /// <summary>
        /// Draw one solid polygon of light this frame, `size` from corner to opposite corner. `shape`
        /// is an index into Looks.ShapeNames.
        /// </summary>
        public void Poly(double x, double y, double z, double size, double r, double g, double b, double a, int shape)
        {
            Push(x, y, z, size, r, g, b, 10 + shape * 2 + (a > 0.999 ? 0.999 : a));
        }

        /// <summary>A thin ring of colour, for this frame only.</summary>
        public void Ring(double x, double y, double z, double size, double r, double g, double b, double a)
        {
            Push(x, y, z, size, r, g, b, 3 + (a > 1 ? 1 : a));
        }

        /// <summary>
        /// One solid ball of light this frame, `size` across: bright white in the middle, the given
        /// colour at its rim, with a definite edge.
        /// </summary>
        public void Disc(double x, double y, double z, double size, double r, double g, double b, double a)
        {
            Push(x, y, z, size, r, g, b, 1 + (a > 1 ? 1 : a));
        }

        private void Push(double x, double y, double z, double size, double r, double g, double b, double a)
        {
            if (frameCount >= Max) return;
            frame[frameCount].PosSize = new Float4(x, y, z, size);
            frame[frameCount].Color = new Float4(r, g, b, a);
            frameCount++;
        }

        public void Clear()
        {
            count = 0;
            frameCount = 0;
            InstanceCount = 0;
        }

        public void Update(double dt)
        {
            float step = (float)dt;
            int n = 0;
            int i = 0;
            while (i < count)
            {
                Particle p = particles[i];
                float life = p.Life - step;
                if (life <= 0)
                {
                    // Remove by moving the last particle into this slot.
                    particles[i] = particles[count - 1];
                    count--;
                    continue;
                }
                p.Life = life;
                float damp = Math.Max(0, 1 - p.Drag * step);
                p.Vx *= damp;
                p.Vy = p.Vy * damp - p.Gravity * step;
                p.Vz *= damp;
                p.X += p.Vx * step;
                p.Y += p.Vy * step;
                p.Z += p.Vz * step;
                particles[i] = p;
                float t = 1 - life / p.MaxLife;
                Instances[n].PosSize = new Float4(p.X, p.Y, p.Z, p.Size0 + (p.Size1 - p.Size0) * t);
                Instances[n].Color = new Float4(
                    p.Color0.X + (p.Color1.X - p.Color0.X) * t, p.Color0.Y + (p.Color1.Y - p.Color0.Y) * t, p.Color0.Z + (p.Color1.Z - p.Color0.Z) * t,
                    p.Color0.W + (p.Color1.W - p.Color0.W) * t);
                n++;
                i++;
            }
            // This frame's sprites go after the live particles.
            int room = Math.Min(Max - n, frameCount);
            if (room > 0) Array.Copy(frame, 0, Instances, n, room);
            InstanceCount = n + Math.Max(room, 0);
            frameCount = 0;
        }
    }

    public sealed class Effects
    {
        public const int TerrainDlights = 6;
        public const int TerrainRings = 3;
        /// <summary>The most sprites of each kind on screen at once.</summary>
        /// <summary>(Sixty-four players in one fight came to nearly four thousand.)</summary>
        public const int AdditiveMax = 9000;
        public const int SolidMax = 256;
        public const int ShellMax = 8;
        private const int TimedLightMax = 32;
        private const int FrameLightMax = 256;

        private struct TimedLight
        {
            public double X, Y, Z, R, G, B, Radius, Life, MaxLife;
        }

        private struct Shell
        {
            public double X, Y, Z;
            public double R, G, B;
            public double Age, Life, R0, R1, Opacity;
            public bool Active;
        }

        private struct GroundRing
        {
            public double X, Y, Z, R, G, B, Age, Life, R0, R1, Width;
        }

        private struct ScoredLight
        {
            public double Score, X, Y, Z, R, G, B, Radius;
        }

        /// <summary>
        /// The same light in somebody's own colour. Saturated colours go to theirs; whites stay white, so
        /// cores still read as bright.
        /// </summary>
        private struct Recast
        {
            private readonly bool on;
            private readonly double tr;
            private readonly double tg;
            private readonly double tb;

            public Recast(Rgb3? color)
            {
                on = color.HasValue;
                tr = 1;
                tg = 1;
                tb = 1;
                if (!on) return;
                Rgb3 c = color.Value;
                double m = Math.Max(Math.Max(c.R, c.G), Math.Max(c.B, 1e-3));
                tr = c.R / m;
                tg = c.G / m;
                tb = c.B / m;
            }

            public Rgba Of(double r, double g, double b, double a)
            {
                if (!on) return new Rgba(r, g, b, a);
                double hi = Math.Max(r, Math.Max(g, b));
                double lo = Math.Min(r, Math.Min(g, b));
                double k = hi > 0 ? Math.Sqrt((hi - lo) / hi) : 0;
                return new Rgba(r + (hi * tr - r) * k, g + (hi * tg - g) * k, b + (hi * tb - b) * k, a);
            }
        }

        public readonly ParticleSystem Additive = new ParticleSystem(AdditiveMax);
        /// <summary>Players' bodies: drawn solid, so that each keeps its colour whatever is behind it.</summary>
        public readonly ParticleSystem Solid = new ParticleSystem(SolidMax);

        private readonly TimedLight[] lights = new TimedLight[TimedLightMax];
        private int lightSlots;
        /// <summary>Lights submitted for just this frame (projectile glows).</summary>
        private readonly ScoredLight[] frameLights = new ScoredLight[FrameLightMax];
        private int frameLightCount;
        private readonly Shell[] shells = new Shell[ShellMax];
        private readonly GroundRing[] groundRings = new GroundRing[TerrainRings];
        private int groundRingCount;
        private readonly ScoredLight[] scratch = new ScoredLight[TimedLightMax + FrameLightMax];
        private readonly Random random = new Random();

        // What the ground shader draws, as of the last Update().
        public readonly Float4[] LightPos = new Float4[TerrainDlights];
        public readonly Float4[] LightColor = new Float4[TerrainDlights];
        public int LightCount;
        public readonly Float4[] RingPos = new Float4[TerrainRings];
        public readonly Float4[] RingCol = new Float4[TerrainRings];
        public int RingCount;
        public readonly ShellInstance[] ShellInstances = new ShellInstance[ShellMax];
        public int ShellCount;

        public Effects()
        {
            for (int i = 0; i < TerrainDlights; i++) LightPos[i] = new Float4(0f, -1e4f, 0f, 1f);
            for (int i = 0; i < TerrainRings; i++)
            {
                RingPos[i] = new Float4(0f, -1e4f, 0f, 0f);
                RingCol[i] = new Float4(0f, 0f, 0f, 1f);
            }
        }

        private double Rand(double a, double b)
        {
            return a + random.NextDouble() * (b - a);
        }

        /// <summary>Random unit vector in the hemisphere around a normal, biased by `spread` (1 = full hemisphere).</summary>
        private void Hemi(double nx, double ny, double nz, double spread, out double ox, out double oy, out double oz)
        {
            double x;
            double y;
            double z;
            double l;
            do
            {
                x = random.NextDouble() * 2 - 1;
                y = random.NextDouble() * 2 - 1;
                z = random.NextDouble() * 2 - 1;
                l = x * x + y * y + z * z;
            } while (l > 1 || l < 1e-4);
            l = Math.Sqrt(l);
            x /= l;
            y /= l;
            z /= l;
            if (x * nx + y * ny + z * nz < 0)
            {
                x = -x;
                y = -y;
                z = -z;
            }
            // Blend towards the normal to narrow the cone.
            x = nx + (x - nx) * spread;
            y = ny + (y - ny) * spread;
            z = nz + (z - nz) * spread;
            l = Math.Sqrt(x * x + y * y + z * z);
            if (l == 0) l = 1;
            ox = x / l;
            oy = y / l;
            oz = z / l;
        }

        /// <summary>`color` rounded to what a screen can show, or the fallback if there is none.</summary>
        private static uint HexOf(Rgb3? color, uint fallback)
        {
            if (!color.HasValue) return fallback;
            Rgb3 c = color.Value;
            return Byte(c.R) << 16 | Byte(c.G) << 8 | Byte(c.B);
        }

        private static uint Byte(double v)
        {
            double r = Math.Floor(v * 255 + 0.5);
            return (uint)(r < 0 ? 0 : r > 255 ? 255 : r);
        }

        /// <summary>Forget everything in the air (a new match).</summary>
        public void Clear()
        {
            Additive.Clear();
            Solid.Clear();
            lightSlots = 0;
            frameLightCount = 0;
            groundRingCount = 0;
            for (int i = 0; i < shells.Length; i++) shells[i].Active = false;
        }

        // --- lights ---------------------------------------------------------------

        /// <summary>A light that fades out over `life` seconds.</summary>
        public void AddLight(double x, double y, double z, double r, double g, double b, double radius, double life)
        {
            int at = -1;
            for (int i = 0; i < lightSlots; i++)
            {
                if (lights[i].Life <= 0)
                {
                    at = i;
                    break;
                }
            }
            if (at < 0)
            {
                if (lightSlots >= TimedLightMax) return;
                at = lightSlots++;
            }
            TimedLight l;
            l.X = x;
            l.Y = y;
            l.Z = z;
            l.R = r;
            l.G = g;
            l.B = b;
            l.Radius = radius;
            l.Life = life;
            l.MaxLife = life;
            lights[at] = l;
        }

        /// <summary>A light for this frame only; call every frame for moving sources.</summary>
        public void FrameLight(double x, double y, double z, double r, double g, double b, double radius)
        {
            if (frameLightCount >= FrameLightMax) return;
            ScoredLight l;
            l.Score = 0;
            l.X = x;
            l.Y = y;
            l.Z = z;
            l.R = r;
            l.G = g;
            l.B = b;
            l.Radius = radius;
            frameLights[frameLightCount++] = l;
        }

        private void Score(ref int n, Vec3 cam, double x, double y, double z, double r, double g, double b, double radius)
        {
            double d = M.Hypot(x - cam.X, y - cam.Y, z - cam.Z);
            ScoredLight s;
            // Prefer lights that are bright, large and near the viewer.
            s.Score = ((r + g + b) * radius) / (4 + d);
            s.X = x;
            s.Y = y;
            s.Z = z;
            s.R = r;
            s.G = g;
            s.B = b;
            s.Radius = radius;
            scratch[n++] = s;
        }

        private void UploadLights(Vec3 cam)
        {
            int n = 0;
            for (int i = 0; i < lightSlots; i++)
            {
                TimedLight l = lights[i];
                if (l.Life <= 0) continue;
                double k = l.Life / l.MaxLife;
                double f = k * k;
                Score(ref n, cam, l.X, l.Y, l.Z, l.R * f, l.G * f, l.B * f, l.Radius * (0.6 + 0.4 * k));
            }
            for (int i = 0; i < frameLightCount; i++)
            {
                ScoredLight l = frameLights[i];
                Score(ref n, cam, l.X, l.Y, l.Z, l.R, l.G, l.B, l.Radius);
            }
            frameLightCount = 0;

            const int cap = TerrainDlights;
            if (n > cap)
            {
                // Partial selection sort: only the top few matter.
                for (int i = 0; i < cap; i++)
                {
                    int best = i;
                    for (int j = i + 1; j < n; j++)
                    {
                        if (scratch[j].Score > scratch[best].Score) best = j;
                    }
                    if (best != i)
                    {
                        ScoredLight t = scratch[i];
                        scratch[i] = scratch[best];
                        scratch[best] = t;
                    }
                }
            }
            LightCount = Math.Min(n, cap);
            for (int i = 0; i < cap; i++)
            {
                if (i < n)
                {
                    ScoredLight e = scratch[i];
                    LightPos[i] = new Float4(e.X, e.Y, e.Z, e.Radius);
                    LightColor[i] = new Float4(e.R, e.G, e.B, 0);
                }
                else
                {
                    LightPos[i] = new Float4(0f, -1e4f, 0f, 1f);
                    LightColor[i] = new Float4(0f, 0f, 0f, 0f);
                }
            }
        }

        // --- shells and rings -----------------------------------------------------

        /// <summary>An expanding translucent sphere: reads as the volume a blast covers.</summary>
        private void AddShell(double x, double y, double z, double r0, double r1, double life, uint color, double opacity)
        {
            int at = 0;
            for (int i = 0; i < shells.Length; i++)
            {
                if (!shells[i].Active)
                {
                    at = i;
                    break;
                }
            }
            Rgb3 c = Looks.Rgb(color);
            Shell s;
            s.X = x;
            s.Y = y;
            s.Z = z;
            s.R = c.R;
            s.G = c.G;
            s.B = c.B;
            s.Age = 0;
            s.Life = life;
            s.R0 = r0;
            s.R1 = r1;
            s.Opacity = opacity;
            s.Active = true;
            shells[at] = s;
        }

        /// <summary>A ring of light racing outwards across the ground from a point; the terrain shader draws it.</summary>
        private void AddGroundRing(Vec3 pos, double r0, double r1, double life, uint color, double strength)
        {
            if (groundRingCount >= TerrainRings)
            {
                for (int i = 1; i < groundRingCount; i++) groundRings[i - 1] = groundRings[i];
                groundRingCount--;
            }
            Rgb3 c = Looks.Rgb(color);
            GroundRing g;
            g.X = pos.X;
            g.Y = pos.Y;
            g.Z = pos.Z;
            g.R = Looks.SrgbToLinear(c.R) * strength;
            g.G = Looks.SrgbToLinear(c.G) * strength;
            g.B = Looks.SrgbToLinear(c.B) * strength;
            g.Age = 0;
            g.Life = life;
            g.R0 = r0;
            g.R1 = r1;
            g.Width = Math.Max(0.25, r1 * 0.1);
            groundRings[groundRingCount++] = g;
        }

        // --- the effects themselves -----------------------------------------------

        /// <summary>
        /// Blast orb bursting. `splashRadius` sizes the ring and shell so the damage area is readable.
        /// Every burst and wake takes a colour: whose shot it was.
        /// </summary>
        /// <remarks>`weight` is more than 1 for a Heavy's: more of everything, and all of it there for longer.</remarks>
        public void Blast(Vec3 pos, Vec3 normal, bool onSurface, double splashRadius, Rgb3? color = null, double weight = 1)
        {
            var tint = new Recast(color);
            double nx = normal.X;
            double ny = normal.Y;
            double nz = normal.Z;
            // Lift the burst off the surface a little.
            double cx = pos.X + nx * 0.3;
            double cy = pos.Y + ny * 0.3;
            double cz = pos.Z + nz * 0.3;
            double scale = Math.Max(1, splashRadius / 3.75);

            Rgba glow = tint.Of(2.6, 1.7, 0.8, 1);
            AddLight(cx, cy, cz, glow.R, glow.G, glow.B, 14 * scale * weight, 0.55 * weight);

            // Core flash.
            Additive.Spawn(cx, cy, cz, 0, 0, 0, 0.13 * weight, 3 * scale, 6.5 * scale * weight, new Rgba(1, 0.96, 0.85, 1));
            // Blooms of light swelling outwards.
            double dx;
            double dy;
            double dz;
            int blooms = (int)(16 * weight);
            for (int i = 0; i < blooms; i++)
            {
                Hemi(nx, ny, nz, 1, out dx, out dy, out dz);
                double s = Rand(1.5, 7) * scale;
                Additive.Spawn(
                    cx + dx * 0.2, cy + dy * 0.2, cz + dz * 0.2, dx * s, dy * s + 0.6, dz * s, Rand(0.22, 0.5) * weight, Rand(0.9, 1.6) * scale, Rand(2.0, 3.2) * scale,
                    tint.Of(1, 0.78, 0.4, 0.8), tint.Of(1, 0.45, 0.12, 0), 0, 3.2);
            }
            // Motes thrown clear, drifting down as they fade.
            int motes = (int)(28 * weight);
            for (int i = 0; i < motes; i++)
            {
                Hemi(nx, ny, nz, 1, out dx, out dy, out dz);
                double s = Rand(7, 22) * Math.Sqrt(scale) * weight;
                Additive.Spawn(cx, cy, cz, dx * s, dy * s + 2, dz * s, Rand(0.4, 1.1) * weight, Rand(0.12, 0.24) * weight, 0.03, tint.Of(1, 0.9, 0.6, 1), tint.Of(1, 0.5, 0.15, 0), 9, 1.4);
            }

            AddShell(cx, cy, cz, splashRadius * 0.25, splashRadius, 0.32 * weight, HexOf(color, 0xffb060), 0.55);
            if (onSurface) AddGroundRing(pos, 0.4, splashRadius, 0.36 * weight, HexOf(color, 0xffb868), 0.9);
            if (weight > 1.01)
            {
                // A second shell and a second ring behind the first, slower: the size of it stays to be seen.
                AddShell(cx, cy, cz, splashRadius * 0.1, splashRadius * 0.82, 0.62 * weight, HexOf(color, 0xffb060), 0.4);
                if (onSurface) AddGroundRing(pos, 0.4, splashRadius, 0.7 * weight, HexOf(color, 0xffb868), 0.6);
            }
        }

        public void PulseImpact(Vec3 pos, Vec3 normal, bool onSurface, double splashRadius, Rgb3? color = null)
        {
            var tint = new Recast(color);
            double x = pos.X;
            double y = pos.Y;
            double z = pos.Z;
            Rgba glow = tint.Of(0.35, 1.1, 1.3, 1);
            AddLight(x + normal.X * 0.2, y + normal.Y * 0.2, z + normal.Z * 0.2, glow.R, glow.G, glow.B, 5, 0.18);
            Additive.Spawn(x, y, z, 0, 0, 0, 0.1, 0.7, 1.5, tint.Of(0.7, 1, 1, 1));
            double dx;
            double dy;
            double dz;
            for (int i = 0; i < 7; i++)
            {
                Hemi(normal.X, normal.Y, normal.Z, 1, out dx, out dy, out dz);
                double s = Rand(2, 7);
                Additive.Spawn(x, y, z, dx * s, dy * s, dz * s, Rand(0.12, 0.3), Rand(0.16, 0.3), 0.04, tint.Of(0.4, 0.95, 1, 1), tint.Of(0.1, 0.4, 1, 0), 0, 4);
            }
            if (onSurface) AddGroundRing(pos, 0.12, Math.Max(splashRadius, 0.7), 0.18, HexOf(color, 0x58e8ff), 0.8);
        }

        /// <summary>
        /// A player going out, like a star: a blinding flash, a ball of their own light swelling and
        /// fading, long streaks thrown out in every direction, two shells racing outwards, and embers
        /// that hang and fall. Not to be missed. `hex` is their colour as displayed.
        /// </summary>
        public void StarBurst(Vec3 pos, uint hex, double radius)
        {
            double x = pos.X;
            double y = pos.Y;
            double z = pos.Z;
            Rgb3 c = Looks.Rgb(hex);
            // (As light, not as paint: this is what gives each burst its depth of colour.)
            double r = Looks.SrgbToLinear(c.R);
            double g = Looks.SrgbToLinear(c.G);
            double b = Looks.SrgbToLinear(c.B);
            AddLight(x, y, z, r * 2.4 + 1.2, g * 2.4 + 1.2, b * 2.4 + 1.2, 46, 0.9);
            // The flash, and the ball of light behind it.
            Additive.Spawn(x, y, z, 0, 0, 0, 0.22, radius * 5, radius * 26, new Rgba(1, 1, 1, 1));
            Additive.Spawn(x, y, z, 0, 0, 0, 0.7, radius * 6, radius * 20, new Rgba(r * 0.6 + 0.4, g * 0.6 + 0.4, b * 0.6 + 0.4, 0.9), new Rgba(r, g, b, 0));
            Additive.Spawn(x, y, z, 0, 0, 0, 1.3, radius * 10, radius * 30, new Rgba(r, g, b, 0.35), new Rgba(r, g, b, 0));
            // Streaks: each a string of motes flung out along one line, the furthest the fastest.
            double dx;
            double dy;
            double dz;
            for (int i = 0; i < 14; i++)
            {
                Hemi(0, 1, 0, 1, out dx, out dy, out dz);
                if (random.NextDouble() < 0.5) dy = -dy;
                double reach = Rand(26, 60);
                for (int k = 1; k <= 9; k++)
                {
                    double s = (reach * k) / 9;
                    Additive.Spawn(
                        x, y, z, dx * s, dy * s, dz * s, Rand(0.5, 0.8), 1.1 - k * 0.07, 0.1, new Rgba(r * 0.5 + 0.5, g * 0.5 + 0.5, b * 0.5 + 0.5, 1), new Rgba(r, g, b, 0),
                        0, 2.2);
                }
            }
            // Embers.
            for (int i = 0; i < 70; i++)
            {
                Hemi(0, 1, 0, 1, out dx, out dy, out dz);
                if (random.NextDouble() < 0.5) dy = -dy;
                double s = Rand(6, 30);
                Additive.Spawn(
                    x + dx * radius, y + dy * radius, z + dz * radius, dx * s, dy * s + 4, dz * s, Rand(0.8, 2.2), Rand(0.3, 0.7), 0.05,
                    new Rgba(r * 0.7 + 0.3, g * 0.7 + 0.3, b * 0.7 + 0.3, 1), new Rgba(r, g, b, 0), 9, 1.1);
            }
            AddShell(x, y, z, radius, radius * 9, 0.4, 0xffffff, 0.8);
            AddShell(x, y, z, radius * 2, radius * 16, 0.75, hex, 0.6);
            AddGroundRing(pos, 1, 30, 0.7, hex, 1.1);
        }

        /// <summary>Someone appearing: a shell of their colour closing in on where they are.</summary>
        public void BotSpawn(Vec3 pos, uint hex, double radius)
        {
            AddShell(pos.X, pos.Y, pos.Z, radius * 2.8, radius, 0.32, hex, 0.6);
        }

        /// <summary>The wake a blast orb leaves; called at even spacing along its path.</summary>
        public void BlastTrail(double x, double y, double z, Rgb3? color = null)
        {
            var tint = new Recast(color);
            Additive.Spawn(
                x + Rand(-0.05, 0.05), y + Rand(-0.05, 0.05), z + Rand(-0.05, 0.05), 0, 0, 0, Rand(0.22, 0.4), 0.55, 0.08, tint.Of(1, 0.72, 0.32, 0.55),
                tint.Of(1, 0.35, 0.08, 0));
        }

        public void OrbTrail(double x, double y, double z, Rgb3? color = null)
        {
            var tint = new Recast(color);
            Additive.Spawn(x, y, z, 0, 0, 0, 0.1, 0.3, 0.08, tint.Of(0.25, 0.85, 1, 0.5), tint.Of(0.05, 0.3, 1, 0));
        }

        /// <summary>Sand lit up and thrown aside by something skiing: (x, y, z) is the contact point.</summary>
        public void SkiSpray(double x, double y, double z, double vx, double vy, double vz, double r, double g, double b)
        {
            double speed = M.Hypot(vx, vy, vz);
            double side = (random.NextDouble() < 0.5 ? -1.0 : 1.0) * Rand(0.15, 0.5);
            // Thrown sideways and a little up, carried along at a fraction of our speed.
            double sx = (-vz / (speed == 0 ? 1 : speed)) * side;
            double sz = (vx / (speed == 0 ? 1 : speed)) * side;
            Additive.Spawn(
                x + sx * 0.6, y + 0.08, z + sz * 0.6, vx * 0.35 + sx * speed * 0.25, vy * 0.35 + Rand(0.6, 2.4), vz * 0.35 + sz * speed * 0.25, Rand(0.25, 0.6),
                Rand(0.12, 0.26), 0.03, new Rgba(r, g, b, 0.75), new Rgba(r * 0.6, g * 0.6, b * 0.6, 0), 5, 1.2);
        }

        /// <summary>Light pouring out of a booster, straight down from (x, y, z).</summary>
        public void BoostExhaust(double x, double y, double z, double vx, double vy, double vz, double r, double g, double b)
        {
            Additive.Spawn(
                x + Rand(-0.15, 0.15), y, z + Rand(-0.15, 0.15), vx * 0.5 + Rand(-1, 1), vy * 0.5 - Rand(7, 12), vz * 0.5 + Rand(-1, 1), Rand(0.18, 0.4), Rand(0.35, 0.6),
                0.06, new Rgba(r, g, b, 0.7), new Rgba(r * 0.5, g * 0.5, b * 0.5, 0), 0, 1.5);
        }

        public void Update(double dt, Vec3 cameraPos)
        {
            Additive.Update(dt);
            Solid.Update(dt);

            for (int i = 0; i < lightSlots; i++)
            {
                if (lights[i].Life > 0) lights[i].Life -= dt;
            }
            UploadLights(cameraPos);

            ShellCount = 0;
            for (int i = 0; i < shells.Length; i++)
            {
                if (!shells[i].Active) continue;
                shells[i].Age += dt;
                Shell s = shells[i];
                double t = s.Age / s.Life;
                if (t >= 1)
                {
                    shells[i].Active = false;
                    continue;
                }
                // Fast out, slow in.
                double e = 1 - (1 - t) * (1 - t) * (1 - t);
                double radius = s.R0 + (s.R1 - s.R0) * e;
                double opacity = s.Opacity * (1 - t) * (1 - t);
                ShellInstances[ShellCount].PosRadius = new Float4(s.X, s.Y, s.Z, radius);
                ShellInstances[ShellCount].Color = new Float4(s.R, s.G, s.B, opacity);
                ShellCount++;
            }

            for (int i = groundRingCount - 1; i >= 0; i--)
            {
                groundRings[i].Age += dt;
                if (groundRings[i].Age >= groundRings[i].Life)
                {
                    for (int j = i + 1; j < groundRingCount; j++) groundRings[j - 1] = groundRings[j];
                    groundRingCount--;
                }
            }
            RingCount = Math.Min(groundRingCount, TerrainRings);
            for (int i = 0; i < TerrainRings; i++)
            {
                if (i >= groundRingCount)
                {
                    RingPos[i] = new Float4(0f, -1e4f, 0f, 0f);
                    RingCol[i] = new Float4(0f, 0f, 0f, 1f);
                    continue;
                }
                GroundRing g = groundRings[i];
                double t = g.Age / g.Life;
                double e = 1 - (1 - t) * (1 - t) * (1 - t);
                double fade = (1 - t) * (1 - t);
                RingPos[i] = new Float4(g.X, g.Y, g.Z, g.R0 + (g.R1 - g.R0) * e);
                RingCol[i] = new Float4(g.R * fade, g.G * fade, g.B * fade, g.Width);
            }
        }
    }
}
