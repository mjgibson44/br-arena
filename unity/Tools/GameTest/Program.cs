// Plays the game by itself, with nothing on screen and no sound card: everything but Unity's part.
//
//   GameTest [seconds] [mode ...]       modes: deathmatch royale (default: both)
//
// For each mode it builds the arena (once), starts a match, lets the autopilot play it at sixty
// frames a second of pretend time, and renders the sound as it goes. It fails (and says why) if
// anything throws, if a number that is drawn from is not a number, or if a frame of steady play
// allocates.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using Pit.App;
using Pit.Sim;

namespace Pit.Tools
{
    public static class Program
    {
        private static int failures;

        private static void Fail(string what)
        {
            failures++;
            Console.WriteLine("FAIL  " + what);
        }

        private static bool Finite(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v);
        }

        private static bool Finite(Float4 v)
        {
            return Finite(v.X) && Finite(v.Y) && Finite(v.Z) && Finite(v.W);
        }

        /// <summary>Is everything the renderer would be handed this frame a number?</summary>
        private static bool Drawable(Game game)
        {
            Camera c = game.Camera;
            if (double.IsNaN(c.Eye.X + c.Eye.Y + c.Eye.Z + c.Yaw + c.Pitch + c.FovY + c.Aspect)) return false;
            Effects fx = game.Effects;
            for (int i = 0; i < fx.Additive.InstanceCount; i++)
            {
                if (!Finite(fx.Additive.Instances[i].PosSize) || !Finite(fx.Additive.Instances[i].Color)) return false;
            }
            for (int i = 0; i < fx.Solid.InstanceCount; i++)
            {
                if (!Finite(fx.Solid.Instances[i].PosSize) || !Finite(fx.Solid.Instances[i].Color)) return false;
            }
            for (int i = 0; i < game.Bots.BodyCount; i++)
            {
                BodyInstance b = game.Bots.Bodies[i];
                if (!Finite(b.PosReach) || !Finite(b.Turn) || !Finite(b.Color) || !Finite(b.Glow) || !Finite(b.Flash) || !Finite(b.Damage)) return false;
                // A quaternion that is not of length 1 would stretch the body.
                double turn = Math.Sqrt(b.Turn.X * b.Turn.X + b.Turn.Y * b.Turn.Y + b.Turn.Z * b.Turn.Z + b.Turn.W * b.Turn.W);
                if (Math.Abs(turn - 1) > 1e-3 || b.Shape < 0 || b.Shape >= BodyShapes.All) return false;
                if (i > 0 && game.Bots.Bodies[i - 1].Distance < b.Distance) return false;
            }
            for (int i = 0; i < game.Bots.PoolCount; i++)
            {
                if (!Finite(game.Bots.Pools[i].PosSize) || !Finite(game.Bots.Pools[i].Normal) || !Finite(game.Bots.Pools[i].Color)) return false;
            }
            for (int i = 0; i < fx.ShellCount; i++)
            {
                if (!Finite(fx.ShellInstances[i].PosRadius) || !Finite(fx.ShellInstances[i].Color)) return false;
            }
            for (int i = 0; i < Effects.TerrainDlights; i++)
            {
                if (!Finite(fx.LightPos[i]) || !Finite(fx.LightColor[i])) return false;
            }
            return !double.IsNaN(game.CollapseRadius);
        }

