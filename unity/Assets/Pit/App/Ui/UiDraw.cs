// The pen everything on screen is drawn with: shapes and text in, triangles out.
//
// Whoever draws works in points (the lengths the Mac version's layouts were written in) and in
// whatever frame they have set up with Translate, Scale and the rest; what goes into the list is in
// pixels. Nothing downstream smooths an edge, so every shape carries its own: a fringe one pixel
// wide round its outline, fading to nothing, which is all that anti-aliasing is. Text is quads cut
// from the font's atlas at the size the screen will show it, set on whole pixels where it can be.
//
// Nothing here allocates once its scratch arrays have grown to the size of the busiest frame.

using System;

namespace Pit.App
{
    /// <summary>Colours as the vertices carry them: bytes in memory order red, green, blue, alpha.</summary>
    public static class UiColor
    {
        public const uint White = 0xffffffff;
        public const uint Black = 0xff000000;
        public const uint Clear = 0x00000000;

        private static uint Byte(double v)
        {
            double r = Math.Floor(v + 0.5);
            return (uint)(r < 0 ? 0 : r > 255 ? 255 : r);
        }

        /// <summary>Red, green and blue as 0...255, alpha as 0...1: the way a style sheet writes them.</summary>
        public static uint Rgba(double r, double g, double b, double a = 1)
        {
            return Byte(r) | Byte(g) << 8 | Byte(b) << 16 | Byte(a * 255) << 24;
        }

        /// <summary>0xRRGGBB, and how solid.</summary>
        public static uint Hex(uint hex, double a = 1)
        {
            return ((hex >> 16) & 255) | ((hex >> 8) & 255) << 8 | (hex & 255) << 16 | Byte(a * 255) << 24;
        }

        /// <summary>The same colour, `k` times as solid.</summary>
        public static uint Fade(uint c, double k)
        {
            if (k >= 1) return c;
            return (c & 0x00ffffff) | Byte((c >> 24) * (k < 0 ? 0 : k)) << 24;
        }

        public static uint Mix(uint a, uint b, double t)
        {
            if (t <= 0) return a;
            if (t >= 1) return b;
            uint r = Byte((a & 255) + ((double)(b & 255) - (a & 255)) * t);
            uint g = Byte(((a >> 8) & 255) + ((double)((b >> 8) & 255) - ((a >> 8) & 255)) * t);
            uint bl = Byte(((a >> 16) & 255) + ((double)((b >> 16) & 255) - ((a >> 16) & 255)) * t);
            uint al = Byte((a >> 24) + ((double)(b >> 24) - (a >> 24)) * t);
            return r | g << 8 | bl << 16 | al << 24;
        }

        /// <summary>A colour made brighter, the way SwiftUI's brightness does it: so much added to each of the three.</summary>
        public static uint Brighten(uint c, double by)
        {
            double add = by * 255;
            return Byte((c & 255) + add) | Byte(((c >> 8) & 255) + add) << 8 | Byte(((c >> 16) & 255) + add) << 16 | (c & 0xff000000);
        }
    }

    /// <summary>
    /// How a line of the system face is set: so far from the top of the line down to the baseline, and
    /// so far again below it (each to a whole point). Layouts are worked out from these rather than
    /// from the font in hand, so that everything sits where the Mac version puts it whatever the font.
    /// </summary>
    public static class UiType
    {
        public static double Asc(double px)
        {
            return Math.Floor(px * 0.952 + 0.5);
        }

        public static double Desc(double px)
        {
            return Math.Floor(px * 0.241 + 0.5);
        }

        public static double LineH(double px)
        {
            return Asc(px) + Desc(px);
        }

        /// <summary>Where the baseline falls in a line squeezed (or stretched) to `height`.</summary>
        public static double BaseIn(double px, double height)
        {
            return (height - LineH(px)) / 2 + Asc(px);
        }
    }

    public sealed class UiDraw
    {
        private DrawList list;
        private IUiFont font;
        /// <summary>Pixels to the point.</summary>
        public double PixelScale { get; private set; }

        // Where a point goes: x' = ta x + tc y + tx, y' = tb x + td y + ty.
        private double ta, tb, tc, td, tx, ty;
        private double opacity;
        /// <summary>Nothing has been turned or stretched: points are pixels times the scale, and a shift. Text can sit on whole pixels.</summary>
        private bool plain;
        private const int StateSize = 7;
        private readonly double[] states = new double[StateSize * 32];
        private int depth;

        // The outline being built, in pixels.
        private double[] px = new double[512];
        private double[] py = new double[512];
        private int pn;
        // Scratch for the same: each edge's way out, and a second outline to cut into.
        private double[] nx = new double[512];
        private double[] ny = new double[512];
        private double[] qx = new double[512];
        private double[] qy = new double[512];

        // What an outline is filled with: one colour, or one fading into another along a line.
        private bool graded;
        /// <summary>The second colour is in the middle, with the first at both ends: a streak of light.</summary>
        private bool mirrored;
        private uint paintA, paintB;
        private double gradX, gradY, gradDx, gradDy;

        // What text is standing on, if anything: see SetShadow.
        private bool shadowOn;
        private double shadowBlur, shadowDrop, shadowStrength;
        private uint shadowColor;
        /// <summary>
        /// Text sits on whole pixels, which keeps it sharp. Switch this off for words that move with
        /// the world (a name over somebody's head), which would otherwise go along in steps.
        /// </summary>
        public bool SnapText = true;

        // Clipping: each level is a rectangle in pixels, and where in the list its triangles start.
        private readonly double[] clipRects = new double[4 * 8];
        private readonly int[] clipStarts = new int[8];
        private int clipDepth;
        private int[] clipScratch = new int[4096];
        private readonly UiVertex[] polyA = new UiVertex[12];
        private readonly UiVertex[] polyB = new UiVertex[12];

