// The menu, drawn over the game: a card in the middle of the screen with a tab for playing, one
// for the match under way (while there is one), and one for the settings.
//
// Every length is in points, as the Mac version has them. It is drawn afresh every frame, and the
// same pass that draws a control finds out whether it was used: see UiContext.

using System;
using System.Globalization;
using Pit.Sim;

namespace Pit.App
{
    public sealed class MenuView
    {
        /// <summary>The card is this wide, and this tall where there is room.</summary>
        public const double CardWidth = 880;
        public const double CardHeight = 640;

        private const string Subtitle = "Dune Sea · ski, boost and shoot across a vast pit of sand";

        private static readonly string[] KeyboardControls =
        {
            "W A S D", "Steer",
            "Mouse", "Look",
            "Space", "Boost — burns energy to climb and fly",
            "Shift", "Burst — a shove the way you are steering; 15 s to recover",
            "Left click", "Blast Orb",
            "Right click", "Pulse Repeater — hold",
            "1 2 3 4", "Change class — twice, if you are up: it costs that life",
            "K", "Respawn (deathmatch)",
            "Enter", "New match, once a match is over",
            "Esc", "Menu",
        };

        private static readonly string[] PadControls =
        {
            "Left stick", "Steer",
            "Right stick", "Look",
            "L2 or A", "Boost — burns energy to climb and fly",
            "L1 or X", "Burst — a shove the way you are steering; 15 s to recover",
            "R2", "Blast Orb",
            "R1", "Pulse Repeater — hold",
            "D-pad", "Change class — twice, if you are up",
            "Y · Menu", "Respawn · pause",
        };

        private static readonly string[] ModeNames = { "Deathmatch", "Solo Royale", "Duos", "Trios", "Capture the Flag", "Domination" };
        private static readonly GameMode[] ModeOrder = { GameMode.Deathmatch, GameMode.Royale, GameMode.Duos, GameMode.Teams, GameMode.Ctf, GameMode.Domination };
        private const string DuosBlurb = "A battle royale in pairs  ·  sixteen teams of two on a bigger bowl  ·  your partner is a bot  ·  you cannot hurt your own side  ·  last team standing wins";
        private const string TriosBlurb = "A battle royale in threes  ·  twelve teams of three on a bigger bowl  ·  your two team-mates are bots  ·  you cannot hurt your own side  ·  last team standing wins";
        private const string CtfBlurb = "Sixteen a side, Blue against Gold, on a longer map with a stone keep at each end. Carry their flag to your stand while yours is on it. A carrier who goes down drops it; touch your own to send it home. First to three, or ahead after fifteen minutes.";
        private const string DominationBlurb = "Thirty-two a side, Blue against Gold, on the biggest map there is. Five places to hold: stand in one with none of the other side there and it comes over to yours. Every place held scores, all the time. First to 1200, or ahead after twelve minutes.";
        private static readonly string[] Skills = { "Regular", "Hard" };
        // (In the order they are offered in: Classes.Order.)
        private static readonly string[] ClassNames = { "Light", "Rocket Guy", "Sniper", "Heavy", "Gorb" };
        private static readonly string[] ClassBlurbs =
        {
            "A little diamond  ·  the smallest, and a quarter quicker under its own power  ·  150 health  ·  quick little diamonds of shots that do less, fired far more often",
            "A ball  ·  the all-rounder  ·  200 health  ·  the Blast Orb and the Pulse Repeater as they have always been",
            "A tall thin pillar  ·  the narrowest and far the tallest  ·  200 health  ·  a bolt eight times as fast that hits two thirds as hard again, with next to no splash: it has to hit  ·  no repeater: the second trigger is a scope, 4× then 8× then back",
            "A great cube  ·  far the biggest, slow and hard to shove  ·  300 health  ·  a slow shell that bursts on anyone it hits, or comes off the ground and bursts a moment later, over twice the splash  ·  a slow repeater that hits twice as hard",
            "A great cloud in your team's colour, high over the field, that nothing can touch  ·  sees the map from above  ·  every kill your side makes earns an orbo: spend them on turrets, healing stations, walls, boost pads, black holes and a great laser  ·  flies low enough to reach: Gold who come up into it are hurt, Blue healed",
        };
        private const string GorbNote = "Capture the flag and domination only: one to a side. Go up or come down in a match with G. As the Gorb, 1 2 3 4 5 choose what to use, left click uses it, right click fires the laser.";
        private const string ClassNote = "Change class in a match with 1 2 3 4. If you are up when you do, it costs you that life.";
        private static readonly string[] Crosshairs = { "Cross", "Dot", "Circle" };
        private static readonly uint[] CrosshairColours = { 0x7dff8a, 0xffffff, 0x3fe8ff, 0xffd34d, 0xff7a2a, 0xff3df2, 0xff5647 };

