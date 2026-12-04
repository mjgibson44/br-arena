// Two machines that have agreed to talk, and what makes that dependable
// enough to play on.
//
// UDP gives packets and no promises. On top of it, here:
//
// A way in. Whoever wants to talk says hello, with which version of all this
// they speak and a number they have made up; the server answers with a number
// of its own, and every packet after that carries it. A packet that does not
// (a stray, or somebody pretending to be somebody else, who never saw the
// answer) is taken no notice of. See GameServer.cs and Client.cs for the two
// ends of that; the packets themselves are laid out below.
//
// Two ways of saying things. Most of what a game says is out of date a moment
// later (where everyone is, what is being held down): it is sent once, and if
// it is lost the next one will do. But a few things are said once and matter
// ("the match is starting"): those are numbered, sent again until the other
// end says it has them, and handed over there in the order they were said.
//
// Small packets. Nothing bigger than 1200 bytes is sent, which fits down any
// line there is. A message too big for that goes as several pieces and is put
// back together at the other end; if a piece of one that was only said once
// goes missing, the whole message is let go.
//
// And knowing when the other end has gone: something is sent every second
// even if there is nothing to say, and an end not heard from for ten is given
// up on.
//
// A packet that carries messages:
//
//   byte    4 (Packet.Data)
//   u32     the connection's number
//   u16     the number of the next dependable piece wanted from the other end
//   then pieces, to the end of the packet, each beginning with a byte:
//     1  dependable:        u16 its number, u16 length, the bytes
//     2  the same, with more of the same message to follow
//     3  said once:         u16 length, the bytes
//     4  part of one said once: u16 which message, u8 which part, u8 of how many, u16 length, the bytes

using System;
using System.Collections.Generic;

namespace Pit.Net
{
    /// <summary>What the first byte of a packet says it is, and how the ones that are not part of a conversation are laid out.</summary>
    public static class Packet
    {
        /// <summary>The biggest packet ever sent.</summary>
        public const int Max = 1200;
        /// <summary>Begins every packet that is not part of a conversation: this game and no other.</summary>
        public const uint Magic = 0x54495021;

        /// <summary>From a player: magic, u16 version, u32 a number of their own.</summary>
        public const int Hello = 1;
        /// <summary>From the server: magic, the player's number back, u32 the connection's number.</summary>
        public const int Welcome = 2;
        /// <summary>From the server: magic, the player's number back, u8 why not.</summary>
        public const int Refuse = 3;
        /// <summary>Either way: see the top of this file.</summary>
        public const int Data = 4;
        /// <summary>Either way: u32 the connection's number, and why (text). The conversation is over.</summary>
        public const int Bye = 5;
        /// <summary>From anyone: magic, u16 version, u32 a number of their own, and padding. "What games have you?"</summary>
        public const int Query = 6;
        /// <summary>From the server: the answer. See ServerBrowser.cs.</summary>
        public const int Info = 7;

        public const int RefuseVersion = 1;
        public const int RefuseFull = 2;

        /// <summary>
        /// A question about the games has to be at least this long, so that the answer is not
        /// much bigger than the question: nobody can use the server to shout at somebody else.
        /// </summary>
        public const int QuerySize = 160;

        public static int WriteHello(byte[] p, uint nonce)
        {
            p[0] = Hello;
            Put32(p, 1, Magic);
            p[5] = (byte)Proto.Version;
            p[6] = (byte)(Proto.Version >> 8);
            Put32(p, 7, nonce);
            return 11;
        }

        public static int WriteWelcome(byte[] p, uint nonce, uint id)
        {
            p[0] = Welcome;
            Put32(p, 1, Magic);
            Put32(p, 5, nonce);
            Put32(p, 9, id);
            return 13;
        }

        public static int WriteRefuse(byte[] p, uint nonce, int why)
        {
            p[0] = Refuse;
            Put32(p, 1, Magic);
            Put32(p, 5, nonce);
            p[9] = (byte)why;
            return 10;
        }

        public static int WriteBye(byte[] p, uint id, string why)
        {
            p[0] = Bye;
            Put32(p, 1, id);
            int n = 0;
            if (!string.IsNullOrEmpty(why))
            {
                if (why.Length > 200) why = why.Substring(0, 200);
                n = System.Text.Encoding.UTF8.GetBytes(why, 0, why.Length, p, 6);
            }
            p[5] = (byte)Math.Min(n, 255);
            return 6 + Math.Min(n, 255);
        }

