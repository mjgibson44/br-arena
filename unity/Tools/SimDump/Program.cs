// Prints the state of the simulation under a fixed script of inputs, in the same format as the
// web version's apple/Tools/parity/dump.ts prints its own, so that the two can be set against
// each other with apple/Tools/parity/compare.py. See unity/README.md.
//
//   SimDump <deathmatch|royale|teams|duos> [ticks] [seed] [every]
//   SimDump bench <deathmatch|royale> [ticks]      how long a tick takes
//
// With PIT_TAPE=<file>, the file dump.ts wrote under the same name: the web engine's own answers
// to every sine, cosine and arctangent of the run. Given those, every number printed here has to
// be the web version's exactly. What it could not find on the tape is counted on the error stream:
// a question the web version never asked, which is to say the two have parted.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Pit.Sim;

namespace Pit.Tools
{
    public static class Program
    {
        private static string Num(double v)
        {
            if (double.IsPositiveInfinity(v)) return "1e999";
            if (double.IsNegativeInfinity(v)) return "-1e999";
            return v.ToString("R", CultureInfo.InvariantCulture);
        }

        private static string Num(int v)
        {
            return v.ToString(CultureInfo.InvariantCulture);
        }

        private static void Line(TextWriter w, params string[] fields)
        {
            var sb = new StringBuilder("{");
            for (int i = 0; i + 1 < fields.Length; i += 2)
            {
                if (i > 0) sb.Append(',');
                sb.Append('"').Append(fields[i]).Append("\":").Append(fields[i + 1]);
            }
            sb.Append('}');
            w.WriteLine(sb.ToString());
        }

        private static int taped;
        private static int untaped;
        private static int corrected;

        /// <summary>Answer the simulation's sines and cosines from the web engine's tape.</summary>
        private static void PlayTape(string path)
        {
            var answers = new Dictionary<(int, long, long), double>();
            byte[] bytes = File.ReadAllBytes(path);
            for (int i = 0; i + 32 <= bytes.Length; i += 32)
            {
                var key = ((int)BitConverter.ToDouble(bytes, i), BitConverter.ToInt64(bytes, i + 8), BitConverter.ToInt64(bytes, i + 16));
                answers[key] = BitConverter.ToDouble(bytes, i + 24);
            }
            M.Tape = (fn, a, b, mine) =>
            {
                double theirs;
                if (!answers.TryGetValue((fn, BitConverter.DoubleToInt64Bits(a), BitConverter.DoubleToInt64Bits(b)), out theirs))
                {
                    untaped++;
                    return mine;
                }
                taped++;
                if (BitConverter.DoubleToInt64Bits(theirs) != BitConverter.DoubleToInt64Bits(mine)) corrected++;
                return theirs;
            };
        }

        /// <summary>The fixed script of inputs: the same as dump.ts.</summary>
        private static void Script(UserCmd cmd, int i, double startYaw)
        {
            cmd.Ski = true;
            cmd.Forward = 1;
            cmd.Right = (i / 400) % 4 == 3 ? 1 : 0;
            cmd.Yaw = startYaw + 0.9 * M.Sin(i * 0.004);
            cmd.Pitch = 0.15 * M.Sin(i * 0.01) - 0.05;
            cmd.Boost = (i / 240) % 3 == 1;
            cmd.Attack = i % 300 < 5;
            cmd.Pulse = i % 500 >= 100 && i % 500 < 260;
            cmd.Burst = i == 900;
        }

        public static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "bench") return Bench(args);

            GameMode mode;
            if (args.Length == 0 || !Modes.TryParse(args[0], out mode)) mode = GameMode.Deathmatch;
            int ticks = args.Length > 1 ? int.Parse(args[1], CultureInfo.InvariantCulture) : 2400;
            uint seed = args.Length > 2 ? uint.Parse(args[2], CultureInfo.InvariantCulture) : 1337;
            int every = args.Length > 3 ? int.Parse(args[3], CultureInfo.InvariantCulture) : 1;

