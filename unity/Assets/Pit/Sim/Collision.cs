// The small pieces of collision that are not the ground itself: the record a
// sweep reports into, and a moving point against a sphere. The ground is the
// heightfield in Terrain.cs, which does its own sweeps.

using System;

namespace Pit.Sim
{
    public sealed class Trace
    {
        /// <summary>0..1: how far along the move we got before hitting something.</summary>
        public double Fraction = 1;
        public readonly Vec3 EndPos = new Vec3();
        /// <summary>Surface normal at the impact point (only valid when Fraction is under 1).</summary>
        public readonly Vec3 Normal = new Vec3();
        /// <summary>The move began under the surface.</summary>
        public bool StartSolid;
    }

    public static class Collision
    {
        /// <summary>
        /// Earliest intersection of the segment start→end with a sphere, as a fraction 0..1 of the
        /// segment, or -1 for no hit. A segment starting inside the sphere hits at 0.
        /// </summary>
        public static double SegmentSphere(double sx, double sy, double sz, double ex, double ey, double ez, double cx, double cy, double cz, double radius)
        {
            double dx = ex - sx;
            double dy = ey - sy;
            double dz = ez - sz;
            double mx = sx - cx;
            double my = sy - cy;
            double mz = sz - cz;
            double c = mx * mx + my * my + mz * mz - radius * radius;
            if (c <= 0) return 0;
            double a = dx * dx + dy * dy + dz * dz;
            if (a < 1e-12) return -1;
            double b = mx * dx + my * dy + mz * dz;
            if (b >= 0) return -1; // moving away
            double disc = b * b - a * c;
            if (disc < 0) return -1;
            double t = (-b - Math.Sqrt(disc)) / a;
            return t <= 1 ? t : -1;
        }
    }
}
