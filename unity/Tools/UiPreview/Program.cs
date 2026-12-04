// The HUD and the menus without Unity: pictures of them to look at, and three checks.
//
//   dotnet UiPreview.dll <out-dir> [--builtin]
//
// It writes a PNG of each of a handful of screens, at a laptop's size (1512 by 982 points, two
// pixels to the point) and at 1280 by 720; then works the menu with a mouse, a keyboard and a
// controller that are not there, and checks it did what they asked; then runs the HUD for six
// hundred frames with a match going on under it, and checks it made no litter. It ends with 0 if
// all of that held. `--builtin` keeps to the font built in (see PreviewFont). With UI_LITTER set in
// the environment, it says which frames made the litter, when any did.

using System;
using System.Collections.Generic;
using System.IO;
using Pit.App;
using Pit.Sim;

namespace Pit.Tools
{
    public static class Program
    {
        private sealed class Stage
        {
            public readonly GameSettings Settings = new GameSettings(null);
            public readonly HudModel Hud = new HudModel();
            public readonly MenuModel Menu;
            public readonly UiRoot Root;
            public readonly Camera Camera = new Camera();
            public World World;
            /// <summary>Where the mouse is, in pixels.</summary>
            public float PointerX = -1, PointerY = -1;
            public int Width = 1280, Height = 720;
            public double Scale = 1;

            public Stage(GameMode mode)
            {
                Menu = new MenuModel(Settings);
                Root = new UiRoot(Hud, Menu);
                World = new World(DuneSea.Build(mode, terrain, 9), 1337);
                Setup.ApplyTuning(World, new Tuning());
                Hud.NameOf = Looks.BotName;
                Hud.ApplySettings(Settings.Hud);
                Hud.NewMatch(World);
            }
        }

        private enum Key
        {
            None, Up, Down, Left, Right, Enter, Escape, Tab,
            PadConfirm, PadBack, PadUp, PadDown, PadLeft, PadRight, PadTabLeft, PadTabRight,
        }

        private static Heightfield terrain;
        private static readonly PreviewFont font = new PreviewFont();
        private static readonly DrawList list = new DrawList();
        private static int failures;

        public static int Main(string[] args)
        {
            string outDir = null;
            bool builtIn = false;
            foreach (string a in args)
            {
                if (a == "--builtin") builtIn = true;
                else outDir = a;
            }
            if (outDir == null)
            {
                Console.WriteLine("usage: dotnet UiPreview.dll <out-dir> [--builtin]");
                return 2;
            }
            Directory.CreateDirectory(outDir);
            terrain = DuneSea.BuildTerrain();

            // Once through to find out which sizes of type are asked for; then, where it can be had,
            // the system's font in those sizes, and through again for the pictures.
            Pictures(null);
            if (!builtIn && font.UseSystemFont(outDir)) Console.WriteLine("font: the system's");
            else Console.WriteLine("font: the one built in");
            Pictures(outDir);

            MenuCheck();
            LitterCheck();
            Console.WriteLine(failures == 0 ? "all checks passed" : failures + " check(s) FAILED");
            return failures == 0 ? 0 : 1;
        }

        // --- Driving it ---

        private static void Frame(Stage s, Key key = Key.None, bool pressed = false, bool down = false, bool released = false, bool moved = false)
        {
            var input = new UiInput();
            input.PointerX = s.PointerX;
            input.PointerY = s.PointerY;
            input.PointerMoved = moved;
            input.PointerPressed = pressed;
            input.PointerDown = down;
            input.PointerReleased = released;
            switch (key)
            {
                case Key.Up: input.Up = true; break;
                case Key.Down: input.Down = true; break;
                case Key.Left: input.Left = true; break;
                case Key.Right: input.Right = true; break;
                case Key.Enter: input.Enter = true; break;
                case Key.Escape: input.Escape = true; break;
                case Key.Tab: input.Tab = true; break;
                case Key.PadConfirm: input.PadConfirm = true; break;
                case Key.PadBack: input.PadBack = true; break;
                case Key.PadUp: input.PadUp = true; break;
                case Key.PadDown: input.PadDown = true; break;
                case Key.PadLeft: input.PadLeft = true; break;
                case Key.PadRight: input.PadRight = true; break;
                case Key.PadTabLeft: input.PadTabLeft = true; break;
                case Key.PadTabRight: input.PadTabRight = true; break;
            }
            s.Camera.Aspect = (double)s.Width / s.Height;
            s.Camera.Aim();
            s.Hud.Update(1.0 / 60, s.World, s.Camera, s.Width / s.Scale, s.Height / s.Scale);
            s.Root.Frame(list, font, input, s.Width, s.Height, s.Scale, 1.0 / 60);
        }

