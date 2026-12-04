// Ties everything together: runs the simulation at a fixed tick rate, turns its events into sights
// and sounds, and works out an interpolated view of it for every frame the display shows.
//
// Nothing here knows about Unity. Whatever owns the window calls Frame() once a display frame and
// then draws what it finds here: the camera, the effects, the pools of light, the ground of the
// match on screen. Playing online is in GameOnline.cs.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using Pit.Audio;
using Pit.Sim;

namespace Pit.App
{
    public enum GameState
    {
        Loading,
        Menu,
        Playing,
    }

    public sealed partial class Game
    {
        private const int MaxTicksPerFrame = 16;

        /// <summary>Sand kicked up by skiing glows this colour; boosters burn this one.</summary>
        private static readonly Rgb3 Spray = new Rgb3(1.0, 0.8, 0.55);
        private static readonly Rgb3 Exhaust = new Rgb3(0.55, 0.88, 1.0);

        /// <summary>What to call a colour, by its hue in degrees: each name covers hues up to the number beside it.</summary>
        private static readonly double[] HueUpTo = { 95, 150, 195, 225, 260, 290, 325, 361 };
        private static readonly string[] HueNames = { "lime", "green", "teal", "sky", "blue", "violet", "pink", "red" };

        public readonly GameSettings Settings;
        public readonly GameInput Input;
        public readonly Sfx Sfx;
        public readonly HudModel Hud = new HudModel();
        public readonly MenuModel Menu;
        /// <summary>The match in progress. A new one replaces it. Null until the arena is built.</summary>
        public World World { get; private set; }

        // What there is to draw, for whatever draws it.
        public readonly Effects Effects = new Effects();
        public readonly Dust Air = new Dust();
        public readonly Camera Camera = new Camera();
        public BotViews Bots { get; private set; }
        /// <summary>For trying a crowd: how many bots a battle royale has, in place of the usual number.</summary>
        public int? CrowdBots;
        /// <summary>
        /// For looking at a map: the picture is taken from here instead of from where you are. Where
        /// in x and in z, how far above what is under it, and the way it looks (yaw and pitch, degrees).
        /// </summary>
        public double[] ViewFrom;
        /// <summary>For a picture down a Sniper's scope: hold it at this step (see GameInput.ZoomSteps) whenever there is a scope to hold.</summary>
        public int ZoomHeld;
        /// <summary>The ground of the match on screen. Null until the arena is built.</summary>
        public GroundData Ground { get; private set; }
        /// <summary>Seconds of play, for what moves by itself on screen.</summary>
        public double PlayTime { get; private set; }

        private readonly ProjectileViews projectiles = new ProjectileViews();
        /// <summary>The natural logarithm of how many times the view is magnified just now: see UpdateView.</summary>
        private double zoomNow;
        /// <summary>The deathmatch map, and the bigger bowl the team games are played on.</summary>
        private MapData baseMap;
        private MapData teamsMap;
        private GroundData baseGround;
        private GroundData teamsGround;
        // The two grounds of capture the flag and domination, each made the first time it is wanted.
        private MapData ctfMap;
        private MapData dominationMap;
        private GroundData ctfGround;
        private GroundData dominationGround;

        /// <summary>Everyone's own colour, by who they are (Player or a bot's id): what their shots are drawn in.</summary>
        private readonly Dictionary<int, Rgb3> colors = new Dictionary<int, Rgb3>();
        /// <summary>Team games: each other team's hue, in degrees, for naming it.</summary>
        private readonly Dictionary<int, double> hues = new Dictionary<int, double>();
        /// <summary>Online: what to call the people among the bots, by who they are here.</summary>
        private readonly Dictionary<int, string> people = new Dictionary<int, string>();
        private readonly Random random = new Random();

        /// <summary>Play was asked for by way of "New match": start over rather than carry on.</summary>
        private bool wantNewMatch;
        public GameState State { get; private set; }
        /// <summary>Until the first Play, the arena runs in the background behind the menu.</summary>
        private bool attract = true;

        /// <summary>When set, every battle royale is this one, rather than a new one each time. Used by automated checks.</summary>
        public uint? MatchSeed;
        /// <summary>When set, this decides what the player does instead of the player. Used by automated checks.</summary>
        public Action<Game, UserCmd> Autopilot;
        /// <summary>Told when play starts and stops, so that whatever owns the window can take the mouse and give it back.</summary>
        public Action<bool> OnPlayingChanged;
        /// <summary>Somewhere to say what is going on, for whoever is looking at the log.</summary>
        public Action<string> Log;

        private readonly UserCmd cmd = new UserCmd();
        private double acc;
        private double last = -1;
        private int nextSpawn = 1;
        private double idleTime;
        private bool redrawWanted = true;
        /// <summary>Chooses the resolution that keeps the frame rate up, from the frame rate measured here.</summary>
        private readonly AutoScale auto = new AutoScale();
        private double rateTime;
        private int rateFrames;
        /// <summary>View yaw of the spawn point last used.</summary>
        private double spawnYaw;
        /// <summary>A class asked for while up (which costs a life, so it has to be asked for twice), and when.</summary>
        private int classAsked = -1;
        private double classAskedAt = -100;
        /// <summary>The player is going down by their own choice: they are changing class.</summary>
        private bool classDeath;
        private double sprayDebt;
        private bool warnedBounds;
        /// <summary>The size of the view, in the HUD's own units.</summary>
        private double viewWidth = 1280;
        private double viewHeight = 720;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly Vec3 muzzle = new Vec3();
        private readonly Vec3 scratchFwd = new Vec3();
        private readonly Vec3 scratchRight = new Vec3();
        private readonly Vec3 scratchUp = new Vec3();
        private readonly List<HudScoreRow> scoreRows = new List<HudScoreRow>();
        private readonly List<ScoreLine> scoreLines = new List<ScoreLine>();
        private readonly List<GameEvent> eventsNow = new List<GameEvent>();

        private struct ScoreLine
        {
            public int Id;
            public int Score;
        }

        // --- starting up -----------------------------------------------------------------------

        /// <summary>
        /// `settingsPath` is where the settings are kept (null: nowhere, they last as long as the game
        /// does); `sampleRate` is what the sound will be played at.
        /// </summary>
        public Game(string settingsPath, double sampleRate)
        {
            Settings = new GameSettings(settingsPath);
            Input = new GameInput(Settings);
            Sfx = new Sfx(sampleRate);
            Menu = new MenuModel(Settings);
            State = GameState.Loading;
            Hud.NameOf = BotName;
            Hud.SetVisible(false);
            Menu.Loading = 0;
            Menu.Visible = true;

            Settings.OnChange = ApplySettings;
            Menu.OnPlay = Play;
            Menu.OnNewMatch = () =>
            {
                if (OnlinePlaying) NetAgain();
                else wantNewMatch = true;
                Play();
            };
            Menu.OnLeave = () =>
            {
                // The match behind the menu is over with: the next Play starts a fresh one.
                wantNewMatch = true;
                Menu.Show(false);
                redrawWanted = true;
            };
            Input.OnAction = Act;
            WireOnline();
        }

        private sealed class Loaded
        {
            public MapData BaseMap;
            public GroundData BaseGround;
            public double Ms;
            public string Error;
        }

        private volatile Loaded loaded;
        private volatile float loadProgress;

        /// <summary>
        /// Build the level and everything it is drawn from, away from the main thread; the menu shows how
        /// far along that is, and offers Play when it is done.
        /// </summary>
        public void Load()
        {
            Task.Run(() =>
            {
                var result = new Loaded();
                try
                {
                    var took = Stopwatch.StartNew();
                    Heightfield terrain = DuneSea.BuildTerrain();
                    loadProgress = 0.12f;
                    result.BaseMap = DuneSea.Build(GameMode.Deathmatch, terrain);
                    result.BaseGround = new GroundData(result.BaseMap, k => loadProgress = (float)(0.12 + 0.88 * k));
                    result.Ms = took.Elapsed.TotalMilliseconds;
                }
                catch (Exception e)
                {
                    result.Error = e.ToString();
                }
                loaded = result;
            });
        }