        /// <summary>Are the solids the bots are drawn as the solids they are meant to be?</summary>
        private static bool Shapes()
        {
            int[] faces = { 4, 6, 8, 12, 14, 14, 6, 0 };
            int[] corners = { 3, 4, 3, 5, 6, 8, 4, 0 };
            bool ok = true;
            for (int k = 0; k < BodyShapes.Count; k++)
            {
                BodyShape shape = BodyShapes.Build(k);
                string wrong = null;
                if (shape.Faces != faces[k]) wrong = shape.Faces + " faces, not " + faces[k];
                if (shape.Positions.Length != shape.VertexCount * 3 || shape.Normals.Length != shape.VertexCount * 3) wrong = "its lists are not of a length";
                if (shape.Triangles.Length == 0 || shape.Triangles.Length % 3 != 0) wrong = "its triangles are not triangles";
                // The largest face has as many corners as the shape it is named for.
                int most = 0;
                int run = 0;
                for (int i = 0; i < shape.VertexCount; i++)
                {
                    if (shape.Rim[i] == 0) run = 0;
                    else if (++run > most) most = run;
                }
                if (shape.Faces > 0 && most != corners[k]) wrong = "faces of " + most + " corners, not " + corners[k];
                double reach = 0;
                double area = 0;
                for (int i = 0; i < shape.VertexCount; i++)
                {
                    double x = shape.Positions[i * 3], y = shape.Positions[i * 3 + 1], z = shape.Positions[i * 3 + 2];
                    double nx = shape.Normals[i * 3], ny = shape.Normals[i * 3 + 1], nz = shape.Normals[i * 3 + 2];
                    reach = Math.Max(reach, Math.Sqrt(x * x + y * y + z * z));
                    if (Math.Abs(Math.Sqrt(nx * nx + ny * ny + nz * nz) - 1) > 1e-4) wrong = "a normal that is not of length 1";
                    // Every face looks outwards.
                    if (x * nx + y * ny + z * nz <= 0) wrong = "a face that looks inwards";
                }
                for (int i = 0; i < shape.Triangles.Length; i += 3)
                {
                    int a = shape.Triangles[i] * 3, b = shape.Triangles[i + 1] * 3, c = shape.Triangles[i + 2] * 3;
                    if (a < 0 || b < 0 || c < 0 || a >= shape.Positions.Length || b >= shape.Positions.Length || c >= shape.Positions.Length)
                    {
                        wrong = "a triangle with a corner it does not have";
                        break;
                    }
                    double ux = shape.Positions[b] - shape.Positions[a], uy = shape.Positions[b + 1] - shape.Positions[a + 1], uz = shape.Positions[b + 2] - shape.Positions[a + 2];
                    double vx = shape.Positions[c] - shape.Positions[a], vy = shape.Positions[c + 1] - shape.Positions[a + 1], vz = shape.Positions[c + 2] - shape.Positions[a + 2];
                    double cx = uy * vz - uz * vy, cy = uz * vx - ux * vz, cz = ux * vy - uy * vx;
                    area += Math.Sqrt(cx * cx + cy * cy + cz * cz) / 2;
                }
                if (Math.Abs(reach - 1) > 1e-4) wrong = "corners " + reach + " from its middle, not 1";
                // From most sides it should look about as big as the ball a shot has to hit, and not
                // smaller: a solid with no dents covers, on average, a quarter of its surface.
                double r = BodyShapes.Reach(k);
                double looks = area / 4 * r * r / Math.PI;
                // (The tall box stands in for a ball drawn out into a rod with round ends, PillarHigh
                // of the ball's radius from its middle to either end: which from most sides looks
                // that many times the size of the ball.)
                if (k == Looks.Pillar) looks /= BodyShapes.PillarHigh;
                if (looks < 0.98 || looks > 1.2) wrong = "it looks " + looks.ToString("0.00", CultureInfo.InvariantCulture) + " of the size of what a shot has to hit";
                Console.WriteLine("  " + shape.Name + ": " + shape.Faces + " faces, " + shape.VertexCount + " vertices, " + looks.ToString("0.00", CultureInfo.InvariantCulture) + " of the ball's size" + (wrong != null ? "  WRONG: " + wrong : ""));
                if (wrong != null) ok = false;
            }
            return ok;
        }

        private static void Run(World w, UserCmd cmd, double seconds)
        {
            int ticks = (int)Math.Round(seconds / Consts.TickDt);
            for (int i = 0; i < ticks; i++) w.Step(cmd);
            w.Events.Clear();
        }

