// "Frontier": the ground the two team games are played on, and what is built on it.
//
// A bowl of dunes like the Dune Sea's, with no pit in the middle of it: the floor rolls from one
// end to the other, and the wall at the edge hands your speed back. Each team has a base at its
// end, on a low plateau levelled for it: a stepped stone keep with a ramp up its front, the stand
// in front of that, a gate of two pylons and the bridge between them beyond the stand, and a wall
// on each flank. Out in the middle are things to fight over and to launch from.
//
// The ground is the same turned half way round: whatever one team has in front of it, the other
// has too. (Every height is the mean of the noise there and the noise at the opposite point, which
// is as smooth as the noise is.)
//
// Capture the flag is played on the smaller ground, sixteen a side; domination on the larger,
// thirty-two a side, with five places to hold.
//
// Everything here is made from this code alone, as the Dune Sea is. (The web version has none of it.)

using System;
using System.Collections.Generic;

namespace Pit.Sim
{
    public static class Frontier
    {
        private const double CellSize = 4;
        private const int Seed = 57;
        /// <summary>How high the middle of the dunes stands, how high the wall rises above that, and how far the desert beyond drops again.</summary>
        private const double Level = 40;
        private const double WallHeight = 200;
        private const double Beyond = 110;
        /// <summary>Blocks that stand on the ground go this far into it, so that none shows a gap beneath.</summary>
        private const double Sunk = 3;

        public const int CtfPerSide = 16;
        public const int DominationPerSide = 32;

        /// <summary>The two teams' colours, as light: blue and gold, which nobody's eyes confuse.</summary>
        public static readonly Rgb[] TeamLight = { new Rgb(0.24, 0.55, 1.0), new Rgb(1.0, 0.76, 0.1) };

        // What stands at a site.
        private const int KBase = 0;
        private const int KOutpost = 1;
        private const int KSkyway = 2;
        private const int KSpire = 3;
        private const int KStones = 4;
        private const int KDais = 5;

        /// <summary>Somewhere something is built: the ground is levelled for it.</summary>
        private sealed class Site
        {
            public int Kind;
            public double X, Z;
            /// <summary>Which way it faces (see Frame).</summary>
            public double Yaw;
            public int Team = -1;
            /// <summary>Domination: which of the places to hold this is, or -1.</summary>
            public int Point = -1;
            /// <summary>Level out to here, and back to the dunes this much further out.</summary>
            public double Radius, Falloff;
            /// <summary>How much higher than the dunes round about it is levelled.</summary>
            public double Lift;
            /// <summary>The height it is levelled to (above Level): worked out from the dunes.</summary>
            public double Height;
        }

        /// <summary>The numbers of one of the two grounds.</summary>
        private sealed class Plan
        {
            public int Cells;
            /// <summary>Where the dunes give way to the wall, where the wall crests, and where players are turned back.</summary>
            public double Floor, Rim, Play;
            /// <summary>Between these distances the ground settles to one level, for good.</summary>
            public double FlatStart, FlatEnd;
            public double BaseX;
            public int PerSide;
            public readonly List<Site> Sites = new List<Site>();

            /// <summary>A site, and the same thing at the opposite point of the map, facing the other way.</summary>
            public void Pair(int kind, double x, double z, double yaw, double radius, double falloff, double lift, int team = -1, int point = -1, int otherPoint = -1)
            {
                Sites.Add(new Site { Kind = kind, X = x, Z = z, Yaw = yaw, Radius = radius, Falloff = falloff, Lift = lift, Team = team, Point = point });
                Sites.Add(new Site { Kind = kind, X = -x, Z = -z, Yaw = yaw + Math.PI, Radius = radius, Falloff = falloff, Lift = lift, Team = team < 0 ? -1 : 1 - team, Point = otherPoint });
            }

