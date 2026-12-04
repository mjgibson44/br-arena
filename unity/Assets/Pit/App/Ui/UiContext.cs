// What a menu is made of: things to press, pick between, slide and switch.
//
// Nothing here is kept from one frame to the next but which thing the keys are on and which the
// mouse has hold of. A screen is drawn by calling for each of its controls in turn, every frame;
// each call draws the control, and says whether it was used. A control is known by a number the
// screen gives it, which has only to be its own.
//
// It answers to a mouse, to a keyboard and to a controller alike. With the mouse, what is under
// the pointer lights up. With the keys or the pad, one control at a time has a bright rim: the
// arrows or the D-pad move it about, Enter or A presses it, left and right change what it holds.

using System;

namespace Pit.App
{
    /// <summary>The colours the menus are painted in.</summary>
    public static class UiPaint
    {
        public static readonly uint Text = UiColor.Hex(0xeef1f6);
        public static readonly uint Dim = UiColor.Hex(0x9aa3b2);
        public static readonly uint Accent = UiColor.Hex(0xff7a2a);
        public static readonly uint OnAccent = UiColor.Hex(0x15100a);
        public static readonly uint Gold = UiColor.Hex(0xffd76a);
        public static readonly uint Plate = UiColor.Rgba(255, 255, 255, 0.06);
        public static readonly uint PlateLit = UiColor.Rgba(255, 255, 255, 0.14);
        public static readonly uint Edge = UiColor.Rgba(255, 255, 255, 0.09);
        public static readonly uint Card = UiColor.Rgba(17, 19, 26, 0.94);
    }

    /// <summary>How the words on something to press are set, and how much room there is about them.</summary>
    public struct UiFace
    {
        public readonly double Size;
        public readonly bool Bold;
        /// <summary>Extra space between letters, in points.</summary>
        public readonly double Track;
        public readonly double PadH, PadV;

        public UiFace(double size, bool bold, double track, double padH, double padV)
        {
            Size = size;
            Bold = bold;
            Track = track;
            PadH = padH;
            PadV = padV;
        }

        /// <summary>How tall it comes out.</summary>
        public double Height
        {
            get { return PadV * 2 + UiType.LineH(Size); }
        }
    }

    public sealed class UiContext
    {
        private UiDraw d;

        // The mouse, in points.
        private double pointerX = -1, pointerY = -1;
        private bool pointerDown, pressed;
        // The keys and the pad, each until something has made use of it.
        private bool up, down, left, right, confirm, back, tab, tabLeft, tabRight;

        /// <summary>The keys or the pad were used last, not the mouse: one control has the bright rim.</summary>
        public bool KeyMode { get; private set; }
        private int focus;
        private int active;
        private int wanted;

        // What could be moved to, as drawn this frame.
        private const int Most = 64;
        private readonly int[] ids = new int[Most];
        private readonly double[] xs = new double[Most];
        private readonly double[] ys = new double[Most];
        private readonly double[] ws = new double[Most];
        private readonly double[] hs = new double[Most];
        private int count;

        private static readonly string[] OffOn = { "Off", "On" };

        /// <summary>
        /// Start a frame. `pointsPerPixel` turns where the mouse is into the points the screen is laid
        /// out in. With `deaf`, Enter and Esc (and A and B) are not heard this frame: the press that
        /// brought the menu up is not also a press on it.
        /// </summary>
        public void Begin(UiDraw draw, UiInput input, double pointsPerPixel, bool deaf)
        {
            d = draw;
            pointerX = input.PointerX * pointsPerPixel;
            pointerY = input.PointerY * pointsPerPixel;
            pointerDown = input.PointerDown;
            pressed = input.PointerPressed;
            up = input.Up || input.PadUp;
            down = input.Down || input.PadDown;
            left = input.Left || input.PadLeft;
            right = input.Right || input.PadRight;
            confirm = !deaf && (input.Enter || input.PadConfirm);
            back = !deaf && (input.Escape || input.PadBack);
            tab = input.Tab;
            tabLeft = input.PadTabLeft;
            tabRight = input.PadTabRight;
            // Whichever was touched last is what the menu shows itself for. The mouse has no place it
            // is "on" except where it points, so taking it up again lets go of the rim.
            if (input.PointerMoved || input.PointerPressed)
            {
                KeyMode = false;
                focus = 0;
            }
            if (up || down || left || right || tab || tabLeft || tabRight || input.Enter || input.PadConfirm) KeyMode = true;
            count = 0;
            wanted = 0;
        }