        /// <summary>The classes are what they were asked to be, and changing class does what it should.</summary>
        private static bool ClassRules()
        {
            bool ok = true;
            Action<bool, string> must = (fine, what) =>
            {
                if (fine) return;
                ok = false;
                Console.WriteLine("  WRONG: " + what);
            };
            Heightfield terrain = DuneSea.BuildTerrain();
            MapData map = DuneSea.Build(GameMode.Deathmatch, terrain);
            map.PlayerClass = Classes.Light;
            var w = new World(map);
            w.BotsShoot = false;
            ClassDef rocket = w.Classes[Classes.Rocket], light = w.Classes[Classes.Light], sniper = w.Classes[Classes.Sniper], heavy = w.Classes[Classes.Heavy];
            WeaponDef blast = rocket.Weapons[Consts.WRocket], pulse = rocket.Weapons[Consts.WOrb];
            must(ReferenceEquals(rocket.Weapons, w.Weapons) && ReferenceEquals(rocket.Glide, w.Glide), "the Rocket Guy is not the world's own numbers");
            must(light.Radius < rocket.Radius && light.Health < rocket.Health && Math.Abs(light.Glide.RunSpeed / rocket.Glide.RunSpeed - 1.25) < 1e-9, "the Light is not smaller, frailer and a quarter quicker");
            must(light.Weapons[0].Speed > blast.Speed && light.Weapons[0].Damage < blast.Damage && light.Weapons[1].Speed > pulse.Speed && light.Weapons[1].Damage < pulse.Damage, "the Light's shots are not quicker and weaker");
            must(light.Weapons[0].Refire < 0.75 * blast.Refire && light.Weapons[1].Refire < 0.75 * pulse.Refire, "the Light does not fire both a good deal more often");
            must(Math.Abs(sniper.Weapons[0].Speed / blast.Speed - 8) < 1e-9 && Math.Abs(sniper.Weapons[0].Damage / blast.Damage - 1.65) < 1e-9, "the Sniper's blast is not eight times as fast and two thirds as hard again");
            must(sniper.Weapons[0].SplashDamage * sniper.Weapons[0].SplashRadius < 0.1 * blast.SplashDamage * blast.SplashRadius, "the Sniper's blast has much of a splash");
            must(sniper.Scope && !rocket.Scope && !light.Scope && !heavy.Scope, "the Sniper, and only the Sniper, should have a scope for a second trigger");
            must(sniper.Tall > sniper.Radius && sniper.Radius < light.Radius && sniper.Tall + sniper.Radius > 1.5 * rocket.Radius, "the Sniper is not the narrowest of them and far the tallest");
            must(heavy.Radius >= 1.7 * rocket.Radius && heavy.Health > rocket.Health && heavy.Glide.RunSpeed < rocket.Glide.RunSpeed, "the Heavy is not far the biggest, tougher and slower");
            // What is drawn for each rides clear of the ground, and not far off it.
            foreach (ClassDef k in w.Classes)
            {
                int solid = BodyShapes.Index(Looks.ClassShape(k.Id));
                BodyShape drawn = BodyShapes.Build(solid);
                double low = 0;
                for (int i = 1; i < drawn.Positions.Length; i += 3) low = Math.Min(low, drawn.Positions[i]);
                double clear = k.Hover + low * k.Radius * BodyShapes.Reach(solid);
                must(clear > 0.3 && clear < 0.6, k.Name + " rides " + clear.ToString("0.00", CultureInfo.InvariantCulture) + " off the ground");
            }
            must(rocket.Hover == Consts.GlideHover, "the Rocket Guy does not ride where everyone used to");
            // What is drawn for a Sniper is as high as what a shot has to hit.
            must(Math.Abs(BodyShapes.PillarHigh - (1 + sniper.Tall / sniper.Radius)) < 0.02, "the pillar is not as high as a Sniper");
            // A tall one is all of a piece: a shot through its middle hits it, as one through either end does, and one over the top does not.
            {
                double mid = Classes.SegmentBody(sniper, -10, 0, 0, 10, 0, 0, 0, 0, 0, 0);
                double end = Classes.SegmentBody(sniper, -10, sniper.Tall + 0.5, 0, 10, sniper.Tall + 0.5, 0, 0, 0, 0, 0);
                double over = Classes.SegmentBody(sniper, -10, sniper.Tall + sniper.Radius + 0.1, 0, 10, sniper.Tall + sniper.Radius + 0.1, 0, 0, 0, 0, 0);
                double wide = Classes.SegmentBody(sniper, -10, 0, sniper.Radius + 0.1, 10, 0, sniper.Radius + 0.1, 0, 0, 0, 0);
                must(Math.Abs(mid - (10 - sniper.Radius) / 20) < 1e-9 && end > mid && end < 0.5 && over < 0 && wide < 0, "a shot does not hit a Sniper's middle, or hits where there is none of it");
            }
            must(heavy.Weapons[0].Speed < blast.Speed && heavy.Weapons[0].Damage > blast.Damage && heavy.Weapons[0].SplashRadius >= 2 * blast.SplashRadius, "the Heavy's blast is not slower, harder and twice as wide");
            must(heavy.Weapons[0].Fuse > 0 && blast.Fuse == 0 && light.Weapons[0].Fuse == 0 && sniper.Weapons[0].Fuse == 0, "the Heavy's blast, and only the Heavy's, should be a shell with a fuse");
            must(heavy.Weapons[1].Refire > pulse.Refire && heavy.Weapons[1].Speed < pulse.Speed && heavy.Weapons[1].Damage > pulse.Damage, "the Heavy's repeater is not slower and harder");

            // You are what the map says, with that health.
            PlayerState p = w.Player;
            must(p.Class == Classes.Light && p.MaxHealth == light.Health && p.Health == light.Health, "the player did not start as a Light");
            var cmd = new UserCmd();
            cmd.Ski = true;
            // Having only just appeared, a change is made on the spot.
            w.ChooseClass(Consts.Player, Classes.Sniper);
            must(w.PlayerUp && p.Class == Classes.Sniper && p.MaxHealth == sniper.Health, "a change of class on appearing was not made on the spot");
            // Up and about, it costs the life, and is made on coming back.
            Run(w, cmd, 4);
            must(!w.ClassChangeFree, "a change of class is still free four seconds in");
            w.ChooseClass(Consts.Player, Classes.Heavy);
            must(!w.PlayerUp && p.Class == Classes.Sniper && p.NextClass == Classes.Heavy, "changing class while up did not cost the life");
            Run(w, cmd, Consts.RespawnDelay + 0.5);
            must(w.PlayerUp && p.Class == Classes.Heavy && p.MaxHealth == heavy.Health && p.Health == heavy.Health, "the player did not come back as a Heavy");
            // The same for a bot, which is then the size of its class.
            Target bot = null;
            foreach (Target t in w.Targets)
            {
                if (t.Body != null && t.Alive && bot == null) bot = t;
            }
            if (bot == null) must(false, "no bot to try");
            else
            {
                Run(w, cmd, 4);
                int to = bot.Class == Classes.Light ? Classes.Heavy : Classes.Light;
                if (bot.Alive)
                {
                    w.ChooseClass(bot.Id, to);
                    must(!bot.Alive && bot.NextClass == to, "a bot changing class while up did not go down");
                    Run(w, cmd, 12);
                    must(bot.Alive && bot.Class == to && bot.Radius == w.Classes[to].Radius && bot.MaxHealth >= w.Classes[to].Health, "a bot did not come back as its new class");
                    must(bot.Hover == w.Classes[to].Hover && Math.Abs(bot.Pos.Y - bot.Body.Origin.Y - bot.Hover) < 1e-9, "a bot's middle is not where its new class rides");
                }
            }

            // A shot goes as its owner's class says. Fire a Sniper's blast and a Heavy's, level, and see how far each gets.
            foreach (int cls in new[] { Classes.Sniper, Classes.Heavy, Classes.Light, Classes.Rocket })
            {
                map.PlayerClass = cls;
                var world = new World(map);
                world.BotsShoot = false;
                var c = new UserCmd();
                c.Ski = true;
                c.Pitch = 0.6;
                c.Attack = true;
                world.Step(c);
                c.Attack = false;
                Projectile shot = null;
                foreach (Projectile pr in world.Projectiles)
                {
                    if (pr.Active && pr.Owner == Consts.Player) shot = pr;
                }
                if (shot == null)
                {
                    must(false, Classes.Names[cls] + ": no blast was fired");
                    continue;
                }
                must(shot.Class == cls, Classes.Names[cls] + ": the blast is not marked as its class's");
                double speed = Math.Sqrt(shot.Vel.X * shot.Vel.X + shot.Vel.Y * shot.Vel.Y + shot.Vel.Z * shot.Vel.Z);
                double want = world.Classes[cls].Weapons[Consts.WRocket].Speed;
                must(Math.Abs(speed - want) < want * 0.02, Classes.Names[cls] + ": the blast leaves at " + speed.ToString("F1", CultureInfo.InvariantCulture) + ", not " + want.ToString("F1", CultureInfo.InvariantCulture));
            }

            // A Sniper's second trigger is a scope: holding it fires nothing.
            {
                map.PlayerClass = Classes.Sniper;
                var world = new World(map);
                world.BotsShoot = false;
                var c = new UserCmd();
                c.Ski = true;
                c.Pulse = true;
                bool any = false;
                for (int i = 0; i < 90; i++)
                {
                    world.Step(c);
                    foreach (Projectile pr in world.Projectiles) any = any || (pr.Active && pr.Owner == Consts.Player);
                }
                must(!any, "a Sniper's second trigger fired something");
            }

            // A Heavy's shell does not go off on the ground: it comes off it, and goes off when its fuse runs out.
            {
                map.PlayerClass = Classes.Heavy;
                var world = new World(map);
                world.BotsShoot = false;
                var c = new UserCmd();
                c.Ski = true;
                c.Pitch = -0.45;
                c.Attack = true;
                world.Events.Clear();
                double landed = -1;
                double burst = -1;
                for (int i = 0; i < 1200 && burst < 0; i++)
                {
                    world.Step(c);
                    c.Attack = false;
                    for (int k = 0; k < world.Events.Count; k++)
                    {
                        GameEvent ev = world.Events[k];
                        if (ev.Owner != Consts.Player) continue;
                        if (ev.Type == EventType.Bounce && landed < 0) landed = world.Time;
                        if (ev.Type == EventType.Impact && ev.Weapon == Consts.WRocket) burst = world.Time;
                    }
                    world.Events.Clear();
                }
                double fuse = world.Classes[Classes.Heavy].Weapons[Consts.WRocket].Fuse;
                must(landed >= 0, "a Heavy's shell fired at the ground never came off it");
                must(burst >= 0, "a Heavy's shell never went off");
                must(landed < 0 || burst < 0 || Math.Abs(burst - landed - fuse) < 0.05, "a Heavy's shell went off " + (burst - landed).ToString("F2", CultureInfo.InvariantCulture) + " s after it landed, not " + fuse.ToString("F2", CultureInfo.InvariantCulture));
            }
            Console.WriteLine("  classes: " + (ok ? "as they should be" : "WRONG"));
            return ok;
        }