        private static readonly string DeathmatchBlurb =
            "The open arena  ·  six bots  ·  you come back whenever you are shot down  ·  first to " + Consts.DeathmatchScore.ToString(CultureInfo.InvariantCulture) + " kills";
        private const string RoyaleBlurb = "Nine bots  ·  everyone starts on the rim  ·  the ground falls away from the outside in  ·  last one standing wins";

        // Something to press, by where it is: a tab, one of a few choices, the choices in a row of
        // settings, a button in the stack on the match's tab, and Play itself.
        private static readonly UiFace TabFace = new UiFace(12, true, 1.2, 14, 8);
        private static readonly UiFace ChoiceFace = new UiFace(13, true, 0, 12, 9);
        private static readonly UiFace RowFace = new UiFace(13, true, 0, 12, 7);
        private static readonly UiFace StackFace = new UiFace(14, true, 1.4, 18, 12);
        private static readonly UiFace PlayFace = new UiFace(17, true, 2, 30, 14);

        // Each control's number: see UiContext.
        private const int IdTabs = 1;
        private const int IdMode = 2;
        private const int IdSkill = 3;
        private const int IdPlay = 4;
        private const int IdQuit = 5;
        private const int IdClass = 6;
        private const int IdStack = 10;
        private const int IdSetting = 20;

        private UiDraw d;
        private UiContext ui;
        private MenuModel menu;
        /// <summary>What a button asked for, done once the menu has been drawn: it may well take the menu down.</summary>
        private Action todo;

        // Words that say the same thing from one frame to the next are made once.
        private readonly string[] tabNames = new string[3];
        private readonly MenuTab[] tabOf = new MenuTab[3];
        private string kicker = "";
        private bool kickerOver;
        private GameMode kickerMode;
        private int loadingPercent = -1;
        private string loadingText = "";
        private readonly double[] shownValue = { double.NaN, double.NaN, double.NaN, double.NaN, double.NaN };
        private readonly string[] shownText = { "", "", "", "", "" };
        private readonly double[] columns = new double[16];

        private static double Asc(double px)
        {
            return UiType.Asc(px);
        }

        private static double LineH(double px)
        {
            return UiType.LineH(px);
        }

        /// <summary>Draw the menu on a screen `width` by `height` points, and do whatever was asked of it this frame.</summary>
        public void Draw(UiDraw draw, UiContext context, MenuModel model, double width, double height)
        {
            d = draw;
            ui = context;
            menu = model;
            todo = null;

            // The game behind goes dim, more so towards the corners.
            Veil(width, height);

            double cw = CardWidth;
            double ch = Math.Min(CardHeight, height - 32);
            double cx = Math.Floor((width - cw) / 2);
            double cy = Math.Floor((height - ch) / 2);
            // Its shadow falls a little below it: what shows of that under the card's foot, and the blur round it.
            d.FillRoundRect(cx, cy + 24, cw, ch, 10, UiColor.Rgba(0, 0, 0, 0.3));
            d.Glow(cx, cy + 24, cw, ch, 10, UiColor.Rgba(0, 0, 0, 0.6), 40);
            d.Box(cx, cy, cw, ch, 10, UiPaint.Card, UiPaint.Edge, 1);

            // The name of the game, with the tabs across from it.
            double left = cx + 28;
            double inner = cw - 56;
            double y = cy + 22;
            d.Text("THE PIT", left, y + Asc(34), 34, true, UiPaint.Text, 0, 3.4 / 34);
            y += LineH(34) + 4;
            d.Text(Subtitle, left, y + Asc(13), 13, false, UiPaint.Dim, 0, 1.0 / 13);
            y += LineH(13);
            Tabs(left + inner, y);
            y += 16;
            d.FillRect(cx, y, cw, 1, UiPaint.Edge);
            y += 1 + 20;

            double bottom = cy + ch - 20;
            if (menu.Note.Length > 0)
            {
                d.TextFit(menu.Note, left, cy + ch - 18 - UiType.Desc(13), 13, false, UiPaint.Gold, inner);
                bottom -= LineH(13) + 18;
            }
            switch (menu.Tab)
            {
                case MenuTab.Match: MatchTab(left, y, inner); break;
                case MenuTab.Settings: SettingsTab(left, y, inner); break;
                default: PlayTab(left, y, inner, bottom); break;
            }

            // Enter and Esc, if nothing on the screen had a use for them.
            if (ui.TakeConfirm()) menu.Primary();
            if (ui.TakeBack()) menu.Back();
            Action act = todo;
            todo = null;
            if (act != null) act();
        }

