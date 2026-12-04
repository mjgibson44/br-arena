// What the Gorbs are and what they build, as things to see (see Sim/Gorb.cs).
//
//   a Gorb        a great cloud of light in its team's colour, low over the field; it flares red
//                 where it is stinging the other side, and green where it is healing its own
//   a turret      a pillar with a turning head of its team's colour; a streak of light when it fires
//   a healer      a stone of green light turning over a little plinth, a ring of light round as far
//                 as it reaches, and threads of green to whoever it is healing
//   a wall        stone in its team's colour, drawn with what is built on the map, with a line of
//                 its colour along the top of each long side, so that from above it is plain which way it lies
//   a boost pad   a disc of light with three arrowheads hovering over it, one after another, all
//                 pointing the way it throws you
//   black hole    a dark heart ringed by light, with sparks spiralling in to it
//   the laser     a pulsing disc on the ground, just as wide as the beam will be, and a ring closing
//                 in on it, for a good second and a half; then a great column of light
//
// Where the player's cursor is, as the Gorb, what they have chosen is shown as it would be: white
// where it can go, red where it cannot.

using System;
using Pit.Sim;

namespace Pit.App
{
    public static class GorbViews
    {
        private const int CloudPuffs = 34;
        private const int PadLights = 24;
        private const int RangeLights = 48;

        /// <summary>Where each puff of a cloud is, round its middle: across, up and down, and how big. Worked out once.</summary>
        private static readonly double[] puffs = Puffs();

        private static double[] Puffs()
        {
            var p = new double[CloudPuffs * 4];
            var r = new Random(23);
            for (int i = 0; i < CloudPuffs; i++)
            {
                double a = r.NextDouble() * Math.PI * 2;
                double d = Math.Sqrt(r.NextDouble()) * World.CloudRadius;
                p[i * 4] = Math.Cos(a) * d;
                p[i * 4 + 1] = (r.NextDouble() - 0.5) * World.CloudDepth;
                p[i * 4 + 2] = Math.Sin(a) * d;
                p[i * 4 + 3] = 12 + r.NextDouble() * 14;
            }
            return p;
        }

        /// <summary>What the player's cursor is doing, when they are a Gorb: where it points on the ground, whether there is anything to point at, and whether what is chosen can go there.</summary>
        public struct Cursor
        {
            public bool Shown;
            public double X, Y, Z;
            public bool Ok;
            public GorbTool Tool;
            public double Yaw;
        }

