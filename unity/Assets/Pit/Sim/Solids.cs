// Things built on the ground: towers, decks, walls, ramps. Everything is made of blocks, and a block
// is a box standing upright, turned any way round, whose top may slope from one end to the other
// (a ramp). A map with none has no Solids at all, and nothing here is ever asked.
//
// What a block is to a body depends on where the body is:
//
//   a floor    if its top is at the body's feet or below, or no more than a step above them: the
//              body stands, walks and skis on it exactly as it does on the sand;
//   a wall     if its top is higher than that and the body is not clear underneath it: the body is
//              put back outside, and loses whatever speed it had into it;
//   a ceiling  if the body came up into it from underneath: it goes no higher.
//
// A body is a point at its feet (see Glide.cs); for walls and ceilings it is as wide and as tall
// as BodyRadius and BodyHeight say, whoever it is. Shots are points: they stop where they meet a
// block, and nothing is seen or hurt through one.
//
// (The web version has no such thing. A world with no Solids is that version's world.)

using System;
using System.Collections.Generic;

namespace Pit.Sim
{
    public sealed class Block
    {
        /// <summary>The middle of it, on the ground plan.</summary>
        public double X, Z;
        /// <summary>Half its size along its own two level axes.</summary>
        public double HalfX, HalfZ;
        public double Bottom, Top;
        /// <summary>How far it is turned about the upright (radians).</summary>
        public double Yaw;
        /// <summary>A ramp: how much lower its top is at its -z end than at its +z end (where it is at Top). 0 for a box.</summary>
        public double Rise;
        /// <summary>What it is made of, for whoever draws it: see Solids.Stone and the rest.</summary>
        public int Kind;

        internal double Cos = 1, Sin;
        internal double MinX, MaxX, MinZ, MaxZ;

        /// <summary>How high its top is, this far along its own z axis.</summary>
        public double TopAt(double lz)
        {
            if (Rise == 0) return Top;
            double k = lz < -HalfZ ? -HalfZ : lz > HalfZ ? HalfZ : lz;
            return Top - Rise * (HalfZ - k) / (2 * HalfZ);
        }

        /// <summary>A point of the world, in its own frame.</summary>
        public void ToLocal(double x, double z, out double lx, out double lz)
        {
            double dx = x - X;
            double dz = z - Z;
            lx = dx * Cos - dz * Sin;
            lz = dx * Sin + dz * Cos;
        }

        /// <summary>...and back.</summary>
        public void ToWorld(double lx, double lz, out double x, out double z)
        {
            x = X + lx * Cos + lz * Sin;
            z = Z - lx * Sin + lz * Cos;
        }
    }

    public sealed class Solids
    {
        // What a block is made of.
        public const int Stone = 0;
        /// <summary>Darker, smoother: floors, decks, lintels.</summary>
        public const int Slab = 1;
        /// <summary>Trim in a team's colour: add the team's number (0 or 1).</summary>
        public const int Trim = 2;
        /// <summary>The floor of a place to hold: nobody's colour.</summary>
        public const int Mark = 4;
        /// <summary>A wall a Gorb built: add the team's number. (Drawn with what the Gorbs build, not with the map.)</summary>
        public const int GorbWall = 8;

        /// <summary>A floor this far above a body's feet is stepped up onto; anything higher is a wall.</summary>
        public const double StepUp = 1.2;
        /// <summary>How wide and how tall a body is, to a wall or a ceiling.</summary>
        public const double BodyRadius = 1.1;
        public const double BodyHeight = 3.7;

        public readonly List<Block> Blocks = new List<Block>();

        /// <summary>
        /// A block with its middle over (x, z), from `bottom` up to `top`, `halfX` by `halfZ` each
        /// way, turned by `yaw`. With a `rise` it is a ramp, that much lower at its -z end.
        /// </summary>
        public Block Add(double x, double z, double halfX, double halfZ, double bottom, double top, double yaw = 0, double rise = 0, int kind = Stone)
        {
            var b = new Block { X = x, Z = z, HalfX = halfX, HalfZ = halfZ, Bottom = bottom, Top = top, Yaw = yaw, Rise = rise, Kind = kind };
            b.Cos = Math.Cos(yaw);
            b.Sin = Math.Sin(yaw);
            double ex = Math.Abs(b.Cos) * halfX + Math.Abs(b.Sin) * halfZ;
            double ez = Math.Abs(b.Sin) * halfX + Math.Abs(b.Cos) * halfZ;
            b.MinX = x - ex;
            b.MaxX = x + ex;
            b.MinZ = z - ez;
            b.MaxZ = z + ez;
            Blocks.Add(b);
            return b;
        }