        private static void Frames(Stage s, int n)
        {
            for (int i = 0; i < n; i++) Frame(s);
        }

        /// <summary>Move the mouse to a place (in points) and leave it there.</summary>
        private static void Point(Stage s, double x, double y, bool down = false)
        {
            s.PointerX = (float)(x * s.Scale);
            s.PointerY = (float)(y * s.Scale);
            Frame(s, Key.None, false, down, false, true);
        }

        private static void Click(Stage s, double x, double y)
        {
            Point(s, x, y);
            Frame(s, Key.None, true, true);
            Frame(s, Key.None, false, false, true);
        }

        /// <summary>Stand the camera where the player's eye is, looking at a place.</summary>
        private static void LookAt(Stage s, Vec3 at)
        {
            Camera c = s.Camera;
            PlayerState p = s.World.Player;
            c.Eye.Set(p.Origin.X, p.Origin.Y + s.World.EyeHeight(), p.Origin.Z);
            double dx = at.X - c.Eye.X;
            double dy = at.Y - c.Eye.Y;
            double dz = at.Z - c.Eye.Z;
            c.Yaw = Math.Atan2(-dx, -dz);
            c.Pitch = Math.Atan2(dy, Math.Sqrt(dx * dx + dz * dz));
            c.Aim();
        }

        /// <summary>Whoever of the others is nearest the player.</summary>
        private static Target Nearest(World w)
        {
            Target best = null;
            double least = double.MaxValue;
            foreach (Target t in w.Targets)
            {
                if (t.Body == null || !t.Alive) continue;
                double dx = t.Pos.X - w.Player.Origin.X;
                double dz = t.Pos.Z - w.Player.Origin.Z;
                double far = dx * dx + dz * dz;
                if (far < least)
                {
                    least = far;
                    best = t;
                }
            }
            return best;
        }

        private static FeedKill Kill(string killer, uint killerHex, int killerShape, string victim, uint victimHex, int victimShape, int weapon, FeedTone tone, bool fell = false, bool eliminated = false)
        {
            var k = new FeedKill();
            k.Killer = killer;
            k.Victim = victim;
            k.KillerColor = Looks.Rgb(killerHex);
            k.VictimColor = Looks.Rgb(victimHex);
            k.KillerShape = killerShape;
            k.VictimShape = victimShape;
            k.Weapon = weapon;
            k.Tone = tone;
            k.Fell = fell;
            k.Eliminated = eliminated;
            k.IsSelf = killer == null;
            return k;
        }

        private static MatchStats SomeStats()
        {
            var stats = new MatchStats();
            stats.TileNames = new[] { "Kills", "Damage", "Accuracy", "Deaths", "Top speed" };
            stats.TileValues = new[] { "4", "612", "38%", "1", "41 m/s" };
            stats.Columns = new[] { "Weapon", "Shots", "Hits", "Accuracy", "Damage", "Kills" };
            stats.Rows = new[]
            {
                new[] { "Blast Orb", "21", "9", "43%", "402", "3" },
                new[] { "Pulse Repeater", "88", "31", "35%", "210", "1" },
            };
            return stats;
        }

        // --- The pictures ---

