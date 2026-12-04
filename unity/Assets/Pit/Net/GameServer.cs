// The game's server: it owns the socket, knows who is connected, and runs
// every game on it (Lobby.cs, Room.cs) a hundred and twenty ticks a second.
//
// It can be had two ways. On a machine of its own, from the command line
// (unity/Server): Start(port), and it runs until Stop(). Or inside the game,
// when a player picks "Host a game": the same two calls, and it runs on a
// thread of its own beside the game, which then joins it like anybody else
// (at NetAddress.Loopback(server.Port)).
//
//   var server = new GameServer();
//   server.Log = line => ...;              // (called on the server's thread)
//   if (!server.Start(Proto.DefaultPort)) ... server.Error says why
//   ...
//   server.Stop();
//
// The tests have it a third way: on a made-up network and a made-up clock,
// with no thread at all, calling Poll() and Tick() themselves.
//
// Nothing here is touched from two threads: everything but Start, Stop and
// the few numbers marked as safe to read belongs to whichever thread runs it.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Threading;
using Pit.Sim;

namespace Pit.Net
{
    public sealed class GameServer : IMessageSink
    {
        /// <summary>The most connections at once: every seat in every game, and some to spare for people on their way in.</summary>
        public const int MaxPeers = Lobby.MaxGamesDefault * Proto.NetPlayers + 40;
        /// <summary>Somebody who said hello and then nothing at all is forgotten after this long, seconds.</summary>
        private const double UnprovenTimeout = 3;
        /// <summary>How long a connection that was closed is remembered, so that whoever was at the other end can be told why if they ask again.</summary>
        private const double TombTime = 5;
        /// <summary>The most answers a second to questions from people who are not connected (what games there are; "you are not connected").</summary>
        private const int StrangerBudget = 200;

        public const string SayShutDown = "The server has shut down.";
        public const string SayLost = "The connection to the server was lost.";

        private sealed class Peer : IPeer
        {
            public GameServer Server;
            public Connection Conn;
            public uint Nonce;
            public Place Place;
            /// <summary>Something has come from them that only whoever got the server's answer could have sent.</summary>
            public bool Proven;

            public void Send(ServerMsg msg)
            {
                Server.Say(this, msg);
            }

            public void SendSnapshot(byte[] data, int length)
            {
                Conn.SendOnce(data, 0, length, Server.now);
            }
        }

        private struct Tomb
        {
            public uint Id;
            public string Why;
            public double Until;
        }

        private ITransport transport;
        private bool ownTransport;
        private readonly Func<double> clock;
        private readonly Func<GameMode, Heightfield> terrainGiven;
        private Heightfield small;
        private Heightfield big;
        private double now;

        private readonly List<Peer> peers = new List<Peer>();
        private readonly Dictionary<NetAddress, Peer> byAddress = new Dictionary<NetAddress, Peer>();
        private readonly Dictionary<NetAddress, Tomb> tombs = new Dictionary<NetAddress, Tomb>();
        private readonly List<NetAddress> expired = new List<NetAddress>();
        private readonly byte[] incoming = new byte[2048];
        private readonly byte[] reply = new byte[Packet.Max];
        private readonly ByteWriter writer = new ByteWriter(1024);
        private readonly ClientMsg msg = new ClientMsg();
        private readonly RandomNumberGenerator random = RandomNumberGenerator.Create();
        private readonly byte[] four = new byte[4];
        private double strangerSecond;
        private int strangerLeft = StrangerBudget;

        private Thread thread;
        private volatile bool running;
        private volatile int playerCount;
        private volatile int gameCount;
        private volatile int port;

        /// <summary>Every game on this server. (The server's thread's, once it is started.)</summary>
        public readonly Lobby Lobby;
        /// <summary>Told what goes on: games made and closed, people coming and going. Called on the server's thread.</summary>
        public Action<string> Log;
        /// <summary>Why Start failed.</summary>
        public string Error = "";

        /// <summary>The server as it is run: on a UDP socket of its own, by the clock on the wall.</summary>
        public GameServer()
            : this(null, null, null, null)
        {
        }

        /// <param name="transport">What carries the packets (null: a UDP socket, opened by Start).</param>
        /// <param name="clock">The time in seconds (null: the real time). The tests move it themselves.</param>
        /// <param name="terrain">
        /// The ground for each kind of game (null: built here, which takes a moment). The game,
        /// hosting, can hand over the ground it has already built: ground is only ever read.
        /// </param>
        /// <param name="seed">What each match is made from (null: something different every time).</param>
        /// <param name="maxGames">The most games at once.</param>
        public GameServer(ITransport transport, Func<double> clock, Func<GameMode, Heightfield> terrain = null, Func<uint> seed = null, int maxGames = Lobby.MaxGamesDefault)
        {
            this.transport = transport;
            if (clock == null)
            {
                Stopwatch watch = Stopwatch.StartNew();
                clock = () => watch.Elapsed.TotalSeconds;
            }
            this.clock = clock;
            terrainGiven = terrain;
            Lobby = new Lobby(TerrainFor, maxGames, seed, clock);
            now = clock();
        }