        /// <summary>Call after the bots' views are worked out for the frame: what is built is drawn with them.</summary>
        public static void Draw(World world, double alpha, Vec3 eye, Effects effects, BotViews bots, Cursor cursor)
        {
            GorbState[] gorbs = world.Gorbs;
            if (gorbs == null) return;
            double time = world.Time;
            ParticleSystem glows = effects.Additive;

            // --- the clouds ---
            for (int k = 0; k < gorbs.Length; k++)
            {
                GorbState g = gorbs[k];
                Rgb3 c = Looks.Rgb(Looks.TeamHex[k]);
                double x = g.PrevX + (g.X - g.PrevX) * alpha;
                double z = g.PrevZ + (g.Z - g.PrevZ) * alpha;
                bool mine = k == 0 && world.PlayerGorb;
                // (Your own, seen from above it, lighter: the field under it shows through.)
                double strength = mine ? 0.11 : 0.2;
                // Flaring where it is doing something to somebody.
                Rgb3 flare = g.Stinging ? Sting : Mend;
                double flaring = g.Stinging || g.Mending ? 0.35 + 0.25 * Math.Sin(time * 9) : 0;
                for (int i = 0; i < CloudPuffs; i++)
                {
                    // Each puff swells and settles in its own time.
                    double breathe = 1 + 0.12 * Math.Sin(time * 0.6 + i * 1.9);
                    double px = x + puffs[i * 4] + Math.Sin(time * 0.25 + i) * 2;
                    double py = world.CloudY + puffs[i * 4 + 1];
                    double pz = z + puffs[i * 4 + 2];
                    // Whiter in the middle, its own colour out at the edges.
                    double edge = Math.Min(1, Math.Sqrt(puffs[i * 4] * puffs[i * 4] + puffs[i * 4 + 2] * puffs[i * 4 + 2]) / World.CloudRadius);
                    double w = 0.5 * (1 - edge);
                    double r = c.R + (1 - c.R) * w;
                    double gg = c.G + (1 - c.G) * w;
                    double b = c.B + (1 - c.B) * w;
                    if (flaring > 0 && i % 3 == 0)
                    {
                        r += (flare.R - r) * flaring;
                        gg += (flare.G - gg) * flaring;
                        b += (flare.B - b) * flaring;
                    }
                    glows.Sprite(px, py, pz, puffs[i * 4 + 3] * breathe, r, gg, b, strength);
                }
                if (mine)
                {
                    // How far it can reach, for whoever is at its controls.
                    for (int i = 0; i < RangeLights; i++)
                    {
                        double a = (double)i / RangeLights * Math.PI * 2;
                        double lx = x + Math.Cos(a) * World.GorbReach;
                        double lz = z + Math.Sin(a) * World.GorbReach;
                        glows.Sprite(lx, world.GroundAt(lx, lz) + 1, lz, 3.5, c.R, c.G, c.B, 0.25);
                    }
                }
                Laser(world, g, c, effects, bots);
                Hole(world, g, c, effects, bots, eye);
            }

            // --- what they have built ---
            bool walls = false;
            for (int i = 0; i < world.Builds.Count; i++)
            {
                Build b = world.Builds[i];
                if (!b.Active) continue;
                Rgb3 c = Looks.Rgb(Looks.TeamHex[b.Team]);
                double x = b.Pos.X;
                double y = b.Pos.Y;
                double z = b.Pos.Z;
                // Rising out of the ground as it is made.
                double made = Math.Min(1, (time - b.BuiltAt) / 0.6);
                // Hurt: it flickers, the more the nearer it is to falling.
                double hurt = 1 - b.Health / b.MaxHealth;
                double steady = hurt > 0.5 ? 0.75 + 0.25 * Math.Sin(time * (10 + hurt * 20) + i) : 1;
                switch (b.Kind)
                {
                    case GorbTool.Turret:
                        Turret(world, b, c, made, steady, effects, bots, eye);
                        break;
                    case GorbTool.Healer:
                        Healer(world, b, c, made, steady, i, effects, bots, eye);
                        break;
                    case GorbTool.Wall:
                        walls = true;
                        WallEdges(world, b, c, steady * made, glows);
                        break;
                    case GorbTool.Pad:
                        Pad(b.Pos.X, b.Pos.Y, b.Pos.Z, b.Yaw, c, steady * made, time + i, effects, bots, eye, false);
                        break;
                }
            }
            bots.SetWalls(world, walls);

            // --- where the player's cursor is ---
            if (cursor.Shown) Ghost(world, cursor, effects, bots, eye);
        }

        private static readonly Rgb3 Stone = new Rgb3(0.5, 0.53, 0.62);
        private static readonly Rgb3 Mend = new Rgb3(0.45, 1.0, 0.55);
        private static readonly Rgb3 Sting = new Rgb3(1.0, 0.32, 0.22);
        private static readonly Rgb3 Refused = new Rgb3(1.0, 0.3, 0.25);
        private static readonly Rgb3 Dark = new Rgb3(0.05, 0.02, 0.1);

        private static Rgb3 Scale(Rgb3 c, double k)
        {
            return new Rgb3(c.R * k, c.G * k, c.B * k);
        }

        private static Rgb3 Mix(Rgb3 a, Rgb3 b, double t, double k)
        {
            return new Rgb3((a.R + (b.R - a.R) * t) * k, (a.G + (b.G - a.G) * t) * k, (a.B + (b.B - a.B) * t) * k);
        }

        /// <summary>A ring of lights lying on the ground.</summary>
        private static void GroundRing(World world, ParticleSystem glows, double x, double z, double radius, int n, double size, Rgb3 c, double a, double turn)
        {
            for (int s = 0; s < n; s++)
            {
                double t = (double)s / n * Math.PI * 2 + turn;
                double lx = x + Math.Cos(t) * radius;
                double lz = z + Math.Sin(t) * radius;
                glows.Sprite(lx, world.GroundAt(lx, lz) + 0.7, lz, size, c.R, c.G, c.B, a);
            }
        }

        // --- turrets ---

