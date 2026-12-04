// The font UiPreview sets its pictures in.
//
// There is one built in, so that the tool needs nothing but itself: capitals five squares by
// seven, blown up to whatever size is asked for. It is crude, and its letters are all one width,
// so on a Mac the tool goes on to have the system draw the real thing (see Glyphs.swift), and the
// pictures come out in the face the game itself uses.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Pit.App;

namespace Pit.Tools
{
    public sealed class PreviewFont : IUiFont
    {
        public const int AtlasSize = 2048;
        /// <summary>How much of each pixel a letter covers.</summary>
        public readonly byte[] Atlas = new byte[AtlasSize * AtlasSize];
        /// <summary>The system's font is in use, not the one built in.</summary>
        public bool Real { get; private set; }

        // What there are letters for, besides the ones on every keyboard.
        private const string Extra = "·—–…’×";
        private const int Slots = 95 + 6;

        private sealed class Face
        {
            public readonly UiGlyph[] Glyphs = new UiGlyph[Slots];
            public readonly bool[] Has = new bool[Slots];
        }

        // By pixel size, doubled, and one more for bold.
        private readonly Dictionary<int, Face> faces = new Dictionary<int, Face>();
        private readonly List<int> asked = new List<int>();
        private int shelfX = 1, shelfY = 1, shelfHeight;

        private static int Slot(char c)
        {
            if (c >= 32 && c < 127) return c - 32;
            int i = Extra.IndexOf(c);
            return i < 0 ? '?' - 32 : 95 + i;
        }

        private Face FaceFor(int pixelSize, bool bold)
        {
            int key = pixelSize * 2 + (bold ? 1 : 0);
            Face face;
            if (faces.TryGetValue(key, out face)) return face;
            asked.Add(key);
            face = BuiltIn(pixelSize, bold);
            faces[key] = face;
            return face;
        }

        public void Request(string text, int pixelSize, bool bold)
        {
            FaceFor(pixelSize, bold);
        }

        public bool Glyph(char c, int pixelSize, bool bold, out UiGlyph glyph)
        {
            Face face = FaceFor(pixelSize, bold);
            int slot = Slot(c);
            glyph = face.Glyphs[slot];
            return face.Has[slot];
        }

        public float Ascent(int pixelSize)
        {
            return (float)Math.Round(pixelSize * 0.952);
        }

        public float LineHeight(int pixelSize)
        {
            return (float)Math.Round(pixelSize * 1.193);
        }

        /// <summary>Find room in the texture for a letter this big, with a clear pixel all round it.</summary>
        private bool Place(int w, int h, out int x, out int y)
        {
            if (shelfX + w + 1 > AtlasSize)
            {
                shelfX = 1;
                shelfY += shelfHeight + 1;
                shelfHeight = 0;
            }
            x = shelfX;
            y = shelfY;
            if (shelfY + h + 1 > AtlasSize) return false;
            shelfX += w + 1;
            if (h > shelfHeight) shelfHeight = h;
            return true;
        }

        private static void Corners(ref UiGlyph g, int x, int y, int w, int h)
        {
            float u0 = (float)x / AtlasSize;
            float v0 = (float)y / AtlasSize;
            float u1 = (float)(x + w) / AtlasSize;
            float v1 = (float)(y + h) / AtlasSize;
            g.U0 = u0;
            g.V0 = v0;
            g.U1 = u1;
            g.V1 = v0;
            g.U2 = u1;
            g.V2 = v1;
            g.U3 = u0;
            g.V3 = v1;
        }

        // --- The one built in ---

        // The well-worn five by seven: for each character from space to tilde, and then the extras,
        // five columns from the left, a bit to a square, the top square lowest.
        private const string Dots =
            "000000000000005F00000007000700147F147F14242A7F2A12231308646236495522500005030000001C2241000041221C00" +
            "14083E081408083E0808005030000008080808080060600000201008040 23E5149453E00427F400042615149462141454B31" +
            "1814127F1027454545393C4A494930017109050336494949360649 49291E003636000000563600000814224100141414141400" +
            "41221408020151090632 4979413E7E1111117E7F494949363E414141227F4141221C7F494949417F090909013E4149497A" +
            "7F0808087F00417F41002040413F017F081422417F404040407F020C027F7F0408107F3E4141413E7F090909063E4151215E" +
            "7F09192946464949493101017F01013F4040403F1F2040201F3F4038403F631408146307087008076151494543007F414100" +
            "02040810200041417F0004020102044040404040000102040020545454787F484444383844444420384444487F3854545418" +
            "087E0901020C5252523E7F0804047800447D40002040443D007F1028440000417F40007C041804787C080404783844444438" +
            "7C14141408081414187C7C080404084854545420043F4440203C4040207C1C2040201C3C4030403C44281028440C5050503C" +
            "4464544C440008364100 00007F000000413608000804081008" +
            "00001800000808080808000808080040004000400005030000 2214081422";

        private static readonly byte[] Columns = ReadDots();

