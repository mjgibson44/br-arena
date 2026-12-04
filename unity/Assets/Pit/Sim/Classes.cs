// The classes: four kinds of player, which differ in how big they are, how much they can take, how
// fast they get about under their own power, and what their two weapons do.
//
//   Rocket Guy  the one everybody was before there were classes: the numbers the rest are told from
//   Light       smaller, quicker and frailer; quick shots that do less
//   Sniper      tall and narrow; a blast that is there almost as it is fired and has to hit, and a
//               slow, heavy repeater
//   Heavy       big, slow and hard to shift; slow shots that do a great deal, over a wide splash
//
// Everyone still has the same two triggers: the blast on one, the repeater (which runs hot) on the
// other. A class changes the numbers, not the buttons.
//
// (The web version has no classes. A world in which everyone is a Rocket Guy is that version's
// world, number for number: its weapons and its movement are the world's own, untouched.)

using System;

namespace Pit.Sim
{
    public sealed class ClassDef
    {
        public int Id;
        public string Name;
        /// <summary>Radius of what a shot has to hit.</summary>
        public double Radius;
        /// <summary>
        /// A tall class is two such balls, one this far above its middle and one this far below.
        /// Zero for a round one.
        /// </summary>
        public double Tall;
        /// <summary>What its health starts at, and settles back to.</summary>
        public double Health;
        /// <summary>How fast it gets about under its own power, as a multiple of the Rocket Guy's.</summary>
        public double Pace;
        /// <summary>How hard it is to shove: knockback is divided by this.</summary>
        public double Mass;
        /// <summary>Its blast and its repeater.</summary>
        public WeaponDef[] Weapons;
        /// <summary>How it moves.</summary>
        public GlideTuning Glide;
    }

    public static class Classes
    {
        public const int Rocket = 0;
        public const int Light = 1;
        public const int Sniper = 2;
        public const int Heavy = 3;
        public const int Count = 4;

        /// <summary>The order they are offered in: lightest first.</summary>
        public static readonly int[] Order = { Light, Rocket, Sniper, Heavy };

        public static readonly string[] Names = { "Rocket Guy", "Light", "Sniper", "Heavy" };
        /// <summary>What each is called where it is written down (a settings file, a launch option).</summary>
        public static readonly string[] Keys = { "rocket", "light", "sniper", "heavy" };

        /// <summary>The class written down as `key`, or -1 if that is none of them.</summary>
        public static int Parse(string key)
        {
            for (int i = 0; i < Count; i++)
            {
                if (Keys[i] == key) return i;
            }
            return -1;
        }

        public static bool Is(int id)
        {
            return id >= 0 && id < Count;
        }

        /// <summary>
        /// The classes of a world whose own weapons and movement are these. The Rocket Guy's are
        /// those very objects; the others' are made here, and made again by Refresh whenever the
        /// world's are changed.
        /// </summary>
        public static ClassDef[] Build(WeaponDef[] weapons, GlideTuning glide)
        {
            var all = new ClassDef[Count];
            all[Rocket] = new ClassDef { Id = Rocket, Name = Names[Rocket], Radius = Consts.GlideRadius, Tall = 0, Health = Consts.PlayerMaxHealth, Pace = 1, Mass = 1, Weapons = weapons, Glide = glide };
            all[Light] = new ClassDef { Id = Light, Name = Names[Light], Radius = 1.3, Tall = 0, Health = 150, Pace = 1.25, Mass = 0.85 };
            all[Sniper] = new ClassDef { Id = Sniper, Name = Names[Sniper], Radius = 1.2, Tall = 0.75, Health = Consts.PlayerMaxHealth, Pace = 1, Mass = 1 };
            all[Heavy] = new ClassDef { Id = Heavy, Name = Names[Heavy], Radius = 2.0, Tall = 0, Health = 300, Pace = 0.8, Mass = 1.4 };
            for (int i = 1; i < Count; i++)
            {
                all[i].Weapons = new[] { weapons[Consts.WRocket].Clone(), weapons[Consts.WOrb].Clone() };
                all[i].Glide = new GlideTuning();
            }
            Refresh(all);
            return all;
        }

