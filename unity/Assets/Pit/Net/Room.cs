// One online match, and the people in it. This is all of the server that
// knows anything about the game; it knows nothing about sockets (see
// GameServer.cs), which is what lets the tests run a whole match in memory.
//
// It is the web version's room.ts, function for function. What differs is
// what going by UDP asks for: what has happened is kept for each person until
// they have owned up to it, rather than said once and forgotten (see
// Snapshot.cs), and an account of the world is written straight into bytes.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Pit.Sim;

namespace Pit.Net
{
    /// <summary>The other end of somebody's connection.</summary>
    public interface IPeer
    {
        /// <summary>Tell them something. (The message is only good until this returns: whoever wants to keep it copies it.)</summary>
        void Send(ServerMsg msg);

        /// <summary>Give them an account of the world, already written out (see Snapshot.cs). The bytes are only good until this returns.</summary>
        void SendSnapshot(byte[] data, int length);
    }

    public sealed class Human
    {
        internal sealed class Queued
        {
            public uint Seq;
            public readonly UserCmd Cmd = new UserCmd();
            public bool HasView;
            public double View;
        }

        internal struct Told
        {
            public uint Seq;
            public int Tick;
            public GameEvent E;
        }

        /// <summary>Who they are in the world: Player, or the id of a target. Nobody while they wait in the lobby.</summary>
        public int Id = Consts.Nobody;
        /// <summary>Which number player they are: 1 for the first to arrive, and so on.</summary>
        public int Num = 1;
        /// <summary>What they call themselves, if anything.</summary>
        public string Name = "";
        /// <summary>What they were last known to be holding down.</summary>
        public readonly UserCmd Cmd = new UserCmd { Ski = true };
        internal readonly List<Queued> Queue = new List<Queued>();
        internal readonly Stack<Queued> Spare = new Stack<Queued>();
        /// <summary>The number of the last command of theirs that has been acted on.</summary>
        public uint Ack;
        /// <summary>Seconds for word to reach them and come back.</summary>
        public double Rtt;
        /// <summary>What has happened that they have not yet owned up to being told, oldest first, each numbered.</summary>
        internal readonly List<Told> Events = new List<Told>();
        internal uint NextEvent;
        /// <summary>The ping they have yet to answer, and when it was sent.</summary>
        public int PingId;
        public double PingAt;
        /// <summary>Ticks since a command of theirs was last to hand.</summary>
        public int Starved;
        /// <summary>The server tick they were being shown everybody else at, as of their latest command (if they have said).</summary>
        public bool HasView;
        public double View;
        public readonly IPeer Peer;

        public Human(IPeer peer)
        {
            Peer = peer;
        }

        /// <summary>How many commands of theirs are waiting to be acted on.</summary>
        public int Waiting
        {
            get { return Queue.Count; }
        }

        /// <summary>How many things that have happened they have yet to own up to.</summary>
        public int Unsettled
        {
            get { return Events.Count; }
        }

        internal void ClearQueue()
        {
            for (int i = 0; i < Queue.Count; i++) Spare.Push(Queue[i]);
            Queue.Clear();
        }

        /// <summary>What they were holding is let go of: everything but which way they were looking, if that is to be kept.</summary>
        internal void LetGo(bool keepView)
        {
            UserCmd c = Cmd;
            c.Forward = 0;
            c.Right = 0;
            c.Ski = true;
            c.Boost = false;
            c.Attack = false;
            c.Pulse = false;
            c.Burst = false;
            if (!keepView)
            {
                c.Yaw = 0;
                c.Pitch = 0;
            }
        }
    }

    public sealed class Room
    {
        private const int PLAYER = Consts.Player;
        private const int NOBODY = Consts.Nobody;

        /// <summary>Commands waiting to be acted on, per player: more than this and the oldest are let go.</summary>
        public const int MaxQueue = 8;
        /// <summary>Ticks without a command before a player's keys are let go for them: a quarter of a second.</summary>
        private const int StarvedTicks = 30;
        /// <summary>How far from the middle people with no bots among them start, metres.</summary>
        private const double AloneRadius = 150;
        /// <summary>Once there are enough people for a match, how long anyone else has to arrive before it starts, seconds.</summary>
        private const double GatherTime = 8;
        /// <summary>A finished match is followed by another this long after, if nobody asks sooner.</summary>
        private const double RematchAfter = 15;
        /// <summary>
        /// A game from the list: how long the end of a match stays up, seconds. Then a battle
        /// royale's people are back in its lobby, and a deathmatch goes on to the next.
        /// </summary>
        private const double EndAfter = 30;
        /// <summary>
        /// About how many bytes of what has happened go in one account of the world. What does
        /// not fit waits for the next, a thirtieth of a second on: only somebody who has stopped
        /// owning up to anything ever has that much waiting.
        /// </summary>
        private const int EventBudget = 2400;
        /// <summary>And the most that is kept at all for somebody who never owns up to any of it.</summary>
        private const int EventsKept = 8192;

