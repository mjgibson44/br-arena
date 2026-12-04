// Small deterministic PRNG (mulberry32). The simulation never asks the system
// for a random number, so that a given seed and input stream always replays
// identically, here and in the web version.

using System;

namespace Pit.Sim
{
    public sealed class Rng
    {
        private uint s;

        public Rng(uint seed)
        {
            s = seed;
        }

        /// <summary>Uniform in [0, 1).</summary>
        public double Next()
        {
            unchecked
            {
                s += 0x6d2b79f5u;
                uint t = s;
                t = (t ^ (t >> 15)) * (t | 1u);
                t ^= t + (t ^ (t >> 7)) * (t | 61u);
                return (t ^ (t >> 14)) / 4294967296.0;
            }
        }

        public double Range(double lo, double hi)
        {
            return lo + (hi - lo) * Next();
        }

        public int Int(int n)
        {
            return (int)Math.Floor(Next() * n);
        }

        public int Sign()
        {
            return Next() < 0.5 ? -1 : 1;
        }
    }
}
