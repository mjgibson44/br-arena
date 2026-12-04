// The heads-up display, drawn over the game: painted afresh every frame from HudModel.
//
// Every length below is in points, as the Mac version has them (which are the web version's CSS
// pixels); the pen multiplies by the screen's scale on the way out. Where things sit is worked out
// from the size of the screen the way the style sheet did it: so far in from a corner, or a
// fraction of the way across.

using System;
using Pit.Sim;

namespace Pit.App
{
    public sealed class HudView
    {
        // --- Colours ---

        private static uint Rgba(double r, double g, double b, double a = 1)
        {
            return UiColor.Rgba(r, g, b, a);
        }

        private static uint Hex(uint h, double a = 1)
        {
            return UiColor.Hex(h, a);
        }

        private static readonly uint TextColor = Hex(0xeef1f6);
        private static readonly uint Dim = Hex(0x9aa3b2);
        private static readonly uint Accent = Hex(0xff7a2a);
        private static readonly uint Panel = Rgba(14, 16, 22, 0.62);
        private static readonly uint PanelEdge = Rgba(255, 255, 255, 0.09);

        private static readonly uint CrossOutline = Rgba(0, 0, 0, 0.55);
        private static readonly uint RingOutline = Rgba(0, 0, 0, 0.5);
        private static readonly uint HitOutline = Rgba(0, 0, 0, 0.6);
        private static readonly uint HitKill = Hex(0xff5647);

        private static readonly uint VignetteIn = Rgba(255, 30, 20, 0);
        private static readonly uint VignetteOut = Rgba(255, 30, 20, 0.75);
        private static readonly uint DeathIn = Rgba(40, 6, 8, 0.5);
        private static readonly uint DeathOut = Rgba(10, 4, 8, 0.86);
        private static readonly uint DeathTitle = Hex(0xff6a5c);
        private static readonly uint DeathSub = Hex(0xe3e7ee);

        private static readonly uint Buff = Hex(0xffd040);
        private static readonly uint BuffText = Hex(0x1a1304);
        private static readonly uint BuffGlow = Rgba(255, 208, 64, 0.6);

        private static readonly uint Raised = Hex(0xffd76a);
        private static readonly uint Low = Hex(0xff5647);

        private static readonly uint PipBorder = Rgba(255, 255, 255, 0.28);
        private static readonly uint PipBack = Rgba(8, 9, 14, 0.5);
        private static readonly uint PipHeart = Rgba(255, 255, 255, 0.22);
        private static readonly uint PipGlow = Rgba(255, 122, 42, 0.55);

        private static readonly uint BoostBack = Rgba(10, 11, 16, 0.55);
        private static readonly uint Boost = Hex(0x54d8ff);
        private static readonly uint HpBack = Rgba(10, 11, 16, 0.6);
        private static readonly uint HpLow = Hex(0xff3b30);

        private static readonly uint MateName = Hex(0xe3e7ee);
        private static readonly uint MateBack = Rgba(8, 9, 14, 0.55);
        private static readonly uint MateFill = Hex(0x6fe47c);
        private static readonly uint PinName = Hex(0xffd2b0);
        private static readonly uint PinShadow = Rgba(0, 0, 0, 0.55);

        private static readonly uint TileBack = Rgba(12, 13, 18, 0.8);
        private static readonly uint TileBorder = Rgba(255, 255, 255, 0.12);
        private static readonly uint TileIcon = Hex(0x6d7380);
        private static readonly uint TileSweep = Rgba(4, 5, 9, 0.78);
        private static readonly uint TileReadyBorder = Hex(0xffd2b0);
        private static readonly uint TileReadyGlow = Rgba(255, 122, 42, 0.75);
        private static readonly uint TileReadyIcon = Hex(0x1c0d03);
        private static readonly uint TileReadySweep = Rgba(30, 12, 2, 0.6);
        private static readonly uint TileOverBack = Rgba(40, 8, 6, 0.85);
        private static readonly uint TileOverNum = Hex(0xffb0a6);
        private static readonly uint TileAlarm = Rgba(255, 86, 71, 0.7);

        private static readonly uint AnnounceGlow = Rgba(255, 122, 42, 1);

        private static readonly uint FeedShadow = Rgba(0, 0, 0, 0.55);
        private static readonly uint KfText = Hex(0xc3cad6);
        private static readonly uint KfEdge = Rgba(255, 255, 255, 0.28);
        private static readonly uint KfEdgeYou = Hex(0x9dffa8);
        private static readonly uint KfEdgeMe = Hex(0xff8d80);
        private static readonly uint KfGold = Hex(0xffd34d);
        private static readonly uint KfWordsOut = Hex(0xffe27a);
        private static readonly uint KfPlate = Rgba(12, 14, 20, 0.8);
        private static readonly uint KfPlateYou = Rgba(22, 58, 34, 0.86);
        private static readonly uint KfPlateMe = Rgba(70, 20, 22, 0.86);
        private static readonly uint KfSweep = Rgba(255, 255, 255, 0.5);
        private static readonly uint KfSweepYou = Rgba(157, 255, 168, 0.7);
        private static readonly uint KfSweepMe = Rgba(255, 141, 128, 0.7);
        private static readonly uint KfStrike = Rgba(255, 211, 77, 0.85);
        private static readonly uint KfBlastGlow = Rgba(255, 122, 42, 0.9);
        private static readonly uint KfPulse = Hex(0x3fe8ff);
        private static readonly uint KfPulseGlow = Rgba(63, 232, 255, 0.9);
        private static readonly uint KfTagText = Hex(0x1c1505);
        private static readonly uint KfSelfBack = Rgba(255, 255, 255, 0.12);

        private static readonly uint BannerBack = Rgba(12, 13, 19, 0.78);
        private static readonly uint BannerEdge = Rgba(255, 86, 71, 0.55);
        private static readonly uint BannerEdgeWon = Rgba(255, 215, 106, 0.7);
        private static readonly uint BannerRule = Rgba(255, 255, 255, 0.12);

        private static readonly uint Score = Rgba(12, 13, 19, 0.45);
        private static readonly uint ScoreMe = Rgba(255, 122, 42, 0.28);

        private static readonly uint TagHealth = Hex(0x8dffa6);
        private static readonly uint NameTag = Hex(0xf2f5fa);

        // --- Type ---

        /// <summary>A face from the style sheet: size in points, whether it is one of the heavy weights, letter-spacing in ems.</summary>
        private struct Face
        {
            public readonly double Size;
            public readonly bool Bold;
            public readonly double Track;

            public Face(double size, bool bold = false, double track = 0)
            {
                Size = size;
                Bold = bold;
                Track = track;
            }
        }

