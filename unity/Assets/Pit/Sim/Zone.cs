// Battle royale: the edge of the world.
//
// The ground ends at a circle about the centre of the map, and the circle
// never stops closing. After a few seconds' grace the open desert beyond the
// rim goes in a rush; from then on the edge creeps in until there is nothing
// left to stand on. Everything outside it has fallen away (see
// Heightfield.CollapseRadius, which the world keeps equal to `Radius`).

using System;

namespace Pit.Sim
{
    public sealed class Zone
    {
        /// <summary>Further out than anything that can be seen: at the start, nothing has fallen.</summary>
        public const double Start = 4500;
        /// <summary>Seconds before anything happens, then seconds for the desert outside the bowl to go...</summary>
        public const double Grace = 8;
        public const double Sweep = 14;
        /// <summary>...up to this distance from the centre (the rim), from where the edge closes to nothing in this long.</summary>
        public const double DefaultRim = 900;
        public const double DefaultClose = 360;

        /// <summary>Distance from the centre at which the ground now ends.</summary>
        public double Radius = Start;
        /// <summary>Seconds the match has run, by the zone's own clock.</summary>
        public double Elapsed;
        /// <summary>The edge has started to move.</summary>
        public bool Moving;
        /// <summary>How much of the bowl has gone: 0 until the edge reaches the rim, 1 when nothing is left.</summary>
        public double Progress;
        /// <summary>There is no ground left.</summary>
        public bool Done;
        /// <summary>Where the steady closing starts from (the rim of this map's bowl), and how long it takes.</summary>
        public double Rim;
        public double Close;
        /// <summary>How much of the closing is done early: 1 for a steady pace; more, and the edge comes in fast at first and slows.</summary>
        public double Curve;

        public Zone(double rim = DefaultRim, double close = DefaultClose, double curve = 1)
        {
            Rim = rim;
            Close = close;
            Curve = curve;
        }

        /// <summary>All of it, start to finish.</summary>
        public double Total
        {
            get { return Grace + Sweep + Close; }
        }

        /// <summary>Advance the edge by `dt` seconds. Returns true on the tick it starts to move.</summary>
        public bool Advance(double dt)
        {
            if (Done) return false;
            Elapsed += dt;
            double t = Elapsed - Grace;
            if (t <= 0) return false;
            bool began = !Moving;
            Moving = true;
            if (t < Sweep)
            {
                Radius = Start + (Rim - Start) * (t / Sweep);
            }
            else
            {
                Progress = Math.Min(1, (t - Sweep) / Close);
                double left = 1 - Progress;
                // (A power of one or two is done by hand, so that it is the same number on every machine.)
                Radius = Rim * (Curve == 1 ? left : Curve == 2 ? left * left : M.Pow(left, Curve));
                if (Progress >= 1) Done = true;
            }
            return began;
        }
    }
}