        private readonly double[] veilStops = { 0, 1 };
        private readonly uint[] veilShades = new uint[2];

        private void Veil(double width, double height)
        {
            // (As dark at the corners as 900 points out would be, or as far as the corners are.)
            double reach = Math.Sqrt(width * width + height * height) / 2;
            double far = Math.Min(1, reach / 900);
            veilShades[0] = UiColor.Rgba(8, 9, 13, 0.55);
            veilShades[1] = UiColor.Rgba(8, 9, 13, 0.55 + 0.31 * far);
            double rx = width / 2 * Math.Sqrt(2);
            d.FillRadial(width / 2, height / 2, rx, rx * height / width, veilStops, veilShades, 2);
        }

        private void Label(string text, double x, double y)
        {
            d.Text(text, x, y + Asc(11), 11, true, UiPaint.Dim, 0, 1.8 / 11);
        }

        // --- The tabs ---

        /// <summary>The tabs, with their right-hand end at `right` and their feet on `bottom`.</summary>
        private void Tabs(double right, double bottom)
        {
            int n = 0;
            if (menu.Paused)
            {
                tabNames[n] = UiWords.Upper(MenuModel.ModeTitle(menu.SessionMode));
                tabOf[n++] = MenuTab.Match;
            }
            else if (menu.Tab == MenuTab.Match) menu.Tab = MenuTab.Play;
            tabNames[n] = "SINGLE PLAYER";
            tabOf[n++] = MenuTab.Play;
            tabNames[n] = "SETTINGS";
            tabOf[n++] = MenuTab.Settings;

            int index = 0;
            for (int i = 0; i < n; i++)
            {
                if (tabOf[i] == menu.Tab) index = i;
            }
            // (A controller's shoulder buttons go from one tab to the next.)
            int to = index + ui.TakeTabStep();
            if (to >= 0 && to < n) index = to;
            double h = TabFace.Height;
            double w = ui.ChoiceWidth(tabNames, n, TabFace);
            ui.Choice(IdTabs, right - w, bottom - h, 0, h, tabNames, n, ref index, TabFace);
            menu.Tab = tabOf[index];
        }

        // --- Single player ---