        public readonly List<Human> Humans = new List<Human>();
        public World World;
        public readonly GameMode Mode;
        /// <summary>When the match in progress was decided (on the world's clock), or -1.</summary>
        private double overAt = -1;
        /// <summary>Which match this is (each new one is the next number): commands from an earlier one are not for it.</summary>
        private int matchNo;
        private readonly UserCmd scratch = new UserCmd();
        private readonly Heightfield terrain;
        private readonly int needAsked;
        private readonly Func<uint> seed;
        private readonly Func<double> clock;
        private readonly Tuning tuning = new Tuning();

        /// <summary>
        /// A game somebody made, from the server's list: it has a name, and its first person
        /// (whoever has been in it longest) starts each battle royale when they are ready, rather
        /// than a countdown starting it once there are two. A deathmatch is under way from the
        /// moment it is made, either way.
        /// </summary>
        public bool Hosted;
        /// <summary>What a game from the list is called.</summary>
        public string Name = "";
        /// <summary>Bots make up the numbers. Without them there is nobody in a match but the people.</summary>
        public bool Fill = true;
        /// <summary>The bots are the hard ones.</summary>
        public bool Hard;
        /// <summary>The most people in one match.</summary>
        public int Max = Proto.NetPlayers;
        /// <summary>How long, once there are enough people for a match, anyone else has to arrive before it starts, seconds.</summary>
        public double Gather = GatherTime;
        /// <summary>Judge a player's shots against the world as it was on their screen (see World.View). Off only for testing.</summary>
        public bool Rewind = true;

        /// <summary>When the match being gathered for starts (on the clock), or -1.</summary>
        private double gatherAt = -1;
        private int said = -1;
        private int pings;
        private int beats;
        /// <summary>What a match in progress was made of, for telling anyone who arrives during it.</summary>
        private uint madeSeed;
        private int madeBots;

        // Written into again and again: everybody's part of an account of the world, one person's whole account, and what has happened.
        private readonly ByteWriter shared = new ByteWriter(2048);
        private readonly ByteWriter account = new ByteWriter(4096);
        private readonly ByteWriter happened = new ByteWriter(4096);

        /// <param name="mode">Which kind of game.</param>
        /// <param name="terrain">The ground it is played on.</param>
        /// <param name="needAsked">How many people a match waits for, if not the usual (0: the usual; see `Need`).</param>
        /// <param name="seed">What each match is made from (the tests give the same every time).</param>
        /// <param name="clock">The time, in seconds: for telling how long word takes to reach each player and come back.</param>
        public Room(GameMode mode, Heightfield terrain, int needAsked = 0, Func<uint> seed = null, Func<double> clock = null)
        {
            Mode = mode;
            this.terrain = terrain;
            this.needAsked = needAsked;
            if (seed == null)
            {
                var random = new Random();
                seed = () => (uint)random.Next(0x7fffffff);
            }
            if (clock == null)
            {
                Stopwatch watch = Stopwatch.StartNew();
                clock = () => watch.Elapsed.TotalSeconds;
            }
            this.seed = seed;
            this.clock = clock;
        }

        /// <summary>The number of the match being played (or of the last, if none is).</summary>
        public int MatchNo
        {
            get { return matchNo; }
        }

        /// <summary>The game's name, for telling people as a match starts: only a game from the list has one.</summary>
        private string GameName
        {
            get { return Hosted ? Name : null; }
        }

        /// <summary>
        /// How many people a match waits for. A deathmatch is there for whoever turns up, and so
        /// is a game from the list with bots in it (the one who made it may take on the bots
        /// alone); otherwise two.
        /// </summary>
        public int Need
        {
            get { return needAsked > 0 ? needAsked : DropIn || (Hosted && Fill) ? 1 : 2; }
        }

