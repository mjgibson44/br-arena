// The Gorb: in capture the flag and domination, each team has one great cloud in its own colour,
// high over the battlefield, that sees the map from above and fights by what it builds.
//
//   It drifts slowly about in one level plane, and nothing on the ground can touch it.
//   Every kill its team makes earns it orbos, and orbos are what it spends:
//
//     turret          a post that shoots the nearest enemy it can see
//     healing station heals its own side's players who stand near it
//     wall            a slab of stone, solid like anything else built on the map
//     boost pad       throws its own side's players up and onwards as they cross it
//     black hole      a well that drags the other side's players in towards it, and hurts them at its heart
//     laser           a great beam down from the cloud, that burns whatever of the other side is under it
//                     (it gathers for a good second and a half first, with its mark on the ground: room to get out)
//
//   It flies low enough to be reached with the booster. Anyone of the other side who comes up into
//   it is hurt for as long as they stay; its own side are healed.
//
//   What it builds can be shot down by the other side (with the blast's splash: the bots aim for
//   it when there is nobody to shoot at). It cannot build in the sky or off the map, nor too near
//   a flag's stand, nor too far from where it is.
//
// The player can be their team's Gorb; otherwise a bot is. The other team's is always a bot.
//
// (The web version has no such thing, nor these two games.)

using System;
using System.Collections.Generic;

namespace Pit.Sim
{
    /// <summary>What a Gorb can do with its orbos. The order is the order they are offered in (keys 1 to 5).</summary>
    public enum GorbTool
    {
        Turret,
        Healer,
        Wall,
        Pad,
        BlackHole,
        Laser,
    }

    /// <summary>Something a Gorb has built.</summary>
    public sealed class Build
    {
        public int Id;
        public GorbTool Kind;
        public int Team;
        /// <summary>Where it stands: on the ground (or whatever is built there) under its middle.</summary>
        public readonly Vec3 Pos = new Vec3();
        /// <summary>Which way it is turned (a wall's length, and the way a pad throws you).</summary>
        public double Yaw;
        public double Health;
        public double MaxHealth;
        public bool Active;
        public double BuiltAt;
        /// <summary>A turret: when it may fire again, and when it last did, and at what.</summary>
        public double NextShot;
        public double ShotAt = -100;
        public readonly Vec3 ShotTo = new Vec3();
        /// <summary>A healing station: it is healing somebody just now.</summary>
        public bool Healing;
        /// <summary>A wall: the block it is to everything that moves.</summary>
        public Block Block;
    }

    /// <summary>A team's Gorb.</summary>
    public sealed class GorbState
    {
        public int Team;
        /// <summary>Where it is, on its plane, and where it was the tick before (for drawing it).</summary>
        public double X, Z, PrevX, PrevZ;
        public double Vx, Vz;
        public int Orbos;
        /// <summary>The player is at its controls (team 0 only).</summary>
        public bool Human;
        /// <summary>The laser: when it starts to burn (it gathers before that), when it stops, and where.</summary>
        public double LaserFrom = -100, LaserUntil = -100;
        public double LaserX, LaserZ;
        /// <summary>When the laser may be fired again.</summary>
        public double LaserReady;
        /// <summary>The black hole: where, from when until when, and when another may be made.</summary>
        public double HoleX, HoleY, HoleZ;
        public double HoleFrom = -100, HoleUntil = -100;
        public double HoleReady;
        /// <summary>It is hurting someone of the other side, or healing one of its own, who has come up into it.</summary>
        public bool Stinging, Mending;

        /// <summary>The black hole is pulling.</summary>
        public bool Holing(double time)
        {
            return time >= HoleFrom && time < HoleUntil;
        }
        /// <summary>Bots: when to think again about where to go and what to spend on, and where it is going.</summary>
        public double ThinkAt;
        /// <summary>Bots: when it may next build something.</summary>
        public double SpendAt;
        public double GoalX, GoalZ;
        /// <summary>How many of each kind it has standing.</summary>
        public readonly int[] Count = new int[GorbTools.Count];
        /// <summary>Orbos earned and spent this match, for the end of it.</summary>
        public int Earned, Spent;

        /// <summary>The laser is gathering or burning.</summary>
        public bool Lasering(double time)
        {
            return time < LaserUntil;
        }
    }

    /// <summary>What a person at a Gorb's controls asks of it, each tick.</summary>
    public sealed class GorbCmd
    {
        /// <summary>-1...1 along the world's x and z.</summary>
        public double MoveX, MoveZ;
        /// <summary>Where on the ground the cursor points.</summary>
        public double CursorX, CursorZ;
        public bool HasCursor;
        /// <summary>What to use, and whether to use it this tick (a press, not a hold).</summary>
        public GorbTool Tool;
        public bool Use;
        /// <summary>Which way a wall or a pad is turned, radians.</summary>
        public double Yaw;
    }

    public static class GorbTools
    {
        public const int Count = 6;
        public static readonly string[] Names = { "Turret", "Healing station", "Wall", "Boost pad", "Black hole", "Laser" };
        /// <summary>What each costs, in orbos.</summary>
        public static readonly int[] Cost = { 4, 3, 1, 1, 4, 2 };
        /// <summary>How many of each a team may have standing at once (the black hole and the laser: no limit, but a wait between).</summary>
        public static readonly int[] Cap = { 4, 3, 10, 4, 0, 0 };
        /// <summary>How much each can take before it falls.</summary>
        public static readonly double[] Health = { 320, 260, 600, 180, 0, 0 };
        /// <summary>How near something has to come to be caught in a blast on it: about how far it reaches from its middle.</summary>
        public static readonly double[] Reach = { 2.2, 2.6, 0, 3.6, 0, 0 };

        /// <summary>Used up at once, rather than built and left standing.</summary>
        public static bool Spent(GorbTool tool)
        {
            return tool == GorbTool.Laser || tool == GorbTool.BlackHole;
        }
    }

