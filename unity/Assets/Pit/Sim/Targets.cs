// The other orbs in the world.
//
//   Floater  - glides around a closed path (through the air, or hugging terrain)
//   Sentry   - small and nearly still: a precision target
//   Skier    - a bot that skis and boosts over terrain with the same movement
//              code as the player, so it moves the way an opponent would. It
//              is a player in every way that matters: it has a player's
//              health, it goes after whoever the world tells it to (its
//              `Prey`), and in a battle royale it has lives to lose. Online, a
//              skier is also the seat a person sits in (see World.SetHuman).
//
// (The maps as they are now have only skiers in them. The other two are kept
// because the rules still know about them.)

using System;
using System.Collections.Generic;

namespace Pit.Sim
{
    public enum TargetKind
    {
        Floater,
        Sentry,
        Skier,
    }

    public sealed class TargetDef
    {
        public TargetKind Kind;
        public double Radius;
        public double Health;
        /// <summary>Floater: travel speed (m/s).</summary>
        public double? Speed;
        /// <summary>Floater: control points of a closed loop.</summary>
        public Vec3[] Path;
        /// <summary>Skier: where it first appears.</summary>
        public Vec3 Home;
        /// <summary>Sentry: rest position and bob height.</summary>
        public Vec3 Pos;
        public double? Bob;
        /// <summary>Skier: which class it starts as (see Classes).</summary>
        public int Class;
    }

    /// <summary>What a target needs to know about the world to move for one tick.</summary>
    public sealed class TargetCtx
    {
        public double Dt;
        public double Time;
        public Rng Rng;
        /// <summary>Multiplier on how fast targets travel.</summary>
        public double SpeedScale;
        public GlideEnv Glide;
        /// <summary>
        /// Skiers keep within this distance of the centre of the map: the play area, or in a
        /// battle royale the ground that is not about to fall away.
        /// </summary>
        public double SafeRadius;
    }

    public sealed class Target : IGunner
    {
        public int Id;
        public TargetDef Def;
        public TargetKind Kind;
        public double Radius;
        /// <summary>How far above its feet its middle (which is `Pos`) is: its class's (see ClassDef.Hover).</summary>
        public double Hover = Consts.GlideHover;
        public double MaxHealth;
        public double Health;
        public bool Alive = true;
        /// <summary>Simulation time at which a dead target comes back.</summary>
        public double RespawnAt;
        /// <summary>Simulation time it last (re)spawned, for the spawn-in effect.</summary>
        public double SpawnTime;
        /// <summary>When it was last hurt, who by (Player, a target id, or Nobody) and what with.</summary>
        public double LastHitTime = -100;
        public int LastHitBy = Consts.Nobody;
        public int LastHitWeapon = Consts.WRocket;
        /// <summary>Battle royale: extra lives in hand, and whether it has been knocked out for good.</summary>
        public int Lives;
        public bool Out;
        /// <summary>Simulation time until which its shots do double damage (a pickup).</summary>
        public double DamageUntil = -1;
        /// <summary>Skier: something worth going out of its way for, and where.</summary>
        public bool Seek;
        public double SeekX;
        public double SeekZ;
        public readonly Vec3 Pos = new Vec3();
        /// <summary>Position at the previous tick, for render interpolation.</summary>
        public readonly Vec3 Prev = new Vec3();
        public readonly Vec3 Vel = new Vec3();

        // --- behaviour state ---
        /// <summary>Floater: distance along the path.</summary>
        public double S;
        /// <summary>Floater: sampled path.</summary>
        public Vec3[] PathPts = new Vec3[0];
        public double[] PathCum = new double[0];
        public double PathLen;
        public int PathIdx;
        /// <summary>Skier: where it is currently heading.</summary>
        public readonly Vec3 Wander = new Vec3();
        public double Phase;
        /// <summary>Skier: its physical body, and what its "fingers" are doing.</summary>
        public GlideBody Body;
        public readonly GlideInput Input = new GlideInput { Forward = 1, Right = 0, Yaw = 0, Ski = true, Boost = false };
        public double RetargetAt;