        private static bool Verbose;
        /// <summary>How long to play each team game for, if not the usual.</summary>
        private static double Long;

        /// <summary>What is built on the ground behaves as floor, wall, ceiling and cover.</summary>
        private static bool Structures()
        {
            bool ok = true;
            Action<bool, string> must = (fine, what) =>
            {
                if (fine) return;
                ok = false;
                Console.WriteLine("  WRONG: " + what);
            };
            var s = new Solids();
            s.Add(0, 0, 5, 5, 0, 10);
            // A ramp north of it, from the ground at its near end up to 6.
            s.Add(0, 30, 3, 10, -1, 6, 0, 6);
            double y = 0, nx = 0, ny = 1, nz = 0;
            s.Floor(0, 0, 10.4, ref y, ref nx, ref ny, ref nz);
            must(Math.Abs(y - 10) < 1e-9, "a body on top of a block does not stand on it");
            y = 0;
            s.Floor(0, 0, 2, ref y, ref nx, ref ny, ref nz);
            must(y == 0, "a body beside a tall block was lifted onto it");
            y = 0;
            ny = 1;
            nz = 0;
            s.Floor(0, 30, 3, ref y, ref nx, ref ny, ref nz);
            must(Math.Abs(y - 3) < 1e-6 && nz < -0.1 && ny > 0.9, "the middle of a ramp is not half way up it, sloping");
            // Walking into the side of the block: put back outside it.
            var from = new Vec3(-8, 1, 0);
            var v = new Vec3(40, 0, 0);
            double px = -3, py = 1, pz = 0;
            s.Walls(from, ref px, ref py, ref pz, v);
            must(px <= -5 - Solids.BodyRadius + 1e-6 && v.X <= 0, "a body walked into a block");
            // Coming up underneath a deck: no higher.
            var deck = new Solids();
            deck.Add(0, 0, 6, 6, 8, 9);
            from.Set(0, 2, 0);
            v.Set(0, 30, 0);
            px = 0;
            py = 6;
            pz = 0;
            deck.Walls(from, ref px, ref py, ref pz, v);
            must(py <= 8 - Solids.BodyHeight + 1e-6 && v.Y <= 0, "a body rose through a deck from underneath");
            y = 0;
            deck.Floor(0, 0, 0, ref y, ref nx, ref ny, ref nz);
            must(y == 0, "a body under a deck was lifted onto it");
            // A shot stops where it meets the block, and nothing is seen through it.
            var n = new Vec3();
            double hit = s.Trace(-20, 5, 0, 20, 5, 0, n);
            must(Math.Abs(hit - 0.375) < 1e-6 && n.X < -0.9, "a shot did not stop at the face of a block");
            must(s.Blocked(-20, 5, 0, 20, 5, 0) && !s.Blocked(-20, 11, 0, 20, 11, 0), "a block does not hide what is behind it, or hides what is above it");
            Console.WriteLine("  structures: " + (ok ? "as they should be" : "WRONG"));
            return ok;
        }