        public static string ReadBye(byte[] p, int length)
        {
            if (length < 6) return "";
            int n = Math.Min(p[5], length - 6);
            return n > 0 ? System.Text.Encoding.UTF8.GetString(p, 6, n) : "";
        }

        public static void Put32(byte[] p, int at, uint v)
        {
            p[at] = (byte)v;
            p[at + 1] = (byte)(v >> 8);
            p[at + 2] = (byte)(v >> 16);
            p[at + 3] = (byte)(v >> 24);
        }

        public static uint Get32(byte[] p, int at)
        {
            return (uint)(p[at] | (p[at + 1] << 8) | (p[at + 2] << 16) | (p[at + 3] << 24));
        }
    }

    /// <summary>Whoever is given the messages a connection puts together.</summary>
    public interface IMessageSink
    {
        /// <summary>
        /// One whole message. `reliable`: it was said dependably, and comes exactly once and in
        /// its turn; otherwise it was said once, and may be missing, repeated or late. The bytes
        /// are only good until this returns.
        /// </summary>
        void OnMessage(Connection from, bool reliable, byte[] data, int offset, int length);
    }

    public sealed class Connection
    {
        /// <summary>An end not heard from for this long, seconds, has gone.</summary>
        public const double Timeout = 10;
        /// <summary>Something is sent at least this often, so that the other end knows this one is still here.</summary>
        public const double KeepAlive = 1;
        /// <summary>A dependable piece not yet owned up to is sent again this often.</summary>
        public const double Resend = 0.2;

        private const int Header = 7;
        private const int PieceReliable = 1;
        private const int PieceReliableMore = 2;
        private const int PieceOnce = 3;
        private const int PiecePart = 4;
        private const int ReliableHeader = 5;
        private const int OnceHeader = 3;
        private const int PartHeader = 7;

        public const int MaxReliablePiece = Packet.Max - Header - ReliableHeader;
        /// <summary>The biggest message said once that goes in one packet; bigger ones go in parts of `PartSize`.</summary>
        public const int MaxOnce = Packet.Max - Header - OnceHeader;
        public const int PartSize = Packet.Max - Header - PartHeader;
        public const int MaxParts = 32;
        /// <summary>The biggest message that can be said once at all.</summary>
        public const int MaxOnceMessage = PartSize * MaxParts;
        /// <summary>The biggest message that can be said dependably.</summary>
        public const int MaxReliableMessage = 1 << 16;
        /// <summary>How many dependable pieces may be out at once, not yet owned up to; and how many may be waiting behind them.</summary>
        private const int Window = 32;
        private const int MaxQueued = 1024;

        public readonly NetAddress Address;
        public readonly uint Id;
        /// <summary>Whoever this connection belongs to, for whoever is handed its messages.</summary>
        public object Owner;
        /// <summary>When anything last came from the other end, and when anything was last sent to it.</summary>
        public double LastHeard;
        public double LastSent;
        /// <summary>It cannot go on: more is waiting to be said than the other end is ever going to take.</summary>
        public bool Broken;
        /// <summary>Set by whoever owns it once it is done with: nothing more is handed over.</summary>
        public bool Closed;

        private readonly ITransport transport;
        private readonly byte[] packet = new byte[Packet.Max];
        private int packetLen;

        private sealed class Piece
        {
            public readonly byte[] Data = new byte[MaxReliablePiece];
            public int Length;
            public bool More;
            public ushort Seq;
            public bool Sent;
            public double SentAt;
        }

        // Said dependably, by this end: waiting to be owned up to, oldest first.
        private readonly List<Piece> queue = new List<Piece>();
        private readonly Stack<Piece> spare = new Stack<Piece>();
        private ushort nextSeq;
        // And by the other: which piece is wanted next, and a message being put together from several.
        private ushort expect;
        private bool ackOwed;
        private byte[] whole = new byte[2048];
        private int wholeLen;
        private bool assembling;

        // Said once, in parts.
        private ushort nextMessage;
        private byte[] parts;
        private bool partsActive;
        private ushort partsId;
        private int partsCount;
        private uint partsMask;
        private int partsLast;
        private bool partsDone;
        private ushort partsDoneId;

