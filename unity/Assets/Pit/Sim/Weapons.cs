// The two weapons, and how a shot's damage falls off with distance.

namespace Pit.Sim
{
    public sealed class WeaponDef
    {
        /// <summary>Which of the two it is: Consts.WRocket (the blast) or Consts.WOrb (the repeater).</summary>
        public int Id;
        /// <summary>Whose it is: see Classes. (The stock weapons are the Rocket Guy's.)</summary>
        public int Class;
        public string Name;
        /// <summary>Seconds between shots.</summary>
        public double Refire;
        /// <summary>Projectile speed, m/s.</summary>
        public double Speed;
        /// <summary>Damage on a direct hit.</summary>
        public double Damage;
        /// <summary>Maximum splash damage, falling off linearly to `SplashMin` times that at SplashRadius (and nothing beyond).</summary>
        public double SplashDamage;
        public double SplashRadius;
        public double SplashMin;
        /// <summary>How hard its damage shoves: a multiplier on the knockback each point of damage gives.</summary>
        public double Knock;
        /// <summary>
        /// Projectile radius when testing against targets. World collision always uses a point so
        /// shots never snag on ground you are peeking over.
        /// </summary>
        public double HitRadius;
        /// <summary>Seconds before an unexploded projectile is removed.</summary>
        public double Lifetime;
        /// <summary>
        /// Fraction of the shooter's velocity added to the projectile. Zero keeps shots exactly on
        /// the crosshair; at skiing speeds some inheritance is what stops you outrunning your own shots.
        /// </summary>
        public double Inherit;
        /// <summary>A shot does its full damage out to this distance from where it was fired, then less with every metre...</summary>
        public double Range;
        /// <summary>...down to this fraction of it at FalloffSpan times that distance, and beyond.</summary>
        public double MinDamage;
        /// <summary>How fast a shot falls (m/s^2): zero flies dead straight, anything more makes an arc.</summary>
        public double Drop;
        /// <summary>Signature colour for effects and UI, 0xRRGGBB.</summary>
        public int Color;
        /// <summary>
        /// A shell, if this is more than nothing: it goes off on a person it hits, but comes off
        /// the ground and off walls, and goes off this many seconds after the first time it does.
        /// </summary>
        public double Fuse;
        /// <summary>How much of its speed into a surface a shell comes back off it with...</summary>
        public double Bounce;
        /// <summary>...and how much of its speed along the surface it keeps.</summary>
        public double Skid;

        public WeaponDef Clone()
        {
            return (WeaponDef)MemberwiseClone();
        }
    }

    public static class Weapons
    {
        /// <summary>Damage has finished falling off at this many times a weapon's full-damage range.</summary>
        public const double FalloffSpan = 3;

        /// <summary>The fraction of its damage a shot still does after travelling `distance` metres.</summary>
        public static double DamageAt(WeaponDef def, double distance)
        {
            if (distance <= def.Range) return 1;
            double k = (distance - def.Range) / (def.Range * (FalloffSpan - 1));
            return k >= 1 ? def.MinDamage : 1 - (1 - def.MinDamage) * k;
        }

        /// <summary>
        /// Stock weapon definitions, a fresh copy each time: every World takes its own, so they
        /// can be re-tuned per match.
        ///
        /// Everything here happens fast and far apart, so shots are quick, and the orbs carry half
        /// of the shooter's own velocity. Each weapon has a distance it is good out to: the blast
        /// further than the repeater.
        /// </summary>
        public static WeaponDef[] Stock()
        {
            return new[]
            {
                // A heavy ball of light that falls as it flies and bursts with a big splash. Aim at
                // the ground where targets are going to be, and aim high at range.
                new WeaponDef
                {
                    Id = Consts.WRocket,
                    Name = "Blast Orb",
                    Refire = 1.0,
                    Speed = 150,
                    Damage = 66,
                    SplashDamage = 66,
                    SplashRadius = 10,
                    SplashMin = 0.2,
                    Knock = 1.5,
                    HitRadius = 0.3,
                    Lifetime = 8,
                    Inherit = 0.5,
                    Range = 140,
                    MinDamage = 0.4,
                    Drop = 18,
                    Color = 0xff7a2a,
                },
                // Rapid stream of small, quick orbs that fall away fast: rewards tracking, up close.
                // (No splash at all: it has to hit.)
                new WeaponDef
                {
                    Id = Consts.WOrb,
                    Name = "Pulse Repeater",
                    Refire = 0.1,
                    Speed = 200,
                    Damage = 10,
                    SplashDamage = 0,
                    SplashRadius = 0,
                    SplashMin = 0,
                    Knock = 1,
                    HitRadius = 0.25,
                    Lifetime = 3,
                    Inherit = 0.5,
                    Range = 60,
                    MinDamage = 0.3,
                    Drop = 40,
                    Color = 0x3fe8ff,
                },
            };
        }
    }

    /// <summary>Aiming a projectile at something that is moving.</summary>
    public static class Aim
    {
        /// <summary>
        /// Where to aim so that a shot of the given speed, fired now from `from`, meets a target
        /// that is now at `at` and moving at `vel`. `vel` should be relative to whatever velocity
        /// the shot inherits from its shooter. `drop` is the downward acceleration to assume for
        /// the target (gravity if it is in the air, zero if it is on the ground).
        ///
        /// Writes the point to aim at into `o` and returns the time of flight. The prediction is
        /// a straight extrapolation: anything that changes course after the shot is fired will not
        /// be where this says.
        /// </summary>
        public static double LeadTarget(Vec3 from, Vec3 at, Vec3 vel, double speed, double drop, Vec3 o)
        {
            double t = M.Hypot(at.X - from.X, at.Y - from.Y, at.Z - from.Z) / speed;
            // The flight time depends on where the target will be, which depends on the flight
            // time: a few rounds of substitution settles it.
            for (int i = 0; i < 5; i++)
            {
                o.X = at.X + vel.X * t;
                o.Y = at.Y + vel.Y * t - 0.5 * drop * t * t;
                o.Z = at.Z + vel.Z * t;
                t = M.Hypot(o.X - from.X, o.Y - from.Y, o.Z - from.Z) / speed;
            }
            return t;
        }
    }
}
