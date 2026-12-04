// What the two ends of an online match say to each other.
//
// The server runs the one true simulation. A player's machine sends what
// they are holding down, one `UserCmd` for every tick, numbered; the server
// answers thirty times a second with where everybody is, which numbered
// command of yours it has got to, and what has happened since.
//
// This is the web version's protocol.ts, message for message, with two
// differences that come of going by UDP rather than down a WebSocket. The
// messages are bytes, not JSON (each is laid out beside the code that writes
// it, below). And they go two ways (see Connection.cs): the ones about the
// lobby and the match as a whole dependably; commands and accounts of the
// world once each, thirty or sixty times a second, with what must not be lost
// said again in the next until it is known to have arrived:
//
//   - a `cmd` carries the last several commands, not just the new ones;
//   - what has happened (`Snapshot.Ev`) is in every account of the world until
//     the player's commands say that an account that late has reached them.

using System;
using System.Collections.Generic;
using System.Text;
using Pit.Sim;

namespace Pit.Net
{
    /// <summary>Numbers both ends go by, and the small sums both do.</summary>
    public static class Proto
    {
        /// <summary>The UDP port a server listens on unless told another.</summary>
        public const int DefaultPort = 24642;
        /// <summary>Which version of all this is spoken. Two ends that differ do not talk.</summary>
        public const int Version = 1;

        /// <summary>How far in the past everybody else is drawn, seconds: room to draw them between two accounts.</summary>
        public const double InterpDelay = 0.1;
        /// <summary>Ticks between one account of the world and the next: thirty a second.</summary>
        public const int SnapTicks = 4;
        /// <summary>The most people in one match.</summary>
        public const int NetPlayers = 6;
        /// <summary>The longest a name may be, and a game's name.</summary>
        public const int NameMax = 16;
        public const int GameNameMax = 24;
        /// <summary>The most commands that are any use in one `cmd` (see Room.MaxQueue).</summary>
        public const int MaxCmds = 16;

        /// <summary>Flags in a body as everyone is told of it.</summary>
        public const int EUp = 1;
        public const int EOut = 2;
        public const int ESkiing = 4;
        public const int EBoosting = 8;
        public const int EGround = 16;

        /// <summary>Flags in your own, which is told exactly.</summary>
        public const int SGround = 1;
        public const int SJolted = 2;
        public const int SBounds = 4;
        public const int SHot = 8;
        public const int SIn = 16;
        public const int SDown = 32;

        /// <summary>The games that can be played online, in the order a menu offers them.</summary>
        public static readonly GameMode[] Modes = { GameMode.Deathmatch, GameMode.Royale, GameMode.Duos, GameMode.Teams };

        /// <summary>What to call someone who has not said what they are called: by the order they arrived in.</summary>
        public static string PlayerLabel(int num)
        {
            return "Player " + num;
        }

        /// <summary>To the nearest hundredth: how finely everybody else's whereabouts are told.</summary>
        public static double R2(double x)
        {
            return M.Round(x * 100) / 100;
        }

        /// <summary>
        /// Every machine has itself as the player and everyone else as a target, so for anyone
        /// but the server's own player the two are the other way about: they are a target there,
        /// and its player is where they would be here. This turns one side's name for somebody
        /// into the other's (it is its own reverse). `slot` is who this machine's player is on
        /// the server.
        /// </summary>
        public static int MapId(int id, int slot)
        {
            if (slot == Consts.Player) return id;
            return id == Consts.Player ? slot : id == slot ? Consts.Player : id;
        }

        /// <summary>What JavaScript calls white space: what the web version's cleanName squeezes and trims.</summary>
        private static bool IsSpace(char c)
        {
            return c == ' ' || (c >= '\t' && c <= '\r') || c == ' ' || c == ' ' || (c >= ' ' && c <= ' ') || c == ' ' || c == ' ' || c == ' '
                || c == ' ' || c == '　' || c == '﻿';
        }

