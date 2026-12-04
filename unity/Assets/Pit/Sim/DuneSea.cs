// "Dune Sea" - a vast pit of sand mountains.
//
// A bowl a mile across whose floor is anything but flat: dunes the size of
// hills, with long crests to launch from, broad faces to ski down and deep
// troughs between them, over slower swells that lift whole regions into
// massifs or sink them into basins. The bowl wall rises well above all of it
// at the edge, so the arena is one enormous half-pipe that always hands your
// speed back.
//
// The ground is generated from deterministic noise, so every machine and the
// server build the identical surface from this code alone.
//
// The same ground serves every mode. A deathmatch has a few bots in it; a
// battle royale has nothing in it but players, who all start on the rim.

using System;
using System.Collections.Generic;

namespace Pit.Sim
{
    public static class DuneSea
    {
        private const int BaseCells = 640;
        private const double CellSize = 4;
        private const int Seed = 20;

        /// <summary>Where the dune floor gives way to the bowl wall, and where the wall crests.</summary>
        private const double PitRadius = 520;
        public const double RimRadius = 900;
        private const double RimHeight = 230;
        /// <summary>Players are turned back here, most of the way up the wall.</summary>
        private const double PlayRadius = 850;
        /// <summary>Between these distances from the centre the ground levels out, to this height, for good.</summary>
        private const double OuterFlatStart = 1150;
        private const double OuterFlatEnd = 1250;
        public const double OuterLevel = 24 + RimHeight - 110;
        /// <summary>Skier bots begin at least this far from the first spawn point.</summary>
        private const double BotStartDistance = 300;
        /// <summary>Battle royale: everyone starts on a circle this far out, just under the crest of the rim.</summary>
        private const double RoyaleRing = 835;
        /// <summary>
        /// The solo game is played on less of the bowl: the ground ends this far out once the desert
        /// has gone, everyone starts just inside that, and the edge closes in this many seconds,
        /// most of it early.
        /// </summary>
        private const double SoloRim = 700;
        private const double SoloRing = 650;
        private const double SoloClose = 240;
        private const double SoloCurve = 2;
        /// <summary>...and this many bots start there with you, unless told otherwise.</summary>
        public const int RoyaleBots = 9;

        /// <summary>
        /// The team game is played on a bigger bowl: every radius this many times the usual, with
        /// dunes of the same size, so there are simply more of them.
        /// </summary>
        public const double TeamsScale = 1.5;

        private static double Smooth(double t)
        {
            double c = t < 0 ? 0 : t > 1 ? 1 : t;
            return c * c * (3 - 2 * c);
        }

        /// <summary>
        /// Height of the sand at a world position. `k` scales the bowl (see TeamsScale): the dunes
        /// are measured against a bowl of the usual size.
        /// </summary>
        public static double DuneHeight(double x, double z, double k = 1)
        {
            double r = M.Hypot(x, z) / k;

            // The pit: a shallow dish, then the wall, then the open desert beyond the rim.
            double dishT = Math.Min(r / PitRadius, 1);
            double dish = 24 * (dishT * dishT);
            double wall = RimHeight * Smooth((r - PitRadius) / (RimRadius - PitRadius));
            double beyond = -110 * Smooth((r - RimRadius) / 340);

            // Massifs and basins: whole regions raised or sunk.
            double massif = (Noise.Noise2(x / 640, z / 640, Seed + 41) - 0.5) * 130;

            // Great dunes: long crests lying across the wind. The coordinates are turned
            // off-axis and bent by a slow warp so no two crests run quite parallel.
            double u = x * 0.8 + z * 0.6 + (Noise.Noise2(x / 420, z / 420, Seed + 3) - 0.5) * 240;
            double w = -x * 0.6 + z * 0.8 + (Noise.Noise2(x / 380, z / 380, Seed + 5) - 0.5) * 180;
            double n = Noise.Noise2(u / 350, w / 225, Seed);
            // Ridged noise gives crests; the constant rounds them off, so they are
            // smooth to ski over and never a knife edge.
            double ridge = 2 * n - 1;
            double big = (1 - Math.Sqrt(ridge * ridge + 0.08)) * 88;

            // Hills in between, and a gentle swell on top of everything.
            double hills = (Noise.Fbm2(x / 170, z / 170, Seed + 11, 2) - 0.5) * 54;
            double swell = (Noise.Noise2(x / 56, z / 56, Seed + 19) - 0.5) * 3;

            // Some regions are towering dune seas, others merely rolling.
            double drama = 0.5 + 0.8 * Smooth(Noise.Noise2(x / 560, z / 560, Seed + 31) * 1.3 - 0.15);
            // The wall itself is smoother, so it works as a ramp.
            double onWall = 1 - 0.85 * Smooth((r - PitRadius + 60) / (RimRadius - PitRadius));

            double h = dish + wall + beyond + (massif + (big + hills) * drama + swell) * onWall;
            // Far outside the rim everything settles to one level, and stays there: the map ends
            // on a perfectly flat plain, which the renderer can carry on to the horizon.
            double flat = Smooth((r - OuterFlatStart) / (OuterFlatEnd - OuterFlatStart));
            return h + (OuterLevel - h) * flat;
        }