        /// <summary>Work the other classes' numbers out again from the Rocket Guy's.</summary>
        public static void Refresh(ClassDef[] all)
        {
            ClassDef stock = all[Rocket];
            for (int i = 1; i < Count; i++)
            {
                ClassDef c = all[i];
                for (int w = 0; w < Consts.WeaponCount; w++)
                {
                    Copy(c.Weapons[w], stock.Weapons[w]);
                    c.Weapons[w].Class = i;
                }
                WeaponDef blast = c.Weapons[Consts.WRocket];
                WeaponDef pulse = c.Weapons[Consts.WOrb];
                switch (i)
                {
                    case Light:
                        // Quicker shots that do less.
                        blast.Speed *= 1.3;
                        blast.Damage *= 0.75;
                        blast.SplashDamage *= 0.75;
                        pulse.Speed *= 1.3;
                        pulse.Damage *= 0.75;
                        break;
                    case Sniper:
                        // The blast: three times as fast, half as much again when it lands, good
                        // out to a long way, and next to no splash. It has to hit.
                        blast.Speed *= 3;
                        blast.Damage *= 1.5;
                        blast.SplashDamage *= 0.3;
                        blast.SplashRadius *= 0.25;
                        blast.Range *= 2.5;
                        blast.Drop *= 0.5;
                        // The repeater: half as often, and each one worth nearly two.
                        pulse.Refire *= 2;
                        pulse.Damage *= 1.8;
                        pulse.Range *= 1.5;
                        break;
                    case Heavy:
                        // The blast: slow, heavy, and wide.
                        blast.Speed *= 0.7;
                        blast.Damage *= 1.4;
                        blast.SplashDamage *= 1.4;
                        blast.SplashRadius *= 1.5;
                        // The repeater: slower to fire and slower to arrive, and twice the weight.
                        pulse.Refire *= 1.6;
                        pulse.Speed *= 0.75;
                        pulse.Damage *= 2;
                        break;
                }

                // Getting about: everything a body does under its own power, by its pace. What the
                // hills give is the same for everyone, but the air takes less of it from the quick
                // and more from the slow, so that top speed goes by pace too.
                GlideTuning g = c.Glide;
                GlideTuning s = stock.Glide;
                double k = c.Pace;
                g.Gravity = s.Gravity;
                g.RunSpeed = s.RunSpeed * k;
                g.GroundAccel = s.GroundAccel * k;
                g.GroundFriction = s.GroundFriction;
                g.SkiPushSpeed = s.SkiPushSpeed * k;
                g.SkiStartAccel = s.SkiStartAccel * k;
                g.SkiAccel = s.SkiAccel * k;
                g.SkiTurn = s.SkiTurn * k;
                g.SkiBrake = s.SkiBrake;
                g.AirPushSpeed = s.AirPushSpeed * k;
                g.AirAccel = s.AirAccel * k;
                g.AirStrafeSpeed = s.AirStrafeSpeed;
                g.AirStrafeAccel = s.AirStrafeAccel;
                g.BoostUp = s.BoostUp;
                g.BoostNear = s.BoostNear;
                g.BoostFar = s.BoostFar;
                g.BoostHigh = s.BoostHigh;
                g.BoostLateral = s.BoostLateral * k;
                g.BoostLateralMaxSpeed = s.BoostLateralMaxSpeed * k;
                g.BoostDrain = s.BoostDrain;
                g.EnergyRegen = s.EnergyRegen;
                g.EnergyRegenDelay = s.EnergyRegenDelay;
                g.BoostMinEnergy = s.BoostMinEnergy;
                g.Drag = s.Drag / (k * k);
            }
        }

        private static void Copy(WeaponDef to, WeaponDef from)
        {
            to.Id = from.Id;
            to.Name = from.Name;
            to.Refire = from.Refire;
            to.Speed = from.Speed;
            to.Damage = from.Damage;
            to.SplashDamage = from.SplashDamage;
            to.SplashRadius = from.SplashRadius;
            to.SplashMin = from.SplashMin;
            to.Knock = from.Knock;
            to.HitRadius = from.HitRadius;
            to.Lifetime = from.Lifetime;
            to.Inherit = from.Inherit;
            to.Range = from.Range;
            to.MinDamage = from.MinDamage;
            to.Drop = from.Drop;
            to.Color = from.Color;
        }

        /// <summary>
        /// How far along the move from s to e a point first comes within `reach` of a body of this
        /// class whose middle is at c (0...1), or -1 if it never does.
        /// </summary>
        public static double SegmentBody(ClassDef k, double sx, double sy, double sz, double ex, double ey, double ez, double cx, double cy, double cz, double reach)
        {
            if (k.Tall <= 0) return Collision.SegmentSphere(sx, sy, sz, ex, ey, ez, cx, cy, cz, k.Radius + reach);
            double top = Collision.SegmentSphere(sx, sy, sz, ex, ey, ez, cx, cy + k.Tall, cz, k.Radius + reach);
            double bottom = Collision.SegmentSphere(sx, sy, sz, ex, ey, ez, cx, cy - k.Tall, cz, k.Radius + reach);
            if (top < 0) return bottom;
            if (bottom < 0) return top;
            return Math.Min(top, bottom);
        }

        /// <summary>How far (px, py, pz) is from the outside of a body of this class whose middle is at c: never less than 0.</summary>
        public static double Clearance(ClassDef k, double px, double py, double pz, double cx, double cy, double cz)
        {
            double dy = py - cy;
            // (The nearest point of the line between the two balls' middles.)
            if (k.Tall > 0) dy -= Math.Max(-k.Tall, Math.Min(k.Tall, dy));
            return Math.Max(0, M.Hypot(px - cx, dy, pz - cz) - k.Radius);
        }
    }
}
