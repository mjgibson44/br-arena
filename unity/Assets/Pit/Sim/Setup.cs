// What a match is made of, said once, so that the two ends of an online match
// (and the single-player game) all build exactly the same one.

using System.Collections.Generic;

namespace Pit.Sim
{
    /// <summary>
    /// The gameplay numbers: how movement and weapons feel. The same for every match and every
    /// player. Speeds are in metres per second, distances in metres, times in seconds.
    /// </summary>
    public sealed class Tuning
    {
        public double Gravity = 28;
        /// <summary>Upward acceleration of the booster (m/s^2). It must exceed gravity to lift you.</summary>
        public double BoostPower = 47;
        /// <summary>Seconds of continuous boost in a full tank.</summary>
        public double BoostTime = 3;
        /// <summary>Seconds to refill an empty tank.</summary>
        public double RefillTime = 6.5;
        /// <summary>Hover-walk speed when not skiing.</summary>
        public double RunSpeed = 22.5;
        /// <summary>How hard you can carve while skiing (m/s^2 of sideways acceleration).</summary>
        public double Carve = 32;
        /// <summary>How hard air strafing pushes (m/s^2): how sharply you can turn in the air.</summary>
        public double AirStrafe = 110;
        /// <summary>Multiplier on knockback you receive (blast jumps).</summary>
        public double Knockback = 1;
        public double BlastSpeed = 150;
        public double BlastRefire = 1;
        public double BlastSplash = 10;
        /// <summary>How fast the blast orb falls as it flies (m/s^2).</summary>
        public double BlastDrop = 18;
        public double PulseSpeed = 200;
        public double PulseRefire = 0.1;
        /// <summary>How fast the repeater's orbs fall as they fly (m/s^2).</summary>
        public double PulseDrop = 40;
        /// <summary>Seconds of continuous fire before the repeater overheats, and seconds it then takes to cool.</summary>
        public double PulseHeat = 3;
        public double PulseCool = 4;
        /// <summary>Fraction of your own velocity that blast and pulse shots carry.</summary>
        public double Inherit = 0.5;
        /// <summary>Multiplier on how fast the bots travel.</summary>
        public double TargetSpeed = 1;
        /// <summary>0..1: how well the bots aim.</summary>
        public double BotAim = 0.5;
        /// <summary>Multiplier on the damage their shots do to you.</summary>
        public double BotDamage = 0.4;
        /// <summary>Each weapon does its full damage out to this distance, and less beyond it.</summary>
        public double BlastRange = 140;
        public double PulseRange = 60;
        /// <summary>Health everyone regains, points per second.</summary>
        public double HealthRegen = 1;
        /// <summary>Fraction of the damage you do to other players that is added to your maximum health.</summary>
        public double HealthGain = 0.05;
        /// <summary>Battle royale: how many bots you are up against, and how fast the ground goes.</summary>
        public int RoyaleBots = 9;
        public double ZonePace = 1;
    }

    public static class Setup
    {
        /// <summary>How much faster than the solo game's the team game's ground falls away.</summary>
        public const double TeamsPace = 1.6;

        /// <summary>Hand a world the gameplay numbers.</summary>
        public static void ApplyTuning(World world, Tuning t)
        {
            WeaponDef blast = world.Weapons[Consts.WRocket];
            WeaponDef pulse = world.Weapons[Consts.WOrb];
            GlideTuning g = world.Glide;
            g.Gravity = t.Gravity;
            g.BoostUp = t.BoostPower;
            g.BoostDrain = Consts.EnergyMax / t.BoostTime;
            g.EnergyRegen = Consts.EnergyMax / t.RefillTime;
            g.RunSpeed = t.RunSpeed;
            g.SkiPushSpeed = t.RunSpeed;
            g.SkiTurn = t.Carve;
            g.AirStrafeAccel = t.AirStrafe;
            world.KnockbackScale = t.Knockback;
            world.TargetSpeed = t.TargetSpeed;
            world.BotAccuracy = t.BotAim;
            world.BotDamage = t.BotDamage;
            world.HealthRegen = t.HealthRegen;
            world.HealthGain = t.HealthGain;
            // (The team game's pit is half as big again, and would otherwise take that much longer to close.)
            world.ZonePace = t.ZonePace * (Modes.TeamGame(world.Mode) ? TeamsPace : 1);
            blast.Speed = t.BlastSpeed;
            blast.Refire = t.BlastRefire;
            blast.SplashRadius = t.BlastSplash;
            blast.Inherit = t.Inherit;
            blast.Range = t.BlastRange;
            blast.Drop = t.BlastDrop;
            pulse.Speed = t.PulseSpeed;
            pulse.Refire = t.PulseRefire;
            pulse.Inherit = t.Inherit;
            pulse.Range = t.PulseRange;
            pulse.Drop = t.PulseDrop;
            world.PulseHeatTime = t.PulseHeat;
            world.PulseCoolTime = t.PulseCool;
            // (The other classes' numbers are told from these.)
            world.RefreshClasses();
        }

        /// <summary>
        /// The map an online match is played on: this kind of game, on this ground, with this many
        /// skiers besides the first player. `fill`: they are bots until a person takes one over;
        /// otherwise they are seats for people and nothing else is about.
        /// </summary>
        public static MapData NetMap(GameMode mode, Heightfield terrain, int bots, bool fill)
        {
            if (mode != GameMode.Deathmatch)
            {
                MapData royale = DuneSea.Build(mode, terrain, bots);
                // (A team game with nobody but the people: a seat for each of them, in whole teams, and no more.)
                if (fill || !Modes.TeamGame(mode)) return royale;
                return royale.WithTargets(royale.Targets.GetRange(0, System.Math.Min(bots, royale.Targets.Count)));
            }
            MapData map = DuneSea.Build(GameMode.Deathmatch, terrain);
            if (fill) return map;
            // Just the people: no bots, and nothing drifting about to shoot at either.
            var seats = new List<TargetDef>();
            for (int i = 0; i < map.Targets.Count && seats.Count < bots; i++)
            {
                if (map.Targets[i].Kind == TargetKind.Skier) seats.Add(map.Targets[i]);
            }
            return map.WithTargets(seats);
        }
    }
}