        private static byte[] ReadDots()
        {
            string hex = Dots.Replace(" ", "");
            var all = new byte[hex.Length / 2];
            for (int i = 0; i < all.Length; i++) all[i] = byte.Parse(hex.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return all;
        }

        private static bool Dot(int slot, double x, double y)
        {
            int column = (int)Math.Floor(x);
            int row = (int)Math.Floor(y);
            if (column < 0 || column > 4 || row < 0 || row > 6) return false;
            return ((Columns[slot * 5 + column] >> row) & 1) != 0;
        }

        private Face BuiltIn(int pixelSize, bool bold)
        {
            var face = new Face();
            // One square of the grid, in pixels: the seven of them stand as tall as a capital.
            double unit = pixelSize * 0.72 / 7;
            // (Bold is the same letter, drawn again a little to the right.)
            double thick = bold ? 0.5 : 0;
            int w = (int)Math.Ceiling((5 + thick) * unit) + 2;
            int h = (int)Math.Ceiling(7 * unit) + 2;
            for (int slot = 0; slot < Slots; slot++)
            {
                UiGlyph g = new UiGlyph();
                g.Advance = (float)Math.Max(1, Math.Round((slot == 0 ? 3.5 : 6 + thick) * unit));
                bool any = false;
                for (int i = 0; i < 5; i++) any |= Columns[slot * 5 + i] != 0;
                int x, y;
                if (any && Place(w, h, out x, out y))
                {
                    for (int py = 0; py < h; py++)
                    {
                        for (int px = 0; px < w; px++)
                        {
                            int hits = 0;
                            for (int s = 0; s < 16; s++)
                            {
                                double sx = (px - 1 + (s % 4 + 0.5) / 4) / unit;
                                double sy = (py - 1 + (s / 4 + 0.5) / 4) / unit;
                                if (Dot(slot, sx, sy) || (bold && Dot(slot, sx - thick, sy))) hits++;
                            }
                            Atlas[(y + py) * AtlasSize + x + px] = (byte)(hits * 255 / 16);
                        }
                    }
                    g.X0 = (float)Math.Round(0.5 * unit) - 1;
                    g.X1 = g.X0 + w;
                    g.Y0 = -(float)Math.Round(7 * unit) - 1;
                    g.Y1 = g.Y0 + h;
                    Corners(ref g, x, y, w, h);
                    face.Has[slot] = true;
                }
                face.Glyphs[slot] = g;
            }
            return face;
        }

        // --- The system's ---

        /// <summary>
        /// Have the system draw every size that has been asked for so far, and use those from now on.
        /// False (and nothing changes) where that cannot be done: not a Mac, or no Swift on it.
        /// </summary>
        public bool UseSystemFont(string scratch)
        {
            string script = Path.Combine(AppContext.BaseDirectory, "Glyphs.swift");
            if (!File.Exists(script) || asked.Count == 0) return false;
            asked.Sort();
            var specs = new StringBuilder();
            foreach (int key in asked) specs.Append(' ').Append(key / 2).Append(':').Append(key % 2);
            string listing = Path.Combine(scratch, "glyphs.txt");
            string pixels = Path.Combine(scratch, "glyphs.bin");
            string stamp = Path.Combine(scratch, "glyphs.key");
            try
            {
                // (Drawn once for a given set of sizes, and kept.)
                if (!File.Exists(stamp) || File.ReadAllText(stamp) != specs.ToString() || !File.Exists(listing) || !File.Exists(pixels))
                {
                    var all = new StringBuilder();
                    for (char c = ' '; c < 127; c++) all.Append(c);
                    all.Append(Extra);
                    string chars = Path.Combine(scratch, "glyphs.chars");
                    File.WriteAllText(chars, all.ToString(), new UTF8Encoding(false));
                    var start = new ProcessStartInfo("swift", "\"" + script + "\" \"" + scratch + "\" \"" + chars + "\"" + specs);
                    start.UseShellExecute = false;
                    start.RedirectStandardError = true;
                    using (Process run = Process.Start(start))
                    {
                        string errors = run.StandardError.ReadToEnd();
                        run.WaitForExit();
                        if (run.ExitCode != 0)
                        {
                            Console.WriteLine("  (the system's font could not be drawn: " + errors.Trim() + ")");
                            return false;
                        }
                    }
                    File.WriteAllText(stamp, specs.ToString());
                }
                byte[] blob = File.ReadAllBytes(pixels);
                Array.Clear(Atlas, 0, Atlas.Length);
                shelfX = 1;
                shelfY = 1;
                shelfHeight = 0;
                faces.Clear();
                CultureInfo inv = CultureInfo.InvariantCulture;
                foreach (string line in File.ReadAllLines(listing))
                {
                    string[] f = line.Split(' ');
                    if (f.Length < 9) continue;
                    int key = int.Parse(f[0], inv) * 2 + int.Parse(f[1], inv);
                    char c = (char)int.Parse(f[2], inv);
                    int w = int.Parse(f[3], inv);
                    int h = int.Parse(f[4], inv);
                    int left = int.Parse(f[5], inv);
                    int top = int.Parse(f[6], inv);
                    int from = int.Parse(f[8], inv);
                    Face face;
                    if (!faces.TryGetValue(key, out face))
                    {
                        face = new Face();
                        faces[key] = face;
                    }
                    int slot = Slot(c);
                    if (slot == '?' - 32 && c != '?') continue;
                    UiGlyph g = new UiGlyph();
                    g.Advance = float.Parse(f[7], inv);
                    int x, y;
                    if (c != ' ' && Place(w, h, out x, out y))
                    {
                        for (int row = 0; row < h; row++) Array.Copy(blob, from + row * w, Atlas, (y + row) * AtlasSize + x, w);
                        g.X0 = left;
                        g.X1 = left + w;
                        g.Y0 = -top;
                        g.Y1 = -top + h;
                        Corners(ref g, x, y, w, h);
                        face.Has[slot] = true;
                    }
                    face.Glyphs[slot] = g;
                }
                Real = true;
                return true;
            }
            catch (Exception e)
            {
                Console.WriteLine("  (the system's font could not be drawn: " + e.Message + ")");
                return false;
            }
        }
    }
}
