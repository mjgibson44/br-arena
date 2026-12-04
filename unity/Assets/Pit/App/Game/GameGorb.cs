// The player as their team's Gorb (see Sim/Gorb.cs): looking down from the cloud, a cursor over
// the map, and what to spend orbos on.
//
//   G             go up to be the Gorb, or come down again (you appear at your base); 5 also goes up
//   W A S D       drift the cloud about
//   mouse         move the cursor
//   1 2 3 4 5     choose a turret, a healing station, a wall, a boost pad or a black hole
//   left button   build what is chosen where the cursor is
//   right button  fire the laser where the cursor is
//   Q             turn a wall, or a pad, round by an eighth

using System;
using Pit.Sim;

namespace Pit.App
{
    public sealed partial class Game
    {
        /// <summary>Go up as the Gorb as soon as a capture the flag or domination match begins. (A launch option, for looking at it.)</summary>
        public bool StartAsGorb;

        /// <summary>What the player has chosen to build, and which way round it is to go.</summary>
        private GorbTool gorbTool = GorbTool.Turret;
        private double gorbYaw;
        private GorbViews.Cursor gorbCursor;
        private readonly Vec3 rayDir = new Vec3();
        /// <summary>What was last written in the Gorb's panel, to tell when it has changed.</summary>
        private int gorbKey = -1;
        private string gorbHintSaid;

        /// <summary>How far down the Gorb's view is tipped from the level: not quite straight down, so that what is built stands up.</summary>
        private const double GorbPitch = -78 * Math.PI / 180;
        /// <summary>How far above its cloud the Gorb's view is.</summary>
        private const double GorbViewOver = 95;

        private bool PlayerIsGorb
        {
            get { return World != null && World.PlayerGorb; }
        }

        /// <summary>A key that means something different to the Gorb. True if it was the Gorb's.</summary>
        private bool GorbAct(InputAction action)
        {
            if (State != GameState.Playing || !OnlineOff) return false;
            World w = World;
            switch (action)
            {
                case InputAction.ClassFifth:
                    if (w.PlayerGorb)
                    {
                        gorbTool = GorbTool.BlackHole;
                        return true;
                    }
                    goto case InputAction.Gorb;
                case InputAction.Gorb:
                    if (w.Gorbs == null)
                    {
                        Hud.Toast("The Gorb is for capture the flag and domination", 2.5);
                        return true;
                    }
                    if (w.Over) return true;
                    Settings.Data.Gorb = !w.PlayerGorb;
                    Settings.Commit();
                    SetGorb(Settings.Data.Gorb);
                    return true;
                case InputAction.GorbTurn:
                    if (!w.PlayerGorb) return true;
                    gorbYaw += Math.PI / 4;
                    if (gorbYaw >= Math.PI * 2) gorbYaw -= Math.PI * 2;
                    return true;
                case InputAction.ClassFirst:
                case InputAction.ClassSecond:
                case InputAction.ClassThird:
                case InputAction.ClassFourth:
                    if (!w.PlayerGorb) return false;
                    gorbTool = (GorbTool)(action - InputAction.ClassFirst);
                    return true;
            }
            return false;
        }

        /// <summary>Up into the cloud, or down from it.</summary>
        private void SetGorb(bool on)
        {
            World w = World;
            if (w.Gorbs == null || w.PlayerGorb == on) return;
            w.SetPlayerGorb(on);
            // (Played by itself, for a check: the world's own bot flies it, and the view goes with it.)
            if (on && Autopilot != null) w.Gorbs[0].Human = false;
            Input.ReleaseAll();
            Input.CursorX = 0;
            Input.CursorY = 0;
            gorbKey = -1;
            Hud.ClearDeath();
            DrainEvents();
            if (on)
            {
                Hud.Toast("You are the Gorb  ·  WASD drift  ·  1 turret  2 healer  3 wall  4 pad  5 black hole  ·  left click use  ·  right click laser  ·  Q turn  ·  G come down", 9);
            }
            else
            {
                Hud.Toast("Coming down  ·  you appear at your base", 3);
            }
        }

        /// <summary>A new match: up into the cloud again, if that is where the player was (or was asked to be).</summary>
        private void GorbBegin()
        {
            if (World.Gorbs == null) return;
            if (StartAsGorb)
            {
                StartAsGorb = false;
                Settings.Data.Gorb = true;
            }
            if (Settings.Data.Gorb) SetGorb(true);
        }

