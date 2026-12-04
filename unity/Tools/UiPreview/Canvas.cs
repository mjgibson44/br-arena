// A picture to draw the interface into, and the little it takes to do that without a graphics
// card: fill triangles, blend them over what is there, and write the result out as a PNG.

using System;
using System.IO;
using System.IO.Compression;
using Pit.App;

namespace Pit.Tools
{
    public sealed class Canvas
    {
        public readonly int Width, Height;
        /// <summary>Red, green and blue for each pixel, a row at a time from the top.</summary>
        public readonly byte[] Rgb;

        public Canvas(int width, int height)
        {
            Width = width;
            Height = height;
            Rgb = new byte[width * height * 3];
        }

        /// <summary>Something like the game at dusk to draw over: sky, a line of dunes, sand.</summary>
        public void Backdrop()
        {
            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    double u = (double)x / Width;
                    double t = (double)y / Height;
                    double horizon = 0.56 + 0.03 * Math.Sin(u * 9.4 + 0.4) + 0.012 * Math.Sin(u * 31);
                    double r, g, b;
                    if (t < horizon)
                    {
                        double k = Math.Pow(t / horizon, 1.6);
                        r = 24 + (214 - 24) * k;
                        g = 28 + (120 - 28) * k;
                        b = 56 + (84 - 56) * k;
                    }
                    else
                    {
                        double k = (t - horizon) / (1 - horizon);
                        r = 150 + (64 - 150) * k;
                        g = 98 + (44 - 98) * k;
                        b = 66 + (40 - 66) * k;
                    }
                    int o = (y * Width + x) * 3;
                    Rgb[o] = (byte)r;
                    Rgb[o + 1] = (byte)g;
                    Rgb[o + 2] = (byte)b;
                }
            }
        }

        /// <summary>An edge that owns the pixels exactly on it: of the two triangles sharing an edge, one does and one does not.</summary>
        private static bool Owns(float dx, float dy)
        {
            return dy > 0 || (dy == 0 && dx > 0);
        }

        /// <summary>Draw a list of triangles, in order. `atlas` is the font's texture: how much of each pixel a letter covers.</summary>
        public void Draw(DrawList list, byte[] atlas, int atlasWidth, int atlasHeight)
        {
            UiVertex[] vs = list.Vertices;
            int[] idx = list.Indices;
            for (int t = 0; t + 2 < list.IndexCount; t += 3)
            {
                UiVertex a = vs[idx[t]];
                UiVertex b = vs[idx[t + 1]];
                UiVertex c = vs[idx[t + 2]];
                float area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
                if (area == 0) continue;
                if (area < 0)
                {
                    UiVertex s = b;
                    b = c;
                    c = s;
                    area = -area;
                }
                int x0 = Math.Max(0, (int)Math.Floor(Math.Min(a.X, Math.Min(b.X, c.X))));
                int x1 = Math.Min(Width - 1, (int)Math.Ceiling(Math.Max(a.X, Math.Max(b.X, c.X))));
                int y0 = Math.Max(0, (int)Math.Floor(Math.Min(a.Y, Math.Min(b.Y, c.Y))));
                int y1 = Math.Min(Height - 1, (int)Math.Ceiling(Math.Max(a.Y, Math.Max(b.Y, c.Y))));
                bool own0 = Owns(c.X - b.X, c.Y - b.Y);
                bool own1 = Owns(a.X - c.X, a.Y - c.Y);
                bool own2 = Owns(b.X - a.X, b.Y - a.Y);
                bool textured = a.U >= 0 && atlas != null;
                float inv = 1 / area;
                for (int y = y0; y <= y1; y++)
                {
                    float py = y + 0.5f;
                    for (int x = x0; x <= x1; x++)
                    {
                        float px = x + 0.5f;
                        float w0 = (c.X - b.X) * (py - b.Y) - (c.Y - b.Y) * (px - b.X);
                        float w1 = (a.X - c.X) * (py - c.Y) - (a.Y - c.Y) * (px - c.X);
                        float w2 = (b.X - a.X) * (py - a.Y) - (b.Y - a.Y) * (px - a.X);
                        if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                        if ((w0 == 0 && !own0) || (w1 == 0 && !own1) || (w2 == 0 && !own2)) continue;
                        w0 *= inv;
                        w1 *= inv;
                        w2 *= inv;
                        float alpha = (w0 * (a.Color >> 24) + w1 * (b.Color >> 24) + w2 * (c.Color >> 24)) / 255f;
                        if (textured)
                        {
                            alpha *= Sample(atlas, atlasWidth, atlasHeight, w0 * a.U + w1 * b.U + w2 * c.U, w0 * a.V + w1 * b.V + w2 * c.V);
                        }
                        if (alpha <= 0) continue;
                        if (alpha > 1) alpha = 1;
                        float r = w0 * (a.Color & 0xff) + w1 * (b.Color & 0xff) + w2 * (c.Color & 0xff);
                        float g = w0 * ((a.Color >> 8) & 0xff) + w1 * ((b.Color >> 8) & 0xff) + w2 * ((c.Color >> 8) & 0xff);
                        float bl = w0 * ((a.Color >> 16) & 0xff) + w1 * ((b.Color >> 16) & 0xff) + w2 * ((c.Color >> 16) & 0xff);
                        int o = (y * Width + x) * 3;
                        Rgb[o] = (byte)(Rgb[o] + (r - Rgb[o]) * alpha + 0.5f);
                        Rgb[o + 1] = (byte)(Rgb[o + 1] + (g - Rgb[o + 1]) * alpha + 0.5f);
                        Rgb[o + 2] = (byte)(Rgb[o + 2] + (bl - Rgb[o + 2]) * alpha + 0.5f);
                    }
                }
            }
        }

        private static float Sample(byte[] atlas, int w, int h, float u, float v)
        {
            float fx = u * w - 0.5f;
            float fy = v * h - 0.5f;
            int x = (int)Math.Floor(fx);
            int y = (int)Math.Floor(fy);
            float tx = fx - x;
            float ty = fy - y;
            int xa = x < 0 ? 0 : x >= w ? w - 1 : x;
            int xb = x + 1 < 0 ? 0 : x + 1 >= w ? w - 1 : x + 1;
            int ya = y < 0 ? 0 : y >= h ? h - 1 : y;
            int yb = y + 1 < 0 ? 0 : y + 1 >= h ? h - 1 : y + 1;
            float top = atlas[ya * w + xa] + (atlas[ya * w + xb] - atlas[ya * w + xa]) * tx;
            float bottom = atlas[yb * w + xa] + (atlas[yb * w + xb] - atlas[yb * w + xa]) * tx;
            return (top + (bottom - top) * ty) / 255f;
        }

        // --- PNG ---

        private static readonly uint[] CrcTable = MakeCrcTable();

        private static uint[] MakeCrcTable()
        {
            var table = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xedb88320u ^ (c >> 1) : c >> 1;
                table[n] = c;
            }
            return table;
        }

        private static void Chunk(Stream to, string type, byte[] data, int length)
        {
            var head = new byte[8];
            head[0] = (byte)(length >> 24);
            head[1] = (byte)(length >> 16);
            head[2] = (byte)(length >> 8);
            head[3] = (byte)length;
            for (int i = 0; i < 4; i++) head[4 + i] = (byte)type[i];
            to.Write(head, 0, 8);
            to.Write(data, 0, length);
            uint crc = 0xffffffffu;
            for (int i = 4; i < 8; i++) crc = CrcTable[(crc ^ head[i]) & 0xff] ^ (crc >> 8);
            for (int i = 0; i < length; i++) crc = CrcTable[(crc ^ data[i]) & 0xff] ^ (crc >> 8);
            crc ^= 0xffffffffu;
            to.Write(new[] { (byte)(crc >> 24), (byte)(crc >> 16), (byte)(crc >> 8), (byte)crc }, 0, 4);
        }

        public void SavePng(string path)
        {
            using (FileStream file = File.Create(path))
            {
                file.Write(new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a }, 0, 8);
                var header = new byte[13];
                header[0] = (byte)(Width >> 24);
                header[1] = (byte)(Width >> 16);
                header[2] = (byte)(Width >> 8);
                header[3] = (byte)Width;
                header[4] = (byte)(Height >> 24);
                header[5] = (byte)(Height >> 16);
                header[6] = (byte)(Height >> 8);
                header[7] = (byte)Height;
                header[8] = 8;
                header[9] = 2;
                Chunk(file, "IHDR", header, 13);
                var packed = new MemoryStream();
                using (var zlib = new ZLibStream(packed, CompressionLevel.Fastest, true))
                {
                    var none = new byte[1];
                    for (int y = 0; y < Height; y++)
                    {
                        zlib.Write(none, 0, 1);
                        zlib.Write(Rgb, y * Width * 3, Width * 3);
                    }
                }
                Chunk(file, "IDAT", packed.GetBuffer(), (int)packed.Length);
                Chunk(file, "IEND", new byte[0], 0);
            }
        }
    }
}