        /// <summary>The port it is listening on. (Safe to read from any thread.)</summary>
        public int Port
        {
            get { return port; }
        }

        /// <summary>Started, and not yet stopped. (Safe to read from any thread.)</summary>
        public bool Running
        {
            get { return running; }
        }

        /// <summary>How many people are connected, and how many games there are. (Safe to read from any thread.)</summary>
        public int Players
        {
            get { return playerCount; }
        }

        public int Games
        {
            get { return gameCount; }
        }

        /// <summary>The ground each kind of game is played on: made once, and shared by every game of that kind.</summary>
        private Heightfield TerrainFor(GameMode mode)
        {
            if (terrainGiven != null) return terrainGiven(mode);
            if (Modes.TeamGame(mode)) return big ?? (big = DuneSea.BuildTerrain(DuneSea.TeamsScale));
            return small ?? (small = DuneSea.BuildTerrain(1));
        }

        // --- started and stopped ---------------------------------------------------------

        /// <summary>
        /// Open the port and start running, on a thread of the server's own. False (and `Error`
        /// says why) if the port cannot be had. `port` 0: any that is free; `Port` then says which.
        /// </summary>
        public bool Start(int port = Proto.DefaultPort)
        {
            if (running) return false;
            if (transport == null)
            {
                var udp = new UdpTransport();
                if (!udp.Open(port))
                {
                    Error = udp.Error;
                    return false;
                }
                transport = udp;
                ownTransport = true;
            }
            this.port = transport.Local.Port;
            running = true;
            thread = new Thread(Loop);
            thread.IsBackground = true;
            thread.Name = "Pit server";
            thread.Start();
            return true;
        }

        /// <summary>Stop: everybody is told the server has gone, and the port is given back.</summary>
        public void Stop()
        {
            if (!running) return;
            running = false;
            Thread t = thread;
            thread = null;
            if (t != null && t != Thread.CurrentThread) t.Join(3000);
        }

        /// <summary>A hundred and twenty ticks a second, by the clock, until told to stop.</summary>
        private void Loop()
        {
            try
            {
                if (terrainGiven == null)
                {
                    Say("Building the ground…");
                    TerrainFor(GameMode.Royale);
                    TerrainFor(GameMode.Teams);
                }
                Say("The Pit is on UDP port " + port);
                double next = clock();
                while (running)
                {
                    Poll();
                    int ran = 0;
                    while (running && clock() >= next)
                    {
                        Tick();
                        next += Consts.TickDt;
                        // (After a long stall, carry on from here rather than race to catch up.)
                        if (++ran < 30) continue;
                        next = clock();
                        break;
                    }
                    // Nothing to do until the next tick is due, unless something arrives first.
                    double wait = next - clock();
                    if (wait > 0) transport.WaitForData(wait);
                }
                Shut();
            }
            catch (Exception e)
            {
                Say("The server has stopped: " + e);
                running = false;
            }
            finally
            {
                if (ownTransport && transport != null)
                {
                    transport.Close();
                    transport = null;
                    ownTransport = false;
                }
            }
        }

        /// <summary>Tell everyone the server has gone, and let go of them.</summary>
        private void Shut()
        {
            for (int i = peers.Count - 1; i >= 0; i--)
            {
                Peer p = peers[i];
                transport.Send(p.Conn.Address, reply, Packet.WriteBye(reply, p.Conn.Id, SayShutDown));
                Remove(p, false);
            }
            Count();
        }

        private void Say(string line)
        {
            Action<string> log = Log;
            if (log != null) log(line);
        }

        // --- run by hand (the loop above, and the tests) -----------------------------------

        /// <summary>
        /// Take in everything that has arrived, act on it, give up on anyone who has gone quiet,
        /// and send whatever is due to be said dependably. As often as Tick(), or oftener.
        /// </summary>
        public void Poll()
        {
            now = clock();
            if (now - strangerSecond >= 1 || now < strangerSecond)
            {
                strangerSecond = now;
                strangerLeft = StrangerBudget;
            }
            int length;
            NetAddress from;
            // (No more at one go than could really have come: so that a flood cannot hold the games up for ever.)
            for (int n = 0; n < 20000 && transport.Receive(incoming, out length, out from); n++)
            {
                if (length > 0) Handle(from, length);
            }
            for (int i = peers.Count - 1; i >= 0; i--)
            {
                Peer p = peers[i];
                if (p.Conn.Broken) Close(p, SayLost, "could not keep up");
                else if (p.Conn.TimedOut(now) || (!p.Proven && now - p.Conn.LastHeard > UnprovenTimeout)) Close(p, SayLost, "has not been heard from");
                else p.Conn.Update(now);
            }
            if (tombs.Count > 0)
            {
                expired.Clear();
                foreach (KeyValuePair<NetAddress, Tomb> t in tombs) if (now >= t.Value.Until) expired.Add(t.Key);
                for (int i = 0; i < expired.Count; i++) tombs.Remove(expired[i]);
            }
            Count();
        }

