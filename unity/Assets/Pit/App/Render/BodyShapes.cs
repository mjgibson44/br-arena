// The solids the bots are. Each of the shapes in Looks.ShapeNames has one whose faces are that
// shape (or as near as a solid comes to it), and the plain round orb is a ball:
//
//   triangle  a tetrahedron            pentagon  a dodecahedron
//   square    a cube                   hexagon   a truncated octahedron (eight hexagons, six small squares)
//   diamond   an octahedron            octagon   a truncated cube (six octagons, eight small triangles)
//   pillar    a tall thin box, getting on for four times as high as it is wide
//
// Which one somebody is says what class they are: see Looks.ClassShape.
//
// Each is made the way up it hovers: the tetrahedron and the octahedron point up, and the rest sit
// with a face on top.
//
// They are worked out here as plain numbers, from nothing but their corners, so that none of it
// needs the engine: whatever draws them only has to hand the numbers to the graphics card.

using System;
using System.Collections.Generic;

namespace Pit.App
{
    /// <summary>One solid, as triangles. Its corners are one unit from its middle.</summary>
    public sealed class BodyShape
    {
        public string Name;
        /// <summary>x, y, z of each vertex.</summary>
        public float[] Positions;
        /// <summary>The way each vertex's face looks (on the ball, straight out).</summary>
        public float[] Normals;
        /// <summary>For each vertex: 0 in the middle of its face, 1 on the face's edge. (0 all over the ball, which has none.)</summary>
        public float[] Rim;
        public int[] Triangles;
        /// <summary>How many flat faces it has (none, for the ball).</summary>
        public int Faces;

        public int VertexCount
        {
            get { return Rim.Length; }
        }
    }

    public static class BodyShapes
    {
        /// <summary>Which solid the plain round orb is: the one after those for Looks.ShapeNames.</summary>
        public static readonly int Round = Looks.ShapeNames.Length;
        public static readonly int Count = Looks.ShapeNames.Length + 1;
        /// <summary>Not a body: a flag on its pole (see Flag). It is drawn the way the bodies are, so it is numbered after them.</summary>
        public static readonly int FlagShape = Count;
        /// <summary>Nor is this: a Sniper's shot, a long thin rod along the upright (see Rod).</summary>
        public static readonly int RodShape = Count + 1;
        /// <summary>Every solid there is to draw: the bodies, and those.</summary>
        public static readonly int All = Count + 2;
        /// <summary>How thick a rod is, for one that reaches 1 either way from its middle.</summary>
        public const double RodRadius = 0.035;
        /// <summary>How far below the middle of a flag's cloth the foot of its pole is, in metres.</summary>
        public const double FlagFoot = 4.6;

        // How far each solid's corners are from its middle, for one that stands in for a ball of
        // radius 1 (which is what a shot has to hit). Chosen so that each looks about as big as that
        // ball from most sides, and a little over: the pointier the solid, the further its points
        // have to reach to make up for how little there is of it.
        // (The pillar stands in for such a ball drawn out upwards into a rod with round ends, as high
        // as the Sniper is: see ClassDef.Tall. PillarWide and PillarHigh are half of it each way.)
        public const double PillarWide = 0.78;
        public const double PillarHigh = 2.89;
        private static readonly double[] Reaches = { 1.7, 1.3, 1.4, 1.14, 1.13, 1.15, Math.Sqrt(2 * PillarWide * PillarWide + PillarHigh * PillarHigh), 1.0 };

        /// <summary>Which solid a look's shape is (see Look.Shape, which is -1 for the round orb).</summary>
        public static int Index(int shape)
        {
            return shape >= 0 && shape < Round ? shape : Round;
        }

        public static double Reach(int index)
        {
            return Reaches[index >= 0 && index < Reaches.Length ? index : Round];
        }