        /// <summary>Who runs a game from the list: whoever has been in it longest.</summary>
        public Human Host
        {
            get { return Hosted && Humans.Count > 0 ? Humans[0] : null; }
        }

        /// <summary>No room for anyone else.</summary>
        public bool Full
        {
            get { return Humans.Count >= Max; }
        }

        private bool DropIn
        {
            get { return Mode == GameMode.Deathmatch; }
        }

        /// <summary>How many people are in the match being played (the rest are waiting for the next).</summary>
        private int Seated()
        {
            int n = 0;
            for (int i = 0; i < Humans.Count; i++) if (Humans[i].Id != NOBODY) n++;
            return n;
        }

        private bool Taken(int id)
        {
            for (int i = 0; i < Humans.Count; i++) if (Humans[i].Id == id) return true;
            return false;
        }

        private static string Called(Human h)
        {
            return h.Name.Length > 0 ? h.Name : Proto.PlayerLabel(h.Num);
        }

        /// <summary>
        /// Ask everyone to answer, about once a second, and time how long they take: half of that
        /// is how old their news of the world is, and all of it how far ahead their shots are
        /// started. Call this as often as Tick().
        /// </summary>
        public void Beat()
        {
            if (beats++ % 120 != 0) return;
            double now = clock();
            for (int i = 0; i < Humans.Count; i++)
            {
                Human h = Humans[i];
                if (h.Id == NOBODY) continue;
                h.PingId = ++pings;
                h.PingAt = now;
                h.Peer.Send(new ServerMsg(MsgType.Ping) { S = h.PingId });
            }
        }

        /// <summary>`hard`: they would have the bots hard. It is the first into an empty room whose say that is.</summary>
        public Human Join(IPeer peer, bool hard = false, string name = "")
        {
            if (Humans.Count == 0) Hard = hard;
            var h = new Human(peer);
            h.Name = Proto.CleanName(name);
            // (The lowest number nobody has: the first in is Player 1, and a place given up is taken again.)
            for (bool free = false; !free;)
            {
                free = true;
                for (int i = 0; i < Humans.Count; i++)
                {
                    if (Humans[i].Num != h.Num) continue;
                    h.Num++;
                    free = false;
                    break;
                }
            }
            Humans.Add(h);
            if (World != null && DropIn && Sit(h)) return h;
            if (World == null) GatherOrStart();
            Announce();
            return h;
        }

        /// <summary>
        /// Somebody has gone. Their place is a bot's again if there are bots, and otherwise
        /// nobody's; the match goes on for as long as anyone is in it.
        /// </summary>
        public void Leave(Human h)
        {
            int i = Humans.IndexOf(h);
            if (i < 0) return;
            Humans.RemoveAt(i);
            Unseat(h);
            if (World == null)
            {
                if (Humans.Count < Need) gatherAt = -1;
                else GatherOrStart();
                Announce();
            }
        }

        /// <summary>Take somebody out of the match being played: their place is a bot's again, or nobody's.</summary>
        private void Unseat(Human h)
        {
            World w = World;
            if (w == null || h.Id == NOBODY) return;
            w.Lag.Remove(h.Id);
            w.View.Remove(h.Id);
            if (Fill && h.Id != PLAYER) w.SetHuman(h.Id, false);
            else if (DropIn) w.Vacate(h.Id);
            else w.Drop(h.Id);
            h.Id = NOBODY;
            if (Seated() == 0) World = null;
            else TellWho();
        }

        /// <summary>The match is done with: everybody is back in the game's lobby.</summary>
        private void ToLobby()
        {
            World = null;
            overAt = -1;
            for (int i = 0; i < Humans.Count; i++) Humans[i].Id = NOBODY;
            Announce();
        }