        private void PlayTab(double x, double y, double w, double bottom)
        {
            GameSettings settings = menu.Settings;
            SettingsData data = settings.Data;
            Label("MODE", x, y);
            y += LineH(11) + 10;
            int mode = Array.IndexOf(ModeOrder, data.Mode);
            if (ui.Choice(IdMode, x, y, w, ChoiceFace.Height, ModeNames, ModeNames.Length, ref mode, ChoiceFace))
            {
                data.Mode = ModeOrder[mode >= 0 && mode < ModeOrder.Length ? mode : 0];
                settings.Commit();
            }
            y += ChoiceFace.Height + 10;
            string blurb = data.Mode == GameMode.Ctf ? CtfBlurb
                : data.Mode == GameMode.Domination ? DominationBlurb
                : data.Mode == GameMode.Deathmatch ? DeathmatchBlurb
                : data.Mode == GameMode.Duos ? DuosBlurb
                : data.Mode == GameMode.Teams ? TriosBlurb
                : RoyaleBlurb;
            int lines = d.TextWrap(blurb, x, y + Asc(12.5), 12.5, false, UiPaint.Dim, w, LineH(12.5));
            y += lines * LineH(12.5) + 10 + 12;

            Label("CLASS", x, y);
            y += LineH(11) + 10;
            int slot = 0;
            for (int i = 0; i < Classes.Order.Length; i++)
            {
                if (Classes.Order[i] == data.Class) slot = i;
            }
            // (The Gorb is offered only where there is one: capture the flag and domination.)
            bool gorbHere = Modes.Objective(data.Mode);
            if (gorbHere && data.Gorb) slot = Classes.Order.Length;
            if (ui.Choice(IdClass, x, y, gorbHere ? Math.Min(w, 650) : 520, ChoiceFace.Height, ClassNames, gorbHere ? 5 : 4, ref slot, ChoiceFace))
            {
                if (slot < Classes.Order.Length)
                {
                    data.Class = Classes.Order[slot];
                    data.Gorb = false;
                }
                else
                {
                    data.Gorb = true;
                }
                settings.Commit();
            }
            y += ChoiceFace.Height + 10;
            lines = d.TextWrap(ClassBlurbs[slot], x, y + Asc(12.5), 12.5, false, UiPaint.Dim, w, LineH(12.5));
            y += lines * LineH(12.5) + 4;
            lines = d.TextWrap(slot == Classes.Order.Length ? GorbNote : ClassNote, x, y + Asc(12.5), 12.5, false, UiPaint.Dim, w, LineH(12.5));
            y += lines * LineH(12.5) + 10 + 12;

            Label("BOT DIFFICULTY", x, y);
            y += LineH(11) + 10;
            int skill = data.HardBots ? 1 : 0;
            if (ui.Choice(IdSkill, x, y, 280, ChoiceFace.Height, Skills, 2, ref skill, ChoiceFace))
            {
                data.HardBots = skill == 1;
                settings.Commit();
            }

            // Along the bottom: Play, and the way out.
            double ph = PlayFace.Height;
            double py = bottom - ph;
            if (menu.Loading != null)
            {
                Building(x, py, 300, ph, menu.Loading.Value);
                ui.StartOn(IdMode);
            }
            else
            {
                if (ui.Button(IdPlay, x, py, 300, ph, "PLAY", PlayFace, true)) todo = menu.OnPlay;
                ui.StartOn(IdPlay);
            }
            double qw = ui.FaceWidth("QUIT", StackFace);
            double qh = StackFace.Height;
            if (ui.Button(IdQuit, x + w - qw, bottom - qh, qw, qh, "QUIT", StackFace)) todo = menu.OnQuit;
        }

        /// <summary>Where Play will be, while the arena is being built: it fills from the left as that gets on.</summary>
        private void Building(double x, double y, double w, double h, double done)
        {
            int percent = (int)Math.Floor(Math.Max(0, Math.Min(1, done)) * 100 + 0.5);
            if (percent != loadingPercent)
            {
                loadingPercent = percent;
                loadingText = "BUILDING ARENA… " + UiWords.Number(percent) + "%";
            }
            d.FillRoundRect(x, y, w, h, 6, UiColor.Fade(UiPaint.Accent, 0.22));
            if (percent > 0)
            {
                d.PathClear();
                d.PathRoundRect(x, y, w, h, 6);
                d.PathKeepLeft(x + w * percent / 100.0);
                d.Fill(UiColor.Fade(UiPaint.Accent, 0.6));
            }
            d.StrokeRoundRect(x, y, w, h, 6, UiColor.Fade(UiPaint.Accent, 0.6), 1);
            // (In a smaller face than Play's own, to fit.)
            d.Text(loadingText, x + w / 2, y + h / 2 - LineH(13) / 2 + Asc(13), 13, true, UiPaint.Text, 0.5, 1.6 / 13);
        }

        // --- The match under way ---

        private void MatchTab(double x, double y, double w)
        {
            bool over = menu.SessionOver;
            if (kicker.Length == 0 || over != kickerOver || menu.SessionMode != kickerMode)
            {
                kickerOver = over;
                kickerMode = menu.SessionMode;
                kicker = ((over ? "Match over  ·  " : "Paused  ·  ") + MenuModel.ModeTitle(menu.SessionMode)).ToUpperInvariant();
            }
            double mid = x + w / 2;
            d.Text(kicker, mid, y + Asc(11), 11, true, UiPaint.Accent, 0.5, 2.2 / 11);
            y += LineH(11) + 6;
            string title = menu.ResultTitle.Length == 0 ? (over ? "MATCH OVER" : "PAUSED") : UiWords.Upper(menu.ResultTitle);
            d.Text(title, mid, y + Asc(34), 34, true, over ? UiPaint.Gold : UiPaint.Text, 0.5, 3.4 / 34);
            y += LineH(34);
            if (menu.ResultSub.Length > 0)
            {
                y += 4;
                d.Text(menu.ResultSub, mid, y + Asc(14), 14, false, UiPaint.Dim, 0.5);
                y += LineH(14);
            }
            if (over && menu.Stats != null) y = StatsBlock(menu.Stats, mid, y + 16);

            y += 22;
            double bx = mid - 170;
            double bh = StackFace.Height;
            int id = IdStack;
            ui.StartOn(id);
            if (over)
            {
                if (ui.Button(id++, bx, y, 340, bh, "NEW MATCH", StackFace, true)) todo = menu.OnNewMatch;
                y += bh + 8;
            }
            else
            {
                if (ui.Button(id++, bx, y, 340, bh, "RESUME", StackFace, true)) todo = menu.OnPlay;
                y += bh + 8;
                if (ui.Button(id++, bx, y, 340, bh, "RESTART", StackFace)) todo = menu.OnNewMatch;
                y += bh + 8;
            }
            if (ui.Button(id++, bx, y, 340, bh, "SETTINGS", StackFace)) menu.Tab = MenuTab.Settings;
            y += bh + 8;
            if (ui.Button(id, bx, y, 340, bh, "LEAVE MATCH", StackFace)) todo = menu.OnLeave;
        }

