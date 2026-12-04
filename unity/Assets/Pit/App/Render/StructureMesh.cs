// What is built on a map (see Solids.cs), as triangles: every block's sides, its top (sloping, if
// it is a ramp) and its underside, in the world's own coordinates. Made once for a map, and drawn
// in one call.
//
// Like everything in this folder it is plain numbers: whatever draws it hands them to the
// graphics card.

using System;
using System.Collections.Generic;
using Pit.Sim;

namespace Pit.App
{
    public sealed class StructureMesh
    {
        /// <summary>x, y, z of each vertex.</summary>
        public readonly float[] Positions;
        /// <summary>The way each vertex's face looks.</summary>
        public readonly float[] Normals;
        /// <summary>Metres across and up (or along) its face, for each vertex: what the courses of stone are laid out by.</summary>
        public readonly float[] Uvs;
        /// <summary>r, g, b of what it is made of, and how much of that it gives off as light of its own.</summary>
        public readonly float[] Tints;
        public readonly int[] Triangles;

        public int VertexCount
        {
            get { return Positions.Length / 3; }
        }

        /// <summary>What each kind of block looks like: its colour, and how much it glows.</summary>
        private static void Tint(int kind, out double r, out double g, out double b, out double glow)
        {
            switch (kind)
            {
                case Solids.Slab:
                    r = 0.25;
                    g = 0.27;
                    b = 0.36;
                    glow = 0;
                    break;
                case Solids.Trim:
                case Solids.Trim + 1:
                {
                    Rgb3 c = Looks.Rgb(Looks.TeamHex[kind - Solids.Trim]);
                    r = c.R;
                    g = c.G;
                    b = c.B;
                    glow = 0.5;
                    break;
                }
                case Solids.GorbWall:
                case Solids.GorbWall + 1:
                {
                    // Stone, of the colour of whichever side built it.
                    Rgb3 c = Looks.Rgb(Looks.TeamHex[kind - Solids.GorbWall]);
                    r = 0.3 + c.R * 0.45;
                    g = 0.3 + c.G * 0.45;
                    b = 0.3 + c.B * 0.45;
                    glow = 0.12;
                    break;
                }
                case Solids.Mark:
                    r = 0.74;
                    g = 0.76;
                    b = 0.84;
                    glow = 0.16;
                    break;
                default:
                    r = 0.44;
                    g = 0.47;
                    b = 0.58;
                    glow = 0;
                    break;
            }
        }

        private readonly List<float> positions = new List<float>();
        private readonly List<float> normals = new List<float>();
        private readonly List<float> uvs = new List<float>();
        private readonly List<float> tints = new List<float>();
        private readonly List<int> triangles = new List<int>();

        public StructureMesh(Solids solids)
        {
            var corner = new double[4][];
            for (int i = 0; i < 4; i++) corner[i] = new double[5];
            foreach (Block b in solids.Blocks)
            {
                double r, g, bl, glow;
                Tint(b.Kind, out r, out g, out bl, out glow);
                double hx = b.HalfX;
                double hz = b.HalfZ;
                double low = b.Top - b.Rise;
                double top = b.Top;
                double bottom = b.Bottom;

                // The two long sides: each as high at either end as the top is there.
                for (int s = -1; s <= 1; s += 2)
                {
                    Set(corner[0], s * hx, bottom, -hz, -hz, bottom);
                    Set(corner[1], s * hx, bottom, hz, hz, bottom);
                    Set(corner[2], s * hx, top, hz, hz, top);
                    Set(corner[3], s * hx, low, -hz, -hz, low);
                    Quad(b, corner, s, 0, 0, r, g, bl, glow);
                }
                // The high end, and the low one (which a full ramp has none of).
                Set(corner[0], -hx, bottom, hz, -hx, bottom);
                Set(corner[1], hx, bottom, hz, hx, bottom);
                Set(corner[2], hx, top, hz, hx, top);
                Set(corner[3], -hx, top, hz, -hx, top);
                Quad(b, corner, 0, 0, 1, r, g, bl, glow);
                if (low - bottom > 0.01)
                {
                    Set(corner[0], -hx, bottom, -hz, -hx, bottom);
                    Set(corner[1], hx, bottom, -hz, hx, bottom);
                    Set(corner[2], hx, low, -hz, hx, low);
                    Set(corner[3], -hx, low, -hz, -hx, low);
                    Quad(b, corner, 0, 0, -1, r, g, bl, glow);
                }
                // The top, which slopes if this is a ramp.
                double run = 2 * hz;
                double length = Math.Sqrt(run * run + b.Rise * b.Rise);
                Set(corner[0], -hx, low, -hz, -hx, -hz);
                Set(corner[1], hx, low, -hz, hx, -hz);
                Set(corner[2], hx, top, hz, hx, hz);
                Set(corner[3], -hx, top, hz, -hx, hz);
                Quad(b, corner, 0, run / length, -b.Rise / length, r, g, bl, glow);
                // And underneath.
                Set(corner[0], -hx, bottom, -hz, -hx, -hz);
                Set(corner[1], hx, bottom, -hz, hx, -hz);
                Set(corner[2], hx, bottom, hz, hx, hz);
                Set(corner[3], -hx, bottom, hz, -hx, hz);
                Quad(b, corner, 0, -1, 0, r, g, bl, glow);
            }
            Positions = positions.ToArray();
            Normals = normals.ToArray();
            Uvs = uvs.ToArray();
            Tints = tints.ToArray();
            Triangles = triangles.ToArray();
        }

        private static void Set(double[] to, double x, double y, double z, double u, double v)
        {
            to[0] = x;
            to[1] = y;
            to[2] = z;
            to[3] = u;
            to[4] = v;
        }

        /// <summary>One face: four corners in the block's own frame, and the way the face looks in that frame.</summary>
        private void Quad(Block b, double[][] corner, double nx, double ny, double nz, double r, double g, double bl, double glow)
        {
            int first = positions.Count / 3;
            double cos = Math.Cos(b.Yaw);
            double sin = Math.Sin(b.Yaw);
            double wx = nx * cos + nz * sin;
            double wz = -nx * sin + nz * cos;
            for (int i = 0; i < 4; i++)
            {
                double[] c = corner[i];
                double x, z;
                b.ToWorld(c[0], c[2], out x, out z);
                positions.Add((float)x);
                positions.Add((float)c[1]);
                positions.Add((float)z);
                normals.Add((float)wx);
                normals.Add((float)ny);
                normals.Add((float)wz);
                uvs.Add((float)c[3]);
                uvs.Add((float)c[4]);
                tints.Add((float)r);
                tints.Add((float)g);
                tints.Add((float)bl);
                tints.Add((float)glow);
            }
            triangles.Add(first);
            triangles.Add(first + 1);
            triangles.Add(first + 2);
            triangles.Add(first);
            triangles.Add(first + 2);
            triangles.Add(first + 3);
        }
    }
}