        public void Receive(Human h, ClientMsg msg)
        {
            if (msg.T == MsgType.Cmd)
            {
                // (Still on their way from a match that has since been replaced: not for this one.)
                if (msg.Match >= 0 && msg.Match != matchNo) return;
                // What they say they have been told of need not be told again.
                int told = 0;
                while (told < h.Events.Count && h.Events[told].Tick <= msg.EvAck) told++;
                if (told > 0) h.Events.RemoveRange(0, told);
                for (int i = 0; i < msg.Count; i++)
                {
                    if (!msg.Valid[i]) continue;
                    uint seq = msg.Seq[i];
                    if (seq <= h.Ack || (h.Queue.Count > 0 && seq <= h.Queue[h.Queue.Count - 1].Seq)) continue;
                    Human.Queued q = h.Spare.Count > 0 ? h.Spare.Pop() : new Human.Queued();
                    q.Seq = seq;
                    q.Cmd.CopyFrom(msg.Cmds[i]);
                    // (Each was made a tick after the one before, and so was looking at a tick later.)
                    q.HasView = msg.HasView;
                    q.View = msg.View - (msg.Count - 1 - i);
                    h.Queue.Add(q);
                }
                // (Nobody is acting on them, in a lobby: they are not to pile up for ever.)
                while (h.Queue.Count > MaxQueue * 8)
                {
                    h.Spare.Push(h.Queue[0]);
                    h.Queue.RemoveAt(0);
                }
            }
            else if (msg.T == MsgType.Pong)
            {
                // (An answer to the question last asked, and to no other: not one made up, and not the same one twice.)
                if (msg.S == 0 || msg.S != h.PingId) return;
                h.PingId = 0;
                double took = Math.Max(0, clock() - h.PingAt);
                // (Followed loosely: one slow answer is not a slow line.)
                h.Rtt = h.Rtt == 0 ? took : h.Rtt + (took - h.Rtt) * 0.3;
            }
            else if (msg.T == MsgType.Again)
            {
                // (In a game from the list, it is whoever runs it who says when the next starts.)
                if (Hosted && h != Host) return;
                if (World != null && Decided() && Humans.Count >= Need) Start();
            }
            else if (msg.T == MsgType.Begin)
            {
                // (Only whoever runs the game, only from its lobby (or once the match is decided), and only with enough people for a match.)
                if (h == Host && (World == null || Decided()) && Humans.Count >= Need) Start();
            }
            else if (msg.T == MsgType.Lobby)
            {
                // Done looking at how the match went: back to the game's lobby, to wait for the next.
                if (World == null || !Decided() || h.Id == NOBODY) return;
                Unseat(h);
                if (World == null) overAt = -1;
                Announce();
            }
        }

        /// <summary>
        /// Enough people for a match? Then start one: at once, or when anyone else has had a
        /// moment to arrive; or, in a game from the list, when whoever runs it says.
        /// </summary>
        private void GatherOrStart()
        {
            if (Humans.Count < Need) return;
            if (DropIn || (!Hosted && Gather <= 0)) Start();
            else if (!Hosted && gatherAt < 0) gatherAt = clock() + Gather;
        }

        /// <summary>What the server's list says about this game.</summary>
        public GameInfo Info(int id)
        {
            Human first = Humans.Count > 0 ? Humans[0] : null;
            return new GameInfo
            {
                Id = id,
                Name = Name,
                Mode = Mode,
                Bots = Fill,
                Hard = Fill && Hard,
                N = Humans.Count,
                Max = Max,
                Playing = World != null,
                Host = first != null ? Called(first) : "",
            };
        }

        /// <summary>Tell everyone who is not in a match how the wait is going.</summary>
        private void Announce()
        {
            int n = Humans.Count;
            List<string> names = null;
            if (Hosted)
            {
                names = new List<string>(n);
                for (int i = 0; i < n; i++) names.Add(Called(Humans[i]));
            }
            for (int i = 0; i < Humans.Count; i++)
            {
                Human h = Humans[i];
                if (h.Id != NOBODY) continue;
                var msg = new ServerMsg(MsgType.Wait) { Mode = Mode, N = n, Need = Need };
                if (Fill)
                {
                    msg.HasHard = true;
                    msg.Hard = Hard;
                }
                if (Hosted)
                {
                    msg.Game = Name;
                    msg.Max = Max;
                    msg.Names = names;
                    msg.Host = h == Host;
                }
                // (A match that is decided is as good as over: whoever runs the game may start the next.)
                if (World != null && !Decided()) msg.Busy = true;
                else if (gatherAt >= 0) msg.In = (int)Math.Max(0, Math.Ceiling(gatherAt - clock()));
                h.Peer.Send(msg);
            }
        }

        private List<WhoEntry> Who()
        {
            var who = new List<WhoEntry>();
            for (int i = 0; i < Humans.Count; i++)
            {
                Human h = Humans[i];
                if (h.Id != NOBODY) who.Add(new WhoEntry(h.Id, h.Num, h.Name));
            }
            return who;
        }