            public void One(int kind, double yaw, double radius, double falloff, double lift, int point = -1)
            {
                Sites.Add(new Site { Kind = kind, X = 0, Z = 0, Yaw = yaw, Radius = radius, Falloff = falloff, Lift = lift, Point = point });
            }
        }

        private static Plan ctf;
        private static Plan domination;

        private static Plan PlanFor(GameMode mode)
        {
            const double quarter = Math.PI / 2;
            if (mode == GameMode.Domination)
            {
                if (domination == null)
                {
                    var p = new Plan { Cells = 840, Floor = 1060, Rim = 1390, Play = 1330, FlatStart = 1500, FlatEnd = 1620, BaseX = 900, PerSide = DominationPerSide };
                    p.Pair(KBase, -p.BaseX, 0, quarter, 124, 90, 5, 0);
                    // The five places, in the order they are lettered: the one nearest the first team's end, the two out to the sides, the middle, the far one.
                    p.Pair(KStones, -470, 0, quarter, 54, 56, 2, -1, 0, 4);
                    p.Pair(KDais, 0, 470, 0, 54, 56, 3, -1, 1, 3);
                    p.One(KOutpost, quarter, 74, 66, 2, 2);
                    p.Pair(KSpire, -520, -400, 0.6, 40, 46, 3);
                    p.Pair(KSkyway, -230, 260, quarter, 66, 56, 1);
                    Settle(p);
                    domination = p;
                }
                return domination;
            }
            if (ctf == null)
            {
                var p = new Plan { Cells = 720, Floor = 920, Rim = 1200, Play = 1140, FlatStart = 1310, FlatEnd = 1410, BaseX = 760, PerSide = CtfPerSide };
                p.Pair(KBase, -p.BaseX, 0, quarter, 124, 90, 5, 0);
                p.One(KOutpost, quarter, 74, 66, 2);
                p.Pair(KSkyway, -60, 300, quarter, 66, 56, 1);
                p.Pair(KSpire, -340, -200, 0.6, 40, 46, 3);
                Settle(p);
                ctf = p;
            }
            return ctf;
        }

        /// <summary>Work out what height each site is levelled to: the mean of the dunes it stands among, and a little more.</summary>
        private static void Settle(Plan p)
        {
            for (int i = 0; i < p.Sites.Count; i++)
            {
                Site s = p.Sites[i];
                double sum = Raw(s.X, s.Z);
                for (int k = 0; k < 8; k++)
                {
                    double a = (k / 8.0) * Math.PI * 2;
                    sum += Raw(s.X + Math.Cos(a) * s.Radius * 0.6, s.Z + Math.Sin(a) * s.Radius * 0.6);
                }
                s.Height = sum / 9 + s.Lift;
            }
        }

        private static double Smooth(double t)
        {
            double c = t < 0 ? 0 : t > 1 ? 1 : t;
            return c * c * (3 - 2 * c);
        }

        /// <summary>One lot of dunes: see DuneSea.DuneHeight, whose recipe this is without the pit.</summary>
        private static double Dunes(double x, double z)
        {
            double massif = (Noise.Noise2(x / 640, z / 640, Seed + 41) - 0.5) * 110;
            double u = x * 0.8 + z * 0.6 + (Noise.Noise2(x / 420, z / 420, Seed + 3) - 0.5) * 240;
            double w = -x * 0.6 + z * 0.8 + (Noise.Noise2(x / 380, z / 380, Seed + 5) - 0.5) * 180;
            double n = Noise.Noise2(u / 350, w / 225, Seed);
            double ridge = 2 * n - 1;
            double big = (1 - Math.Sqrt(ridge * ridge + 0.08)) * 88;
            double hills = (Noise.Fbm2(x / 170, z / 170, Seed + 11, 2) - 0.5) * 54;
            double swell = (Noise.Noise2(x / 56, z / 56, Seed + 19) - 0.5) * 3;
            double drama = 0.5 + 0.8 * Smooth(Noise.Noise2(x / 560, z / 560, Seed + 31) * 1.3 - 0.15);
            return massif + (big + hills) * drama + swell;
        }