    public sealed partial class World
    {
        /// <summary>How high the Gorbs fly: one level, this far over the sand of the field, low enough for a booster to reach.</summary>
        public double CloudY { get; private set; }
        public const double CloudOverGround = 72;
        /// <summary>How far a cloud reaches across from its middle, and up and down: what counts as being in it.</summary>
        public const double CloudRadius = 30;
        public const double CloudDepth = 14;
        /// <summary>What it does a second to the other side in it, and heals its own.</summary>
        private const double CloudSting = 30;
        private const double CloudMend = 30;
        /// <summary>How fast a Gorb drifts, metres a second, and how quickly it gets up to that.</summary>
        public const double GorbSpeed = 32;
        private const double GorbAccel = 40;
        /// <summary>It builds, and fires, no further than this from the ground under it.</summary>
        public const double GorbReach = 300;
        /// <summary>What each Gorb has to begin with, and what each kill its side makes earns it.</summary>
        private const int GorbStartOrbos = 8;
        private const int OrbosPerKill = 1;
        /// <summary>The laser: how long it gathers before it burns, how long it burns, how wide it is, what it does a second, and how long before another.</summary>
        public const double LaserGather = 1.6;
        public const double LaserBurn = 1.4;
        public const double LaserRadius = 7;
        private const double LaserDps = 150;
        private const double LaserBuildDps = 260;
        private const double LaserCooldown = 7;
        private const int LaserPulseTicks = 12;
        /// <summary>The black hole: how far it pulls from, how hard (at the edge, and at the heart), how long it lasts, what it does at its heart, and how long before another.</summary>
        public const double HoleRadius = 42;
        public const double HoleCore = 5;
        private const double HolePullEdge = 14;
        private const double HolePullCore = 70;
        public const double HoleTime = 6;
        private const double HoleDps = 45;
        private const double HoleCooldown = 14;
        /// <summary>How high over the ground its heart is.</summary>
        public const double HoleLift = 4;
        /// <summary>A turret: how far it sees, how often it fires, and what one of its bolts does.</summary>
        public const double TurretRange = 110;
        private const double TurretRefire = 0.85;
        private const double TurretDamage = 15;
        /// <summary>How high a turret's gun is, and a healing station's lamp.</summary>
        public const double TurretHeight = 4.2;
        public const double HealerHeight = 3;
        /// <summary>A healing station: how far it reaches, and how fast it heals.</summary>
        public const double HealRadius = 16;
        private const double HealRate = 30;
        /// <summary>A wall: half its length, half its thickness, and its height.</summary>
        public const double WallHalfLength = 7;
        public const double WallHalfThick = 1.3;
        public const double WallHeight = 8;
        /// <summary>A pad: how near its middle you have to cross it, and how hard it throws you up and along.</summary>
        public const double PadRadius = 5;
        private const double PadUp = 40;
        private const double PadAlong = 28;
        /// <summary>Nothing is built nearer than this to something else of the same side's, or to a flag's stand.</summary>
        private const double BuildSpacing = 6;
        private const double StandClear = 16;
        /// <summary>The bots shoot at what the other side has built from no further than this.</summary>
        private const double BotBuildRange = 150;

        /// <summary>The two Gorbs, by team, in these two games; null in any other.</summary>
        public GorbState[] Gorbs { get; private set; }
        /// <summary>Everything the Gorbs have built that is still standing (and some that is not: see Build.Active).</summary>
        public readonly List<Build> Builds = new List<Build>();
        /// <summary>The player is their team's Gorb, and not on the ground at all.</summary>
        public bool PlayerGorb { get; private set; }
        /// <summary>What the player at their Gorb's controls asks of it. Set before each Step.</summary>
        public readonly GorbCmd GorbInput = new GorbCmd();
        /// <summary>Why the last thing the player asked of their Gorb could not be done, or null if it was.</summary>
        public string GorbRefusal;

        private int nextBuildId = 1;
        private WeaponDef laserDef;
        private WeaponDef turretDef;

        /// <summary>Who gets the credit for what a team's Gorb does: the player, when it is theirs.</summary>
        public int GorbCredit(int team)
        {
            return team == 0 && PlayerGorb ? PLAYER : Consts.GorbId(team);
        }

        /// <summary>The start of one of the two games: a Gorb over each base.</summary>
        private void RaiseGorbs()
        {
            Gorbs = new GorbState[2];
            // How high to fly: over the sand of the field as it mostly is.
            double sum = 0;
            int samples = 0;
            for (int i = -6; i <= 6; i++)
            {
                for (int j = -4; j <= 4; j++)
                {
                    sum += Terrain.Height(Objective.Bases[0].X * i / 6.0, Objective.Bases[0].X * j / 6.0);
                    samples++;
                }
            }
            CloudY = sum / samples + CloudOverGround;
            for (int k = 0; k < 2; k++)
            {
                Vec3 b = Objective.Bases[k];
                // (A little way out from the base, towards the middle.)
                double x = b.X * 0.85;
                double z = b.Z * 0.85;
                Gorbs[k] = new GorbState { Team = k, X = x, Z = z, PrevX = x, PrevZ = z, GoalX = x, GoalZ = z, Orbos = GorbStartOrbos, ThinkAt = 1 + k * 0.5 };
                // What it does is its side's: nobody is hurt by their own side's Gorb.
                teamOf[Consts.GorbId(k)] = Teams[k];
            }
            laserDef = Weapons[W_ROCKET].Clone();
            laserDef.Knock = 0.25;
            turretDef = Weapons[W_ORB].Clone();
            turretDef.Knock = 0.4;
        }

        /// <summary>
        /// The player becomes their team's Gorb (leaving the ground: with no cost, but whatever flag
        /// they had falls where they were), or comes down from it, to appear at their base shortly.
        /// </summary>
        public void SetPlayerGorb(bool on)
        {
            if (Gorbs == null || on == PlayerGorb) return;
            PlayerState p = Player;
            PlayerGorb = on;
            Gorbs[0].Human = on;
            if (on)
            {
                if (PlayerUp) DropFlag(PLAYER);
                p.Down = true;
                p.Health = 0;
                p.Velocity.Set(0, 0, 0);
                p.Boosting = false;
                p.Skiing = false;
                p.RespawnAt = double.PositiveInfinity;
                playerHitBy = NOBODY;
            }
            else if (p.Alive)
            {
                p.Down = true;
                p.RespawnAt = Time + 1;
            }
        }

