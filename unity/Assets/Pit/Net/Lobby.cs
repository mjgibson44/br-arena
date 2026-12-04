// The server's list of games: anyone can make one, give it a name, and be
// its first player; everyone else picks it out of the list and joins it. A
// game is gone from the list the moment the last person leaves it. Like
// Room.cs this knows nothing about sockets, so the tests can use it as it is.
//
// This is the web version's lobby.ts.

using System;
using System.Collections.Generic;
using Pit.Sim;

namespace Pit.Net
{
    /// <summary>Where somebody is: the game, and who they are in it.</summary>
    public sealed class Place
    {
        public int Id;
        public Room Room;
        public Human Human;
    }

    public sealed class Lobby
    {
        /// <summary>The most games one server runs at once.</summary>
        public const int MaxGamesDefault = 20;

        /// <summary>Why somebody could not have what they asked for: said to them as their connection is closed.</summary>
        public const string SayFull = "That game is full. Pick another, or make your own.";
        public const string SayGone = "That game has closed. Pick another, or make your own.";
        public const string SayBad = "This server does not play that.";
        public const string SayTooMany = "There are too many games on this server right now. Join one of them instead.";

        private struct Entry
        {
            public int Id;
            public Room Room;
        }

        /// <summary>Every game, oldest first.</summary>
        private readonly List<Entry> rooms = new List<Entry>();
        private int next = 1;
        private readonly Func<GameMode, Heightfield> terrainFor;
        private readonly Func<uint> seed;
        private readonly Func<double> clock;
        public readonly int MaxGames;

        /// <param name="terrainFor">The ground each kind of game is played on: made once, and shared by every game of that kind.</param>
        /// <param name="maxGames">The most games at once.</param>
        /// <param name="seed">For the tests: the same seed every match.</param>
        /// <param name="clock">For the tests: a clock of their own.</param>
        public Lobby(Func<GameMode, Heightfield> terrainFor, int maxGames = MaxGamesDefault, Func<uint> seed = null, Func<double> clock = null)
        {
            this.terrainFor = terrainFor;
            MaxGames = maxGames;
            this.seed = seed;
            this.clock = clock;
        }

        /// <summary>How many games there are.</summary>
        public int Count
        {
            get { return rooms.Count; }
        }

        /// <summary>The game with this id, or null.</summary>
        public Room Find(int id)
        {
            for (int i = 0; i < rooms.Count; i++) if (rooms[i].Id == id) return rooms[i].Room;
            return null;
        }

        private static int Order(GameInfo g)
        {
            return (g.N >= g.Max ? 2 : 0) + (g.Playing ? 1 : 0);
        }

        /// <summary>Every game, the ones that can be joined first, then those waiting to start, then the oldest.</summary>
        public GameList List()
        {
            var list = new GameList();
            for (int i = 0; i < rooms.Count; i++) list.Games.Add(rooms[i].Room.Info(rooms[i].Id));
            list.Games.Sort((a, b) =>
            {
                int d = Order(a) - Order(b);
                return d != 0 ? d : a.Id - b.Id;
            });
            list.Full = rooms.Count >= MaxGames;
            return list;
        }

        /// <summary>Make a new game and put whoever asked in it as its first player; or say why not (null, and `why`).</summary>
        public Place Host(IPeer peer, ClientMsg msg, out string why)
        {
            why = null;
            if (msg.Mode < 0 || msg.Mode > (int)GameMode.Duos)
            {
                why = SayBad;
                return null;
            }
            var mode = (GameMode)msg.Mode;
            if (rooms.Count >= MaxGames)
            {
                why = SayTooMany;
                return null;
            }
            string name = Proto.CleanName(msg.Name);
            var room = new Room(mode, terrainFor(mode), 0, seed, clock);
            room.Hosted = true;
            room.Fill = msg.Bots;
            // (Nobody called it anything: it is whoever made it's.)
            string game = Proto.CleanGameName(msg.Game);
            room.Name = game.Length > 0 ? game : Proto.CleanGameName((name.Length > 0 ? name : Proto.PlayerLabel(1)) + "'s game");
            int id = next++;
            rooms.Add(new Entry { Id = id, Room = room });
            Human human = room.Join(peer, room.Fill && msg.Hard, name);
            return new Place { Id = id, Room = room, Human = human };
        }

        /// <summary>Put somebody in a game from the list; or say why not (null, and `why`).</summary>
        public Place Join(IPeer peer, ClientMsg msg, out string why)
        {
            why = null;
            Room room = Find(msg.Id);
            if (room == null)
            {
                why = SayGone;
                return null;
            }
            if (room.Full)
            {
                why = SayFull;
                return null;
            }
            Human human = room.Join(peer, false, msg.Name);
            return new Place { Id = msg.Id, Room = room, Human = human };
        }

        /// <summary>
        /// Put a game that was made somewhere else in the list, and say what its id is. (Not
        /// something a player can ask for: for the tests, and for a server with a game of its
        /// own that is always there. A game nobody is in stays until somebody has been and gone.)
        /// </summary>
        public int Open(Room room)
        {
            int id = next++;
            rooms.Add(new Entry { Id = id, Room = room });
            return id;
        }

        /// <summary>Somebody has gone. The last out closes the game.</summary>
        public void Leave(Place place)
        {
            place.Room.Leave(place.Human);
            if (place.Room.Humans.Count > 0) return;
            for (int i = 0; i < rooms.Count; i++)
            {
                if (rooms[i].Id != place.Id || rooms[i].Room != place.Room) continue;
                rooms.RemoveAt(i);
                return;
            }
        }

        /// <summary>One tick of every game. Call this 120 times a second.</summary>
        public void Tick()
        {
            for (int i = 0; i < rooms.Count; i++)
            {
                Room room = rooms[i].Room;
                room.Beat();
                room.Tick();
            }
        }
    }
}