        private static readonly Face FDeathTitle = new Face(44, true, 0.16);
        private static readonly Face FDeathSub = new Face(14, false, 0.06);
        private static readonly Face FDeathCount = new Face(22, true, 0.08);
        private static readonly Face FBuff = new Face(12, true, 0.14);
        private static readonly Face FSelfValue = new Face(60, true);
        private static readonly Face FSmallLabel = new Face(10.5, false, 0.16);
        private static readonly Face FClass = new Face(11.5, true, 0.16);
        private static readonly Face FCountValue = new Face(30, true);
        private static readonly Face FTileNum = new Face(26, true);
        private static readonly Face FTileKey = new Face(10, true, 0.1);
        private static readonly Face FFps = new Face(12);
        private static readonly Face FToast = new Face(13, false, 0.06);
        private static readonly Face FAnnounceTitle = new Face(44, true, 0.14);
        private static readonly Face FAnnounceSub = new Face(14, false, 0.1);
        private static readonly Face FKf = new Face(13, true, 0.07);
        private static readonly Face FKfText = new Face(13, true, 0.04);
        private static readonly Face FKfTag = new Face(10, true, 0.14);
        private static readonly Face FBannerTitle = new Face(40, true, 0.16);
        private static readonly Face FBannerSub = new Face(14, false, 0.06);
        private static readonly Face FBannerHint = new Face(11.5, false, 0.1);
        private static readonly Face FStatValue = new Face(24, true);
        private static readonly Face FStatLabel = new Face(10.5, false, 0.14);
        private static readonly Face FStatHead = new Face(10.5, true, 0.12);
        private static readonly Face FStatCell = new Face(12.5);
        private static readonly Face FScore = new Face(13);
        private static readonly Face FScoreBold = new Face(13, true);
        private static readonly Face FDmg = new Face(19, true);
        private static readonly Face FDmgKill = new Face(25, true);
        private static readonly Face FTag = new Face(17, true, 0.04);
        private static readonly Face FNameTag = new Face(12, true, 0.08);
        private static readonly Face FMate = new Face(10.5, false, 0.14);
        private static readonly Face FPin = new Face(11, true, 0.08);
        private static readonly Face FSide = new Face(26, true);
        private static readonly Face FClock = new Face(20, true, 0.02);
        private static readonly Face FPlace = new Face(13, true);
        private static readonly Face FMark = new Face(10.5, false, 0.1);

        private static double Asc(double px)
        {
            return UiType.Asc(px);
        }

        private static double Desc(double px)
        {
            return UiType.Desc(px);
        }

        private static double LineH(double px)
        {
            return UiType.LineH(px);
        }

        // --- What is kept from one frame to the next ---

        private UiDraw d;
        private HudModel m;
        private double W, H;
        private readonly double[] stops = new double[2];
        private readonly uint[] shades = new uint[2];
        private readonly double[] widths = new double[16];
        // The outline of the inside of a tile, going round from the middle of its top edge, and the bearing of each point from the middle.
        private const int TileCorner = 8;
        private const int TileRound = 1 + (TileCorner + 1) * 4;
        private readonly double[] tileX = new double[TileRound];
        private readonly double[] tileY = new double[TileRound];
        private readonly double[] tileAngle = new double[TileRound];

        /// <summary>Paint the HUD as the model has it now, on a screen `width` by `height` points.</summary>
        public void Draw(UiDraw draw, HudModel model, double width, double height)
        {
            if (!model.Visible || width <= 0 || height <= 0) return;
            d = draw;
            m = model;
            W = width;
            H = height;
            // (Back to front, in the order the page stacked them.)
            Vignette();
            WorldMarks();
            if (m.Gorb)
            {
                Status();
                GorbPanel();
                GorbCursor();
            }
            else
            {
                if (!m.Spectating)
                {
                    Crosshair();
                    HitMarker();
                }
                BuffTag();
                Death();
                SelfCorner();
                Status();
                BoostTank();
                HealthBar();
                Tiles();
            }
            Fps();
            Feed();
            Toast();
            Announce();
            Banner();
            d.ClearShadow();
        }

        // --- The Gorb: what it has, and where its cursor is ---

        private static readonly Face FGorbTitle = new Face(11.5, true, 0.16);
        private static readonly Face FGorbOrbos = new Face(34, true);
        private static readonly Face FGorbLine = new Face(13, true, 0.04);
        private static readonly Face FGorbHint = new Face(12, false, 0.05);
        private static readonly uint OrboColor = Hex(0x9be8ff);

        /// <summary>Bottom left: orbos in hand, and the five things to spend them on, the chosen one lit.</summary>
        private void GorbPanel()
        {
            const double w = 300;
            double lineH = 24;
            int rows = m.GorbLines.Length;
            double h = 18 + LineH(34) + 10 + lineH * rows + 12 + LineH(12) + 16;
            double x = 22;
            double y = H - 22 - h;
            d.Box(x, y, w, h, 8, Panel, PanelEdge, 1);
            double top = y + 14;
            Put("GORB  ·  ORBOS", FGorbTitle, x + 16, top + Asc(11.5), 0, Dim);
            Put(m.GorbOrbos, FGorbOrbos, x + w - 16, top + 8 + Asc(34), 1, OrboColor);
            top += LineH(34) + 10;
            for (int i = 0; i < rows; i++)
            {
                bool chosen = m.GorbChosen == i;
                double ly = top + i * lineH;
                if (chosen) d.FillRoundRect(x + 8, ly - 2, w - 16, lineH, 5, Rgba(255, 255, 255, 0.12));
                uint c = !m.GorbAfford[i] ? Dim : chosen ? Accent : TextColor;
                Put(m.GorbLines[i], FGorbLine, x + 16, ly + 4 + Asc(13), 0, c);
            }
            top += lineH * rows + 12;
            d.TextFit(m.GorbHint, x + 16, top + Asc(12), 12, false, m.GorbHintBad ? Low : Dim, w - 32, 0.05);
        }

        /// <summary>The cursor: a ring with a dot, white where what is chosen can go, red where it cannot.</summary>
        private void GorbCursor()
        {
            if (!m.CursorShown) return;
            double cx = m.CursorX;
            double cy = m.CursorY;
            uint c = m.CursorOk ? TextColor : Low;
            d.StrokeCircle(cx, cy, 11, CrossOutline, 4);
            d.StrokeCircle(cx, cy, 11, c, 2);
            d.FillCircle(cx, cy, 2.5, c);
        }

        // --- Tools ---

        private double Width(string s, Face f)
        {
            return d.TextWidth(s, f.Size, f.Bold, f.Track);
        }

        /// <summary>Set a string with its baseline at `baseline`: its left end at x, or (align 0.5, 1) its middle or right end. Returns how wide it was.</summary>
        private double Put(string s, Face f, double x, double baseline, double align, uint color)
        {
            return d.Text(s, x, baseline, f.Size, f.Bold, color, align, f.Track);
        }

        /// <summary>A gradient from the middle of the screen out to its corners, as wide and as tall as the screen is.</summary>
        private void Oval(double from, uint inner, uint outer)
        {
            stops[0] = from;
            stops[1] = 1;
            shades[0] = inner;
            shades[1] = outer;
            double reach = W / 2 * Math.Sqrt(2);
            d.FillRadial(W / 2, H / 2, reach, reach * H / W, stops, shades, 2);
        }

        // --- Red at the edges, on being hurt ---

        private void Vignette()
        {
            double age = m.Now - m.HurtAt;
            if (!(m.HurtStrength > 0) || age < 0 || age >= 0.45) return;
            d.Save();
            d.Opacity(m.HurtStrength * (1 - UiEase.Out(age / 0.45)));
            Oval(0.45, VignetteIn, VignetteOut);
            d.Restore();
        }

        // --- Written over things in the world ---

