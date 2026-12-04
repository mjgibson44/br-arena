// The shape of the ground mesh, and the light baked onto it.
//
// Built for frame rate. The ground is ONE mesh: a set of square rings centred on the camera, each
// twice as coarse as the one inside it, whose vertices read their heights from a texture as they
// are drawn. It moves with the camera in steps of the coarsest ring's spacing, so every vertex
// always lands on the same height samples: nothing swims, and the finest ring is the simulation's
// own grid. That makes all the ground, out to the horizon, two draw calls.
//
// Lighting (low sun with soft shadows, sky light, beacon glow) is baked at load into one texture
// laid over the whole map.
//
// Nothing here knows about the graphics card: this makes the numbers, and whatever draws them
// (Unity's side of things) hands them over.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Pit.Sim;

namespace Pit.App
{
    /// <summary>Horizon colours for the dusk look, shared with the sky so haze and sky meet seamlessly.</summary>
    public static class Dusk
    {
        public static readonly Rgb3 HorizonWarm = new Rgb3(0.99, 0.56, 0.33);
        public static readonly Rgb3 HorizonCool = new Rgb3(0.47, 0.36, 0.56);
        public static readonly Rgb3 Mid = new Rgb3(0.24, 0.2, 0.44);
        public static readonly Rgb3 Zenith = new Rgb3(0.045, 0.06, 0.17);
    }

    /// <summary>
    /// The ground mesh: square rings about the origin, the first a full grid of `cell`-sized squares
    /// and each one after it twice as coarse with the middle left out, where the finer ring is. Where
    /// two rings meet, the finer one has twice as many vertices along the join, so the surfaces can part
    /// by a little; a skirt hanging from each side of every join fills the gap.
    /// </summary>
    public sealed class GroundMesh
    {
        /// <summary>In place of a radius: nothing has collapsed.</summary>
        public const double NoCollapse = 1e9;

        /// <summary>Cells along one side of each ring of the ground mesh, and how many rings there are.</summary>
        private const int RingCells = 128;
        private const int RingLevels = 5;
        /// <summary>
        /// The ground mesh is cut like a cake into this many wedges about its centre, so that only the ones
        /// in front of the camera need drawing. Everything within CoreRadius of the centre is always
        /// drawn, because the camera is somewhere in there and can see the ground around it in any direction.
        /// </summary>
        public const int Wedges = 16;
        private const double CoreRadius = 160.0;

        /// <summary>
        /// x, y, z for each vertex: its offset from the mesh's centre in x and z, and in y how far a
        /// skirt vertex hangs below the surface.
        /// </summary>
        public readonly float[] Positions;
        /// <summary>Triangles that are always drawn.</summary>
        public readonly int[] Core;
        /// <summary>
        /// Every wedge twice, one lap after another: any run of neighbouring wedges, including one that
        /// wraps past the last, is then one unbroken stretch of the list and so one draw call.
        /// </summary>
        public readonly int[] Arc;
        /// <summary>Where each wedge's triangles start in `Arc`.</summary>
        public readonly int[] Starts;
        /// <summary>The mesh is re-centred on the camera in steps of this many metres.</summary>
        public readonly double Snap;

        /// <summary>Which wedge of the ground mesh the point (x, z) from its centre belongs to, or -1 for the core.</summary>
        private static int WedgeOf(double x, double z)
        {
            if (x * x + z * z < CoreRadius * CoreRadius) return -1;
            double turn = Math.Atan2(z, x) / (Math.PI * 2);
            return (int)Math.Floor((turn - Math.Floor(turn)) * Wedges) % Wedges;
        }