        private void TellWho()
        {
            List<WhoEntry> who = Who();
            for (int i = 0; i < Humans.Count; i++)
            {
                if (Humans[i].Id != NOBODY) Humans[i].Peer.Send(new ServerMsg(MsgType.Who) { Who = who });
            }
        }

        /// <summary>Put somebody in a seat, with nothing left over from wherever they were before.</summary>
        private static void Seat(Human h, int id)
        {
            h.Id = id;
            h.ClearQueue();
            h.Ack = 0;
            h.Events.Clear();
            h.NextEvent = 0;
            h.HasView = false;
            h.Starved = 0;
            h.LetGo(false);
        }

        private ServerMsg StartMsg(int slot, List<WhoEntry> who)
        {
            return new ServerMsg(MsgType.Start)
            {
                Mode = Mode,
                Seed = madeSeed,
                Bots = madeBots,
                Fill = Fill,
                HasHard = true,
                Hard = Hard,
                Slot = slot,
                Who = who,
                Game = GameName,
                Match = matchNo,
            };
        }

        /// <summary>Deathmatch: someone arriving while it is going on takes an empty seat, or a bot's. False if there is none.</summary>
        private bool Sit(Human h)
        {
            World w = World;
            int id = NOBODY;
            if (!Taken(PLAYER))
            {
                id = PLAYER;
            }
            else
            {
                for (int i = 0; i < w.Targets.Count; i++)
                {
                    Target t = w.Targets[i];
                    if (t.Body == null || Taken(t.Id)) continue;
                    id = t.Id;
                    break;
                }
            }
            if (id == NOBODY) return false;
            w.Occupy(id);
            Seat(h, id);
            List<WhoEntry> who = Who();
            h.Peer.Send(StartMsg(id, who));
            // (Arriving after it is decided: how long is left of the end of it.)
            if (overAt >= 0) TellOver(h);
            for (int i = 0; i < Humans.Count; i++)
            {
                Human x = Humans[i];
                if (x != h && x.Id != NOBODY) x.Peer.Send(new ServerMsg(MsgType.Who) { Who = who });
            }
            return true;
        }

        /// <summary>Build a match and tell everyone what it is made of.</summary>
        private void Start()
        {
            gatherAt = -1;
            int n = Math.Min(Humans.Count, Max);
            // With bots, people take the place of some of them. Without, there is a seat for each person
            // (and in a deathmatch, where people come and go, for as many as there could be).
            // In a team game people are split between as few teams as will hold them (and, with no bots to
            // play, between two at least), turn and turn about.
            int size = Modes.TeamSizeOf(Mode);
            int sides = Modes.TeamGame(Mode) ? Math.Max(Fill ? 1 : 2, (n + size - 1) / size) : 0;
            int bots = Fill ? tuning.RoyaleBots : DropIn ? Max - 1 : sides > 0 ? sides * size - 1 : n - 1;
            uint s = seed();
            var world = new World(Setup.NetMap(Mode, terrain, bots, Fill), s);
            Setup.ApplyTuning(world, tuning);
            world.BotsShoot = true;
            world.BotHard = Hard;
            var skiers = new List<Target>();
            for (int i = 0; i < world.Targets.Count; i++) if (world.Targets[i].Body != null) skiers.Add(world.Targets[i]);
            // The first to arrive is the world's own player. In the solo game the rest are spread evenly
            // round the rim, bots between them; in a team game their teams are.
            bool spread = Mode == GameMode.Royale;
            int teams = world.Teams.Count;
            for (int i = 0; i < n; i++)
            {
                int id;
                if (i == 0) id = PLAYER;
                else if (sides > 0) id = world.Teams[((i % sides) * teams) / sides].Members[i / sides];
                else id = skiers[spread ? (i * (skiers.Count + 1)) / n - 1 : i - 1].Id;
                if (id != PLAYER) world.SetHuman(id);
                Seat(Humans[i], id);
            }
            for (int i = n; i < Humans.Count; i++) Humans[i].Id = NOBODY;
            if (!Fill)
            {
                if (DropIn)
                {
                    for (int i = 0; i < skiers.Count; i++) if (!Taken(skiers[i].Id)) world.Vacate(skiers[i].Id);
                }
                else
                {
                    // Just the people: started within sight of each other round the middle, and not at the
                    // far ends of a pit made for dozens.
                    // (Teams start side by side, each team across the middle from the others; a seat nobody has is out of it.)
                    for (int i = 0; i < skiers.Count; i++) if (!Taken(skiers[i].Id)) world.Drop(skiers[i].Id);
                    for (int i = 0; i < n; i++)
                    {
                        Human h = Humans[i];
                        double a = sides > 0
                            ? ((double)(i % sides) / sides) * Math.PI * 2 + (i / sides - (size - 1) / 2.0) * (16 / AloneRadius)
                            : ((double)i / n) * Math.PI * 2;
                        double x = -Math.Cos(a) * AloneRadius;
                        double z = -Math.Sin(a) * AloneRadius;
                        double y = world.Terrain.Height(x, z);
                        if (h.Id == PLAYER)
                        {
                            PlayerState p = world.Player;
                            p.Origin.Set(x, y, z);
                            p.Velocity.Set(0, 0, 0);
                        }
                        else
                        {
                            Target t = world.Targets[h.Id];
                            GlideBody b = t.Body;
                            b.Origin.Set(x, y, z);
                            b.Velocity.Set(0, 0, 0);
                            t.Pos.Set(x, y + Consts.GlideHover, z);
                        }
                    }
                }
            }
            World = world;
            madeSeed = s;
            madeBots = bots;
            overAt = -1;
            matchNo++;
            List<WhoEntry> who = Who();
            for (int i = 0; i < n; i++) Humans[i].Peer.Send(StartMsg(Humans[i].Id, who));
            Announce();
        }