        // --- skier: fighting (the world decides who and when; see World.UpdateBotFire) ---
        /// <summary>Who it is after: Player, another target's id, or Nobody.</summary>
        public int Prey = Consts.Nobody;
        /// <summary>Where they are, kept up to date by the world while it is after someone.</summary>
        public double PreyX;
        public double PreyZ;
        /// <summary>Closing in on its prey rather than wandering.</summary>
        public bool Hunting;
        /// <summary>Had a clear line to its prey the last time it looked, and when it will look again.</summary>
        public bool Sees;
        public double NextLook;
        /// <summary>Seconds it has had its prey in sight without a break.</summary>
        public double Sight;
        public double NextShot;
        /// <summary>Shots left in the current pulse burst.</summary>
        public int Burst;
        /// <summary>How hot its repeater is (0 to 1), and whether it has overheated and is cooling off: as for the player.</summary>
        public double Heat { get; set; }
        public bool Overheated { get; set; }

        // --- a person at the controls instead of a bot (see World.SetHuman) ---
        public bool Human;
        /// <summary>What they are holding down, as of the latest word from them.</summary>
        public UserCmd Cmd;
        /// <summary>As for the player: time until each weapon may fire again, and when the burst is back.</summary>
        public double[] Refire { get; } = new double[Consts.WeaponCount];
        public double BurstAt;
        /// <summary>Skier: which class it is (see Classes), and which it will be the next time it appears.</summary>
        public int Class;
        public int NextClass;
        /// <summary>Domination: which place a bot is bound for, or -1.</summary>
        public int Post = -1;
    }

    public static class Targets
    {
        public const double RespawnDelay = 1.6;
        /// <summary>Skier bots hold themselves to about this speed (scaled by the target-speed setting).</summary>
        private const double SkierCruiseSpeed = 32;
        /// <summary>How hard a bot can slow itself on the ground by feathering its skis (m/s^2).</summary>
        private const double SkierFeather = 14;
        private const int PathSamplesPerSegment = 24;

        private static double CatmullRom(double p0, double p1, double p2, double p3, double t)
        {
            double t2 = t * t;
            double t3 = t2 * t;
            return 0.5 * (2 * p1 + (-p0 + p2) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t2 + (-p0 + 3 * p1 - 3 * p2 + p3) * t3);
        }

        private static void SamplePath(Target t, Vec3[] ctrl)
        {
            int n = ctrl.Length;
            var pts = new List<Vec3>();
            for (int i = 0; i < n; i++)
            {
                Vec3 p0 = ctrl[(i - 1 + n) % n];
                Vec3 p1 = ctrl[i];
                Vec3 p2 = ctrl[(i + 1) % n];
                Vec3 p3 = ctrl[(i + 2) % n];
                for (int k = 0; k < PathSamplesPerSegment; k++)
                {
                    double u = (double)k / PathSamplesPerSegment;
                    pts.Add(new Vec3(CatmullRom(p0.X, p1.X, p2.X, p3.X, u), CatmullRom(p0.Y, p1.Y, p2.Y, p3.Y, u), CatmullRom(p0.Z, p1.Z, p2.Z, p3.Z, u)));
                }
            }
            var cum = new double[pts.Count + 1];
            double len = 0;
            for (int i = 0; i < pts.Count; i++)
            {
                Vec3 a = pts[i];
                Vec3 b = pts[(i + 1) % pts.Count];
                len += M.Hypot(b.X - a.X, b.Y - a.Y, b.Z - a.Z);
                cum[i + 1] = len;
            }
            t.PathPts = pts.ToArray();
            t.PathCum = cum;
            t.PathLen = len;
        }

        private static void PathPosition(Target t, Vec3 o)
        {
            Vec3[] pts = t.PathPts;
            double[] cum = t.PathCum;
            int n = pts.Length;
            int i = t.PathIdx;
            // The index only ever moves forwards a little each tick.
            while (t.S >= cum[i + 1]) i++;
            while (t.S < cum[i]) i--;
            t.PathIdx = i;
            Vec3 a = pts[i];
            Vec3 b = pts[(i + 1) % n];
            double seg = cum[i + 1] - cum[i];
            double f = seg > 1e-9 ? (t.S - cum[i]) / seg : 0;
            o.X = a.X + (b.X - a.X) * f;
            o.Y = a.Y + (b.Y - a.Y) * f;
            o.Z = a.Z + (b.Z - a.Z) * f;
        }