        /// <summary>The dunes, the same turned half way round (and made up for what averaging two lots takes off them).</summary>
        private static double Raw(double x, double z)
        {
            return (Dunes(x, z) + Dunes(-x, -z)) * 0.5 * 1.3;
        }

        private static double HeightAt(Plan p, double x, double z)
        {
            double r = M.Hypot(x, z);
            double d = 0;
            if (r < p.Rim + 60)
            {
                d = Raw(x, z);
                for (int i = 0; i < p.Sites.Count; i++)
                {
                    Site s = p.Sites[i];
                    double dx = x - s.X;
                    double dz = z - s.Z;
                    double reach = s.Radius + s.Falloff;
                    if (dx > reach || dx < -reach || dz > reach || dz < -reach) continue;
                    double k = Smooth(1 - (Math.Sqrt(dx * dx + dz * dz) - s.Radius) / s.Falloff);
                    if (k > 0) d += (s.Height - d) * k;
                }
                // The wall is smooth, so that it works as a ramp.
                d *= 1 - Smooth((r - p.Floor + 60) / (p.Rim - p.Floor));
            }
            double wall = WallHeight * Smooth((r - p.Floor) / (p.Rim - p.Floor));
            double beyond = -Beyond * Smooth((r - p.Rim) / (p.FlatStart - p.Rim));
            double h = Level + d + wall + beyond;
            // Far outside the rim it is one level, and stays so: the renderer carries that on to the horizon.
            double flat = Smooth((r - p.FlatStart) / (p.FlatEnd - p.FlatStart));
            return h + (Level + WallHeight - Beyond - h) * flat;
        }

        public static Heightfield BuildTerrain(GameMode mode)
        {
            Plan p = PlanFor(mode);
            int cells = p.Cells;
            int n = cells + 1;
            var heights = new float[n * n];
            double origin = (-cells * CellSize) / 2;
            for (int j = 0; j < n; j++)
            {
                double z = origin + j * CellSize;
                for (int i = 0; i < n; i++) heights[j * n + i] = (float)HeightAt(p, origin + i * CellSize, z);
            }
            return new Heightfield(cells, CellSize, heights);
        }

        // --- building ----------------------------------------------------------------------------

        /// <summary>
        /// Where something is built: its own level ground, and which way it faces. Its parts are
        /// placed by how far to its right (x) and how far in front of it (z) they are, and by
        /// their height above its ground.
        /// </summary>
        private sealed class Frame
        {
            private readonly Solids solids;
            private readonly double x0, z0, yaw, cos, sin;
            /// <summary>The height of its ground.</summary>
            public readonly double G;
            /// <summary>
            /// Everything placed is this many times the size it is written as: what is built here is
            /// drawn up at the size a person would build it, and then made big enough to be
            /// something in a landscape crossed at sixty metres a second.
            /// </summary>
            public double Scale = Size;

            public Frame(Solids solids, double x, double z, double yaw, double ground)
            {
                this.solids = solids;
                x0 = x;
                z0 = z;
                this.yaw = yaw;
                cos = Math.Cos(yaw);
                sin = Math.Sin(yaw);
                G = ground;
            }

            public void At(double lx, double lz, out double x, out double z)
            {
                lx *= Scale;
                lz *= Scale;
                x = x0 + lx * cos + lz * sin;
                z = z0 - lx * sin + lz * cos;
            }

            /// <summary>The way a body faces to look out along this (see DuneSea: yaw 0 looks along -z).</summary>
            public double Facing
            {
                get { return M.Atan2(-sin, -cos); }
            }

