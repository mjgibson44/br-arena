// The small pictures: a heart for a life in hand, a bolt for the burst, three orbs for the repeater;
// for the kill feed, a blast going off and a ledge with a long way down beside it; and the shape
// somebody is drawn as.
//
// Each was drawn in a square of its own (24 across, or 20 for the shapes) and is asked for at a
// place and a size: its top left corner at (x, y), `size` points across.

using System;

namespace Pit.App
{
    public static class UiIcons
    {
        private static void Into(UiDraw d, double x, double y, double size, double box)
        {
            d.Save();
            d.Translate(x, y);
            d.Scale(size / box);
            d.PathClear();
        }

        public static void Heart(UiDraw d, double x, double y, double size, uint color)
        {
            Into(d, x, y, size, 24);
            d.PathPoint(12, 20.5);
            d.PathPoint(10.7, 19.3);
            d.PathCubic(10.7, 19.3, 5.6, 14.7, 3, 12.3, 3, 9.2);
            d.PathCubic(3, 9.2, 3, 6.8, 4.9, 5, 7.2, 5);
            d.PathCubic(7.2, 5, 8.6, 5, 9.9, 5.6, 10.8, 6.7);
            d.PathPoint(12, 8);
            d.PathPoint(13.2, 6.7);
            d.PathCubic(13.2, 6.7, 14.1, 5.6, 15.4, 5, 16.8, 5);
            d.PathCubic(16.8, 5, 19.1, 5, 21, 6.8, 21, 9.2);
            d.PathCubic(21, 9.2, 21, 12.3, 18.4, 14.7, 13.3, 19.3);
            // (All of it can be seen from just under the notch, which is what filling it needs.)
            d.FillAbout(12, 12.5, color);
            d.Restore();
        }

        public static void Bolt(UiDraw d, double x, double y, double size, uint color)
        {
            Into(d, x, y, size, 24);
            d.PathPoint(13.5, 2);
            d.PathPoint(13, 10);
            d.PathPoint(19, 10);
            d.PathPoint(9.5, 22);
            d.PathPoint(10.5, 13.5);
            d.PathPoint(5, 13.5);
            d.FillAbout(11.75, 11.75, color);
            d.Restore();
        }

        /// <summary>Three orbs in a row, each bigger than the last: the repeater.</summary>
        public static void Pulse(UiDraw d, double x, double y, double size, uint color)
        {
            Into(d, x, y, size, 24);
            d.FillCircle(5, 12, 2.2, color);
            d.FillCircle(12, 12, 2.8, color);
            d.FillCircle(19.5, 12, 3.4, color);
            d.Restore();
        }

        private static readonly double[] Rays =
        {
            12, 2.2, 0, 3.4, 12, 18.4, 0, 3.4, 2.2, 12, 3.4, 0, 18.4, 12, 3.4, 0,
            5.1, 5.1, 2.4, 2.4, 16.5, 16.5, 2.4, 2.4, 5.1, 18.9, 2.4, -2.4, 16.5, 7.5, 2.4, -2.4,
        };

        /// <summary>A blast orb going off: a ball, and eight rays out of it.</summary>
        public static void Blast(UiDraw d, double x, double y, double size, uint color)
        {
            Into(d, x, y, size, 24);
            d.FillCircle(12, 12, 4.4, color);
            for (int i = 0; i < Rays.Length; i += 4)
            {
                d.Line(Rays[i], Rays[i + 1], Rays[i] + Rays[i + 2], Rays[i + 1] + Rays[i + 3], color, 2.1, true);
            }
            d.Restore();
        }

        /// <summary>A ledge, and an arrow down past the end of it: over the edge.</summary>
        public static void Edge(UiDraw d, double x, double y, double size, uint color)
        {
            Into(d, x, y, size, 24);
            d.PathPoint(2, 8.5);
            d.PathPoint(10.5, 8.5);
            d.PathPoint(10.5, 22);
            d.Stroke(color, 2.4, false);
            d.Line(17, 3.5, 17, 15.5, color, 2.4, true);
            d.PathPoint(12.8, 11.3);
            d.PathPoint(17, 15.5);
            d.PathPoint(21.2, 11.3);
            d.Stroke(color, 2.4, false, true);
            d.Restore();
        }

        private static readonly int[] Sides = { 3, 4, 4, 5, 6, 8 };

        /// <summary>The glyph for a body's shape (an index into Looks.ShapeNames), or a circle for those with none: you.</summary>
        public static void Shape(UiDraw d, int shape, double x, double y, double size, uint color)
        {
            Into(d, x, y, size, 20);
            if (shape == Looks.Pillar)
            {
                // A tall box, seen from the side.
                d.FillRect(5.8, 1.4, 8.4, 17.2, color);
                d.Restore();
                return;
            }
            if (shape < 0 || shape >= Sides.Length)
            {
                d.FillCircle(10, 10, 7.2, color);
                d.Restore();
                return;
            }
            // triangle, square, diamond, pentagon, hexagon, octagon: as the particle shader numbers them.
            int sides = Sides[shape];
            // A corner points straight up, except on the square, which sits flat.
            double turn = shape == 1 ? Math.PI / 4 : 0;
            double r = sides == 3 ? 8.6 : 8.0;
            double cy = sides == 3 ? 11.4 : 10.0;
            for (int i = 0; i < sides; i++)
            {
                double a = turn + (double)i / sides * Math.PI * 2;
                d.PathPoint(10 + Math.Sin(a) * r, cy - Math.Cos(a) * r);
            }
            d.Fill(color);
            d.Restore();
        }
    }
}