        private static void Turret(World world, Build b, Rgb3 c, double made, double steady, Effects effects, BotViews bots, Vec3 eye)
        {
            double time = world.Time;
            double x = b.Pos.X;
            double y = b.Pos.Y;
            double z = b.Pos.Z;
            double sink = (1 - made) * World.TurretHeight;
            bots.Prop(6, x, y + 2.1 - sink, z, 0.72, 0, Stone, 1.5, 0.1, eye);
            double turn = b.ShotTo.X != 0 || b.ShotTo.Z != 0 ? Math.Atan2(-(b.ShotTo.X - x), -(b.ShotTo.Z - z)) : time;
            bots.Prop(2, x, y + World.TurretHeight - sink, z, 1.05, turn, Scale(c, steady), 3, 0.35, eye);
            // A streak of light, the instant it fires.
            double since = time - b.ShotAt;
            if (since < 0 || since >= 0.09) return;
            ParticleSystem glows = effects.Additive;
            double fy = y + World.TurretHeight;
            double dx = b.ShotTo.X - x;
            double dy = b.ShotTo.Y - fy;
            double dz = b.ShotTo.Z - z;
            double len = M.Hypot(dx, dy, dz);
            int n = Math.Min(60, (int)(len / 1.5) + 1);
            double fade = 1 - since / 0.09;
            for (int s = 0; s <= n; s++)
            {
                double u = (double)s / n;
                glows.Sprite(x + dx * u, fy + dy * u, z + dz * u, 0.9, c.R, c.G, c.B, 0.6 * fade);
            }
            effects.FrameLight(x, fy, z, c.R * 0.6, c.G * 0.6, c.B * 0.6, 8);
        }

        // --- healing stations ---

        private static void Healer(World world, Build b, Rgb3 c, double made, double steady, int i, Effects effects, BotViews bots, Vec3 eye)
        {
            double time = world.Time;
            ParticleSystem glows = effects.Additive;
            double x = b.Pos.X;
            double y = b.Pos.Y;
            double z = b.Pos.Z;
            double rise = (1 - made) * World.HealerHeight;
            // A little plinth in its side's colour...
            bots.Prop(1, x, y + 0.5 - rise, z, 0.9, time * 0.1, Mix(Stone, c, 0.35, 1), 1.2, 0.1, eye);
            // ...and over it a stone of green light, turning and bobbing.
            double hy = y + World.HealerHeight + 0.6 - rise + Math.Sin(time * 1.6 + i) * 0.35;
            bots.Prop(3, x, hy, z, 1.3, time * 0.7, Scale(Mend, steady), 7, b.Healing ? 0.8 : 0.55, eye);
            effects.FrameLight(x, hy, z, Mend.R * 0.35, Mend.G * 0.35, Mend.B * 0.35, 10);
            // The ground it reaches, lit; and the edge of it, a ring of light that turns.
            double lit = b.Healing ? 0.22 : 0.13;
            bots.Pool(x, y + 0.2, z, 0, 1, 0, World.HealRadius * 2.2, Mend.R * lit, Mend.G * lit, Mend.B * lit);
            GroundRing(world, glows, x, z, World.HealRadius, PadLights * 2, 1.5, Mend, 0.55 * made, time * 0.2);
            // Three motes going round it, whatever it is doing.
            for (int s = 0; s < 3; s++)
            {
                double a = time * 1.8 + s * Math.PI * 2 / 3;
                glows.Sprite(x + Math.Cos(a) * 1.8, hy + Math.Sin(time * 2.4 + s) * 0.6, z + Math.Sin(a) * 1.8, 0.7, Mend.R, Mend.G, Mend.B, 0.8 * made);
            }
            if (!b.Healing) return;
            // Threads of green to whoever it is mending.
            for (int t = 0; t < world.Targets.Count; t++)
            {
                Target who = world.Targets[t];
                if (who.Body == null || !who.Alive || who.Health >= who.MaxHealth || world.SideOf(who.Id) != b.Team) continue;
                if (M.Hypot(who.Pos.X - x, who.Pos.Z - z) > World.HealRadius || Math.Abs(who.Pos.Y - y) > 12) continue;
                Thread(glows, x, hy, z, who.Pos.X, who.Pos.Y, who.Pos.Z, time);
            }
            PlayerState p = world.Player;
            if (b.Team == 0 && world.PlayerUp && p.Health < p.MaxHealth)
            {
                Vec3 o = p.Origin;
                double py = o.Y + world.EyeHeight() - 0.8;
                if (M.Hypot(o.X - x, o.Z - z) <= World.HealRadius && Math.Abs(o.Y - y) <= 12) Thread(glows, x, hy, z, o.X, py, o.Z, time);
            }
        }