        private void FinishLoading(Loaded made)
        {
            loaded = null;
            if (made.Error != null)
            {
                Menu.Note = "Could not build the arena.";
                if (Log != null) Log("[the pit] could not build the arena: " + made.Error);
                return;
            }
            baseMap = made.BaseMap;
            baseGround = made.BaseGround;
            if (Log != null) Log("[the pit] " + baseMap.Name + ": ground mesh of " + baseGround.Triangles + " triangles, built in " + Math.Round(made.Ms) + " ms");

            // Behind the start menu it is always the open arena, with nobody shooting.
            Cast(baseMap);
            World = new World(baseMap);
            Ground = baseGround;
            Bots = new BotViews(World, AssignLooks());
            State = GameState.Menu;
            ApplySettings();
            DrainEvents();
            Input.SetView(World.Player.Yaw, 0);
            Sfx.Start();
            Menu.Loading = null;
            Menu.Show(false);
            last = -1;
        }

        /// <summary>The grounds there are to draw, for whoever wants them on the graphics card ahead of time. Null until built.</summary>
        public GroundData BaseGround
        {
            get { return baseGround; }
        }

        public GroundData TeamsGround
        {
            get { return teamsGround; }
        }

        // --- state changes ---------------------------------------------------------------------

        private void ApplySettings()
        {
            Sfx.SetVolume(Settings.Data.Volume);
            Hud.ApplySettings(Settings.Hud);
            if (State != GameState.Loading) ApplyTuning();
            redrawWanted = true;
        }

        /// <summary>Hand the current match the gameplay numbers, and say how the bots play.</summary>
        private void ApplyTuning()
        {
            Setup.ApplyTuning(World, new Tuning());
            if (OnlinePlaying)
            {
                // Online, the bots are the server's.
                World.BotsShoot = true;
                World.BotHard = false;
                return;
            }
            // Nobody shoots at the view behind the start menu.
            World.BotsShoot = !attract;
            World.BotHard = Settings.Data.HardBots;
        }

        /// <summary>The fraction of full resolution to draw the world at right now.</summary>
        public double RenderScale
        {
            get
            {
                SettingsData s = Settings.Data;
                double scale = s.AutoScale ? s.RenderScale * auto.Scale : s.RenderScale;
                Hud.RenderScale = scale;
                return scale;
            }
        }

        /// <summary>The menu's Play, Resume and New match all come here.</summary>
        public void Play()
        {
            if (State == GameState.Loading) return;
            Menu.Note = "";
            EnterPlaying();
        }

        private void EnterPlaying()
        {
            if (State == GameState.Loading) return;
            GameMode mode = Settings.Data.Mode;
            World w = World;
            // Carry on with the match behind the menu, unless there is none yet, it is over, or a
            // different game (or a fresh one) has been asked for.
            if (OnlinePlaying)
            {
                // An online match goes on whether you are looking or not: there is nothing to start.
            }
            else if (attract || wantNewMatch || mode != w.Mode || w.Over || (w.Royale && !w.Player.Alive))
            {
                BeginMatch(mode, attract, null);
            }
            State = GameState.Playing;
            // A class chosen on the menu while the match waited behind it is taken up now.
            if (OnlineOff && World.Player.NextClass != Settings.Data.Class) BecomeClass(Settings.Data.Class);
            Input.Active = true;
            Input.ReleaseAll();
            Menu.Note = "";
            Menu.Hide();
            Hud.MenuUp = false;
            Hud.SetVisible(true);
            Sfx.Resume();
            last = -1;
            if (OnPlayingChanged != null) OnPlayingChanged(true);
        }

        /// <summary>What an online match is started with: see GameOnline.cs.</summary>
        private sealed class NetStart
        {
            public uint Seed;
            public int Bots;
            public bool Fill;
            public bool Hard;
            /// <summary>Put this machine's end of the match in charge of the new world.</summary>
            public Action<World> Attach;
        }

        /// <summary>
        /// The team games are played in a bigger bowl. It takes as long to build and light as the
        /// arena did, so it waits until the first team game is asked for: nobody who never plays
        /// one pays for it at the start.
        /// </summary>
        private void BuildTeams()
        {
            Heightfield bowl = DuneSea.BuildTerrainFor(GameMode.Teams);
            teamsMap = DuneSea.Build(GameMode.Teams, bowl);
            teamsGround = new GroundData(teamsMap);
        }

        /// <summary>
        /// Capture the flag and domination each have a ground of their own, with things built on
        /// it. Like the team royale's bowl, each waits until the first time it is asked for.
        /// </summary>
        private void BuildFrontier(GameMode mode)
        {
            if (mode == GameMode.Domination)
            {
                if (dominationMap != null) return;
                dominationMap = Frontier.Build(mode);
                dominationGround = new GroundData(dominationMap);
            }
            else
            {
                if (ctfMap != null) return;
                ctfMap = Frontier.Build(mode);
                ctfGround = new GroundData(ctfMap);
            }
        }

        /// <summary>
        /// Throw away the match in progress and start another: a new world, and new views of
        /// everything in it. The ground is one of a few: the arena, made when the game started;
        /// the team royale's bowl; and the two the flag and domination games are played on.
        /// </summary>
        private void BeginMatch(GameMode mode, bool first, NetStart net)
        {
            attract = false;
            wantNewMatch = false;
            bool objective = Modes.Objective(mode) && net == null;
            bool royale = mode != GameMode.Deathmatch && !objective;
            bool big = Modes.TeamGame(mode);
            MapData map;
            if (objective)
            {
                BuildFrontier(mode);
                bool flags = mode == GameMode.Ctf;
                // (The same ground and the same buildings every time; who is in it is made afresh.
                // Asked for a crowd of so many, it is half of them a side.)
                map = Frontier.Build(mode, (flags ? ctfMap : dominationMap).Terrain, CrowdBots.HasValue ? Math.Max(1, (CrowdBots.Value + 1) / 2) : 0);
                Cast(map);
                Ground = flags ? ctfGround : dominationGround;
            }
            else
            {
                if (big && teamsMap == null) BuildTeams();
                Heightfield terrain = (big ? teamsMap : baseMap).Terrain;
                map = net != null ? Setup.NetMap(mode, terrain, net.Bots, net.Fill) : royale ? DuneSea.Build(mode, terrain, CrowdBots ?? new Tuning().RoyaleBots) : baseMap;
                if (net == null) Cast(map);
                // Draw the ground this match is on.
                Ground = big ? teamsGround : baseGround;
            }
            // Every battle royale is a different one, and every team game; the open arena is always the same.
            if (net != null) World = new World(map, net.Seed);
            else if (royale || objective) World = new World(map, MatchSeed ?? (uint)random.Next(0x7fffffff));
            else World = new World(map);
            people.Clear();
            Menu.SetResult(null, null, null);
            if (net != null)
            {
                net.Attach(World);
                NamePeople();
            }
            Bots = new BotViews(World, AssignLooks());
            projectiles.Clear();
            Effects.Clear();
            ApplyTuning();
            Hud.NewMatch(World);
            acc = 0;
            nextSpawn = 1;
            warnedBounds = false;
            redrawWanted = true;
            classAsked = -1;
            // The world announced where the player starts: face the way that says.
            DrainEvents();
            Input.SetView(spawnYaw, 0);
            GorbBegin();
            if (net != null)
            {
                string game = mode == GameMode.Deathmatch ? "deathmatch" : mode == GameMode.Teams ? "team royale" : mode == GameMode.Duos ? "duos" : "solo royale";
                string side = "";
                if (big)
                {
                    string mates = "";
                    int count = 0;
                    if (World.Teams.Count > 0)
                    {
                        foreach (int id in World.Teams[0].Members)
                        {
                            if (!people.ContainsKey(id)) continue;
                            mates += (count == 0 ? "" : " and ") + BotName(id);
                            count++;
                        }
                    }
                    side = "  ·  " + (count > 0 ? "with " + mates : "the rest of your team are bots");
                }
                Hud.Toast("Online  ·  " + game + "  ·  " + (net.Fill ? (net.Hard ? "people and hard bots" : "people and bots") : "no bots") + side + "  ·  you are " + MyName(), 7);
            }
            else if (objective)
            {
                int side = World.Objective.TeamSize;
                Hud.Toast(
                    mode == GameMode.Ctf
                        ? "Capture the flag  ·  " + side + " a side  ·  you are Blue  ·  carry Gold's flag to your stand while yours is on it  ·  first to " + World.Objective.ScoreLimit
                        : "Domination  ·  " + side + " a side  ·  you are Blue  ·  stand in a place to take it  ·  every place held scores  ·  first to " + World.Objective.ScoreLimit,
                    9);
            }
            else if (royale)
            {
                Hud.Toast(
                    big
                        ? (mode == GameMode.Duos ? "Duos  ·  teams of two" : "Trios  ·  teams of three") + "  ·  you cannot hurt your own side  ·  last team standing wins"
                        : "Solo royale  ·  the ground falls away from the outside in  ·  last one standing wins",
                    7);
            }
            else if (!first)
            {
                Hud.Toast("Deathmatch  ·  the open arena", 3);
            }
            else if (Input.UsingPad)
            {
                Hud.Toast("You ski by yourself  ·  hold L2 to boost up the next rise  ·  R2 blast, R1 " + (World.Classes[World.Player.Class].Scope ? "scope" : "pulse"), 7);
            }
            else
            {
                Hud.Toast("You ski by yourself  ·  hold Space to boost up the next rise  ·  left click blast, right click " + (World.Classes[World.Player.Class].Scope ? "scope" : "pulse"), 7);
            }
        }