        /// <summary>How a match went: the headline numbers in a row of tiles, and a table by weapon under them. Returns where it ends.</summary>
        private double StatsBlock(MatchStats stats, double mid, double y)
        {
            const double width = 520;
            double x = mid - width / 2;
            int tiles = stats.TileNames == null || stats.TileValues == null ? 0 : Math.Min(stats.TileNames.Length, stats.TileValues.Length);
            if (tiles > 0)
            {
                double tw = (width - 8 * (tiles - 1)) / tiles;
                double th = 8 + LineH(18) + 2 + LineH(9.5) + 8;
                for (int i = 0; i < tiles; i++)
                {
                    double tx = x + i * (tw + 8);
                    d.FillRoundRect(tx, y, tw, th, 6, UiPaint.Plate);
                    d.Text(stats.TileValues[i], tx + tw / 2, y + 8 + Asc(18), 18, true, UiPaint.Text, 0.5);
                    d.Text(UiWords.Upper(stats.TileNames[i]), tx + tw / 2, y + 8 + LineH(18) + 2 + Asc(9.5), 9.5, true, UiPaint.Dim, 0.5, 1.2 / 9.5);
                }
                y += th;
            }
            int n = stats.Columns == null || stats.Rows == null ? 0 : Math.Min(stats.Columns.Length, columns.Length);
            if (n == 0) return y;
            if (tiles > 0) y += 12;
            // Each column is as wide as the widest thing in it; the first reads from the left, the rest are figures and line up on the right.
            double total = 0;
            for (int j = 0; j < n; j++)
            {
                double cw = d.TextWidth(UiWords.Upper(stats.Columns[j]), 9.5, true, 1.2 / 9.5);
                for (int r = 0; r < stats.Rows.Length; r++)
                {
                    string[] row = stats.Rows[r];
                    if (j < row.Length) cw = Math.Max(cw, d.TextWidth(row[j], 12.5, j == 0));
                }
                columns[j] = cw;
                total += cw + (j > 0 ? 18 : 0);
            }
            double gx = mid - total / 2;
            for (int j = 0; j < n; j++)
            {
                double at = j == 0 ? gx : gx + columns[j];
                double align = j == 0 ? 0 : 1;
                d.Text(UiWords.Upper(stats.Columns[j]), at, y + Asc(9.5), 9.5, true, UiPaint.Dim, align, 1.2 / 9.5);
                double ry = y + LineH(9.5) + 4;
                for (int r = 0; r < stats.Rows.Length; r++)
                {
                    string[] row = stats.Rows[r];
                    if (j < row.Length) d.Text(row[j], at, ry + Asc(12.5), 12.5, j == 0, j == 0 ? UiPaint.Text : UiPaint.Dim, align);
                    ry += LineH(12.5) + 4;
                }
                gx += columns[j] + 18;
            }
            return y + LineH(9.5) + stats.Rows.Length * (LineH(12.5) + 4);
        }

        // --- Settings ---

        private const double RowHeight = 30;
        private const double RowLabel = 150;
        private const double RowControl = 268;
        private double rowY;
        private double rowX;