        /// <summary>A thread of green light from a healer to someone, with beads running along it.</summary>
        private static void Thread(ParticleSystem glows, double x0, double y0, double z0, double x1, double y1, double z1, double time)
        {
            double len = M.Hypot(x1 - x0, y1 - y0, z1 - z0);
            int n = Math.Min(24, (int)(len / 0.8) + 1);
            for (int s = 0; s <= n; s++)
            {
                double u = (double)s / n;
                double bead = 0.5 + 0.5 * Math.Sin((u * 6 - time * 8) * Math.PI);
                glows.Sprite(x0 + (x1 - x0) * u, y0 + (y1 - y0) * u, z0 + (z1 - z0) * u, 0.35 + bead * 0.3, Mend.R, Mend.G, Mend.B, 0.25 + 0.35 * bead);
            }
        }

        // --- walls ---

        /// <summary>A line of its colour along the top of each long side: from above it is plain which way it lies.</summary>
        private static void WallEdges(World world, Build b, Rgb3 c, double k, ParticleSystem glows)
        {
            Block bl = b.Block;
            if (bl == null) return;
            for (int side = -1; side <= 1; side += 2)
            {
                for (int s = -8; s <= 8; s++)
                {
                    double wx, wz;
                    bl.ToWorld(s * bl.HalfX / 8, side * bl.HalfZ, out wx, out wz);
                    glows.Sprite(wx, bl.Top + 0.15, wz, 1.2, c.R, c.G, c.B, 0.85 * k);
                }
            }
        }

        // --- boost pads ---

        /// <summary>
        /// A disc of light with three arrowheads hovering over it, coming on one after another the
        /// way it throws you. `ghost`: as the cursor shows it, before it is built.
        /// </summary>
        private static void Pad(double x, double y, double z, double yaw, Rgb3 c, double k, double time, Effects effects, BotViews bots, Vec3 eye, bool ghost)
        {
            ParticleSystem glows = effects.Additive;
            double fx = -Math.Sin(yaw);
            double fz = -Math.Cos(yaw);
            // The disc.
            for (int s = 0; s < PadLights; s++)
            {
                double a = (double)s / PadLights * Math.PI * 2 + time * 0.6;
                glows.Sprite(x + Math.Cos(a) * World.PadRadius, y + 0.4, z + Math.Sin(a) * World.PadRadius, 1.3, c.R, c.G, c.B, 0.75 * k);
            }
            if (!ghost) bots.Pool(x, y + 0.2, z, 0, 1, 0, World.PadRadius * 3.2, c.R * 0.18 * k, c.G * 0.18 * k, c.B * 0.18 * k);
            // The arrowheads: a pyramid tipped over onto its side, its point the way it throws.
            // (Turned about the level axis across the way it points, by a quarter: up becomes forwards.)
            double ax = fz;
            double az = -fx;
            double h = Math.Sqrt(0.5);
            var tip = new Float4(ax * h, 0, az * h, h);
            for (int s = 0; s < 3; s++)
            {
                double along = (s - 1) * 3.4;
                // One after another, running forwards.
                double lit = 0.35 + 0.65 * Math.Max(0, Math.Sin((time * 2.2 - s * 0.33) * Math.PI));
                double ay = y + 1.3 + Math.Sin(time * 3 + s) * 0.15;
                if (ghost)
                {
                    // (A ghost is drawn in light, not in solids.)
                    Chevron(glows, x + fx * along, ay, z + fz * along, fx, fz, c, 0.7 * k);
                }
                else
                {
                    // (And on the ground under it, a chevron of light the same way.)
                    Chevron(glows, x + fx * along, y + 0.5, z + fz * along, fx, fz, c, 0.5 * lit * k);
                    bots.Solid(0, x + fx * along, ay, z + fz * along, 1.6, tip, Scale(c, 0.45 + 0.55 * lit), 2.2, 0.45 * lit * k, 0.25 * lit, eye);
                }
            }
        }