        /// <summary>Put the menu up over the match.</summary>
        public void Pause()
        {
            if (State != GameState.Playing) return;
            State = GameState.Menu;
            Input.Active = false;
            Input.ReleaseAll();
            Sfx.SetAmbience(0, false, false);
            World w = World;
            // (Unless what was being played has just been left: then it is back to choosing.)
            if (OnlineOff && wantNewMatch) Menu.Show(false);
            else Menu.Show(true, w.Mode, MatchDone);
            Hud.MenuUp = true;
            redrawWanted = true;
            if (OnPlayingChanged != null) OnPlayingChanged(false);
        }

        /// <summary>The window has gone to the background, or come back.</summary>
        public void SetForeground(bool on)
        {
            if (on)
            {
                if (State == GameState.Playing || NetLive) Sfx.Resume();
                last = -1;
            }
            else
            {
                Pause();
                // (An online match carries on, and is still to be heard, whether or not this is the window in front.)
                if (!NetLive) Sfx.Suspend();
            }
        }

        private void Act(InputAction action)
        {
            if (GorbAct(action)) return;
            switch (action)
            {
                case InputAction.Pause:
                    Pause();
                    break;
                case InputAction.Respawn:
                    if (State != GameState.Playing) return;
                    // Step through the spawn points in turn, so the key always takes you somewhere new.
                    if (World.Royale) Hud.Toast("No respawning in a battle royale: lives are what bring you back", 2.5);
                    else if (World.Objective != null) Hud.Toast("You come back at your base when you go down", 2.5);
                    else if (!NetLive) World.RespawnPlayer(nextSpawn++);
                    break;
                case InputAction.Restart:
                    if (State != GameState.Playing) return;
                    // Once a match is decided for you, this starts the next.
                    if (OnlinePlaying) NetAgain();
                    else if (MatchDone) BeginMatch(World.Mode, false, null);
                    break;
                case InputAction.ClassFirst:
                case InputAction.ClassSecond:
                case InputAction.ClassThird:
                case InputAction.ClassFourth:
                    AskClass(Classes.Order[action - InputAction.ClassFirst]);
                    break;
            }
        }

        // --- classes ---------------------------------------------------------------------------

        private int[] Shuffled(int count, Random from)
        {
            var order = new int[count];
            for (int i = 0; i < count; i++) order[i] = i;
            for (int i = count - 1; i > 0; i--)
            {
                int j = from.Next(i + 1);
                int t = order[i];
                order[i] = order[j];
                order[j] = t;
            }
            return order;
        }

        /// <summary>
        /// Say what class everyone in a match about to start is: you, the one you chose; the bots, a
        /// mixture, with as near as can be the same number of each.
        /// </summary>
        private void Cast(MapData map)
        {
            map.PlayerClass = Settings.Data.Class;
            // (A match that is to be the same every time has the same classes every time.)
            Random from = MatchSeed != null ? new Random((int)(MatchSeed.Value & 0x7fffffff)) : random;
            int[] order = null;
            int n = 0;
            for (int i = 0; i < map.Targets.Count; i++)
            {
                TargetDef def = map.Targets[i];
                if (def.Kind != TargetKind.Skier) continue;
                if (n % Classes.Count == 0) order = Shuffled(Classes.Count, from);
                def.Class = order[n % Classes.Count];
                n++;
            }
        }

        /// <summary>
        /// A class was asked for in the middle of a match. Changing while you are up costs you that
        /// life, so it has to be asked for twice; otherwise it is simply what you come back as.
        /// </summary>
        private void AskClass(int cls)
        {
            if (State != GameState.Playing || !OnlineOff) return;
            World w = World;
            PlayerState p = w.Player;
            if (w.Over || !p.Alive) return;
            if (p.NextClass == cls)
            {
                classAsked = -1;
                Hud.Toast(p.Class == cls ? "You are " + Looks.A(cls) + " already" : "You come back as " + Looks.A(cls), 2);
                return;
            }
            double now = clock.Elapsed.TotalSeconds;
            if (!w.ClassChangeFree && (classAsked != cls || now - classAskedAt > 4))
            {
                classAsked = cls;
                classAskedAt = now;
                string cost = w.Royale ? (p.Lives > 0 ? "it costs you a spare life" : "you have no spare lives: it would put you out") : "it costs you this life";
                Hud.Toast("Press again to become " + Looks.A(cls) + "  ·  " + cost, 4);
                return;
            }
            classAsked = -1;
            Settings.Data.Class = cls;
            Settings.Commit();
            BecomeClass(cls);
        }

        /// <summary>Become a class, now if that is free and with the next life if it is not (which ends this one).</summary>
        private void BecomeClass(int cls)
        {
            World w = World;
            PlayerState p = w.Player;
            if (!p.Alive) return;
            bool up = w.PlayerUp;
            classDeath = true;
            w.ChooseClass(Consts.Player, cls);
            DrainEvents();
            classDeath = false;
            if (p.Class == cls) Hud.Toast("You are " + Looks.A(cls), 2.5);
            else if (!up) Hud.Toast("You come back as " + Looks.A(cls), 2.5);
            // (Otherwise it cost a life, and the screen that says you are down says why.)
        }

        /// <summary>The match is decided, or over for you: the main button now means "another".</summary>
        private bool MatchDone
        {
            get
            {
                World w = World;
                return w.Over || (w.Royale && !w.Player.Alive);
            }
        }

        // --- looks -----------------------------------------------------------------------------

        private string BotName(int id)
        {
            string name;
            int gorb = Consts.GorbTeam(id);
            if (gorb >= 0) return GorbName(gorb);
            return people.TryGetValue(id, out name) ? name : Looks.BotName(id);
        }

        private int[] Shuffled(int count)
        {
            var order = new int[count];
            for (int i = 0; i < count; i++) order[i] = i;
            for (int i = count - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                int t = order[i];
                order[i] = order[j];
                order[j] = t;
            }
            return order;
        }