        public void Begin(DrawList drawList, IUiFont uiFont, double pixelsPerPoint)
        {
            list = drawList;
            font = uiFont;
            PixelScale = pixelsPerPoint > 0 ? pixelsPerPoint : 1;
            ta = PixelScale;
            tb = 0;
            tc = 0;
            td = PixelScale;
            tx = 0;
            ty = 0;
            opacity = 1;
            plain = true;
            depth = 0;
            clipDepth = 0;
            pn = 0;
            graded = false;
            mirrored = false;
            shadowOn = false;
            SnapText = true;
        }

        // ------------------------------------------------------------------------------------
        // The frame things are drawn in

        public void Save()
        {
            int o = depth * StateSize;
            if (o + StateSize > states.Length) return;
            states[o] = ta;
            states[o + 1] = tb;
            states[o + 2] = tc;
            states[o + 3] = td;
            states[o + 4] = tx;
            states[o + 5] = ty;
            states[o + 6] = opacity;
            depth++;
        }

        public void Restore()
        {
            if (depth == 0) return;
            depth--;
            int o = depth * StateSize;
            ta = states[o];
            tb = states[o + 1];
            tc = states[o + 2];
            td = states[o + 3];
            tx = states[o + 4];
            ty = states[o + 5];
            opacity = states[o + 6];
            Settle();
        }

        private void Settle()
        {
            plain = tb == 0 && tc == 0 && ta == PixelScale && td == PixelScale;
        }

        public void Translate(double x, double y)
        {
            tx += ta * x + tc * y;
            ty += tb * x + td * y;
        }

        public void Scale(double sx, double sy)
        {
            ta *= sx;
            tb *= sx;
            tc *= sy;
            td *= sy;
            Settle();
        }

        public void Scale(double k)
        {
            Scale(k, k);
        }

        /// <summary>Turn by so many radians (clockwise, as the screen has it).</summary>
        public void Rotate(double radians)
        {
            double c = Math.Cos(radians);
            double s = Math.Sin(radians);
            double a = ta * c + tc * s;
            double b = tb * c + td * s;
            double cc = -ta * s + tc * c;
            double d = -tb * s + td * c;
            ta = a;
            tb = b;
            tc = cc;
            td = d;
            Settle();
        }

        /// <summary>Lean: every point moves across by `k` times how far down it is.</summary>
        public void SkewX(double k)
        {
            tc += ta * k;
            td += tb * k;
            Settle();
        }

        /// <summary>Everything drawn from here on (until Restore) is this many times as solid as it would have been.</summary>
        public void Opacity(double k)
        {
            opacity *= k < 0 ? 0 : k > 1 ? 1 : k;
        }

        public double CurrentOpacity
        {
            get { return opacity; }
        }

        private uint Tint(uint c)
        {
            return opacity >= 1 ? c : UiColor.Fade(c, opacity);
        }

        /// <summary>How many pixels a point's length comes to in the current frame.</summary>
        private double Stretch
        {
            get
            {
                double det = ta * td - tb * tc;
                return Math.Sqrt(det < 0 ? -det : det);
            }
        }

        // ------------------------------------------------------------------------------------
        // Triangles

        private int Vertex(double x, double y, uint color)
        {
            int i = list.VertexCount++;
            list.Vertices[i].X = (float)x;
            list.Vertices[i].Y = (float)y;
            list.Vertices[i].Z = 0;
            list.Vertices[i].Color = color;
            list.Vertices[i].U = -1;
            list.Vertices[i].V = 0;
            return i;
        }

        private void Triangle(int a, int b, int c)
        {
            int i = list.IndexCount;
            list.Indices[i] = a;
            list.Indices[i + 1] = b;
            list.Indices[i + 2] = c;
            list.IndexCount = i + 3;
        }

        // ------------------------------------------------------------------------------------
        // Outlines

        public void PathClear()
        {
            pn = 0;
        }

        private void Grow(int n)
        {
            if (n <= px.Length) return;
            int size = px.Length * 2;
            while (size < n) size *= 2;
            Array.Resize(ref px, size);
            Array.Resize(ref py, size);
            Array.Resize(ref nx, size);
            Array.Resize(ref ny, size);
            Array.Resize(ref qx, size);
            Array.Resize(ref qy, size);
        }

        private void PixelPoint(double x, double y)
        {
            // (The same place twice over has no direction to it, and an edge needs one.)
            if (pn > 0)
            {
                double dx = x - px[pn - 1];
                double dy = y - py[pn - 1];
                if (dx * dx + dy * dy < 1e-6) return;
            }
            if (pn == px.Length) Grow(pn + 1);
            px[pn] = x;
            py[pn] = y;
            pn++;
        }

        public void PathPoint(double x, double y)
        {
            PixelPoint(ta * x + tc * y + tx, tb * x + td * y + ty);
        }

        /// <summary>How many straight pieces a quarter turn of this radius takes to look round.</summary>
        private int QuarterSteps(double radius)
        {
            double r = radius * Stretch;
            if (r < 0.5) return 1;
            // (Never further than a fifth of a pixel from the true curve.)
            double step = Math.Acos(1 - 0.2 / r);
            int n = (int)Math.Ceiling(Math.PI / 2 / step);
            return n < 2 ? 2 : n > 24 ? 24 : n;
        }

        /// <summary>Part of a circle, from one angle to another (radians; 0 is to the right, and they grow clockwise).</summary>
        public void PathArc(double cx, double cy, double radius, double from, double to)
        {
            double sweep = to - from;
            int n = (int)Math.Ceiling(Math.Abs(sweep) / (Math.PI / 2) * QuarterSteps(radius));
            if (n < 1) n = 1;
            for (int i = 0; i <= n; i++)
            {
                double a = from + sweep * i / n;
                PathPoint(cx + Math.Cos(a) * radius, cy + Math.Sin(a) * radius);
            }
        }

        public void PathCircle(double cx, double cy, double radius)
        {
            int n = QuarterSteps(radius) * 4;
            for (int i = 0; i < n; i++)
            {
                double a = Math.PI * 2 * i / n;
                PathPoint(cx + Math.Cos(a) * radius, cy + Math.Sin(a) * radius);
            }
        }

        public void PathRect(double x, double y, double w, double h)
        {
            PathPoint(x, y);
            PathPoint(x + w, y);
            PathPoint(x + w, y + h);
            PathPoint(x, y + h);
        }

