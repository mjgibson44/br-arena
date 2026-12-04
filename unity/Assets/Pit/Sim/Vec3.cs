// Minimal mutable 3D vector helpers.
//
// The simulation has no dependency on Unity, so the exact same code runs in
// the game, in the dedicated server and in the command-line tools. World space
// is Y-up and right-handed, as in the web version; 1 unit = 1 metre. (Unity's
// own space is left-handed: the renderer flips Z on the way out. Nothing in
// here knows that.)
//
// A vector is an object that is changed in place, as it is in the web
// version, so that code which keeps hold of one sees it move.

using System;

namespace Pit.Sim
{
    public sealed class Vec3
    {
        public double X;
        public double Y;
        public double Z;

        public Vec3()
        {
        }

        public Vec3(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public Vec3 Clone()
        {
            return new Vec3(X, Y, Z);
        }

        public Vec3 Set(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
            return this;
        }

        public Vec3 Copy(Vec3 a)
        {
            X = a.X;
            Y = a.Y;
            Z = a.Z;
            return this;
        }

        public override string ToString()
        {
            return "(" + X + ", " + Y + ", " + Z + ")";
        }
    }

    public static class V
    {
        public static Vec3 Add(Vec3 o, Vec3 a, Vec3 b)
        {
            o.X = a.X + b.X;
            o.Y = a.Y + b.Y;
            o.Z = a.Z + b.Z;
            return o;
        }

        public static Vec3 Sub(Vec3 o, Vec3 a, Vec3 b)
        {
            o.X = a.X - b.X;
            o.Y = a.Y - b.Y;
            o.Z = a.Z - b.Z;
            return o;
        }

        public static Vec3 Scale(Vec3 o, Vec3 a, double s)
        {
            o.X = a.X * s;
            o.Y = a.Y * s;
            o.Z = a.Z * s;
            return o;
        }

        /// <summary>o = a + b * s</summary>
        public static Vec3 Ma(Vec3 o, Vec3 a, Vec3 b, double s)
        {
            o.X = a.X + b.X * s;
            o.Y = a.Y + b.Y * s;
            o.Z = a.Z + b.Z * s;
            return o;
        }

        public static double Dot(Vec3 a, Vec3 b)
        {
            return a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        }

        public static Vec3 Cross(Vec3 o, Vec3 a, Vec3 b)
        {
            double x = a.Y * b.Z - a.Z * b.Y;
            double y = a.Z * b.X - a.X * b.Z;
            double z = a.X * b.Y - a.Y * b.X;
            o.X = x;
            o.Y = y;
            o.Z = z;
            return o;
        }

        public static double Len(Vec3 a)
        {
            return Math.Sqrt(a.X * a.X + a.Y * a.Y + a.Z * a.Z);
        }

        public static double LenSq(Vec3 a)
        {
            return a.X * a.X + a.Y * a.Y + a.Z * a.Z;
        }

        public static double Dist(Vec3 a, Vec3 b)
        {
            double x = a.X - b.X;
            double y = a.Y - b.Y;
            double z = a.Z - b.Z;
            return Math.Sqrt(x * x + y * y + z * z);
        }

        /// <summary>Normalises `a` into `o` and returns the original length.</summary>
        public static double Normalize(Vec3 o, Vec3 a)
        {
            double l = Math.Sqrt(a.X * a.X + a.Y * a.Y + a.Z * a.Z);
            if (l > 1e-12)
            {
                double inv = 1 / l;
                o.X = a.X * inv;
                o.Y = a.Y * inv;
                o.Z = a.Z * inv;
            }
            else
            {
                o.X = 0;
                o.Y = 0;
                o.Z = 0;
            }
            return l;
        }

        public static Vec3 Lerp(Vec3 o, Vec3 a, Vec3 b, double t)
        {
            o.X = a.X + (b.X - a.X) * t;
            o.Y = a.Y + (b.Y - a.Y) * t;
            o.Z = a.Z + (b.Z - a.Z) * t;
            return o;
        }

        /// <summary>
        /// View basis from yaw/pitch (radians). Yaw 0 looks down -Z, positive yaw turns
        /// left (counter-clockwise seen from above), positive pitch looks up. Any of the
        /// three may be null.
        /// </summary>
        public static void AngleVectors(double yaw, double pitch, Vec3 forward, Vec3 right = null, Vec3 up = null)
        {
            double sy = M.Sin(yaw);
            double cy = M.Cos(yaw);
            double sp = M.Sin(pitch);
            double cp = M.Cos(pitch);
            if (forward != null)
            {
                forward.X = -sy * cp;
                forward.Y = sp;
                forward.Z = -cy * cp;
            }
            if (right != null)
            {
                right.X = cy;
                right.Y = 0;
                right.Z = -sy;
            }
            if (up != null)
            {
                up.X = sy * sp;
                up.Y = cp;
                up.Z = cy * sp;
            }
        }
    }
}
