// What the simulation is made of: the kinds of game, one tick of input, a
// player, and the events the simulation reports for the rest of the game to
// show and sound.

using System.Collections.Generic;

namespace Pit.Sim
{
    /// <summary>
    /// Deathmatch - the open arena: bots, and you come back whenever you are shot down.
    /// Royale     - everyone starts on the rim, the ground falls away from the outside in, last one standing wins.
    /// Teams      - a battle royale in teams of three, sharing one stock of lives.
    /// Duos       - the same in teams of two.
    /// </summary>
    public enum GameMode
    {
        Deathmatch,
        Royale,
        Teams,
        Duos,
        /// <summary>Capture the flag, and domination: two teams, each with a base (see Objectives.cs).</summary>
        Ctf,
        Domination,
    }

    public static class Modes
    {
        /// <summary>The team games: threes and twos.</summary>
        public static bool TeamGame(GameMode mode)
        {
            return mode == GameMode.Teams || mode == GameMode.Duos;
        }

        /// <summary>The games two teams play for something other than kills.</summary>
        public static bool Objective(GameMode mode)
        {
            return mode == GameMode.Ctf || mode == GameMode.Domination;
        }

        /// <summary>How many to a team in each kind of game.</summary>
        public static int TeamSizeOf(GameMode mode)
        {
            return mode == GameMode.Teams ? 3 : mode == GameMode.Duos ? 2 : 1;
        }

        /// <summary>The name a mode goes by between machines, and in the web version.</summary>
        public static string Name(GameMode mode)
        {
            switch (mode)
            {
                case GameMode.Royale: return "royale";
                case GameMode.Teams: return "teams";
                case GameMode.Duos: return "duos";
                case GameMode.Ctf: return "ctf";
                case GameMode.Domination: return "domination";
                default: return "deathmatch";
            }
        }

        public static bool TryParse(string name, out GameMode mode)
        {
            switch (name)
            {
                case "deathmatch": mode = GameMode.Deathmatch; return true;
                case "royale": mode = GameMode.Royale; return true;
                case "teams": mode = GameMode.Teams; return true;
                case "duos": mode = GameMode.Duos; return true;
                case "ctf": mode = GameMode.Ctf; return true;
                case "domination": mode = GameMode.Domination; return true;
                default: mode = GameMode.Deathmatch; return false;
            }
        }
    }

    /// <summary>
    /// Health - raises maximum health by a hundred, and fills it.
    /// Damage - double damage for a while.
    /// </summary>
    public enum PickupKind
    {
        Health,
        Damage,
    }

    /// <summary>What glide movement reads of someone's controls.</summary>
    public class GlideInput
    {
        /// <summary>-1..1, positive is forwards.</summary>
        public double Forward;
        /// <summary>-1..1, positive is to the right.</summary>
        public double Right;
        /// <summary>View yaw in radians.</summary>
        public double Yaw;
        /// <summary>Slide over the ground with no friction. (Always held, in the game as it is now.)</summary>
        public bool Ski;
        /// <summary>Fire the booster.</summary>
        public bool Boost;
    }

    /// <summary>
    /// One tick of player input. This is the only thing that drives the player
    /// simulation, which is what lets the same code run as client-side
    /// prediction and as the server's authoritative step.
    /// </summary>
    public sealed class UserCmd : GlideInput
    {
        /// <summary>Fire the blast orb.</summary>
        public bool Attack;
        /// <summary>Fire the pulse repeater.</summary>
        public bool Pulse;
        /// <summary>The burst, a shove in the direction being steered (straight ahead if none).</summary>
        public bool Burst;
        /// <summary>View pitch in radians.</summary>
        public double Pitch;

        public UserCmd Clone()
        {
            return (UserCmd)MemberwiseClone();
        }

        public void CopyFrom(UserCmd o)
        {
            Forward = o.Forward;
            Right = o.Right;
            Yaw = o.Yaw;
            Ski = o.Ski;
            Boost = o.Boost;
            Attack = o.Attack;
            Pulse = o.Pulse;
            Burst = o.Burst;
            Pitch = o.Pitch;
        }
    }

    /// <summary>The parts of a player (or a bot) that glide movement reads and writes.</summary>
    public class GlideBody
    {
        /// <summary>Contact point: on the surface when grounded. The orb, and the eye, float GlideHover above it.</summary>
        public readonly Vec3 Origin = new Vec3();
        public readonly Vec3 Velocity = new Vec3();
        public bool OnGround;
        public readonly Vec3 GroundNormal = new Vec3(0, 1, 0);
        /// <summary>Booster energy, 0..EnergyMax.</summary>
        public double Energy = Consts.EnergyMax;
        /// <summary>Time left before energy starts to come back.</summary>
        public double EnergyDelay;
        /// <summary>The booster is firing this tick.</summary>
        public bool Boosting;
        /// <summary>Sliding on the ground with the ski key held.</summary>
        public bool Skiing;
        /// <summary>Past the edge of the play area and being pushed back.</summary>
        public bool OutOfBounds;
        /// <summary>
        /// Set by anything outside the movement code that changes the velocity (an explosion,
        /// say). The next tick then treats what the ground takes out of it as an impact rather
        /// than as the surface turning a slide.
        /// </summary>
        public bool Jolted;
    }