        private static readonly string[] Scenes =
        {
            "hud-deathmatch", "hud-royale", "hud-shot-down", "hud-match-over",
            "menu-loading", "menu-start", "menu-settings", "menu-pause", "menu-result",
        };

        private static void Pictures(string outDir)
        {
            for (int size = 0; size < 2; size++)
            {
                int width = size == 0 ? 1280 : 3024;
                int height = size == 0 ? 720 : 1964;
                double scale = size == 0 ? 1 : 2;
                for (int i = 0; i < Scenes.Length; i++)
                {
                    Scene(i, width, height, scale);
                    if (outDir == null) continue;
                    var canvas = new Canvas(width, height);
                    canvas.Backdrop();
                    canvas.Draw(list, font.Atlas, PreviewFont.AtlasSize, PreviewFont.AtlasSize);
                    string path = Path.Combine(outDir, Scenes[i] + (size == 0 ? "-720p" : "-laptop") + ".png");
                    canvas.SavePng(path);
                    Console.WriteLine(path + "  (" + list.VertexCount + " vertices, " + list.IndexCount / 3 + " triangles)");
                }
            }
        }

        private static void Scene(int which, int width, int height, double scale)
        {
            bool royale = which == 1 || which == 3 || which == 8;
            var s = new Stage(royale ? GameMode.Royale : GameMode.Deathmatch);
            s.Width = width;
            s.Height = height;
            s.Scale = scale;
            World w = s.World;
            PlayerState p = w.Player;
            var cmd = new UserCmd();
            cmd.Ski = true;
            cmd.Forward = 1;
            for (int i = 0; i < 90; i++) w.Step(cmd);
            Target near = Nearest(w);
            if (near != null) LookAt(s, near.Pos);
            HudSettings hs = s.Settings.Hud;

            switch (which)
            {
                case 0:
                {
                    // A deathmatch, mid-fight.
                    hs.ShowFps = true;
                    s.Hud.ApplySettings(hs);
                    s.Hud.FrameMs = 4.2;
                    p.Health = 63;
                    p.Energy = 55;
                    p.BurstAt = w.Time + 8.3;
                    p.Heat = 0.55;
                    var rows = new List<HudScoreRow>();
                    rows.Add(new HudScoreRow(1, "Vex", 11, false));
                    rows.Add(new HudScoreRow(2, "You", 9, true));
                    rows.Add(new HudScoreRow(3, "Marrow of the Long Dunes", 7, false));
                    rows.Add(new HudScoreRow(4, "Quill", 4, false));
                    rows.Add(new HudScoreRow(5, "Ash", 2, false));
                    s.Hud.SetScores(20, rows);
                    s.Hud.Toast("Deathmatch  ·  the open arena", 3);
                    s.Hud.FeedKill(Kill("Vex", 0x3fe8ff, 4, "Quill", 0xffd34d, 0, Consts.WOrb, FeedTone.None));
                    s.Hud.FeedLine("Ash took double damage");
                    s.Hud.FeedKill(Kill("Marrow", 0xff3df2, 2, "You", Looks.PlayerHex, -1, Consts.WRocket, FeedTone.Me));
                    s.Hud.FeedKill(Kill(null, 0, -1, "Ash", 0x9dffa8, 5, -1, FeedTone.None, true));
                    Frames(s, 75);
                    s.Hud.FeedKill(Kill("You", Looks.PlayerHex, -1, "Vex", 0x3fe8ff, 4, Consts.WRocket, FeedTone.You, true));
                    Frames(s, 12);
                    if (near != null) s.Hud.Damage(near.Id, near.Pos, 42, Consts.WRocket, false);
                    s.Hud.Hit(false);
                    Frames(s, 4);
                    break;
                }
                case 1:
                {
                    // A battle royale going badly: hurt, overheated, the ground going.
                    p.Health = 24;
                    p.Lives = 2;
                    p.Energy = 20;
                    p.DamageUntil = w.Time + 12;
                    p.Heat = 0.8;
                    p.Overheated = true;
                    s.Hud.Toast("The ground is falling away  ·  it will not stop", 4);
                    s.Hud.FeedKill(Kill("Quill", 0xffd34d, 0, "Ash", 0x9dffa8, 5, Consts.WRocket, FeedTone.None, false, true));
                    Frames(s, 80);
                    s.Hud.Announce("SQUAD ELIMINATED", "The teal hexagons  ·  a bonus life  ·  3 teams left");
                    Frames(s, 40);
                    s.Hud.Hurt(34);
                    if (near != null) s.Hud.Damage(near.Id, near.Pos, 118, Consts.WOrb, true);
                    s.Hud.Hit(true);
                    Frames(s, 5);
                    break;
                }
                case 2:
                    // Shot down, and waiting to come back.
                    p.Health = 0;
                    p.Down = true;
                    p.RespawnAt = w.Time + 2.4;
                    s.Hud.SetDeath("SHOT DOWN", "Vex got you with the Blast Orb");
                    Frames(s, 30);
                    break;
                case 3:
                    // The match is over, and the menu not yet up.
                    s.Hud.ShowBanner("VICTORY", "Last one standing  ·  4 kills", true, SomeStats());
                    Frames(s, 30);
                    break;
                case 4:
                    // Starting up: the arena is being built.
                    s.Hud.SetVisible(false);
                    s.Menu.Loading = 0.42;
                    s.Menu.Visible = true;
                    Frames(s, 2);
                    break;
                case 5:
                    // The start menu, with the mouse over the other mode.
                    s.Hud.SetVisible(false);
                    s.Menu.Show(false);
                    Frames(s, 2);
                    Point(s, width / scale / 2 - 440 + 28 + 320, height / scale / 2 - 320 + 97 + 21 + 23 + 17);
                    break;
                case 6:
                    // The settings, by keyboard: the keys are on the field of view.
                    s.Hud.SetVisible(false);
                    s.Menu.Show(false);
                    s.Menu.Tab = MenuTab.Settings;
                    Frames(s, 2);
                    Frame(s, Key.Down);
                    Frame(s, Key.Down);
                    Frame(s, Key.Down);
                    Frame(s);
                    break;
                case 7:
                    // Paused, with the match behind.
                    p.Health = 81;
                    s.Hud.MenuUp = true;
                    s.Menu.Show(true, GameMode.Deathmatch, false);
                    Frames(s, 2);
                    Frame(s, Key.Down);
                    Frame(s);
                    break;
                default:
                    // How it went.
                    s.Hud.ShowBanner("VICTORY", "Last one standing  ·  4 kills", true, SomeStats());
                    s.Hud.MenuUp = true;
                    s.Menu.SetResult("Victory", "Last one standing  ·  4 kills", SomeStats());
                    s.Menu.Note = which == 8 && width > 2000 ? "Could not build the arena." : "";
                    s.Menu.Show(true, GameMode.Royale, true);
                    Frames(s, 3);
                    break;
            }
        }