        /// <summary>Another, with the same blocks: for a match that will build more of its own, and must not add them to the map's.</summary>
        public Solids Copy()
        {
            var s = new Solids();
            s.Blocks.AddRange(Blocks);
            return s;
        }

        // --- bodies ------------------------------------------------------------------------------

        /// <summary>
        /// What there is to stand on at (x, z) for a body whose feet are at `feet`: if a block's top
        /// is higher than the ground given (and no more than a step above the feet), the answer is
        /// that top, and its slope.
        /// </summary>
        public void Floor(double x, double z, double feet, ref double y, ref double nx, ref double ny, ref double nz)
        {
            List<Block> blocks = Blocks;
            for (int i = 0; i < blocks.Count; i++)
            {
                Block b = blocks[i];
                if (x < b.MinX || x > b.MaxX || z < b.MinZ || z > b.MaxZ) continue;
                double lx, lz;
                b.ToLocal(x, z, out lx, out lz);
                if (lx < -b.HalfX || lx > b.HalfX || lz < -b.HalfZ || lz > b.HalfZ) continue;
                double top = b.TopAt(lz);
                if (top > feet + StepUp || top <= y) continue;
                y = top;
                if (b.Rise == 0)
                {
                    nx = 0;
                    ny = 1;
                    nz = 0;
                }
                else
                {
                    // The top climbs along its own z: it leans back the other way.
                    double slope = b.Rise / (2 * b.HalfZ);
                    double l = 1 / Math.Sqrt(1 + slope * slope);
                    nx = -slope * b.Sin * l;
                    ny = l;
                    nz = -slope * b.Cos * l;
                }
            }
        }

        /// <summary>How high whatever is under a body's feet is: the ground given, or a block's top.</summary>
        public double Under(double x, double z, double feet, double ground)
        {
            double y = ground, nx = 0, ny = 1, nz = 0;
            Floor(x, z, feet, ref y, ref nx, ref ny, ref nz);
            return y;
        }

        /// <summary>
        /// A body that was at `from` is about to be at (px, py, pz), going at `v`: keep it out of
        /// every wall, and under every ceiling.
        /// </summary>
        public void Walls(Vec3 from, ref double px, ref double py, ref double pz, Vec3 v)
        {
            List<Block> blocks = Blocks;
            const double r = BodyRadius;
            // (Twice: being put out of one wall can put it into the one beside it.)
            for (int pass = 0; pass < 2; pass++)
            {
                bool moved = false;
                double feet = Math.Max(from.Y, py);
                for (int i = 0; i < blocks.Count; i++)
                {
                    Block b = blocks[i];
                    if (px < b.MinX - r || px > b.MaxX + r || pz < b.MinZ - r || pz > b.MaxZ + r) continue;
                    if (py + BodyHeight <= b.Bottom) continue;
                    double lx, lz;
                    b.ToLocal(px, pz, out lx, out lz);
                    double ex = b.HalfX + r;
                    double ez = b.HalfZ + r;
                    double ax = lx < 0 ? -lx : lx;
                    double az = lz < 0 ? -lz : lz;
                    if (ax >= ex || az >= ez) continue;
                    // Something to stand on is no wall.
                    if (b.TopAt(lz) <= feet + StepUp) continue;
                    if (from.Y + BodyHeight <= b.Bottom + 0.01)
                    {
                        // Up into it from underneath.
                        py = b.Bottom - BodyHeight;
                        if (v.Y > 0) v.Y = 0;
                        continue;
                    }
                    // Out by whichever side is nearest.
                    double nlx = 0;
                    double nlz = 0;
                    if (ex - ax < ez - az)
                    {
                        nlx = lx >= 0 ? 1 : -1;
                        lx = nlx * ex;
                    }
                    else
                    {
                        nlz = lz >= 0 ? 1 : -1;
                        lz = nlz * ez;
                    }
                    b.ToWorld(lx, lz, out px, out pz);
                    double wx = nlx * b.Cos + nlz * b.Sin;
                    double wz = -nlx * b.Sin + nlz * b.Cos;
                    double vn = v.X * wx + v.Z * wz;
                    if (vn < 0)
                    {
                        v.X -= wx * vn;
                        v.Z -= wz * vn;
                    }
                    moved = true;
                }
                if (!moved) break;
            }
        }

        // --- shots and sight ---------------------------------------------------------------------

