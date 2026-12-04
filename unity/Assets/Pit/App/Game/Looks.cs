// Who looks like what. Everyone in a match has a colour and a shape of their own: the bots, which
// wear theirs, and you, whose shots are yours.

using System;
using Pit.Sim;

namespace Pit.App
{
    /// <summary>A colour as three display components, 0...1.</summary>
    public struct Rgb3
    {
        public double R;
        public double G;
        public double B;

        public Rgb3(double r, double g, double b)
        {
            R = r;
            G = g;
            B = b;
        }

        public static readonly Rgb3 White = new Rgb3(1, 1, 1);
    }

    public struct Look
    {
        public string Name;
        /// <summary>0xRRGGBB, as displayed.</summary>
        public uint Hex;
        /// <summary>Which polygon its body is (an index into Looks.ShapeNames), or -1 for a plain round orb.</summary>
        public int Shape;

        public Look(string name, uint hex, int shape)
        {
            Name = name;
            Hex = hex;
            Shape = shape;
        }

        public Rgb3 Color
        {
            get { return Looks.Rgb(Hex); }
        }
    }

    public static class Looks
    {
        /// <summary>
        /// The shapes a body can be. The first six are polygons, in the order the sprite shader
        /// numbers them; the last is a tall box, which is no polygon.
        /// </summary>
        /// <summary>
        /// How many times the view is magnified this frame: 1, but for a Sniper looking down the
        /// scope. (Whatever is kept from getting too small to see far off is kept to that size as
        /// it is on screen, so it is made that much smaller in the world.)
        /// </summary>
        public static double Zoom = 1;

        public static readonly string[] ShapeNames = { "triangle", "square", "diamond", "pentagon", "hexagon", "octagon", "pillar" };
        public const int Polygons = 6;
        public const int Pillar = 6;

        /// <summary>
        /// The shape of each class (an index into ShapeNames, or -1 for round): what tells you, from
        /// across the map, what you are up against.
        /// </summary>
        public static int ClassShape(int cls)
        {
            switch (cls)
            {
                case Classes.Light: return 2;
                case Classes.Sniper: return Pillar;
                case Classes.Heavy: return 1;
                default: return -1;
            }
        }

        /// <summary>"a Heavy", "a Rocket Guy".</summary>
        public static string A(int cls)
        {
            return "a " + Classes.Names[Classes.Is(cls) ? cls : Classes.Rocket];
        }

        /// <summary>You are always orange: nobody else is.</summary>
        public const uint PlayerHex = 0xff7a2a;

        /// <summary>
        /// The two sides of capture the flag and domination: blue and gold. They differ in
        /// lightness as well as in hue, so that they are told apart by eyes that confuse red with
        /// green, or blue with yellow, and by none at all. Yours is the first.
        /// </summary>
        public static readonly uint[] TeamHex = { 0x3d8bff, 0xffc21a };
        public static readonly string[] TeamNames = { "Blue", "Gold" };
        /// <summary>A place nobody holds, a flag nobody's: neither side's colour.</summary>
        public const uint NeutralHex = 0xdfe3f0;

        public static readonly string[] BotNames =
        {
            "Vega", "Orion", "Lyra", "Rigel", "Altair", "Sirius", "Deneb", "Mira", "Atlas", "Nova", "Zenith", "Halo", "Ember", "Quill", "Onyx",
        };

        public static string BotName(int id)
        {
            int n = BotNames.Length;
            return BotNames[((id % n) + n) % n];
        }

        /// <summary>Red, green and blue (0...1, as displayed) of a 0xRRGGBB colour.</summary>
        public static Rgb3 Rgb(uint hex)
        {
            return new Rgb3(((hex >> 16) & 255) / 255.0, ((hex >> 8) & 255) / 255.0, (hex & 255) / 255.0);
        }

        /// <summary>
        /// What a displayed (sRGB) component is as light, for the few effects that are lit rather than
        /// written straight to the screen.
        /// </summary>
        public static double SrgbToLinear(double c)
        {
            return c < 0.04045 ? c * 0.0773993808 : Math.Pow(c * 0.9478672986 + 0.0521327014, 2.4);
        }

        /// <summary>...and back again.</summary>
        public static double LinearToSrgb(double c)
        {
            return c < 0.0031308 ? c * 12.92 : 1.055 * Math.Pow(c, 0.41666) - 0.055;
        }

        private static uint Byte(double v)
        {
            double r = Math.Floor(v * 255 + 0.5);
            return (uint)(r < 0 ? 0 : r > 255 ? 255 : r);
        }

        /// <summary>A colour of the given hue (degrees), saturation and lightness, as 0xRRGGBB.</summary>
        public static uint HslHex(double hue, double s, double l)
        {
            double h = (hue / 360) % 1;
            double q = l <= 0.5 ? l * (1 + s) : l + s - l * s;
            double p = 2 * l - q;
            return Byte(Channel(p, q, h + 1.0 / 3)) << 16 | Byte(Channel(p, q, h)) << 8 | Byte(Channel(p, q, h - 1.0 / 3));
        }

        private static double Channel(double p, double q, double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            if (t < 1.0 / 6) return p + (q - p) * 6 * t;
            if (t < 0.5) return q;
            if (t < 2.0 / 3) return p + (q - p) * 6 * (2.0 / 3 - t);
            return p;
        }

        /// <summary>
        /// Give every bot a colour and a shape. Colours are spread evenly round the wheel so that no two
        /// are close; who gets which, and which polygon, is chance. The result is indexed by bot id.
        /// </summary>
        public static Look[] Assign(int botCount, Random random)
        {
            int n = botCount;
            var looks = new Look[n];
            if (n == 0) return looks;
            double turn = random.NextDouble();
            var order = new int[n];
            for (int i = 0; i < n; i++) order[i] = i;
            for (int i = n - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                int t = order[i];
                order[i] = order[j];
                order[j] = t;
            }
            for (int i = 0; i < n; i++)
            {
                // From green round to magenta: reds and yellows are left out with orange, being too like
                // it. Neighbours on the wheel take turns being deep and pale, so that close hues still tell apart.
                double hue = 95 + ((turn + (double)order[i] / n) % 1) * 225;
                uint hex = HslHex(hue, 0.95, order[i] % 2 == 1 ? 0.7 : 0.5);
                looks[i] = new Look(BotName(i), hex, random.Next(Polygons));
            }
            return looks;
        }
    }
}