        /// <summary>
        /// Give everyone in the match a colour and a shape of their own: the bots, which wear theirs,
        /// and you, whose shots are yours. Colours are spread evenly round the wheel so that no two are
        /// close; who gets which, and which polygon, is chance. In a team game it is every team that
        /// gets a look of its own (and no two teams the same shape). Returns the bots' looks by id.
        /// </summary>
        private Look[] AssignLooks()
        {
            World world = World;
            int bots = world.Targets.Count;
            var looks = new Look[bots];
            for (int i = 0; i < bots; i++) looks[i] = new Look(BotName(i), 0xff3d78, 0);
            colors.Clear();
            hues.Clear();

            if (world.Objective != null)
            {
                // Two sides, two colours: blue (yours) and gold. What shape anyone is says their class.
                for (int k = 0; k < world.Teams.Count && k < Looks.TeamHex.Length; k++)
                {
                    Rgb3 side = Looks.Rgb(Looks.TeamHex[k]);
                    foreach (int id in world.Teams[k].Members)
                    {
                        colors[id] = side;
                        if (id >= 0 && id < bots) looks[id] = new Look(BotName(id), Looks.TeamHex[k], -1);
                    }
                }
                return looks;
            }

            var groups = new List<List<int>>();
            if (world.Teams.Count > 0)
            {
                foreach (Team team in world.Teams) groups.Add(team.Members);
            }
            else
            {
                groups.Add(new List<int> { Consts.Player });
                foreach (Target t in world.Targets) groups.Add(new List<int> { t.Id });
            }
            // Everyone else's colours, spread round the wheel. (Yours is not among them: see below.)
            int n = groups.Count - 1;
            double turn = random.NextDouble();
            int[] order = Shuffled(Math.Max(1, n));
            Rgb3 ours = Looks.Rgb(Looks.PlayerHex);
            for (int i = 0; i < groups.Count; i++)
            {
                List<int> members = groups[i];
                if (i == 0)
                {
                    // You, and anyone on your side, are always orange: nobody else is. (What shape anyone is says their class.)
                    foreach (int id in members)
                    {
                        colors[id] = ours;
                        if (id >= 0 && id < bots) looks[id] = new Look(BotName(id), Looks.PlayerHex, -1);
                    }
                    continue;
                }
                // From green round to magenta: reds and yellows are left out with orange, being too like
                // it. Neighbours on the wheel take turns being deep and pale, so that close hues still tell apart.
                double hue = 95 + ((turn + (double)order[i - 1] / Math.Max(1, n)) % 1) * 225;
                uint hex = Looks.HslHex(hue, 0.95, order[i - 1] % 2 != 0 ? 0.7 : 0.5);
                hues[i] = hue;
                Rgb3 rgb = Looks.Rgb(hex);
                foreach (int id in members)
                {
                    colors[id] = rgb;
                    if (id >= 0 && id < bots) looks[id] = new Look(BotName(id), hex, -1);
                }
            }
            return looks;
        }

        /// <summary>What a team is called: by its colour. The player's own is "your team".</summary>
        private string TeamName(int id)
        {
            World w = World;
            if (w.Objective != null) return id >= 0 && id < Looks.TeamNames.Length ? Looks.TeamNames[id] : "nobody";
            if (id == 0) return "your team";
            double hue;
            if (id < 0 || id >= w.Teams.Count || !hues.TryGetValue(id, out hue)) return "another team";
            string colour = "red";
            for (int i = 0; i < HueUpTo.Length; i++)
            {
                if (hue < HueUpTo[i])
                {
                    colour = HueNames[i];
                    break;
                }
            }
            return "the " + colour + " team";
        }

        /// <summary>What the places to hold are called, in the order the map has them.</summary>
        public static readonly string[] ObjectiveLetters = { "A", "B", "C", "D", "E", "F", "G", "H" };

        /// <summary>Is the player standing in this place?</summary>
        private static bool InPoint(World w, int k)
        {
            Vec3 o = w.Player.Origin;
            Vec3 at = w.Points[k].Pos;
            double r = w.Objective.PointRadius;
            return w.PlayerUp && (o.X - at.X) * (o.X - at.X) + (o.Z - at.Z) * (o.Z - at.Z) < r * r;
        }

        /// <summary>The colour of whoever fired a shot: Player, or a bot's id.</summary>
        private Rgb3 ColorOf(int owner)
        {
            Rgb3 c;
            int gorb = Consts.GorbTeam(owner);
            if (gorb >= 0) return Looks.Rgb(Looks.TeamHex[gorb]);
            return colors.TryGetValue(owner, out c) ? c : Rgb3.White;
        }

        /// <summary>The shape of someone (Player, or a bot's id): that of their class.</summary>
        private int ShapeOf(int who)
        {
            return Looks.ClassShape(World.ClassOf(who).Id);
        }

        /// <summary>How big a class's shots are drawn, beside the usual.</summary>
        private static double ShotScale(int cls, int weapon)
        {
            switch (cls)
            {
                case Classes.Light: return 0.7;
                case Classes.Heavy: return weapon == Consts.WRocket ? 2.0 : 1.6;
                default: return 1;
            }
        }

        /// <summary>What a class's shots are drawn as: the Light's are little diamonds, as the Light is; the Sniper's a long rod; the rest balls of light.</summary>
        private static int ShotForm(int cls)
        {
            return cls == Classes.Light ? ProjectileViews.FormDiamond : cls == Classes.Sniper ? ProjectileViews.FormRod : ProjectileViews.FormOrb;
        }

        private static string Capital(string s)
        {
            return string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
        }

        /// <summary>1st, 2nd, 3rd, 4th...</summary>
        public static string Ordinal(int n)
        {
            int tens = n % 100;
            string suffix = "th";
            if (tens < 11 || tens > 13)
            {
                int ones = n % 10;
                if (ones == 1) suffix = "st";
                else if (ones == 2) suffix = "nd";
                else if (ones == 3) suffix = "rd";
            }
            return n + suffix;
        }

        // --- scores and results ----------------------------------------------------------------

        /// <summary>Deathmatch: the five with the most kills (and you, wherever you are), for the corner of the screen.</summary>
        private void ShowScores()
        {
            World w = World;
            bool net = NetLive;
            scoreLines.Clear();
            ScoreLine mine;
            mine.Id = Consts.Player;
            mine.Score = w.ScoreOf(Consts.Player);
            scoreLines.Add(mine);
            for (int i = 0; i < w.Targets.Count; i++)
            {
                Target t = w.Targets[i];
                // (With no bots, a seat nobody is in is nobody.)
                if (net && NetSeatEmpty(t.Id)) continue;
                ScoreLine line;
                line.Id = t.Id;
                line.Score = w.ScoreOf(t.Id);
                scoreLines.Add(line);
            }
            // (An insertion sort: a handful of rows, nearly in order already, and nothing allocated.)
            for (int i = 1; i < scoreLines.Count; i++)
            {
                ScoreLine x = scoreLines[i];
                int j = i - 1;
                while (j >= 0 && (scoreLines[j].Score < x.Score || (scoreLines[j].Score == x.Score && scoreLines[j].Id > x.Id)))
                {
                    scoreLines[j + 1] = scoreLines[j];
                    j--;
                }
                scoreLines[j + 1] = x;
            }
            scoreRows.Clear();
            int myPlace = 0;
            for (int i = 0; i < scoreLines.Count; i++)
            {
                if (scoreLines[i].Id == Consts.Player) myPlace = i;
            }
            for (int i = 0; i < scoreLines.Count && i < 5; i++)
            {
                // (If you are not among the first five, the fifth row is yours.)
                int k = i == 4 && myPlace > 4 ? myPlace : i;
                ScoreLine r = scoreLines[k];
                bool me = r.Id == Consts.Player;
                scoreRows.Add(new HudScoreRow(k + 1, me ? (net ? myLabel : "You") : BotName(r.Id), r.Score, me));
            }
            Hud.SetScores(w.ScoreLimit, scoreRows);
        }

        /// <summary>What your row of the scores says online: worked out when the names change, not every frame.</summary>
        private string myLabel = "You";

        private string KillTally()
        {
            int kills = 0;
            foreach (WeaponStats st in World.Stats) kills += st.Kills;
            return kills + (kills == 1 ? " kill" : " kills");
        }

        private static string Percent(int hits, int shots)
        {
            return shots > 0 ? (int)Math.Floor((double)Math.Min(hits, shots) / shots * 100 + 0.5) + "%" : "–";
        }