        /// <summary>The Gorbs, and everything they have built, for one tick.</summary>
        private void UpdateGorbs(double dt)
        {
            for (int k = 0; k < 2; k++)
            {
                GorbState g = Gorbs[k];
                g.PrevX = g.X;
                g.PrevZ = g.Z;
                double mx, mz;
                if (g.Human)
                {
                    mx = GorbInput.MoveX;
                    mz = GorbInput.MoveZ;
                }
                else
                {
                    if (Time >= g.ThinkAt) GorbThink(g);
                    double dx = g.GoalX - g.X;
                    double dz = g.GoalZ - g.Z;
                    double d = M.Hypot(dx, dz);
                    // (Easing in as it arrives.)
                    double k2 = d > 30 ? 1 : d / 30;
                    mx = d > 1 ? dx / d * k2 : 0;
                    mz = d > 1 ? dz / d * k2 : 0;
                }
                double ml = M.Hypot(mx, mz);
                if (ml > 1)
                {
                    mx /= ml;
                    mz /= ml;
                }
                // Towards the speed asked for, never at once: it is a cloud.
                double wx = mx * GorbSpeed - g.Vx;
                double wz = mz * GorbSpeed - g.Vz;
                double wl = M.Hypot(wx, wz);
                double most = GorbAccel * dt;
                if (wl > most)
                {
                    wx *= most / wl;
                    wz *= most / wl;
                }
                g.Vx += wx;
                g.Vz += wz;
                g.X += g.Vx * dt;
                g.Z += g.Vz * dt;
                // It stays over the arena.
                double r = M.Hypot(g.X, g.Z);
                double edge = Map.PlayRadius - 40;
                if (r > edge)
                {
                    g.X *= edge / r;
                    g.Z *= edge / r;
                    g.Vx = 0;
                    g.Vz = 0;
                }
                if (g.Human)
                {
                    if (GorbInput.Use)
                    {
                        GorbRefusal = null;
                        if (GorbInput.HasCursor) GorbRefusal = GorbUse(g, GorbInput.Tool, GorbInput.CursorX, GorbInput.CursorZ, GorbInput.Yaw);
                        else GorbRefusal = "Point at the ground";
                        GorbInput.Use = false;
                    }
                }
                UpdateLaser(g, dt);
                UpdateHole(g, dt);
                UpdateCloud(g);
            }
            UpdateBuilds(dt);
        }

        /// <summary>Can the Gorb use this tool here? Null if so; otherwise why not.</summary>
        public string GorbCan(GorbState g, GorbTool tool, double x, double z)
        {
            int kind = (int)tool;
            if (g.Orbos < GorbTools.Cost[kind]) return "Not enough orbos";
            if (M.Hypot(x - g.X, z - g.Z) > GorbReach) return "Too far from your cloud";
            if (M.Hypot(x, z) > Map.PlayRadius - 12) return "Off the edge of the arena";
            if (tool == GorbTool.Laser)
            {
                if (Time < g.LaserReady) return "The laser is not ready yet";
                return null;
            }
            if (tool == GorbTool.BlackHole)
            {
                if (Time < g.HoleReady) return "The black hole is not ready yet";
                return null;
            }
            if (g.Count[kind] >= GorbTools.Cap[kind]) return "You have as many of those as you may";
            if (Objective.Stands != null)
            {
                for (int k = 0; k < Objective.Stands.Length; k++)
                {
                    Vec3 s = Objective.Stands[k];
                    if (M.Hypot(x - s.X, z - s.Z) < StandClear) return "Too near a flag";
                }
            }
            for (int i = 0; i < Builds.Count; i++)
            {
                Build b = Builds[i];
                if (!b.Active) continue;
                if (M.Hypot(x - b.Pos.X, z - b.Pos.Z) < (b.Kind == GorbTool.Wall || tool == GorbTool.Wall ? 3 : BuildSpacing)) return "Too near something already built";
            }
            return null;
        }

        /// <summary>Spend orbos: build, or fire the laser, at (x, z). Null if it was done; otherwise why not.</summary>
        private string GorbUse(GorbState g, GorbTool tool, double x, double z, double yaw)
        {
            string no = GorbCan(g, tool, x, z);
            if (no != null) return no;
            int kind = (int)tool;
            g.Orbos -= GorbTools.Cost[kind];
            g.Spent += GorbTools.Cost[kind];
            if (tool == GorbTool.Laser)
            {
                g.LaserX = x;
                g.LaserZ = z;
                g.LaserFrom = Time + LaserGather;
                g.LaserUntil = g.LaserFrom + LaserBurn;
                g.LaserReady = g.LaserUntil + LaserCooldown;
                GameEvent ev = Events.Emit(EventType.GorbLaser);
                ev.Team = g.Team;
                ev.Pos.Set(x, GroundAt(x, z), z);
                return null;
            }
            if (tool == GorbTool.BlackHole)
            {
                g.HoleX = x;
                g.HoleY = GroundAt(x, z) + HoleLift;
                g.HoleZ = z;
                g.HoleFrom = Time;
                g.HoleUntil = Time + HoleTime;
                g.HoleReady = g.HoleUntil + HoleCooldown;
                GameEvent ev = Events.Emit(EventType.GorbHole);
                ev.Team = g.Team;
                ev.Pos.Set(x, g.HoleY, z);
                return null;
            }
            Build b = null;
            // (Those that have fallen are used again: a match leaves no litter.)
            for (int i = 0; i < Builds.Count && b == null; i++) if (!Builds[i].Active && Builds[i].Block == null) b = Builds[i];
            if (b == null)
            {
                b = new Build();
                Builds.Add(b);
            }
            b.Id = nextBuildId++;
            b.Kind = tool;
            b.Team = g.Team;
            b.Pos.Set(x, GroundAt(x, z), z);
            b.Yaw = yaw;
            b.MaxHealth = GorbTools.Health[kind];
            b.Health = b.MaxHealth;
            b.Active = true;
            b.BuiltAt = Time;
            b.NextShot = Time + 1;
            b.ShotAt = -100;
            b.Healing = false;
            if (tool == GorbTool.Wall)
            {
                // Down into the ground a little at its lower end, so that nothing passes under it.
                double cx = Math.Cos(yaw) * WallHalfLength;
                double cz = -Math.Sin(yaw) * WallHalfLength;
                double low = Math.Min(GroundAt(x + cx, z + cz), GroundAt(x - cx, z - cz));
                double high = Math.Max(GroundAt(x + cx, z + cz), GroundAt(x - cx, z - cz));
                low = Math.Min(low, b.Pos.Y);
                high = Math.Max(high, b.Pos.Y);
                b.Block = Solids.Add(x, z, WallHalfLength, WallHalfThick, low - 3, high + WallHeight, yaw, 0, Solids.GorbWall + g.Team);
            }
            g.Count[kind]++;
            {
                GameEvent ev = Events.Emit(EventType.GorbBuilt);
                ev.Team = g.Team;
                ev.Id = kind;
                ev.Pos.Copy(b.Pos);
            }
            return null;
        }

        /// <summary>The height of what is under (x, z): the sand, or whatever is built there.</summary>
        public double GroundAt(double x, double z)
        {
            double ground = Terrain.Height(x, z);
            if (Solids != null) ground = Solids.Under(x, z, 100000, ground);
            return ground;
        }