        /// <summary>A box with its corners rounded off, going clockwise from the left end of its top edge.</summary>
        public void PathRoundRect(double x, double y, double w, double h, double radius)
        {
            double r = Math.Min(radius, Math.Min(w, h) / 2);
            if (r <= 0 || r * Stretch < 0.5)
            {
                PathRect(x, y, w, h);
                return;
            }
            double q = Math.PI / 2;
            PathArc(x + w - r, y + r, r, -q, 0);
            PathArc(x + w - r, y + h - r, r, 0, q);
            PathArc(x + r, y + h - r, r, q, 2 * q);
            PathArc(x + r, y + r, r, 2 * q, 3 * q);
        }

        /// <summary>A curve from where the outline has got to (x0, y0), by way of two control points.</summary>
        public void PathCubic(double x0, double y0, double x1, double y1, double x2, double y2, double x3, double y3, int steps = 8)
        {
            for (int i = 1; i <= steps; i++)
            {
                double t = (double)i / steps;
                double u = 1 - t;
                double a = u * u * u;
                double b = 3 * u * u * t;
                double c = 3 * u * t * t;
                double d = t * t * t;
                PathPoint(a * x0 + b * x1 + c * x2 + d * x3, a * y0 + b * y1 + c * y2 + d * y3);
            }
        }

        /// <summary>Keep only the part of the outline (which must bulge outwards everywhere) on the near side of a line: where kx x + ky y is no more than `limit`, in pixels.</summary>
        private void CutPixels(double kx, double ky, double limit)
        {
            int n = pn;
            if (n < 3) return;
            Grow(n * 2 + 4);
            int m = 0;
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                double di = kx * px[i] + ky * py[i] - limit;
                double dj = kx * px[j] + ky * py[j] - limit;
                if (di <= 0)
                {
                    qx[m] = px[i];
                    qy[m] = py[i];
                    m++;
                }
                if ((di < 0 && dj > 0) || (di > 0 && dj < 0))
                {
                    double t = di / (di - dj);
                    qx[m] = px[i] + (px[j] - px[i]) * t;
                    qy[m] = py[i] + (py[j] - py[i]) * t;
                    m++;
                }
            }
            pn = 0;
            for (int i = 0; i < m; i++) PixelPoint(qx[i], qy[i]);
        }

        /// <summary>Keep the part of the outline to the left of x (in an upright frame).</summary>
        public void PathKeepLeft(double x)
        {
            CutPixels(ta >= 0 ? 1 : -1, 0, (ta >= 0 ? 1 : -1) * (ta * x + tx));
        }

        /// <summary>Keep the part of the outline below y (in an upright frame).</summary>
        public void PathKeepBelow(double y)
        {
            CutPixels(0, td >= 0 ? -1 : 1, (td >= 0 ? -1 : 1) * (td * y + ty));
        }

        // ------------------------------------------------------------------------------------
        // Filling and stroking

        private uint ColorAt(double x, double y)
        {
            if (!graded) return paintA;
            double t = (x - gradX) * gradDx + (y - gradY) * gradDy;
            if (mirrored) t = 1 - Math.Abs(2 * t - 1);
            return UiColor.Mix(paintA, paintB, t);
        }

        /// <summary>Fill the outline with one colour. The outline must bulge outwards everywhere, or at least be all in view from its first point.</summary>
        public void Fill(uint color)
        {
            graded = false;
            paintA = Tint(color);
            FillCore(0, 0, 0);
            pn = 0;
        }

        /// <summary>Fill an outline that is all in view from (cx, cy): a heart, a bolt of lightning.</summary>
        public void FillAbout(double cx, double cy, uint color)
        {
            graded = false;
            paintA = Tint(color);
            FillCore(1, ta * cx + tc * cy + tx, tb * cx + td * cy + ty);
            pn = 0;
        }

        /// <summary>
        /// Fill the outline with one colour at (x0, y0) fading into another by (x1, y1). With `mirror`,
        /// the second colour is half way along and it is back to the first by the end. With `ladder`,
        /// the outline is taken as rungs (its first corner across from its last, its second from the
        /// last but one, and so on): give it a corner on each side wherever the fading starts, stops or
        /// turns, and the colours are right all the way across.
        /// </summary>
        public void FillLinear(double x0, double y0, uint c0, double x1, double y1, uint c1, bool ladder = false, bool mirror = false)
        {
            double ax = ta * x0 + tc * y0 + tx;
            double ay = tb * x0 + td * y0 + ty;
            double bx = ta * x1 + tc * y1 + tx;
            double by = tb * x1 + td * y1 + ty;
            double dx = bx - ax;
            double dy = by - ay;
            double len2 = dx * dx + dy * dy;
            graded = len2 > 1e-9;
            paintA = Tint(c0);
            paintB = Tint(c1);
            gradX = ax;
            gradY = ay;
            gradDx = graded ? dx / len2 : 0;
            gradDy = graded ? dy / len2 : 0;
            mirrored = mirror;
            FillCore(ladder ? 2 : 0, 0, 0);
            graded = false;
            mirrored = false;
            pn = 0;
        }