        /// <summary>One tick of every game, and out with what that made.</summary>
        public void Tick()
        {
            now = clock();
            Lobby.Tick();
            for (int i = 0; i < peers.Count; i++) peers[i].Conn.Update(now);
            Count();
        }

        private void Count()
        {
            playerCount = peers.Count;
            gameCount = Lobby.Count;
        }

        // --- packets --------------------------------------------------------------------------

        private void Handle(NetAddress from, int length)
        {
            byte[] d = incoming;
            switch (d[0])
            {
                case Packet.Data:
                {
                    if (length < 7) return;
                    uint id = Packet.Get32(d, 1);
                    Peer p;
                    if (byAddress.TryGetValue(from, out p) && p.Conn.Id == id)
                    {
                        p.Proven = true;
                        p.Conn.Receive(d, length, now, this);
                        return;
                    }
                    // Not somebody who is connected. If they were, a moment ago, they are told why they are not;
                    // if they think they are (the server was started again under them), that they are not.
                    Tomb tomb;
                    string why = tombs.TryGetValue(from, out tomb) && tomb.Id == id ? tomb.Why : p == null ? SayLost : null;
                    if (why != null && strangerLeft-- > 0) transport.Send(from, reply, Packet.WriteBye(reply, id, why));
                    return;
                }
                case Packet.Hello:
                    Hello(from, length);
                    return;
                case Packet.Bye:
                {
                    if (length < 5) return;
                    Peer p;
                    if (byAddress.TryGetValue(from, out p) && p.Conn.Id == Packet.Get32(d, 1)) Remove(p, true);
                    return;
                }
                case Packet.Query:
                    Query(from, length);
                    return;
            }
        }

        /// <summary>Somebody wants in.</summary>
        private void Hello(NetAddress from, int length)
        {
            byte[] d = incoming;
            if (length < 11 || Packet.Get32(d, 1) != Packet.Magic) return;
            int version = d[5] | (d[6] << 8);
            uint nonce = Packet.Get32(d, 7);
            if (version != Proto.Version)
            {
                if (strangerLeft-- > 0) transport.Send(from, reply, Packet.WriteRefuse(reply, nonce, Packet.RefuseVersion));
                return;
            }
            Peer p;
            if (byAddress.TryGetValue(from, out p))
            {
                if (p.Nonce == nonce)
                {
                    // (They did not hear the answer: here it is again.)
                    transport.Send(from, reply, Packet.WriteWelcome(reply, nonce, p.Conn.Id));
                    return;
                }
                // The same address, starting afresh: whoever was there has gone without saying so.
                Remove(p, true);
            }
            if (peers.Count >= MaxPeers && !Evict())
            {
                if (strangerLeft-- > 0) transport.Send(from, reply, Packet.WriteRefuse(reply, nonce, Packet.RefuseFull));
                return;
            }
            uint id;
            do
            {
                random.GetBytes(four);
                id = Packet.Get32(four, 0);
            }
            while (id == 0);
            p = new Peer { Server = this, Nonce = nonce };
            p.Conn = new Connection(transport, from, id, now) { Owner = p };
            peers.Add(p);
            byAddress[from] = p;
            tombs.Remove(from);
            transport.Send(from, reply, Packet.WriteWelcome(reply, nonce, id));
        }

        /// <summary>No room: make some, if anyone here has said hello and nothing since. (Hellos are cheap to send from made-up addresses.)</summary>
        private bool Evict()
        {
            for (int i = 0; i < peers.Count; i++)
            {
                if (peers[i].Proven) continue;
                Remove(peers[i], false);
                return true;
            }
            return false;
        }