        /// <summary>The two team games: the ground is fair, nobody starts in a wall, and a match of bots goes somewhere.</summary>
        private static bool Objectives(GameMode mode)
        {
            bool ok = true;
            Action<bool, string> must = (fine, what) =>
            {
                if (fine) return;
                ok = false;
                Console.WriteLine("  WRONG: " + what);
            };
            var took = Stopwatch.StartNew();
            Heightfield terrain = Frontier.BuildTerrain(mode);
            MapData map = Frontier.Build(mode, terrain);
            double built = took.Elapsed.TotalMilliseconds;
            ObjectiveDef def = map.Objective;

            // The same ground turned half way round, level where the bases are, and level at its edge.
            double worst = 0;
            for (double z = -900; z <= 900; z += 37)
            {
                for (double x = -900; x <= 900; x += 41) worst = Math.Max(worst, Math.Abs(terrain.Height(x, z) - terrain.Height(-x, -z)));
            }
            must(worst < 1e-3, "the ground is not the same from both ends (" + worst.ToString("F3", CultureInfo.InvariantCulture) + " out)");
            for (int k = 0; k < 2; k++)
            {
                Vec3 b = def.Bases[k];
                double off = 0;
                for (int a = 0; a < 8; a++) off = Math.Max(off, Math.Abs(terrain.Height(b.X + Math.Cos(a * 0.785) * 80, b.Z + Math.Sin(a * 0.785) * 80) - b.Y));
                must(off < 0.05, "a base does not stand on level ground");
            }
            double e = terrain.Extent;
            must(Math.Abs(terrain.Height(e, 0) - terrain.Height(-e, e)) < 1e-3 && Math.Abs(terrain.Height(0, -e) - terrain.Height(e * 0.6, e)) < 1e-3, "the ground does not end level");
            must(Math.Abs(def.Bases[0].Y - def.Bases[1].Y) < 1e-3 && def.Bases[0].X < 0 && def.Bases[1].X > 0, "the bases are not a pair");

            // Nobody starts in a wall, or off the ground.
            var from = new Vec3();
            var still = new Vec3();
            for (int k = 0; k < 2; k++)
            {
                must(def.Spawns[k].Count >= Math.Min(def.TeamSize, 12), "too few places to start");
                foreach (SpawnPoint sp in def.Spawns[k])
                {
                    double px = sp.Pos.X, py = sp.Pos.Y, pz = sp.Pos.Z;
                    from.Copy(sp.Pos);
                    map.Solids.Walls(from, ref px, ref py, ref pz, still);
                    double y = sp.Pos.Y, nx = 0, ny = 1, nz = 0;
                    map.Solids.Floor(sp.Pos.X, sp.Pos.Z, sp.Pos.Y, ref y, ref nx, ref ny, ref nz);
                    if (px != sp.Pos.X || pz != sp.Pos.Z || y != sp.Pos.Y) must(false, "a place to start is in or on something built");
                    if ((sp.Pos.X < 0) != (k == 0)) must(false, "a place to start is at the wrong end");
                }
            }

            var w = new World(map);
            must(w.Objective != null && w.Teams.Count == 2 && w.Teams[0].Members.Count == def.TeamSize && w.Teams[1].Members.Count == def.TeamSize, "the two teams are not " + def.TeamSize + " a side");
            must(w.SideOf(Consts.Player) == 0, "the player is not on the first team");
            var cmd = new UserCmd();
            cmd.Ski = true;
            int taken = 0, captured = 0, returned = 0, dropped = 0, pointsTaken = 0, kills = 0, fired = 0, hits = 0;
            int bots = 0;
            foreach (Target t in w.Targets)
            {
                if (t.Body != null) bots++;
            }
            var lastX = new double[w.Targets.Count];
            var lastZ = new double[w.Targets.Count];
            int windows = 0, stuck = 0;
            double seconds = Long > 0 ? Long : mode == GameMode.Ctf ? 300 : 180;
            int ticks = (int)Math.Round(seconds / Consts.TickDt);
            took.Restart();
            double firstTaken = -1, firstPoint = -1;
            int ran = 0;
            for (int i = 0; i < ticks && !w.Over; i++)
            {
                w.Step(cmd);
                ran++;
                foreach (GameEvent ev in w.Events)
                {
                    switch (ev.Type)
                    {
                        case EventType.FlagTaken:
                            taken++;
                            if (firstTaken < 0) firstTaken = w.Time;
                            break;
                        case EventType.FlagCaptured: captured++; break;
                        case EventType.FlagReturned: returned++; break;
                        case EventType.FlagDropped: dropped++; break;
                        case EventType.PointTaken:
                            pointsTaken++;
                            if (firstPoint < 0) firstPoint = w.Time;
                            break;
                        case EventType.Kill: kills++; break;
                        case EventType.PlayerDeath: kills++; break;
                        case EventType.Fire: fired++; break;
                        case EventType.Hit: hits++; break;
                    }
                }
                w.Events.Clear();
                // Every ten seconds: is anybody who is up where they were ten seconds ago?
                if (i % 1200 == 0)
                {
                    foreach (Target t in w.Targets)
                    {
                        if (t.Body == null) continue;
                        if (double.IsNaN(t.Pos.X + t.Pos.Y + t.Pos.Z) || M.Hypot(t.Pos.X, t.Pos.Z) > map.PlayRadius + 80)
                        {
                            must(false, "a bot is nowhere, or out of the map");
                            break;
                        }
                        if (i > 0 && t.Alive)
                        {
                            windows++;
                            if (M.Hypot(t.Pos.X - lastX[t.Id], t.Pos.Z - lastZ[t.Id]) < 1.5)
                            {
                                stuck++;
                                if (Verbose && stuck <= 40)
                                {
                                    Console.WriteLine("    stuck: bot " + t.Id + " (team " + w.SideOf(t.Id) + ") at " + t.Pos.X.ToString("F1", CultureInfo.InvariantCulture) + ", " + t.Pos.Z.ToString("F1", CultureInfo.InvariantCulture)
                                        + ", " + (t.Pos.Y - Consts.GlideHover - terrain.Height(t.Pos.X, t.Pos.Z)).ToString("F1", CultureInfo.InvariantCulture) + " up; seeking " + (t.Seek ? t.SeekX.ToString("F0", CultureInfo.InvariantCulture) + ", " + t.SeekZ.ToString("F0", CultureInfo.InvariantCulture) : "nothing")
                                        + "; prey " + t.Prey + "; sees " + t.Sees + "; at " + w.Time.ToString("F0", CultureInfo.InvariantCulture) + " s");
                                }
                            }
                        }
                        lastX[t.Id] = t.Pos.X;
                        lastZ[t.Id] = t.Pos.Z;
                    }
                }
            }
            double perTick = took.Elapsed.TotalMilliseconds / Math.Max(1, ran);
            must(windows > 0 && stuck <= windows * 0.03, "bots get stuck: " + stuck + " times in " + windows);
            string told;
            if (mode == GameMode.Ctf)
            {
                must(taken > 0, "nobody took a flag in " + seconds + " seconds");
                must(returned + captured > 0, "no flag was ever brought back or home");
                told = taken + " taken (the first after " + firstTaken.ToString("F0", CultureInfo.InvariantCulture) + " s), " + dropped + " dropped, " + returned + " returned, " + captured + " captured";
            }
            else
            {
                must(pointsTaken > 0 && firstPoint < 60, "no place was taken in the first minute");
                must(w.TeamScore[0] + w.TeamScore[1] > 0, "holding places scored nothing");
                int held = 0;
                foreach (PointState pt in w.Points)
                {
                    if (pt.Owner >= 0) held++;
                }
                told = pointsTaken + " changes of hands (the first after " + firstPoint.ToString("F0", CultureInfo.InvariantCulture) + " s), " + held + " of " + w.Points.Length + " held at the end";
            }
            Console.WriteLine("  " + Modes.Name(mode) + ": " + (bots + 1) + " players, " + map.Solids.Blocks.Count + " blocks, ground in " + built.ToString("F0", CultureInfo.InvariantCulture) + " ms; " + (ran * Consts.TickDt).ToString("F0", CultureInfo.InvariantCulture) + " s played at "
                + perTick.ToString("F3", CultureInfo.InvariantCulture) + " ms a tick; score " + w.TeamScore[0] + " - " + w.TeamScore[1] + "; " + told + "; " + fired + " shots, " + hits + " hits, " + kills + " downed; stuck " + stuck + "/" + windows + (ok ? "" : "  WRONG"));
            return ok;
        }