        public static Target Create(int id, TargetDef def, Rng rng, GlideEnv glide)
        {
            var t = new Target
            {
                Id = id,
                Def = def,
                Kind = def.Kind,
                Radius = def.Radius,
                MaxHealth = def.Health,
                Health = def.Health,
                Phase = rng.Range(0, M.Tau),
            };
            if (def.Kind == TargetKind.Floater)
            {
                SamplePath(t, def.Path);
            }
            else if (def.Kind == TargetKind.Skier)
            {
                t.Body = new GlideBody { OnGround = false, Energy = Consts.EnergyMax };
            }
            Place(t, rng, 0, glide, null, null);
            return t;
        }

        /// <summary>
        /// Pick somewhere new for a skier to head for, and when to think again: a point near its
        /// prey if it is hunting, otherwise anywhere at all.
        /// </summary>
        private static void PickGoal(Target t, TargetCtx ctx)
        {
            Rng rng = ctx.Rng;
            double a = rng.Range(0, M.Tau);
            if (t.Hunting)
            {
                // Not straight at them: somewhere on a ring around them, to pass by and come round again.
                double r = rng.Range(45, 120);
                double x = t.PreyX + M.Cos(a) * r;
                double z = t.PreyZ + M.Sin(a) * r;
                double d = M.Hypot(x, z);
                double limit = ctx.SafeRadius * 0.9;
                if (d > limit)
                {
                    x *= limit / d;
                    z *= limit / d;
                }
                t.Wander.X = x;
                t.Wander.Z = z;
                t.RetargetAt = ctx.Time + rng.Range(3, 6);
            }
            else
            {
                double r = Math.Sqrt(rng.Next()) * ctx.SafeRadius * 0.72;
                t.Wander.X = M.Cos(a) * r;
                t.Wander.Z = M.Sin(a) * r;
                t.RetargetAt = ctx.Time + rng.Range(8, 18);
            }
        }

        /// <summary>
        /// Put a target at a fresh starting state (initial spawn and respawn). A skier appears at
        /// (x, z) if that is given; otherwise at its home the first time and somewhere in the
        /// middle of the map after that.
        /// </summary>
        public static void Place(Target t, Rng rng, double time, GlideEnv glide, double? x = null, double? z = null)
        {
            TargetDef def = t.Def;
            t.MaxHealth = def.Health;
            t.Health = t.MaxHealth;
            t.Alive = true;
            t.SpawnTime = time;
            t.LastHitBy = Consts.Nobody;
            t.DamageUntil = -1;
            t.Seek = false;
            t.Vel.Set(0, 0, 0);
            switch (def.Kind)
            {
                case TargetKind.Floater:
                    t.S = rng.Next() * t.PathLen;
                    t.PathIdx = 0;
                    PathPosition(t, t.Pos);
                    break;
                case TargetKind.Sentry:
                    t.Pos.Copy(def.Pos);
                    break;
                case TargetKind.Skier:
                {
                    GlideBody b = t.Body;
                    double sx = def.Home.X;
                    double sz = def.Home.Z;
                    if (x.HasValue && z.HasValue)
                    {
                        sx = x.Value;
                        sz = z.Value;
                    }
                    else if (time > 0)
                    {
                        double a = rng.Range(0, M.Tau);
                        double r = Math.Sqrt(rng.Next()) * glide.PlayRadius * 0.6;
                        sx = M.Cos(a) * r;
                        sz = M.Sin(a) * r;
                    }
                    Glide.PlaceOnTerrain(b, glide.Terrain, sx, sz);
                    b.Energy = Consts.EnergyMax;
                    b.EnergyDelay = 0;
                    // It decides where to go on its first tick.
                    t.Wander.Set(sx, 0, sz);
                    t.RetargetAt = time;
                    t.Prey = Consts.Nobody;
                    t.Hunting = false;
                    t.Sees = false;
                    t.Sight = 0;
                    t.Burst = 0;
                    t.Heat = 0;
                    t.Overheated = false;
                    t.NextLook = time;
                    t.NextShot = time;
                    t.Input.Boost = false;
                    t.Pos.Set(b.Origin.X, b.Origin.Y + t.Hover, b.Origin.Z);
                    break;
                }
            }
            t.Prev.Copy(t.Pos);
        }

