// Heightfield terrain.
//
// A square grid of heights, read back through bicubic (Catmull-Rom)
// interpolation so the surface and its slope are continuous everywhere. That
// matters for skiing: a faceted surface would bleed a little speed at every
// crease. Rendering uses the same grid, so what you see is what you ride.
//
// The ground can also give way from the outside in (battle royale): beyond
// `CollapseRadius` of the centre it has sunk, a little just past the edge and
// by the full `CollapseDepth` a short way further out. Everything here that
// answers a question about the surface answers it for the surface as it now
// is, and the renderer applies the same formula to the same numbers.
//
// Nothing in here keeps anything between calls, so one heightfield can be
// read from several matches at once.

using System;

namespace Pit.Sim
{
    public sealed class SurfaceSample
    {
        /// <summary>Height of the surface.</summary>
        public double Y;
        /// <summary>Unit normal of the surface.</summary>
        public double Nx;
        public double Ny = 1;
        public double Nz;
    }

    public sealed class Heightfield
    {
        /// <summary>
        /// The shape of the drop at the edge of collapsed ground. Wide enough that the coarser
        /// levels of the ground mesh, far from the camera, can still follow it without gaps.
        /// </summary>
        public const double DefaultCollapseWidth = 120;
        public const double DefaultCollapseDepth = 300;

        /// <summary>Cells per side; there are (Cells + 1)^2 height samples.</summary>
        public readonly int Cells;
        /// <summary>Metres per cell.</summary>
        public readonly double CellSize;
        /// <summary>World coordinate of sample (0, 0); the field is centred on the origin.</summary>
        public readonly double Origin;
        public readonly float[] Heights;
        public readonly double MinY;
        public readonly double MaxY;
        /// <summary>The ground further than this from the centre has fallen away (infinity: none has).</summary>
        public double CollapseRadius = double.PositiveInfinity;
        /// <summary>How far beyond that edge the ground takes to reach its full drop, and how deep that is.</summary>
        public double CollapseWidth = DefaultCollapseWidth;
        public double CollapseDepth = DefaultCollapseDepth;
        private readonly int stride;

        public Heightfield(int cells, double cellSize, float[] heights)
        {
            if (heights.Length != (cells + 1) * (cells + 1)) throw new ArgumentException("heightfield size mismatch");
            Cells = cells;
            CellSize = cellSize;
            Origin = (-cells * cellSize) / 2;
            Heights = heights;
            stride = cells + 1;
            double lo = double.PositiveInfinity;
            double hi = double.NegativeInfinity;
            for (int i = 0; i < heights.Length; i++)
            {
                double h = heights[i];
                if (h < lo) lo = h;
                if (h > hi) hi = h;
            }
            MinY = lo;
            MaxY = hi;
        }

        /// <summary>Half the side length: the field spans [-Extent, Extent] on X and Z.</summary>
        public double Extent
        {
            get { return -Origin; }
        }

        /// <summary>Raw grid sample, clamped at the edges.</summary>
        public double At(int i, int j)
        {
            int n = Cells;
            int ci = i < 0 ? 0 : i > n ? n : i;
            int cj = j < 0 ? 0 : j > n ? n : j;
            return Heights[cj * stride + ci];
        }

        /// <summary>How far the ground at a world position has sunk from where it was built.</summary>
        public double Sunk(double x, double z)
        {
            double R = CollapseRadius;
            double r2 = x * x + z * z;
            if (r2 <= R * R) return 0;
            double k = (Math.Sqrt(r2) - R) / CollapseWidth;
            return k >= 1 ? CollapseDepth : CollapseDepth * k * k * (3 - 2 * k);
        }

        /// <summary>Height of the surface at a world position.</summary>
        public double Height(double x, double z)
        {
            double h = Built(x, z);
            return double.IsPositiveInfinity(CollapseRadius) ? h : h - Sunk(x, z);
        }