        private void UpdateLaser(GorbState g, double dt)
        {
            if (Time < g.LaserFrom || Time >= g.LaserUntil) return;
            // (It burns in pulses, ten a second: each one somebody feels, and hears.)
            if (Tick % LaserPulseTicks != 0) return;
            dt = LaserPulseTicks * TICK_DT;
            int credit = GorbCredit(g.Team);
            double x = g.LaserX;
            double z = g.LaserZ;
            for (int i = 0; i < Targets.Count; i++)
            {
                Target t = Targets[i];
                if (t.Body == null || !t.Alive || SideOf(t.Id) == g.Team) continue;
                if (M.Hypot(t.Pos.X - x, t.Pos.Z - z) > LaserRadius + t.Radius) continue;
                dir.Set(0, -1, 0);
                DamageTarget(t, LaserDps * dt, credit, laserDef, t.Pos, true, dir);
            }
            if (g.Team != 0 && PlayerUp)
            {
                Vec3 o = Player.Origin;
                if (M.Hypot(o.X - x, o.Z - z) <= LaserRadius + Classes[Player.Class].Radius)
                {
                    gorbFrom.Set(x, CloudY, z);
                    DamagePlayer(LaserDps * dt, credit, laserDef.Id, gorbFrom);
                }
            }
            for (int i = 0; i < Builds.Count; i++)
            {
                Build b = Builds[i];
                if (!b.Active || b.Team == g.Team) continue;
                if (BuildDistance(b, x, b.Pos.Y + 1, z) > LaserRadius) continue;
                HurtBuild(b, LaserBuildDps * dt, credit);
            }
        }

        private readonly Vec3 gorbFrom = new Vec3();

        /// <summary>The black hole drags the other side's players towards its heart, and hurts whoever is in it.</summary>
        private void UpdateHole(GorbState g, double dt)
        {
            if (!g.Holing(Time)) return;
            bool pulse = Tick % LaserPulseTicks == 0;
            int credit = GorbCredit(g.Team);
            for (int i = 0; i < Targets.Count; i++)
            {
                Target t = Targets[i];
                if (t.Body == null || !t.Alive || SideOf(t.Id) == g.Team) continue;
                if (Pull(g, t.Body, t.Pos, dt) && pulse)
                {
                    dir.Set(0, 1, 0);
                    DamageTarget(t, HoleDps * LaserPulseTicks * TICK_DT, credit, laserDef, t.Pos, true, dir);
                }
            }
            if (g.Team != 0 && PlayerUp)
            {
                PlayerState p = Player;
                eye.Set(p.Origin.X, p.Origin.Y + EyeHeight(), p.Origin.Z);
                if (Pull(g, p, eye, dt) && pulse)
                {
                    gorbFrom.Set(g.HoleX, g.HoleY, g.HoleZ);
                    DamagePlayer(HoleDps * LaserPulseTicks * TICK_DT, credit, laserDef.Id, gorbFrom);
                }
            }
        }

        /// <summary>Pull one body towards a black hole's heart. True if it is at the heart.</summary>
        private bool Pull(GorbState g, GlideBody body, Vec3 at, double dt)
        {
            double dx = g.HoleX - at.X;
            double dy = g.HoleY - at.Y;
            double dz = g.HoleZ - at.Z;
            double d = M.Hypot(dx, dy, dz);
            if (d > HoleRadius) return false;
            if (d < 0.5) return true;
            // Harder the nearer: nothing at the edge to speak of, and at the heart more than a booster can fight.
            double k = 1 - d / HoleRadius;
            double a = HolePullEdge + (HolePullCore - HolePullEdge) * k * k;
            body.Velocity.X += dx / d * a * dt;
            body.Velocity.Y += dy / d * a * dt;
            body.Velocity.Z += dz / d * a * dt;
            // (And round and round is no way out: what it has going sideways it loses.)
            double drag = Math.Max(0, 1 - 1.5 * k * dt);
            body.Velocity.X *= drag;
            body.Velocity.Z *= drag;
            body.Jolted = true;
            return d < HoleCore;
        }

        /// <summary>Anyone who has come up into a Gorb: the other side are hurt, its own side healed.</summary>
        private void UpdateCloud(GorbState g)
        {
            if (Tick % LaserPulseTicks != 0) return;
            double dt = LaserPulseTicks * TICK_DT;
            int credit = GorbCredit(g.Team);
            g.Stinging = false;
            g.Mending = false;
            for (int i = 0; i < Targets.Count; i++)
            {
                Target t = Targets[i];
                if (t.Body == null || !t.Alive || !InCloud(g, t.Pos)) continue;
                if (SideOf(t.Id) == g.Team)
                {
                    if (t.Health < t.MaxHealth)
                    {
                        t.Health = Math.Min(t.MaxHealth, t.Health + CloudMend * dt);
                        g.Mending = true;
                    }
                    continue;
                }
                dir.Set(0, -1, 0);
                DamageTarget(t, CloudSting * dt, credit, turretDef, t.Pos, true, dir);
                g.Stinging = true;
            }
            if (PlayerUp)
            {
                PlayerState p = Player;
                eye.Set(p.Origin.X, p.Origin.Y + EyeHeight(), p.Origin.Z);
                if (!InCloud(g, eye)) return;
                if (g.Team == 0)
                {
                    if (p.Health < p.MaxHealth)
                    {
                        p.Health = Math.Min(p.MaxHealth, p.Health + CloudMend * dt);
                        g.Mending = true;
                    }
                }
                else
                {
                    gorbFrom.Set(g.X, CloudY, g.Z);
                    DamagePlayer(CloudSting * dt, credit, turretDef.Id, gorbFrom);
                    g.Stinging = true;
                }
            }
        }

        private bool InCloud(GorbState g, Vec3 at)
        {
            return Math.Abs(at.Y - CloudY) < CloudDepth && M.Hypot(at.X - g.X, at.Z - g.Z) < CloudRadius;
        }

        private void UpdateBuilds(double dt)
        {
            for (int i = 0; i < Builds.Count; i++)
            {
                Build b = Builds[i];
                if (!b.Active) continue;
                switch (b.Kind)
                {
                    case GorbTool.Turret:
                        if (Time >= b.NextShot) TurretFire(b);
                        break;
                    case GorbTool.Healer:
                        Heal(b, dt);
                        break;
                    case GorbTool.Pad:
                        Throw(b);
                        break;
                }
            }
        }

