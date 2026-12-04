// The classes: four kinds of player, which differ in how big they are, how much they can take, how
// fast they get about under their own power, and what their two weapons do.
//
//   Rocket Guy  the one everybody was before there were classes: the numbers the rest are told from
//   Light       small, quick and frail; quick shots that do less, and a good many more of them
//   Sniper      very tall and very narrow; a blast that is there almost as it is fired and has to
//               hit, and no repeater at all: the other trigger is a scope
//   Heavy       far the biggest, slow and hard to shift; a shell that comes off the ground and goes
//               off a moment later (or at once, on anyone it hits) over a very wide splash, and a
//               slow, heavy repeater
//
// Everyone has the same two triggers: the blast on one, the repeater (which runs hot) on the
// other. A class changes the numbers, not the buttons: all but the Sniper, who has nothing on the
// second and looks down a scope with it instead.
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
        /// <summary>
        /// How far above its feet its middle is: where it sees and fires from, and what a shot is
        /// aimed at. Enough that the whole of what is drawn for it clears the ground.
        /// </summary>
        public double Hover;
        /// <summary>What its health starts at, and settles back to.</summary>
        public double Health;
        /// <summary>How fast it gets about under its own power, as a multiple of the Rocket Guy's.</summary>
        public double Pace;
        /// <summary>How hard it is to shove: knockback is divided by this.</summary>
        public double Mass;
        /// <summary>Its blast and its repeater.</summary>
        public WeaponDef[] Weapons;
        /// <summary>It has a scope where the others have a repeater: the second trigger fires nothing.</summary>
        public bool Scope;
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
            all[Rocket] = new ClassDef { Id = Rocket, Name = Names[Rocket], Radius = Consts.GlideRadius, Tall = 0, Hover = Consts.GlideHover, Health = Consts.PlayerMaxHealth, Pace = 1, Mass = 1, Weapons = weapons, Glide = glide };
            // Each is its own size and no other's: the Light under three quarters of the Rocket
            // Guy across, the Heavy nearly twice him, and the Sniper not much over half as wide
            // and well over half as high again. (The tall and the big ride higher, to clear the
            // ground.)
            all[Light] = new ClassDef { Id = Light, Name = Names[Light], Radius = 1.15, Tall = 0, Hover = Consts.GlideHover, Health = 150, Pace = 1.25, Mass = 0.85 };
            all[Sniper] = new ClassDef { Id = Sniper, Name = Names[Sniper], Radius = 0.9, Tall = 1.7, Hover = 3.0, Health = Consts.PlayerMaxHealth, Pace = 1, Mass = 1, Scope = true };
            all[Heavy] = new ClassDef { Id = Heavy, Name = Names[Heavy], Radius = 3.0, Tall = 0, Hover = 2.7, Health = 300, Pace = 0.8, Mass = 1.4 };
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
                        // Quicker shots that do less, and more of them: five blasts for the
                        // Rocket Guy's three, and ten of the repeater's for his seven.
                        blast.Refire *= 0.6;
                        pulse.Refire *= 0.7;
                        blast.Speed *= 1.3;
                        blast.Damage *= 0.75;
                        blast.SplashDamage *= 0.75;
                        pulse.Speed *= 1.3;
                        pulse.Damage *= 0.75;
                        break;
                    case Sniper:
                        // The blast: eight times as fast, two thirds as much again when it lands,
                        // good out to a very long way, hardly falling, and next to no splash. It
                        // has to hit. (There is no repeater: see Scope.)
                        blast.Speed *= 8;
                        blast.Damage *= 1.65;
                        blast.SplashDamage *= 0.3;
                        blast.SplashRadius *= 0.25;
                        blast.Range *= 3;
                        blast.Drop *= 0.35;
                        break;
                    case Heavy:
                        // The blast: a slow, heavy shell. It goes off on anyone it hits; off the
                        // ground or a wall it comes away low and slow, and goes off a moment
                        // later, over twice the Rocket Guy's splash.
                        blast.Speed *= 0.7;
                        blast.Damage *= 1.4;
                        blast.SplashDamage *= 1.4;
                        blast.SplashRadius *= 2.0;
                        blast.Fuse = 0.7;
                        blast.Bounce = 0.25;
                        blast.Skid = 0.35;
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
            double r = k.Radius + reach;
            if (k.Tall <= 0) return Collision.SegmentSphere(sx, sy, sz, ex, ey, ez, cx, cy, cz, r);
            // A tall one is an upright rod with round ends. The ends first:
            double best = Collision.SegmentSphere(sx, sy, sz, ex, ey, ez, cx, cy + k.Tall, cz, r);
            double bottom = Collision.SegmentSphere(sx, sy, sz, ex, ey, ez, cx, cy - k.Tall, cz, r);
            if (best < 0 || (bottom >= 0 && bottom < best)) best = bottom;
            // ...then the side between them: where the move first comes within reach of the
            // upright through the middle, if that is no higher or lower than the two ends are.
            double dx = ex - sx;
            double dz = ez - sz;
            double mx = sx - cx;
            double mz = sz - cz;
            double c = mx * mx + mz * mz - r * r;
            double side = -1;
            if (c <= 0)
            {
                side = 0;
            }
            else
            {
                double a = dx * dx + dz * dz;
                double b = mx * dx + mz * dz;
                double disc = b * b - a * c;
                if (a > 1e-12 && b < 0 && disc >= 0)
                {
                    double t = (-b - Math.Sqrt(disc)) / a;
                    if (t <= 1) side = t;
                }
            }
            if (side >= 0)
            {
                double y = sy + (ey - sy) * side - cy;
                if (y >= -k.Tall && y <= k.Tall && (best < 0 || side < best)) best = side;
            }
            return best;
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