        /// <summary>Not text: control characters, the invisible ones that change which way text runs, and the two that begin and end a tag.</summary>
        private static bool IsJunk(char c)
        {
            return c <= '\u001f' || (c >= '\u007f' && c <= '\u009f') || (c >= '​' && c <= '‏') || (c >= ' ' && c <= ' ') || (c >= '⁦' && c <= '⁩') || c == '<' || c == '>';
        }

        /// <summary>A name as it may be shown to other people: one line, no longer than `max`, and nothing that is not text.</summary>
        public static string CleanName(string name, int max = NameMax)
        {
            if (string.IsNullOrEmpty(name)) return "";
            var sb = new StringBuilder(name.Length);
            bool gap = false;
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (IsJunk(c) || IsSpace(c))
                {
                    gap = true;
                    continue;
                }
                // (A run of spaces is one space, and there is none at the start.)
                if (gap && sb.Length > 0) sb.Append(' ');
                gap = false;
                sb.Append(c);
            }
            if (sb.Length > max)
            {
                sb.Length = max;
                // (Not half of a character that takes two.)
                if (char.IsHighSurrogate(sb[sb.Length - 1])) sb.Length--;
                while (sb.Length > 0 && sb[sb.Length - 1] == ' ') sb.Length--;
            }
            return sb.ToString();
        }