        public GroundMesh(double cellSize)
        {
            const int cells = RingCells;
            const int half = cells / 2;
            const int quarter = cells / 4;
            Snap = cellSize * Math.Pow(2, RingLevels - 1);
            var positions = new List<float>(400000);
            var core = new List<int>(200000);
            var wedges = new List<int>[Wedges];
            for (int i = 0; i < Wedges; i++) wedges[i] = new List<int>(60000);
            var ids = new int[(cells + 1) * (cells + 1)];

            for (int level = 0; level < RingLevels; level++)
            {
                double s = cellSize * Math.Pow(2, level);
                for (int i = 0; i < ids.Length; i++) ids[i] = -1;

                for (int j = -half; j < half; j++)
                {
                    for (int i = -half; i < half; i++)
                    {
                        // (The hole in the middle, where the finer ring is.)
                        if (level > 0 && i >= -quarter && i < quarter && j >= -quarter && j < quarter) continue;
                        int a = Vertex(positions, ids, i, j, s);
                        int b = Vertex(positions, ids, i + 1, j, s);
                        int c = Vertex(positions, ids, i, j + 1, s);
                        int d = Vertex(positions, ids, i + 1, j + 1, s);
                        Triangle(positions, core, wedges, a, c, b);
                        Triangle(positions, core, wedges, b, c, d);
                    }
                }
                // Outer edge: this ring is the finer side of the join with the next one out.
                for (int k = -half; k < half; k++)
                {
                    Skirt(positions, ids, core, wedges, k, -half, k + 1, -half, s * 2, s);
                    Skirt(positions, ids, core, wedges, k, half, k + 1, half, s * 2, s);
                    Skirt(positions, ids, core, wedges, -half, k, -half, k + 1, s * 2, s);
                    Skirt(positions, ids, core, wedges, half, k, half, k + 1, s * 2, s);
                }
                // Inner edge: the coarser side of the join with the ring inside.
                if (level > 0)
                {
                    for (int k = -quarter; k < quarter; k++)
                    {
                        Skirt(positions, ids, core, wedges, k, -quarter, k + 1, -quarter, s, s);
                        Skirt(positions, ids, core, wedges, k, quarter, k + 1, quarter, s, s);
                        Skirt(positions, ids, core, wedges, -quarter, k, -quarter, k + 1, s, s);
                        Skirt(positions, ids, core, wedges, quarter, k, quarter, k + 1, s, s);
                    }
                }
            }

            var list = new List<int>(core.Count * 4);
            var starts = new List<int>(Wedges * 2 + 1);
            for (int lap = 0; lap < 2; lap++)
            {
                for (int w = 0; w < Wedges; w++)
                {
                    starts.Add(list.Count);
                    list.AddRange(wedges[w]);
                }
            }
            starts.Add(list.Count);
            Positions = positions.ToArray();
            Core = core.ToArray();
            Arc = list.ToArray();
            Starts = starts.ToArray();
        }

        public int VertexCount
        {
            get { return Positions.Length / 3; }
        }

        /// <summary>The surface vertex at grid position (i, j) of the ring being built.</summary>
        private static int Vertex(List<float> positions, int[] ids, int i, int j, double s)
        {
            const int half = RingCells / 2;
            int key = (j + half) * (RingCells + 1) + (i + half);
            if (ids[key] >= 0) return ids[key];
            int id = positions.Count / 3;
            positions.Add((float)(i * s));
            positions.Add(0);
            positions.Add((float)(j * s));
            ids[key] = id;
            return id;
        }

        /// <summary>File a triangle under the core or the wedge its centre lies in.</summary>
        private static void Triangle(List<float> positions, List<int> core, List<int>[] wedges, int a, int b, int c)
        {
            double x = ((double)positions[a * 3] + positions[b * 3] + positions[c * 3]) / 3;
            double z = ((double)positions[a * 3 + 2] + positions[b * 3 + 2] + positions[c * 3 + 2]) / 3;
            int w = WedgeOf(x, z);
            List<int> into = w < 0 ? core : wedges[w];
            into.Add(a);
            into.Add(b);
            into.Add(c);
        }

        /// <summary>A strip hanging `drop` below the surface along the edge from (i0, j0) to (i1, j1).</summary>
        private static void Skirt(List<float> positions, int[] ids, List<int> core, List<int>[] wedges, int i0, int j0, int i1, int j1, double drop, double s)
        {
            int a = Vertex(positions, ids, i0, j0, s);
            int b = Vertex(positions, ids, i1, j1, s);
            int c = positions.Count / 3;
            positions.Add((float)(i0 * s));
            positions.Add((float)drop);
            positions.Add((float)(j0 * s));
            positions.Add((float)(i1 * s));
            positions.Add((float)drop);
            positions.Add((float)(j1 * s));
            Triangle(positions, core, wedges, a, c, b);
            Triangle(positions, core, wedges, b, c, c + 1);
        }

        /// <summary>
        /// Choose which wedges to draw for a camera looking along `yaw` and `pitch` (radians, as the
        /// game measures them) with the given fields of view: the first of them, and how many, going
        /// round (past the last and on from the first again, if it comes to that).
        /// </summary>
        public static void AimWedges(double yaw, double pitch, double verticalFov, double aspect, out int first, out int n)
        {
            double tanV = Math.Tan(verticalFov / 2);
            double tanH = tanV * aspect;
            // How far to either side of straight ahead the corners of the view reach, measured round
            // the compass. It widens as the view tilts up or down, and once the view takes in the point
            // overhead or underfoot it is everything.
            double ahead = Math.Cos(Math.Abs(pitch)) - tanV * Math.Sin(Math.Abs(pitch));
            first = 0;
            n = Wedges;
            if (ahead > 0.12)
            {
                // Plus a margin, because wedges are measured from the mesh's centre and the camera is only near it.
                double reach = Math.Atan2(tanH, ahead) + (24 * Math.PI) / 180;
                if (reach < Math.PI)
                {
                    // The game's yaw 0 looks down -z and turns anticlockwise seen from above.
                    double heading = Math.Atan2(-Math.Cos(yaw), -Math.Sin(yaw));
                    double size = (Math.PI * 2) / Wedges;
                    int from = (int)Math.Floor((heading - reach) / size);
                    int to = (int)Math.Floor((heading + reach) / size);
                    n = Math.Min(Wedges, to - from + 1);
                    first = n == Wedges ? 0 : ((from % Wedges) + Wedges) % Wedges;
                }
            }
        }