        /// <summary>A turret looks for the nearest of the other side it can see, and shoots them.</summary>
        private void TurretFire(Build b)
        {
            double gx = b.Pos.X;
            double gy = b.Pos.Y + TurretHeight;
            double gz = b.Pos.Z;
            int best = NOBODY;
            double bestD = TurretRange;
            for (int i = 0; i < Targets.Count; i++)
            {
                Target t = Targets[i];
                if (t.Body == null || !t.Alive || SideOf(t.Id) == b.Team || Time - t.SpawnTime < SpawnGrace) continue;
                double d = M.Hypot(t.Pos.X - gx, t.Pos.Y - gy, t.Pos.Z - gz);
                if (d < bestD && !Hidden(gx, gy, gz, t.Pos.X, t.Pos.Y, t.Pos.Z))
                {
                    bestD = d;
                    best = t.Id;
                }
            }
            if (b.Team != 0 && PlayerUp && Time - playerSpawnTime >= SpawnGrace)
            {
                Vec3 o = Player.Origin;
                double py = o.Y + EyeHeight();
                double d = M.Hypot(o.X - gx, py - gy, o.Z - gz);
                if (d < bestD && !Hidden(gx, gy, gz, o.X, py, o.Z))
                {
                    bestD = d;
                    best = PLAYER;
                }
            }
            if (best == NOBODY)
            {
                // (Looking again shortly.)
                b.NextShot = Time + 0.25;
                return;
            }
            b.NextShot = Time + TurretRefire;
            b.ShotAt = Time;
            gorbFrom.Set(gx, gy, gz);
            int credit = GorbCredit(b.Team);
            if (best == PLAYER)
            {
                Vec3 o = Player.Origin;
                b.ShotTo.Set(o.X, o.Y + EyeHeight(), o.Z);
                DamagePlayer(TurretDamage, credit, turretDef.Id, gorbFrom);
            }
            else
            {
                Target t = Targets[best];
                b.ShotTo.Copy(t.Pos);
                double l = M.Or(bestD, 1);
                dir.Set((t.Pos.X - gx) / l, (t.Pos.Y - gy) / l, (t.Pos.Z - gz) / l);
                DamageTarget(t, TurretDamage, credit, turretDef, t.Pos, false, dir);
            }
            GameEvent ev = Events.Emit(EventType.TurretShot);
            ev.Team = b.Team;
            ev.From.Copy(gorbFrom);
            ev.Pos.Copy(b.ShotTo);
        }

        /// <summary>A healing station mends its own side's players near it.</summary>
        private void Heal(Build b, double dt)
        {
            b.Healing = false;
            double amount = HealRate * dt;
            for (int i = 0; i < Targets.Count; i++)
            {
                Target t = Targets[i];
                if (t.Body == null || !t.Alive || t.Health >= t.MaxHealth || SideOf(t.Id) != b.Team) continue;
                if (M.Hypot(t.Pos.X - b.Pos.X, t.Pos.Z - b.Pos.Z) > HealRadius || Math.Abs(t.Pos.Y - b.Pos.Y) > 12) continue;
                t.Health = Math.Min(t.MaxHealth, t.Health + amount);
                b.Healing = true;
            }
            PlayerState p = Player;
            if (b.Team == 0 && PlayerUp && p.Health < p.MaxHealth)
            {
                Vec3 o = p.Origin;
                if (M.Hypot(o.X - b.Pos.X, o.Z - b.Pos.Z) <= HealRadius && Math.Abs(o.Y - b.Pos.Y) <= 12)
                {
                    p.Health = Math.Min(p.MaxHealth, p.Health + amount);
                    b.Healing = true;
                }
            }
        }

        /// <summary>A pad throws its own side's players up and along as they cross it.</summary>
        private void Throw(Build b)
        {
            for (int i = 0; i < Targets.Count; i++)
            {
                Target t = Targets[i];
                if (t.Body == null || !t.Alive || SideOf(t.Id) != b.Team) continue;
                if (Launches(b, t.Body)) Thrown(b, t.Id);
            }
            if (b.Team == 0 && PlayerUp && Launches(b, Player)) Thrown(b, PLAYER);
        }

        private bool Launches(Build b, GlideBody body)
        {
            Vec3 o = body.Origin;
            if (body.Velocity.Y > 12 || Math.Abs(o.Y - b.Pos.Y) > 2.5 || M.Hypot(o.X - b.Pos.X, o.Z - b.Pos.Z) > PadRadius) return false;
            // Up, and on the way the pad points (yaw 0 throws towards -z, as the view looks).
            body.Velocity.X += -Math.Sin(b.Yaw) * PadAlong;
            body.Velocity.Z += -Math.Cos(b.Yaw) * PadAlong;
            body.Velocity.Y = PadUp;
            body.OnGround = false;
            body.Jolted = true;
            return true;
        }

        private void Thrown(Build b, int who)
        {
            GameEvent ev = Events.Emit(EventType.PadThrow);
            ev.Team = b.Team;
            ev.Who = who;
            ev.Pos.Copy(b.Pos);
        }

        /// <summary>How far a point is from what there is of something built to be caught in a blast.</summary>
        private static double BuildDistance(Build b, double x, double y, double z)
        {
            if (b.Kind == GorbTool.Wall && b.Block != null)
            {
                // (From the slab itself: the nearest point of it.)
                double lx, lz;
                b.Block.ToLocal(x, z, out lx, out lz);
                double ox = Math.Max(0, Math.Abs(lx) - b.Block.HalfX);
                double oz = Math.Max(0, Math.Abs(lz) - b.Block.HalfZ);
                double oy = y < b.Block.Bottom ? b.Block.Bottom - y : y > b.Block.Top ? y - b.Block.Top : 0;
                return Math.Sqrt(ox * ox + oy * oy + oz * oz);
            }
            double mid = b.Kind == GorbTool.Turret ? TurretHeight * 0.5 : b.Kind == GorbTool.Healer ? HealerHeight * 0.5 : 0.5;
            return Math.Max(0, M.Hypot(x - b.Pos.X, y - (b.Pos.Y + mid), z - b.Pos.Z) - GorbTools.Reach[(int)b.Kind]);
        }

        /// <summary>A blast goes off: what the other side has built near it is hurt (at full strength: a bot's blast is softened for people, not for stone).</summary>
        private void SplashBuilds(Vec3 origin, WeaponDef def, double reach, int attacker)
        {
            int side = SideOf(attacker);
            double radius = def.SplashRadius;
            for (int i = 0; i < Builds.Count; i++)
            {
                Build b = Builds[i];
                if (!b.Active || b.Team == side) continue;
                double d = BuildDistance(b, origin.X, origin.Y, origin.Z);
                if (d >= radius) continue;
                double points = def.SplashDamage * reach * (1 - (1 - def.SplashMin) * (d / radius));
                HurtBuild(b, points, attacker);
            }
        }