        public Connection(ITransport transport, NetAddress address, uint id, double now)
        {
            this.transport = transport;
            Address = address;
            Id = id;
            LastHeard = now;
            LastSent = now;
        }

        public bool TimedOut(double now)
        {
            return now - LastHeard > Timeout;
        }

        /// <summary>Anything said dependably that the other end has not yet owned up to?</summary>
        public bool Unsettled
        {
            get { return queue.Count > 0; }
        }

        private void Begin()
        {
            packet[0] = Packet.Data;
            Packet.Put32(packet, 1, Id);
            packet[5] = (byte)expect;
            packet[6] = (byte)(expect >> 8);
            packetLen = Header;
        }

        private void Flush(double now)
        {
            transport.Send(Address, packet, packetLen);
            LastSent = now;
            ackOwed = false;
        }

        /// <summary>Say something dependably: it will get there, once, and after everything said this way before it. It goes with the next Update.</summary>
        public void SendReliable(byte[] data, int offset, int length)
        {
            if (Broken || Closed || length > MaxReliableMessage) return;
            do
            {
                int n = Math.Min(length, MaxReliablePiece);
                Piece c = spare.Count > 0 ? spare.Pop() : new Piece();
                Buffer.BlockCopy(data, offset, c.Data, 0, n);
                c.Length = n;
                c.More = length > n;
                c.Seq = nextSeq++;
                c.Sent = false;
                queue.Add(c);
                offset += n;
                length -= n;
            }
            while (length > 0);
            if (queue.Count > MaxQueued) Broken = true;
        }

        /// <summary>Say something once, now. False if it is too big to be said at all.</summary>
        public bool SendOnce(byte[] data, int offset, int length, double now)
        {
            if (Closed) return false;
            if (length <= MaxOnce)
            {
                Begin();
                packet[packetLen++] = PieceOnce;
                packet[packetLen++] = (byte)length;
                packet[packetLen++] = (byte)(length >> 8);
                Buffer.BlockCopy(data, offset, packet, packetLen, length);
                packetLen += length;
                Flush(now);
                return true;
            }
            int count = (length + PartSize - 1) / PartSize;
            if (count > MaxParts) return false;
            ushort id = nextMessage++;
            for (int i = 0; i < count; i++)
            {
                int n = Math.Min(PartSize, length - i * PartSize);
                Begin();
                packet[packetLen++] = PiecePart;
                packet[packetLen++] = (byte)id;
                packet[packetLen++] = (byte)(id >> 8);
                packet[packetLen++] = (byte)i;
                packet[packetLen++] = (byte)count;
                packet[packetLen++] = (byte)n;
                packet[packetLen++] = (byte)(n >> 8);
                Buffer.BlockCopy(data, offset + i * PartSize, packet, packetLen, n);
                packetLen += n;
                Flush(now);
            }
            return true;
        }

        /// <summary>
        /// Send whatever is due: what has been said dependably and not yet sent, or sent a while
        /// ago and not owned up to; word that the other end's has arrived; or, if there has been
        /// nothing to say for a second, a packet that says only that this end is still here.
        /// </summary>
        public void Update(double now)
        {
            if (Closed) return;
            int limit = Math.Min(queue.Count, Window);
            int i = 0;
            while (i < limit)
            {
                Begin();
                bool any = false;
                for (; i < limit; i++)
                {
                    Piece c = queue[i];
                    if (c.Sent && now - c.SentAt < Resend) continue;
                    if (packetLen + ReliableHeader + c.Length > Packet.Max) break;
                    packet[packetLen++] = (byte)(c.More ? PieceReliableMore : PieceReliable);
                    packet[packetLen++] = (byte)c.Seq;
                    packet[packetLen++] = (byte)(c.Seq >> 8);
                    packet[packetLen++] = (byte)c.Length;
                    packet[packetLen++] = (byte)(c.Length >> 8);
                    Buffer.BlockCopy(c.Data, 0, packet, packetLen, c.Length);
                    packetLen += c.Length;
                    c.Sent = true;
                    c.SentAt = now;
                    any = true;
                }
                if (!any) break;
                Flush(now);
            }
            if (ackOwed || now - LastSent >= KeepAlive)
            {
                Begin();
                Flush(now);
            }
        }