        public static Heightfield BuildTerrain(double k = 1)
        {
            int cells = M.RoundInt((BaseCells * k) / 2) * 2;
            int n = cells + 1;
            var heights = new float[n * n];
            double origin = (-cells * CellSize) / 2;
            for (int j = 0; j < n; j++)
            {
                double z = origin + j * CellSize;
                for (int i = 0; i < n; i++) heights[j * n + i] = (float)DuneHeight(origin + i * CellSize, z, k);
            }
            return new Heightfield(cells, CellSize, heights);
        }

        /// <summary>The highest grid point within `radius` of (cx, cz).</summary>
        private static void HighestNear(Heightfield t, double cx, double cz, double radius, out double bx, out double bz)
        {
            double best = double.NegativeInfinity;
            bx = cx;
            bz = cz;
            for (double z = cz - radius; z <= cz + radius; z += t.CellSize)
            {
                for (double x = cx - radius; x <= cx + radius; x += t.CellSize)
                {
                    if ((x - cx) * (x - cx) + (z - cz) * (z - cz) > radius * radius) continue;
                    double h = t.Height(x, z);
                    if (h > best)
                    {
                        best = h;
                        bx = x;
                        bz = z;
                    }
                }
            }
        }

        /// <summary>Yaw that faces the best run downhill from (x, z).</summary>
        private static double DownhillYaw(Heightfield t, double x, double z)
        {
            double best = double.PositiveInfinity;
            double yaw = 0;
            for (int k = 0; k < 32; k++)
            {
                double a = (k / 32.0) * Math.PI * 2;
                double dx = M.Cos(a);
                double dz = M.Sin(a);
                // Favour a long descent over a short drop.
                double h = t.Height(x + dx * 60, z + dz * 60) + t.Height(x + dx * 140, z + dz * 140);
                if (h < best)
                {
                    best = h;
                    yaw = M.Atan2(-dx, -dz);
                }
            }
            return yaw;
        }

        private static void Polar(double r, double degrees, out double x, out double z)
        {
            double a = (degrees * Math.PI) / 180;
            x = M.Cos(a) * r;
            z = M.Sin(a) * r;
        }

        private static TargetDef Skier(double x, double z)
        {
            return new TargetDef { Kind = TargetKind.Skier, Radius = Consts.GlideRadius, Health = Consts.PlayerMaxHealth, Home = new Vec3(x, 0, z) };
        }

        /// <summary>The ground for a mode: the team games are played on a bigger bowl.</summary>
        public static Heightfield BuildTerrainFor(GameMode mode)
        {
            return BuildTerrain(Modes.TeamGame(mode) ? TeamsScale : 1);
        }