        private void HurtBuild(Build b, double amount, int attacker)
        {
            b.Health -= amount;
            if (b.Health > 0) return;
            b.Active = false;
            b.Health = 0;
            Gorbs[b.Team].Count[(int)b.Kind]--;
            if (b.Block != null)
            {
                Solids.Blocks.Remove(b.Block);
                b.Block = null;
            }
            GameEvent ev = Events.Emit(EventType.GorbLost);
            ev.Team = b.Team;
            ev.Id = (int)b.Kind;
            ev.Attacker = attacker;
            ev.Pos.Copy(b.Pos);
        }

        /// <summary>Someone has been shot down: if it was the other side that did it, the side that did earns its Gorb orbos.</summary>
        private void GorbKill(int killer, int victim)
        {
            if (Gorbs == null || Over || killer == victim) return;
            int side = SideOf(killer);
            if (side < 0 || side == SideOf(victim)) return;
            GorbState g = Gorbs[side];
            g.Orbos += OrbosPerKill;
            g.Earned += OrbosPerKill;
        }

        // --- the bots' Gorbs ---------------------------------------------------------------------

        // A bot's Gorb thinks about what its side has to keep (its flag; or the places it holds), and
        // where the fighting is. It drifts over the fighting, or over whoever has its flag. It burns
        // a crowd of the other side with the laser where they will be by the time it lands, and drops
        // a black hole on any of them closing on what it keeps. What it builds, it builds where there
        // is a need for it, and spread out: a turret or two by each thing it keeps, cover in an arc
        // across the way the other side come at it, a healing station where its side are fighting,
        // and pads in a line from its base towards what its side are going for, all pointing that way.

        /// <summary>A bot's Gorb spends no more often than this, so that what it has goes where it is needed most.</summary>
        private const double GorbSpendGap = 2.5;
        /// <summary>How far apart a bot's Gorb keeps things of a kind (a turret from another turret, and so on).</summary>
        private static readonly double[] BotSpacing = { 24, 45, 13, 55 };
        /// <summary>How many walls it puts round any one thing it keeps, and in all.</summary>
        private const int WallsPerKeep = 3;
        private const int BotWallCap = 7;
        /// <summary>How near what it keeps the other side have to be for it to count as under attack.</summary>
        private const double ThreatRange = 60;

        /// <summary>Where someone's feet are and how they are moving. False if they are not up.</summary>
        private bool Moving(int id, out double x, out double z, out double vx, out double vz)
        {
            double y;
            vx = vz = 0;
            if (!Feet(id, out x, out y, out z)) return false;
            if (id == PLAYER)
            {
                vx = Player.Velocity.X;
                vz = Player.Velocity.Z;
            }
            else
            {
                vx = Targets[id].Vel.X;
                vz = Targets[id].Vel.Z;
            }
            return true;
        }

        /// <summary>How many of a team are up within `r` of (x, z) across the ground.</summary>
        private int CountNear(int team, double x, double z, double r)
        {
            int n = 0;
            List<int> members = Teams[team].Members;
            for (int m = 0; m < members.Count; m++)
            {
                double fx, fy, fz;
                if (Feet(members[m], out fx, out fy, out fz) && M.Hypot(fx - x, fz - z) < r) n++;
            }
            return n;
        }

        /// <summary>How far (x, z) is from the nearest of this kind a team has standing (infinity if none).</summary>
        private double NearestOwn(int team, GorbTool kind, double x, double z)
        {
            double best = double.PositiveInfinity;
            for (int i = 0; i < Builds.Count; i++)
            {
                Build b = Builds[i];
                if (!b.Active || b.Team != team || b.Kind != kind) continue;
                double d = M.Hypot(b.Pos.X - x, b.Pos.Z - z);
                if (d < best) best = d;
            }
            return best;
        }

        /// <summary>How many of this kind a team has standing within `r` of (x, z).</summary>
        private int OwnNear(int team, GorbTool kind, double x, double z, double r)
        {
            int n = 0;
            for (int i = 0; i < Builds.Count; i++)
            {
                Build b = Builds[i];
                if (b.Active && b.Team == team && b.Kind == kind && M.Hypot(b.Pos.X - x, b.Pos.Z - z) < r) n++;
            }
            return n;
        }

        /// <summary>What a team has to keep, at most this many: its flag's stand (and its flag, if it is lying somewhere); or the places it holds, or is taking.</summary>
        private int Keeps(int team, double[] xs, double[] zs)
        {
            int n = 0;
            if (Flags != null)
            {
                xs[n] = Flags[team].Home.X;
                zs[n] = Flags[team].Home.Z;
                n++;
                return n;
            }
            for (int k = 0; k < Points.Length && n < xs.Length; k++)
            {
                PointState p = Points[k];
                bool ours = p.Owner == team || (team == 0 ? p.Hold > 0.2 : p.Hold < -0.2);
                if (!ours) continue;
                xs[n] = p.Pos.X;
                zs[n] = p.Pos.Z;
                n++;
            }
            return n;
        }

        /// <summary>What a team is going for: the other side's flag; or the nearest place it does not hold to its own base.</summary>
        private void GoingFor(int team, out double x, out double z)
        {
            if (Flags != null)
            {
                x = Flags[1 - team].Pos.X;
                z = Flags[1 - team].Pos.Z;
                return;
            }
            Vec3 home = Objective.Bases[team];
            double best = double.PositiveInfinity;
            x = Objective.Bases[1 - team].X;
            z = Objective.Bases[1 - team].Z;
            for (int k = 0; k < Points.Length; k++)
            {
                PointState p = Points[k];
                if (p.Owner == team) continue;
                double d = M.Hypot(p.Pos.X - home.X, p.Pos.Z - home.Z);
                if (d < best)
                {
                    best = d;
                    x = p.Pos.X;
                    z = p.Pos.Z;
                }
            }
        }

        private readonly double[] keepX = new double[8];
        private readonly double[] keepZ = new double[8];