        // --- The menu, worked by hand ---

        private static void Check(bool ok, string what)
        {
            if (ok) return;
            failures++;
            Console.WriteLine("FAILED: " + what);
        }

        private static void MenuCheck()
        {
            // (1280 by 720, a pixel to the point: the card's top left corner is at 200, 40.)
            var s = new Stage(GameMode.Deathmatch);
            s.Hud.SetVisible(false);
            SettingsData data = s.Settings.Data;
            int plays = 0, news = 0, leaves = 0, quits = 0;
            s.Menu.OnPlay = () => plays++;
            s.Menu.OnNewMatch = () => news++;
            s.Menu.OnLeave = () => leaves++;
            s.Menu.OnQuit = () => quits++;
            s.Menu.Show(false);
            Frames(s, 2);
            Check(s.Root.WantsPointer, "the menu asks for the pointer");

            // The mouse.
            Click(s, 1030, 106);
            Check(s.Menu.Tab == MenuTab.Settings, "clicking the Settings tab opens it");
            Click(s, 496, 196);
            Check(Math.Abs(data.Sensitivity - 4.1) < 0.06, "clicking the middle of the sensitivity slider puts it there (" + data.Sensitivity + ")");
            Point(s, 496, 196);
            Frame(s, Key.None, true, true);
            Point(s, 560, 300, true);
            Point(s, 700, 300, true);
            Frame(s, Key.None, false, false, true);
            Check(data.Sensitivity == 8.0, "dragging the slider off its end takes it to the end (" + data.Sensitivity + ")");
            Click(s, 500, 232);
            Check(data.InvertY, "clicking On inverts the mouse");
            Click(s, 420, 232);
            Check(!data.InvertY, "clicking Off puts it back");
            Click(s, 612, 376);
            Check(data.CrosshairStyle == CrosshairStyle.Circle, "clicking Circle picks that crosshair");
            Click(s, 479, 412);
            Check(data.CrosshairColor == 0x3fe8ff, "clicking the third colour picks it");
            Click(s, 420, 591);
            Check(!data.Fullscreen, "clicking Off leaves fullscreen");
            Click(s, 420, 627);
            Check(!data.VSync, "clicking Off turns vsync off");

            // The keyboard.
            Frame(s, Key.Escape);
            Check(s.Menu.Tab == MenuTab.Play, "Esc leaves the settings");
            Frame(s, Key.Down);
            Frame(s, Key.Enter);
            Check(plays == 1, "Enter presses Play (" + plays + ")");
            Frame(s, Key.Up);
            Frame(s, Key.Right);
            Check(data.HardBots, "up from Play and right picks hard bots");
            Frame(s, Key.Up);
            Frame(s, Key.Right);
            Check(data.Mode == GameMode.Royale, "up again and right picks the royale");
            Frame(s, Key.Left);
            Check(data.Mode == GameMode.Deathmatch, "left picks the deathmatch again");
            Frame(s, Key.Tab);
            Frame(s, Key.Tab);
            Frame(s, Key.Tab);
            Frame(s, Key.Enter);
            Check(quits == 1 && plays == 1, "Tab three times from the modes is Quit, and Enter presses it (" + quits + ", " + plays + ")");

            // The controller.
            Frame(s, Key.PadTabRight);
            Check(s.Menu.Tab == MenuTab.Settings, "the right shoulder goes to the next tab");
            Frame(s, Key.PadLeft);
            Check(Math.Abs(data.Sensitivity - 7.6) < 1e-9, "left on the pad takes the sensitivity down a notch (" + data.Sensitivity + ")");
            Frame(s, Key.PadDown);
            Frame(s, Key.PadConfirm);
            Check(data.InvertY, "down and A turns invert on");
            Frame(s, Key.PadBack);
            Check(s.Menu.Tab == MenuTab.Play, "B leaves the settings");
            Frame(s, Key.PadTabLeft);
            Check(s.Menu.Tab == MenuTab.Play, "the left shoulder stops at the first tab");

            // Paused.
            s.Menu.Show(true, GameMode.Royale, false);
            Frame(s, Key.Escape);
            Check(plays == 1 && s.Menu.Tab == MenuTab.Match, "the Esc that brought the menu up does not also take it down");
            Frame(s, Key.Escape);
            Check(plays == 2, "Esc after that goes back to the match");
            Click(s, 640, 307);
            Check(news == 1, "clicking Restart starts a new match");
            Click(s, 640, 403);
            Check(leaves == 1, "clicking Leave match leaves it");
            Click(s, 640, 355);
            Check(s.Menu.Tab == MenuTab.Settings, "clicking Settings opens them");

            // Over.
            s.Menu.SetResult("Victory", "Last one standing", SomeStats());
            s.Menu.Show(true, GameMode.Royale, true);
            Frame(s);
            Frame(s, Key.Escape);
            Check(plays == 2, "Esc does nothing once the match is over");
            Frame(s, Key.Enter);
            Check(news == 2, "Enter starts a new match once it is over");

            // Building the arena.
            s.Menu.Show(false);
            s.Menu.Loading = 0.5;
            Frame(s);
            Frame(s, Key.Enter);
            Click(s, 350, 636);
            Check(plays == 2, "nothing plays while the arena is being built");
            s.Menu.Loading = null;
            Click(s, 350, 636);
            Check(plays == 3, "clicking Play plays");
            Click(s, 1032, 640);
            Check(quits == 2, "clicking Quit quits");
            Console.WriteLine("menu: worked by mouse, keyboard and controller");
        }