        /// <summary>Forget where the keys were: a different screen is coming up.</summary>
        public void Reset()
        {
            focus = 0;
            active = 0;
        }

        /// <summary>Where the keys start, on a screen they have not been used on yet.</summary>
        public void StartOn(int id)
        {
            wanted = id;
        }

        /// <summary>Enter, or a controller's A, if nothing has used it yet: and now this has.</summary>
        public bool TakeConfirm()
        {
            bool was = confirm;
            confirm = false;
            return was;
        }

        /// <summary>Esc, or a controller's B, likewise.</summary>
        public bool TakeBack()
        {
            bool was = back;
            back = false;
            return was;
        }

        /// <summary>A controller's shoulder buttons: -1, 1, or 0 for neither.</summary>
        public int TakeTabStep()
        {
            int step = tabRight ? 1 : tabLeft ? -1 : 0;
            tabLeft = false;
            tabRight = false;
            return step;
        }

        /// <summary>Finish a frame: move the rim, if an arrow asked for that and nothing else used it.</summary>
        public void End()
        {
            if (!pointerDown) active = 0;
            int at = IndexOf(focus);
            if (at < 0) focus = 0;
            if (!KeyMode || count == 0) return;
            if (focus == 0)
            {
                // The first press only shows where it is.
                focus = IndexOf(wanted) >= 0 ? wanted : ids[0];
            }
            else if (tab) focus = ids[(at + 1) % count];
            else if (up) Move(at, 0, -1);
            else if (down) Move(at, 0, 1);
            else if (left) Move(at, -1, 0);
            else if (right) Move(at, 1, 0);
        }

        private int IndexOf(int id)
        {
            if (id == 0) return -1;
            for (int i = 0; i < count; i++)
            {
                if (ids[i] == id) return i;
            }
            return -1;
        }

        private static double Gap(double a0, double a1, double b0, double b1)
        {
            return Math.Max(0, Math.Max(b0 - a1, a0 - b1));
        }

        /// <summary>
        /// Up and down go to the nearest row that way, and to whatever in it is nearest across; left
        /// and right only to something alongside.
        /// </summary>
        private void Move(int at, int dx, int dy)
        {
            double x0 = xs[at], y0 = ys[at], x1 = x0 + ws[at], y1 = y0 + hs[at];
            int best = -1;
            double bestScore = double.MaxValue;
            for (int i = 0; i < count; i++)
            {
                if (i == at) continue;
                double ix1 = xs[i] + ws[i];
                double iy1 = ys[i] + hs[i];
                double score;
                if (dy != 0)
                {
                    double along = dy > 0 ? ys[i] - y1 : y0 - iy1;
                    if (along < -2) continue;
                    score = Math.Floor(Math.Max(0, along) / 6) * 10000 + Gap(x0, x1, xs[i], ix1) + Math.Abs(xs[i] - x0) * 0.01;
                }
                else
                {
                    double along = dx > 0 ? xs[i] - x1 : x0 - ix1;
                    if (along < -2 || Gap(y0, y1, ys[i], iy1) > 0) continue;
                    score = along;
                }
                if (score < bestScore)
                {
                    bestScore = score;
                    best = i;
                }
            }
            if (best >= 0) focus = ids[best];
        }

        private void Reach(int id, double x, double y, double w, double h)
        {
            if (count == Most) return;
            ids[count] = id;
            xs[count] = x;
            ys[count] = y;
            ws[count] = w;
            hs[count] = h;
            count++;
        }