        private static string Whole(double v)
        {
            return ((long)Math.Floor(v + 0.5)).ToString();
        }

        /// <summary>How the match has gone for you, for the screen at the end of it.</summary>
        private MatchStats MatchStatsNow()
        {
            World w = World;
            int shots = 0;
            int hits = 0;
            double damage = 0;
            int kills = 0;
            var rows = new string[w.Stats.Length][];
            for (int i = 0; i < w.Stats.Length; i++)
            {
                WeaponStats st = w.Stats[i];
                shots += st.Shots;
                hits += st.Hits;
                damage += st.Damage;
                kills += st.Kills;
                rows[i] = new[] { w.Weapons[i].Name, st.Shots.ToString(), st.Hits.ToString(), Percent(st.Hits, st.Shots), Whole(st.Damage), st.Kills.ToString() };
            }
            var stats = new MatchStats();
            stats.TileNames = new[] { "Kills", "Damage", "Accuracy", "Deaths", "Top speed" };
            stats.TileValues = new[] { kills.ToString(), Whole(damage), Percent(hits, shots), w.Deaths.ToString(), Whole(w.TopSpeed * 3.6) + " km/h" };
            stats.Columns = new[] { "", "Shots", "Hits", "Accuracy", "Damage", "Kills" };
            stats.Rows = rows;
            return stats;
        }

        // --- simulation events -> presentation -------------------------------------------------

        /// <summary>
        /// Where one of your own shots appears to come from, for an eye at (x, y, z) with the given view:
        /// low and to one side (the blast from the left, the repeater from the right), from where it
        /// eases onto the line it is really travelling. The answer is left in `muzzle`.
        /// </summary>
        private void MuzzleFrom(double x, double y, double z, double yaw, double pitch, double side)
        {
            V.AngleVectors(yaw, pitch, scratchFwd, scratchRight, scratchUp);
            double across = 0.42 * side;
            const double down = -0.34;
            const double depth = 0.8;
            muzzle.Set(
                x + scratchRight.X * across + scratchUp.X * down + scratchFwd.X * depth,
                y + scratchRight.Y * across + scratchUp.Y * down + scratchFwd.Y * depth,
                z + scratchRight.Z * across + scratchUp.Z * down + scratchFwd.Z * depth);
        }

        private bool draining;

        private void DrainEvents()
        {
            World w = World;
            if (w.Events.Count == 0) return;
            if (draining)
            {
                // (Handling an event started a new match, which has things of its own to say: they will be heard in their turn.)
                return;
            }
            draining = true;
            // Handling an event may start a new match, and so a new world with a list of its own: take
            // what there is now, and leave the list empty behind us.
            eventsNow.Clear();
            eventsNow.AddRange(w.Events);
            w.Events.Clear();
            for (int i = 0; i < eventsNow.Count; i++)
            {
                // A failure to show or sound one thing must never leave events queued or stall the simulation.
                try
                {
                    Handle(eventsNow[i]);
                }
                catch (Exception err)
                {
                    if (Log != null) Log("[the pit] failed to present " + eventsNow[i].Type + ": " + err);
                }
            }
            // (They are finished with: the world they came from can use them again.)
            w.Events.Recycle(eventsNow);
            eventsNow.Clear();
            draining = false;
            // (Whatever a new match had to say for itself.)
            if (World != w && World.Events.Count > 0) DrainEvents();
        }