        /// <summary>Height of the surface as it was built, whatever has happened to it since.</summary>
        public double Built(double x, double z)
        {
            double gx = (x - Origin) / CellSize;
            double gz = (z - Origin) / CellSize;
            double fi = Math.Floor(gx);
            double fj = Math.Floor(gz);
            int i = (int)fi;
            int j = (int)fj;
            double tx = gx - fi;
            double tz = gz - fj;
            // Catmull-Rom weights along X and Z.
            double tx2 = tx * tx;
            double tx3 = tx2 * tx;
            double ax = -0.5 * tx3 + tx2 - 0.5 * tx;
            double bx = 1.5 * tx3 - 2.5 * tx2 + 1;
            double cx = -1.5 * tx3 + 2 * tx2 + 0.5 * tx;
            double dx = 0.5 * tx3 - 0.5 * tx2;
            double tz2 = tz * tz;
            double tz3 = tz2 * tz;
            double az = -0.5 * tz3 + tz2 - 0.5 * tz;
            double bz = 1.5 * tz3 - 2.5 * tz2 + 1;
            double cz = -1.5 * tz3 + 2 * tz2 + 0.5 * tz;
            double dz = 0.5 * tz3 - 0.5 * tz2;

            int n = Cells;
            if (i >= 1 && j >= 1 && i < n - 1 && j < n - 1)
            {
                // Interior: read the 4x4 neighbourhood directly.
                float[] h = Heights;
                int s = stride;
                int k = (j - 1) * s + i - 1;
                double r0 = ax * h[k] + bx * h[k + 1] + cx * h[k + 2] + dx * h[k + 3];
                k += s;
                double r1 = ax * h[k] + bx * h[k + 1] + cx * h[k + 2] + dx * h[k + 3];
                k += s;
                double r2 = ax * h[k] + bx * h[k + 1] + cx * h[k + 2] + dx * h[k + 3];
                k += s;
                double r3 = ax * h[k] + bx * h[k + 1] + cx * h[k + 2] + dx * h[k + 3];
                return az * r0 + bz * r1 + cz * r2 + dz * r3;
            }
            double sum = 0;
            for (int m = 0; m < 4; m++)
            {
                int jj = j - 1 + m;
                double row = ax * At(i - 1, jj) + bx * At(i, jj) + cx * At(i + 1, jj) + dx * At(i + 2, jj);
                sum += (m == 0 ? az : m == 1 ? bz : m == 2 ? cz : dz) * row;
            }
            return sum;
        }

        /// <summary>Height and unit normal at a world position.</summary>
        public SurfaceSample Sample(double x, double z, SurfaceSample s)
        {
            Sample(x, z, out s.Y, out s.Nx, out s.Ny, out s.Nz);
            return s;
        }

