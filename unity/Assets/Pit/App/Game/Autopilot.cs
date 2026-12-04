// Plays the game by itself, for automated checks: it skis at the nearest bot and shoots at it.
// Nothing here is used when a person is playing.

using System;
using Pit.Sim;

namespace Pit.App
{
    public sealed class Autopilot
    {
        private readonly Vec3 eye = new Vec3();
        private readonly Vec3 aim = new Vec3();

        /// <summary>Decide this tick's input. (Looking is the game's Input's to hold, so that is turned too.)</summary>
        public void Drive(Game game, UserCmd cmd)
        {
            World w = game.World;
            if (w == null) return;
            PlayerState p = w.Player;
            GameInput input = game.Input;
            cmd.Ski = true;
            cmd.Attack = false;
            cmd.Pulse = false;
            cmd.Burst = false;
            if (!w.PlayerUp)
            {
                cmd.Forward = 0;
                cmd.Right = 0;
                cmd.Boost = false;
                return;
            }
            eye.Set(p.Origin.X, p.Origin.Y + Consts.GlideHover, p.Origin.Z);
            Target nearest = null;
            double distance = double.PositiveInfinity;
            for (int i = 0; i < w.Targets.Count; i++)
            {
                Target t = w.Targets[i];
                // (Not at your own side.)
                if (!t.Alive || w.Allies(Consts.Player, t.Id)) continue;
                double d = V.Dist(eye, t.Pos);
                if (d < distance)
                {
                    distance = d;
                    nearest = t;
                }
            }

            double wantYaw = input.Yaw;
            double wantPitch = 0.0;
            if (nearest != null)
            {
                // Up close the repeater, further off the blast orb; either way, aimed where they will be.
                bool close = distance < 55;
                WeaponDef def = w.ClassOf(Consts.Player).Weapons[close ? Consts.WOrb : Consts.WRocket];
                Aim.LeadTarget(eye, nearest.Pos, nearest.Vel, def.Speed, def.Drop, aim);
                double dx = aim.X - eye.X;
                double dy = aim.Y - eye.Y;
                double dz = aim.Z - eye.Z;
                wantYaw = Math.Atan2(-dx, -dz);
                wantPitch = Math.Atan2(dy, Math.Sqrt(dx * dx + dz * dz));
                cmd.Attack = !close && distance < 260;
                cmd.Pulse = close;
            }
            // In a battle royale, staying on the ground comes first.
            double away = Math.Sqrt(p.Origin.X * p.Origin.X + p.Origin.Z * p.Origin.Z);
            if (w.Royale && away > w.SafeRadius() * 0.75)
            {
                wantYaw = Math.Atan2(p.Origin.X, p.Origin.Z);
                wantPitch = 0;
                cmd.Attack = false;
                cmd.Pulse = false;
            }

            double turn = wantYaw - input.Yaw;
            while (turn > Math.PI) turn -= Math.PI * 2;
            while (turn < -Math.PI) turn += Math.PI * 2;
            double most = 5 * Consts.TickDt;
            double yaw = input.Yaw + Math.Max(-most, Math.Min(most, turn));
            double pitch = input.Pitch + Math.Max(-most, Math.Min(most, wantPitch - input.Pitch));
            input.SetView(yaw, pitch);
            cmd.Yaw = yaw;
            cmd.Pitch = pitch;
            cmd.Forward = 1;
            cmd.Right = 0;
            cmd.Boost = (int)(w.Time / 2.5) % 2 == 0 && p.Energy > 15;
        }
    }
}