        private void Handle(GameEvent e)
        {
            World world = World;
            bool playing = State == GameState.Playing;
            switch (e.Type)
            {
                case EventType.Land:
                    Sfx.Land(e.Speed);
                    break;

                case EventType.GorbBuilt:
                case EventType.GorbLost:
                case EventType.GorbLaser:
                case EventType.GorbHole:
                case EventType.TurretShot:
                case EventType.PadThrow:
                    HandleGorb(e, playing);
                    break;

                case EventType.Fire:
                {
                    if (e.Owner != Consts.Player)
                    {
                        // Someone else's shot: it starts where the simulation says, in their colour.
                        Rgb3 c = ColorOf(e.Owner);
                        Sfx.Fire(e.Weapon, e.Pos, e.Class);
                        projectiles.Spawn(world, e.ProjId, e.Weapon, null, c, ShotScale(e.Class, e.Weapon), ShotForm(e.Class));
                        Effects.AddLight(e.Pos.X, e.Pos.Y, e.Pos.Z, c.R * 1.3, c.G * 1.3, c.B * 1.3, e.Weapon == Consts.WOrb ? 4 : 7, 0.1);
                        break;
                    }
                    if (e.Weapon == Consts.WRocket) Input.ConsumeAttack();
                    Sfx.Fire(e.Weapon, null, e.Class);
                    MuzzleFrom(
                        e.Pos.X - e.Dir.X * Consts.MuzzleForward, e.Pos.Y - e.Dir.Y * Consts.MuzzleForward, e.Pos.Z - e.Dir.Z * Consts.MuzzleForward, cmd.Yaw, cmd.Pitch,
                        e.Weapon == Consts.WRocket ? -1 : 1);
                    Rgb3 mine = ColorOf(Consts.Player);
                    projectiles.Spawn(world, e.ProjId, e.Weapon, muzzle, mine, ShotScale(e.Class, e.Weapon), ShotForm(e.Class));
                    Effects.AddLight(muzzle.X, muzzle.Y, muzzle.Z, mine.R * 0.8, mine.G * 0.8, mine.B * 0.8, e.Weapon == Consts.WOrb ? 3 : 4.5, e.Weapon == Consts.WOrb ? 0.06 : 0.1);
                    break;
                }

                case EventType.Impact:
                {
                    projectiles.End(e.ProjId);
                    WeaponDef def = world.Classes[Classes.Is(e.Class) ? e.Class : Classes.Rocket].Weapons[e.Weapon];
                    Rgb3 whose = ColorOf(e.Owner);
                    if (e.Weapon == Consts.WRocket) Effects.Blast(e.Pos, e.Normal, !e.Direct, def.SplashRadius, whose, e.Class == Classes.Heavy ? 1.6 : 1);
                    else Effects.PulseImpact(e.Pos, e.Normal, !e.Direct, def.SplashRadius, whose);
                    Sfx.Impact(e.Weapon, e.Pos, e.Class);
                    break;
                }

                case EventType.Bounce:
                    // A Heavy's shell coming off the ground: a knock, and a spark where it struck.
                    Effects.PulseImpact(e.Pos, e.Normal, true, 1.5, ColorOf(e.Owner));
                    Sfx.Bounce(e.Pos, e.Speed);
                    break;

                case EventType.ProjectileExpired:
                    projectiles.End(e.ProjId);
                    break;

                case EventType.Hit:
                {
                    if (e.TargetId < 0 || e.TargetId >= world.Targets.Count) break;
                    Target t = world.Targets[e.TargetId];
                    Bots.OnHit(e.TargetId);
                    // Marks, numbers and the sound of a hit are for your own shots; bots fighting each other get none.
                    if (e.Attacker == Consts.Player)
                    {
                        Hud.Hit(e.Killed);
                        Hud.Damage(e.TargetId, t.Pos, (int)Math.Floor(e.Damage + 0.5), e.Weapon, e.Killed);
                        Sfx.Hit(e.Damage);
                        if (e.Killed) Sfx.Kill();
                    }
                    if (e.Killed)
                    {
                        Sfx.TargetPop(t.Pos);
                        // A player goes out like a star.
                        Effects.StarBurst(t.Pos, Bots.Hex(e.TargetId), t.Radius);
                    }
                    break;
                }

                case EventType.TargetSpawn:
                {
                    if (e.TargetId < 0 || e.TargetId >= world.Targets.Count) break;
                    Target t = world.Targets[e.TargetId];
                    Effects.BotSpawn(t.Pos, Bots.Hex(e.TargetId), t.Radius);
                    break;
                }

                case EventType.PlayerDamage:
                    Hud.Hurt(e.Damage);
                    Sfx.Pain();
                    break;

                case EventType.PlayerDeath:
                {
                    if (playing) Sfx.Down();
                    if (e.Eliminated)
                    {
                        // The banner says it; unless, in teams, your side is still in it, when there is no banner yet.
                        if (world.Teams.Count > 0 && !world.Teams[0].Out) Hud.Toast("You are out  ·  your team fights on", 6);
                        break;
                    }
                    string how = classDeath ? "CHANGING CLASS" : e.Fell ? "OVER THE EDGE" : e.Attacker == Consts.Player ? "YOUR OWN BLAST" : "SHOT DOWN";
                    string sub = classDeath ? "back as " + Looks.A(world.Player.NextClass)
                        : Consts.GorbTeam(e.Attacker) >= 0 ? "by " + GorbName(Consts.GorbTeam(e.Attacker)) : e.Fell || e.Attacker < 0 ? "" : "by " + (world.Royale || world.Objective != null || people.ContainsKey(e.Attacker) ? BotName(e.Attacker) : "a bot");
                    if (world.Royale)
                    {
                        int left = world.Player.Lives;
                        sub += (sub.Length == 0 ? "" : "  ·  ") + (left == 0 ? "no spare lives left" : left == 1 ? "1 spare life left" : left + " spare lives left");
                    }
                    Hud.SetDeath(how, sub);
                    break;
                }

                case EventType.Respawn:
                    Input.SetView(e.Yaw, 0);
                    spawnYaw = e.Yaw;
                    if (playing) Sfx.Respawn();
                    break;

                case EventType.Burst:
                    if (playing) Sfx.Rush();
                    break;

                case EventType.TeamDown:
                {
                    string tail = e.Eliminated ? "  ·  out" : "";
                    string who = TeamName(e.Team);
                    string text = e.By < 0 ? who + (e.Fell ? " went over the edge" : " went down") + tail : TeamName(e.By) + " ▸ " + who + tail;
                    Hud.FeedLine(Capital(text), e.By == 0 ? FeedTone.You : e.Team == 0 ? FeedTone.Me : e.Eliminated ? FeedTone.Out : FeedTone.None);
                    if (e.By == 0 && playing)
                    {
                        int lives = world.Player.Lives;
                        if (e.Eliminated)
                        {
                            Sfx.Squad();
                            int left = 0;
                            foreach (Team team in world.Teams)
                            {
                                if (!team.Out) left++;
                            }
                            Hud.Announce("SQUAD ELIMINATED", Capital(who) + "  ·  a bonus life  ·  " + left + (left == 1 ? " team" : " teams") + " left");
                        }
                        else
                        {
                            Sfx.Life();
                            Hud.Toast("Knocked out " + who + "  ·  a bonus life  ·  " + lives + " spare " + (lives == 1 ? "life" : "lives"), 4);
                        }
                    }
                    break;
                }

                case EventType.Kill:
                {
                    // (With sixty-four in it, somebody goes down every second: only what you were part of is told.)
                    if (world.Objective != null && e.Killer != Consts.Player && e.Victim != Consts.Player) break;
                    string victim = e.Victim == Consts.Player ? "You" : BotName(e.Victim);
                    bool own = e.Killer == e.Victim;
                    bool nobody = e.Killer == Consts.Nobody;
                    var k = new FeedKill();
                    k.Killer = own || nobody ? null : e.Killer == Consts.Player ? "You" : BotName(e.Killer);
                    k.Victim = victim;
                    k.KillerColor = ColorOf(e.Killer);
                    k.VictimColor = ColorOf(e.Victim);
                    k.KillerShape = ShapeOf(e.Killer);
                    k.VictimShape = ShapeOf(e.Victim);
                    k.Weapon = e.Weapon;
                    k.Fell = e.Fell;
                    k.IsSelf = own;
                    k.Eliminated = e.Eliminated;
                    k.Tone = e.Victim == Consts.Player ? FeedTone.Me : e.Killer == Consts.Player ? FeedTone.You : FeedTone.None;
                    Hud.FeedKill(k);
                    if (e.Killer == Consts.Player && e.Victim != Consts.Player && playing)
                    {
                        Sfx.Life();
                        int lives = world.Player.Lives;
                        Hud.Toast(
                            world.Royale ? (e.Eliminated ? "Knocked out " : "Shot down ") + victim + "  ·  " + lives + " spare " + (lives == 1 ? "life" : "lives") + " banked" : "Shot down " + victim,
                            3);
                    }
                    break;
                }

                case EventType.FlagTaken:
                {
                    // (e.Team is whose flag it is.)
                    if (e.Who == Consts.Player)
                    {
                        Hud.Announce("YOU HAVE THE FLAG", "Take it to your stand");
                        if (playing) Sfx.Life();
                    }
                    else if (e.Team == 0)
                    {
                        Hud.Announce("YOUR FLAG IS TAKEN", "by " + BotName(e.Who) + "  ·  bring them down");
                        if (playing) Sfx.Collapse();
                    }
                    else
                    {
                        Hud.FeedLine(BotName(e.Who) + " has Gold's flag", FeedTone.You);
                    }
                    break;
                }

                case EventType.FlagDropped:
                    Hud.FeedLine(e.Team == 0 ? "Your flag is down  ·  touch it to send it home" : e.Who == Consts.Player ? "You dropped Gold's flag" : "Gold's flag is down", e.Team == 0 ? FeedTone.Me : FeedTone.None);
                    break;

                case EventType.FlagReturned:
                    if (e.Team == 0)
                    {
                        Hud.FeedLine(e.Who == Consts.Player ? "You sent your flag home" : e.Who >= 0 ? BotName(e.Who) + " sent your flag home" : "Your flag went home", FeedTone.You);
                        if (e.Who == Consts.Player && playing) Sfx.Life();
                    }
                    else
                    {
                        Hud.FeedLine("Gold's flag went home", FeedTone.None);
                    }
                    break;

                case EventType.FlagCaptured:
                {
                    // (e.Team is who scored.)
                    string score = world.TeamScore[0] + " – " + world.TeamScore[1];
                    bool ours = e.Team == 0;
                    Hud.Announce(ours ? "BLUE CAPTURES" : "GOLD CAPTURES", (e.Who == Consts.Player ? "You" : BotName(e.Who)) + "  ·  " + score);
                    if (playing)
                    {
                        if (ours) Sfx.Squad();
                        else Sfx.Down();
                    }
                    break;
                }

                case EventType.PointTaken:
                {
                    if (e.Id < 0 || e.Id >= ObjectiveLetters.Length) break;
                    string place = ObjectiveLetters[e.Id];
                    if (e.Team < 0) Hud.FeedLine(place + " is nobody's", FeedTone.None);
                    else Hud.FeedLine(TeamName(e.Team) + " took " + place, e.Team == 0 ? FeedTone.You : FeedTone.Me);
                    if (e.Team == 0 && playing && world.Points != null && world.Points[e.Id].Present[0] > 0 && InPoint(world, e.Id)) Sfx.Life();
                    break;
                }

                case EventType.MatchOver:
                {
                    MatchStats stats = MatchStatsNow();
                    string sub = "Blue " + world.TeamScore[0] + " – " + world.TeamScore[1] + " Gold  ·  " + KillTally();
                    string title = e.Team < 0 ? "Draw" : e.Won ? "Victory" : "Defeat";
                    Menu.SetResult(title, sub, stats);
                    Hud.ShowBanner(title.ToUpperInvariant(), sub, e.Won, stats);
                    if (e.Won && playing) Sfx.Victory();
                    break;
                }

                case EventType.Drop:
                {
                    if (!playing) break;
                    string parts = "";
                    if (e.DropHealth > 0) parts = e.DropHealth == 1 ? "1 health" : e.DropHealth + " health";
                    if (e.DropDamage > 0) parts += (parts.Length == 0 ? "" : ", ") + (e.DropDamage == 1 ? "1 double damage" : e.DropDamage + " double damage");
                    Hud.Toast("Incoming from the sky  ·  " + parts + "  ·  look for the lights", 6);
                    Sfx.Life();
                    break;
                }

                case EventType.Pickup:
                {
                    bool gold = e.Kind == PickupKind.Damage;
                    Effects.AddLight(e.Pos.X, e.Pos.Y, e.Pos.Z, gold ? 1.6 : 0.5, gold ? 1.2 : 1.6, gold ? 0.3 : 0.6, 16, 0.4);
                    if (e.Who == Consts.Player)
                    {
                        if (playing) Sfx.Life();
                        Hud.Toast(gold ? "Double damage for 15 seconds" : "+100 health, and room for it", 3.5);
                    }
                    else if (world.Royale)
                    {
                        Hud.FeedLine(BotName(e.Who) + " took " + (gold ? "double damage" : "health"));
                    }
                    break;
                }

                case EventType.Zone:
                    if (!playing) break;
                    Sfx.Collapse();
                    if (world.Player.Alive) Hud.Toast("The ground is falling away  ·  it will not stop", 4);
                    break;

                case EventType.LifeCap:
                    if (playing && world.Player.Alive)
                    {
                        Hud.Toast(e.Cap == 1 ? "From here on, nobody holds more than 1 spare life" : "From here on, nobody holds more than " + e.Cap + " spare lives", 4);
                    }
                    break;

                case EventType.RoyaleOver:
                {
                    MatchStats stats = MatchStatsNow();
                    string tally = KillTally();
                    if (!world.Royale)
                    {
                        // A deathmatch: somebody has got to the score.
                        string sub = e.Won ? "First to " + world.ScoreLimit : Ordinal(e.Place) + " of " + e.Of + "  ·  " + world.ScoreOf(Consts.Player) + " of " + world.ScoreLimit;
                        Menu.SetResult(e.Won ? "Victory" : "Match over", sub, stats);
                        Hud.ShowBanner(e.Won ? "VICTORY" : "MATCH OVER", sub, e.Won, stats);
                        if (e.Won && playing) Sfx.Victory();
                    }
                    else if (e.Won)
                    {
                        string sub = "Last one standing of " + e.Of + "  ·  " + tally;
                        Menu.SetResult("Victory", sub, stats);
                        Hud.ShowBanner("VICTORY", sub, true, stats);
                        if (playing) Sfx.Victory();
                    }
                    else
                    {
                        string sub = Ordinal(e.Place) + " of " + e.Of + "  ·  " + tally;
                        Menu.SetResult("Knocked out", sub, stats);
                        Hud.ShowBanner("KNOCKED OUT", sub, false, stats);
                        Hud.SetSpectating(true);
                    }
                    break;
                }
            }
        }

