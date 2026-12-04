// Glide movement: skiing and boosting over terrain.
//
// The feel being chased is the momentum game of the Tribes series. On the
// ground you can hover-walk slowly with friction, or ski and the friction
// vanishes: the slope does the accelerating, and speed you build on the way
// down carries you up the next rise. The booster burns a limited energy tank
// to push you upwards (and a little sideways), which is how you crest hills
// without paying back all your speed.
//
// A body is a point riding the terrain surface; the visible orb and the eye
// float a fixed height above it. Each tick takes the ballistic step the body
// would make in free flight and then asks one question: did that end up under
// the ground? If so the body is in contact and its velocity is turned along
// the surface; if not it is airborne. Leaving the ground over a crest and
// sticking through a dip both fall out of that single test.
//
// This is the web version's glide.ts, line for line.

using System;
using System.Collections.Generic;

namespace Pit.Sim
{
    public sealed class GlideEnv
    {
        public Heightfield Terrain;
        /// <summary>What is built on it (see Solids.cs). Null where nothing is.</summary>
        public Solids Solids;
        public GlideTuning Tuning;
        /// <summary>The play area is a disc of this radius about the origin, with a soft wall.</summary>
        public double PlayRadius;
        /// <summary>Boosters fade out over the last stretch below this height.</summary>
        public double Ceiling;
        /// <summary>Receives Land events. Null for bodies nobody needs to hear about.</summary>
        public EventList Events;
    }

    public static class Glide
    {
        /// <summary>Below this speed, friction brings a walking body to a dead stop.</summary>
        private const double StopSpeed = 3;
        /// <summary>Soft boundary: push per metre past the edge, and its ceiling (m/s^2).</summary>
        private const double BoundsSpring = 1.4;
        private const double BoundsMaxPush = 70;
        /// <summary>Fraction of outward speed removed per second while out of bounds.</summary>
        private const double BoundsDamping = 2.5;
        /// <summary>Nothing gets further than this past the edge, whatever it does.</summary>
        private const double BoundsHardMargin = 60;
        /// <summary>Booster lift fades to nothing over this many metres below the ceiling.</summary>
        private const double CeilingFade = 80;
        /// <summary>How far momentum can carry a body above the ceiling.</summary>
        private const double CeilingMargin = 100;
        /// <summary>
        /// In continuous contact the surface turns the velocity without taking speed. Past this
        /// ratio of into-surface to along-surface speed in a single tick the turn is too sharp to
        /// count as sliding and is treated as an impact instead.
        /// </summary>
        private const double MaxRedirectRatio = 0.35;

        /// <summary>Add speed along a unit direction, up to `wishspeed` measured along it.</summary>
        private static void Push(Vec3 v, double dx, double dy, double dz, double wishspeed, double accel, double dt)
        {
            double add = wishspeed - (v.X * dx + v.Y * dy + v.Z * dz);
            if (add <= 0) return;
            double a = accel * dt;
            if (a > add) a = add;
            v.X += dx * a;
            v.Y += dy * a;
            v.Z += dz * a;
        }

        /// <summary>Put a body on the ground at (x, z), at rest.</summary>
        public static void PlaceOnTerrain(GlideBody b, Heightfield terrain, double x, double z)
        {
            double y, nx, ny, nz;
            terrain.Sample(x, z, out y, out nx, out ny, out nz);
            b.Origin.X = x;
            b.Origin.Y = y;
            b.Origin.Z = z;
            b.Velocity.X = 0;
            b.Velocity.Y = 0;
            b.Velocity.Z = 0;
            b.OnGround = true;
            b.GroundNormal.X = nx;
            b.GroundNormal.Y = ny;
            b.GroundNormal.Z = nz;
            b.Boosting = false;
            b.Skiing = false;
            b.OutOfBounds = false;
            b.Jolted = false;
        }

        /// <summary>Scale the horizontal part of a velocity back to `limit` if it has grown past it.</summary>
        private static void CapHorizontal(Vec3 v, double limit)
        {
            double h = M.Hypot(v.X, v.Z);
            if (h > limit && h > 1e-9)
            {
                double k = limit / h;
                v.X *= k;
                v.Z *= k;
            }
        }