        /// <summary>`how`: 0, a fan from the first corner; 1, a fan about (cx, cy); 2, rungs of a ladder.</summary>
        private void FillCore(int how, double cx, double cy)
        {
            int n = pn;
            // (Closed by coming back to where it started: that point is only wanted once.)
            if (n > 1)
            {
                double dx = px[0] - px[n - 1];
                double dy = py[0] - py[n - 1];
                if (dx * dx + dy * dy < 1e-6) n--;
            }
            if (n < 3) return;

            double area = 0;
            for (int i = 0; i < n; i++)
            {
                int j = i + 1 == n ? 0 : i + 1;
                area += px[i] * py[j] - px[j] * py[i];
            }
            double sign = area >= 0 ? 1 : -1;
            // Which way is out, across each edge.
            for (int i = 0; i < n; i++)
            {
                int j = i + 1 == n ? 0 : i + 1;
                double dx = px[j] - px[i];
                double dy = py[j] - py[i];
                double len = Math.Sqrt(dx * dx + dy * dy);
                nx[i] = sign * dy / len;
                ny[i] = -sign * dx / len;
            }

            list.Reserve(n * 2 + 1, n * 9 + 3);
            int first = list.VertexCount;
            const double half = 0.5;
            for (int i = 0; i < n; i++)
            {
                int k = i == 0 ? n - 1 : i - 1;
                // Each corner moves along the mean of its two edges' ways out, by enough to shift both edges half a pixel.
                double mx = (nx[k] + nx[i]) * 0.5;
                double my = (ny[k] + ny[i]) * 0.5;
                double d2 = mx * mx + my * my;
                if (d2 > 1e-6)
                {
                    double inv = 1 / d2;
                    if (inv > 100) inv = 100;
                    mx *= inv;
                    my *= inv;
                }
                mx *= half;
                my *= half;
                uint c = ColorAt(px[i], py[i]);
                Vertex(px[i] - mx, py[i] - my, c);
                Vertex(px[i] + mx, py[i] + my, c & 0x00ffffff);
            }
            if (how == 1)
            {
                int centre = Vertex(cx, cy, ColorAt(cx, cy));
                for (int i = 0; i < n; i++)
                {
                    int j = i + 1 == n ? 0 : i + 1;
                    Triangle(centre, first + i * 2, first + j * 2);
                }
            }
            else if (how == 2)
            {
                for (int i = 0; i + 1 < n - 1 - i; i++)
                {
                    int a = first + i * 2;
                    int b = first + (n - 1 - i) * 2;
                    if (i + 1 == n - 2 - i)
                    {
                        Triangle(a, a + 2, b);
                        break;
                    }
                    Triangle(a, a + 2, b - 2);
                    Triangle(a, b - 2, b);
                }
            }
            else
            {
                for (int i = 2; i < n; i++) Triangle(first, first + (i - 1) * 2, first + i * 2);
            }
            for (int i = 0; i < n; i++)
            {
                int j = i + 1 == n ? 0 : i + 1;
                int a = first + i * 2;
                int b = first + j * 2;
                Triangle(a, b, b + 1);
                Triangle(a, b + 1, a + 1);
            }
        }

        /// <summary>Draw along the outline with a pen so many points wide. `closed` joins its end to its start.</summary>
        public void Stroke(uint color, double width, bool closed, bool roundEnds = false)
        {
            double w = width * Stretch;
            StrokeCore(Tint(color), w, closed);
            if (roundEnds && !closed && pn >= 2 && w > 1.5)
            {
                double ax = px[0];
                double ay = py[0];
                double bx = px[pn - 1];
                double by = py[pn - 1];
                PixelDisc(ax, ay, w / 2, Tint(color));
                PixelDisc(bx, by, w / 2, Tint(color));
            }
            pn = 0;
        }

        private void PixelDisc(double cx, double cy, double r, uint tinted)
        {
            pn = 0;
            int n = r < 2 ? 8 : r < 6 ? 12 : 20;
            for (int i = 0; i < n; i++)
            {
                double a = Math.PI * 2 * i / n;
                PixelPoint(cx + Math.Cos(a) * r, cy + Math.Sin(a) * r);
            }
            graded = false;
            paintA = tinted;
            FillCore(0, 0, 0);
            pn = 0;
        }

        private void StrokeCore(uint tinted, double w, bool closed)
        {
            int n = pn;
            if (closed && n > 2)
            {
                double dx = px[0] - px[n - 1];
                double dy = py[0] - py[n - 1];
                if (dx * dx + dy * dy < 1e-6) n--;
            }
            if (n < 2 || w <= 0) return;
            if (n == 2) closed = false;
            // The full strength of the pen down the middle, and a pixel either side for it to fade out over.
            double core;
            uint c = tinted;
            if (w >= 1)
            {
                core = (w - 1) * 0.5;
            }
            else
            {
                core = 0;
                c = UiColor.Fade(c, w);
            }
            uint c0 = c & 0x00ffffff;
            double outer = core + 1;

            // Each edge's own sideways.
            int edges = closed ? n : n - 1;
            for (int i = 0; i < edges; i++)
            {
                int j = i + 1 == n ? 0 : i + 1;
                double dx = px[j] - px[i];
                double dy = py[j] - py[i];
                double len = Math.Sqrt(dx * dx + dy * dy);
                nx[i] = dy / len;
                ny[i] = -dx / len;
            }

            list.Reserve(n * 4, edges * 18);
            int first = list.VertexCount;
            for (int i = 0; i < n; i++)
            {
                double mx;
                double my;
                bool hasBefore = closed || i > 0;
                bool hasAfter = closed || i < n - 1;
                int before = i == 0 ? n - 1 : i - 1;
                if (hasBefore && hasAfter)
                {
                    // A corner: far enough out along the two edges' mean that both keep their width (within reason, for a sharp one).
                    double d = 1 + nx[before] * nx[i] + ny[before] * ny[i];
                    if (d < 0.25) d = 0.25;
                    mx = (nx[before] + nx[i]) / d;
                    my = (ny[before] + ny[i]) / d;
                }
                else if (hasAfter)
                {
                    mx = nx[i];
                    my = ny[i];
                }
                else
                {
                    mx = nx[before];
                    my = ny[before];
                }
                Vertex(px[i] + mx * outer, py[i] + my * outer, c0);
                Vertex(px[i] + mx * core, py[i] + my * core, c);
                Vertex(px[i] - mx * core, py[i] - my * core, c);
                Vertex(px[i] - mx * outer, py[i] - my * outer, c0);
            }
            for (int i = 0; i < edges; i++)
            {
                int j = i + 1 == n ? 0 : i + 1;
                int a = first + i * 4;
                int b = first + j * 4;
                for (int k = 0; k < 3; k++)
                {
                    if (k == 1 && core <= 0) continue;
                    Triangle(a + k, b + k, b + k + 1);
                    Triangle(a + k, b + k + 1, a + k + 1);
                }
            }
        }

        // ------------------------------------------------------------------------------------
        // Shapes