        /// <summary>Height and unit normal at a world position.</summary>
        public void Sample(double x, double z, out double y, out double nx, out double ny, out double nz)
        {
            double inv = 1 / CellSize;
            double gx = (x - Origin) * inv;
            double gz = (z - Origin) * inv;
            double fi = Math.Floor(gx);
            double fj = Math.Floor(gz);
            int i = (int)fi;
            int j = (int)fj;
            double tx = gx - fi;
            double tz = gz - fj;
            double tx2 = tx * tx;
            double tx3 = tx2 * tx;
            double tz2 = tz * tz;
            double tz3 = tz2 * tz;
            // Catmull-Rom weights and their derivatives, along X then Z.
            double x0 = -0.5 * tx3 + tx2 - 0.5 * tx;
            double x1 = 1.5 * tx3 - 2.5 * tx2 + 1;
            double x2 = -1.5 * tx3 + 2 * tx2 + 0.5 * tx;
            double x3 = 0.5 * tx3 - 0.5 * tx2;
            double dx0 = -1.5 * tx2 + 2 * tx - 0.5;
            double dx1 = 4.5 * tx2 - 5 * tx;
            double dx2 = -4.5 * tx2 + 4 * tx + 0.5;
            double dx3 = 1.5 * tx2 - tx;
            double z0 = -0.5 * tz3 + tz2 - 0.5 * tz;
            double z1 = 1.5 * tz3 - 2.5 * tz2 + 1;
            double z2 = -1.5 * tz3 + 2 * tz2 + 0.5 * tz;
            double z3 = 0.5 * tz3 - 0.5 * tz2;
            double dz0 = -1.5 * tz2 + 2 * tz - 0.5;
            double dz1 = 4.5 * tz2 - 5 * tz;
            double dz2 = -4.5 * tz2 + 4 * tz + 0.5;
            double dz3 = 1.5 * tz2 - tz;

            double h = 0;
            double hx = 0;
            double hz = 0;
            for (int m = 0; m < 4; m++)
            {
                int jj = j - 1 + m;
                double h0 = At(i - 1, jj);
                double h1 = At(i, jj);
                double h2 = At(i + 1, jj);
                double h3 = At(i + 2, jj);
                double row = x0 * h0 + x1 * h1 + x2 * h2 + x3 * h3;
                double drow = dx0 * h0 + dx1 * h1 + dx2 * h2 + dx3 * h3;
                double wz = m == 0 ? z0 : m == 1 ? z1 : m == 2 ? z2 : z3;
                double dwz = m == 0 ? dz0 : m == 1 ? dz1 : m == 2 ? dz2 : dz3;
                h += wz * row;
                hx += wz * drow;
                hz += dwz * row;
            }
            hx *= inv;
            hz *= inv;
            double R = CollapseRadius;
            double r2 = x * x + z * z;
            if (r2 > R * R)
            {
                // Past the edge: lower, and (on the way down) tilted outwards.
                double r = Math.Sqrt(r2);
                double k = (r - R) / CollapseWidth;
                if (k >= 1)
                {
                    h -= CollapseDepth;
                }
                else
                {
                    h -= CollapseDepth * k * k * (3 - 2 * k);
                    double slope = (CollapseDepth * 6 * k * (1 - k)) / (CollapseWidth * r);
                    hx -= slope * x;
                    hz -= slope * z;
                }
            }
            // Normal of y = h(x, z) is (-dh/dx, 1, -dh/dz), normalised.
            double l = 1 / Math.Sqrt(hx * hx + 1 + hz * hz);
            y = h;
            nx = -hx * l;
            ny = l;
            nz = -hz * l;
        }

        /// <summary>
        /// Sweep a point (or, approximately, a sphere of the given radius) along a segment and
        /// report where it first meets the ground.
        /// </summary>
        public Trace TraceRay(Trace tr, Vec3 start, Vec3 end, double radius = 0)
        {
            double f = FirstContact(tr, start, end, radius);
            tr.Fraction = f;
            tr.EndPos.X = start.X + (end.X - start.X) * f;
            tr.EndPos.Y = start.Y + (end.Y - start.Y) * f;
            tr.EndPos.Z = start.Z + (end.Z - start.Z) * f;
            return tr;
        }

        /// <summary>Fraction of the segment travelled before touching the ground (1 for a clear run). Fills in the normal.</summary>
        private double FirstContact(Trace tr, Vec3 start, Vec3 end, double radius)
        {
            tr.StartSolid = false;
            tr.Normal.X = 0;
            tr.Normal.Y = 0;
            tr.Normal.Z = 0;
            double sx = start.X;
            double sy = start.Y - radius;
            double sz = start.Z;
            double ex = end.X;
            double ey = end.Y - radius;
            double ez = end.Z;
            // Entirely above the highest point of the terrain: cannot hit.
            if (sy > MaxY && ey > MaxY) return 1;

            double dx = ex - sx;
            double dy = ey - sy;
            double dz = ez - sz;
            double d0 = sy - Height(sx, sz);
            double y, nx, ny, nz;
            if (d0 <= 0)
            {
                // Started at or under the surface.
                Sample(sx, sz, out y, out nx, out ny, out nz);
                tr.StartSolid = d0 < -0.01;
                tr.Normal.X = nx;
                tr.Normal.Y = ny;
                tr.Normal.Z = nz;
                return 0;
            }
            // Step no further than half a cell across the ground so no hill is skipped.
            int steps = (int)Math.Max(1, Math.Ceiling(M.Hypot(dx, dz) / (CellSize * 0.5)));
            double prevT = 0;
            for (int s = 1; s <= steps; s++)
            {
                double t = (double)s / steps;
                if (sy + dy * t - Height(sx + dx * t, sz + dz * t) <= 0)
                {
                    // Crossed the surface between prevT and t: bisect for the crossing.
                    double lo = prevT;
                    double hi = t;
                    for (int k = 0; k < 10; k++)
                    {
                        double mid = (lo + hi) * 0.5;
                        if (sy + dy * mid - Height(sx + dx * mid, sz + dz * mid) > 0) lo = mid;
                        else hi = mid;
                    }
                    Sample(sx + dx * lo, sz + dz * lo, out y, out nx, out ny, out nz);
                    tr.Normal.X = nx;
                    tr.Normal.Y = ny;
                    tr.Normal.Z = nz;
                    return lo;
                }
                prevT = t;
            }
            return 1;
        }