    /// <summary>Whoever holds the two weapons: the player, or a target with a person at its controls.</summary>
    public interface IGunner
    {
        /// <summary>Time until each weapon may fire again. Both are always to hand.</summary>
        double[] Refire { get; }
        /// <summary>How hot the repeater is, 0 (cold) to 1 (too hot to fire).</summary>
        double Heat { get; set; }
        /// <summary>It has overheated and is cooling off.</summary>
        bool Overheated { get; set; }
    }

    public sealed class PlayerState : GlideBody, IGunner
    {
        public double Yaw;
        public double Pitch;

        public double[] Refire { get; } = new double[Consts.WeaponCount];

        public double Health = Consts.PlayerMaxHealth;
        /// <summary>
        /// The most health they can have just now: more than the usual after hurting other
        /// players, and back down towards it on being hurt.
        /// </summary>
        public double MaxHealth = Consts.PlayerMaxHealth;
        /// <summary>Simulation time of the last damage taken.</summary>
        public double LastDamageTime = -100;
        /// <summary>False once knocked out of a battle royale for good: a spectator from then on.</summary>
        public bool Alive = true;
        /// <summary>Shot down (or fallen) and waiting to come back, which happens at `RespawnAt`.</summary>
        public bool Down;
        public double RespawnAt;
        /// <summary>Simulation time until which their shots do double damage (a pickup).</summary>
        public double DamageUntil = -1;
        /// <summary>Battle royale: extra lives in hand (in teams, the team's shared stock of them).</summary>
        public int Lives;
        /// <summary>Simulation time at which the burst is ready again.</summary>
        public double BurstAt;
        public double Heat { get; set; }
        public bool Overheated { get; set; }
        /// <summary>Which class they are (see Classes), and which they will be the next time they appear.</summary>
        public int Class;
        public int NextClass;
    }

    public sealed class SpawnPoint
    {
        public Vec3 Pos;
        public double Yaw;
    }

    public enum EventType
    {
        /// <summary>The player touched down: Speed.</summary>
        Land,
        /// <summary>A shot left: Weapon, ProjId, Owner, Pos, Dir, Vel, Lead.</summary>
        Fire,
        /// <summary>A shot hit something: Weapon, ProjId, Owner, Pos, Normal, Direct.</summary>
        Impact,
        /// <summary>A shot ran out without hitting anything: ProjId.</summary>
        ProjectileExpired,
        /// <summary>A target was hurt: Weapon, TargetId, Attacker, Damage, Pos, Killed, Splash.</summary>
        Hit,
        /// <summary>A target came back: TargetId.</summary>
        TargetSpawn,
        /// <summary>The player was hurt: Damage, Attacker, Weapon, From.</summary>
        PlayerDamage,
        /// <summary>The player went down: Attacker, Fell, Eliminated.</summary>
        PlayerDeath,
        /// <summary>The player appeared at a spawn point: Yaw.</summary>
        Respawn,
        /// <summary>The player used their burst.</summary>
        Burst,
        /// <summary>Somebody was shot down or fell: Killer, Victim, Fell, Weapon (-1 for none), Eliminated.</summary>
        Kill,
        /// <summary>Things to pick up have started to fall from the sky: DropHealth, DropDamage.</summary>
        Drop,
        /// <summary>Somebody reached one: Kind, Who, Pos.</summary>
        Pickup,
        /// <summary>Teams: a whole team is out: Team, By (-1 for nobody), Fell, Eliminated.</summary>
        TeamDown,
        /// <summary>A person at the controls of a target has had their match decided: Id, Won, Place, Of.</summary>
        HumanOver,
        /// <summary>The ground has started to fall away.</summary>
        Zone,
        /// <summary>The most spare lives anyone may hold has dropped: Cap.</summary>
        LifeCap,
        /// <summary>The player's match is decided: Won, Place, Of.</summary>
        RoyaleOver,
        /// <summary>Capture the flag: somebody has taken a flag: Team (whose flag), Who.</summary>
        FlagTaken,
        /// <summary>...its carrier went down, and it lies where they were: Team, Who.</summary>
        FlagDropped,
        /// <summary>...it is back on its stand: Team, Who (Nobody if it went by itself).</summary>
        FlagReturned,
        /// <summary>...it was carried home: Team (who scored), Who.</summary>
        FlagCaptured,
        /// <summary>Domination: a place has changed hands: Id (which), Team (whose now, or -1 for nobody's).</summary>
        PointTaken,
        /// <summary>One of those games is over: Team (who won, or -1 for a draw), Won (the player's team did).</summary>
        MatchOver,
        /// <summary>A shell came off the ground or a wall, with its fuse running: Weapon, ProjId, Owner, Pos, Normal, Speed (into what it hit).</summary>
        Bounce,
        /// <summary>A Gorb built something: Team, Id (what, as a GorbTool), Pos.</summary>
        GorbBuilt,
        /// <summary>Something a Gorb built was shot down: Team (whose it was), Id (what), Attacker, Pos.</summary>
        GorbLost,
        /// <summary>A Gorb's laser is gathering, to burn at Pos shortly: Team.</summary>
        GorbLaser,
        /// <summary>A Gorb made a black hole at Pos: Team.</summary>
        GorbHole,
        /// <summary>A turret fired, from From at Pos: Team.</summary>
        TurretShot,
        /// <summary>A boost pad threw someone: Team, Who, Pos.</summary>
        PadThrow,
    }

