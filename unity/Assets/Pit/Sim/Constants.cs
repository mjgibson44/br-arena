// Tunable simulation constants. Distances are in metres, times in seconds.

namespace Pit.Sim
{
    public sealed class GlideTuning
    {
        public double Gravity = 28;
        /// <summary>Top speed under your own power when not skiing.</summary>
        public double RunSpeed = 22.5;
        /// <summary>How quickly hover-walking gets up to speed (m/s^2).</summary>
        public double GroundAccel = 110;
        /// <summary>Friction when touching the ground without skiing. It is also the brake.</summary>
        public double GroundFriction = 3.75;
        /// <summary>While skiing you can push yourself along up to this speed...</summary>
        public double SkiPushSpeed = 22.5;
        /// <summary>...briskly on the flat or downhill (m/s^2)...</summary>
        public double SkiStartAccel = 47;
        /// <summary>...but only this hard against a slope: too weak to climb. Speed comes from the hills.</summary>
        public double SkiAccel = 4.4;
        /// <summary>Carving: sideways acceleration (m/s^2) that turns you without costing speed.</summary>
        public double SkiTurn = 32;
        /// <summary>Deceleration (m/s^2) from steering against your direction of travel while skiing.</summary>
        public double SkiBrake = 6.25;
        /// <summary>Steering in the air without the booster: up to this speed in the steered direction...</summary>
        public double AirPushSpeed = 10;
        /// <summary>...at this acceleration (m/s^2).</summary>
        public double AirAccel = 12.5;
        /// <summary>
        /// Air strafing, as in Quake: in the air you are pushed towards where you are steering
        /// whenever your speed in that direction is under this small amount...
        /// </summary>
        public double AirStrafeSpeed = 1.9;
        /// <summary>...this hard (m/s^2). Strafe and turn the view together and your path bends round with it.</summary>
        public double AirStrafeAccel = 110;
        /// <summary>Booster: upward acceleration. It has to beat gravity to lift you.</summary>
        public double BoostUp = 47;
        /// <summary>
        /// The booster is for climbing, not for flying: it gives its full lift only within
        /// `BoostNear` metres of the ground, and by `BoostFar` metres up it is down to
        /// `BoostHigh` times gravity, which is not enough to stay there.
        /// </summary>
        public double BoostNear = 3;
        public double BoostFar = 14;
        public double BoostHigh = 0.5;
        /// <summary>Booster: sideways acceleration in the direction you are steering...</summary>
        public double BoostLateral = 20;
        /// <summary>...which tapers off as you approach this speed in that direction.</summary>
        public double BoostLateralMaxSpeed = 37.5;
        /// <summary>Energy per second the booster burns, out of EnergyMax.</summary>
        public double BoostDrain = 33;
        /// <summary>Energy per second regained once the booster key is released...</summary>
        public double EnergyRegen = 15;
        /// <summary>...after this long.</summary>
        public double EnergyRegenDelay = 0.35;
        /// <summary>Energy needed to light the booster from cold.</summary>
        public double BoostMinEnergy = 6;
        /// <summary>Quadratic drag coefficient: deceleration = drag * speed^2.</summary>
        public double Drag = 0.00012;
    }

    public static class Consts
    {
        /// <summary>Fixed simulation rate. Rendering interpolates between ticks.</summary>
        public const int TickRate = 120;
        public const double TickDt = 1.0 / TickRate;

        // --- Movement: skiing and boosting over terrain ---
        /// <summary>Ground flatter than this (normal.y) can be stood on and hover-walked over.</summary>
        public const double MinWalkNormal = 0.7;
        /// <summary>How far above the ground the centre of a player's orb, and so their eye, floats.</summary>
        public const double GlideHover = 2.0;
        /// <summary>Radius of a player's orb: what shots have to hit, for you and for the bots alike.</summary>
        public const double GlideRadius = 1.6;
        public const double EnergyMax = 100;