        /// <summary>A game's name as it may be shown in the list: the same rules as a player's, a little longer.</summary>
        public static string CleanGameName(string name)
        {
            return CleanName(name, GameNameMax);
        }
    }

    public enum MsgType
    {
        None = 0,

        // --- from a player ---
        /// <summary>
        /// Make a game of your own, called `Game`, and be its first player: it is in the list for
        /// anyone to join until the last person leaves it. `Bots` false: just the people, with no
        /// bots to make up the numbers. `Hard`: the bots are the hard ones.
        /// </summary>
        Host = 1,
        /// <summary>Join a game from the list, by its `Id`.</summary>
        Join = 2,
        /// <summary>Whoever runs a game, in its lobby: start the match now, with everyone who is here.</summary>
        Begin = 3,
        /// <summary>The last several commands, oldest first; `View`, `Match` and `EvAck` with them (see ClientMsg).</summary>
        Cmd = 4,
        Pong = 5,
        /// <summary>Once a match is decided: another, please.</summary>
        Again = 6,
        /// <summary>Once a match is decided: out of it, and back to the game's lobby to wait for the next.</summary>
        Lobby = 7,

        // --- from the server ---
        /// <summary>
        /// Not in a match yet. `N` people are here and `Need` are needed; `In`, once there are
        /// enough, is the seconds until it starts (-1: no countdown); `Busy`, that one is being
        /// played and you are in the next. In a game from the list: `Game` is its name, `Max` the
        /// most it takes, `Names` what everyone in it calls themselves (first, whoever runs it),
        /// and `Host` that you are the one who starts it.
        /// </summary>
        Wait = 16,
        /// <summary>
        /// A match is starting: everything needed to build the same one. `Slot` is who you are on
        /// the server (Player, or the id of a target), and `Who` all the people. `Fill`: bots make
        /// up the numbers (and `Bots` is how many skiers there are). `Match`: which match this is.
        /// </summary>
        Start = 17,
        /// <summary>
        /// The match is decided. In `In` seconds comes `Next`: everybody back in the lobby, or
        /// the next match. `Host`: whether starting another sooner is yours to do; `By`, whose it is.
        /// </summary>
        Over = 18,
        /// <summary>Somebody has come or gone: all the people, as in Start.</summary>
        Who = 19,
        /// <summary>An account of the world: see Snapshot.cs.</summary>
        Snap = 20,
        Ping = 21,
        /// <summary>The other player has left.</summary>
        Gone = 22,
    }

    /// <summary>One of the people in a match: who they are on the server, which number player, and what they call themselves ("" if nothing).</summary>
    public struct WhoEntry
    {
        public int Id;
        public int Num;
        public string Name;

        public WhoEntry(int id, int num, string name)
        {
            Id = id;
            Num = num;
            Name = name ?? "";
        }
    }

    /// <summary>What comes after the end of a match in a game from the list.</summary>
    public enum NextKind
    {
        Lobby,
        Match,
    }

    /// <summary>One game in the server browser.</summary>
    public sealed class GameInfo
    {
        public int Id;
        public string Name = "";
        public GameMode Mode;
        /// <summary>Bots make up the numbers; and whether they are the hard ones.</summary>
        public bool Bots;
        public bool Hard;
        /// <summary>People in it, and the most it takes.</summary>
        public int N;
        public int Max;
        /// <summary>A match is being played (a battle royale's newcomers wait for the next).</summary>
        public bool Playing;
        /// <summary>What whoever is running it calls themselves.</summary>
        public string Host = "";

        public void Write(ByteWriter w)
        {
            w.VarUInt((uint)Id);
            w.Str(Name);
            w.U8((int)Mode);
            w.U8((Bots ? 1 : 0) | (Hard ? 2 : 0) | (Playing ? 4 : 0));
            w.U8(N);
            w.U8(Max);
            w.Str(Host);
        }

        public static GameInfo Read(ref ByteReader r)
        {
            var g = new GameInfo();
            g.Id = r.Count(int.MaxValue);
            g.Name = r.Str(Proto.GameNameMax * 4);
            int mode = r.U8();
            if (mode > (int)GameMode.Duos) r.Bad = true;
            g.Mode = (GameMode)mode;
            int flags = r.U8();
            g.Bots = (flags & 1) != 0;
            g.Hard = (flags & 2) != 0;
            g.Playing = (flags & 4) != 0;
            g.N = r.U8();
            g.Max = r.U8();
            g.Host = r.Str(Proto.NameMax * 4);
            return g;
        }
    }

    /// <summary>What the list says.</summary>
    public sealed class GameList
    {
        public readonly List<GameInfo> Games = new List<GameInfo>();
        /// <summary>No room for another game on this server.</summary>
        public bool Full;
    }

    /// <summary>
    /// Something a player's machine says to the server. One class for all of them; which fields
    /// mean anything depends on `T` (see MsgType).
    /// </summary>
    public sealed class ClientMsg
    {
        private const int BSki = 1;
        private const int BBoost = 2;
        private const int BAttack = 4;
        private const int BPulse = 8;
        private const int BBurst = 16;

        public MsgType T;

        // --- Host, Join ---
        public string Game = "";
        /// <summary>Which kind of game, as a GameMode's number. (A number, so that one the server has never heard of can be said, and turned down.)</summary>
        public int Mode;
        public bool Bots = true;
        public bool Hard;
        public string Name = "";
        public int Id;

        // --- Cmd ---
        /// <summary>How many commands, and each one's number and what it is. Numbered one after another: `Seq[i + 1]` is `Seq[i] + 1`.</summary>
        public int Count;
        public readonly uint[] Seq = new uint[Proto.MaxCmds];
        public readonly UserCmd[] Cmds = new UserCmd[Proto.MaxCmds];
        /// <summary>False for one that was not a command at all (a number in it was no number): to be passed over.</summary>
        public readonly bool[] Valid = new bool[Proto.MaxCmds];
        /// <summary>The server tick at which this player is being shown everybody else, as of the last of these commands (if `HasView`).</summary>
        public bool HasView;
        public double View;
        /// <summary>Which match they are for (as Start numbered it); commands for another are dropped. -1: not said.</summary>
        public int Match = -1;
        /// <summary>The player has been told of everything that happened up to and including this tick: it need not be said again.</summary>
        public int EvAck;

        // --- Pong ---
        public int S;

        public ClientMsg()
        {
            for (int i = 0; i < Cmds.Length; i++) Cmds[i] = new UserCmd();
        }

        // host:  u8 1, text game, u8 mode, u8 (1 bots, 2 hard), text name
        // join:  u8 2, id, text name
        // begin: u8 3      again: u8 6      lobby: u8 7
        // pong:  u8 5, s
        // cmd:   u8 4, m, u8 (1 view follows), [view in tenths of a tick, signed], evAck, u8 count, first seq,
        //        then for each: u8 buttons, u8 how (1 same yaw as the one before, 2 same pitch; then two bits each for
        //        forward and right: 0 none, 1 full ahead, 2 full back, 3 a number follows), [forward f64], [right f64],
        //        [yaw f64], [pitch f64]
        public void Write(ByteWriter w)
        {
            w.U8((int)T);
            switch (T)
            {
                case MsgType.Host:
                    w.Str(Game);
                    w.U8(Mode);
                    w.U8((Bots ? 1 : 0) | (Hard ? 2 : 0));
                    w.Str(Name);
                    break;
                case MsgType.Join:
                    w.VarInt(Id);
                    w.Str(Name);
                    break;
                case MsgType.Pong:
                    w.VarUInt((uint)S);
                    break;
                case MsgType.Cmd:
                    w.VarUInt((uint)Math.Max(0, Match));
                    w.U8(HasView ? 1 : 0);
                    if (HasView) w.VarInt((long)M.Round(View * 10));
                    w.VarUInt((uint)Math.Max(0, EvAck));
                    w.U8(Count);
                    w.VarUInt(Count > 0 ? Seq[0] : 0);
                    for (int i = 0; i < Count; i++) WriteCmd(w, Cmds[i], i > 0 ? Cmds[i - 1] : null);
                    break;
            }
        }

        private static int Axis(double v)
        {
            return v == 0 ? 0 : v == 1 ? 1 : v == -1 ? 2 : 3;
        }

        public static void WriteCmd(ByteWriter w, UserCmd c, UserCmd before)
        {
            w.U8((c.Ski ? BSki : 0) | (c.Boost ? BBoost : 0) | (c.Attack ? BAttack : 0) | (c.Pulse ? BPulse : 0) | (c.Burst ? BBurst : 0));
            // (Exactly what was held, to the last bit: the server has to act on the very same numbers this machine did.)
            bool sameYaw = before != null && BitConverter.DoubleToInt64Bits(before.Yaw) == BitConverter.DoubleToInt64Bits(c.Yaw);
            bool samePitch = before != null && BitConverter.DoubleToInt64Bits(before.Pitch) == BitConverter.DoubleToInt64Bits(c.Pitch);
            int f = Axis(c.Forward);
            int r = Axis(c.Right);
            w.U8((sameYaw ? 1 : 0) | (samePitch ? 2 : 0) | (f << 2) | (r << 4));
            if (f == 3) w.F64(c.Forward);
            if (r == 3) w.F64(c.Right);
            if (!sameYaw) w.F64(c.Yaw);
            if (!samePitch) w.F64(c.Pitch);
        }

        private static bool Finite(double v)
        {
            return !double.IsNaN(v) && !double.IsInfinity(v);
        }

        /// <summary>
        /// Read what a player's machine sent into this, trusting nothing about it. False if it
        /// was no message at all. (Of more commands than are any use, the last are kept.)
        /// </summary>
        public bool Read(byte[] data, int offset, int length)
        {
            var r = new ByteReader(data, offset, length);
            T = (MsgType)r.U8();
            switch (T)
            {
                case MsgType.Host:
                {
                    Game = r.Str(1024);
                    Mode = r.U8();
                    int flags = r.U8();
                    Bots = (flags & 1) != 0;
                    Hard = (flags & 2) != 0;
                    Name = r.Str(1024);
                    break;
                }
                case MsgType.Join:
                    Id = r.Int();
                    Name = r.Str(1024);
                    break;
                case MsgType.Begin:
                case MsgType.Again:
                case MsgType.Lobby:
                    break;
                case MsgType.Pong:
                    S = r.Count(int.MaxValue);
                    break;
                case MsgType.Cmd:
                {
                    Match = r.Count(int.MaxValue);
                    HasView = r.U8() != 0;
                    View = HasView ? r.VarInt() / 10.0 : 0;
                    EvAck = r.Count(int.MaxValue);
                    int count = r.U8();
                    ulong first = r.VarUInt();
                    if (r.Bad || first + (ulong)count > uint.MaxValue) return false;
                    int skip = Math.Max(0, count - Proto.MaxCmds);
                    Count = count - skip;
                    double yaw = 0;
                    double pitch = 0;
                    for (int i = 0; i < count; i++)
                    {
                        // (Read into the first place while passing over the ones there is no use for.)
                        int at = Math.Max(0, i - skip);
                        UserCmd c = Cmds[at];
                        int bits = r.U8();
                        int how = r.U8();
                        int f = (how >> 2) & 3;
                        int rt = (how >> 4) & 3;
                        double forward = f == 3 ? r.F64() : f == 1 ? 1 : f == 2 ? -1 : 0;
                        double right = rt == 3 ? r.F64() : rt == 1 ? 1 : rt == 2 ? -1 : 0;
                        if ((how & 1) == 0) yaw = r.F64();
                        if ((how & 2) == 0) pitch = r.F64();
                        if (r.Bad) return false;
                        Seq[at] = (uint)(first + (ulong)i);
                        Valid[at] = Finite(forward) && Finite(right) && Finite(yaw) && Finite(pitch);
                        c.Forward = Math.Max(-1, Math.Min(1, forward));
                        c.Right = Math.Max(-1, Math.Min(1, right));
                        c.Ski = (bits & BSki) != 0;
                        c.Boost = (bits & BBoost) != 0;
                        c.Attack = (bits & BAttack) != 0;
                        c.Pulse = (bits & BPulse) != 0;
                        c.Burst = (bits & BBurst) != 0;
                        c.Yaw = yaw;
                        c.Pitch = Math.Max(-1.6, Math.Min(1.6, pitch));
                    }
                    break;
                }
                default:
                    return false;
            }
            return !r.Bad;
        }
    }

    /// <summary>
    /// Something the server says to a player's machine, other than an account of the world
    /// (which is a Snapshot). One class for all of them; which fields mean anything depends on
    /// `T` (see MsgType).
    /// </summary>
    public sealed class ServerMsg
    {
        public MsgType T;

        // --- Wait ---
        public GameMode Mode;
        public int N;
        public int Need;
        /// <summary>Seconds until the match starts, or -1 if nothing is counting down.</summary>
        public int In = -1;
        public bool Busy;
        /// <summary>Wait: only said (`HasHard`) of a game with bots in it. Start: always.</summary>
        public bool HasHard;
        public bool Hard;
        /// <summary>The name of a game from the list; null if it is not one.</summary>
        public string Game;
        public int Max;
        public List<string> Names;
        public bool Host;

        // --- Start ---
        public uint Seed;
        public int Bots;
        public bool Fill;
        public int Slot;
        public List<WhoEntry> Who;
        /// <summary>Which match this is: each new one in a game is the next number.</summary>
        public int Match;

        // --- Over (with In and Host) ---
        public NextKind Next;
        public string By = "";

        // --- Ping ---
        public int S;

        public ServerMsg()
        {
        }

        public ServerMsg(MsgType t)
        {
            T = t;
        }

        private static void WriteWho(ByteWriter w, List<WhoEntry> who)
        {
            int n = who == null ? 0 : who.Count;
            w.U8(n);
            for (int i = 0; i < n; i++)
            {
                w.VarInt(who[i].Id);
                w.VarUInt((uint)who[i].Num);
                w.Str(who[i].Name);
            }
        }

        private static List<WhoEntry> ReadWho(ref ByteReader r)
        {
            int n = r.U8();
            var who = new List<WhoEntry>(n);
            for (int i = 0; i < n && !r.Bad; i++)
            {
                int id = r.Int();
                int num = r.Count(int.MaxValue);
                who.Add(new WhoEntry(id, num, r.Str(Proto.NameMax * 4)));
            }
            return who;
        }

        // wait:  u8 16, u8 mode, u8 n, u8 need, in (signed), u8 (1 busy, 2 hard is said, 4 hard, 8 a game from the list, 16 host),
        //        [text game, u8 max, u8 how many names, text each]
        // start: u8 17, u8 mode, u32 seed, bots, u8 (1 fill, 2 hard, 4 a game from the list), slot (signed), who, m, [text game]
        // over:  u8 18, in, u8 next, u8 host, text by
        // who:   u8 19, who            (who: u8 how many, then for each: id (signed), num, text name)
        // ping:  u8 21, s
        // gone:  u8 22
        public void Write(ByteWriter w)
        {
            w.U8((int)T);
            switch (T)
            {
                case MsgType.Wait:
                    w.U8((int)Mode);
                    w.U8(N);
                    w.U8(Need);
                    w.VarInt(In);
                    w.U8((Busy ? 1 : 0) | (HasHard ? 2 : 0) | (Hard ? 4 : 0) | (Game != null ? 8 : 0) | (Host ? 16 : 0));
                    if (Game != null)
                    {
                        w.Str(Game);
                        w.U8(Max);
                        int n = Names == null ? 0 : Names.Count;
                        w.U8(n);
                        for (int i = 0; i < n; i++) w.Str(Names[i]);
                    }
                    break;
                case MsgType.Start:
                    w.U8((int)Mode);
                    w.U32(Seed);
                    w.VarUInt((uint)Bots);
                    w.U8((Fill ? 1 : 0) | (Hard ? 2 : 0) | (Game != null ? 4 : 0));
                    w.VarInt(Slot);
                    WriteWho(w, Who);
                    w.VarUInt((uint)Match);
                    if (Game != null) w.Str(Game);
                    break;
                case MsgType.Over:
                    w.VarUInt((uint)Math.Max(0, In));
                    w.U8((int)Next);
                    w.Bool(Host);
                    w.Str(By);
                    break;
                case MsgType.Who:
                    WriteWho(w, Who);
                    break;
                case MsgType.Ping:
                    w.VarUInt((uint)S);
                    break;
            }
        }

        /// <summary>What the server sent, or null if it made no sense.</summary>
        public static ServerMsg Read(byte[] data, int offset, int length)
        {
            var r = new ByteReader(data, offset, length);
            var m = new ServerMsg((MsgType)r.U8());
            switch (m.T)
            {
                case MsgType.Wait:
                {
                    int mode = r.U8();
                    if (mode > (int)GameMode.Duos) return null;
                    m.Mode = (GameMode)mode;
                    m.N = r.U8();
                    m.Need = r.U8();
                    m.In = r.Int();
                    int flags = r.U8();
                    m.Busy = (flags & 1) != 0;
                    m.HasHard = (flags & 2) != 0;
                    m.Hard = (flags & 4) != 0;
                    m.Host = (flags & 16) != 0;
                    if ((flags & 8) != 0)
                    {
                        m.Game = r.Str(Proto.GameNameMax * 4);
                        m.Max = r.U8();
                        int n = r.U8();
                        m.Names = new List<string>(n);
                        for (int i = 0; i < n && !r.Bad; i++) m.Names.Add(r.Str(Proto.NameMax * 4 + 16));
                    }
                    break;
                }
                case MsgType.Start:
                {
                    int mode = r.U8();
                    if (mode > (int)GameMode.Duos) return null;
                    m.Mode = (GameMode)mode;
                    m.Seed = r.U32();
                    m.Bots = r.Count(4096);
                    int flags = r.U8();
                    m.Fill = (flags & 1) != 0;
                    m.Hard = (flags & 2) != 0;
                    m.HasHard = true;
                    m.Slot = r.Int();
                    m.Who = ReadWho(ref r);
                    m.Match = r.Count(int.MaxValue);
                    if ((flags & 4) != 0) m.Game = r.Str(Proto.GameNameMax * 4);
                    break;
                }
                case MsgType.Over:
                    m.In = r.Count(int.MaxValue);
                    m.Next = r.U8() == 0 ? NextKind.Lobby : NextKind.Match;
                    m.Host = r.Bool();
                    m.By = r.Str(Proto.NameMax * 4 + 16);
                    break;
                case MsgType.Who:
                    m.Who = ReadWho(ref r);
                    break;
                case MsgType.Ping:
                    m.S = r.Count(int.MaxValue);
                    break;
                case MsgType.Gone:
                    break;
                default:
                    return null;
            }
            return r.Bad ? null : m;
        }
    }

    /// <summary>
    /// What has happened, written down and read back. Where things were is said as ordinary
    /// floats, not doubles: it is only ever looked at (a flash here, a shot leaving there), and
    /// it is said again in every account of the world until it is known to have arrived.
    /// Nobody is told of a landing or a burst: a player's own are known on their machine before
    /// the server says, and nobody else's are shown.
    /// </summary>
    public static class EventWire
    {
        /// <summary>Is this one of the things players are told of?</summary>
        public static bool Told(EventType type)
        {
            return type != EventType.Land && type != EventType.Burst;
        }

        private static void Vec(ByteWriter w, Vec3 v)
        {
            if (v == null)
            {
                w.F32(0);
                w.F32(0);
                w.F32(0);
                return;
            }
            w.F32(v.X);
            w.F32(v.Y);
            w.F32(v.Z);
        }

        private static void Vec(ref ByteReader r, ref Vec3 v)
        {
            if (v == null) v = new Vec3();
            v.X = r.F32();
            v.Y = r.F32();
            v.Z = r.F32();
        }

        public static void Write(ByteWriter w, GameEvent e)
        {
            w.U8((int)e.Type);
            switch (e.Type)
            {
                case EventType.Fire:
                    w.U8(e.Weapon);
                    w.VarUInt((uint)e.ProjId);
                    w.VarInt(e.Owner);
                    Vec(w, e.Pos);
                    Vec(w, e.Dir);
                    Vec(w, e.Vel);
                    // (How far along it was started: always a whole number of ticks.)
                    w.U8((int)M.Round(e.Lead / Consts.TickDt));
                    break;
                case EventType.Impact:
                    w.U8(e.Weapon);
                    w.VarUInt((uint)e.ProjId);
                    w.VarInt(e.Owner);
                    Vec(w, e.Pos);
                    Vec(w, e.Normal);
                    w.Bool(e.Direct);
                    break;
                case EventType.ProjectileExpired:
                    w.VarUInt((uint)e.ProjId);
                    break;
                case EventType.Hit:
                    w.U8(e.Weapon);
                    w.VarInt(e.TargetId);
                    w.VarInt(e.Attacker);
                    w.VarInt((long)e.Damage);
                    Vec(w, e.Pos);
                    w.U8((e.Killed ? 1 : 0) | (e.Splash ? 2 : 0));
                    break;
                case EventType.TargetSpawn:
                    w.VarInt(e.TargetId);
                    break;
                case EventType.PlayerDamage:
                    w.VarInt((long)e.Damage);
                    w.VarInt(e.Attacker);
                    w.U8(e.Weapon);
                    Vec(w, e.From);
                    break;
                case EventType.PlayerDeath:
                    w.VarInt(e.Attacker);
                    w.U8((e.Fell ? 1 : 0) | (e.Eliminated ? 2 : 0));
                    break;
                case EventType.Respawn:
                    w.F32(e.Yaw);
                    break;
                case EventType.Kill:
                    w.VarInt(e.Killer);
                    w.VarInt(e.Victim);
                    w.VarInt(e.Weapon);
                    w.U8((e.Fell ? 1 : 0) | (e.Eliminated ? 2 : 0));
                    break;
                case EventType.Drop:
                    w.VarUInt((uint)e.DropHealth);
                    w.VarUInt((uint)e.DropDamage);
                    break;
                case EventType.Pickup:
                    w.U8((int)e.Kind);
                    w.VarInt(e.Who);
                    Vec(w, e.Pos);
                    break;
                case EventType.TeamDown:
                    w.VarInt(e.Team);
                    w.VarInt(e.By);
                    w.U8((e.Fell ? 1 : 0) | (e.Eliminated ? 2 : 0));
                    break;
                case EventType.HumanOver:
                    w.VarInt(e.Id);
                    w.Bool(e.Won);
                    w.VarUInt((uint)e.Place);
                    w.VarUInt((uint)e.Of);
                    break;
                case EventType.LifeCap:
                    w.VarUInt((uint)e.Cap);
                    break;
                case EventType.RoyaleOver:
                    w.Bool(e.Won);
                    w.VarUInt((uint)e.Place);
                    w.VarUInt((uint)e.Of);
                    break;
                // (Zone: that it has happened is all there is to say.)
            }
        }

        private static int Weapon(ref ByteReader r)
        {
            int weapon = r.U8();
            if (weapon >= Consts.WeaponCount) r.Bad = true;
            return r.Bad ? 0 : weapon;
        }

        /// <summary>Read one into `e`, which is used again and again: only the fields its type has are set.</summary>
        public static void Read(ref ByteReader r, GameEvent e)
        {
            int type = r.U8();
            if (type > (int)EventType.RoyaleOver)
            {
                r.Bad = true;
                return;
            }
            e.Type = (EventType)type;
            switch (e.Type)
            {
                case EventType.Fire:
                    e.Weapon = Weapon(ref r);
                    e.ProjId = r.Count(int.MaxValue);
                    e.Owner = r.Int();
                    Vec(ref r, ref e.Pos);
                    Vec(ref r, ref e.Dir);
                    Vec(ref r, ref e.Vel);
                    e.Lead = r.U8() * Consts.TickDt;
                    break;
                case EventType.Impact:
                    e.Weapon = Weapon(ref r);
                    e.ProjId = r.Count(int.MaxValue);
                    e.Owner = r.Int();
                    Vec(ref r, ref e.Pos);
                    Vec(ref r, ref e.Normal);
                    e.Direct = r.Bool();
                    break;
                case EventType.ProjectileExpired:
                    e.ProjId = r.Count(int.MaxValue);
                    break;
                case EventType.Hit:
                {
                    e.Weapon = Weapon(ref r);
                    e.TargetId = r.Int();
                    e.Attacker = r.Int();
                    e.Damage = r.VarInt();
                    Vec(ref r, ref e.Pos);
                    int flags = r.U8();
                    e.Killed = (flags & 1) != 0;
                    e.Splash = (flags & 2) != 0;
                    break;
                }
                case EventType.TargetSpawn:
                    e.TargetId = r.Int();
                    break;
                case EventType.PlayerDamage:
                    e.Damage = r.VarInt();
                    e.Attacker = r.Int();
                    e.Weapon = Weapon(ref r);
                    Vec(ref r, ref e.From);
                    break;
                case EventType.PlayerDeath:
                {
                    e.Attacker = r.Int();
                    int flags = r.U8();
                    e.Fell = (flags & 1) != 0;
                    e.Eliminated = (flags & 2) != 0;
                    break;
                }
                case EventType.Respawn:
                    e.Yaw = r.F32();
                    break;
                case EventType.Kill:
                {
                    e.Killer = r.Int();
                    e.Victim = r.Int();
                    e.Weapon = r.Int();
                    if (e.Weapon < -1 || e.Weapon >= Consts.WeaponCount) r.Bad = true;
                    int flags = r.U8();
                    e.Fell = (flags & 1) != 0;
                    e.Eliminated = (flags & 2) != 0;
                    break;
                }
                case EventType.Drop:
                    e.DropHealth = r.Count(int.MaxValue);
                    e.DropDamage = r.Count(int.MaxValue);
                    break;
                case EventType.Pickup:
                    e.Kind = r.U8() == 0 ? PickupKind.Health : PickupKind.Damage;
                    e.Who = r.Int();
                    Vec(ref r, ref e.Pos);
                    break;
                case EventType.TeamDown:
                {
                    e.Team = r.Int();
                    e.By = r.Int();
                    int flags = r.U8();
                    e.Fell = (flags & 1) != 0;
                    e.Eliminated = (flags & 2) != 0;
                    break;
                }
                case EventType.HumanOver:
                    e.Id = r.Int();
                    e.Won = r.Bool();
                    e.Place = r.Count(int.MaxValue);
                    e.Of = r.Count(int.MaxValue);
                    break;
                case EventType.LifeCap:
                    e.Cap = r.Count(int.MaxValue);
                    break;
                case EventType.RoyaleOver:
                    e.Won = r.Bool();
                    e.Place = r.Count(int.MaxValue);
                    e.Of = r.Count(int.MaxValue);
                    break;
            }
        }
    }
}