        /// <summary>
        /// A flag: a pole, and a long pennant flying from the top of it. In metres, about the
        /// middle of the hoist (which is where its glow is), the pennant streaming along +x.
        /// </summary>
        private static BodyShape Flag()
        {
            var positions = new List<float>();
            var normals = new List<float>();
            var rim = new List<float>();
            var triangles = new List<int>();
            int faces = 0;
            Action<double[], double[][]> face = (normal, corners) =>
            {
                double mx = 0, my = 0, mz = 0;
                foreach (double[] c in corners)
                {
                    mx += c[0];
                    my += c[1];
                    mz += c[2];
                }
                int centre = rim.Count;
                Vertex(positions, normals, rim, mx / corners.Length, my / corners.Length, mz / corners.Length, normal, 0);
                foreach (double[] c in corners) Vertex(positions, normals, rim, c[0], c[1], c[2], normal, 1);
                for (int m = 0; m < corners.Length; m++)
                {
                    triangles.Add(centre);
                    triangles.Add(centre + 1 + m);
                    triangles.Add(centre + 1 + (m + 1) % corners.Length);
                }
                faces++;
            };
            // The pole.
            const double w = 0.1;
            const double foot = -FlagFoot;
            const double head = 1.35;
            for (int s = -1; s <= 1; s += 2)
            {
                face(new double[] { s, 0, 0 }, new[] { new double[] { s * w, foot, -w }, new double[] { s * w, foot, w }, new double[] { s * w, head, w }, new double[] { s * w, head, -w } });
                face(new double[] { 0, 0, s }, new[] { new double[] { -w, foot, s * w }, new double[] { w, foot, s * w }, new double[] { w, head, s * w }, new double[] { -w, head, s * w } });
                face(new double[] { 0, s, 0 }, new[] { new double[] { -w, s > 0 ? head : foot, -w }, new double[] { w, s > 0 ? head : foot, -w }, new double[] { w, s > 0 ? head : foot, w }, new double[] { -w, s > 0 ? head : foot, w } });
            }
            // The pennant: a long triangle, with a little thickness to it.
            const double t = 0.06;
            const double hoist = 1.1;
            const double fly = 3.6;
            for (int s = -1; s <= 1; s += 2)
            {
                face(new double[] { 0, 0, s }, new[] { new double[] { w, -hoist, s * t }, new double[] { fly, 0, s * t }, new double[] { w, hoist, s * t } });
                double l = Math.Sqrt(hoist * hoist + (fly - w) * (fly - w));
                face(new double[] { hoist / l, s * (fly - w) / l, 0 }, new[] { new double[] { w, s * hoist, -t }, new double[] { fly, 0, -t }, new double[] { fly, 0, t }, new double[] { w, s * hoist, t } });
            }
            var shape = new BodyShape();
            shape.Name = "flag";
            shape.Positions = positions.ToArray();
            shape.Normals = normals.ToArray();
            shape.Rim = rim.ToArray();
            shape.Triangles = triangles.ToArray();
            shape.Faces = faces;
            return shape;
        }

        public static BodyShape Build(int index)
        {
            if (index == FlagShape) return Flag();
            var corners = new List<double[]>();
            if (index == RodShape)
            {
                // Ten sides: round enough for something that thin.
                for (int k = 0; k < 10; k++)
                {
                    double a = k * Math.PI / 5;
                    corners.Add(new double[] { Math.Cos(a) * RodRadius, 1, Math.Sin(a) * RodRadius });
                    corners.Add(new double[] { Math.Cos(a) * RodRadius, -1, Math.Sin(a) * RodRadius });
                }
                return Hull("rod", corners);
            }
            switch (index)
            {
                case 0:
                    // Point up, on a level base.
                    corners.Add(new double[] { 0, 1, 0 });
                    corners.Add(new double[] { Math.Sqrt(8.0 / 9), -1.0 / 3, 0 });
                    corners.Add(new double[] { -Math.Sqrt(2.0 / 9), -1.0 / 3, Math.Sqrt(2.0 / 3) });
                    corners.Add(new double[] { -Math.Sqrt(2.0 / 9), -1.0 / 3, -Math.Sqrt(2.0 / 3) });
                    return Hull("tetrahedron", corners);
                case 1:
                    Signs(corners, 1, 1, 1);
                    return Hull("cube", corners);
                case 2:
                    EveryOrder(corners, 1, 0, 0);
                    return Hull("octahedron", corners);
                case 3:
                {
                    double phi = (1 + Math.Sqrt(5)) / 2;
                    Signs(corners, 1, 1, 1);
                    Signs(corners, 0, 1 / phi, phi);
                    Signs(corners, 1 / phi, phi, 0);
                    Signs(corners, phi, 0, 1 / phi);
                    return Hull("dodecahedron", corners);
                }
                case 4:
                    EveryOrder(corners, 0, 1, 2);
                    return Hull("truncated octahedron", corners);
                case 5:
                    EveryOrder(corners, Math.Sqrt(2) - 1, 1, 1);
                    return Hull("truncated cube", corners);
                case 6:
                    Signs(corners, PillarWide, PillarHigh, PillarWide);
                    return Hull("tall box", corners);
                default:
                    return Ball(28, 18);
            }
        }

