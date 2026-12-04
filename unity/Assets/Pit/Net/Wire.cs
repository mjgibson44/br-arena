// Numbers and text, into bytes and out again.
//
// Everything that goes between machines is written with these and read back
// with these, least significant byte first. Whole numbers that are usually
// small are written in as few bytes as will hold them (seven bits to a byte,
// the top bit saying another follows); ones that may be negative are folded
// first, so that -1 is as short as 1.
//
// The reader trusts nothing. Asked for more than is there, it hands back
// nothing and remembers (`Bad`), and whoever is reading throws the whole
// message away at the end rather than checking every step.

using System;
using System.Text;

namespace Pit.Net
{
    /// <summary>Writes into an array of its own, which grows if it has to and is used again for the next message.</summary>
    public sealed class ByteWriter
    {
        public byte[] Data;
        public int Length;

        public ByteWriter(int capacity = 1536)
        {
            Data = new byte[capacity];
        }

        public void Reset()
        {
            Length = 0;
        }

        private void Grow(int n)
        {
            if (Length + n <= Data.Length) return;
            int size = Data.Length * 2;
            while (size < Length + n) size *= 2;
            Array.Resize(ref Data, size);
        }

        public void U8(int v)
        {
            Grow(1);
            Data[Length++] = (byte)v;
        }

        public void Bool(bool v)
        {
            U8(v ? 1 : 0);
        }

        public void U16(int v)
        {
            Grow(2);
            Data[Length++] = (byte)v;
            Data[Length++] = (byte)(v >> 8);
        }

        public void U32(uint v)
        {
            Grow(4);
            Data[Length++] = (byte)v;
            Data[Length++] = (byte)(v >> 8);
            Data[Length++] = (byte)(v >> 16);
            Data[Length++] = (byte)(v >> 24);
        }

        public void U64(ulong v)
        {
            U32((uint)v);
            U32((uint)(v >> 32));
        }

        /// <summary>A whole number that is never negative, in as few bytes as will hold it.</summary>
        public void VarUInt(ulong v)
        {
            Grow(10);
            while (v >= 0x80)
            {
                Data[Length++] = (byte)(v | 0x80);
                v >>= 7;
            }
            Data[Length++] = (byte)v;
        }

        /// <summary>A whole number of either sign: small ones are short whichever side of nothing they are.</summary>
        public void VarInt(long v)
        {
            VarUInt((ulong)((v << 1) ^ (v >> 63)));
        }

        public void F32(double v)
        {
            U32((uint)BitConverter.SingleToInt32Bits((float)v));
        }

        /// <summary>A number exactly as it is: every bit of it.</summary>
        public void F64(double v)
        {
            U64((ulong)BitConverter.DoubleToInt64Bits(v));
        }

        public void Bytes(byte[] from, int offset, int count)
        {
            Grow(count);
            Buffer.BlockCopy(from, offset, Data, Length, count);
            Length += count;
        }

        /// <summary>Text: how many bytes of it there are, and then those.</summary>
        public void Str(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                VarUInt(0);
                return;
            }
            int n = Encoding.UTF8.GetByteCount(s);
            VarUInt((ulong)n);
            Grow(n);
            Encoding.UTF8.GetBytes(s, 0, s.Length, Data, Length);
            Length += n;
        }
    }

    /// <summary>Reads what a ByteWriter wrote. A struct: make one where it is needed, and pass it on by reference.</summary>
    public struct ByteReader
    {
        private readonly byte[] data;
        private int pos;
        private readonly int end;
        /// <summary>Something asked for was not there, or made no sense: none of what was read is to be believed.</summary>
        public bool Bad;

        public ByteReader(byte[] data, int offset, int length)
        {
            this.data = data;
            pos = offset;
            end = offset + length;
            Bad = offset < 0 || length < 0 || end > data.Length;
            if (Bad) end = pos;
        }

        public int Left
        {
            get { return end - pos; }
        }

        public int Position
        {
            get { return pos; }
        }

        private bool Has(int n)
        {
            if (n >= 0 && pos + n <= end) return true;
            Bad = true;
            pos = end;
            return false;
        }

        public int U8()
        {
            return Has(1) ? data[pos++] : 0;
        }

        public bool Bool()
        {
            return U8() != 0;
        }

        public int U16()
        {
            if (!Has(2)) return 0;
            int v = data[pos] | (data[pos + 1] << 8);
            pos += 2;
            return v;
        }

        public uint U32()
        {
            if (!Has(4)) return 0;
            uint v = (uint)(data[pos] | (data[pos + 1] << 8) | (data[pos + 2] << 16) | (data[pos + 3] << 24));
            pos += 4;
            return v;
        }

        public ulong U64()
        {
            ulong lo = U32();
            ulong hi = U32();
            return lo | (hi << 32);
        }

        public ulong VarUInt()
        {
            ulong v = 0;
            for (int shift = 0; shift < 64; shift += 7)
            {
                if (!Has(1)) return 0;
                byte b = data[pos++];
                v |= (ulong)(b & 0x7f) << shift;
                if (b < 0x80) return v;
            }
            Bad = true;
            return 0;
        }

        public long VarInt()
        {
            ulong u = VarUInt();
            return (long)(u >> 1) ^ -(long)(u & 1);
        }

        /// <summary>A whole number that has to fit in an int and be no more than `max`: anything else spoils the message.</summary>
        public int Count(int max)
        {
            ulong v = VarUInt();
            if (v > (ulong)max)
            {
                Bad = true;
                return 0;
            }
            return (int)v;
        }

        /// <summary>A whole number of either sign that has to fit in an int.</summary>
        public int Int()
        {
            long v = VarInt();
            if (v < int.MinValue || v > int.MaxValue)
            {
                Bad = true;
                return 0;
            }
            return (int)v;
        }

        public double F32()
        {
            return BitConverter.Int32BitsToSingle((int)U32());
        }

        public double F64()
        {
            return BitConverter.Int64BitsToDouble((long)U64());
        }

        /// <summary>Step over `n` bytes, and say where they began (or -1 if they are not all there).</summary>
        public int Skip(int n)
        {
            if (!Has(n)) return -1;
            int at = pos;
            pos += n;
            return at;
        }

        /// <summary>Text of at most `maxBytes` bytes. Longer than that spoils the message.</summary>
        public string Str(int maxBytes)
        {
            int n = Count(maxBytes);
            if (Bad || n == 0) return "";
            if (!Has(n)) return "";
            string s = Encoding.UTF8.GetString(data, pos, n);
            pos += n;
            return s;
        }
    }
}
