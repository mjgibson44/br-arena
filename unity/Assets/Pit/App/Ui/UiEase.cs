// How things move, and the words that are written over and over.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Pit.App
{
    public static class UiEase
    {
        /// <summary>A CSS cubic-bezier timing function: how far along something is, `t` (0...1) of the way through its time.</summary>
        public static double Bezier(double x1, double y1, double x2, double y2, double t)
        {
            if (t <= 0) return 0;
            if (t >= 1) return 1;
            double cx = 3 * x1;
            double bx = 3 * (x2 - x1) - cx;
            double ax = 1 - cx - bx;
            // Find the curve parameter at which x is t (Newton, which settles in a few steps on these curves)...
            double u = t;
            for (int i = 0; i < 8; i++)
            {
                double x = ((ax * u + bx) * u + cx) * u - t;
                if (Math.Abs(x) < 1e-5) break;
                double d = (3 * ax * u + 2 * bx) * u + cx;
                if (Math.Abs(d) < 1e-6) break;
                u = Math.Max(0, Math.Min(1, u - x / d));
            }
            // ...and read y off there.
            double cy = 3 * y1;
            double by = 3 * (y2 - y1) - cy;
            double ay = 1 - cy - by;
            return ((ay * u + by) * u + cy) * u;
        }

        public static double Ease(double t)
        {
            return Bezier(0.25, 0.1, 0.25, 1, t);
        }

        public static double In(double t)
        {
            return Bezier(0.42, 0, 1, 1, t);
        }

        public static double Out(double t)
        {
            return Bezier(0, 0, 0.58, 1, t);
        }

        public static double InOut(double t)
        {
            return Bezier(0.42, 0, 0.58, 1, t);
        }
    }

    /// <summary>
    /// Words ready-made. The HUD shows the same few numbers and names all match long, and a string
    /// made afresh each time one changes is litter that sooner or later has to be swept up, in the
    /// middle of somebody's shot. So the small numbers are all written out once, and names put into
    /// capitals are remembered.
    /// </summary>
    public static class UiWords
    {
        private static readonly string[] Numbers = MakeNumbers();
        private static readonly string[] Tenths = MakeTenths();
        private static readonly Dictionary<string, string> Capitals = new Dictionary<string, string>();

        private static string[] MakeNumbers()
        {
            var all = new string[2048];
            for (int i = 0; i < all.Length; i++) all[i] = i.ToString(CultureInfo.InvariantCulture);
            return all;
        }

        private static string[] MakeTenths()
        {
            var all = new string[200];
            for (int i = 0; i < all.Length; i++) all[i] = (i / 10).ToString(CultureInfo.InvariantCulture) + "." + (i % 10).ToString(CultureInfo.InvariantCulture);
            return all;
        }

        /// <summary>A whole number in figures.</summary>
        public static string Number(int n)
        {
            return n >= 0 && n < Numbers.Length ? Numbers[n] : n.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>A number to one place of decimals: 3.4.</summary>
        public static string OnePlace(double v)
        {
            int tenths = (int)Math.Floor(v * 10 + 0.5);
            if (tenths >= 0 && tenths < Tenths.Length) return Tenths[tenths];
            return v.ToString("0.0", CultureInfo.InvariantCulture);
        }

        /// <summary>The same words in capitals.</summary>
        public static string Upper(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string up;
            if (Capitals.TryGetValue(s, out up)) return up;
            if (Capitals.Count > 512) Capitals.Clear();
            up = s.ToUpperInvariant();
            Capitals[s] = up;
            return up;
        }

        /// <summary>Text as a browser lays it out in one line: runs of spaces are a single space, and none at either end.</summary>
        public static string Collapse(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.IndexOf("  ", StringComparison.Ordinal) < 0 && s[0] != ' ' && s[s.Length - 1] != ' ' && s.IndexOf('\n') < 0 && s.IndexOf('\t') < 0) return s;
            var sb = new StringBuilder(s.Length);
            bool gap = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == ' ' || c == '\n' || c == '\t')
                {
                    gap = sb.Length > 0;
                    continue;
                }
                if (gap) sb.Append(' ');
                gap = false;
                sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>A name as it may be shown to other people: one line, no longer than `max`, and nothing that is not text.</summary>
        public static string CleanName(string name, int max)
        {
            if (string.IsNullOrEmpty(name)) return "";
            var sb = new StringBuilder(name.Length);
            bool gap = false;
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                bool blank = c <= 0x1f || (c >= 0x7f && c <= 0x9f) || (c >= 0x200b && c <= 0x200f) || (c >= 0x2028 && c <= 0x202f) || (c >= 0x2066 && c <= 0x2069)
                    || c == '<' || c == '>' || char.IsWhiteSpace(c);
                if (blank)
                {
                    gap = sb.Length > 0;
                    continue;
                }
                if (gap) sb.Append(' ');
                gap = false;
                sb.Append(c);
            }
            if (sb.Length > max) sb.Length = max;
            while (sb.Length > 0 && sb[sb.Length - 1] == ' ') sb.Length--;
            return sb.ToString();
        }
    }
}
