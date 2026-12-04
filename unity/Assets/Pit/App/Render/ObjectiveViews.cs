// What the two team games are played for, as things to see: the flags, and the places to hold.
//
// A flag is a pennant on a pole, in its team's colour, with a glow round it and (while it is not
// being carried) a thin column of light above it, to find it by from across the map. Carried, it
// stands out of its carrier's back and streams behind them. You do not see the one you carry.
//
// A place to hold is a ring of lights on the ground, the ground inside it lit, and a column of
// light over the middle of it: all in the colour of whoever holds it, pale while nobody does, and
// unsteady while both sides are in it.

using System;
using Pit.Sim;

namespace Pit.App
{
    public static class ObjectiveViews
    {
        private const int RingLights = 40;
        private const int ColumnLights = 9;

        /// <summary>Call after the bots' views are worked out for the frame: the flags are drawn with them.</summary>
        public static void Draw(World world, double alpha, Vec3 eye, Effects effects, BotViews bots)
        {
            if (world.Objective == null) return;
            double time = world.Time;
            ParticleSystem glows = effects.Additive;

            FlagState[] flags = world.Flags;
            for (int k = 0; flags != null && k < flags.Length; k++)
            {
                FlagState f = flags[k];
                if (f.Carrier == Consts.Player) continue;
                Rgb3 c = Looks.Rgb(Looks.TeamHex[f.Team]);
                double x = f.Prev.X + (f.Pos.X - f.Prev.X) * alpha;
                double y = f.Prev.Y + (f.Pos.Y - f.Prev.Y) * alpha;
                double z = f.Prev.Z + (f.Pos.Z - f.Prev.Z) * alpha;
                double yaw;
                bool carried = f.Carrier != Consts.Nobody;
                if (carried)
                {
                    // Out of the top of whoever has it, and streaming behind them.
                    y += f.Carrier >= 0 && f.Carrier < world.Targets.Count ? world.Targets[f.Carrier].Hover : Consts.GlideHover;
                    double vx = f.Pos.X - f.Prev.X;
                    double vz = f.Pos.Z - f.Prev.Z;
                    yaw = vx * vx + vz * vz > 1e-6 ? Math.Atan2(vz, -vx) : time * 0.6;
                }
                else
                {
                    // Standing: the pennant lifts and falls in what wind there is.
                    yaw = 0.9 + k * Math.PI + Math.Sin(time * 0.7 + k) * 0.35;
                }
                double my = y + BodyShapes.FlagFoot;
                bots.Prop(BodyShapes.FlagShape, x, my, z, 1, yaw, c, 7, 0.34, eye);
                effects.FrameLight(x, y + 1.5, z, c.R * 0.5, c.G * 0.5, c.B * 0.5, 14);
                if (carried) continue;
                // Lying where it fell, it beats: somebody ought to do something about it.
                double beat = f.AtHome ? 1 : 0.6 + 0.4 * Math.Sin(time * 7);
                double dist = M.Hypot(x - eye.X, z - eye.Z);
                double wide = Math.Max(1.6, dist * 0.004 / Looks.Zoom);
                for (int i = 0; i < ColumnLights; i++)
                {
                    double u = (i + 0.5) / ColumnLights;
                    glows.Sprite(x, my + 2 + u * 46, z, wide * (1.3 - 0.6 * u), c.R, c.G, c.B, 0.2 * (1 - u) * beat);
                }
            }

            PointState[] points = world.Points;
            double radius = world.Objective.PointRadius;
            Rgb3 none = Looks.Rgb(Looks.NeutralHex);
            for (int k = 0; points != null && k < points.Length; k++)
            {
                PointState p = points[k];
                // Whose it is becoming, and how far along that is.
                double hold = p.Hold < 0 ? -p.Hold : p.Hold;
                Rgb3 side = Looks.Rgb(Looks.TeamHex[p.Hold < 0 ? 1 : 0]);
                Rgb3 c = p.Owner >= 0 ? Looks.Rgb(Looks.TeamHex[p.Owner]) : none;
                double r = none.R + (side.R - none.R) * hold;
                double g = none.G + (side.G - none.G) * hold;
                double b = none.B + (side.B - none.B) * hold;
                bool fought = p.Present[0] > 0 && p.Present[1] > 0;
                double flicker = fought ? 0.55 + 0.45 * Math.Sin(time * 14 + k) : 1;
                double x = p.Pos.X;
                double y = p.Pos.Y;
                double z = p.Pos.Z;
                double dist = M.Hypot(x - eye.X, z - eye.Z);
                double haze = Math.Exp(-Math.Pow(dist / 1500.0, 1.5));

                // The ground inside it, lit in the colour it is turning.
                double lit = 0.2 * flicker * haze;
                bots.Pool(x, y + 1.2, z, 0, 1, 0, radius * 2.5, r * lit, g * lit, b * lit);
                // The edge of it: a ring of lights, which turns slowly.
                double dot = Math.Max(1.5, dist * 0.005 / Looks.Zoom);
                double turn = time * 0.12 + k;
                for (int i = 0; i < RingLights; i++)
                {
                    double a = turn + (double)i / RingLights * Math.PI * 2;
                    double lx = x + Math.Cos(a) * radius;
                    double lz = z + Math.Sin(a) * radius;
                    glows.Sprite(lx, world.Terrain.Height(lx, lz) + 0.7, lz, dot, c.R, c.G, c.B, 0.5 * flicker * haze);
                }
                // And over the middle, to find it by.
                double wide = Math.Max(3.2, dist * 0.007 / Looks.Zoom);
                for (int i = 0; i < ColumnLights; i++)
                {
                    double u = (i + 0.5) / ColumnLights;
                    glows.Sprite(x, y + 14 + u * 80, z, wide * (1.4 - 0.7 * u), r, g, b, 0.26 * (1 - u * 0.8) * flicker);
                }
            }
        }
    }
}