        /// <summary>A chevron of lights pointing (fx, fz).</summary>
        private static void Chevron(ParticleSystem glows, double x, double y, double z, double fx, double fz, Rgb3 c, double a)
        {
            double rx = -fz;
            double rz = fx;
            for (int s = -3; s <= 3; s++)
            {
                double back = Math.Abs(s) * 0.8;
                glows.Sprite(x + fx * (1.3 - back) + rx * s * 0.65, y, z + fz * (1.3 - back) + rz * s * 0.65, 1.0, c.R, c.G, c.B, a);
            }
        }

        // --- what the cursor shows ---

        private static void Ghost(World world, Cursor cursor, Effects effects, BotViews bots, Vec3 eye)
        {
            double time = world.Time;
            ParticleSystem glows = effects.Additive;
            Rgb3 c = cursor.Ok ? Rgb3.White : Refused;
            switch (cursor.Tool)
            {
                case GorbTool.Wall:
                {
                    // Its outline, as it will stand: long, and thin.
                    double ax = Math.Cos(cursor.Yaw);
                    double az = -Math.Sin(cursor.Yaw);
                    double bx = Math.Sin(cursor.Yaw);
                    double bz = Math.Cos(cursor.Yaw);
                    double L = World.WallHalfLength;
                    double T = World.WallHalfThick;
                    for (int s = -14; s <= 14; s++)
                    {
                        double u = s / 14.0 * L;
                        for (int side = -1; side <= 1; side += 2)
                        {
                            double lx = cursor.X + ax * u + bx * T * side;
                            double lz = cursor.Z + az * u + bz * T * side;
                            glows.Sprite(lx, world.GroundAt(lx, lz) + 1, lz, 1.1, c.R, c.G, c.B, 0.7);
                        }
                    }
                    for (int s = -2; s <= 2; s++)
                    {
                        for (int end = -1; end <= 1; end += 2)
                        {
                            double lx = cursor.X + ax * L * end + bx * T * s / 2;
                            double lz = cursor.Z + az * L * end + bz * T * s / 2;
                            glows.Sprite(lx, world.GroundAt(lx, lz) + 1, lz, 1.1, c.R, c.G, c.B, 0.7);
                        }
                    }
                    break;
                }
                case GorbTool.Pad:
                    Pad(cursor.X, cursor.Y, cursor.Z, cursor.Yaw, c, 1, time, effects, bots, eye, true);
                    break;
                case GorbTool.Healer:
                    GroundRing(world, glows, cursor.X, cursor.Z, World.HealRadius, RangeLights, 1.3, c, 0.55, time * 0.5);
                    break;
                case GorbTool.Turret:
                    GroundRing(world, glows, cursor.X, cursor.Z, 3, 16, 1.3, c, 0.7, time * 0.5);
                    GroundRing(world, glows, cursor.X, cursor.Z, World.TurretRange, RangeLights * 2, 1.6, c, 0.2, 0);
                    break;
                case GorbTool.BlackHole:
                    GroundRing(world, glows, cursor.X, cursor.Z, World.HoleRadius, RangeLights, 1.6, c, 0.5, -time * 0.8);
                    GroundRing(world, glows, cursor.X, cursor.Z, World.HoleCore, 12, 1.3, c, 0.7, time);
                    break;
                default:
                    GroundRing(world, glows, cursor.X, cursor.Z, World.LaserRadius, 32, 1.4, c, 0.6, time * 0.5);
                    break;
            }
        }

        // --- the laser ---