        /// <summary>(x, y, z) with every choice of signs, once each.</summary>
        private static void Signs(List<double[]> to, double x, double y, double z)
        {
            for (int s = 0; s < 8; s++)
            {
                var p = new double[] { (s & 1) != 0 ? -x : x, (s & 2) != 0 ? -y : y, (s & 4) != 0 ? -z : z };
                bool have = false;
                for (int i = 0; i < to.Count && !have; i++)
                {
                    have = Math.Abs(to[i][0] - p[0]) + Math.Abs(to[i][1] - p[1]) + Math.Abs(to[i][2] - p[2]) < 1e-9;
                }
                if (!have) to.Add(p);
            }
        }

        /// <summary>The three numbers in every order and with every choice of signs.</summary>
        private static void EveryOrder(List<double[]> to, double a, double b, double c)
        {
            Signs(to, a, b, c);
            Signs(to, a, c, b);
            Signs(to, b, a, c);
            Signs(to, b, c, a);
            Signs(to, c, a, b);
            Signs(to, c, b, a);
        }

        private static double Dot(double[] a, double[] b)
        {
            return a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
        }

        /// <summary>
        /// The solid with these corners (which must all be corners, the same distance from the
        /// middle): its faces found by trying every plane through three of them, and each face cut
        /// into triangles round its own middle.
        /// </summary>
        private static BodyShape Hull(string name, List<double[]> corners)
        {
            int n = corners.Count;
            for (int i = 0; i < n; i++)
            {
                double length = Math.Sqrt(Dot(corners[i], corners[i]));
                corners[i] = new double[] { corners[i][0] / length, corners[i][1] / length, corners[i][2] / length };
            }

            const double Near = 1e-7;
            var seen = new List<double[]>();
            var positions = new List<float>();
            var normals = new List<float>();
            var rim = new List<float>();
            var triangles = new List<int>();
            var on = new List<int>();
            var angle = new List<double>();

            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    for (int k = j + 1; k < n; k++)
                    {
                        double[] a = corners[i];
                        double[] b = corners[j];
                        double[] c = corners[k];
                        double ux = b[0] - a[0], uy = b[1] - a[1], uz = b[2] - a[2];
                        double vx = c[0] - a[0], vy = c[1] - a[1], vz = c[2] - a[2];
                        var normal = new double[] { uy * vz - uz * vy, uz * vx - ux * vz, ux * vy - uy * vx };
                        double length = Math.Sqrt(Dot(normal, normal));
                        if (length < 1e-9) continue;
                        normal[0] /= length;
                        normal[1] /= length;
                        normal[2] /= length;
                        // Facing out: the middle of the solid is behind every face.
                        double far = Dot(normal, a);
                        if (far < 0)
                        {
                            normal[0] = -normal[0];
                            normal[1] = -normal[1];
                            normal[2] = -normal[2];
                            far = -far;
                        }
                        // A face has nothing in front of it.
                        bool face = true;
                        for (int m = 0; m < n && face; m++) face = Dot(normal, corners[m]) <= far + Near;
                        if (!face) continue;
                        bool had = false;
                        for (int m = 0; m < seen.Count && !had; m++) had = Dot(seen[m], normal) > 1 - Near;
                        if (had) continue;
                        seen.Add(normal);

                        // Every corner on it, in order round its middle.
                        on.Clear();
                        angle.Clear();
                        double mx = 0, my = 0, mz = 0;
                        for (int m = 0; m < n; m++)
                        {
                            if (Math.Abs(Dot(normal, corners[m]) - far) > Near) continue;
                            on.Add(m);
                            mx += corners[m][0];
                            my += corners[m][1];
                            mz += corners[m][2];
                        }
                        mx /= on.Count;
                        my /= on.Count;
                        mz /= on.Count;
                        double[] first = corners[on[0]];
                        double ax = first[0] - mx, ay = first[1] - my, az = first[2] - mz;
                        double al = Math.Sqrt(ax * ax + ay * ay + az * az);
                        ax /= al;
                        ay /= al;
                        az /= al;
                        // (Square to that, in the face, and counter-clockwise as seen from outside.)
                        double bx = normal[1] * az - normal[2] * ay, by = normal[2] * ax - normal[0] * az, bz = normal[0] * ay - normal[1] * ax;
                        for (int m = 0; m < on.Count; m++)
                        {
                            double[] p = corners[on[m]];
                            double px = p[0] - mx, py = p[1] - my, pz = p[2] - mz;
                            angle.Add(Math.Atan2(px * bx + py * by + pz * bz, px * ax + py * ay + pz * az));
                        }
                        for (int m = 1; m < on.Count; m++)
                        {
                            int at = on[m];
                            double turn = angle[m];
                            int to = m - 1;
                            while (to >= 0 && angle[to] > turn)
                            {
                                on[to + 1] = on[to];
                                angle[to + 1] = angle[to];
                                to--;
                            }
                            on[to + 1] = at;
                            angle[to + 1] = turn;
                        }

                        int centre = rim.Count;
                        Vertex(positions, normals, rim, mx, my, mz, normal, 0);
                        for (int m = 0; m < on.Count; m++)
                        {
                            double[] p = corners[on[m]];
                            Vertex(positions, normals, rim, p[0], p[1], p[2], normal, 1);
                        }
                        for (int m = 0; m < on.Count; m++)
                        {
                            triangles.Add(centre);
                            triangles.Add(centre + 1 + m);
                            triangles.Add(centre + 1 + (m + 1) % on.Count);
                        }
                    }
                }
            }

