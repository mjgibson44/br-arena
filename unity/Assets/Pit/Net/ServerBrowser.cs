// The list of games, as the menu shows it: what the web version gets by
// fetching /online.
//
// A server will tell anybody what games it has, without their being
// connected: one packet asks, and one (or, for a long list, a few) answers.
// The same question shouted to every machine on the local network finds the
// servers there, each answer coming with the address it came from.
//
// How the menu uses it:
//
//   var browser = new ServerBrowser();        // (opens a socket of its own)
//   browser.Lan = true;                       // look for servers on the local network
//   browser.Watch(address);                   // and ask this one too (a server somebody typed in)
//   ...every frame the list is on screen:
//   browser.Update();                         // asks again every couple of seconds, and takes in the answers
//   if (browser.Revision != seen) { seen = browser.Revision; redraw from browser.Servers; }
//   ...when the menu closes:
//   browser.Close();
//
// To join one: NetClient.Connect(server.Address), then Join(game.Id, name).

using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Pit.Net
{
    /// <summary>One server, and what it last said.</summary>
    public sealed class ServerEntry
    {
        public NetAddress Address;
        /// <summary>Its games: the ones that can be joined first, then those being played, then the oldest.</summary>
        public readonly List<GameInfo> Games = new List<GameInfo>();
        /// <summary>No room for another game on it.</summary>
        public bool Full;
        /// <summary>Which version of the game it speaks, and whether that is this one's (if not, it cannot be joined).</summary>
        public int Version;
        public bool Compatible;
        /// <summary>Seconds its last answer took to come.</summary>
        public double Ping;
        /// <summary>When it last answered, by the browser's clock.</summary>
        public double HeardAt;
        /// <summary>Found by asking the local network, rather than by being asked by name.</summary>
        public bool Local;

        // An answer in several parts, as it is put together.
        internal uint Nonce;
        internal uint Answered;
        internal int PartsWanted;
        internal uint PartsHad;
        internal bool PartsFull;
        internal readonly List<GameInfo>[] Parts = new List<GameInfo>[32];
    }

    public sealed class ServerBrowser
    {
        /// <summary>How often everybody is asked again, seconds.</summary>
        public double Interval = 2;
        /// <summary>A server that has not answered for this long is dropped from the list.</summary>
        public double Forget = 7;
        /// <summary>Ask every machine on the local network too.</summary>
        public bool Lan;
        /// <summary>The port servers on the local network are looked for on.</summary>
        public int LanPort = Proto.DefaultPort;

        private ITransport transport;
        private readonly Func<double> clock;
        private readonly List<ServerEntry> servers = new List<ServerEntry>();
        /// <summary>Servers never heard from before whose first answer is still arriving, a part at a time.</summary>
        private readonly List<ServerEntry> arriving = new List<ServerEntry>();
        private readonly List<NetAddress> watched = new List<NetAddress>();
        private readonly byte[] buffer = new byte[2048];
        private readonly byte[] question = new byte[Packet.QuerySize];
        private uint nonce;
        private double askedAt = double.NegativeInfinity;
        private bool asked;

        /// <summary>Goes up whenever anything in `Servers` changes.</summary>
        public int Revision;
        /// <summary>Why no socket could be opened, if none could.</summary>
        public string Error = "";

        /// <summary>The browser as the game uses it: a UDP socket of its own, by the real clock.</summary>
        public ServerBrowser()
        {
            var udp = new UdpTransport();
            if (udp.Open(0, true)) transport = udp;
            else Error = udp.Error;
            Stopwatch watch = Stopwatch.StartNew();
            clock = () => watch.Elapsed.TotalSeconds;
            nonce = (uint)new Random().Next(1, int.MaxValue);
        }

        /// <summary>For the tests: on a network and a clock of their choosing.</summary>
        public ServerBrowser(ITransport transport, Func<double> clock)
        {
            this.transport = transport;
            this.clock = clock;
            nonce = 0x1234567;
        }

        /// <summary>Every server that has answered lately, in the order they were first heard from.</summary>
        public IReadOnlyList<ServerEntry> Servers
        {
            get { return servers; }
        }

        /// <summary>The entry for one server, or null if it has not answered.</summary>
        public ServerEntry Find(NetAddress address)
        {
            for (int i = 0; i < servers.Count; i++) if (servers[i].Address == address) return servers[i];
            return null;
        }

        /// <summary>Ask this server too, from now on.</summary>
        public void Watch(NetAddress server)
        {
            if (!watched.Contains(server)) watched.Add(server);
            // (And at once, not at the next round.)
            askedAt = double.NegativeInfinity;
        }

        public void Unwatch(NetAddress server)
        {
            watched.Remove(server);
        }

        /// <summary>Ask everybody again now, rather than when the next round comes.</summary>
        public void Refresh()
        {
            askedAt = double.NegativeInfinity;
        }

        /// <summary>Forget every server heard from so far.</summary>
        public void Clear()
        {
            if (servers.Count > 0) Revision++;
            servers.Clear();
        }

        public void Close()
        {
            if (transport != null) transport.Close();
            transport = null;
        }

        /// <summary>Ask, if it is time to, and take in whatever answers have come. Call every frame the list is wanted.</summary>
        public void Update()
        {
            if (transport == null) return;
            double now = clock();
            if (now - askedAt >= Interval)
            {
                askedAt = now;
                asked = true;
                nonce++;
                Ask();
            }
            int length;
            NetAddress from;
            for (int n = 0; n < 256 && transport.Receive(buffer, out length, out from); n++)
            {
                if (length >= 15 && buffer[0] == Packet.Info) Answer(from, length, now);
            }
            for (int i = servers.Count - 1; i >= 0; i--)
            {
                if (now - servers[i].HeardAt <= Forget) continue;
                servers.RemoveAt(i);
                Revision++;
            }
        }

        /// <summary>
        /// The question: u8 6, magic, u16 version, u32 a number of this browser's own (which comes
        /// back with the answer), and nothing, up to Packet.QuerySize bytes.
        /// </summary>
        private void Ask()
        {
            arriving.Clear();
            Array.Clear(question, 0, question.Length);
            question[0] = Packet.Query;
            Packet.Put32(question, 1, Packet.Magic);
            question[5] = (byte)Proto.Version;
            question[6] = (byte)(Proto.Version >> 8);
            Packet.Put32(question, 7, nonce);
            if (Lan) transport.Send(NetAddress.Broadcast(LanPort), question, question.Length);
            for (int i = 0; i < watched.Count; i++) transport.Send(watched[i], question, question.Length);
        }

        private void Answer(NetAddress from, int length, double now)
        {
            byte[] d = buffer;
            // (Only an answer to the question just asked: nothing made up, and nothing left over.)
            if (!asked || Packet.Get32(d, 1) != Packet.Magic || Packet.Get32(d, 7) != nonce) return;
            int version = d[5] | (d[6] << 8);
            bool full = (d[11] & 1) != 0;
            int part = d[12];
            int parts = d[13];
            int count = d[14];
            if (parts < 1 || parts > 32 || part >= parts) return;
            var r = new ByteReader(d, 15, length - 15);
            var games = new List<GameInfo>(count);
            // (A server that speaks another version may not say it the same way: its games are not read.)
            if (version == Proto.Version)
            {
                for (int i = 0; i < count; i++)
                {
                    GameInfo g = GameInfo.Read(ref r);
                    if (r.Bad) return;
                    g.Name = Proto.CleanGameName(g.Name);
                    g.Host = Proto.CleanName(g.Host);
                    games.Add(g);
                }
            }
            ServerEntry s = Find(from);
            bool fresh = s == null;
            if (fresh)
            {
                for (int i = 0; i < arriving.Count; i++) if (arriving[i].Address == from) s = arriving[i];
                if (s == null)
                {
                    s = new ServerEntry { Address = from };
                    arriving.Add(s);
                }
            }
            // (The same answer come twice is one answer.)
            if (s.Answered == nonce) return;
            if (s.Nonce != nonce || s.PartsWanted != parts)
            {
                s.Nonce = nonce;
                s.PartsWanted = parts;
                s.PartsHad = 0;
            }
            s.Parts[part] = games;
            s.PartsHad |= 1u << part;
            s.PartsFull = full;
            uint all = parts == 32 ? 0xffffffffu : (1u << parts) - 1;
            if (s.PartsHad != all) return;

            // The whole answer is here.
            s.Games.Clear();
            for (int i = 0; i < parts; i++)
            {
                s.Games.AddRange(s.Parts[i]);
                s.Parts[i] = null;
            }
            s.PartsHad = 0;
            s.PartsWanted = 0;
            s.Answered = nonce;
            s.Full = s.PartsFull;
            s.Version = version;
            s.Compatible = version == Proto.Version;
            s.Ping = Math.Max(0, now - askedAt);
            s.HeardAt = now;
            s.Local = !watched.Contains(from);
            if (fresh)
            {
                arriving.Remove(s);
                servers.Add(s);
            }
            Revision++;
        }
    }
}