        public static int Main(string[] args)
        {
            if (!Structures())
            {
                Console.WriteLine("FAILED: what is built does not behave");
                return 1;
            }
            Verbose = Array.IndexOf(args, "verbose") >= 0;
            foreach (string a in args)
            {
                if (a.StartsWith("long=", StringComparison.Ordinal)) Long = double.Parse(a.Substring(5), CultureInfo.InvariantCulture);
            }
            if (Array.IndexOf(args, "objectives") >= 0)
            {
                bool fine = Objectives(GameMode.Ctf);
                fine = Objectives(GameMode.Domination) && fine;
                Console.WriteLine(fine ? "ok" : "FAILED");
                return fine ? 0 : 1;
            }
            Console.WriteLine("the solids:");
            if (!Shapes())
            {
                Console.WriteLine("FAILED: a solid is not what it should be");
                return 1;
            }
            if (!ClassRules())
            {
                Console.WriteLine("FAILED: the classes are not what they should be");
                return 1;
            }

            double seconds = 20;
            // crowd=63: a battle royale against that many bots, to see what a crowd costs.
            int crowd = 0;
            var modes = new List<GameMode>();
            foreach (string a in args)
            {
                GameMode m;
                double s;
                if (a.StartsWith("crowd=", StringComparison.Ordinal)) crowd = int.Parse(a.Substring(6), CultureInfo.InvariantCulture);
                else if (Modes.TryParse(a, out m)) modes.Add(m);
                else if (double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out s)) seconds = s;
            }
            if (modes.Count == 0)
            {
                modes.Add(GameMode.Deathmatch);
                modes.Add(GameMode.Royale);
            }

