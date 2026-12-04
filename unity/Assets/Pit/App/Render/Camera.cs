// The eye: where it is, which way it looks, and what follows from that.

using System;
using Pit.Sim;

namespace Pit.App
{
    public sealed class Camera
    {
        public const double Deg = Math.PI / 180;

        public readonly Vec3 Eye = new Vec3();
        /// <summary>Radians, as the simulation measures them: yaw 0 looks down -z and turns left as it grows.</summary>
        public double Yaw;
        public double Pitch;
        /// <summary>Vertical field of view, radians.</summary>
        public double FovY = VerticalFov(100);
        /// <summary>Width over height.</summary>
        public double Aspect = 16.0 / 9.0;
        // Open terrain: a long view, so the far plane is a long way out.
        public const double Near = 0.1;
        public const double Far = 6000.0;

        /// <summary>Which way is ahead, to the right and up, as of the last <see cref="Aim"/>.</summary>
        public readonly Vec3 Forward = new Vec3(0, 0, -1);
        public readonly Vec3 Right = new Vec3(1, 0, 0);
        public readonly Vec3 Up = new Vec3(0, 1, 0);

        /// <summary>
        /// A Quake-style field of view (horizontal degrees on a 4:3 screen) as a vertical one, in radians.
        /// Wider screens then see more to the sides, not less up and down.
        /// </summary>
        public static double VerticalFov(double quake)
        {
            return 2 * Math.Atan(Math.Tan(quake * Deg / 2) * 0.75);
        }

        public double TanHalfY
        {
            get { return Math.Tan(FovY / 2); }
        }

        public double TanHalfX
        {
            get { return Math.Tan(FovY / 2) * Aspect; }
        }

        /// <summary>Work out which way is which from the yaw and pitch. Call after changing either.</summary>
        public void Aim()
        {
            double sy = Math.Sin(Yaw);
            double cy = Math.Cos(Yaw);
            double sp = Math.Sin(Pitch);
            double cp = Math.Cos(Pitch);
            Forward.Set(-sy * cp, sp, -cy * cp);
            Right.Set(cy, 0, -sy);
            Up.Set(sy * sp, cp, cy * sp);
        }

        /// <summary>
        /// Where a point in the world is on a screen of the given size (origin top left), or false if it
        /// is behind the eye.
        /// </summary>
        public bool Project(Vec3 p, double width, double height, out double x, out double y)
        {
            double dx = p.X - Eye.X;
            double dy = p.Y - Eye.Y;
            double dz = p.Z - Eye.Z;
            double z = dx * Forward.X + dy * Forward.Y + dz * Forward.Z;
            if (z <= Near)
            {
                x = 0;
                y = 0;
                return false;
            }
            double sx = (dx * Right.X + dy * Right.Y + dz * Right.Z) / (z * TanHalfX);
            double sy = (dx * Up.X + dy * Up.Y + dz * Up.Z) / (z * TanHalfY);
            x = (sx * 0.5 + 0.5) * width;
            y = (0.5 - sy * 0.5) * height;
            return true;
        }
    }
}