        /// <summary>
        /// How far along the line from s to e a point first meets a block (0...1), or 1 if it never
        /// does. `n` is left pointing out of what it met. With `grow`, every block is taken to be
        /// that much bigger all round its sides: where the middle of something that wide can go.
        /// </summary>
        public double Trace(double sx, double sy, double sz, double ex, double ey, double ez, Vec3 n, double grow = 0)
        {
            List<Block> blocks = Blocks;
            double best = 1;
            double minX = sx < ex ? sx : ex, maxX = sx < ex ? ex : sx;
            double minY = sy < ey ? sy : ey, maxY = sy < ey ? ey : sy;
            double minZ = sz < ez ? sz : ez, maxZ = sz < ez ? ez : sz;
            for (int i = 0; i < blocks.Count; i++)
            {
                Block b = blocks[i];
                if (maxX < b.MinX - grow || minX > b.MaxX + grow || maxZ < b.MinZ - grow || minZ > b.MaxZ + grow || maxY < b.Bottom || minY > b.Top) continue;
                double ax, az, bx, bz;
                b.ToLocal(sx, sz, out ax, out az);
                b.ToLocal(ex, ez, out bx, out bz);
                double enter = double.NegativeInfinity;
                double exit = double.PositiveInfinity;
                // Which side it came in by: 0 and 1 its own x, 2 and 3 the upright, 4 and 5 its own z, 6 the slope.
                int side = -1;
                if (!Faces(ax, bx - ax, b.HalfX + grow, 0, ref enter, ref exit, ref side)) continue;
                if (!Faces(az, bz - az, b.HalfZ + grow, 4, ref enter, ref exit, ref side)) continue;
                double mid = (b.Bottom + b.Top) / 2;
                if (!Faces(sy - mid, ey - sy, (b.Top - b.Bottom) / 2, 2, ref enter, ref exit, ref side)) continue;
                double slope = 0;
                if (b.Rise != 0)
                {
                    // Under the sloping top: y - slope * z no more than what it is on the slope.
                    slope = b.Rise / (2 * b.HalfZ);
                    double level = b.Top - b.Rise / 2;
                    double f0 = sy - slope * az - level;
                    double f1 = ey - slope * bz - level;
                    if (f0 > 0 && f1 > 0) continue;
                    if (f0 > 0)
                    {
                        double t = f0 / (f0 - f1);
                        if (t > enter)
                        {
                            enter = t;
                            side = 6;
                        }
                    }
                    else if (f1 > 0)
                    {
                        double t = f0 / (f0 - f1);
                        if (t < exit) exit = t;
                    }
                }
                if (enter > exit || exit < 0 || enter >= best) continue;
                if (enter < 0)
                {
                    // It started inside: it goes nowhere.
                    best = 0;
                    if (n != null)
                    {
                        n.Set(sx - ex, sy - ey, sz - ez);
                        if (V.Normalize(n, n) == 0) n.Set(0, 1, 0);
                    }
                    continue;
                }
                best = enter;
                if (n == null) continue;
                double lx = 0, ly = 0, lz = 0;
                switch (side)
                {
                    case 0: lx = -1; break;
                    case 1: lx = 1; break;
                    case 2: ly = -1; break;
                    case 3: ly = 1; break;
                    case 4: lz = -1; break;
                    case 5: lz = 1; break;
                    default:
                    {
                        double l = 1 / Math.Sqrt(1 + slope * slope);
                        ly = l;
                        lz = -slope * l;
                        break;
                    }
                }
                n.Set(lx * b.Cos + lz * b.Sin, ly, -lx * b.Sin + lz * b.Cos);
            }
            return best;
        }

        /// <summary>
        /// One pair of a box's faces, `half` either side of 0 along one axis, against a line that
        /// starts at `from` and covers `step` on that axis. False if the line misses the box for
        /// certain. `first` is the number of the face on the low side.
        /// </summary>
        private static bool Faces(double from, double step, double half, int first, ref double enter, ref double exit, ref int side)
        {
            if (step > -1e-12 && step < 1e-12) return from >= -half && from <= half;
            double a = (-half - from) / step;
            double c = (half - from) / step;
            int low = first;
            if (a > c)
            {
                double t = a;
                a = c;
                c = t;
                low = first + 1;
            }
            if (a > enter)
            {
                enter = a;
                side = low;
            }
            if (c < exit) exit = c;
            return enter <= exit;
        }

        /// <summary>Is there a block between these two points?</summary>
        public bool Blocked(double sx, double sy, double sz, double ex, double ey, double ez, double grow = 0)
        {
            return Trace(sx, sy, sz, ex, ey, ez, null, grow) < 1;
        }

        /// <summary>The top of the highest block over (x, z), or `ground` if there is none: where something dropped there comes to rest.</summary>
        public double Roof(double x, double z, double ground)
        {
            double y = ground, nx = 0, ny = 1, nz = 0;
            Floor(x, z, double.PositiveInfinity, ref y, ref nx, ref ny, ref nz);
            return y;
        }
    }
}