            var shape = new BodyShape();
            shape.Name = name;
            shape.Positions = positions.ToArray();
            shape.Normals = normals.ToArray();
            shape.Rim = rim.ToArray();
            shape.Triangles = triangles.ToArray();
            shape.Faces = seen.Count;
            return shape;
        }

        private static void Vertex(List<float> positions, List<float> normals, List<float> rim, double x, double y, double z, double[] normal, double edge)
        {
            positions.Add((float)x);
            positions.Add((float)y);
            positions.Add((float)z);
            normals.Add((float)normal[0]);
            normals.Add((float)normal[1]);
            normals.Add((float)normal[2]);
            rim.Add((float)edge);
        }

        /// <summary>A ball of radius 1: smooth, with no faces or edges to it.</summary>
        private static BodyShape Ball(int around, int down)
        {
            var positions = new List<float>();
            var normals = new List<float>();
            var rim = new List<float>();
            var triangles = new List<int>();
            var normal = new double[3];
            for (int j = 0; j <= down; j++)
            {
                double v = (double)j / down * Math.PI;
                for (int i = 0; i <= around; i++)
                {
                    double u = (double)i / around * Math.PI * 2;
                    normal[0] = -Math.Cos(u) * Math.Sin(v);
                    normal[1] = Math.Cos(v);
                    normal[2] = Math.Sin(u) * Math.Sin(v);
                    Vertex(positions, normals, rim, normal[0], normal[1], normal[2], normal, 0);
                }
            }
            for (int j = 0; j < down; j++)
            {
                for (int i = 0; i < around; i++)
                {
                    int a = j * (around + 1) + i;
                    int b = (j + 1) * (around + 1) + i;
                    if (j != 0)
                    {
                        triangles.Add(a);
                        triangles.Add(b);
                        triangles.Add(a + 1);
                    }
                    if (j != down - 1)
                    {
                        triangles.Add(b);
                        triangles.Add(b + 1);
                        triangles.Add(a + 1);
                    }
                }
            }
            var shape = new BodyShape();
            shape.Name = "ball";
            shape.Positions = positions.ToArray();
            shape.Normals = normals.ToArray();
            shape.Rim = rim.ToArray();
            shape.Triangles = triangles.ToArray();
            shape.Faces = 0;
            return shape;
        }
    }
}