        private void WorldMarks()
        {
            // (These go where the world puts them, wherever that is between one pixel and the next.)
            d.SnapText = false;
            d.SetShadow(3, 1, 1.3);
            // What each pickup is.
            for (int i = 0; i < m.TagCount; i++)
            {
                HudTag t = m.Tags[i];
                Put(t.Gold ? "2x" : "+100", FTag, t.X, t.Y - Desc(17), 0.5, t.Gold ? Buff : TagHealth);
            }
            // Who you are looking at.
            if (m.NameTagShown && m.NameTagText.Length > 0)
            {
                Put(m.NameTagText, FNameTag, m.NameTagX, m.NameTagY - Desc(12), 0.5, NameTag);
            }
            // Your own side: a pin over each of them, wherever they are, with their name.
            for (int i = 0; i < m.MateCount; i++)
            {
                HudMate mate = m.Mates[i];
                if (!mate.PinShown) continue;
                Triangle(mate.PinX, mate.PinY + 1.5, PinShadow);
                Triangle(mate.PinX, mate.PinY, Accent);
                Put(mate.Name, FPin, mate.PinX, mate.PinY - 12 - 3 - Desc(11), 0.5, PinName);
            }
            // What the match is played for: a pin over each flag and each place, and how far off it is.
            for (int i = 0; i < m.MarkCount; i++)
            {
                HudMark mark = m.Marks[i];
                if (!mark.Shown) continue;
                uint colour = Hex(mark.Hex);
                Triangle(mark.X, mark.Y + 1.5, PinShadow);
                Triangle(mark.X, mark.Y, colour);
                Put(mark.Label, FPin, mark.X, mark.Y - 12 - 3 - Desc(11) - LineH(10.5), 0.5, colour);
                Put(mark.Far, FMark, mark.X, mark.Y - 12 - 3 - Desc(10.5), 0.5, MateName);
            }
            // What you have done to them.
            d.SetShadow(2.5, 1, 1.4);
            for (int i = 0; i < m.Numbers.Length; i++)
            {
                HudDamageNumber n = m.Numbers[i];
                if (!n.Shown) continue;
                Face f = n.Killed ? FDmgKill : FDmg;
                d.Save();
                d.Opacity(n.Opacity);
                d.Translate(n.X, n.Y - (24 + n.Rise));
                if (n.Scale != 1) d.Scale(n.Scale);
                Put(n.Text, f, 0, Asc(f.Size) - LineH(f.Size) / 2, 0.5, Hex(n.Color));
                d.Restore();
            }
            d.ClearShadow();
            d.SnapText = true;
        }

        /// <summary>A pin's point: sixteen across and twelve tall, pointing down at (x, y).</summary>
        private void Triangle(double x, double y, uint color)
        {
            d.PathClear();
            d.PathPoint(x - 8, y - 12);
            d.PathPoint(x + 8, y - 12);
            d.PathPoint(x, y);
            d.Fill(color);
        }

        // --- Crosshair and hit marker ---

        /// <summary>A bar of the crosshair's colour with a pixel of dark all round it, so it shows against anything.</summary>
        private void Bar(double x, double y, double w, double h, double k, uint color)
        {
            double cx = W / 2;
            double cy = H / 2;
            d.FillRectCrisp(cx + (x - 1) * k, cy + (y - 1) * k, (w + 2) * k, (h + 2) * k, CrossOutline);
            d.FillRectCrisp(cx + x * k, cy + y * k, w * k, h * k, color);
        }

        private void Crosshair()
        {
            double k = m.Settings.CrosshairSize;
            double cx = W / 2;
            double cy = H / 2;
            uint color = Hex(m.Settings.CrosshairColor);
            switch (m.Settings.CrosshairStyle)
            {
                case CrosshairStyle.Cross:
                    Bar(-1, -11, 2, 7, k, color);
                    Bar(4, -1, 7, 2, k, color);
                    Bar(-1, 4, 2, 7, k, color);
                    Bar(-11, -1, 7, 2, k, color);
                    Bar(-1, -1, 2, 2, k, color);
                    break;
                case CrosshairStyle.Circle:
                    d.StrokeCircle(cx, cy, 10.5 * k, RingOutline, k);
                    d.StrokeCircle(cx, cy, 9 * k, color, 2 * k);
                    d.StrokeCircle(cx, cy, 7.5 * k, RingOutline, k);
                    Bar(-1, -1, 2, 2, k, color);
                    break;
                default:
                    d.FillCircle(cx, cy, 3 * k, CrossOutline);
                    d.FillCircle(cx, cy, 2 * k, color);
                    break;
            }
        }