    /// <summary>
    /// Something that happened in the simulation. One class for all of them; which fields mean
    /// anything depends on `Type` (see EventType).
    /// </summary>
    public sealed class GameEvent
    {
        public EventType Type;
        public double Speed;
        public int Weapon;
        /// <summary>Fire and Impact: the class whose weapon it was.</summary>
        public int Class;
        public int ProjId;
        /// <summary>Who fired: Player, or the id of a target.</summary>
        public int Owner;
        public readonly Vec3 Pos = new Vec3();
        public readonly Vec3 Dir = new Vec3();
        /// <summary>How a shot is moving as it leaves.</summary>
        public readonly Vec3 Vel = new Vec3();
        /// <summary>Seconds of a shot's flight already behind it, when it was started late for a far-off player.</summary>
        public double Lead;
        public readonly Vec3 Normal = new Vec3();
        /// <summary>Hit an orb (a target, or the player) rather than the ground.</summary>
        public bool Direct;
        public int TargetId;
        /// <summary>Who did it: Player, the id of a target, or Nobody.</summary>
        public int Attacker;
        public double Damage;
        public bool Killed;
        public bool Splash;
        /// <summary>Where the shot that did it was fired from.</summary>
        public readonly Vec3 From = new Vec3();
        /// <summary>Went over the edge rather than being shot down.</summary>
        public bool Fell;
        /// <summary>Battle royale: that was the last life.</summary>
        public bool Eliminated;
        public double Yaw;
        public int Killer;
        public int Victim;
        public int DropHealth;
        public int DropDamage;
        public PickupKind Kind;
        public int Who;
        public int Team;
        public int By;
        public int Id;
        public bool Won;
        public int Place;
        public int Of;
        public int Cap;

        public GameEvent(EventType type)
        {
            Type = type;
        }

        /// <summary>As it was when new, to be used again for something else.</summary>
        internal void Reset(EventType type)
        {
            Type = type;
            Speed = 0;
            Weapon = 0;
            Class = 0;
            ProjId = 0;
            Owner = 0;
            Pos.Set(0, 0, 0);
            Dir.Set(0, 0, 0);
            Vel.Set(0, 0, 0);
            Lead = 0;
            Normal.Set(0, 0, 0);
            Direct = false;
            TargetId = 0;
            Attacker = 0;
            Damage = 0;
            Killed = false;
            Splash = false;
            From.Set(0, 0, 0);
            Fell = false;
            Eliminated = false;
            Yaw = 0;
            Killer = 0;
            Victim = 0;
            DropHealth = 0;
            DropDamage = 0;
            Kind = default(PickupKind);
            Who = 0;
            Team = 0;
            By = 0;
            Id = 0;
            Won = false;
            Place = 0;
            Of = 0;
            Cap = 0;
        }
    }

    /// <summary>
    /// What has happened in a world and not yet been dealt with, oldest first. Whoever is listening
    /// reads them and clears the list; if it also hands them back when it has finished with them
    /// (Recycle), no event is ever made twice and a match leaves no litter behind it.
    /// </summary>
    public sealed class EventList : List<GameEvent>
    {
        private readonly List<GameEvent> spare = new List<GameEvent>();

        /// <summary>Add a blank event of this type to the end of the list, to be filled in.</summary>
        public GameEvent Emit(EventType type)
        {
            GameEvent e;
            int last = spare.Count - 1;
            if (last >= 0)
            {
                e = spare[last];
                spare.RemoveAt(last);
                e.Reset(type);
            }
            else
            {
                e = new GameEvent(type);
            }
            Add(e);
            return e;
        }

        /// <summary>
        /// Events that have been dealt with, taken off this list and never to be looked at again: they
        /// will be used for the next things that happen. (Not handing them back is harmless.)
        /// </summary>
        public void Recycle(List<GameEvent> done)
        {
            for (int i = 0; i < done.Count; i++) spare.Add(done[i]);
        }
    }
}