            var w = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false), 1 << 16);

            // (The probes are of the ordinary ground, whatever the mode: as dump.ts has it.)
            Heightfield terrain = DuneSea.BuildTerrain();
            var probes = new List<string>();
            double[,] at = { { 0, 0 }, { 13.7, -402.25 }, { -611.5, 240.125 }, { 880, 30 }, { 1270, -1270 }, { 301.3, 299.9 } };
            var s = new SurfaceSample();
            for (int i = 0; i < at.GetLength(0); i++)
            {
                double x = at[i, 0];
                double z = at[i, 1];
                terrain.Sample(x, z, s);
                probes.Add("[" + Num(terrain.Height(x, z)) + "," + Num(s.Y) + "," + Num(s.Nx) + "," + Num(s.Ny) + "," + Num(s.Nz) + "]");
            }
            Line(w, "minY", Num(terrain.MinY), "maxY", Num(terrain.MaxY), "probes", "[" + string.Join(",", probes) + "]");

            string tape = Environment.GetEnvironmentVariable("PIT_TAPE");
            if (!string.IsNullOrEmpty(tape)) PlayTape(tape);

            // (The team games are played on a bigger bowl, which dump.ts does not make: it is given the ordinary one.)
            MapData map = DuneSea.Build(mode, terrain, 9);
            var spawns = new List<string>();
            foreach (SpawnPoint sp in map.Spawns) spawns.Add("[" + Num(sp.Pos.X) + "," + Num(sp.Pos.Y) + "," + Num(sp.Pos.Z) + "," + Num(sp.Yaw) + "]");
            var homes = new List<string>();
            foreach (TargetDef t in map.Targets) homes.Add("[" + Num(t.Home.X) + "," + Num(t.Home.Z) + "]");
            Line(w, "spawns", "[" + string.Join(",", spawns) + "]", "homes", "[" + string.Join(",", homes) + "]", "ceiling", Num(map.Ceiling));

            var world = new World(map, seed);
            Setup.ApplyTuning(world, new Tuning());
            world.Events.Clear();

            double startYaw = world.Player.Yaw;
            int eventCount = 0;
            int hits = 0;
            double playerDamage = 0;
            var cmd = new UserCmd();
            for (int i = 0; i < ticks; i++)
            {
                Script(cmd, i, startYaw);
                world.Step(cmd);
                foreach (GameEvent e in world.Events)
                {
                    eventCount++;
                    if (e.Type == EventType.Hit) hits++;
                    else if (e.Type == EventType.PlayerDamage) playerDamage += e.Damage;
                }
                world.Events.Clear();

                if ((i + 1) % every != 0 && i != ticks - 1) continue;
                PlayerState p = world.Player;
                var bots = new List<string>();
                foreach (Target b in world.Targets)
                {
                    bots.Add("[" + Num(b.Pos.X) + "," + Num(b.Pos.Y) + "," + Num(b.Pos.Z) + "," + Num(b.Health) + "," + (b.Alive ? "1" : "0") + "," + Num(b.Prey) + "," + Num(b.Lives) + "]");
                }
                int active = 0;
                foreach (Projectile pr in world.Projectiles) if (pr.Active) active++;
                Line(w,
                    "tick", Num(world.Tick),
                    "p", "[" + Num(p.Origin.X) + "," + Num(p.Origin.Y) + "," + Num(p.Origin.Z) + "," + Num(p.Velocity.X) + "," + Num(p.Velocity.Y) + "," + Num(p.Velocity.Z) + "]",
                    "energy", Num(p.Energy),
                    "health", Num(p.Health),
                    "maxHealth", Num(p.MaxHealth),
                    "ground", p.OnGround ? "1" : "0",
                    "up", p.Alive && !p.Down ? "1" : "0",
                    "heat", Num(p.Heat),
                    "lives", Num(p.Lives),
                    "zone", Num(world.Zone.Radius),
                    "bots", "[" + string.Join(",", bots) + "]",
                    "shots", Num(active),
                    "events", Num(eventCount),
                    "hits", Num(hits),
                    "hurt", Num(playerDamage),
                    "over", world.Over ? "1" : "0");
            }
            w.Flush();
            if (M.Tape != null)
            {
                Console.Error.WriteLine("tape: " + taped + " answers taken from it (" + corrected + " of them not this machine's own), " + untaped + " questions it did not have");
            }
            return 0;
        }

        /// <summary>How long a tick of the whole simulation takes, bots and all.</summary>
        private static int Bench(string[] args)
        {
            GameMode mode;
            if (args.Length < 2 || !Modes.TryParse(args[1], out mode)) mode = GameMode.Deathmatch;
            int ticks = args.Length > 2 ? int.Parse(args[2], CultureInfo.InvariantCulture) : 120 * 60;

            var clock = Stopwatch.StartNew();
            Heightfield terrain = DuneSea.BuildTerrain();
            double built = clock.Elapsed.TotalMilliseconds;
            var world = new World(DuneSea.Build(mode, terrain, 9), 1337);
            Setup.ApplyTuning(world, new Tuning());
            double startYaw = world.Player.Yaw;
            var cmd = new UserCmd();
            // Once through to warm up, then again against the clock.
            for (int pass = 0; pass < 2; pass++)
            {
                world = new World(DuneSea.Build(mode, terrain, 9), 1337);
                Setup.ApplyTuning(world, new Tuning());
                clock.Restart();
                for (int i = 0; i < ticks; i++)
                {
                    Script(cmd, i, startYaw);
                    world.Step(cmd);
                    world.Events.Clear();
                }
            }
            double ms = clock.Elapsed.TotalMilliseconds;
            Console.WriteLine("ground built in " + built.ToString("F0", CultureInfo.InvariantCulture) + " ms");
            Console.WriteLine(Modes.Name(mode) + ": " + ticks + " ticks in " + ms.ToString("F1", CultureInfo.InvariantCulture) + " ms, " + (ms * 1000 / ticks).ToString("F2", CultureInfo.InvariantCulture) + " microseconds a tick");
            return 0;
        }
    }
}