        /// <summary>Four diagonal ticks about the crosshair, flashed on a hit: it jumps out, settles, and fades.</summary>
        private void HitMarker()
        {
            bool killed = m.HitKilled;
            double t = (m.Now - m.HitAt) / (killed ? 0.42 : 0.24);
            if (t < 0 || t >= 1) return;
            double p = UiEase.Out(t);
            double opacity = 1.0;
            double grow = 1.0;
            if (p < 0.35)
            {
                double from = killed ? 1.5 : 1.15;
                grow = from + (1 - from) * (p / 0.35);
            }
            else
            {
                double k = (p - 0.35) / 0.65;
                opacity = 1 - k;
                grow = 1 - 0.1 * k;
            }
            double thick = killed ? 3 : 2.5;
            uint color = killed ? HitKill : UiColor.White;
            d.Save();
            d.Opacity(opacity);
            d.Translate(W / 2, H / 2);
            d.Scale(grow);
            // Each tick is 11 long, tucked into a corner of a 34 by 34 square and turned to point at the middle.
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < 4; i++)
                {
                    bool onLeft = i % 2 == 0;
                    bool onTop = i < 2;
                    d.Save();
                    d.Translate(onLeft ? -11.5 : 11.5, onTop ? -13 + thick / 2 : 13 - thick / 2);
                    d.Rotate((onLeft == onTop ? 45 : -45) * Math.PI / 180);
                    if (pass == 0) d.FillRect(-6.5, -thick / 2 - 1, 13, thick + 2, HitOutline);
                    else d.FillRect(-5.5, -thick / 2, 11, thick, color);
                    d.Restore();
                }
            }
            d.Restore();
        }

        // --- What you are carrying, just above the tiles ---

        private void BuffTag()
        {
            if (!m.BuffShown) return;
            double w = Width(m.BuffText, FBuff) + 28;
            double h = LineH(12) + 8;
            double x = W / 2 - w / 2;
            double y = H - 162 - h;
            d.Glow(x, y, w, h, 4, BuffGlow, 14);
            d.FillRoundRect(x, y, w, h, 4, Buff);
            Put(m.BuffText, FBuff, W / 2, y + 4 + Asc(12), 0.5, BuffText);
        }

        // --- Shot down: what happened, and how long until you are back ---

        private void Death()
        {
            if (!m.DeathShown) return;
            Oval(0, DeathIn, DeathOut);
            double subH = m.DeathSub.Length == 0 ? 0 : LineH(14);
            double total = LineH(44) + 8 + subH + 8 + 14 + LineH(22);
            double y = H / 2 - total / 2;
            if (m.DeathTitle.Length > 0) Put(m.DeathTitle, FDeathTitle, W / 2, y + Asc(44), 0.5, DeathTitle);
            y += LineH(44) + 8;
            if (m.DeathSub.Length > 0) Put(m.DeathSub, FDeathSub, W / 2, y + Asc(14), 0.5, DeathSub);
            y += subH + 8 + 14;
            if (m.DeathCount.Length > 0) Put(m.DeathCount, FDeathCount, W / 2, y + Asc(22), 0.5, TextColor);
        }

        // --- Bottom left: spare lives over your health ---

        private void SelfCorner()
        {
            double left = 26;
            double bottom = H - 20;
            // The figure, in a line exactly as tall as its face, and HEALTH beside it on the same baseline.
            double top = bottom - 60;
            double baseline = top + UiType.BaseIn(60, 60);
            d.SetShadow(4, 2);
            double value = Put(m.HealthText, FSelfValue, left, baseline, 0, m.HealthLow ? Low : m.HealthRaised ? Raised : TextColor);
            Put("HEALTH", FSmallLabel, left + value + 10, baseline, 0, Dim);
            // Over that: what class you are, with its shape, and what you are about to be instead.
            double tagBase = baseline - LineH(10.5) - 7;
            double tagX = left + value + 10;
            UiIcons.Shape(d, m.ClassShape, tagX, tagBase - 11, 13, Accent);
            double tag = Put(m.ClassName, FClass, tagX + 18, tagBase, 0, TextColor);
            if (m.ClassNext.Length > 0) Put(m.ClassNext, FSmallLabel, tagX + 18 + tag + 10, tagBase, 0, Dim);
            d.ClearShadow();

            if (!m.Royale) return;
            // A heart in a ring for each life that can be held; lit for each one in hand.
            double size = 30;
            double y = top - 10 - size;
            for (int i = 0; i < m.LifeCap; i++)
            {
                bool on = i < m.Lives;
                double x = left + i * 38;
                double cx = x + size / 2;
                double cy = y + size / 2;
                if (on) d.Glow(x, y, size, size, size / 2, PipGlow, 10);
                d.FillCircle(cx, cy, size / 2, PipBack);
                d.StrokeCircle(cx, cy, size / 2 - 1, on ? Accent : PipBorder, 2);
                UiIcons.Heart(d, cx - 8, cy - 8, 16, on ? Accent : PipHeart);
            }
        }

        // --- Top left: how many are left (and your team mates), or who is winning ---

        // --- The team games: the scores, the clock, and what is being fought over, top middle ---

        private static readonly string[] FlagWords = { "HOME", "TAKEN", "DOWN" };
        private static readonly string[] PlaceLetters = { "A", "B", "C", "D", "E", "F", "G", "H" };
        private static readonly uint SideInk = Hex(0x0b0d14);
        private static readonly uint Good = Hex(0x9dffa8);
        private static readonly uint Warn = Hex(0xffd34d);

        private void Mission()
        {
            double cx = W / 2;
            double top = 16;
            const double boxW = 92;
            const double boxH = 40;
            const double gap = 62;
            // The two scores, each in a box of its side's colour (yours is the left one), and the clock between.
            for (int k = 0; k < 2; k++)
            {
                double x = k == 0 ? cx - gap - boxW : cx + gap;
                uint colour = Hex(Looks.TeamHex[k], 0.92);
                d.FillRoundRect(x, top, boxW, boxH, 6, colour);
                double baseline = top + UiType.BaseIn(26, boxH);
                Put(Looks.TeamNames[k].ToUpperInvariant(), FSmallLabel, k == 0 ? x + 10 : x + boxW - 10, top + 6 + Asc(10.5), k == 0 ? 0 : 1, SideInk);
                Put(m.SideScore[k], FSide, k == 0 ? x + boxW - 10 : x + 10, baseline + 2, k == 0 ? 1 : 0, SideInk);
            }
            d.SetShadow(4, 2);
            Put(m.ClockText, FClock, cx, top + 4 + Asc(20), 0.5, TextColor);
            Put(m.GoalText, FSmallLabel, cx, top + 4 + LineH(20) + Asc(10.5), 0.5, Dim);
            double y = top + boxH + 10;
            if (m.FlagGame)
            {
                // Under each score, where that side's flag is. (Yours taken is bad news; theirs taken is good.)
                for (int k = 0; k < 2; k++)
                {
                    int at = m.FlagAt[k];
                    uint colour = at == 0 ? Dim : at == 2 ? Warn : k == 0 ? Low : Good;
                    double x = k == 0 ? cx - gap - boxW / 2 : cx + gap + boxW / 2;
                    Put(k == 0 ? "YOUR FLAG" : "THEIR FLAG", FSmallLabel, x, y + Asc(10.5), 0.5, Dim);
                    Put(FlagWords[at], FClass, x, y + LineH(10.5) + 2 + Asc(11.5), 0.5, colour);
                }
                if (m.HaveFlag)
                {
                    double beat = 0.75 + 0.25 * Math.Sin(m.Now * 6);
                    d.Save();
                    d.Opacity(beat);
                    Put("YOU HAVE THE FLAG", FClass, cx, y + LineH(10.5) + 2 + Asc(11.5), 0.5, Good);
                    d.Restore();
                }
                d.ClearShadow();
                return;
            }
            d.ClearShadow();
            // Domination: a tile for each place, in the colour of whoever holds it, with a bar under
            // it for how far it has gone over; ringed in white if you are standing in it.
            const double tile = 28;
            const double between = 8;
            int n = m.PlaceCount;
            double x0 = cx - (n * tile + (n - 1) * between) / 2;
            for (int k = 0; k < n; k++)
            {
                double x = x0 + k * (tile + between);
                int owner = m.PlaceOwner[k];
                double hold = m.PlaceHold[k];
                bool flicker = m.PlaceFought[k] && Math.Sin(m.Now * 14 + k) < 0;
                uint fill = owner >= 0 ? Hex(Looks.TeamHex[owner], flicker ? 0.55 : 0.92) : Panel;
                d.FillRoundRect(x, y, tile, tile, 5, fill);
                if (m.PlaceHere[k]) d.StrokeRoundRect(x - 1.5, y - 1.5, tile + 3, tile + 3, 6.5, UiColor.White, 2);
                else if (owner < 0) d.StrokeRoundRect(x, y, tile, tile, 5, PanelEdge, 1);
                Put(PlaceLetters[k], FPlace, x + tile / 2, y + UiType.BaseIn(13, tile), 0.5, owner >= 0 ? SideInk : TextColor);
                double amount = hold < 0 ? -hold : hold;
                d.FillRoundRect(x, y + tile + 4, tile, 3, 1.5, PipBack);
                if (amount > 0.01) d.FillRoundRect(x, y + tile + 4, tile * amount, 3, 1.5, Hex(Looks.TeamHex[hold < 0 ? 1 : 0]));
            }
        }

        private void Status()
        {
            if (m.Objective)
            {
                Mission();
                return;
            }
            double left = 26;
            double top = 20;
            if (m.Royale)
            {
                d.SetShadow(4, 2);
                double baseline = top + UiType.BaseIn(30, 30);
                double name = Put(m.AliveLabel, FSmallLabel, left, baseline, 0, Dim);
                Put(m.AliveText, FCountValue, left + name + 10, baseline, 0, TextColor);
                d.ClearShadow();
                if (m.Teams) MatesPanel(left, top + 30 + 14);
                return;
            }
            if (m.ScoreLabel.Length == 0) return;
            d.SetShadow(3, 1);
            Put(m.ScoreLabel, FSmallLabel, left, top + Asc(10.5), 0, Dim);
            d.ClearShadow();
            double w = 190;
            double rowH = LineH(13) + 6;
            double y = top + LineH(10.5) + 4 + 4;
            for (int i = 0; i < m.ScoreCount; i++)
            {
                HudScoreCell row = m.ScoreCells[i];
                d.FillRoundRect(left, y, w, rowH, 4, row.Me ? ScoreMe : Score);
                double baseline = y + 3 + Asc(13);
                Face face = row.Me ? FScoreBold : FScore;
                d.SetShadow(3, 1);
                Put(row.Place, face, left + 8, baseline, 0, Dim);
                double score = Put(row.Score, FScoreBold, left + w - 8, baseline, 1, TextColor);
                // The name has what is left between the two, and is cut short if that is not enough.
                d.TextFit(row.Name, left + 28, baseline, face.Size, face.Bold, TextColor, w - 8 - score - 8 - 28, face.Track);
                d.ClearShadow();
                y += rowH + 4;
            }
        }

        /// <summary>Teams: each of the others on your side, a name over a slim bar of their health. No figures.</summary>
        private void MatesPanel(double left, double top)
        {
            double y = top;
            for (int i = 0; i < m.MateCount; i++)
            {
                HudMate mate = m.Mates[i];
                d.Save();
                if (mate.Gone) d.Opacity(0.35);
                d.SetShadow(2, 1);
                d.TextFit(mate.NameCaps, left, y + Asc(10.5), FMate.Size, FMate.Bold, MateName, 170, FMate.Track);
                d.ClearShadow();
                double barY = y + LineH(10.5) + 4;
                d.Box(left, barY, 170, 8, 4, MateBack, PanelEdge, 1);
                if (mate.Health > 0)
                {
                    d.PathClear();
                    d.PathRoundRect(left + 1, barY + 1, 168, 6, 3);
                    d.PathKeepLeft(left + 1 + 168 * mate.Health);
                    d.Fill(mate.Low ? Low : MateFill);
                }
                d.Restore();
                y = barY + 8 + 9;
            }
        }

        // --- Down the left side: the booster's tank, filling from the bottom ---

        private void BoostTank()
        {
            double h = 0.3 * H;
            double x = 24;
            double y = H / 2 - h / 2;
            d.FillRoundRect(x, y, 10, h, 5, BoostBack);
            double full = h * m.EnergyFrac;
            if (full <= 0) return;
            d.PathClear();
            d.PathRoundRect(x, y, 10, h, 5);
            d.PathKeepBelow(y + h - full);
            d.Fill(Boost);
        }

        // --- Along the bottom, in the middle, half the screen wide: your health ---

        private void HealthBar()
        {
            double h = 14;
            double x = 0.25 * W;
            double y = H - 22 - h;
            double w = 0.5 * W;
            d.FillRoundRect(x, y, w, h, 7, HpBack);
            double shown = m.HealthShown;
            double full = w * (shown < 0 ? 0 : shown > 1 ? 1 : shown);
            if (full <= 0) return;
            d.PathClear();
            d.PathRoundRect(x, y, w, h, 7);
            d.PathKeepLeft(x + full);
            d.Fill(m.HealthLow ? HpLow : Accent);
        }

        // --- Above it: the burst and the repeater, a tile each that a shadow sweeps off as it comes back ---

        private void Tiles()
        {
            double side = 78;
            double w0 = Math.Max(side, Width(m.BurstLabel, FTileKey));
            double w1 = Math.Max(side, Width(m.PulseLabel, FTileKey));
            double keyH = LineH(10);
            double bottom = H - 50;
            double top = bottom - keyH - 5 - side;
            double x0 = W / 2 - (w0 + 16 + w1) / 2;
            // The burst: dark until it is back, with the seconds to go; then lit.
            Tile(0, x0 + w0 / 2, top, m.BurstDone, m.BurstReady, false, !m.BurstReady, m.BurstFlipAt, m.BurstText, m.BurstLabel);
            // The scope, for a Sniper: lit while it is magnifying, and saying how much.
            if (m.Scope)
            {
                int step = m.ZoomStep >= 0 && m.ZoomStep < HudModel.ZoomTexts.Length ? m.ZoomStep : 0;
                Tile(2, x0 + w0 + 16 + w1 / 2, top, 1, step > 0, false, false, m.ScopeFlipAt, HudModel.ZoomTexts[step], m.PulseLabel);
                return;
            }
            // The repeater: lit while it will fire, a shadow creeping round as it heats; locked out, red, when it has overheated.
            Tile(1, x0 + w0 + 16 + w1 / 2, top, m.HeatDone, !m.HeatOver, m.HeatOver, m.HeatOver, m.HeatFlipAt, m.HeatText, m.PulseLabel);
        }

        /// <summary>A tile is `ready` (lit, there to be used), or `over` (locked out), or neither (dark, on its way back).</summary>
        private void Tile(int index, double cx, double top, double done, bool ready, bool over, bool busy, double flipAt, string num, string key)
        {
            double side = 78;
            double x = cx - side / 2;
            double y = top;
            double cy = y + side / 2;
            // Lighting up or going dark, the rim and the glow take a moment to follow the rest. (Each
            // tile is only ever one of two things, so what it was is whatever it is not.)
            double settled = UiEase.Ease(Math.Min(1, Math.Max(0, (m.Now - flipAt) / HudModel.TileFade)));
            if (over)
            {
                // The alarm: a red glow that swells and dies away, over and over.
                double phase = m.Now / 0.7 % 1;
                double k = UiEase.InOut(phase < 0.5 ? phase * 2 : (1 - phase) * 2);
                d.Glow(x, y, side, side, 12, TileAlarm, 16 * k, k);
            }
            else
            {
                d.Glow(x, y, side, side, 12, TileReadyGlow, 18, ready ? settled : 1 - settled);
            }
            d.FillRoundRect(x, y, side, side, 12, ready ? Accent : over ? TileOverBack : TileBack);
            uint lit = TileReadyBorder;
            uint unlit = index == 0 ? TileBorder : Low;
            if (settled < 1)
            {
                d.StrokeRoundRect(x, y, side, side, 12, UiColor.Fade(ready ? unlit : lit, 1 - settled), 2);
                d.StrokeRoundRect(x, y, side, side, 12, UiColor.Fade(ready ? lit : unlit, settled), 2);
            }
            else
            {
                d.StrokeRoundRect(x, y, side, side, 12, ready ? lit : over ? Low : TileBorder, 2);
            }
            uint iconColor = UiColor.Fade(ready ? TileReadyIcon : over ? Low : TileIcon, busy ? 0.22 : 1);
            if (index == 0) UiIcons.Bolt(d, cx - 20, cy - 20, 40, iconColor);
            else if (index == 1) UiIcons.Pulse(d, cx - 20, cy - 20, 40, iconColor);
            // The shadow: all of the tile at first, and less of it, clockwise from the top, as `done` goes to 1.
            if (done < 0.9999)
            {
                uint shade = ready ? TileReadySweep : TileSweep;
                if (done <= 0) d.FillRoundRect(x + 2, y + 2, side - 4, side - 4, 10, shade);
                else Wedge(x + 2, y + 2, side - 4, 10, done, shade);
            }
            if (num.Length > 0)
            {
                // (The scope's tile has nothing on it but its number: dark on the lit tile, to be read.)
                if (index == 2 && ready) d.ClearShadow();
                else d.SetShadow(4, 1);
                Put(num, FTileNum, cx, cy - LineH(26) / 2 + Asc(26), 0.5, over ? TileOverNum : index == 2 && ready ? TileReadyIcon : TextColor);
            }
            d.SetShadow(2, 1);
            Put(key, FTileKey, cx, y + side + 5 + Asc(10), 0.5, Dim);
            d.ClearShadow();
        }

        /// <summary>
        /// What is left of a tile's shadow: the inside of the tile (a rounded square at (x, y), `side`
        /// across), from `done` of the way round, clockwise from the top, to all the way round.
        /// </summary>
        private void Wedge(double x, double y, double side, double radius, double done, uint shade)
        {
            double cx = x + side / 2;
            double cy = y + side / 2;
            // The outline, from the middle of the top edge round to where it began.
            int n = 0;
            tileX[n] = cx;
            tileY[n] = y;
            n++;
            for (int corner = 0; corner < 4; corner++)
            {
                double ox = corner == 0 || corner == 1 ? x + side - radius : x + radius;
                double oy = corner == 1 || corner == 2 ? y + side - radius : y + radius;
                for (int i = 0; i <= TileCorner; i++)
                {
                    double a = (corner - 1) * Math.PI / 2 + Math.PI / 2 * i / TileCorner;
                    tileX[n] = ox + Math.Cos(a) * radius;
                    tileY[n] = oy + Math.Sin(a) * radius;
                    n++;
                }
            }
            for (int i = 0; i < n; i++)
            {
                double a = Math.Atan2(tileX[i] - cx, -(tileY[i] - cy));
                tileAngle[i] = a < 0 ? a + Math.PI * 2 : a;
            }
            tileAngle[0] = 0;
            double from = done * Math.PI * 2;
            // The first point of the outline past where the shadow now starts...
            int next = 1;
            while (next < n && tileAngle[next] <= from) next++;
            // ...and where on the edge before it the line from the middle at that bearing comes out.
            double ax = tileX[next - 1];
            double ay = tileY[next - 1];
            double bx = next < n ? tileX[next] : tileX[0];
            double by = next < n ? tileY[next] : tileY[0];
            double dx = Math.Sin(from);
            double dy = -Math.Cos(from);
            double ex = bx - ax;
            double ey = by - ay;
            double cross = ex * dy - ey * dx;
            double u = Math.Abs(cross) < 1e-9 ? 0 : ((cx - ax) * dy - (cy - ay) * dx) / cross;
            u = u < 0 ? 0 : u > 1 ? 1 : u;
            d.PathClear();
            d.PathPoint(cx, cy);
            d.PathPoint(ax + ex * u, ay + ey * u);
            for (int i = next; i < n; i++) d.PathPoint(tileX[i], tileY[i]);
            d.PathPoint(tileX[0], tileY[0]);
            // (All of it is in view from the middle, which is where the outline starts.)
            d.Fill(shade);
        }

        // --- Top right: frames per second, and ping ---

        private void Fps()
        {
            if (m.FpsText.Length == 0) return;
            d.SetShadow(2, 1);
            Put(m.FpsText, FFps, W - 22, 22 + Asc(12), 1, Dim);
            d.ClearShadow();
        }

        // --- Top right, under that: who got whom ---

        // Each line is a slanted plate of dark glass that slams in from the right, catches a sweep of
        // light, and slides away again after a few seconds.

        private void Feed()
        {
            if (m.Feed.Count == 0) return;
            bool still = m.Settings.ReduceMotion;
            double right = W - 16;
            double y = 46;
            for (int i = 0; i < m.Feed.Count; i++)
            {
                HudFeedLine line = m.Feed[i];
                double w;
                double h;
                FeedLayout(line, out w, out h);
                FeedLine(line, w, h, right, y, still);
                y += h + 5;
            }
        }

        private double NameWidth(string name)
        {
            return 15 + Width(name, FKf);
        }

        private static double HowWidth(HudFeedLine line)
        {
            if (line.Weapon >= 0) return line.Edge ? 36 : 19;
            return 16;
        }

        private double TagWidth(string text)
        {
            return Width(text, FKfTag) + 11;
        }

        private void FeedLayout(HudFeedLine line, out double w, out double h)
        {
            w = 20;
            double inside = LineH(13);
            if (line.IsText)
            {
                w += Width(line.Words, FKfText);
            }
            else
            {
                if (line.Killer != null) w += NameWidth(line.Killer) + 9;
                w += HowWidth(line) + 9 + NameWidth(line.Victim);
                if (line.IsSelf) w += 9 + TagWidth("SELF");
                if (line.Eliminated) w += 9 + TagWidth("OUT");
                inside = line.Weapon >= 0 ? 19 : 16;
            }
            w += 18;
            h = inside + 10;
        }

        private void FeedLine(HudFeedLine line, double w, double h, double right, double y, bool still)
        {
            double age = m.Now - line.Born;
            double opacity = 1.0;
            double shift = 0.0;
            double skew = 0.0;
            double stretch = 1.0;
            if (age >= 6.4)
            {
                // Sliding away.
                double k = UiEase.In(Math.Min(1, (age - 6.4) / 0.55));
                opacity = 1 - k;
                shift = 40 * k;
            }
            else if (!still && age < 0.38)
            {
                // Slamming in: from the right, leaning into it, a little past where it stops, and back.
                double t = age / 0.38;
                if (t < 0.55)
                {
                    double k = UiEase.Bezier(0.2, 1.45, 0.4, 1, t / 0.55);
                    opacity = Math.Max(0, Math.Min(1, k));
                    shift = 70 + (-7 - 70) * k;
                    skew = -14 + (3 + 14) * k;
                    stretch = 1.15 + (0.98 - 1.15) * k;
                }
                else
                {
                    double k = UiEase.Bezier(0.2, 1.45, 0.4, 1, (t - 0.55) / 0.45);
                    shift = -7 + 7 * k;
                    skew = 3 - 3 * k;
                    stretch = 0.98 + 0.02 * k;
                }
            }
            if (opacity <= 0) return;
            d.Save();
            // (It moves about the middle of its right-hand end.)
            d.Translate(right + shift, y + h / 2);
            if (skew != 0) d.SkewX(Math.Tan(skew * Math.PI / 180));
            if (stretch != 1) d.Scale(stretch, 1);
            d.Translate(-w, -h / 2);
            d.Opacity(opacity);
            FeedPlate(line, w, h, age, still);
            d.Restore();
        }

        /// <summary>One line of the feed, with its top left corner at the origin.</summary>
        private void FeedPlate(HudFeedLine line, double w, double h, double age, bool still)
        {
            FeedTone tone = line.Tone;
            uint plate = tone == FeedTone.You ? KfPlateYou : tone == FeedTone.Me ? KfPlateMe : KfPlate;
            // The plate leans: its top edge runs from 12 in to the full width, its bottom from the left
            // to 12 short. In a frame leaning the same way it is a plain rectangle, `across` wide.
            double across = w - 12;
            double fadeW = Math.Min(across, 22);
            d.Save();
            d.Translate(12, 0);
            d.SkewX(-12 / h);
            // (A shadow under all of it.)
            d.Glow(0, 2, across, h, 0, FeedShadow, 9);
            // It comes up out of nothing over its first few points.
            d.PathClear();
            d.PathPoint(0, 0);
            d.PathPoint(fadeW, 0);
            d.PathPoint(across, 0);
            d.PathPoint(across, h);
            d.PathPoint(fadeW, h);
            d.PathPoint(0, h);
            d.FillLinear(0, 0, plate & 0x00ffffff, fadeW, 0, plate, true);
            d.Restore();

            double mid = h / 2;
            double x = 20;
            if (line.IsText)
            {
                uint color = tone == FeedTone.You ? KfEdgeYou : tone == FeedTone.Me ? KfEdgeMe : tone == FeedTone.Out ? KfWordsOut : KfText;
                Put(line.Words, FKfText, x, mid + Asc(13) - LineH(13) / 2, 0, color);
            }
            else
            {
                if (line.Killer != null) x += FeedName(line.Killer, line.KillerColor, line.KillerShape, x, mid, false) + 9;
                FeedHow(line, x, mid, age, still);
                x += HowWidth(line) + 9;
                x += FeedName(line.Victim, line.VictimColor, line.VictimShape, x, mid, line.Eliminated);
                if (line.IsSelf) x += 9 + FeedTag("SELF", true, x + 9, mid, age, still);
                if (line.Eliminated) x += 9 + FeedTag("OUT", false, x + 9, mid, age, still);
            }

            uint edge = tone == FeedTone.You ? KfEdgeYou : tone == FeedTone.Me ? KfEdgeMe : line.Eliminated ? KfGold : KfEdge;
            d.Save();
            d.Translate(12, 0);
            d.SkewX(-12 / h);
            // A bright stripe along the leading slant.
            d.FillRect(0, 0, 5, h, edge);
            // The sweep of light across it as it lands.
            if (!still && age > 0.1 && age < 0.75)
            {
                double k = UiEase.Out((age - 0.1) / 0.65);
                double centre = (-1.1 + 2.2 * k) * w + w / 2;
                bool wide = tone == FeedTone.You || tone == FeedTone.Me;
                double half = (wide ? 0.2 : 0.15) * w;
                uint light = tone == FeedTone.You ? KfSweepYou : tone == FeedTone.Me ? KfSweepMe : KfSweep;
                Streak(centre - half, centre + half, across, h, light);
            }
            d.Restore();
        }

        /// <summary>A band of light from u0 to u1 across a plate `across` wide: brightest in its middle, nothing at its ends, and only as much of it as is over the plate.</summary>
        private void Streak(double u0, double u1, double across, double h, uint light)
        {
            double a = Math.Max(u0, 0);
            double b = Math.Min(u1, across);
            if (b - a < 0.5) return;
            double mid = (u0 + u1) / 2;
            d.PathClear();
            d.PathPoint(a, 0);
            if (mid > a + 0.5 && mid < b - 0.5) d.PathPoint(mid, 0);
            d.PathPoint(b, 0);
            d.PathPoint(b, h);
            if (mid > a + 0.5 && mid < b - 0.5) d.PathPoint(mid, h);
            d.PathPoint(a, h);
            d.FillLinear(u0, 0, light & 0x00ffffff, u1, 0, light, true, true);
        }

        /// <summary>Somebody's shape and name, in their own colour. Returns how wide that was.</summary>
        private double FeedName(string name, uint hex, int shape, double x, double mid, bool struck)
        {
            uint color = Hex(hex);
            d.Save();
            // The one it happened to goes dim once it is all over for them.
            if (struck) d.Opacity(0.72);
            UiIcons.Shape(d, shape, x, mid - 5, 10, color);
            double baseline = mid + Asc(13) - LineH(13) / 2;
            d.SetShadow(1.5, 1, 1.2);
            double w = Put(name, FKf, x + 15, baseline, 0, color);
            d.ClearShadow();
            if (struck) d.FillRect(x + 15, baseline - 4.6 - 1, w, 2, KfStrike);
            d.Restore();
            return 15 + w;
        }

        /// <summary>How: the weapon, and a ledge if they went over the edge. It pops into place just after the line lands.</summary>
        private void FeedHow(HudFeedLine line, double x, double mid, double age, bool still)
        {
            d.Save();
            if (!still)
            {
                double t = (age - 0.08) / 0.5;
                if (t < 1)
                {
                    double k = t <= 0 ? 0 : UiEase.Bezier(0.2, 1.9, 0.4, 1, t);
                    if (k <= 0)
                    {
                        d.Restore();
                        return;
                    }
                    d.Opacity(Math.Min(1, k));
                    double cx = x + HowWidth(line) / 2;
                    d.Translate(cx, mid);
                    d.Rotate(-30 * (1 - k) * Math.PI / 180);
                    d.Scale(0.2 + 0.8 * k);
                    d.Translate(-cx, -mid);
                }
            }
            double ix = x;
            if (line.Weapon == Consts.WRocket)
            {
                d.Glow(ix + 6, mid - 3.5, 7, 7, 3.5, KfBlastGlow, 7);
                UiIcons.Blast(d, ix, mid - 9.5, 19, Accent);
                ix += 20;
            }
            else if (line.Weapon == Consts.WOrb)
            {
                d.Glow(ix + 12.7, mid - 2.7, 5.4, 5.4, 2.7, KfPulseGlow, 7);
                d.Glow(ix + 7.3, mid - 2.2, 4.4, 4.4, 2.2, KfPulseGlow, 5);
                UiIcons.Pulse(d, ix, mid - 9.5, 19, KfPulse);
                ix += 20;
            }
            if (line.Edge) UiIcons.Edge(d, ix, mid - 8, 16, KfGold);
            d.Restore();
        }

        /// <summary>SELF, or OUT: a small label that stamps down after the rest and flares. Returns how wide it is.</summary>
        private double FeedTag(string text, bool plain, double x, double mid, double age, bool still)
        {
            double w = Width(text, FKfTag) + 11;
            double h = LineH(10) + 2;
            // (The plain one has no glow of its own, but flares with the other all the same.)
            double restBlur = plain ? 0 : 10;
            double restGlow = plain ? 0 : 0.6;
            double blur = restBlur;
            double shine = restGlow;
            d.Save();
            if (!still)
            {
                double t = (age - 0.25) / 0.9;
                if (t < 1)
                {
                    double p = t <= 0 ? 0 : UiEase.Out(t);
                    if (p < 0.3)
                    {
                        double k = p / 0.3;
                        if (k <= 0)
                        {
                            d.Restore();
                            return w;
                        }
                        d.Opacity(k);
                        double grow = 1.8 - 0.8 * k;
                        d.Translate(x + w / 2, mid);
                        d.Scale(grow);
                        d.Translate(-(x + w / 2), -mid);
                    }
                    double flare = p < 0.45 ? p / 0.45 : 1 - (p - 0.45) / 0.55;
                    blur = restBlur + (18 - restBlur) * flare;
                    shine = restGlow + (1 - restGlow) * flare;
                }
            }
            double y = mid - h / 2;
            d.Glow(x, y, w, h, 2, KfGold, blur, shine);
            d.FillRoundRect(x, y, w, h, 2, plain ? KfSelfBack : KfGold);
            Put(text, FKfTag, x + 5, y + 1 + Asc(10), 0, plain ? KfText : KfTagText);
            d.Restore();
            return w;
        }

        // --- A word from the game, a fifth of the way down ---

        private void Toast()
        {
            double o = UiEase.Ease(m.ToastFade);
            if (o <= 0.002 || m.ToastText.Length == 0) return;
            double tw = Width(m.ToastText, FToast);
            double w = tw + 34;
            double h = LineH(13) + 16;
            double x = W / 2 - w / 2;
            double y = Math.Floor(0.2 * H);
            d.Save();
            d.Opacity(o);
            d.Box(x, y, w, h, 6, Panel, PanelEdge, 1);
            Put(m.ToastText, FToast, W / 2, y + 8 + Asc(13), 0.5, TextColor);
            d.Restore();
        }

        // --- Something worth stopping for: big letters, and a line under them ---

        private void Announce()
        {
            double t = (m.Now - m.AnnounceAt) / 3.2;
            if (t < 0 || t >= 1 || m.AnnounceTitle.Length == 0) return;
            double p = UiEase.Out(t);
            double opacity = 1.0;
            double grow = 1.0;
            if (p < 0.08)
            {
                opacity = p / 0.08;
                grow = 1.25 - 0.25 * opacity;
            }
            else if (p > 0.8)
            {
                opacity = 1 - (p - 0.8) / 0.2;
            }
            double top = 0.27 * H;
            double total = LineH(44) + 6 + LineH(14);
            d.Save();
            d.Opacity(opacity);
            if (grow != 1)
            {
                d.Translate(W / 2, top + total / 2);
                d.Scale(grow);
                d.Translate(-W / 2, -(top + total / 2));
            }
            // The headline glows in its own orange, and stands on a shadow besides.
            d.SetShadow(9, 0, 0.6, AnnounceGlow);
            Put(m.AnnounceTitle, FAnnounceTitle, W / 2, top + Asc(44), 0.5, Accent);
            d.SetShadow(4, 2);
            Put(m.AnnounceTitle, FAnnounceTitle, W / 2, top + Asc(44), 0.5, Accent);
            if (m.AnnounceSub.Length > 0)
            {
                d.SetShadow(3, 1);
                Put(m.AnnounceSub, FAnnounceSub, W / 2, top + LineH(44) + 6 + Asc(14), 0.5, UiColor.White);
            }
            d.ClearShadow();
            d.Restore();
        }

        // --- How the match ended, across the middle of the upper screen ---

        private void Banner()
        {
            if (!m.BannerShown || m.MenuUp) return;
            double inner = Math.Max(Width(m.BannerTitle, FBannerTitle), Math.Max(Width(m.BannerSub, FBannerSub), Width(m.BannerHint, FBannerHint)));
            double height = LineH(40) + 6 + LineH(14);

            // The headline numbers in a row, and the same by weapon in a table under them.
            MatchStats st = m.BannerStats;
            double tilesW = 0;
            double tableW = 0;
            double tileH = LineH(24) + LineH(16);
            double headH = LineH(10.5) + 4;
            double rowH = LineH(12.5) + 6;
            int columns = 0;
            if (st != null)
            {
                for (int i = 0; i < st.TileNames.Length && i < st.TileValues.Length; i++)
                {
                    tilesW += Math.Max(Width(st.TileValues[i], FStatValue), Width(st.TileNames[i], FStatLabel));
                    if (i > 0) tilesW += 26;
                }
                columns = Math.Min(st.Columns.Length, widths.Length);
                for (int j = 0; j < columns; j++)
                {
                    double w = st.Columns[j].Length == 0 ? 0 : Width(st.Columns[j], FStatHead);
                    for (int r = 0; r < st.Rows.Length; r++)
                    {
                        string[] row = st.Rows[r];
                        if (j < row.Length && row[j].Length > 0) w = Math.Max(w, Width(row[j], FStatCell));
                    }
                    widths[j] = w + 20;
                    tableW += w + 20;
                }
                inner = Math.Max(inner, Math.Max(tilesW, tableW));
                height += 14 + 1 + 12;
                if (st.TileNames.Length > 0) height += tileH;
                if (columns > 0) height += 14 + headH + st.Rows.Length * rowH;
            }
            height += 12 + LineH(11.5);

            double boxW = inner + 88 + 2;
            double boxH = height + 20 + 18 + 2;
            // (Centred three tenths of the way down, but never off the top of the screen.)
            double boxX = Math.Floor(W / 2 - boxW / 2);
            double boxY = Math.Floor(Math.Max(8, 0.3 * H - boxH / 2));
            d.Box(boxX, boxY, boxW, boxH, 8, BannerBack, m.BannerWon ? BannerEdgeWon : BannerEdge, 1);

            double cx = W / 2;
            double y = boxY + 21;
            Put(m.BannerTitle, FBannerTitle, cx, y + Asc(40), 0.5, m.BannerWon ? Raised : DeathTitle);
            y += LineH(40) + 6;
            Put(m.BannerSub, FBannerSub, cx, y + Asc(14), 0.5, TextColor);
            y += LineH(14);

            if (st != null)
            {
                y += 14;
                d.FillRect(cx - inner / 2, y, inner, 1, BannerRule);
                y += 13;
                if (st.TileNames.Length > 0)
                {
                    double x = cx - tilesW / 2;
                    for (int i = 0; i < st.TileNames.Length && i < st.TileValues.Length; i++)
                    {
                        double tw = Math.Max(Width(st.TileValues[i], FStatValue), Width(st.TileNames[i], FStatLabel));
                        Put(st.TileValues[i], FStatValue, x + tw / 2, y + Asc(24), 0.5, TextColor);
                        Put(st.TileNames[i], FStatLabel, x + tw / 2, y + LineH(24) + Asc(16), 0.5, Dim);
                        x += tw + 26;
                    }
                    y += tileH;
                }
                if (columns > 0)
                {
                    y += 14;
                    // The first column reads from the left; the rest are figures, and line up on the right.
                    double x = cx - tableW / 2;
                    for (int j = 0; j < columns; j++)
                    {
                        double cw = widths[j];
                        if (st.Columns[j].Length > 0)
                        {
                            Put(st.Columns[j], FStatHead, j == 0 ? x + 10 : x + cw / 2, y + 2 + Asc(10.5), j == 0 ? 0 : 0.5, Dim);
                        }
                        double ry = y + headH;
                        for (int r = 0; r < st.Rows.Length; r++)
                        {
                            string[] row = st.Rows[r];
                            if (j < row.Length && row[j].Length > 0)
                            {
                                Put(row[j], FStatCell, j == 0 ? x + 10 : x + cw - 10, ry + 3 + Asc(12.5), j == 0 ? 0 : 1, TextColor);
                            }
                            ry += rowH;
                        }
                        x += cw;
                    }
                    y += headH + st.Rows.Length * rowH;
                }
            }
            y += 12;
            Put(m.BannerHint, FBannerHint, cx, y + Asc(11.5), 0.5, Dim);
        }
    }
}