        public void FillRect(double x, double y, double w, double h, uint color)
        {
            if (w <= 0 || h <= 0) return;
            pn = 0;
            PathRect(x, y, w, h);
            Fill(color);
        }

        /// <summary>A rectangle with hard edges on whole pixels: for the crosshair, which is all thin bars.</summary>
        public void FillRectCrisp(double x, double y, double w, double h, uint color)
        {
            double x0 = Math.Floor(ta * x + tx + 0.5);
            double y0 = Math.Floor(td * y + ty + 0.5);
            double x1 = Math.Floor(ta * (x + w) + tx + 0.5);
            double y1 = Math.Floor(td * (y + h) + ty + 0.5);
            if (x1 <= x0 || y1 <= y0) return;
            list.Reserve(4, 6);
            uint c = Tint(color);
            int a = Vertex(x0, y0, c);
            Vertex(x1, y0, c);
            Vertex(x1, y1, c);
            Vertex(x0, y1, c);
            Triangle(a, a + 1, a + 2);
            Triangle(a, a + 2, a + 3);
        }

        public void FillRoundRect(double x, double y, double w, double h, double radius, uint color)
        {
            if (w <= 0 || h <= 0) return;
            pn = 0;
            PathRoundRect(x, y, w, h, radius);
            Fill(color);
        }

        /// <summary>The rim of a rounded box, drawn just inside its edge.</summary>
        public void StrokeRoundRect(double x, double y, double w, double h, double radius, uint color, double width)
        {
            double half = width / 2;
            if (w <= width || h <= width) return;
            pn = 0;
            PathRoundRect(x + half, y + half, w - width, h - width, Math.Max(0, radius - half));
            Stroke(color, width, true);
        }

        /// <summary>A rounded box filled with one colour and rimmed (inside its edge) with another.</summary>
        public void Box(double x, double y, double w, double h, double radius, uint fill, uint border, double width)
        {
            FillRoundRect(x, y, w, h, radius, fill);
            if ((border >> 24) != 0 && width > 0) StrokeRoundRect(x, y, w, h, radius, border, width);
        }

        public void FillCircle(double cx, double cy, double radius, uint color)
        {
            pn = 0;
            PathCircle(cx, cy, radius);
            Fill(color);
        }

        /// <summary>A ring: a circle drawn with a pen so wide, centred on the radius given.</summary>
        public void StrokeCircle(double cx, double cy, double radius, uint color, double width)
        {
            pn = 0;
            PathCircle(cx, cy, radius);
            Stroke(color, width, true);
        }

        public void Line(double x0, double y0, double x1, double y1, uint color, double width, bool roundEnds = false)
        {
            pn = 0;
            PathPoint(x0, y0);
            PathPoint(x1, y1);
            Stroke(color, width, false, roundEnds);
        }

        /// <summary>
        /// Light round the outside of a rounded box, as a blurred shadow of it would be (and none of it
        /// over the box itself): half strength at the edge, gone by about `blur` points out.
        /// </summary>
        public void Glow(double x, double y, double w, double h, double radius, uint color, double blur, double strength = 1)
        {
            if (blur <= 0 || strength <= 0) return;
            double r = Math.Min(radius, Math.Min(w, h) / 2);
            const int Corner = 6;
            const int Round = (Corner + 1) * 4;
            const int Layers = 6;
            list.Reserve(Round * Layers, Round * (Layers - 1) * 6);
            int first = list.VertexCount;
            uint c = Tint(UiColor.Fade(color, strength));
            for (int layer = 0; layer < Layers; layer++)
            {
                // How far out, as a fraction of the blur, and how much of the light is left by there.
                double d = blur * GlowOut[layer];
                uint cl = UiColor.Fade(c, GlowLeft[layer]);
                for (int corner = 0; corner < 4; corner++)
                {
                    double ox = corner == 0 || corner == 1 ? x + w - r : x + r;
                    double oy = corner == 1 || corner == 2 ? y + h - r : y + r;
                    for (int i = 0; i <= Corner; i++)
                    {
                        double a = (corner - 1) * Math.PI / 2 + Math.PI / 2 * i / Corner;
                        double vx = ox + Math.Cos(a) * (r + d);
                        double vy = oy + Math.Sin(a) * (r + d);
                        Vertex(ta * vx + tc * vy + tx, tb * vx + td * vy + ty, cl);
                    }
                }
            }
            for (int layer = 0; layer + 1 < Layers; layer++)
            {
                int a = first + layer * Round;
                int b = a + Round;
                for (int i = 0; i < Round; i++)
                {
                    int j = i + 1 == Round ? 0 : i + 1;
                    Triangle(a + i, a + j, b + j);
                    Triangle(a + i, b + j, b + i);
                }
            }
        }

        private static readonly double[] GlowOut = { 0, 0.25, 0.5, 0.75, 1.0, 1.35 };
        private static readonly double[] GlowLeft = { 0.5, 0.31, 0.16, 0.067, 0.023, 0 };

        /// <summary>
        /// Rings of colour about a point, out to (rx, ry): `stops` are fractions of the way out, with a
        /// colour at each. Inside the first it is the first colour; past the last, nothing is drawn.
        /// </summary>
        public void FillRadial(double cx, double cy, double rx, double ry, double[] stops, uint[] colors, int count)
        {
            const int Around = 64;
            list.Reserve(1 + Around * count, Around * 3 + Around * (count - 1) * 6);
            int centre = -1;
            if (stops[0] > 0 && (colors[0] >> 24) != 0) centre = Vertex(ta * cx + tc * cy + tx, tb * cx + td * cy + ty, Tint(colors[0]));
            int first = list.VertexCount;
            for (int s = 0; s < count; s++)
            {
                uint c = Tint(colors[s]);
                for (int i = 0; i < Around; i++)
                {
                    double a = Math.PI * 2 * i / Around;
                    double vx = cx + Math.Cos(a) * rx * stops[s];
                    double vy = cy + Math.Sin(a) * ry * stops[s];
                    Vertex(ta * vx + tc * vy + tx, tb * vx + td * vy + ty, c);
                }
            }
            for (int i = 0; i < Around; i++)
            {
                int j = i + 1 == Around ? 0 : i + 1;
                if (centre >= 0) Triangle(centre, first + i, first + j);
                for (int s = 0; s + 1 < count; s++)
                {
                    int a = first + s * Around;
                    int b = a + Around;
                    Triangle(a + i, a + j, b + j);
                    Triangle(a + i, b + j, b + i);
                }
            }
        }