        // --- Damage and health ---
        /// <summary>What every player starts with, and what their maximum settles back to.</summary>
        public const double PlayerMaxHealth = 200;
        /// <summary>Velocity (m/s) added per point of knockback.</summary>
        public const double KnockbackPerPoint = 0.1953125;
        public const double SelfDamageScale = 0.5;
        /// <summary>Health comes back all the time, but only at a trickle (points per second).</summary>
        public const double HealthRegenRate = 1;
        /// <summary>Hurting another player raises your maximum health by this fraction of the damage done...</summary>
        public const double MaxHealthGain = 0.05;
        /// <summary>...to at most this much over the usual maximum...</summary>
        public const double MaxHealthBonus = 100;
        /// <summary>...and being hurt yourself takes it back down, by this fraction of the damage taken.</summary>
        public const double MaxHealthLoss = 0.25;

        // --- Battle royale ---
        /// <summary>Extra lives everyone starts a match with, and the most that can be banked.</summary>
        public const int RoyaleStartLives = 1;
        public const int RoyaleMaxLives = 3;
        public const int TeamStartLives = 3;
        public const int TeamMaxLives = 5;

        // --- The repeater's heat ---
        /// <summary>Held down, the repeater fires for this long before it overheats...</summary>
        public const double PulseHeatTime = 3;
        /// <summary>...and then will not fire at all until it has cooled right down, which takes this long.</summary>
        public const double PulseCoolTime = 4;

        // --- The burst ---
        /// <summary>A shove in whatever direction you are steering: this much speed, at once...</summary>
        public const double BurstSpeed = 40;
        /// <summary>...and then this long before the next.</summary>
        public const double BurstCooldown = 15;
        /// <summary>Deathmatch: the first to this many kills wins.</summary>
        public const int DeathmatchScore = 20;

        // --- Weapons ---
        /// <summary>Projectiles start this far in front of the eye.</summary>
        public const double MuzzleForward = 0.4375;

        // --- Pickups ---
        /// <summary>A batch falls from the sky this often (seconds, somewhere between the two)...</summary>
        public const double DropIntervalMin = 90;
        public const double DropIntervalMax = 120;
        /// <summary>...of one pickup for every this many players still in it (at least one).</summary>
        public const int PlayersPerDrop = 4;
        /// <summary>They appear this far up and come down at this speed, to hang this far above the sand.</summary>
        public const double DropHeight = 320;
        public const double DropFallSpeed = 32;
        public const double DropHover = 2.5;
        /// <summary>Getting this close to one takes it.</summary>
        public const double PickupReach = 5;
        /// <summary>What they give: this much more maximum health (and that much health with it)...</summary>
        public const double PickupHealth = 100;
        /// <summary>...or shots that do this many times the damage, for this long.</summary>
        public const double PickupDamageFactor = 2;
        public const double PickupDamageTime = 15;
        /// <summary>Shooting someone down gives the killer this much health back, up to their maximum.</summary>
        public const double KillHeal = 75;
        /// <summary>How many to a team, in the team mode.</summary>
        public const int TeamSize = 3;
        /// <summary>How long anyone shot down waits before coming back.</summary>
        public const double RespawnDelay = 5;

        /// <summary>In place of a target id: the player fired this shot, or did this damage.</summary>
        public const int Player = -1;
        /// <summary>In place of either: nobody did (the ground gave way, say).</summary>
        public const int Nobody = -2;
        /// <summary>In place of a target id: a team's Gorb did this (its laser, or something it built). See Gorb.cs.</summary>
        public static int GorbId(int team)
        {
            return -10 - team;
        }

        /// <summary>The team whose Gorb an id is, or -1 if it is nobody's Gorb.</summary>
        public static int GorbTeam(int id)
        {
            return id == -10 ? 0 : id == -11 ? 1 : -1;
        }

        public const int WRocket = 0;
        public const int WOrb = 1;
        public const int WeaponCount = 2;
    }
}