        /// <summary>Is it over for everyone who is playing: one left standing, or all of them knocked out?</summary>
        private bool Decided()
        {
            World w = World;
            if (w == null) return false;
            if (w.Over) return true;
            if (DropIn) return false;
            for (int i = 0; i < Humans.Count; i++)
            {
                Human h = Humans[i];
                if (h.Id == NOBODY) continue;
                if (h.Id == PLAYER ? w.Player.Alive : !w.Targets[h.Id].Out) return false;
            }
            return true;
        }

        /// <summary>One tick of the match, if there is one. Call this 120 times a second.</summary>
        public void Tick()
        {
            World w = World;
            if (w == null)
            {
                // Gathering: say how long is left each second, and start when it is up.
                if (gatherAt < 0) return;
                int left = (int)Math.Ceiling(gatherAt - clock());
                if (left <= 0)
                {
                    Start();
                }
                else if (left != said)
                {
                    said = left;
                    Announce();
                }
                return;
            }
            UserCmd mine = scratch;
            mine.Forward = 0;
            mine.Right = 0;
            mine.Yaw = 0;
            mine.Pitch = 0;
            mine.Ski = true;
            mine.Boost = false;
            mine.Attack = false;
            mine.Pulse = false;
            mine.Burst = false;
            for (int i = 0; i < Humans.Count; i++)
            {
                Human h = Humans[i];
                if (h.Id == NOBODY) continue;
                // Fallen behind (a stall at their end, then everything at once): let the oldest go.
                while (h.Queue.Count > MaxQueue)
                {
                    h.Spare.Push(h.Queue[0]);
                    h.Queue.RemoveAt(0);
                }
                if (h.Queue.Count > 0)
                {
                    Human.Queued next = h.Queue[0];
                    h.Queue.RemoveAt(0);
                    h.Cmd.CopyFrom(next.Cmd);
                    h.Ack = next.Seq;
                    h.Starved = 0;
                    h.HasView = next.HasView;
                    h.View = next.View;
                    h.Spare.Push(next);
                }
                else if (++h.Starved == StarvedTicks)
                {
                    // Nothing from them for a while (their window is hidden, or their line has dropped):
                    // let go of whatever they were holding, rather than hold it for them.
                    h.LetGo(true);
                }
                w.Lag[h.Id] = h.Rtt;
                // What they were looking at when they pressed: shots are judged against that (see World.View).
                if (Rewind && h.HasView) w.View[h.Id] = h.View;
                else w.View.Remove(h.Id);
                if (h.Id == PLAYER) mine = h.Cmd;
                else w.Targets[h.Id].Cmd = h.Cmd;
            }
            w.Step(mine);

            if (w.Events.Count > 0)
            {
                for (int e = 0; e < w.Events.Count; e++)
                {
                    GameEvent ev = w.Events[e];
                    if (!EventWire.Told(ev.Type)) continue;
                    for (int i = 0; i < Humans.Count; i++)
                    {
                        Human h = Humans[i];
                        if (h.Id == NOBODY) continue;
                        h.Events.Add(new Human.Told { Seq = h.NextEvent++, Tick = w.Tick, E = ev });
                    }
                }
                w.Events.Clear();
            }
            if (w.Tick % Proto.SnapTicks == 0) Report(w);

            if (overAt < 0 && Decided())
            {
                overAt = w.Time;
                for (int i = 0; i < Humans.Count; i++) if (Humans[i].Id != NOBODY) TellOver(Humans[i]);
                Announce();
            }
            if (overAt < 0) return;
            if (!Hosted)
            {
                if (w.Time - overAt > RematchAfter && Humans.Count >= Need) Start();
            }
            else if (w.Time - overAt > EndAfter)
            {
                // A deathmatch goes on with whoever is there; a battle royale waits in its lobby to be started.
                if (DropIn) Start();
                else ToLobby();
            }
        }