        /// <summary>Shove a target (explosions). Only free-moving targets respond.</summary>
        public static void Knock(Target t, Vec3 dir, double points)
        {
            GlideBody b = t.Body;
            if (b == null) return;
            V.Ma(b.Velocity, b.Velocity, dir, points * Consts.KnockbackPerPoint);
            b.Jolted = true;
        }

        private static void UpdateFloater(Target t, double dt, double speedScale)
        {
            double speed = (t.Def.Speed ?? 8) * speedScale;
            t.S += speed * dt;
            if (t.S >= t.PathLen)
            {
                t.S -= t.PathLen;
                t.PathIdx = 0;
            }
            double px = t.Pos.X;
            double py = t.Pos.Y;
            double pz = t.Pos.Z;
            PathPosition(t, t.Pos);
            t.Vel.Set((t.Pos.X - px) / dt, (t.Pos.Y - py) / dt, (t.Pos.Z - pz) / dt);
        }

        private static void UpdateSentry(Target t, double dt, double time)
        {
            Vec3 rest = t.Def.Pos;
            double bob = t.Def.Bob ?? 0.25;
            double px = t.Pos.X;
            double py = t.Pos.Y;
            double pz = t.Pos.Z;
            t.Pos.X = rest.X + M.Sin(time * 0.7 + t.Phase) * bob * 0.6;
            t.Pos.Y = rest.Y + M.Sin(time * 1.3 + t.Phase * 2) * bob;
            t.Pos.Z = rest.Z + M.Cos(time * 0.9 + t.Phase) * bob * 0.6;
            t.Vel.Set((t.Pos.X - px) / dt, (t.Pos.Y - py) / dt, (t.Pos.Z - pz) / dt);
        }

        /// <summary>
        /// A skier bot: head for a wandering goal with the ski key held, and spend booster energy
        /// on climbs and whenever it has lost its speed. Crude, but it produces the long arcs over
        /// crests that make these worth fighting.
        /// </summary>
        private static void UpdateSkier(Target t, TargetCtx ctx)
        {
            GlideEnv glide = ctx.Glide;
            GlideBody b = t.Body;
            Vec3 o = b.Origin;
            Vec3 v = b.Velocity;
            GlideInput input = t.Input;

            double gx = t.Wander.X - o.X;
            double gz = t.Wander.Z - o.Z;
            double gd = M.Hypot(gx, gz);
            // (The last test only ever passes in a battle royale: where it was heading is about to fall away.)
            double safe = ctx.SafeRadius;
            if (gd < (t.Hunting ? 25 : 50) || ctx.Time >= t.RetargetAt || t.Wander.X * t.Wander.X + t.Wander.Z * t.Wander.Z > safe * safe)
            {
                PickGoal(t, ctx);
                gx = t.Wander.X - o.X;
                gz = t.Wander.Z - o.Z;
                gd = M.Or(M.Hypot(gx, gz), 1);
            }
            if (t.Seek)
            {
                // Something has fallen from the sky nearby: straight for it, whatever else was planned.
                gx = t.SeekX - o.X;
                gz = t.SeekZ - o.Z;
                gd = M.Or(M.Hypot(gx, gz), 1);
            }
            gx /= gd;
            gz /= gd;

            double speed = M.Hypot(v.X, v.Z);
            // Something built in the way: go round it.
            bool walled = glide.Solids != null && Skirt(glide.Solids, t, o, Math.Max(16, speed * 0.7), ref gx, ref gz);
            // With little ground left there is no room for a long run-up.
            double cruise = SkierCruiseSpeed * ctx.SpeedScale * Math.Min(1, Math.Max(0.3, safe / 90));
            // The ground under it has given way: nothing matters but getting back over solid sand.
            bool falling = glide.Terrain.Sunk(o.X, o.Z) > 0;
            // Is the ground ahead rising? Look a second or so down the line of travel.
            double look = Math.Max(20, speed * 0.9);
            double hx = speed > 2 ? v.X / speed : gx;
            double hz = speed > 2 ? v.Z / speed : gz;
            bool uphill = glide.Terrain.Height(o.X + hx * look, o.Z + hz * look) - glide.Terrain.Height(o.X, o.Z) > look * 0.12;

            if (falling)
            {
                input.Boost = b.Energy > 0;
            }
            else if (input.Boost)
            {
                // Burning: stop when nearly dry, or once over the top and coasting.
                if (b.Energy < 8 || (!uphill && v.Y > 5) || speed > cruise) input.Boost = false;
            }
            else if (b.Energy > 65 && speed < cruise && (uphill || speed < 10))
            {
                input.Boost = true;
            }
            // (Stopped against a wall: up and over is as good a way round as any.)
            if (walled && speed < 6 && b.Energy > 30) input.Boost = true;
            if (speed > cruise * 1.15 && !falling)
            {
                // Going too fast for its brief: steer against its own travel, which
                // brakes, and on the ground feather the skis.
                input.Yaw = M.Atan2(-hx, -hz);
                input.Forward = -1;
                if (b.OnGround)
                {
                    double sp = M.Hypot(v.X, v.Y, v.Z);
                    double k = Math.Max(0, 1 - (SkierFeather * ctx.Dt) / sp);
                    v.X *= k;
                    v.Y *= k;
                    v.Z *= k;
                }
            }
            else
            {
                // Otherwise carve towards the goal, pushing only while below cruising speed.
                input.Yaw = M.Atan2(-gx, -gz);
                input.Forward = 1;
            }

            Glide.Move(b, input, ctx.Dt, glide);
            t.Pos.Set(o.X, o.Y + t.Hover, o.Z);
            t.Vel.Copy(v);
        }