        // --- frame loop ------------------------------------------------------------------------

        /// <summary>
        /// The controller: its sticks and triggers go to the game while it is being played, and its
        /// buttons work whatever is on screen. Call once a frame, before Frame().
        /// </summary>
        public void Pad(PadState pad, PadPresses presses, bool connected, double dt)
        {
            Menu.PadConnected = connected;
            if (State == GameState.Loading) return;
            if (State == GameState.Playing)
            {
                Input.SetPad(pad, dt);
                if (presses.Menu) Pause();
                else if (presses.Respawn) Act(InputAction.Respawn);
                else if (presses.Confirm && (MatchDone || OnlinePlaying)) Act(InputAction.Restart);
                else if (presses.ClassSlot >= 1 && presses.ClassSlot <= 4) Act(InputAction.ClassFirst + (presses.ClassSlot - 1));
            }
            // What the prompts on screen call the buttons.
            bool padInHand = Input.UsingPad;
            Hud.BurstLabel = padInHand ? "L1" : "SHIFT";
            Hud.PulseLabel = padInHand ? "R1" : "RMB";
            Hud.ZoomStep = Input.Scoped ? Input.ZoomStep : 0;
            Hud.BannerHint = padInHand ? "A — new match · Menu — menu" : "Enter — new match · Esc — menu";
        }

        /// <summary>
        /// Called once for every frame the display shows: `now` is the time in seconds, from any clock
        /// that only goes forwards; the view is `width` by `height` in the HUD's own units. Advances
        /// the match and works out what there is to draw. False: nothing has changed since the last
        /// frame (the game is paused), so the picture of the world drawn then still stands.
        /// </summary>
        public bool Frame(double now, double width, double height)
        {
            double dt = last < 0 ? 0 : now - last;
            last = now;
            if (!(dt > 0)) dt = 0;
            // The true time since the last frame: what the frame rate is measured from.
            double elapsed = dt;
            if (dt > 0.1) dt = 0.1; // the window was in the background, or a long hitch

            if (width != viewWidth || height != viewHeight) redrawWanted = true;
            viewWidth = Math.Max(1, width);
            viewHeight = Math.Max(1, height);
            Camera.Aspect = viewWidth / viewHeight;

            if (State == GameState.Loading)
            {
                Loaded made = loaded;
                if (made != null) FinishLoading(made);
                else if (Menu.Loading != null) Menu.Loading = loadProgress;
                if (State == GameState.Loading) return true;
            }

            OnlineFrame(now);

            if (State == GameState.Menu && !attract && !NetLive)
            {
                // Paused: nothing is moving, so redraw only a few times a second (enough to follow
                // setting changes and resizes) and spare the GPU.
                idleTime += dt;
                rateTime = 0;
                rateFrames = 0;
                if (idleTime < 0.12 && !redrawWanted) return false;
                idleTime = 0;
                redrawWanted = false;
                Step(dt);
                return true;
            }
            redrawWanted = false;
            long before = clock.ElapsedTicks;
            Step(dt);
            // What a frame costs here, smoothed, for the FPS readout.
            double ms = (clock.ElapsedTicks - before) * 1000.0 / Stopwatch.Frequency;
            Hud.FrameMs += (ms - Hud.FrameMs) * 0.05;
            MeasureRate(elapsed);
            return true;
        }

        /// <summary>
        /// Keep count of the frame rate actually achieved, half a second at a time, and let the
        /// resolution follow it if that is switched on.
        /// </summary>
        private void MeasureRate(double dt)
        {
            if (dt > 0.5 || dt <= 0)
            {
                // The window was away, or something stalled: not a measurement of anything.
                rateTime = 0;
                rateFrames = 0;
                return;
            }
            rateTime += dt;
            rateFrames++;
            if (rateTime < 0.5) return;
            double fps = rateFrames / rateTime;
            rateTime = 0;
            rateFrames = 0;
            if (Settings.Data.AutoScale) auto.Update(fps);
        }

