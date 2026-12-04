// An account of the world, as the server gives one to each player thirty
// times a second: where everybody is, how the player themselves stands (to
// the last decimal, because their machine carries on from it), and what has
// happened.
//
// It is said once and not again, so one may be lost, or come twice, or come
// after a later one. Each is whole in itself, so a lost one does not matter:
// except for what has happened, which is not allowed to be lost. So each
// account carries everything that has happened and has not yet been owned up
// to (a player's commands say the last tick they have been told everything up
// to: see ClientMsg.EvAck), numbered, so that a player's machine acts on each
// thing once however many times it is told.
//
// As bytes (whole numbers in as few bytes as hold them; "signed" where they
// may be negative; positions and speeds of other bodies in hundredths, as the
// web version rounds them):
//
//   u8      20 (MsgType.Snap)
//   match, k, ack       which match, which tick, the last command of yours acted on
//   f32     rtt         seconds for word to reach you and come back, as the server measures it
//   -- you, exactly --
//   f64 x6  where your contact point is, and how it is moving
//   u8      flags (Proto.SGround ...)
//   f64 x3  the slope under you
//   f64 x2  booster energy, and the wait before it comes back
//   f64 x4  seconds until the burst is ready; the repeater's heat; health; the most health
//   signed  lives
//   f64 x2  seconds until you are back; seconds of double damage left
//   -- everybody (the same bytes for every player) --
//   signed  the edge's radius in hundredths;  f64 x2 its progress and its clock
//   u8      the most spare lives anyone may hold
//   u8      1 the match is over, 2 scores follow each body
//   count   bodies: the server's player first, then each target. For each:
//             signed x6  position and velocity, hundredths
//             signed x2  health, most health (whole numbers)
//             u8         flags (Proto.EUp ...)
//             signed     lives
//             count      seconds of double damage left, hundredths
//             [signed    kills: deathmatch only]
//   count   things lying about: id, u8 (1 damage rather than health, 2 falling), signed x3 position
//   count   teams: signed lives each (-1: out)
//   -- what has happened --
//   count   the number of the first thing told here
//   count   k less the tick everything has been told up to (nothing, unless there was too much for one account)
//   count   how many things: for each, count k less its tick, and then the thing (see EventWire)

using System;
using Pit.Sim;

namespace Pit.Net
{
    /// <summary>Somebody else, as everyone is told of them.</summary>
    public struct BodyState
    {
        public double X;
        public double Y;
        public double Z;
        public double Vx;
        public double Vy;
        public double Vz;
        public int Health;
        public int MaxHealth;
        public int Flags;
        public int Lives;
        /// <summary>Seconds of double damage left.</summary>
        public double DamageFor;
    }

    public struct PickupState
    {
        public int Id;
        public PickupKind Kind;
        public bool Falling;
        public double X;
        public double Y;
        public double Z;
    }

    public sealed class Snapshot
    {
        /// <summary>The most of anything one account may claim to hold: more than there could be.</summary>
        private const int MaxBodies = 512;
        private const int MaxPickups = 512;
        private const int MaxTeams = 128;
        private const int MaxEvents = 4096;

        /// <summary>Which match this is of, and the tick it describes.</summary>
        public int Match;
        public int K;
        /// <summary>The number of the last command of yours that had been acted on by then.</summary>
        public uint Ack;
        public double Rtt;

        // --- you, exactly ---
        public double X;
        public double Y;
        public double Z;
        public double Vx;
        public double Vy;
        public double Vz;
        public int Flags;
        public double Nx;
        public double Ny;
        public double Nz;
        public double Energy;
        public double EnergyDelay;
        /// <summary>Seconds (from tick K) until the burst is ready, until you are back, and of double damage left.</summary>
        public double BurstIn;
        public double Heat;
        public double Health;
        public double MaxHealth;
        public int Lives;
        public double RespawnIn;
        public double DamageFor;

        // --- everybody ---
        public double ZoneRadius;
        public double ZoneProgress;
        public double ZoneElapsed;
        /// <summary>The most spare lives anyone may hold; whether the match is over.</summary>
        public int Cap;
        public bool Over;
        /// <summary>Everybody, by who they are on the server: the first is its player, then each target.</summary>
        public int Bodies;
        public BodyState[] E = new BodyState[0];
        /// <summary>Deathmatch: everybody's kills, in the order of `E`.</summary>
        public bool HasScores;
        public int[] Scores = new int[0];
        public int PickupCount;
        public PickupState[] P = new PickupState[0];
        /// <summary>Each team's spare lives, or -1 for one that is out.</summary>
        public int Teams;
        public int[] L = new int[0];

        // --- what has happened ---
        /// <summary>The number of the first thing in `Ev`; the rest follow on from it.</summary>
        public uint EvFirst;
        /// <summary>Everything that happened up to and including this tick is here, or has been owned up to.</summary>
        public int EvThrough;
        public int EvCount;
        public int[] EvTick = new int[0];
        public GameEvent[] Ev = new GameEvent[0];