        // --- Litter ---

        private static void LitterCheck()
        {
            var s = new Stage(GameMode.Deathmatch);
            World w = s.World;
            var cmd = new UserCmd();
            cmd.Ski = true;
            cmd.Forward = 1;
            var rows = new List<HudScoreRow>();
            rows.Add(new HudScoreRow(1, "Vex", 11, false));
            rows.Add(new HudScoreRow(2, "You", 9, true));
            rows.Add(new HudScoreRow(3, "Quill", 4, false));
            FeedKill mine = Kill("You", Looks.PlayerHex, -1, "Vex", 0x3fe8ff, 4, Consts.WRocket, FeedTone.You);
            FeedKill theirs = Kill("Quill", 0xffd34d, 0, "Ash", 0x9dffa8, 5, Consts.WOrb, FeedTone.None, true);
            // (The list of names is made the first time anybody's is asked for, which the HUD does when
            // somebody comes under the crosshair: have that happen now, not in the middle of the count.)
            Looks.BotName(0);
            long made = 0;
            for (int frame = 0; frame < 1000; frame++)
            {
                w.Step(cmd);
                Target near = Nearest(w);
                if (near != null) LookAt(s, near.Pos);
                long before = GC.GetAllocatedBytesForCurrentThread();
                if (frame % 20 == 0 && near != null)
                {
                    s.Hud.Damage(near.Id, near.Pos, 30 + frame % 7, frame % 40 == 0 ? Consts.WRocket : Consts.WOrb, frame % 100 == 0);
                    s.Hud.Hit(frame % 100 == 0);
                }
                if (frame % 45 == 0) s.Hud.Hurt(20);
                if (frame % 60 == 0) s.Hud.FeedKill(frame % 120 == 0 ? mine : theirs);
                if (frame % 90 == 0) s.Hud.FeedLine("Ash took double damage");
                if (frame % 150 == 0) s.Hud.Toast("Deathmatch  ·  the open arena", 1.5);
                if (frame % 30 == 0) s.Hud.SetScores(20, rows);
                Frame(s);
                // (The first four hundred frames are for everything to have been seen once.)
                if (frame >= 400)
                {
                    long now = GC.GetAllocatedBytesForCurrentThread() - before;
                    if (now != 0 && Environment.GetEnvironmentVariable("UI_LITTER") != null) Console.WriteLine("  frame " + frame + ": " + now + " bytes");
                    made += now;
                }
            }
            Check(made == 0, "600 frames of HUD made " + made + " bytes of litter");
            Console.WriteLine("hud: 600 frames with a match going on allocated " + made + " bytes");

            // And the menu, left alone on each of its tabs.
            s.Menu.Show(true, GameMode.Deathmatch, false);
            long menuMade = 0;
            for (int frame = 0; frame < 360; frame++)
            {
                if (frame == 120) s.Menu.Tab = MenuTab.Settings;
                if (frame == 240) s.Menu.Tab = MenuTab.Play;
                long before = GC.GetAllocatedBytesForCurrentThread();
                Frame(s, frame % 50 == 49 ? Key.Down : Key.None);
                if (frame % 120 >= 60) menuMade += GC.GetAllocatedBytesForCurrentThread() - before;
            }
            Check(menuMade == 0, "the menu, left alone, made " + menuMade + " bytes of litter");
            Console.WriteLine("menu: 180 frames across its three tabs allocated " + menuMade + " bytes");
        }
    }
}