            /// <summary>Something low enough to ski straight onto: as broad as it is written, times the scale, but no higher than written.</summary>
            public void Low(double lx, double lz, double halfX, double halfZ, double top, int kind)
            {
                double x, z;
                At(lx, lz, out x, out z);
                solids.Add(x, z, halfX * Scale, halfZ * Scale, G - Sunk, G + top, yaw, 0, kind);
            }

            /// <summary>A block standing on the ground, this tall.</summary>
            public void Box(double lx, double lz, double halfX, double halfZ, double top, int kind = Solids.Stone, double turn = 0)
            {
                Part(lx, lz, halfX, halfZ, -Sunk, top, kind, turn);
            }

            /// <summary>A block from `bottom` to `top` above the ground.</summary>
            public void Part(double lx, double lz, double halfX, double halfZ, double bottom, double top, int kind = Solids.Stone, double turn = 0)
            {
                double x, z;
                At(lx, lz, out x, out z);
                solids.Add(x, z, halfX * Scale, halfZ * Scale, G + bottom * Scale, G + top * Scale, yaw + turn, 0, kind);
            }

            /// <summary>
            /// A ramp, solid down to the ground, from `low` at one end up to `high` at the other.
            /// Unturned it climbs towards the front; turned by a quarter, towards the right; by a
            /// half, towards the back.
            /// </summary>
            public void Ramp(double lx, double lz, double halfX, double halfZ, double low, double high, double turn, int kind = Solids.Slab)
            {
                double x, z;
                At(lx, lz, out x, out z);
                solids.Add(x, z, halfX * Scale, halfZ * Scale, G - Sunk, G + high * Scale, yaw + turn, (high - low) * Scale, kind);
            }
        }

        /// <summary>How many times the size they are written as the things built here are.</summary>
        private const double Size = 1.5;
        /// <summary>How high the top of a flag stand is above its base's ground.</summary>
        private const double StandHeight = 1.0;
        /// <summary>The keep is this far behind the stand.</summary>
        private const double KeepZ = -52;

        /// <summary>A team's base. The stand is in the middle of it; the front is towards the other team.</summary>
        private static void Base(Frame f, int team)
        {
            int trim = Solids.Trim + team;

            // The stand: low enough to ski straight onto.
            f.Low(0, 0, 4, 4, StandHeight, trim);

            // The keep: two tiers and a crown, with a band in the team's colour round the upper tier.
            f.Box(0, KeepZ, 11, 11, 12);
            f.Part(0, KeepZ, 11, 11, 12, 12.5, Solids.Slab);
            f.Part(0, KeepZ, 6.5, 6.5, 12.5, 27);
            f.Part(0, KeepZ, 6.9, 6.9, 21, 23, trim);
            f.Part(0, KeepZ, 9, 9, 27, 28.2, Solids.Slab);
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sz = -1; sz <= 1; sz += 2) f.Part(sx * 7.8, KeepZ + sz * 7.8, 1.2, 1.2, 28.2, 30.6);
            }
            // The way up to its first tier: one broad ramp, from in front.
            f.Ramp(0, KeepZ + 11 + 17, 5, 17, 0, 12.5, Math.PI);

            // The gate, out in front of the stand: two pylons and the bridge between them.
            const double gate = 46;
            for (int s = -1; s <= 1; s += 2)
            {
                f.Box(s * 20, gate, 4, 4, 14);
                f.Part(s * 20, gate, 4.35, 4.35, 8.5, 10, trim);
                f.Part(s * 20, gate, 5, 5, 14, 15.2, Solids.Slab);
            }
            f.Part(0, gate, 16, 3, 10.5, 12, Solids.Slab);