            var game = new Game(null, 48000);
            if (crowd > 0)
            {
                game.CrowdBots = crowd;
                modes.Clear();
                modes.Add(GameMode.Royale);
            }
            game.Log = Console.WriteLine;
            game.MatchSeed = 4242;
            var pilot = new Autopilot();
            game.Autopilot = pilot.Drive;
            bool playing = false;
            game.OnPlayingChanged = on => playing = on;

            // Building the arena: the menu shows how far along it is.
            var took = Stopwatch.StartNew();
            game.Load();
            double now = 0;
            const double frame = 1.0 / 60;
            while (game.State == GameState.Loading)
            {
                game.Frame(now, 1280, 720);
                Thread.Sleep(5);
                if (took.Elapsed.TotalSeconds > 120)
                {
                    Fail("the arena was not built within two minutes: " + game.Menu.Note);
                    return 1;
                }
            }
            Console.WriteLine("arena ready in " + took.Elapsed.TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture) + " ms");
            if (game.Ground == null || game.BaseGround == null) Fail("no ground to draw");

            // Behind the menu the arena turns slowly, with nobody shooting.
            for (int i = 0; i < 120; i++)
            {
                now += frame;
                game.Frame(now, 1280, 720);
                if (!Drawable(game)) Fail("behind the menu: something to draw is not a number");
            }

            var sound = new float[512 * 2];
            foreach (GameMode mode in modes)
            {
                game.Settings.Data.Mode = mode;
                game.Settings.Commit();
                game.Menu.OnNewMatch();
                if (game.State != GameState.Playing || !playing) Fail(Modes.Name(mode) + ": Play did not start play");
                if (game.World.Mode != mode) Fail(Modes.Name(mode) + ": the match is a " + Modes.Name(game.World.Mode));

                int frames = (int)(seconds * 60);
                int warm = Math.Min(frames / 3, 300);
                long dirty = 0;
                long worst = 0;
                int dirtyFrames = 0;
                int events = 0;
                double peak = 0;
                int mostGlows = 0;
                var clock = new Stopwatch();
                double ms = 0;
                double worstMs = 0;
                for (int i = 0; i < frames; i++)
                {
                    now += frame;
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    clock.Restart();
                    game.Frame(now, 1280, 720);
                    double t = clock.Elapsed.TotalMilliseconds;
                    long made = GC.GetAllocatedBytesForCurrentThread() - before;
                    // (The sound for this frame: 800 samples of it, near enough.)
                    game.Sfx.Render(sound, 2, 48000);
                    game.Sfx.Render(sound, 2, 48000);
                    for (int k = 0; k < sound.Length; k++)
                    {
                        if (float.IsNaN(sound[k])) Fail(Modes.Name(mode) + ": the sound is not a number");
                        if (Math.Abs(sound[k]) > peak) peak = Math.Abs(sound[k]);
                    }
                    if (!Drawable(game)) Fail(Modes.Name(mode) + ": frame " + i + ": something to draw is not a number");
                    mostGlows = Math.Max(mostGlows, game.Effects.Additive.InstanceCount);
                    if (i >= warm)
                    {
                        ms += t;
                        worstMs = Math.Max(worstMs, t);
                        if (made > 0)
                        {
                            dirty += made;
                            dirtyFrames++;
                            worst = Math.Max(worst, made);
                        }
                    }
                    events = game.World.Tick;
                    // Every eight seconds, change class as the keys would: asked for twice, since it costs a life.
                    if (i % 480 == 240 && !game.World.Royale)
                    {
                        InputAction to = InputAction.ClassFirst + (i / 480 + (mode == GameMode.Deathmatch ? 0 : 2)) % 4;
                        game.Input.OnAction(to);
                        game.Input.OnAction(to);
                    }
                    // (Knocked out, or the match decided: start the next, as Enter would.)
                    if (game.World.Over || (game.World.Royale && !game.World.Player.Alive))
                    {
                        if (i % 240 == 0) game.Input.OnAction(InputAction.Restart);
                    }
                }
                int counted = Math.Max(1, frames - warm);
                Console.WriteLine(
                    Modes.Name(mode) + ": " + frames + " frames, " + events + " ticks into the last match, " + (ms / counted).ToString("F3", CultureInfo.InvariantCulture) + " ms a frame (worst "
                    + worstMs.ToString("F2", CultureInfo.InvariantCulture) + "), most glows " + mostGlows + ", loudest sample " + peak.ToString("F3", CultureInfo.InvariantCulture) + ", " + dirtyFrames
                    + " frames allocated (" + dirty + " bytes in all, " + worst + " at worst)");
                // Things that happen now and then (a line for the kill feed, a list growing to its
                // working size) may make something. A frame of ordinary play must not: this is the
                // litter that ends in a hitch when it is swept up.
                if (dirty > counted * 24L) Fail(Modes.Name(mode) + ": play leaves litter behind it: " + (dirty / counted) + " bytes a frame");
                if (peak <= 0) Fail(Modes.Name(mode) + ": no sound at all");
                if (peak > 1.0001) Fail(Modes.Name(mode) + ": the sound clips (" + peak.ToString("F3", CultureInfo.InvariantCulture) + ")");

                // Pause, and carry on.
                game.Pause();
                if (game.State != GameState.Menu || playing) Fail(Modes.Name(mode) + ": pausing did not pause");
                bool drew = false;
                for (int i = 0; i < 30; i++)
                {
                    now += frame;
                    drew |= game.Frame(now, 1280, 720);
                }
                if (!drew) Fail(Modes.Name(mode) + ": nothing was redrawn while paused");
                game.Play();
                if (game.State != GameState.Playing) Fail(Modes.Name(mode) + ": resuming did not resume");
            }
            game.Shutdown();
            Console.WriteLine(failures == 0 ? "ok" : failures + " failures");
            return failures == 0 ? 0 : 1;
        }
    }
}