        /// <summary>
        /// "What games have you?" Asked without being connected, and answered at once. The answer:
        ///
        ///   u8 7, magic, u16 version, u32 the asker's number back, u8 (1: no room for another game),
        ///   u8 which part this is, u8 of how many, u8 how many games in this part, and those (see GameInfo.Write).
        /// </summary>
        private void Query(NetAddress from, int length)
        {
            byte[] d = incoming;
            if (length < Packet.QuerySize || Packet.Get32(d, 1) != Packet.Magic) return;
            if (strangerLeft-- <= 0) return;
            uint nonce = Packet.Get32(d, 7);
            GameList list = Lobby.List();
            // Written out one after another, and then cut into as many packets as that takes.
            writer.Reset();
            var cuts = new List<int>();
            var counts = new List<int>();
            int start = 0;
            int inPart = 0;
            const int head = 15;
            for (int i = 0; i < list.Games.Count; i++)
            {
                int before = writer.Length;
                list.Games[i].Write(writer);
                if (head + writer.Length - start > Packet.Max && inPart > 0)
                {
                    cuts.Add(before);
                    counts.Add(inPart);
                    start = before;
                    inPart = 0;
                }
                inPart++;
            }
            cuts.Add(writer.Length);
            counts.Add(inPart);
            int at = 0;
            for (int part = 0; part < cuts.Count; part++)
            {
                int n = cuts[part] - at;
                reply[0] = Packet.Info;
                Packet.Put32(reply, 1, Packet.Magic);
                reply[5] = (byte)Proto.Version;
                reply[6] = (byte)(Proto.Version >> 8);
                Packet.Put32(reply, 7, nonce);
                reply[11] = (byte)(list.Full ? 1 : 0);
                reply[12] = (byte)part;
                reply[13] = (byte)cuts.Count;
                reply[14] = (byte)counts[part];
                Buffer.BlockCopy(writer.Data, at, reply, head, n);
                transport.Send(from, reply, head + n);
                at = cuts[part];
            }
        }

        // --- people -------------------------------------------------------------------------------

        public void OnMessage(Connection from, bool reliable, byte[] data, int offset, int length)
        {
            var p = (Peer)from.Owner;
            if (!msg.Read(data, offset, length)) return;
            switch (msg.T)
            {
                case MsgType.Host:
                case MsgType.Join:
                {
                    // (One game to a connection; and asked for dependably, so asked for once.)
                    if (!reliable || p.Place != null) return;
                    string why;
                    int games = Lobby.Count;
                    Place place = msg.T == MsgType.Host ? Lobby.Host(p, msg, out why) : Lobby.Join(p, msg, out why);
                    if (place == null)
                    {
                        Close(p, why, "was turned away (" + why + ")");
                        return;
                    }
                    p.Place = place;
                    Room room = place.Room;
                    string who = Called(place.Human);
                    if (Lobby.Count > games) Say("Game " + place.Id + " \"" + room.Name + "\" made by " + who + " (" + Modes.Name(room.Mode) + ", " + (room.Fill ? room.Hard ? "hard bots" : "bots" : "no bots") + ")");
                    else Say(who + " has joined game " + place.Id + " \"" + room.Name + "\" (" + room.Humans.Count + " of " + room.Max + ")");
                    return;
                }
                case MsgType.Cmd:
                case MsgType.Pong:
                    if (p.Place != null) p.Place.Room.Receive(p.Place.Human, msg);
                    return;
                case MsgType.Begin:
                case MsgType.Again:
                case MsgType.Lobby:
                    if (reliable && p.Place != null) p.Place.Room.Receive(p.Place.Human, msg);
                    return;
            }
        }

        private static string Called(Human h)
        {
            return h.Name.Length > 0 ? h.Name : Proto.PlayerLabel(h.Num);
        }

        /// <summary>Tell one of the people something: dependably, unless it is only to time how long the answer takes.</summary>
        private void Say(Peer p, ServerMsg m)
        {
            if (p.Conn.Closed) return;
            writer.Reset();
            m.Write(writer);
            if (m.T == MsgType.Ping) p.Conn.SendOnce(writer.Data, 0, writer.Length, now);
            else p.Conn.SendReliable(writer.Data, 0, writer.Length);
        }

        /// <summary>The server ends a connection, and says why. (Remembered a while, in case the saying is lost.)</summary>
        private void Close(Peer p, string why, string log)
        {
            if (p.Place != null) Say(Called(p.Place.Human) + " " + log);
            transport.Send(p.Conn.Address, reply, Packet.WriteBye(reply, p.Conn.Id, why));
            tombs[p.Conn.Address] = new Tomb { Id = p.Conn.Id, Why = why, Until = now + TombTime };
            Remove(p, false);
        }

        /// <summary>Somebody is no longer connected: out of the list, and out of whatever game they were in.</summary>
        private void Remove(Peer p, bool say)
        {
            if (p.Conn.Closed) return;
            p.Conn.Closed = true;
            peers.Remove(p);
            Peer at;
            if (byAddress.TryGetValue(p.Conn.Address, out at) && at == p) byAddress.Remove(p.Conn.Address);
            Place place = p.Place;
            p.Place = null;
            if (place == null) return;
            if (say) Say(Called(place.Human) + " has left game " + place.Id);
            Lobby.Leave(place);
            if (Lobby.Find(place.Id) == null) Say("Game " + place.Id + " \"" + place.Room.Name + "\" has closed");
        }
    }
}