        /// <summary>A bot's Gorb decides where to be, and what to spend on.</summary>
        private void GorbThink(GorbState g)
        {
            g.ThinkAt = Time + 0.5;
            int team = g.Team;
            int enemy = 1 - team;
            int keeps = Keeps(team, keepX, keepZ);

            // --- where to be ---
            // Over whoever has its flag; else over its own carrier; else over the hardest fighting
            // (the one of its side with the most of the other side round them); else over its side.
            double gx, gz;
            int follow = NOBODY;
            if (Flags != null && Flags[team].Carrier != NOBODY) follow = Flags[team].Carrier;
            else if (Flags != null && Flags[enemy].Carrier != NOBODY) follow = Flags[enemy].Carrier;
            double fy;
            if (follow == NOBODY || !Feet(follow, out gx, out fy, out gz))
            {
                double sx = 0, sz = 0;
                int n = 0;
                int most = 0;
                double hx = 0, hz = 0;
                List<int> members = Teams[team].Members;
                for (int m = 0; m < members.Count; m++)
                {
                    double x, y, z;
                    if (!Feet(members[m], out x, out y, out z)) continue;
                    sx += x;
                    sz += z;
                    n++;
                    int fight = CountNear(enemy, x, z, 60);
                    if (fight > most)
                    {
                        most = fight;
                        hx = x;
                        hz = z;
                    }
                }
                if (most > 0)
                {
                    gx = hx;
                    gz = hz;
                }
                else if (n > 0)
                {
                    gx = sx / n;
                    gz = sz / n;
                }
                else
                {
                    gx = Objective.Bases[team].X * 0.6;
                    gz = Objective.Bases[team].Z * 0.6;
                }
            }
            g.GoalX = gx;
            g.GoalZ = gz;

            // --- the black hole and the laser ---
            bool laser = Time >= g.LaserReady && g.Orbos >= GorbTools.Cost[(int)GorbTool.Laser];
            bool hole = Time >= g.HoleReady && g.Orbos >= GorbTools.Cost[(int)GorbTool.BlackHole];
            double lx, lz;
            // Whoever has its flag: burn them where they are going.
            if (Flags != null && Flags[team].Carrier != NOBODY)
            {
                double cx, cz, vx, vz;
                if (Moving(Flags[team].Carrier, out cx, out cz, out vx, out vz))
                {
                    if (laser && GorbUse(g, GorbTool.Laser, cx + vx * LaserGather, cz + vz * LaserGather, 0) == null) return;
                    // (Or drag them back the way they came.)
                    if (hole && GorbUse(g, GorbTool.BlackHole, cx - vx * 0.6, cz - vz * 0.6, 0) == null) return;
                }
            }
            // The other side closing on something it keeps: a black hole on them.
            if (hole)
            {
                for (int k = 0; k < keeps; k++)
                {
                    if (CountNear(enemy, keepX[k], keepZ[k], 45) < 2) continue;
                    if (Crowd(enemy, keepX[k], keepZ[k], 45, 0, out lx, out lz) >= 2 && GorbUse(g, GorbTool.BlackHole, lx, lz, 0) == null) return;
                }
            }
            // A crowd of them anywhere in reach: the laser, where they will be.
            if (laser && Crowd(enemy, g.X, g.Z, GorbReach, LaserGather, out lx, out lz) >= 2 && GorbUse(g, GorbTool.Laser, lx, lz, 0) == null) return;

            // --- building ---
            if (Time < g.SpendAt) return;
            GorbTool tool;
            double bx, bz, yaw;
            if (!BuildPlan(g, keeps, out tool, out bx, out bz, out yaw)) return;
            // Enough kept back for the laser, once a few things are up.
            int built = 0;
            for (int k = 0; k < GorbTools.Count; k++) built += g.Count[k];
            int reserve = built >= 3 ? GorbTools.Cost[(int)GorbTool.Laser] : 0;
            if (g.Orbos < GorbTools.Cost[(int)tool] + reserve) return;
            if (M.Hypot(bx - g.X, bz - g.Z) > GorbReach * 0.9)
            {
                // Too far off: go there first.
                g.GoalX = bx;
                g.GoalZ = bz;
                return;
            }
            if (GorbUse(g, tool, bx, bz, yaw) == null) g.SpendAt = Time + GorbSpendGap;
        }

        /// <summary>
        /// Where the most of a team (within `range` of (x, z)) will be in `ahead` seconds, bunched
        /// close enough for one laser or one black hole to catch: how many, and where to aim.
        /// </summary>
        private int Crowd(int team, double x, double z, double range, double ahead, out double ax, out double az)
        {
            ax = az = 0;
            int best = 0;
            List<int> them = Teams[team].Members;
            for (int a = 0; a < them.Count; a++)
            {
                double px, pz, vx, vz;
                if (!Moving(them[a], out px, out pz, out vx, out vz) || M.Hypot(px - x, pz - z) > range) continue;
                px += vx * ahead;
                pz += vz * ahead;
                int near = 0;
                double sx = 0, sz = 0;
                for (int b = 0; b < them.Count; b++)
                {
                    double qx, qz, ux, uz;
                    if (!Moving(them[b], out qx, out qz, out ux, out uz)) continue;
                    qx += ux * ahead;
                    qz += uz * ahead;
                    if (M.Hypot(qx - px, qz - pz) < LaserRadius * 1.5)
                    {
                        near++;
                        sx += qx;
                        sz += qz;
                    }
                }
                if (near > best)
                {
                    best = near;
                    ax = sx / near;
                    az = sz / near;
                }
            }
            return best;
        }