        private bool Over(double x, double y, double w, double h)
        {
            return pointerX >= x && pointerX < x + w && pointerY >= y && pointerY < y + h;
        }

        private bool Rim(int id)
        {
            return KeyMode && focus == id;
        }

        // --- What they look like ---

        /// <summary>How wide something to press comes out, left to itself.</summary>
        public double FaceWidth(string label, UiFace face)
        {
            return d.TextWidth(label, face.Size, face.Bold, face.Track / face.Size) + face.PadH * 2;
        }

        /// <summary>
        /// The plate everything to press is drawn on. `filled` is the one that matters most on a
        /// screen; `selected`, the one of several that is picked; `lit`, under the pointer; `rim`,
        /// where the keys are.
        /// </summary>
        public void Plate(double x, double y, double w, double h, string label, UiFace face, bool filled, bool selected, bool lit, bool rim)
        {
            uint fill = filled ? (lit || rim ? UiColor.Brighten(UiPaint.Accent, 0.12) : UiPaint.Accent)
                : selected ? UiColor.Fade(UiPaint.Accent, 0.22)
                : lit || rim ? UiPaint.PlateLit : UiPaint.Plate;
            d.FillRoundRect(x, y, w, h, 6, fill);
            if (rim) d.StrokeRoundRect(x, y, w, h, 6, UiPaint.Text, 2);
            else d.StrokeRoundRect(x, y, w, h, 6, selected ? UiPaint.Accent : UiPaint.Edge, 1);
            uint ink = filled ? UiPaint.OnAccent : selected || lit || rim ? UiPaint.Text : UiPaint.Dim;
            double baseline = y + h / 2 - UiType.LineH(face.Size) / 2 + UiType.Asc(face.Size);
            d.Text(label, x + w / 2, baseline, face.Size, face.Bold, ink, 0.5, face.Track / face.Size);
        }

        // --- The controls ---

        /// <summary>Something to press. True on the frame it is pressed: the mouse let go over it, or Enter (or A) with the keys on it.</summary>
        public bool Button(int id, double x, double y, double w, double h, string label, UiFace face, bool filled = false, bool enabled = true)
        {
            bool over = enabled && Over(x, y, w, h);
            bool clicked = false;
            if (enabled)
            {
                Reach(id, x, y, w, h);
                if (over && pressed) active = id;
                if (active == id && !pointerDown)
                {
                    clicked = over;
                    active = 0;
                }
                if (Rim(id) && confirm)
                {
                    confirm = false;
                    clicked = true;
                }
            }
            else if (active == id) active = 0;
            if (!enabled)
            {
                d.Save();
                d.Opacity(0.5);
            }
            Plate(x, y, w, h, label, face, filled, false, over || active == id, enabled && Rim(id));
            if (!enabled) d.Restore();
            return clicked;
        }

        /// <summary>How wide a row of choices comes out when each is as wide as its own words.</summary>
        public double ChoiceWidth(string[] labels, int n, UiFace face, double gap = 6)
        {
            double w = 0;
            for (int i = 0; i < n; i++) w += FaceWidth(labels[i], face) + (i > 0 ? gap : 0);
            return w;
        }

        /// <summary>
        /// One of a few, side by side. They share `w` equally, or with a `w` of nothing each is as
        /// wide as its words. Left and right move the pick along. True when it changed.
        /// </summary>
        public bool Choice(int id, double x, double y, double w, double h, string[] labels, int n, ref int index, UiFace face, double gap = 6)
        {
            double total = w > 0 ? w : ChoiceWidth(labels, n, face, gap);
            Reach(id, x, y, total, h);
            int was = index;
            bool rim = Rim(id);
            if (rim)
            {
                if (left && index > 0) index--;
                if (right && index < n - 1) index++;
                left = false;
                right = false;
            }
            double each = (total - gap * (n - 1)) / n;
            double at = x;
            for (int i = 0; i < n; i++)
            {
                double cw = w > 0 ? each : FaceWidth(labels[i], face);
                bool over = Over(at, y, cw, h);
                if (over && pressed) index = i;
                Plate(at, y, cw, h, labels[i], face, false, i == index, over, rim && i == index);
                at += cw + gap;
            }
            return index != was;
        }