        /// <summary>A Gorb's laser: gathering, and then burning.</summary>
        private static void Laser(World world, GorbState g, Rgb3 c, Effects effects, BotViews bots)
        {
            double time = world.Time;
            if (!g.Lasering(time)) return;
            ParticleSystem glows = effects.Additive;
            double x = g.LaserX;
            double z = g.LaserZ;
            double ground = world.GroundAt(x, z);
            double top = world.CloudY;
            if (time < g.LaserFrom)
            {
                // Gathering: where it will strike, just as wide as it will be, beating faster and
                // faster; a ring closing in on that; and a thread down from the cloud, thickening.
                double left = (g.LaserFrom - time) / World.LaserGather;
                double beat = 0.5 + 0.5 * Math.Sin(time * (10 + (1 - left) * 30));
                GroundRing(world, glows, x, z, World.LaserRadius, 40, 1.6, c, 0.6 + 0.4 * beat, time);
                GroundRing(world, glows, x, z, World.LaserRadius * 0.55, 24, 1.3, c, 0.35 + 0.3 * beat, -time * 2);
                GroundRing(world, glows, x, z, World.LaserRadius * (1 + left * 2.5), 40, 1.4, Rgb3.White, 0.6, -time * 3);
                double fill = 0.1 + 0.12 * beat + 0.15 * (1 - left);
                bots.Pool(x, ground + 0.3, z, 0, 1, 0, World.LaserRadius * 2.6, c.R * fill, c.G * fill, c.B * fill);
                double thick = 0.8 + (1 - left) * 2.2;
                for (double y = ground; y < top; y += 4) glows.Sprite(x, y, z, thick, c.R, c.G, c.B, 0.25 + 0.25 * beat);
                effects.FrameLight(x, ground + 3, z, c.R * 0.6 * beat, c.G * 0.6 * beat, c.B * 0.6 * beat, World.LaserRadius * 2.5);
                return;
            }
            // Burning: a white-hot core in a sleeve of its colour, and light all round where it strikes.
            double fade = Math.Min(1, (g.LaserUntil - time) / 0.25);
            double wobble = 1 + 0.08 * Math.Sin(time * 30);
            for (double y = ground; y < top; y += 3)
            {
                glows.Sprite(x, y, z, World.LaserRadius * 1.6 * wobble, c.R, c.G, c.B, 0.18 * fade);
                glows.Sprite(x, y, z, World.LaserRadius * 0.6 * wobble, 1, 1, 1, 0.3 * fade);
            }
            GroundRing(world, glows, x, z, World.LaserRadius, 40, 2, Rgb3.White, 0.8 * fade, time * 4);
            for (int s = 0; s < 6; s++)
            {
                double a = time * 9 + s * 1.05;
                double r = World.LaserRadius * (0.4 + 0.6 * ((time * 3 + s * 0.3) % 1));
                glows.Sprite(x + Math.Cos(a) * r, ground + 1.5, z + Math.Sin(a) * r, 3, 1, 0.95, 0.85, 0.6 * fade);
            }
            effects.FrameLight(x, ground + 4, z, (c.R + 1) * 0.9 * fade, (c.G + 1) * 0.9 * fade, (c.B + 1) * 0.9 * fade, 40);
        }

        // --- the black hole ---

        private static void Hole(World world, GorbState g, Rgb3 c, Effects effects, BotViews bots, Vec3 eye)
        {
            double time = world.Time;
            if (!g.Holing(time)) return;
            ParticleSystem glows = effects.Additive;
            double x = g.HoleX;
            double y = g.HoleY;
            double z = g.HoleZ;
            double age = time - g.HoleFrom;
            double left = g.HoleUntil - time;
            // Opening, and closing.
            double k = Math.Min(1, Math.Min(age / 0.4, left / 0.4));
            // The heart: dark, ringed by its colour.
            bots.Prop(BodyShapes.Round, x, y, z, World.HoleCore * 0.55 * k, 0, Dark, World.HoleCore * 1.8, 0.9 * k, eye);
            for (int s = 0; s < 28; s++)
            {
                double a = (double)s / 28 * Math.PI * 2 + time * 3;
                glows.Sprite(x + Math.Cos(a) * World.HoleCore * k, y, z + Math.Sin(a) * World.HoleCore * k, 1.1, c.R + (1 - c.R) * 0.4, c.G + (1 - c.G) * 0.4, c.B + (1 - c.B) * 0.4, 0.8 * k);
            }
            // How far it pulls from, on the ground.
            GroundRing(world, glows, x, z, World.HoleRadius, 56, 1.3, c, 0.35 * k, -time * 0.4);
            // Sparks drawn in along a spiral, faster as they near the heart.
            for (int s = 0; s < 40; s++)
            {
                double u = ((s * 0.618 + time * 0.45) % 1);
                double r = World.HoleRadius * (1 - u) + World.HoleCore * u;
                double a = s * 2.4 + u * 7 + time * (1 + u * 3);
                double sy = y + (1 - u) * Math.Sin(s * 1.3) * 6;
                glows.Sprite(x + Math.Cos(a) * r, sy, z + Math.Sin(a) * r, 0.6 + u * 0.8, c.R + (1 - c.R) * u, c.G + (1 - c.G) * u, c.B + (1 - c.B) * u, (0.25 + 0.55 * u) * k);
            }
            effects.FrameLight(x, y, z, c.R * 0.5 * k, c.G * 0.5 * k, c.B * 0.5 * k, 20);
        }
    }
}