        /// <summary>Advance one body by one tick.</summary>
        public static void Move(GlideBody b, GlideInput cmd, double dt, GlideEnv env)
        {
            GlideTuning T = env.Tuning;
            Vec3 o = b.Origin;
            Vec3 v = b.Velocity;

            // Horizontal steering direction from the view yaw and movement keys.
            double sy = M.Sin(cmd.Yaw);
            double cy = M.Cos(cmd.Yaw);
            double wx = -sy * cmd.Forward + cy * cmd.Right;
            double wz = -cy * cmd.Forward - sy * cmd.Right;
            double wl = M.Hypot(wx, wz);
            double wish = M.Hypot(cmd.Forward, cmd.Right);
            if (wish > 1) wish = 1;
            if (wl > 1e-6)
            {
                wx /= wl;
                wz /= wl;
            }
            else
            {
                wish = 0;
            }

            // Past the edge of the play area nothing you do can take you further out:
            // only the part of your steering that points along the edge or back in counts.
            double r = M.Hypot(o.X, o.Z);
            b.OutOfBounds = r > env.PlayRadius;
            double ux = 0;
            double uz = 0;
            if (b.OutOfBounds)
            {
                ux = o.X / r;
                uz = o.Z / r;
                double outward = wx * ux + wz * uz;
                if (outward > 0 && wish > 0)
                {
                    wx -= ux * outward;
                    wz -= uz * outward;
                    double l = M.Hypot(wx, wz);
                    if (l > 1e-6)
                    {
                        wish *= l;
                        wx /= l;
                        wz /= l;
                    }
                    else
                    {
                        wish = 0;
                    }
                }
            }

            // --- booster and its energy tank ---
            bool boosting = cmd.Boost && b.Energy > (b.Boosting ? 0 : T.BoostMinEnergy);
            if (boosting)
            {
                b.Energy -= T.BoostDrain * dt;
                if (b.Energy < 0) b.Energy = 0;
                b.EnergyDelay = T.EnergyRegenDelay;
            }
            else if (cmd.Boost)
            {
                // Key held on an empty tank: nothing comes back until you let go, so the
                // booster can't sputter on and off as it refills.
            }
            else if (b.EnergyDelay > 0)
            {
                b.EnergyDelay -= dt;
            }
            else if (b.Energy < Consts.EnergyMax)
            {
                b.Energy += T.EnergyRegen * dt;
                if (b.Energy > Consts.EnergyMax) b.Energy = Consts.EnergyMax;
            }
            b.Boosting = boosting;

            // --- forces that act through the ground: friction, walking, ski steering ---
            bool wasGround = b.OnGround;
            bool jolted = b.Jolted;
            b.Jolted = false;
            b.Skiing = false;
            // Hover-walking on ground you can stand on: the hover holds you against the slope.
            bool holding = false;
            if (wasGround)
            {
                Vec3 n = b.GroundNormal;
                // Steering direction laid onto the slope.
                double tx = 0;
                double ty = 0;
                double tz = 0;
                if (wish > 0)
                {
                    double d = wx * n.X + wz * n.Z;
                    tx = wx - n.X * d;
                    ty = -n.Y * d;
                    tz = wz - n.Z * d;
                    double tl = M.Or(M.Hypot(tx, ty, tz), 1);
                    tx /= tl;
                    ty /= tl;
                    tz /= tl;
                }
                if (cmd.Ski)
                {
                    // Skiing: no friction at all.
                    b.Skiing = true;
                    if (wish > 0)
                    {
                        double sp = M.Hypot(v.X, v.Y, v.Z);
                        if (sp > 0.5)
                        {
                            double vx = v.X / sp;
                            double vy = v.Y / sp;
                            double vz = v.Z / sp;
                            // How much of the steering direction lies along our travel, and across it.
                            double along = tx * vx + ty * vy + tz * vz;
                            double lx = tx - vx * along;
                            double ly = ty - vy * along;
                            double lz = tz - vz * along;
                            double across = M.Hypot(lx, ly, lz);
                            if (across > 1e-4)
                            {
                                // Carve: swing the velocity towards where we are steering without
                                // changing its size, like an edge biting. The faster you go, the
                                // wider the arc.
                                double turn = (T.SkiTurn * across * wish * dt) / Math.Max(sp, T.SkiPushSpeed);
                                double want = M.Atan2(across, along);
                                if (turn > want) turn = want;
                                double c = M.Cos(turn);
                                double k = (M.Sin(turn) * sp) / across;
                                v.X = v.X * c + lx * k;
                                v.Y = v.Y * c + ly * k;
                                v.Z = v.Z * c + lz * k;
                            }
                            if (along < -0.2)
                            {
                                // Steering against the direction of travel: scrub speed.
                                double k = 1 - (T.SkiBrake * -along * wish * dt) / sp;
                                if (k < 0) k = 0;
                                v.X *= k;
                                v.Y *= k;
                                v.Z *= k;
                            }
                        }
                        // A push to get you moving: brisk on the flat or downhill, but fading
                        // to almost nothing against a slope, so climbing takes momentum or
                        // the booster. It stops helping once you are up to speed, so weaving
                        // from side to side is never a way to manufacture momentum.
                        if (sp < T.SkiPushSpeed)
                        {
                            double uphill = ty < 0.02 ? 0 : ty > 0.14 ? 1 : (ty - 0.02) / 0.12;
                            double accel = T.SkiStartAccel + (T.SkiAccel - T.SkiStartAccel) * uphill * uphill * (3 - 2 * uphill);
                            Push(v, tx, ty, tz, T.SkiPushSpeed * wish, accel, dt);
                        }
                    }
                }
                else if (n.Y >= Consts.MinWalkNormal)
                {
                    // Hover-walking: friction, which is also what stops you when you let go of ski.
                    holding = true;
                    double speed0 = M.Hypot(v.X, v.Y, v.Z);
                    if (speed0 > 0)
                    {
                        double control = speed0 < StopSpeed ? StopSpeed : speed0;
                        double k = speed0 - control * T.GroundFriction * dt;
                        if (k < 0) k = 0;
                        k /= speed0;
                        v.X *= k;
                        v.Y *= k;
                        v.Z *= k;
                    }
                    if (wish > 0) Push(v, tx, ty, tz, T.RunSpeed * wish, T.GroundAccel, dt);
                }
                else if (wish > 0)
                {
                    // Too steep to stand on: you slide, with only a little say in where.
                    double before = M.Hypot(v.X, v.Y, v.Z);
                    Push(v, tx, ty, tz, T.AirPushSpeed * wish, T.AirAccel, dt);
                    double after = M.Hypot(v.X, v.Y, v.Z);
                    double limit = Math.Max(before, T.AirPushSpeed);
                    if (after > limit)
                    {
                        double k = limit / after;
                        v.X *= k;
                        v.Y *= k;
                        v.Z *= k;
                    }
                }
            }
            else if (wish > 0)
            {
                if (!boosting)
                {
                    // Steering in the air turns you a little and can slow you, and gets
                    // you moving from a standstill, without adding to speed you already have.
                    double before = M.Hypot(v.X, v.Z);
                    double a = T.AirAccel * wish * dt;
                    v.X += wx * a;
                    v.Z += wz * a;
                    CapHorizontal(v, Math.Max(before, T.AirPushSpeed));
                }
                // Air strafing, as in Quake. You are pushed towards where you are
                // steering whenever you have next to no speed that way: nothing
                // happens steering along your travel, but steer across it while turning
                // the view the same way and the push keeps landing, so your path bends
                // round with the mouse, and picks up a little speed as it goes.
                Push(v, wx, 0, wz, T.AirStrafeSpeed * wish, T.AirStrafeAccel, dt);
            }

            // --- accelerations for the ballistic step ---
            double ax = 0;
            double ay = -T.Gravity;
            double az = 0;
            // A change of velocity that is not also a change of path this tick.
            double hx = 0;
            double hy = 0;
            double hz = 0;
            if (holding)
            {
                // The hover cancels the part of gravity that pulls along the slope, so
                // standing still on a hillside means staying put. Skiing is what lets
                // gravity in. (Gravity still presses the body onto the ground.)
                Vec3 n = b.GroundNormal;
                double g = T.Gravity;
                hx = -g * n.Y * n.X;
                hy = g * (1 - n.Y * n.Y);
                hz = -g * n.Y * n.Z;
            }
            if (boosting)
            {
                // Lift, fading out below the roof of the arena.
                double headroom = (env.Ceiling - o.Y) / CeilingFade;
                // Full lift close to the ground, where it carries you up a slope; less
                // and less the higher above it you are, until it cannot hold you up.
                double high = T.BoostHigh * T.Gravity;
                double lift = T.BoostUp;
                if (lift > high)
                {
                    double under = env.Terrain.Height(o.X, o.Z);
                    // (A deck is ground to whoever is standing on it.)
                    if (env.Solids != null) under = env.Solids.Under(o.X, o.Z, o.Y, under);
                    double up = (o.Y - under - T.BoostNear) / (T.BoostFar - T.BoostNear);
                    if (up > 0) lift = up >= 1 ? high : lift + (high - lift) * up;
                }
                ay += lift * (headroom >= 1 ? 1 : headroom > 0 ? headroom : 0);
                if (wish > 0)
                {
                    // Sideways thrust turns you and brakes you at any speed, and gets you
                    // moving when you are slow, but never takes you past the speed you
                    // already had: the booster is not an engine.
                    double lat = T.BoostLateral * wish * dt;
                    double nvx = v.X + wx * lat;
                    double nvz = v.Z + wz * lat;
                    double limit = Math.Max(M.Hypot(v.X, v.Z), T.BoostLateralMaxSpeed);
                    double h = M.Hypot(nvx, nvz);
                    if (h > limit)
                    {
                        nvx *= limit / h;
                        nvz *= limit / h;
                    }
                    ax += (nvx - v.X) / dt;
                    az += (nvz - v.Z) / dt;
                }
            }
            double speed = M.Hypot(v.X, v.Y, v.Z);
            if (speed > 1e-6)
            {
                double d = T.Drag * speed;
                ax -= v.X * d;
                ay -= v.Y * d;
                az -= v.Z * d;
            }

            // Soft wall around the play area.
            if (b.OutOfBounds)
            {
                double p = (r - env.PlayRadius) * BoundsSpring;
                if (p > BoundsMaxPush) p = BoundsMaxPush;
                ax -= ux * p;
                az -= uz * p;
                double outward = v.X * ux + v.Z * uz;
                if (outward > 0)
                {
                    double k = BoundsDamping * dt;
                    if (k > 1) k = 1;
                    v.X -= ux * outward * k;
                    v.Z -= uz * outward * k;
                }
            }

            // --- the ballistic step (exact for constant acceleration) ---
            double half = 0.5 * dt * dt;
            double px = o.X + v.X * dt + ax * half;
            double py = o.Y + v.Y * dt + ay * half;
            double pz = o.Z + v.Z * dt + az * half;
            ax += hx;
            ay += hy;
            az += hz;
            v.X += ax * dt;
            v.Y += ay * dt;
            v.Z += az * dt;

            // The roof: momentum can carry you a little past where the booster gives out, and no further.
            double roof = env.Ceiling + CeilingMargin;
            if (py > roof)
            {
                py = roof;
                if (v.Y > 0) v.Y = 0;
            }

            // ...and a hard stop a little way beyond the soft wall, for anything it could not turn.
            double hard = env.PlayRadius + BoundsHardMargin;
            double pr = M.Hypot(px, pz);
            if (pr > hard)
            {
                double bnx = px / pr;
                double bnz = pz / pr;
                px = bnx * hard;
                pz = bnz * hard;
                double outward = v.X * bnx + v.Z * bnz;
                if (outward > 0)
                {
                    v.X -= bnx * outward;
                    v.Z -= bnz * outward;
                }
            }

            double surfY, nx, ny, nz;
            // What is built on the ground: walls turn the body back, and tops are ground to stand on.
            Solids solids = env.Solids;
            double feet = o.Y > py ? o.Y : py;
            if (solids != null) solids.Walls(o, ref px, ref py, ref pz, v);
            env.Terrain.Sample(px, pz, out surfY, out nx, out ny, out nz);
            if (solids != null) solids.Floor(px, pz, feet, ref surfY, ref nx, ref ny, ref nz);
            o.X = px;
            o.Z = pz;
            if (py > surfY)
            {
                // Clear of the ground.
                o.Y = py;
                b.OnGround = false;
                return;
            }

            // In contact: sit on the surface and take out the velocity going into it.
            o.Y = surfY;
            double vn = v.X * nx + v.Y * ny + v.Z * nz;
            if (vn < 0)
            {
                v.X -= nx * vn;
                v.Y -= ny * vn;
                v.Z -= nz * vn;
                if (wasGround && !jolted)
                {
                    // Sliding. Part of `vn` is just this tick's gravity pressing into the
                    // slope, which the ground rightly cancels. The rest is there because
                    // the surface curved under us since the last tick (up into our path in
                    // a dip, away from it over a rise). A frictionless surface turns that
                    // momentum; it does not absorb it. So give that part back as speed.
                    double turned = vn - (ax * nx + ay * ny + az * nz) * dt;
                    double along2 = v.X * v.X + v.Y * v.Y + v.Z * v.Z;
                    if (along2 > 1e-8 && turned * turned < MaxRedirectRatio * MaxRedirectRatio * along2)
                    {
                        double k = Math.Sqrt(1 + (turned * turned) / along2);
                        v.X *= k;
                        v.Y *= k;
                        v.Z *= k;
                    }
                }
                else if (!wasGround && env.Events != null)
                {
                    // Touchdown: whatever was aimed into the ground is gone. Landing on a
                    // slope that matches your path is how you keep your speed.
                    {
                        GameEvent ev = env.Events.Emit(EventType.Land);
                        ev.Speed = -vn;
                    }
                }
            }
            b.OnGround = true;
            b.GroundNormal.X = nx;
            b.GroundNormal.Y = ny;
            b.GroundNormal.Z = nz;
        }
    }
}