        /// <summary>Advance by `dt` seconds of real time, and work out the view of where that leaves things.</summary>
        private void Step(double dt)
        {
            World world = World;
            // Online, the match carries on whatever this machine is doing: there is always something to draw.
            bool net = NetLive;
            bool running = net || State == GameState.Playing || (State == GameState.Menu && attract);

            if (net)
            {
                NetBefore(dt);
                DrainEvents();
                acc += dt;
                int ticks = 0;
                while (acc >= Consts.TickDt && ticks < MaxTicksPerFrame && NetLive)
                {
                    if (State == GameState.Playing)
                    {
                        Input.BuildCmd(cmd, Consts.TickDt);
                        if (Autopilot != null) Autopilot(this, cmd);
                    }
                    else
                    {
                        // Behind the menu: let go of everything, and keep looking where you were.
                        cmd.Forward = 0;
                        cmd.Right = 0;
                        cmd.Ski = true;
                        cmd.Boost = false;
                        cmd.Attack = false;
                        cmd.Pulse = false;
                        cmd.Burst = false;
                        cmd.Yaw = Input.Yaw;
                        cmd.Pitch = Input.Pitch;
                    }
                    NetTick(cmd);
                    DrainEvents();
                    acc -= Consts.TickDt;
                    ticks++;
                }
                if (ticks == MaxTicksPerFrame) acc = 0;
                NetAfter();
            }
            else if (running)
            {
                acc += dt;
                int ticks = 0;
                while (acc >= Consts.TickDt && ticks < MaxTicksPerFrame)
                {
                    if (State == GameState.Playing)
                    {
                        Input.BuildCmd(cmd, Consts.TickDt);
                        if (Autopilot != null) Autopilot(this, cmd);
                    }
                    else
                    {
                        // Behind the start menu: stand still and look slowly around.
                        Input.Yaw += Consts.TickDt * 0.045;
                        cmd.Forward = 0;
                        cmd.Right = 0;
                        cmd.Ski = false;
                        cmd.Boost = false;
                        cmd.Attack = false;
                        cmd.Pulse = false;
                        cmd.Burst = false;
                        cmd.Yaw = Input.Yaw;
                        cmd.Pitch = Input.Pitch;
                    }
                    GorbCommand();
                    // (A new match can start in the middle of this: carry on with whichever world is current.)
                    World.Step(cmd);
                    DrainEvents();
                    acc -= Consts.TickDt;
                    ticks++;
                }
                if (ticks == MaxTicksPerFrame) acc = 0; // can't keep up: drop the backlog
            }
            // (If the match was replaced while stepping, it is the new one that is drawn.)
            World w = World;

            double fxDt = running ? dt : 0;
            double alpha = Math.Min(1, acc / Consts.TickDt);
            UpdateView(fxDt, alpha);
            PresentGlide(fxDt, running);

            Vec3 eye = Camera.Eye;
            Bots.Update(w, alpha, fxDt, eye, Effects, Camera);
            ObjectiveViews.Draw(w, alpha, eye, Effects, Bots);
            DrawGorbs(w, alpha, eye);
            PickupViews.Draw(w, alpha, eye, Effects);
            if (BotViews.Parade) projectiles.Parade(Camera, ColorOf(Consts.Player));
            projectiles.Update(alpha, fxDt, eye, Effects, Bots);
            Effects.Update(fxDt, eye);
            if (State == GameState.Playing)
            {
                GorbHud();
                Hud.Update(dt, w, Camera, viewWidth, viewHeight);
                if (!w.Royale && w.Objective == null) ShowScores();
            }

            Sfx.SetListener(eye, Camera.Forward);
        }

        /// <summary>How far out the ground of the match on screen ends: what is left of it, in a battle royale.</summary>
        public double CollapseRadius
        {
            get { return World != null && World.Royale ? World.Zone.Radius : GroundMesh.NoCollapse; }
        }

        /// <summary>Sights and sounds of skiing and boosting: spray, exhaust, light pools, wind.</summary>
        private void PresentGlide(double dt, bool running)
        {
            World world = World;
            PlayerState p = world.Player;
            Heightfield terrain = world.Terrain;
            Vec3 eye = Camera.Eye;
            bool playing = State == GameState.Playing;
            double speed = M.Hypot(p.Velocity.X, p.Velocity.Y, p.Velocity.Z);

            // You are an orb of light too: it pools on the sand under you and fades as you climb.
            double ground = terrain.Height(eye.X, eye.Z);
            // (Or whatever is built there, if you are over that.)
            double hover = world.EyeHeight();
            if (world.Solids != null) ground = world.Solids.Under(eye.X, eye.Z, eye.Y - hover + 0.5, ground);
            double altitude = Math.Max(0, eye.Y - hover - ground);
            double pool = Math.Max(0, 1 - altitude / 16);
            if (pool > 0) Effects.FrameLight(eye.X, ground + Consts.GlideHover * 0.9, eye.Z, 0.22 * pool, 0.2 * pool, 0.16 * pool, 8.5 + altitude * 0.6);

            if (running && dt > 0)
            {
                // Spray thrown up by skis, in proportion to distance covered.
                if (p.Skiing && speed > 6)
                {
                    sprayDebt += speed * dt * 0.55;
                    while (sprayDebt >= 1)
                    {
                        sprayDebt -= 1;
                        Effects.SkiSpray(eye.X, ground, eye.Z, p.Velocity.X, p.Velocity.Y, p.Velocity.Z, Spray.R, Spray.G, Spray.B);
                    }
                }
                if (p.Boosting) Effects.BoostExhaust(eye.X, eye.Y - world.Classes[p.Class].Radius, eye.Z, p.Velocity.X, p.Velocity.Y, p.Velocity.Z, Exhaust.R, Exhaust.G, Exhaust.B);
                // The bots leave the same traces, which is how you read what they are doing from afar.
                for (int i = 0; i < world.Targets.Count; i++)
                {
                    Target t = world.Targets[i];
                    GlideBody b = t.Body;
                    if (b == null || !t.Alive) continue;
                    double dx = t.Pos.X - eye.X;
                    double dz = t.Pos.Z - eye.Z;
                    if (dx * dx + dz * dz > 450.0 * 450.0) continue;
                    Rgb3 c = Bots.Light(t.Id);
                    Vec3 v = b.Velocity;
                    if (b.Skiing && random.NextDouble() < dt * 40) Effects.SkiSpray(b.Origin.X, b.Origin.Y, b.Origin.Z, v.X, v.Y, v.Z, c.R, c.G, c.B);
                    if (b.Boosting && random.NextDouble() < dt * 50) Effects.BoostExhaust(t.Pos.X, t.Pos.Y - t.Radius * 0.8, t.Pos.Z, v.X, v.Y, v.Z, c.R, c.G, c.B);
                }
            }

            Air.Update(dt, eye, p.Velocity);
            Sfx.SetAmbience(playing ? speed : 0, playing && p.Skiing, playing && p.Boosting);

            if (playing && p.OutOfBounds && !warnedBounds) Hud.Toast("Edge of the arena — turning you back", 2.5);
            warnedBounds = p.OutOfBounds;
        }

        private void UpdateView(double dt, double alpha)
        {
            World world = World;
            PlayerState p = world.Player;
            Vec3 prev = world.PrevOrigin;
            // The eye is the middle of the body, floating over the contact point: how high is its class's.
            Camera.Eye.Set(prev.X + (p.Origin.X - prev.X) * alpha, prev.Y + (p.Origin.Y - prev.Y) * alpha + world.EyeHeight(), prev.Z + (p.Origin.Z - prev.Z) * alpha);
            // (Online: whatever is left of a correction to where you are, being eased away.)
            NetOffset(Camera.Eye);
            PlayTime += dt;
            if (GorbView(alpha)) return;
            // View angles come straight from the hand: no interpolation, no added latency, and nothing
            // else ever turns, tilts or shakes the view.
            Camera.Yaw = Input.Yaw;
            Camera.Pitch = Input.Pitch;
            // A Sniper's second trigger is a scope. (Down, or anybody else, and it is put away.)
            Input.Scoped = world.PlayerUp && world.Classes[p.Class].Scope;
            if (!Input.Scoped) Input.ZoomStep = 0;
            else if (ZoomHeld > 0 && ZoomHeld < GameInput.ZoomSteps.Length) Input.ZoomStep = ZoomHeld;
            // The view closes in on what the scope is set to, quickly but not at a jump.
            double zoomTo = Math.Log(Input.Zoom);
            zoomNow += (zoomTo - zoomNow) * Math.Min(1, dt * 16);
            if (Math.Abs(zoomTo - zoomNow) < 0.002) zoomNow = zoomTo;
            Looks.Zoom = Math.Exp(zoomNow);
            if (ViewFrom != null)
            {
                double under = world.Terrain.Height(ViewFrom[0], ViewFrom[1]);
                if (world.Solids != null) under = world.Solids.Under(ViewFrom[0], ViewFrom[1], under + 400, under);
                Camera.Eye.Set(ViewFrom[0], under + ViewFrom[2], ViewFrom[1]);
                Camera.Yaw = ViewFrom[3] * Math.PI / 180;
                Camera.Pitch = ViewFrom[4] * Math.PI / 180;
            }
            // The field of view follows the setting.
            Camera.FovY = 2 * Math.Atan(Math.Tan(Camera.VerticalFov(Settings.Data.Fov) / 2) / Looks.Zoom);
            Camera.Aim();
        }

        /// <summary>Whoever owns the window is going away.</summary>
        public void Shutdown()
        {
            LeaveOnline("");
            Sfx.Suspend();
        }
    }
}