        /// <summary>
        /// Build the map for a mode. The ground takes a moment to generate, so pass the `terrain`
        /// of a map built earlier to share it. `bots` is how many opponents a battle royale has.
        /// </summary>
        public static MapData Build(GameMode mode = GameMode.Deathmatch, Heightfield terrain = null, int bots = RoyaleBots)
        {
            if (terrain == null) terrain = BuildTerrainFor(mode);
            // How big a bowl this ground is: told from the ground itself, so a shared terrain cannot be mistaken.
            double scale = (double)terrain.Cells / BaseCells;

            // --- spawns: dune crests with a run downhill in front of you ---
            var spawns = new List<SpawnPoint>();
            AddSpawn(spawns, terrain, 0, 0, 200);
            foreach (double a in new double[] { 20, 92, 164, 236, 308 })
            {
                double sx, sz;
                Polar(340, a, out sx, out sz);
                AddSpawn(spawns, terrain, sx, sz, 150);
            }
            Vec3 home = spawns[0].Pos;

            // --- targets ---
            // (A deathmatch is players and nothing else.)
            var targets = new List<TargetDef>();
            // Skiers: bots moving the way players do, and the size players are.
            double[,] places = { { 150, 60 }, { 190, 180 }, { 240, 300 }, { 330, 20 }, { 380, 140 }, { 430, 250 } };
            for (int p = 0; p < places.GetLength(0); p++)
            {
                double x, z;
                Polar(places[p, 0], places[p, 1], out x, out z);
                // Not on top of where the player starts: a fight should take a moment to find you.
                double dx = x - home.X;
                double dz = z - home.Z;
                double d = M.Or(M.Hypot(dx, dz), 1);
                if (d < BotStartDistance)
                {
                    x = home.X + (dx / d) * BotStartDistance;
                    z = home.Z + (dz / d) * BotStartDistance;
                }
                targets.Add(Skier(x, z));
            }

            // A battle royale has none of that: only players. (The world lines them up round the rim.)
            bool royale = mode != GameMode.Deathmatch;
            bool teams = Modes.TeamGame(mode);
            int size = Modes.TeamSizeOf(mode);
            if (royale)
            {
                targets.Clear();
                // In teams: whole teams only, the player among them, as near to the number asked for as that allows.
                // (Four times as many teams as that number of players would make: the bowl is big enough for them.)
                int count = teams ? Math.Min(16, Math.Max(2, M.RoundInt((double)(bots + 1) / size) * 4)) * size - 1 : bots;
                for (int i = 0; i < count; i++) targets.Add(Skier(0, 0));
            }

            // --- landmarks: pillars of light around the rim (the middle is left clear) ---
            var beacons = new List<Beacon>();
            for (int k = 0; k < 6; k++)
            {
                double x, z;
                Polar(RimRadius * scale, k * 60 + 30, out x, out z);
                beacons.Add(new Beacon { X = x, Z = z, Color = k % 2 != 0 ? new Rgb(1.0, 0.35, 0.85) : new Rgb(0.35, 0.85, 1.0), Height = 420, Radius = 4.5 });
            }

            // Low sun: long shadows, and enough dusk for light to read as light.
            var sunDir = new Vec3(0.8, 0.25, -0.54);
            V.Normalize(sunDir, sunDir);

            double extent = terrain.Extent + 60;
            RoyaleDef royaleDef = null;
            if (royale)
            {
                // (On the bigger bowl the edge has further to come, and comes a little faster: seven and a half minutes of it.)
                royaleDef = teams
                    ? new RoyaleDef { Ring = RoyaleRing * scale, TeamSize = size, Rim = RimRadius * scale, Close = scale > 1 ? 450 : (double?)null }
                    // (Every player for themselves: a smaller circle to start in, and one that comes in fast and then slows.)
                    : new RoyaleDef { Ring = SoloRing * scale, TeamSize = 1, Rim = SoloRim * scale, Close = SoloClose, Curve = SoloCurve };
            }
            return new MapData
            {
                Name = "Dune Sea",
                Terrain = terrain,
                PlayRadius = PlayRadius * scale,
                Ceiling = terrain.MaxY + 250,
                Spawns = spawns,
                Targets = targets,
                // (Deeper in a battle royale, where the ground can fall away from under a shot.)
                BoundsMin = new Vec3(-extent, terrain.MinY - 60 - (royale ? terrain.CollapseDepth : 0), -extent),
                BoundsMax = new Vec3(extent, terrain.MaxY + 800, extent),
                Royale = royaleDef,
                SunDir = sunDir,
                SunColor = new Rgb(1.25, 0.62, 0.34),
                SkyColor = new Rgb(0.25, 0.27, 0.48),
                AmbientColor = new Rgb(0.1, 0.09, 0.16),
                Beacons = beacons,
            };
        }

        private static void AddSpawn(List<SpawnPoint> spawns, Heightfield terrain, double cx, double cz, double search)
        {
            double x, z;
            HighestNear(terrain, cx, cz, search, out x, out z);
            spawns.Add(new SpawnPoint { Pos = new Vec3(x, terrain.Height(x, z), z), Yaw = DownhillYaw(terrain, x, z) });
        }
    }
}