        /// <summary>A player's machine: its own clock when this arrived.</summary>
        public double At;

        // --- writing: the server (see Room.Report) --------------------------------------

        public static void WriteHead(ByteWriter w, int match, int tick, uint ack, double rtt)
        {
            w.U8((int)MsgType.Snap);
            w.VarUInt((uint)match);
            w.VarUInt((uint)tick);
            w.VarUInt(ack);
            w.F32(rtt);
        }

        /// <summary>(There is no saying "never" as a number of seconds from now: a time that far off is as good.)</summary>
        private static double Finite(double x)
        {
            return double.IsNaN(x) || double.IsInfinity(x) ? 1e9 : x;
        }

        /// <summary>Somebody's own state, to the last decimal: what their machine carries on from.</summary>
        public static void WriteSelf(ByteWriter w, GlideBody b, int flags, double burstIn, double heat, double health, double maxHealth, int lives, double respawnIn, double damageFor)
        {
            Vec3 o = b.Origin;
            Vec3 v = b.Velocity;
            Vec3 n = b.GroundNormal;
            w.F64(o.X);
            w.F64(o.Y);
            w.F64(o.Z);
            w.F64(v.X);
            w.F64(v.Y);
            w.F64(v.Z);
            w.U8(flags | (b.OnGround ? Proto.SGround : 0) | (b.Jolted ? Proto.SJolted : 0) | (b.OutOfBounds ? Proto.SBounds : 0));
            w.F64(n.X);
            w.F64(n.Y);
            w.F64(n.Z);
            w.F64(b.Energy);
            w.F64(b.EnergyDelay);
            w.F64(Finite(burstIn));
            w.F64(Finite(heat));
            w.F64(Finite(health));
            w.F64(Finite(maxHealth));
            w.VarInt(lives);
            w.F64(Finite(respawnIn));
            w.F64(Finite(damageFor));
        }

        private static void Hundredths(ByteWriter w, double x)
        {
            // (Nothing should ever be nowhere; but if it is, it is not going down the line as nonsense.)
            if (double.IsNaN(x) || double.IsInfinity(x)) x = 0;
            w.VarInt((long)M.Round(x * 100));
        }

        private static void Body(ByteWriter w, double x, double y, double z, Vec3 vel, double health, double maxHealth, int flags, int lives, double damageFor)
        {
            Hundredths(w, x);
            Hundredths(w, y);
            Hundredths(w, z);
            Hundredths(w, vel.X);
            Hundredths(w, vel.Y);
            Hundredths(w, vel.Z);
            w.VarInt((long)M.Round(health));
            w.VarInt((long)M.Round(maxHealth));
            w.U8(flags);
            w.VarInt(lives);
            w.VarUInt((ulong)M.Round(Math.Max(0, damageFor) * 100));
        }

        /// <summary>Everything that is the same for every player: the edge, everybody's whereabouts, what is lying about, the teams.</summary>
        public static void WriteWorld(ByteWriter w, World world)
        {
            double time = world.Time;
            PlayerState p = world.Player;
            bool scores = !world.Royale;
            Hundredths(w, world.Zone.Radius);
            w.F64(world.Zone.Progress);
            w.F64(world.Zone.Elapsed);
            w.U8(world.LifeCap);
            w.U8((world.Over ? 1 : 0) | (scores ? 2 : 0));
            w.VarUInt((uint)(world.Targets.Count + 1));
            Body(
                w,
                p.Origin.X,
                p.Origin.Y + world.EyeHeight(),
                p.Origin.Z,
                p.Velocity,
                p.Health,
                p.MaxHealth,
                (p.Alive && !p.Down ? Proto.EUp : 0) | (p.Alive ? 0 : Proto.EOut) | (p.Skiing ? Proto.ESkiing : 0) | (p.Boosting ? Proto.EBoosting : 0) | (p.OnGround ? Proto.EGround : 0),
                p.Lives,
                p.DamageUntil - time);
            if (scores) w.VarInt(world.ScoreOf(Consts.Player));
            for (int i = 0; i < world.Targets.Count; i++)
            {
                Target t = world.Targets[i];
                GlideBody b = t.Body;
                Body(
                    w,
                    t.Pos.X,
                    t.Pos.Y,
                    t.Pos.Z,
                    t.Vel,
                    t.Health,
                    t.MaxHealth,
                    (t.Alive ? Proto.EUp : 0) | (t.Out ? Proto.EOut : 0) | (b != null && b.Skiing ? Proto.ESkiing : 0) | (b != null && b.Boosting ? Proto.EBoosting : 0) | (b != null && b.OnGround ? Proto.EGround : 0),
                    t.Lives,
                    t.DamageUntil - time);
                if (scores) w.VarInt(world.ScoreOf(t.Id));
            }
            int lying = 0;
            for (int i = 0; i < world.Pickups.Count; i++) if (world.Pickups[i].Active) lying++;
            w.VarUInt((uint)lying);
            for (int i = 0; i < world.Pickups.Count; i++)
            {
                Pickup pk = world.Pickups[i];
                if (!pk.Active) continue;
                w.VarUInt((uint)pk.Id);
                w.U8((pk.Kind == PickupKind.Damage ? 1 : 0) | (pk.Falling ? 2 : 0));
                Hundredths(w, pk.Pos.X);
                Hundredths(w, pk.Pos.Y);
                Hundredths(w, pk.Pos.Z);
            }
            w.VarUInt((uint)world.Teams.Count);
            for (int i = 0; i < world.Teams.Count; i++) w.VarInt(world.Teams[i].Out ? -1 : world.Teams[i].Lives);
        }