        /// <summary>
        /// A packet for this connection has come (whoever calls has seen that it is one, and that
        /// it carries the connection's number): take it apart, and hand over the messages in it.
        /// </summary>
        public void Receive(byte[] d, int length, double now, IMessageSink sink)
        {
            if (Closed || length < Header) return;
            LastHeard = now;
            Settle((ushort)(d[5] | (d[6] << 8)));
            int p = Header;
            while (p < length && !Closed && !Broken)
            {
                int kind = d[p++];
                if (kind == PieceReliable || kind == PieceReliableMore)
                {
                    if (p + 4 > length) return;
                    ushort seq = (ushort)(d[p] | (d[p + 1] << 8));
                    int n = d[p + 2] | (d[p + 3] << 8);
                    p += 4;
                    if (p + n > length) return;
                    // (Owned up to whether or not it is the one wanted: the other end may not have heard the last time.)
                    ackOwed = true;
                    if (seq == expect)
                    {
                        expect++;
                        if (kind == PieceReliableMore)
                        {
                            Gather(d, p, n);
                        }
                        else if (assembling)
                        {
                            Gather(d, p, n);
                            int total = wholeLen;
                            wholeLen = 0;
                            assembling = false;
                            if (!Broken) sink.OnMessage(this, true, whole, 0, total);
                        }
                        else
                        {
                            sink.OnMessage(this, true, d, p, n);
                        }
                    }
                    // (Otherwise: one had before, or one that has got ahead of its turn. Either way it will come again.)
                    p += n;
                }
                else if (kind == PieceOnce)
                {
                    if (p + 2 > length) return;
                    int n = d[p] | (d[p + 1] << 8);
                    p += 2;
                    if (p + n > length) return;
                    sink.OnMessage(this, false, d, p, n);
                    p += n;
                }
                else if (kind == PiecePart)
                {
                    if (p + 6 > length) return;
                    ushort id = (ushort)(d[p] | (d[p + 1] << 8));
                    int index = d[p + 2];
                    int count = d[p + 3];
                    int n = d[p + 4] | (d[p + 5] << 8);
                    p += 6;
                    if (p + n > length) return;
                    Part(id, index, count, d, p, n, sink);
                    p += n;
                }
                else
                {
                    return;
                }
            }
        }

        /// <summary>The other end has everything before `ack`: those need not be kept, or sent again.</summary>
        private void Settle(ushort ack)
        {
            while (queue.Count > 0)
            {
                Piece c = queue[0];
                if (!c.Sent || (short)(ushort)(ack - c.Seq) <= 0) break;
                queue.RemoveAt(0);
                spare.Push(c);
            }
        }

        private void Gather(byte[] d, int offset, int n)
        {
            if (wholeLen + n > MaxReliableMessage)
            {
                Broken = true;
                return;
            }
            if (wholeLen + n > whole.Length) Array.Resize(ref whole, Math.Max(whole.Length * 2, wholeLen + n));
            Buffer.BlockCopy(d, offset, whole, wholeLen, n);
            wholeLen += n;
            assembling = true;
        }

        /// <summary>One part of a message said once. Only the newest such message is ever being put together.</summary>
        private void Part(ushort id, int index, int count, byte[] d, int offset, int n, IMessageSink sink)
        {
            if (count < 2 || count > MaxParts || index >= count) return;
            if (index < count - 1 ? n != PartSize : (n < 1 || n > PartSize)) return;
            if (partsDone && (short)(ushort)(id - partsDoneId) <= 0) return;
            if (!partsActive || id != partsId)
            {
                // (A part of an older one than is being put together: too late, let it go.)
                if (partsActive && (short)(ushort)(id - partsId) < 0) return;
                partsActive = true;
                partsId = id;
                partsCount = count;
                partsMask = 0;
                partsLast = 0;
                if (parts == null) parts = new byte[MaxOnceMessage];
            }
            if (count != partsCount) return;
            uint bit = 1u << index;
            if ((partsMask & bit) != 0) return;
            Buffer.BlockCopy(d, offset, parts, index * PartSize, n);
            partsMask |= bit;
            if (index == count - 1) partsLast = n;
            uint all = count == 32 ? 0xffffffffu : (1u << count) - 1;
            if (partsMask != all) return;
            partsActive = false;
            partsDone = true;
            partsDoneId = id;
            sink.OnMessage(this, false, parts, 0, (count - 1) * PartSize + partsLast);
        }
    }
}