        // ------------------------------------------------------------------------------------
        // Text

        private int PixelSize(double size)
        {
            int ps = (int)Math.Floor(size * PixelScale + 0.5);
            return ps < 1 ? 1 : ps;
        }

        private const string Digits = "0123456789";

        /// <summary>
        /// Set part of a string as quads about the origin (their corners are pixels from the start of
        /// the baseline, to be put in place afterwards), and say how wide that came to, in pixels.
        /// Figures are all given the width of a nought, so that nothing shuffles as they tick.
        /// </summary>
        private double Run(string s, int start, int count, int ps, bool bold, double track, bool emit, double startAt)
        {
            double pen = startAt;
            double digit = -1;
            if (emit) list.Reserve(count * 4, count * 6);
            for (int i = start; i < start + count; i++)
            {
                char ch = s[i];
                UiGlyph g;
                bool drawn = font.Glyph(ch, ps, bold, out g);
                double adv = g.Advance;
                double shift = 0;
                if (ch >= '0' && ch <= '9')
                {
                    if (digit < 0)
                    {
                        font.Request(Digits, ps, bold);
                        UiGlyph zero;
                        font.Glyph('0', ps, bold, out zero);
                        digit = zero.Advance;
                    }
                    shift = (digit - adv) * 0.5;
                    adv = digit;
                }
                if (drawn && emit)
                {
                    int v = list.VertexCount;
                    list.VertexCount = v + 4;
                    UiVertex[] vs = list.Vertices;
                    float x0 = (float)(pen + shift) + g.X0;
                    float x1 = (float)(pen + shift) + g.X1;
                    vs[v].X = x0;
                    vs[v].Y = g.Y0;
                    vs[v].U = g.U0;
                    vs[v].V = g.V0;
                    vs[v + 1].X = x1;
                    vs[v + 1].Y = g.Y0;
                    vs[v + 1].U = g.U1;
                    vs[v + 1].V = g.V1;
                    vs[v + 2].X = x1;
                    vs[v + 2].Y = g.Y1;
                    vs[v + 2].U = g.U2;
                    vs[v + 2].V = g.V2;
                    vs[v + 3].X = x0;
                    vs[v + 3].Y = g.Y1;
                    vs[v + 3].U = g.U3;
                    vs[v + 3].V = g.V3;
                    Triangle(v, v + 1, v + 2);
                    Triangle(v, v + 2, v + 3);
                }
                pen += adv + track;
            }
            // (The gap after the last letter is not part of the word: it would push it off centre.)
            if (count > 0) pen -= track;
            return pen;
        }

        /// <summary>Put quads set by Run where they belong: the start of their baseline at (x, baseline), less `shift` pixels.</summary>
        private void Place(int first, double x, double baseline, double shift, uint tinted)
        {
            UiVertex[] vs = list.Vertices;
            int end = list.VertexCount;
            if (plain)
            {
                float ox = (float)(tx + x * PixelScale - shift);
                float oy = (float)(ty + baseline * PixelScale);
                if (SnapText)
                {
                    ox = (float)Math.Floor(ox + 0.5);
                    oy = (float)Math.Floor(oy + 0.5);
                }
                for (int i = first; i < end; i++)
                {
                    vs[i].X += ox;
                    vs[i].Y += oy;
                    vs[i].Z = 0;
                    vs[i].Color = tinted;
                }
                return;
            }
            double inv = 1 / PixelScale;
            for (int i = first; i < end; i++)
            {
                double lx = x + (vs[i].X - shift) * inv;
                double ly = baseline + vs[i].Y * inv;
                vs[i].X = (float)(ta * lx + tc * ly + tx);
                vs[i].Y = (float)(tb * lx + td * ly + ty);
                vs[i].Z = 0;
                vs[i].Color = tinted;
            }
        }

        /// <summary>The same quads again, moved (by points) and in another colour.</summary>
        private void Again(int first, int count, double dx, double dy, uint tinted)
        {
            list.Reserve(count, count / 4 * 6);
            UiVertex[] vs = list.Vertices;
            float ox = (float)(ta * dx + tc * dy);
            float oy = (float)(tb * dx + td * dy);
            int at = list.VertexCount;
            for (int i = 0; i < count; i++)
            {
                vs[at + i] = vs[first + i];
                vs[at + i].X += ox;
                vs[at + i].Y += oy;
                vs[at + i].Color = tinted;
            }
            list.VertexCount = at + count;
            for (int i = 0; i < count; i += 4)
            {
                Triangle(at + i, at + i + 1, at + i + 2);
                Triangle(at + i, at + i + 2, at + i + 3);
            }
        }

        /// <summary>
        /// From here on (until ClearShadow) text stands off whatever is behind it: a dark copy
        /// underneath, spread about by `blur` points and dropped by `drop`, as a style sheet's
        /// text-shadow would have it.
        /// </summary>
        public void SetShadow(double blur, double drop, double strength = 1, uint color = UiColor.Black)
        {
            shadowOn = true;
            shadowBlur = blur;
            shadowDrop = drop;
            shadowStrength = strength;
            shadowColor = color;
        }

        public void ClearShadow()
        {
            shadowOn = false;
        }