        // --- reading: a player's machine ---------------------------------------------------

        private static double Hundredths(ref ByteReader r)
        {
            return r.VarInt() / 100.0;
        }

        /// <summary>
        /// Read an account into this, which is used again and again (nothing is made that was
        /// made before). False if it made no sense, in which case none of it is to be believed.
        /// </summary>
        public bool Read(byte[] data, int offset, int length)
        {
            var r = new ByteReader(data, offset, length);
            if (r.U8() != (int)MsgType.Snap) return false;
            Match = r.Count(int.MaxValue);
            K = r.Count(int.MaxValue);
            Ack = (uint)r.Count(int.MaxValue);
            Rtt = r.F32();

            X = r.F64();
            Y = r.F64();
            Z = r.F64();
            Vx = r.F64();
            Vy = r.F64();
            Vz = r.F64();
            Flags = r.U8();
            Nx = r.F64();
            Ny = r.F64();
            Nz = r.F64();
            Energy = r.F64();
            EnergyDelay = r.F64();
            BurstIn = r.F64();
            Heat = r.F64();
            Health = r.F64();
            MaxHealth = r.F64();
            Lives = r.Int();
            RespawnIn = r.F64();
            DamageFor = r.F64();

            ZoneRadius = Hundredths(ref r);
            ZoneProgress = r.F64();
            ZoneElapsed = r.F64();
            Cap = r.U8();
            int flags = r.U8();
            Over = (flags & 1) != 0;
            HasScores = (flags & 2) != 0;
            Bodies = r.Count(MaxBodies);
            if (r.Bad) return false;
            if (E.Length < Bodies) E = new BodyState[Bodies];
            if (Scores.Length < Bodies) Scores = new int[Bodies];
            for (int i = 0; i < Bodies; i++)
            {
                E[i].X = Hundredths(ref r);
                E[i].Y = Hundredths(ref r);
                E[i].Z = Hundredths(ref r);
                E[i].Vx = Hundredths(ref r);
                E[i].Vy = Hundredths(ref r);
                E[i].Vz = Hundredths(ref r);
                E[i].Health = r.Int();
                E[i].MaxHealth = r.Int();
                E[i].Flags = r.U8();
                E[i].Lives = r.Int();
                E[i].DamageFor = r.Count(int.MaxValue) / 100.0;
                Scores[i] = HasScores ? r.Int() : 0;
            }
            PickupCount = r.Count(MaxPickups);
            if (r.Bad) return false;
            if (P.Length < PickupCount) P = new PickupState[PickupCount];
            for (int i = 0; i < PickupCount; i++)
            {
                P[i].Id = r.Count(int.MaxValue);
                int kind = r.U8();
                P[i].Kind = (kind & 1) != 0 ? PickupKind.Damage : PickupKind.Health;
                P[i].Falling = (kind & 2) != 0;
                P[i].X = Hundredths(ref r);
                P[i].Y = Hundredths(ref r);
                P[i].Z = Hundredths(ref r);
            }
            Teams = r.Count(MaxTeams);
            if (r.Bad) return false;
            if (L.Length < Teams) L = new int[Teams];
            for (int i = 0; i < Teams; i++) L[i] = r.Int();

            EvFirst = (uint)r.Count(int.MaxValue);
            EvThrough = K - r.Count(int.MaxValue);
            EvCount = r.Count(MaxEvents);
            if (r.Bad) return false;
            if (Ev.Length < EvCount)
            {
                int old = Ev.Length;
                Array.Resize(ref Ev, Math.Max(EvCount, old * 2));
                Array.Resize(ref EvTick, Ev.Length);
                for (int i = old; i < Ev.Length; i++) Ev[i] = new GameEvent(EventType.Zone);
            }
            for (int i = 0; i < EvCount && !r.Bad; i++)
            {
                EvTick[i] = K - r.Count(int.MaxValue);
                EventWire.Read(ref r, Ev[i]);
            }
            return !r.Bad;
        }
    }
}