        /// <summary>Each tick: what the player at the Gorb's controls asks of it.</summary>
        private void GorbCommand()
        {
            World w = World;
            if (!w.PlayerGorb) return;
            GorbCmd g = w.GorbInput;
            // The view looks towards -z, with +x to the right: the keys move the cloud the way they say on the screen.
            g.MoveX = cmd.Right;
            g.MoveZ = -cmd.Forward;
            g.HasCursor = gorbCursor.Shown;
            g.CursorX = gorbCursor.X;
            g.CursorZ = gorbCursor.Z;
            g.Yaw = gorbYaw;
            if (Input.GorbUse)
            {
                Input.GorbUse = false;
                g.Tool = gorbTool;
                g.Use = true;
            }
            else if (Input.GorbLaser)
            {
                Input.GorbLaser = false;
                g.Tool = GorbTool.Laser;
                g.Use = true;
            }
        }

        /// <summary>The view from the Gorb, and where on the ground the cursor points. False if the player is not one.</summary>
        private bool GorbView(double alpha)
        {
            World w = World;
            Input.GorbMode = w.PlayerGorb && State == GameState.Playing;
            if (!w.PlayerGorb)
            {
                gorbCursor.Shown = false;
                return false;
            }
            Input.Scoped = false;
            Input.ZoomStep = 0;
            GorbState g = w.Gorbs[0];
            double x = g.PrevX + (g.X - g.PrevX) * alpha;
            double z = g.PrevZ + (g.Z - g.PrevZ) * alpha;
            // Back a little from over the cloud's middle, so that what is under it is in the middle of the view.
            double ground = w.GroundAt(x, z);
            // (Well above the cloud: it flies low enough to be reached, and its view takes in a good deal more than that.)
            double eyeY = w.CloudY + GorbViewOver;
            double back = (eyeY - ground) / Math.Tan(-GorbPitch);
            Camera.Eye.Set(x, eyeY, z + back);
            Camera.Yaw = 0;
            Camera.Pitch = GorbPitch;
            Looks.Zoom = 1;
            Camera.FovY = Camera.VerticalFov(Settings.Data.Fov);
            Camera.Aim();
            Input.Aspect = Camera.Aspect;

            // Where the cursor points: along the ray through it, to the first ground it meets.
            double sx = Input.CursorX * Camera.TanHalfX;
            double sy = -Input.CursorY * Camera.TanHalfY;
            rayDir.Set(Camera.Forward.X + Camera.Right.X * sx + Camera.Up.X * sy, Camera.Forward.Y + Camera.Right.Y * sx + Camera.Up.Y * sy, Camera.Forward.Z + Camera.Right.Z * sx + Camera.Up.Z * sy);
            V.Normalize(rayDir, rayDir);
            gorbCursor.Shown = false;
            gorbCursor.Tool = gorbTool;
            gorbCursor.Yaw = gorbYaw;
            if (rayDir.Y < -0.05)
            {
                Vec3 e = Camera.Eye;
                double t = 0;
                double step = 4;
                double prev = 0;
                for (int i = 0; i < 600; i++)
                {
                    t += step;
                    double px = e.X + rayDir.X * t;
                    double py = e.Y + rayDir.Y * t;
                    double pz = e.Z + rayDir.Z * t;
                    if (py <= w.GroundAt(px, pz))
                    {
                        // ...and closer, between the last step and this.
                        double lo = prev;
                        double hi = t;
                        for (int k = 0; k < 12; k++)
                        {
                            double mid = (lo + hi) / 2;
                            if (e.Y + rayDir.Y * mid <= w.GroundAt(e.X + rayDir.X * mid, e.Z + rayDir.Z * mid)) hi = mid;
                            else lo = mid;
                        }
                        gorbCursor.Shown = true;
                        gorbCursor.X = e.X + rayDir.X * hi;
                        gorbCursor.Z = e.Z + rayDir.Z * hi;
                        gorbCursor.Y = w.GroundAt(gorbCursor.X, gorbCursor.Z);
                        break;
                    }
                    prev = t;
                }
            }
            gorbCursor.Ok = gorbCursor.Shown && w.GorbCan(g, gorbTool, gorbCursor.X, gorbCursor.Z) == null;
            return true;
        }

        /// <summary>Draw the Gorbs, and what they have built.</summary>
        private void DrawGorbs(World w, double alpha, Vec3 eye)
        {
            GorbViews.Cursor c = gorbCursor;
            c.Shown = c.Shown && w.PlayerGorb && State == GameState.Playing;
            GorbViews.Draw(w, alpha, eye, Effects, Bots, c);
        }

