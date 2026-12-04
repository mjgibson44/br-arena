// Picks the resolution to draw at so that the frame rate stays as high as the machine and the
// display allow.
//
// A display never shows more frames than it refreshes, so "as high as possible" means: reach the
// display's rate (or Target, if that is lower), and then spend whatever is left over on resolution.
// All this gets is the measured frame rate, so it finds out by trying: step the resolution down and
// see whether the frame rate rises; step it up and see whether it holds.

using System;

namespace Pit.App
{
    public sealed class AutoScale
    {
        /// <summary>Resolutions it may choose, as fractions of full.</summary>
        private static readonly double[] Ladder = { 1, 0.9, 0.8, 0.7, 0.6, 0.5 };
        /// <summary>A frame rate above this is plenty: nothing is given up to go beyond it.</summary>
        private const double Target = 200.0;
        /// <summary>Measurements are compared with this much slack, as frame rates wobble.</summary>
        private const double Hold = 0.94;
        private const double Gain = 1.05;
        /// <summary>Windows to wait between attempts to go back up, doubling each time one fails.</summary>
        private const int UpWaitFirst = 8;
        private const int DownWaitFirst = 12;
        private const int MaxWait = 240;
        /// <summary>After this many fruitless tries at going lower, the ceiling is taken to be the display's.</summary>
        private const int DownTries = 3;

        /// <summary>Current choice, as a fraction of full resolution.</summary>
        public double Scale = 1.0;
        private int rung;
        /// <summary>Windows still to ignore after a change, while the new size settles in.</summary>
        private int settle;
        /// <summary>The best frame rate seen lately: the ceiling, as far as anyone can tell.</summary>
        private double cap;
        private bool trying;
        private bool trialDown;
        private int trialFrom;
        private double trialFps;
        private int upWait = UpWaitFirst;
        private int nextUp = UpWaitFirst;
        private int downWait = DownWaitFirst;
        private int nextDown;
        private int downFailures;

        /// <summary>
        /// Take the average frame rate over the last measurement window (half a second or so).
        /// Returns true if `Scale` changed.
        /// </summary>
        public bool Update(double fps)
        {
            if (!(fps > 0)) return false;
            if (settle > 0)
            {
                settle--;
                return false;
            }
            cap = Math.Max(cap * 0.995, fps);
            double goal = Math.Min(Target, cap);
            bool holding = fps >= goal * Hold;
            if (nextUp > 0) nextUp--;
            if (nextDown > 0) nextDown--;

            if (trying)
            {
                trying = false;
                if (trialDown)
                {
                    if (fps > trialFps * Gain)
                    {
                        // Lower resolution bought frames: keep it, and keep going if still short.
                        downFailures = 0;
                        downWait = DownWaitFirst;
                        return false;
                    }
                    // It bought nothing, so resolution is not what limits the frame rate.
                    downFailures++;
                    downWait = Math.Min(downWait * 2, MaxWait);
                    nextDown = downWait;
                    return Go(trialFrom);
                }
                if (fps >= trialFps * Hold && holding)
                {
                    upWait = UpWaitFirst;
                    nextUp = UpWaitFirst;
                    return false;
                }
                // Going back up cost frames: undo it, and wait longer before trying again.
                upWait = Math.Min(upWait * 2, MaxWait);
                nextUp = upWait;
                return Go(trialFrom);
            }

            if (!holding) downFailures = 0; // something changed: the old verdict no longer stands
            bool isShort = !holding || fps < Target * Hold;
            if (isShort && rung < Ladder.Length - 1 && nextDown <= 0 && (!holding || downFailures < DownTries))
            {
                Try(true, fps);
                return Go(rung + 1);
            }
            if (holding && rung > 0 && nextUp <= 0)
            {
                Try(false, fps);
                return Go(rung - 1);
            }
            return false;
        }

        private void Try(bool down, double fps)
        {
            trying = true;
            trialDown = down;
            trialFrom = rung;
            trialFps = fps;
        }

        private bool Go(int to)
        {
            if (to == rung) return false;
            rung = to;
            Scale = Ladder[to];
            settle = 1;
            return true;
        }
    }
}