        /// <summary>The match is decided: say so, how long the end of it stays up, and whether it is theirs to start the next.</summary>
        private void TellOver(Human h)
        {
            World w = World;
            if (w == null || overAt < 0) return;
            double after = Hosted ? EndAfter : RematchAfter;
            Human host = Host;
            h.Peer.Send(new ServerMsg(MsgType.Over)
            {
                In = (int)Math.Max(0, Math.Ceiling(after - (w.Time - overAt))),
                Next = Hosted && !DropIn ? NextKind.Lobby : NextKind.Match,
                Host = !Hosted || h == host,
                By = host != null ? Called(host) : "",
            });
        }

        /// <summary>Tell everyone how things stand.</summary>
        private void Report(World w)
        {
            shared.Reset();
            Snapshot.WriteWorld(shared, w);
            for (int i = 0; i < Humans.Count; i++)
            {
                Human h = Humans[i];
                if (h.Id == NOBODY) continue;
                account.Reset();
                Snapshot.WriteHead(account, matchNo, w.Tick, h.Ack, h.Rtt);
                Self(account, w, h);
                account.Bytes(shared.Data, 0, shared.Length);
                Happened(account, h, w.Tick);
                h.Peer.SendSnapshot(account.Data, account.Length);
            }
        }

        /// <summary>Somebody's own state, to the last decimal: what their machine carries on from.</summary>
        private static void Self(ByteWriter o, World w, Human h)
        {
            double time = w.Time;
            if (h.Id == PLAYER)
            {
                PlayerState p = w.Player;
                int flags = (p.Overheated ? Proto.SHot : 0) | (p.Alive ? Proto.SIn : 0) | (p.Down ? Proto.SDown : 0);
                Snapshot.WriteSelf(o, p, flags, p.BurstAt - time, p.Heat, p.Health, p.MaxHealth, p.Lives, p.RespawnAt - time, p.DamageUntil - time);
            }
            else
            {
                Target t = w.Targets[h.Id];
                int flags = (t.Overheated ? Proto.SHot : 0) | (t.Out ? 0 : Proto.SIn) | (!t.Alive && !t.Out ? Proto.SDown : 0);
                Snapshot.WriteSelf(o, t.Body, flags, t.BurstAt - time, t.Heat, t.Health, t.MaxHealth, t.Lives, t.RespawnAt - time, t.DamageUntil - time);
            }
        }

        /// <summary>
        /// What has happened that this person has not owned up to being told: all of it, or if
        /// that is a great deal, as many whole ticks' worth as there is room for, oldest first.
        /// </summary>
        private void Happened(ByteWriter o, Human h, int tick)
        {
            List<Human.Told> evs = h.Events;
            if (evs.Count > EventsKept) evs.RemoveRange(0, evs.Count - EventsKept / 2);
            happened.Reset();
            int count = 0;
            int length = 0;
            for (int i = 0; i < evs.Count; i++)
            {
                happened.VarUInt((uint)(tick - evs[i].Tick));
                EventWire.Write(happened, evs[i].E);
                // (Never part of a tick: what a player's machine makes of one thing can depend on the next.)
                if (i + 1 < evs.Count && evs[i + 1].Tick == evs[i].Tick) continue;
                if (happened.Length > EventBudget && count > 0) break;
                count = i + 1;
                length = happened.Length;
            }
            int through = count == evs.Count ? tick : evs[count].Tick - 1;
            o.VarUInt(count > 0 ? evs[0].Seq : h.NextEvent);
            o.VarUInt((uint)(tick - through));
            o.VarUInt((uint)count);
            o.Bytes(happened.Data, 0, length);
        }
    }
}