        /// <summary>What the HUD says of the Gorb, while the player is one.</summary>
        private void GorbHud()
        {
            World w = World;
            Hud.Gorb = w.PlayerGorb;
            if (!w.PlayerGorb) return;
            GorbState g = w.Gorbs[0];
            Hud.CursorShown = true;
            Hud.CursorX = (Input.CursorX + 1) / 2 * viewWidth;
            Hud.CursorY = (Input.CursorY + 1) / 2 * viewHeight;
            Hud.CursorOk = gorbCursor.Ok;
            Hud.GorbChosen = (int)gorbTool;
            // (Written again only when something in it has changed.)
            int laserWait = (int)Math.Ceiling(Math.Max(0, g.LaserReady - w.Time));
            int holeWait = (int)Math.Ceiling(Math.Max(0, g.HoleReady - w.Time));
            int key = g.Orbos;
            for (int i = 0; i < GorbTools.Count; i++) key = key * 13 + g.Count[i];
            key = (key * 31 + laserWait) * 31 + holeWait;
            if (key != gorbKey)
            {
                gorbKey = key;
                Hud.GorbOrbos = UiWords.Number(g.Orbos);
                for (int i = 0; i < GorbTools.Count; i++)
                {
                    int cost = GorbTools.Cost[i];
                    string slot = i == (int)GorbTool.Laser ? "RMB" : (i + 1).ToString();
                    int wait = i == (int)GorbTool.Laser ? laserWait : i == (int)GorbTool.BlackHole ? holeWait : 0;
                    bool spent = GorbTools.Spent((GorbTool)i);
                    string have = spent ? (wait > 0 ? "ready in " + wait : "ready") : g.Count[i] + "/" + GorbTools.Cap[i];
                    Hud.GorbLines[i] = slot + "   " + GorbTools.Names[i] + "   " + cost + (cost == 1 ? " orbo" : " orbos") + "   ·   " + have;
                    Hud.GorbAfford[i] = g.Orbos >= cost && (spent ? wait == 0 : g.Count[i] < GorbTools.Cap[i]);
                }
            }
            string hint = w.GorbRefusal;
            bool bad = hint != null;
            if (!bad) hint = ToolHints[(int)gorbTool];
            if (!ReferenceEquals(hint, gorbHintSaid))
            {
                gorbHintSaid = hint;
                Hud.GorbHint = hint;
                Hud.GorbHintBad = bad;
            }
        }

        /// <summary>The Gorbs' own events: what was built, what fell, the laser, the turrets, the pads.</summary>
        private void HandleGorb(GameEvent e, bool playing)
        {
            World w = World;
            Rgb3 c = Looks.Rgb(Looks.TeamHex[e.Team >= 0 && e.Team < 2 ? e.Team : 0]);
            switch (e.Type)
            {
                case EventType.GorbBuilt:
                    Effects.StarBurst(e.Pos, Looks.TeamHex[e.Team], 5);
                    if (playing && e.Team == 0 && w.PlayerGorb) Sfx.Respawn();
                    break;
                case EventType.GorbLost:
                    Effects.Blast(e.Pos, Up, true, 8, c, 1.4);
                    Sfx.Impact(Consts.WRocket, e.Pos, Classes.Heavy);
                    if (playing && e.Team == 0) Hud.FeedLine("Your side's " + GorbTools.Names[e.Id].ToLowerInvariant() + " was destroyed", FeedTone.Me);
                    else if (playing && e.Attacker == Consts.Player) Hud.FeedLine("You destroyed Gold's " + GorbTools.Names[e.Id].ToLowerInvariant(), FeedTone.You);
                    break;
                case EventType.GorbLaser:
                    Sfx.Collapse();
                    if (playing && e.Team == 1 && w.PlayerUp)
                    {
                        Vec3 o = w.Player.Origin;
                        if (M.Hypot(o.X - e.Pos.X, o.Z - e.Pos.Z) < World.LaserRadius * 4) Hud.Toast("Gold's Gorb is firing on you  ·  get out from under it", 2);
                    }
                    break;
                case EventType.TurretShot:
                    Sfx.Fire(Consts.WOrb, e.From, Classes.Light);
                    break;
                case EventType.GorbHole:
                    Sfx.Collapse();
                    if (playing && e.Team == 1 && w.PlayerUp)
                    {
                        Vec3 o = w.Player.Origin;
                        if (M.Hypot(o.X - e.Pos.X, o.Z - e.Pos.Z) < World.HoleRadius * 1.5) Hud.Toast("A black hole  ·  boost away from it", 2);
                    }
                    break;
                case EventType.PadThrow:
                    if (e.Who == Consts.Player) Sfx.Rush();
                    break;
            }
        }

        private static readonly Vec3 Up = new Vec3(0, 1, 0);

        /// <summary>How to use each thing, under the list, while nothing has gone wrong.</summary>
        private static readonly string[] ToolHints =
        {
            "Shoots the nearest of Gold it can see  ·  every kill earns an orbo",
            "Heals Blue players standing near it  ·  every kill earns an orbo",
            "Q turns it  ·  Gold can blast it down  ·  every kill earns an orbo",
            "Q turns it  ·  throws Blue up and the way it points",
            "Drags Gold in and hurts them at its heart, for six seconds",
            "Right click anywhere in reach",
        };

        /// <summary>What a Gorb is called: "the Blue Gorb".</summary>
        private static string GorbName(int team)
        {
            return "the " + Looks.TeamNames[team] + " Gorb";
        }
    }
}