        private void SettingsTab(double x, double y, double w)
        {
            GameSettings settings = menu.Settings;
            SettingsData data = settings.Data;
            bool changed = false;
            rowX = x;
            rowY = y;
            ui.StartOn(IdSetting);

            Label("MOUSE AND SOUND", x, rowY);
            rowY += LineH(11) + 4 + 6;
            changed |= Number(0, "Mouse sensitivity", ref data.Sensitivity, SettingRange.Sensitivity, 0);
            changed |= Switch(1, "Invert mouse Y", ref data.InvertY);
            changed |= Number(2, "Field of view", ref data.Fov, SettingRange.Fov, 1);
            changed |= Number(3, "Volume", ref data.Volume, SettingRange.Volume, 2);
            changed |= Number(4, "Crosshair size", ref data.CrosshairSize, SettingRange.CrosshairSize, 3);
            RowName("Crosshair");
            int style = (int)data.CrosshairStyle;
            if (ui.Choice(IdSetting + 5, rowX + RowLabel + 12, rowY, RowControl, RowHeight, Crosshairs, 3, ref style, RowFace))
            {
                data.CrosshairStyle = (CrosshairStyle)style;
                changed = true;
            }
            rowY += RowHeight + 6;
            RowName("Crosshair colour");
            changed |= ui.Swatches(IdSetting + 6, rowX + RowLabel + 12, rowY, RowHeight, CrosshairColours, ref data.CrosshairColor);
            rowY += RowHeight + 6;

            rowY += 12;
            Label("GRAPHICS", x, rowY);
            rowY += LineH(11) + 4 + 6;
            changed |= Number(7, "Resolution", ref data.RenderScale, SettingRange.RenderScale, 2);
            changed |= Switch(8, "Auto resolution", ref data.AutoScale);
            changed |= Switch(9, "Show FPS", ref data.ShowFps);
            changed |= Switch(10, "Fullscreen", ref data.Fullscreen);
            changed |= Switch(11, "VSync", ref data.VSync);
            if (changed) settings.Commit();

            // Beside them: what does what.
            double rx = x + 430 + 32;
            double rw = w - 430 - 32;
            double ry = y;
            Label("CONTROLS", rx, ry);
            ry += LineH(11) + 4 + 6;
            ry = Controls(KeyboardControls, rx, ry, rw);
            ry += 2 + 10;
            Label("CONTROLLER", rx, ry);
            ry += LineH(11) + 4 + 6;
            Controls(PadControls, rx, ry, rw);
        }

        private void RowName(string name)
        {
            d.Text(name, rowX, rowY + RowHeight / 2 - LineH(13) / 2 + Asc(13), 13, false, UiPaint.Text);
        }

        /// <summary>A setting that is a number: a slider, and what it stands at beside it. `how` is the way that is written.</summary>
        private bool Number(int index, string name, ref double value, SettingRange range, int how)
        {
            RowName(name);
            double x = rowX + RowLabel + 12;
            bool changed = ui.Slider(IdSetting + index, x, rowY, RowControl - 12 - 44, RowHeight, ref value, range.Min, range.Max, range.Step);
            int slot = index == 7 ? 1 : index;
            if (shownValue[slot] != value)
            {
                shownValue[slot] = value;
                CultureInfo inv = CultureInfo.InvariantCulture;
                shownText[slot] = how == 0 ? value.ToString("0.00", inv)
                    : how == 1 ? Math.Floor(value + 0.5).ToString("0", inv)
                    : how == 2 ? Math.Floor(value * 100 + 0.5).ToString("0", inv) + "%"
                    : value.ToString("0.0", inv);
            }
            d.Text(shownText[slot], x + RowControl - 22, rowY + RowHeight / 2 - LineH(12) / 2 + Asc(12), 12, false, UiPaint.Dim, 0.5);
            rowY += RowHeight + 6;
            return changed;
        }

        private bool Switch(int index, string name, ref bool value)
        {
            RowName(name);
            bool changed = ui.Toggle(IdSetting + index, rowX + RowLabel + 12, rowY, 150, RowHeight, ref value, RowFace);
            rowY += RowHeight + 6;
            return changed;
        }

        /// <summary>A list of what does what: the key or the button, and what it is for. Returns where it ends.</summary>
        private double Controls(string[] rows, double x, double y, double w)
        {
            double line = LineH(11.5);
            for (int i = 0; i + 1 < rows.Length; i += 2)
            {
                d.Text(rows[i], x, y + Asc(11.5), 11.5, true, UiPaint.Text);
                int lines = d.TextWrap(rows[i + 1], x + 94, y + Asc(11.5), 11.5, false, UiPaint.Dim, w - 94, line);
                y += Math.Max(1, lines) * line + 4;
            }
            return y;
        }
    }
}