        /// <summary>
        /// Put a shadow under words that have just been set and placed. The shadow is four soft copies
        /// about a point a little below; they have to be drawn first, so the first set of quads
        /// becomes one of them, and the words themselves are the last copy made.
        /// </summary>
        private void Shade(int first, uint tinted)
        {
            int count = list.VertexCount - first;
            if (!shadowOn || count == 0) return;
            double e = shadowBlur * 0.35;
            uint dark = Tint(UiColor.Fade(shadowColor, 0.3 * shadowStrength));
            Again(first, count, e, shadowDrop - e, dark);
            Again(first, count, -e, shadowDrop + e, dark);
            Again(first, count, e, shadowDrop + e, dark);
            Again(first, count, 0, 0, tinted);
            UiVertex[] vs = list.Vertices;
            float ox = (float)(ta * -e + tc * (shadowDrop - e));
            float oy = (float)(tb * -e + td * (shadowDrop - e));
            for (int i = first; i < first + count; i++)
            {
                vs[i].X += ox;
                vs[i].Y += oy;
                vs[i].Color = dark;
            }
        }

        /// <summary>How wide a string sets, in points. `tracking` is extra space between letters, in ems.</summary>
        public double TextWidth(string s, double size, bool bold, double tracking = 0)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            int ps = PixelSize(size);
            font.Request(s, ps, bold);
            return Run(s, 0, s.Length, ps, bold, tracking * size * PixelScale, false, 0) / PixelScale;
        }

        /// <summary>
        /// Set a string with its baseline at `baseline`: its left end at x, or (align 0.5, 1) its middle
        /// or right end. Returns how wide it was, in points.
        /// </summary>
        public double Text(string s, double x, double baseline, double size, bool bold, uint color, double align = 0, double tracking = 0)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            int ps = PixelSize(size);
            font.Request(s, ps, bold);
            int first = list.VertexCount;
            double w = Run(s, 0, s.Length, ps, bold, tracking * size * PixelScale, true, 0);
            uint tinted = Tint(color);
            Place(first, x, baseline, w * align, tinted);
            Shade(first, tinted);
            return w / PixelScale;
        }

        private const string Ellipsis = "…";

        /// <summary>Set a string from x, cut short with an ellipsis if it would run past `room` points.</summary>
        public double TextFit(string s, double x, double baseline, double size, bool bold, uint color, double room, double tracking = 0)
        {
            if (string.IsNullOrEmpty(s) || room <= 0) return 0;
            int ps = PixelSize(size);
            font.Request(s, ps, bold);
            double track = tracking * size * PixelScale;
            double limit = room * PixelScale;
            double full = Run(s, 0, s.Length, ps, bold, track, false, 0);
            if (full <= limit) return Text(s, x, baseline, size, bold, color, 0, tracking);
            font.Request(Ellipsis, ps, bold);
            double dots = Run(Ellipsis, 0, 1, ps, bold, track, false, 0);
            int keep = s.Length;
            double w = full;
            while (keep > 0 && w + track + dots > limit)
            {
                keep--;
                w = Run(s, 0, keep, ps, bold, track, false, 0);
            }
            // (No space left hanging before the dots.)
            while (keep > 0 && s[keep - 1] == ' ') keep--;
            int first = list.VertexCount;
            double pen = keep > 0 ? Run(s, 0, keep, ps, bold, track, true, 0) + track : 0;
            pen = Run(Ellipsis, 0, 1, ps, bold, track, true, pen);
            uint tinted = Tint(color);
            Place(first, x, baseline, 0, tinted);
            Shade(first, tinted);
            return pen / PixelScale;
        }

        /// <summary>Where the next line of a paragraph ends, set no wider than `limit` pixels: [start, end), and where the line after begins.</summary>
        private void NextLine(string s, int start, int ps, bool bold, double limit, out int end, out int next)
        {
            int n = s.Length;
            int lastBreak = -1;
            int i = start;
            double w = 0;
            while (i < n)
            {
                char ch = s[i];
                if (ch == '\n')
                {
                    end = i;
                    next = i + 1;
                    return;
                }
                UiGlyph g;
                font.Glyph(ch, ps, bold, out g);
                w += g.Advance;
                if (ch == ' ') lastBreak = i;
                else if (w > limit && lastBreak >= 0)
                {
                    end = lastBreak;
                    next = lastBreak + 1;
                    return;
                }
                i++;
            }
            end = n;
            next = n;
        }

        /// <summary>How many lines a paragraph takes when set no wider than `room` points.</summary>
        public int WrapLines(string s, double size, bool bold, double room)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            int ps = PixelSize(size);
            font.Request(s, ps, bold);
            int lines = 0;
            int at = 0;
            while (at < s.Length)
            {
                int end;
                int next;
                NextLine(s, at, ps, bold, room * PixelScale, out end, out next);
                lines++;
                at = next;
            }
            return lines;
        }

        /// <summary>Set a paragraph from x, breaking at spaces to keep within `room` points; lines are `lineHeight` apart. Returns how many lines it took.</summary>
        public int TextWrap(string s, double x, double baseline, double size, bool bold, uint color, double room, double lineHeight)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            int ps = PixelSize(size);
            font.Request(s, ps, bold);
            uint tinted = Tint(color);
            int lines = 0;
            int at = 0;
            while (at < s.Length)
            {
                int end;
                int next;
                NextLine(s, at, ps, bold, room * PixelScale, out end, out next);
                int first = list.VertexCount;
                Run(s, at, end - at, ps, bold, 0, true, 0);
                Place(first, x, baseline + lines * lineHeight, 0, tinted);
                Shade(first, tinted);
                lines++;
                at = next;
            }
            return lines;
        }

        /// <summary>How far along a string (in points) the gap before each of its characters is: for a caret. `index` may be the length, for the end.</summary>
        public double CaretOffset(string s, int index, double size, bool bold)
        {
            if (string.IsNullOrEmpty(s) || index <= 0) return 0;
            int ps = PixelSize(size);
            font.Request(s, ps, bold);
            if (index > s.Length) index = s.Length;
            double w = 0;
            for (int i = 0; i < index; i++)
            {
                UiGlyph g;
                font.Glyph(s[i], ps, bold, out g);
                w += g.Advance;
            }
            return w / PixelScale;
        }

        /// <summary>Set a string exactly as typed, with no evening-out of figures, so that a caret measured by CaretOffset sits between its letters.</summary>
        public void TextPlain(string s, double x, double baseline, double size, bool bold, uint color)
        {
            if (string.IsNullOrEmpty(s)) return;
            int ps = PixelSize(size);
            font.Request(s, ps, bold);
            list.Reserve(s.Length * 4, s.Length * 6);
            int first = list.VertexCount;
            double pen = 0;
            for (int i = 0; i < s.Length; i++)
            {
                UiGlyph g;
                if (font.Glyph(s[i], ps, bold, out g))
                {
                    int v = list.VertexCount;
                    list.VertexCount = v + 4;
                    UiVertex[] vs = list.Vertices;
                    vs[v].X = (float)pen + g.X0;
                    vs[v].Y = g.Y0;
                    vs[v].U = g.U0;
                    vs[v].V = g.V0;
                    vs[v + 1].X = (float)pen + g.X1;
                    vs[v + 1].Y = g.Y0;
                    vs[v + 1].U = g.U1;
                    vs[v + 1].V = g.V1;
                    vs[v + 2].X = (float)pen + g.X1;
                    vs[v + 2].Y = g.Y1;
                    vs[v + 2].U = g.U2;
                    vs[v + 2].V = g.V2;
                    vs[v + 3].X = (float)pen + g.X0;
                    vs[v + 3].Y = g.Y1;
                    vs[v + 3].U = g.U3;
                    vs[v + 3].V = g.V3;
                    Triangle(v, v + 1, v + 2);
                    Triangle(v, v + 2, v + 3);
                }
                pen += g.Advance;
            }
            Place(first, x, baseline, 0, Tint(color));
        }

        // ------------------------------------------------------------------------------------
        // Clipping

        /// <summary>
        /// From here until PopClip, nothing shows outside this rectangle (points, in an upright frame).
        /// The triangles are cut to it when the clip is popped.
        /// </summary>
        public void PushClip(double x, double y, double w, double h)
        {
            if (clipDepth == clipStarts.Length) return;
            double x0 = ta * x + tx;
            double y0 = td * y + ty;
            double x1 = ta * (x + w) + tx;
            double y1 = td * (y + h) + ty;
            if (x1 < x0)
            {
                double t = x0;
                x0 = x1;
                x1 = t;
            }
            if (y1 < y0)
            {
                double t = y0;
                y0 = y1;
                y1 = t;
            }
            int o = clipDepth * 4;
            clipRects[o] = x0;
            clipRects[o + 1] = y0;
            clipRects[o + 2] = x1;
            clipRects[o + 3] = y1;
            clipStarts[clipDepth] = list.IndexCount;
            clipDepth++;
        }

        public void PopClip()
        {
            if (clipDepth == 0) return;
            clipDepth--;
            int o = clipDepth * 4;
            float x0 = (float)clipRects[o];
            float y0 = (float)clipRects[o + 1];
            float x1 = (float)clipRects[o + 2];
            float y1 = (float)clipRects[o + 3];
            int start = clipStarts[clipDepth];
            int count = list.IndexCount - start;
            if (count <= 0) return;
            if (clipScratch.Length < count)
            {
                int size = clipScratch.Length * 2;
                while (size < count) size *= 2;
                clipScratch = new int[size];
            }
            Array.Copy(list.Indices, start, clipScratch, 0, count);
            // Go through them again in the order they were drawn: whole ones are kept as they are, ones
            // outside dropped, and the rest cut down to the part that is inside.
            list.IndexCount = start;
            for (int t = 0; t < count; t += 3)
            {
                int ia = clipScratch[t];
                int ib = clipScratch[t + 1];
                int ic = clipScratch[t + 2];
                UiVertex a = list.Vertices[ia];
                UiVertex b = list.Vertices[ib];
                UiVertex c = list.Vertices[ic];
                float minX = Math.Min(a.X, Math.Min(b.X, c.X));
                float maxX = Math.Max(a.X, Math.Max(b.X, c.X));
                float minY = Math.Min(a.Y, Math.Min(b.Y, c.Y));
                float maxY = Math.Max(a.Y, Math.Max(b.Y, c.Y));
                if (maxX <= x0 || minX >= x1 || maxY <= y0 || minY >= y1) continue;
                if (minX >= x0 && maxX <= x1 && minY >= y0 && maxY <= y1)
                {
                    list.Reserve(0, 3);
                    Triangle(ia, ib, ic);
                    continue;
                }
                polyA[0] = a;
                polyA[1] = b;
                polyA[2] = c;
                int n = 3;
                n = CutPoly(polyA, n, polyB, 1, 0, -x0);
                n = CutPoly(polyB, n, polyA, -1, 0, x1);
                n = CutPoly(polyA, n, polyB, 0, 1, -y0);
                n = CutPoly(polyB, n, polyA, 0, -1, y1);
                if (n < 3) continue;
                list.Reserve(n, (n - 2) * 3);
                int first = list.VertexCount;
                for (int i = 0; i < n; i++) list.Vertices[first + i] = polyA[i];
                list.VertexCount = first + n;
                for (int i = 2; i < n; i++) Triangle(first, first + i - 1, first + i);
            }
        }

        /// <summary>Keep the part of a polygon where kx x + ky y + k is not negative. Returns how many corners are left.</summary>
        private static int CutPoly(UiVertex[] from, int n, UiVertex[] to, float kx, float ky, float k)
        {
            int m = 0;
            for (int i = 0; i < n; i++)
            {
                UiVertex a = from[i];
                UiVertex b = from[i + 1 == n ? 0 : i + 1];
                float da = kx * a.X + ky * a.Y + k;
                float db = kx * b.X + ky * b.Y + k;
                if (da >= 0) to[m++] = a;
                if ((da < 0 && db > 0) || (da > 0 && db < 0))
                {
                    float t = da / (da - db);
                    UiVertex v;
                    v.X = a.X + (b.X - a.X) * t;
                    v.Y = a.Y + (b.Y - a.Y) * t;
                    v.Z = 0;
                    v.Color = UiColor.Mix(a.Color, b.Color, t);
                    v.U = a.U < 0 ? -1 : a.U + (b.U - a.U) * t;
                    v.V = a.V + (b.V - a.V) * t;
                    to[m++] = v;
                }
            }
            return m;
        }
    }
}