        /// <summary>What a bot's Gorb would build next, and where: the most needed thing, somewhere it is not crowded by another of its kind.</summary>
        private bool BuildPlan(GorbState g, int keeps, out GorbTool tool, out double x, out double z, out double yaw)
        {
            int team = g.Team;
            int enemy = 1 - team;
            Vec3 home = Objective.Bases[team];
            Vec3 away = Objective.Bases[1 - team];
            tool = GorbTool.Turret;
            x = z = yaw = 0;

            // A turret by each thing it keeps (two, by one under attack), on the side the other side come from.
            for (int k = 0; k < keeps; k++)
            {
                bool attacked = CountNear(enemy, keepX[k], keepZ[k], ThreatRange) > 0;
                int want = attacked ? 2 : 1;
                if (OwnNear(team, GorbTool.Turret, keepX[k], keepZ[k], 50) >= want || g.Count[(int)GorbTool.Turret] >= GorbTools.Cap[(int)GorbTool.Turret]) continue;
                if (Around(g, GorbTool.Turret, keepX[k], keepZ[k], StandClear + 6, 30, away, out x, out z))
                {
                    tool = GorbTool.Turret;
                    return true;
                }
            }
            // A healing station where its side are fighting, if there is none near.
            if (g.Count[(int)GorbTool.Healer] < GorbTools.Cap[(int)GorbTool.Healer] && CountNear(team, g.GoalX, g.GoalZ, 40) >= 3
                && NearestOwn(team, GorbTool.Healer, g.GoalX, g.GoalZ) > BotSpacing[(int)GorbTool.Healer])
            {
                // (A little back from the fighting, on its own side of it.)
                double bx = home.X - g.GoalX;
                double bz = home.Z - g.GoalZ;
                double bl = M.Or(M.Hypot(bx, bz), 1);
                x = g.GoalX + bx / bl * 14;
                z = g.GoalZ + bz / bl * 14;
                if (Fits(g, GorbTool.Healer, x, z))
                {
                    tool = GorbTool.Healer;
                    return true;
                }
            }
            // Cover round what it keeps: an arc across the way the other side come, spread out.
            if (g.Count[(int)GorbTool.Wall] < BotWallCap)
            {
                for (int k = 0; k < keeps; k++)
                {
                    if (OwnNear(team, GorbTool.Wall, keepX[k], keepZ[k], 55) >= WallsPerKeep) continue;
                    double rx = away.X - keepX[k];
                    double rz = away.Z - keepZ[k];
                    double rl = M.Or(M.Hypot(rx, rz), 1);
                    double facing = Math.Atan2(rz / rl, rx / rl);
                    // Straight across first, then to either side.
                    for (int s = 0; s < 5; s++)
                    {
                        double a = facing + (s == 0 ? 0 : (s % 2 == 1 ? 1 : -1) * ((s + 1) / 2) * 0.75);
                        double r = StandClear + 18;
                        double ux = Math.Cos(a);
                        double uz = Math.Sin(a);
                        x = keepX[k] + ux * r;
                        z = keepZ[k] + uz * r;
                        if (!Fits(g, GorbTool.Wall, x, z)) continue;
                        // Lying across the way out from what it keeps.
                        yaw = Math.Atan2(-ux, -uz);
                        tool = GorbTool.Wall;
                        return true;
                    }
                }
            }
            // Pads in a line from its base towards what its side are going for, all pointing that way.
            if (g.Count[(int)GorbTool.Pad] < GorbTools.Cap[(int)GorbTool.Pad] && g.Count[(int)GorbTool.Turret] > 0)
            {
                double tx, tz;
                GoingFor(team, out tx, out tz);
                double dx = tx - home.X;
                double dz = tz - home.Z;
                double dl = M.Or(M.Hypot(dx, dz), 1);
                dx /= dl;
                dz /= dl;
                for (double along = 110; along < dl - 60; along += 110)
                {
                    x = home.X + dx * along;
                    z = home.Z + dz * along;
                    if (!Fits(g, GorbTool.Pad, x, z)) continue;
                    yaw = Math.Atan2(-dx, -dz);
                    tool = GorbTool.Pad;
                    return true;
                }
            }
            return false;
        }

        /// <summary>A spot on the far side of (cx, cz) from home (towards `away`), between `inner` and `outer` from it, that a thing of this kind fits.</summary>
        private bool Around(GorbState g, GorbTool kind, double cx, double cz, double inner, double outer, Vec3 away, out double x, out double z)
        {
            double facing = Math.Atan2(away.Z - cz, away.X - cx);
            for (int tries = 0; tries < 8; tries++)
            {
                double a = facing + rng.Range(-1.3, 1.3);
                double r = rng.Range(inner, outer);
                x = cx + Math.Cos(a) * r;
                z = cz + Math.Sin(a) * r;
                if (Fits(g, kind, x, z)) return true;
            }
            x = z = 0;
            return false;
        }

        /// <summary>Would a bot's Gorb put one of these here: room for it, and none of its kind too near? (Orbos and reach aside: it waits, or goes, for those.)</summary>
        private bool Fits(GorbState g, GorbTool kind, double x, double z)
        {
            if (NearestOwn(g.Team, kind, x, z) < BotSpacing[(int)kind]) return false;
            if (M.Hypot(x, z) > Map.PlayRadius - 20) return false;
            if (Objective.Stands != null)
            {
                for (int k = 0; k < Objective.Stands.Length; k++)
                {
                    if (M.Hypot(x - Objective.Stands[k].X, z - Objective.Stands[k].Z) < StandClear + 2) return false;
                }
            }
            for (int i = 0; i < Builds.Count; i++)
            {
                Build b = Builds[i];
                if (b.Active && M.Hypot(x - b.Pos.X, z - b.Pos.Z) < BuildSpacing + 2) return false;
            }
            // (Not inside anything built on the map.)
            double ground = Terrain.Height(x, z);
            return Solids == null || Solids.Under(x, z, 100000, ground) - ground < 1;
        }

        /// <summary>
        /// A bot with nobody to shoot at has a go at what the other side has built, if any of it is
        /// near enough and in sight. True if it did (or is waiting to).
        /// </summary>
        private bool BotShootBuild(Target t)
        {
            if (Gorbs == null || Builds.Count == 0 || Over || Time < t.NextShot || Time - t.SpawnTime < SpawnGrace) return false;
            int side = SideOf(t.Id);
            Build best = null;
            double bestD = BotBuildRange;
            for (int i = 0; i < Builds.Count; i++)
            {
                Build b = Builds[i];
                if (!b.Active || b.Team == side) continue;
                double d = M.Hypot(b.Pos.X - t.Pos.X, b.Pos.Y - t.Pos.Y, b.Pos.Z - t.Pos.Z);
                if (d < bestD)
                {
                    bestD = d;
                    best = b;
                }
            }
            if (best == null) return false;
            // At the foot of it, where a miss still splashes; at the middle of a wall.
            double ay = best.Kind == GorbTool.Wall ? best.Pos.Y + WallHeight * 0.4 : best.Pos.Y + 0.4;
            if (Hidden(t.Pos.X, t.Pos.Y, t.Pos.Z, best.Pos.X, ay + 1.5, best.Pos.Z))
            {
                t.NextShot = Time + 0.5;
                return false;
            }
            WeaponDef def = Classes[t.Class].Weapons[W_ROCKET];
            double dx = best.Pos.X - t.Pos.X;
            double dy = ay - t.Pos.Y;
            double dz = best.Pos.Z - t.Pos.Z;
            double dl = M.Or(M.Hypot(dx, dy, dz), 1);
            double flight = dl / Math.Max(1, def.Speed);
            dy += 0.5 * def.Drop * flight * flight;
            dl = M.Or(M.Hypot(dx, dy, dz), 1);
            double sigma = BotErrorBest + (BotErrorWorst - BotErrorBest) * (1 - BotAccuracy) * 0.5;
            double yaw = M.Atan2(-dx, -dz) + (rng.Next() + rng.Next() - 1) * sigma;
            double pitch = M.Asin(Math.Max(-1, Math.Min(1, dy / dl))) + (rng.Next() + rng.Next() - 1) * sigma;
            V.AngleVectors(yaw, pitch, botFwd);
            V.Ma(start, t.Pos, botFwd, t.Radius + 0.4);
            Launch(def, t.Id, start, botFwd, t.Body.Velocity);
            t.NextShot = Time + rng.Range(1.8, 2.8) * def.Refire / Classes[Sim.Classes.Rocket].Weapons[W_ROCKET].Refire;
            return true;
        }
    }
}