        /// <summary>Off or on. Enter (or A) turns it over; left and right put it one way or the other. True when it changed.</summary>
        public bool Toggle(int id, double x, double y, double w, double h, ref bool on, UiFace face)
        {
            bool was = on;
            if (Rim(id) && confirm)
            {
                confirm = false;
                on = !on;
            }
            int index = on ? 1 : 0;
            if (Choice(id, x, y, w, h, OffOn, 2, ref index, face)) on = index == 1;
            return on != was;
        }

        /// <summary>
        /// A number between two others, in steps: drag the knob, or click where it should go. Left
        /// and right move it a twentieth of the way at a time. True when it changed.
        /// </summary>
        public bool Slider(int id, double x, double y, double w, double h, ref double value, double min, double max, double step)
        {
            Reach(id, x, y, w, h);
            double was = value;
            const double knob = 8;
            bool over = Over(x, y, w, h);
            if (over && pressed) active = id;
            if (active == id && pointerDown)
            {
                double t = (pointerX - (x + knob)) / (w - knob * 2);
                value = min + (max - min) * (t < 0 ? 0 : t > 1 ? 1 : t);
            }
            bool rim = Rim(id);
            if (rim)
            {
                double coarse = Math.Max(1, Math.Floor((max - min) / step / 20 + 0.5)) * step;
                if (left) value -= coarse;
                if (right) value += coarse;
                left = false;
                right = false;
            }
            if (value != was)
            {
                // (Onto a step, and without the crumbs that adding tenths leaves behind.)
                value = Math.Round(min + Math.Floor((value - min) / step + 0.5) * step, 4);
                value = value < min ? min : value > max ? max : value;
            }
            double f = max > min ? (value - min) / (max - min) : 0;
            double cy = y + h / 2;
            double cx = x + knob + (w - knob * 2) * f;
            d.FillRoundRect(x, cy - 2, w, 4, 2, UiPaint.PlateLit);
            if (cx - x > 2) d.FillRoundRect(x, cy - 2, cx - x, 4, 2, UiPaint.Accent);
            bool lit = over || active == id;
            if (rim) d.FillCircle(cx, cy, knob + 3, UiColor.Fade(UiPaint.Accent, 0.45));
            d.FillCircle(cx, cy, knob, UiColor.Rgba(0, 0, 0, 0.35));
            d.FillCircle(cx, cy, knob - 1, lit || rim ? UiColor.White : UiPaint.Text);
            return value != was;
        }

        /// <summary>A row of colours to pick one from. True when it changed.</summary>
        public bool Swatches(int id, double x, double y, double h, uint[] colors, ref uint value)
        {
            const double cell = 26;
            const double gap = 12;
            int n = colors.Length;
            Reach(id, x, y, n * cell + (n - 1) * gap, h);
            uint was = value;
            int picked = -1;
            for (int i = 0; i < n; i++)
            {
                if (colors[i] == value) picked = i;
            }
            bool rim = Rim(id);
            if (rim)
            {
                if (left) picked = Math.Max(0, picked - 1);
                if (right) picked = Math.Min(n - 1, picked + 1);
                if ((left || right) && picked >= 0) value = colors[picked];
                left = false;
                right = false;
            }
            double cy = y + h / 2;
            for (int i = 0; i < n; i++)
            {
                double cx = x + i * (cell + gap) + cell / 2;
                bool over = Over(cx - cell / 2, cy - cell / 2, cell, cell);
                if (over && pressed)
                {
                    value = colors[i];
                    picked = i;
                }
                d.FillCircle(cx, cy, 10, UiColor.Hex(colors[i]));
                if (i == picked) d.StrokeCircle(cx, cy, 12.5, UiPaint.Text, rim ? 2.5 : 1.5);
                else if (over) d.StrokeCircle(cx, cy, 12.5, UiPaint.PlateLit, 1.5);
            }
            return value != was;
        }
    }
}