            // A wall on each flank, angled forward.
            for (int s = -1; s <= 1; s += 2)
            {
                f.Box(s * 42, 14, 12, 1.4, 5, Solids.Stone, s * 0.6);
                f.Part(s * 42, 14, 12.4, 1.9, 5, 5.7, Solids.Slab, s * 0.6);
            }
        }

        /// <summary>Where a team's players appear: in rows to either side of the keep, clear of everything, facing the front.</summary>
        private static List<SpawnPoint> BaseSpawns(Frame f, Heightfield terrain, int count)
        {
            var spawns = new List<SpawnPoint>();
            for (int i = 0; i < count; i++)
            {
                int side = i % 2 == 0 ? 1 : -1;
                int k = i / 2;
                double a = ((106 + (k % 5) * 12) * Math.PI) / 180;
                double r = 60 + (k / 5) * 8;
                double x, z;
                f.At(side * r * Math.Sin(a), r * Math.Cos(a), out x, out z);
                spawns.Add(new SpawnPoint { Pos = new Vec3(x, terrain.Height(x, z), z), Yaw = f.Facing });
            }
            return spawns;
        }

        /// <summary>The middle of the map: a deck on four legs with a ramp up from each team's side, and a mast.</summary>
        private static void Outpost(Frame f)
        {
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sz = -1; sz <= 1; sz += 2) f.Box(sx * 9, sz * 9, 1.8, 1.8, 9);
            }
            f.Part(0, 0, 12, 12, 9, 10, Solids.Slab);
            f.Ramp(0, 26.5, 4.5, 14.5, 0, 10, Math.PI);
            f.Ramp(0, -26.5, 4.5, 14.5, 0, 10, 0);
            f.Part(0, 0, 2, 2, 10, 21);
            f.Part(0, 0, 3.4, 3.4, 21, 22, Solids.Slab);
        }

        /// <summary>A span to ski up, over and off the end of (or under): a ramp, a deck on two piers, a ramp.</summary>
        private static void Skyway(Frame f)
        {
            f.Part(0, 0, 4.5, 14, 7, 8, Solids.Slab);
            f.Box(0, 11, 3, 2, 7);
            f.Box(0, -11, 3, 2, 7);
            f.Ramp(0, 26, 4.5, 12, 0, 8, Math.PI);
            f.Ramp(0, -26, 4.5, 12, 0, 8, 0);
        }

        /// <summary>A lookout: a slender tower with a railed top, and a wall at its foot.</summary>
        private static void Spire(Frame f)
        {
            f.Box(0, 0, 4, 4, 16);
            f.Part(0, 0, 6, 6, 16, 17, Solids.Slab);
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sz = -1; sz <= 1; sz += 2) f.Part(sx * 5, sz * 5, 0.9, 0.9, 17, 18.6);
            }
            f.Box(13, 6, 8, 1.3, 4.5, Solids.Stone, 0.5);
            f.Part(13, 6, 8.4, 1.8, 4.5, 5.1, Solids.Slab, 0.5);
        }

        /// <summary>A place to hold: four standing stones, two lintels across them, open ground between.</summary>
        private static void Stones(Frame f)
        {
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sz = -1; sz <= 1; sz += 2) f.Box(sx * 14, sz * 14, 2, 2, 10);
                f.Part(sx * 14, 0, 2.5, 16.5, 10, 11.4, Solids.Slab);
            }
            f.Low(0, 0, 5, 5, 0.8, Solids.Mark);
        }

        /// <summary>A place to hold: a broad low floor under a canopy, with a wall to either side.</summary>
        private static void Dais(Frame f)
        {
            f.Low(0, 0, 12, 12, 0.9, Solids.Mark);
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sz = -1; sz <= 1; sz += 2) f.Box(sx * 7, sz * 7, 0.9, 0.9, 7.5);
                f.Box(sx * 19, 0, 1.4, 9, 5);
                f.Part(sx * 19, 0, 1.9, 9.4, 5, 5.7, Solids.Slab);
            }
            f.Part(0, 0, 9, 9, 7.5, 8.4, Solids.Slab);
        }

        private static TargetDef Skier()
        {
            return new TargetDef { Kind = TargetKind.Skier, Radius = Consts.GlideRadius, Health = Consts.PlayerMaxHealth, Home = new Vec3(0, 0, 0) };
        }

        /// <summary>
        /// The map for capture the flag or domination. The ground takes a moment to make, so pass
        /// the `terrain` of one built before to share it. `perSide` is players a side (the usual
        /// number for the mode, if left out).
        /// </summary>
        public static MapData Build(GameMode mode, Heightfield terrain = null, int perSide = 0)
        {
            Plan p = PlanFor(mode);
            if (terrain == null) terrain = BuildTerrain(mode);
            if (perSide <= 0) perSide = p.PerSide;
            bool flags = mode != GameMode.Domination;

            var solids = new Solids();
            var beacons = new List<Beacon>();
            var def = new ObjectiveDef
            {
                Flags = flags,
                TeamSize = perSide,
                Bases = new Vec3[2],
                Spawns = new List<SpawnPoint>[2],
                // Three captures; or as many points as holding three of the five places earns in about seven minutes.
                ScoreLimit = flags ? 3 : 1200,
                TimeLimit = flags ? 900 : 720,
            };
            if (flags) def.Stands = new Vec3[2];
            var points = new Vec3[5];

            for (int i = 0; i < p.Sites.Count; i++)
            {
                Site s = p.Sites[i];
                double g = terrain.Height(s.X, s.Z);
                var f = new Frame(solids, s.X, s.Z, s.Yaw, g);
                switch (s.Kind)
                {
                    case KBase:
                    {
                        Base(f, s.Team);
                        def.Bases[s.Team] = new Vec3(s.X, g, s.Z);
                        if (flags) def.Stands[s.Team] = new Vec3(s.X, g + StandHeight, s.Z);
                        // (More places than players, so that nobody need start on top of anybody.)
                        def.Spawns[s.Team] = BaseSpawns(f, terrain, Math.Max(12, Math.Min(40, perSide + 4)));
                        double bx, bz;
                        f.At(0, KeepZ, out bx, out bz);
                        beacons.Add(new Beacon { X = bx, Z = bz, Color = TeamLight[s.Team], Height = 360, Radius = 3.2 });
                        break;
                    }
                    case KOutpost: Outpost(f); break;
                    case KSkyway: Skyway(f); break;
                    case KSpire: Spire(f); break;
                    case KStones: Stones(f); break;
                    case KDais: Dais(f); break;
                }
                if (s.Point >= 0) points[s.Point] = new Vec3(s.X, g, s.Z);
            }
            if (!flags) def.Points = points;

            var targets = new List<TargetDef>();
            for (int i = 0; i < perSide * 2 - 1; i++) targets.Add(Skier());

            // Landmarks round the rim, in no team's colour.
            for (int k = 0; k < 6; k++)
            {
                double a = ((k * 60 + 30) * Math.PI) / 180;
                beacons.Add(new Beacon { X = Math.Cos(a) * p.Rim, Z = Math.Sin(a) * p.Rim, Color = new Rgb(0.82, 0.72, 1.0), Height = 420, Radius = 4.5 });
            }

            var sunDir = new Vec3(0.8, 0.25, -0.54);
            V.Normalize(sunDir, sunDir);
            double extent = terrain.Extent + 60;
            return new MapData
            {
                Name = "Frontier",
                Terrain = terrain,
                PlayRadius = p.Play,
                Ceiling = terrain.MaxY + 250,
                Spawns = def.Spawns[0],
                Targets = targets,
                BoundsMin = new Vec3(-extent, terrain.MinY - 60, -extent),
                BoundsMax = new Vec3(extent, terrain.MaxY + 800, extent),
                Solids = solids,
                Objective = def,
                SunDir = sunDir,
                SunColor = new Rgb(1.25, 0.62, 0.34),
                SkyColor = new Rgb(0.25, 0.27, 0.48),
                AmbientColor = new Rgb(0.1, 0.09, 0.16),
                Beacons = beacons,
            };
        }
    }
}
