// Arithmetic that has to come out the same as the web version's.
//
// The simulation was written in JavaScript first, and this is that arithmetic
// in the same order. Two things JavaScript does are not what System.Math does,
// and they are here so that the difference is in one place.
//
// The functions no two machines agree on to the last digit (a sine, a cosine, an arctangent)
// are asked for here too and nowhere else, so that a parity run can hand this code the web
// version's own answers to them and then expect every number to agree exactly: see
// Tools/SimDump. In the game they are System.Math's and nothing more.

using System;

namespace Pit.Sim
{
    public static class M
    {
        public const double Tau = Math.PI * 2;

#if PIT_PARITY
        /// <summary>
        /// Parity runs only. Given which function was asked for (0 sine, 1 cosine, 2 arctangent of two,
        /// 3 arcsine, 4 power), what it was asked, and what this machine made of it: the answer to use.
        /// </summary>
        public static Func<int, double, double, double, double> Tape;
#endif

        public static double Sin(double x)
        {
#if PIT_PARITY
            if (Tape != null) return Tape(0, x, 0, Math.Sin(x));
#endif
            return Math.Sin(x);
        }

        public static double Cos(double x)
        {
#if PIT_PARITY
            if (Tape != null) return Tape(1, x, 0, Math.Cos(x));
#endif
            return Math.Cos(x);
        }

        public static double Atan2(double y, double x)
        {
#if PIT_PARITY
            if (Tape != null) return Tape(2, y, x, Math.Atan2(y, x));
#endif
            return Math.Atan2(y, x);
        }

        public static double Asin(double x)
        {
#if PIT_PARITY
            if (Tape != null) return Tape(3, x, 0, Math.Asin(x));
#endif
            return Math.Asin(x);
        }

        public static double Pow(double x, double y)
        {
#if PIT_PARITY
            if (Tape != null) return Tape(4, x, y, Math.Pow(x, y));
#endif
            return Math.Pow(x, y);
        }

        /// <summary>
        /// JavaScript's Math.hypot, which is not a square root of a sum of squares: it scales by the
        /// largest term and sums with compensation. Done the same way here so the last digit agrees.
        /// </summary>
        public static double Hypot(double a, double b)
        {
            a = Math.Abs(a);
            b = Math.Abs(b);
            double max = a > b ? a : b;
            if (double.IsPositiveInfinity(max)) return max;
            if (double.IsNaN(a) || double.IsNaN(b)) return double.NaN;
            if (max == 0) return 0;
            double sum = 0;
            double compensation = 0;
            double n = a / max;
            double summand = n * n - compensation;
            double preliminary = sum + summand;
            compensation = (preliminary - sum) - summand;
            sum = preliminary;
            n = b / max;
            summand = n * n - compensation;
            preliminary = sum + summand;
            sum = preliminary;
            return Math.Sqrt(sum) * max;
        }

        public static double Hypot(double a, double b, double c)
        {
            a = Math.Abs(a);
            b = Math.Abs(b);
            c = Math.Abs(c);
            double max = a > b ? a : b;
            if (c > max) max = c;
            if (double.IsPositiveInfinity(max)) return max;
            if (double.IsNaN(a) || double.IsNaN(b) || double.IsNaN(c)) return double.NaN;
            if (max == 0) return 0;
            double sum = 0;
            double compensation = 0;
            double n = a / max;
            double summand = n * n - compensation;
            double preliminary = sum + summand;
            compensation = (preliminary - sum) - summand;
            sum = preliminary;
            n = b / max;
            summand = n * n - compensation;
            preliminary = sum + summand;
            compensation = (preliminary - sum) - summand;
            sum = preliminary;
            n = c / max;
            summand = n * n - compensation;
            preliminary = sum + summand;
            sum = preliminary;
            return Math.Sqrt(sum) * max;
        }

        /// <summary>JavaScript's Math.round: to the nearest whole number, halves going up (System.Math sends them to the even one).</summary>
        public static double Round(double x)
        {
            double f = Math.Floor(x);
            return x - f >= 0.5 ? f + 1 : f;
        }

        public static int RoundInt(double x)
        {
            return (int)Round(x);
        }

        public static double Clamp(double v, double lo, double hi)
        {
            return v < lo ? lo : v > hi ? hi : v;
        }

        /// <summary>JavaScript's `a || b` for a number: b when a is zero.</summary>
        public static double Or(double a, double b)
        {
            return a == 0 || double.IsNaN(a) ? b : a;
        }
    }
}