        /// <summary>The same choice as where in `Arc` to start and how many indices to draw.</summary>
        public void Aim(double yaw, double pitch, double verticalFov, double aspect, out int start, out int count)
        {
            int first;
            int n;
            AimWedges(yaw, pitch, verticalFov, aspect, out first, out n);
            start = Starts[first];
            count = Starts[first + n] - start;
        }
    }

    /// <summary>The light baked over the whole terrain at load.</summary>
    public static class TerrainLight
    {
        /// <summary>Radius of the pool of light a beacon throws on the sand.</summary>
        private const double PoolRadius = 110.0;
        private const double Penumbra = 0.035;

        private static byte Byte(double v)
        {
            return v <= 0 ? (byte)0 : v >= 1 ? (byte)255 : (byte)Math.Floor(v * 255 + 0.5);
        }

        /// <summary>
        /// Light for the whole terrain, one RGBA texel per height sample: surface normal x and z, how much
        /// of the sun gets through, and how strongly the nearest beacon lights the sand there. Slow (a
        /// second or so, on every core): not for the main thread. `progress` is told how far along it is, 0...1.
        /// </summary>
        /// <summary>The longest shadow anything built can cast, in metres.</summary>
        private const double ShadowReach = 240;

        public static byte[] Bake(Heightfield t, MapData map, Action<double> progress = null)
        {
            int n = t.Cells + 1;
            double cs = t.CellSize;
            float[] H = t.Heights;
            var light = new byte[n * n * 4];
            Vec3 sun = map.SunDir;
            double sunX = sun.X;
            double sunY = sun.Y;
            double sunZ = sun.Z;
            double maxY = t.MaxY;
            double origin = t.Origin;
            double inv = 1 / cs;
            double cells = t.Cells;
            Beacon[] beacons = map.Beacons.ToArray();
            Solids solids = map.Solids;
            int done = 0;

            // (Each row writes only its own texels, so the rows can be done side by side.)
            Parallel.For(0, n, j =>
            {
                double z = origin + j * cs;
                int jm = Math.Max(j - 1, 0);
                int jp = Math.Min(j + 1, n - 1);
                for (int i = 0; i < n; i++)
                {
                    double x = origin + i * cs;
                    int k = j * n + i;
                    double h = H[k];
                    // Normal from central differences.
                    int im = Math.Max(i - 1, 0);
                    int ip = Math.Min(i + 1, n - 1);
                    double hx = (double)(H[j * n + ip] - H[j * n + im]) / ((ip - im) * cs);
                    double hz = (double)(H[jp * n + i] - H[jm * n + i]) / ((jp - jm) * cs);
                    double nl = 1 / Math.Sqrt(hx * hx + 1 + hz * hz);
                    double nx = -hx * nl;
                    double ny = nl;
                    double nz = -hz * nl;

                    // How much sun reaches this point: a soft shadow from marching towards it over the
                    // terrain. Faces turned well away from the sun are dark whatever is in the way, so
                    // they skip the march.
                    double lit = 0.0;
                    if (nx * sunX + ny * sunY + nz * sunZ > -0.15)
                    {
                        lit = 1;
                        double step = cs * 1.5;
                        double d = step;
                        while (lit > 0)
                        {
                            double ry = h + 0.4 + sunY * d;
                            if (ry > maxY) break;
                            // Bilinear height: plenty for shadow rays, and much cheaper than bicubic.
                            double gx = (x + sunX * d - origin) * inv;
                            double gz = (z + sunZ * d - origin) * inv;
                            if (gx < 0) gx = 0;
                            else if (gx > cells - 1e-3) gx = cells - 1e-3;
                            if (gz < 0) gz = 0;
                            else if (gz > cells - 1e-3) gz = cells - 1e-3;
                            int gi = (int)gx;
                            int gj = (int)gz;
                            double fx = gx - gi;
                            double fz = gz - gj;
                            int g = gj * n + gi;
                            double h0 = H[g];
                            double h1 = H[g + 1];
                            double h2 = H[g + n];
                            double h3 = H[g + n + 1];
                            double a = h0 + (h1 - h0) * fx;
                            double b = h2 + (h3 - h2) * fx;
                            double clearance = (ry - (a + (b - a) * fz)) / d;
                            double v = clearance / Penumbra;
                            if (v < lit) lit = v < 0 ? 0 : v;
                            step *= 1.09;
                            d += step;
                        }
                    }
                    // What is built on the ground shades it too. (Three rays, at a little more and a
                    // little less than the sun's height: the edge of the shadow is a little soft.)
                    if (lit > 0 && solids != null)
                    {
                        double clear = 0;
                        for (int ray = -1; ray <= 1; ray++)
                        {
                            double up = sunY + ray * 0.025;
                            if (!solids.Blocked(x, h + 0.4, z, x + sunX * ShadowReach, h + 0.4 + up * ShadowReach, z + sunZ * ShadowReach)) clear += 1.0 / 3;
                        }
                        lit *= clear;
                    }
                    // The outermost samples also stand for everything beyond the map, which is open, sunlit plain.
                    if (i < 2 || j < 2 || i > n - 3 || j > n - 3) lit = 1;
                    light[k * 4] = Byte(nx * 0.5 + 0.5);
                    light[k * 4 + 1] = Byte(nz * 0.5 + 0.5);
                    light[k * 4 + 2] = Byte(lit);

                    // Landmarks cast a pool of light onto the sand around them.
                    double pool = 0.0;
                    for (int q = 0; q < beacons.Length; q++)
                    {
                        double dx = x - beacons[q].X;
                        double dz = z - beacons[q].Z;
                        double d2 = dx * dx + dz * dz;
                        if (d2 < PoolRadius * PoolRadius)
                        {
                            double f = 1 - Math.Sqrt(d2) / PoolRadius;
                            pool = Math.Max(pool, f * f * 0.9);
                        }
                    }
                    light[k * 4 + 3] = Byte(pool);
                }
                if (progress != null)
                {
                    int rows = System.Threading.Interlocked.Increment(ref done);
                    if ((rows & 31) == 0) progress(0.95 * rows / n);
                }
            });

            // Soften the shadows by a texel each way: a hard edge stored at one sample per four metres
            // would otherwise show as a staircase when seen up close.
            var row = new float[n];
            for (int j = 0; j < n; j++)
            {
                for (int i = 0; i < n; i++) row[i] = light[(j * n + i) * 4 + 2];
                for (int i = 1; i < n - 1; i++) light[(j * n + i) * 4 + 2] = (byte)((row[i - 1] + 2 * row[i] + row[i + 1]) / 4);
            }
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++) row[j] = light[(j * n + i) * 4 + 2];
                for (int j = 1; j < n - 1; j++) light[(j * n + i) * 4 + 2] = (byte)((row[j - 1] + 2 * row[j] + row[j + 1]) / 4);
            }
            if (progress != null) progress(1);
            return light;
        }

        /// <summary>
        /// Which beacon's colour lights the sand where: the colour of the nearest one, on a coarse grid.
        /// Pools are far smaller than the gaps between beacons, so the grid's blocky edges fall where no
        /// pool reaches.
        /// </summary>
        public static byte[] BakePoolColors(Heightfield t, MapData map, int size = 64)
        {
            var data = new byte[size * size * 4];
            double span = t.Cells * t.CellSize;
            for (int j = 0; j < size; j++)
            {
                for (int i = 0; i < size; i++)
                {
                    double x = t.Origin + ((i + 0.5) / size) * span;
                    double z = t.Origin + ((j + 0.5) / size) * span;
                    double best = double.PositiveInfinity;
                    double r = 0;
                    double g = 0;
                    double b = 0;
                    foreach (Beacon bc in map.Beacons)
                    {
                        double d = (x - bc.X) * (x - bc.X) + (z - bc.Z) * (z - bc.Z);
                        if (d < best)
                        {
                            best = d;
                            r = bc.Color.R;
                            g = bc.Color.G;
                            b = bc.Color.B;
                        }
                    }
                    int k = (j * size + i) * 4;
                    data[k] = (byte)Math.Floor(Math.Min(1, r) * 255 + 0.5);
                    data[k + 1] = (byte)Math.Floor(Math.Min(1, g) * 255 + 0.5);
                    data[k + 2] = (byte)Math.Floor(Math.Min(1, b) * 255 + 0.5);
                    data[k + 3] = 255;
                }
            }
            return data;
        }
    }
}