        /// <summary>Does the segment pass under the surface anywhere?</summary>
        public bool RayBlocked(double sx, double sy, double sz, double ex, double ey, double ez)
        {
            if (sy > MaxY && ey > MaxY) return false;
            double dx = ex - sx;
            double dy = ey - sy;
            double dz = ez - sz;
            int steps = (int)Math.Max(1, Math.Ceiling(M.Hypot(dx, dz) / (CellSize * 0.5)));
            // The end points themselves are allowed to rest on the surface.
            for (int s = 1; s < steps; s++)
            {
                double t = (double)s / steps;
                if (sy + dy * t < Height(sx + dx * t, sz + dz * t)) return true;
            }
            return false;
        }
    }

    /// <summary>Deterministic noise for building terrain.</summary>
    public static class Noise
    {
        /// <summary>Integer lattice hash to [0, 1). Pure arithmetic, so it gives the same field on any machine.</summary>
        private static double Hash2(int ix, int iz, int seed)
        {
            unchecked
            {
                uint h = ((uint)ix * 0x27d4eb2du) ^ ((uint)iz * 0x165667b1u) ^ ((uint)seed * 0x9e3779b1u);
                h = (h ^ (h >> 15)) * 0x85ebca6bu;
                h = (h ^ (h >> 13)) * 0xc2b2ae35u;
                return (h ^ (h >> 16)) / 4294967296.0;
            }
        }

        /// <summary>Smooth value noise in [0, 1].</summary>
        public static double Noise2(double x, double z, int seed)
        {
            double fix = Math.Floor(x);
            double fiz = Math.Floor(z);
            int ix = (int)fix;
            int iz = (int)fiz;
            double fx = x - fix;
            double fz = z - fiz;
            // Quintic fade: continuous second derivative, so no visible lattice creases.
            double ux = fx * fx * fx * (fx * (fx * 6 - 15) + 10);
            double uz = fz * fz * fz * (fz * (fz * 6 - 15) + 10);
            double a = Hash2(ix, iz, seed);
            double b = Hash2(ix + 1, iz, seed);
            double c = Hash2(ix, iz + 1, seed);
            double d = Hash2(ix + 1, iz + 1, seed);
            return a + (b - a) * ux + (c - a) * uz + (a - b - c + d) * ux * uz;
        }

        /// <summary>Fractal noise in roughly [0, 1].</summary>
        public static double Fbm2(double x, double z, int seed, int octaves)
        {
            double sum = 0;
            double amp = 0.5;
            double total = 0;
            double fx = x;
            double fz = z;
            for (int o = 0; o < octaves; o++)
            {
                sum += Noise2(fx, fz, seed + o * 101) * amp;
                total += amp;
                amp *= 0.5;
                // Rotate each octave so their lattices don't line up.
                double rx = fx * 1.6 - fz * 1.2;
                fz = fx * 1.2 + fz * 1.6;
                fx = rx;
            }
            return sum / total;
        }
    }
}