        // The ways round something, tried in turn: a little to one side, then the other, then more.
        private static readonly double[] SkirtTurns = { 0.6, -0.6, 1.2, -1.2, 1.9, -1.9, 2.6, -2.6, Math.PI };

        /// <summary>
        /// If something built stands in the way of going (gx, gz) from `o` for `look` metres, turn
        /// that heading to the nearest way that is clear. True if it had to.
        /// </summary>
        private static bool Skirt(Solids solids, Target t, Vec3 o, double look, ref double gx, ref double gz)
        {
            double y = o.Y + Consts.GlideHover;
            // (As wide as a body is to a wall, less a hair: one that is up against a wall can still go along it.)
            const double wide = Solids.BodyRadius - 0.05;
            if (!solids.Blocked(o.X, y, o.Z, o.X + gx * look, y, o.Z + gz * look, wide)) return false;
            // (Each keeps to its own side first, so that it does not dither between the two.)
            double hand = (t.Id & 1) == 0 ? 1 : -1;
            // (In a corner there may be no way that is clear for long: then the way that is clear for longest.)
            double far = 0;
            double fx = -gx;
            double fz = -gz;
            for (int i = 0; i < SkirtTurns.Length; i++)
            {
                double a = SkirtTurns[i] * hand;
                double c = Math.Cos(a);
                double s = Math.Sin(a);
                double tx = gx * c - gz * s;
                double tz = gx * s + gz * c;
                double clear = solids.Trace(o.X, y, o.Z, o.X + tx * look, y, o.Z + tz * look, null, wide);
                if (clear >= 1)
                {
                    gx = tx;
                    gz = tz;
                    return true;
                }
                if (clear > far)
                {
                    far = clear;
                    fx = tx;
                    fz = tz;
                }
            }
            gx = fx;
            gz = fz;
            return true;
        }

        /// <summary>Advance one living target by a tick. (Bringing the dead back is the world's business.)</summary>
        public static void Update(Target t, TargetCtx ctx)
        {
            switch (t.Kind)
            {
                case TargetKind.Floater:
                    UpdateFloater(t, ctx.Dt, ctx.SpeedScale);
                    break;
                case TargetKind.Sentry:
                    UpdateSentry(t, ctx.Dt, ctx.Time);
                    break;
                case TargetKind.Skier:
                    UpdateSkier(t, ctx);
                    break;
            }
        }
    }
}
