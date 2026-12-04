// The simulation: the player, the other orbs (bots that fight back, and
// online the other people), and everyone's projectiles, advanced in fixed
// ticks from UserCmds. Nothing in here touches Unity or wall-clock time.
//
// There are two ways to play it. In a deathmatch you come back at a spawn
// point whenever you are shot down, and so does everything else. In a battle
// royale everyone starts on the rim with a life to spare, the ground falls
// away from the outside in (see Zone.cs), and the last one left wins.
//
// This is the web version's world.ts, function for function and in the same
// order, so that the two can be checked against each other tick by tick (see
// Tools/SimDump).

using System;
using System.Collections.Generic;

namespace Pit.Sim
{
    public sealed class Projectile
    {
        /// <summary>Ticks into the past at which this shot meets other people: how late its owner sees them.</summary>
        public int Back;
        public int Id;
        public int Weapon;
        /// <summary>The class of whoever fired it, which says what that weapon does (see Classes).</summary>
        public int Class;
        /// <summary>Who fired it: Player, or the id of a target.</summary>
        public int Owner;
        public bool Active;
        /// <summary>Where it was fired from.</summary>
        public readonly Vec3 From = new Vec3();
        public readonly Vec3 Pos = new Vec3();
        /// <summary>Position at the previous tick, for render interpolation.</summary>
        public readonly Vec3 Prev = new Vec3();
        public readonly Vec3 Vel = new Vec3();
        public double Age;
        /// <summary>A shell that has come off something goes off when it is this old. Nothing until it has.</summary>
        public double GoesOff;
    }

    /// <summary>Something to pick up, fallen (or falling) from the sky.</summary>
    public sealed class Pickup
    {
        public int Id;
        public PickupKind Kind;
        public bool Active;
        public readonly Vec3 Pos = new Vec3();
        /// <summary>Position at the previous tick, for render interpolation.</summary>
        public readonly Vec3 Prev = new Vec3();
        /// <summary>Still on its way down.</summary>
        public bool Falling;
    }

    /// <summary>
    /// Team mode: a few players on the same side. They cannot hurt one another, and the match is
    /// won by the last team with anyone left in it. Each still has their own health.
    /// </summary>
    public sealed class Team
    {
        public int Id;
        /// <summary>Who is in it: Player, and target ids.</summary>
        public readonly List<int> Members = new List<int>();
        /// <summary>Spare lives, which they hold in common.</summary>
        public int Lives;
        /// <summary>Every one of them has been knocked out of the match.</summary>
        public bool Out;
    }

    public sealed class WeaponStats
    {
        public int Shots;
        /// <summary>Shots that damaged at least one target.</summary>
        public int Hits;
        public double Damage;
        public int Kills;
    }

    public sealed partial class World
    {
        private const int PLAYER = Consts.Player;
        private const int NOBODY = Consts.Nobody;
        private const int W_ROCKET = Consts.WRocket;
        private const int W_ORB = Consts.WOrb;
        private const double TICK_DT = Consts.TickDt;
        private const double GLIDE_HOVER = Consts.GlideHover;

        /// <summary>How many bots close in on the player at once in a deathmatch, and from how far away anyone is hunted.</summary>
        private const int BotHunters = 3;
        private const double BotHuntRange = 700;
        /// <summary>Bots open fire inside this distance, given a clear line of sight...</summary>
        private const double BotRange = 280;
        /// <summary>...which they check this often...</summary>
        private const double BotLookInterval = 0.12;
        /// <summary>...and only after having had their prey in view for this long.</summary>
        private const double BotReaction = 0.6;
        /// <summary>Nobody is shot at for this long after appearing.</summary>
        private const double SpawnGrace = 2.5;
        /// <summary>Aim error (standard deviation, radians) of a perfect shot and of a hopeless one.</summary>
        private const double BotErrorBest = (0.6 * Math.PI) / 180;
        private const double BotErrorWorst = (7.5 * Math.PI) / 180;
        private const int BotBurst = 5;
        private const double BotBurstSpacing = 0.13;
        /// <summary>A bot in a free-for-all keeps after whoever it has unless someone else is this much closer.</summary>
        private const double BotLoyalty = 1.3;

        /// <summary>The most a shot is ever started ahead for a far-off player: a tenth of a second.</summary>
        private const int MaxLeadTicks = 12;
        /// <summary>How many ticks of where everybody was are kept, for shots from players who see the world late.</summary>
        public const int PastTicks = 48;
        /// <summary>Kept for each: where, how fast, and whether up at all.</summary>
        private const int PastStride = 7;

        /// <summary>Battle royale: anyone this far below where the sand used to be is gone.</summary>
        private const double VoidDepth = 50;
        /// <summary>Whoever hurt you within this long of your going over the edge gets the credit for it.</summary>
        private const double FallCreditTime = 8;
        /// <summary>Nobody comes back once there is less ground than this left to come back to.</summary>
        private const double LastGround = 30;
        /// <summary>Those knocked out watch the rest of the match from this far above the sand.</summary>
        private const double SpectatorHeight = 55;

        public readonly MapData Map;
        public readonly GameMode Mode;
        /// <summary>A battle royale of any kind: the ground goes, and lives are what bring you back.</summary>
        public readonly bool Royale;
        /// <summary>Team mode: the teams (empty otherwise). The player's is the first.</summary>
        public readonly List<Team> Teams = new List<Team>();
        /// <summary>What a player's health starts at, and settles back to.</summary>
        public const double HealthBase = Consts.PlayerMaxHealth;
        /// <summary>The ground. In a battle royale it is this match's own, because it changes as the match goes on.</summary>
        public readonly Heightfield Terrain;
        public readonly PlayerState Player;
        /// <summary>Player origin at the previous tick, for render interpolation.</summary>
        public readonly Vec3 PrevOrigin = new Vec3();
        public readonly List<Projectile> Projectiles = new List<Projectile>();
        public readonly List<Target> Targets = new List<Target>();
        /// <summary>What has fallen from the sky and not yet been taken.</summary>
        public readonly List<Pickup> Pickups = new List<Pickup>();
        /// <summary>When the next batch falls.</summary>
        public double NextDropAt;
        /// <summary>Appended to as things happen; the presentation layer drains it.</summary>
        public readonly EventList Events = new EventList();
        public readonly WeaponStats[] Stats = new WeaponStats[Consts.WeaponCount];
        /// <summary>Battle royale: where the edge of the ground is, and what it is doing.</summary>
        public readonly Zone Zone;

        public int Tick;
        public double Time;
        public double TopSpeed;
        public int Deaths;
        /// <summary>The match is decided. In a battle royale the ground stops falling and nothing more is decided.</summary>
        public bool Over;
        /// <summary>Where the player finished (1 for the winner), or 0 while they are still in it.</summary>
        public int Place;
        /// <summary>Battle royale: the most spare lives anyone may hold just now. It falls as the ground goes.</summary>
        public int LifeCap = Consts.RoyaleMaxLives;

        /// <summary>Movement tuning. Fields may be changed at any time.</summary>
        public readonly GlideTuning Glide = new GlideTuning();
        /// <summary>This world's weapon definitions; safe to adjust at runtime.</summary>
        public readonly WeaponDef[] Weapons = Sim.Weapons.Stock();
        /// <summary>What is built on the ground of this map (see Solids.cs), or null.</summary>
        public readonly Solids Solids;
        /// <summary>
        /// The classes, by id (see Classes.cs). The Rocket Guy's weapons and movement are `Weapons`
        /// and `Glide` themselves; the others' are worked out from those (call RefreshClasses after
        /// changing them).
        /// </summary>
        public readonly ClassDef[] Classes;
        /// <summary>Multiplier on all knockback the player receives.</summary>
        public double KnockbackScale = 1;
        /// <summary>Multiplier on how fast the training targets travel.</summary>
        public double TargetSpeed = 1;
        /// <summary>Skier bots hunt and fire on sight.</summary>
        public bool BotsShoot = true;
        /// <summary>0..1: how well they aim.</summary>
        public double BotAccuracy = 0.5;
        /// <summary>Hard bots: quicker to open fire, firing far more, and missing far less.</summary>
        public bool BotHard;
        /// <summary>Multiplier on the damage (and knockback) their shots do to people.</summary>
        public double BotDamage = 0.4;
        /// <summary>Health everyone gets back, per second.</summary>
        public double HealthRegen = Consts.HealthRegenRate;
        /// <summary>Fraction of the damage done to another player that is added to the attacker's maximum health.</summary>
        public double HealthGain = Consts.MaxHealthGain;
        /// <summary>How long the repeater fires before it overheats, and how long it then takes to cool.</summary>
        public double PulseHeatTime = Consts.PulseHeatTime;
        public double PulseCoolTime = Consts.PulseCoolTime;
        /// <summary>Deathmatch: kills so far, by who made them (Player, or a target's id), and how many win it.</summary>
        public readonly Dictionary<int, int> Scores = new Dictionary<int, int>();
        public int ScoreLimit = Consts.DeathmatchScore;
        /// <summary>Battle royale: how fast the ground's timetable runs.</summary>
        public double ZonePace = 1;

        /// <summary>
        /// How long word from each far-off player takes to get here and back, in seconds, by who
        /// they are (Player or a target id). Their shots are started that far along (see Launch).
        /// </summary>
        public readonly Dictionary<int, double> Lag = new Dictionary<int, double>();
        /// <summary>
        /// Online, on the server: for each far-off player, the tick at which they were being shown
        /// everybody else when they sent the command now being acted on. Their shots are judged
        /// against the world as it was then, so that what was under the crosshair is what is hit.
        /// </summary>
        public readonly Dictionary<int, double> View = new Dictionary<int, double>();
        /// <summary>Where everybody was over the last few ticks: the player first, then each target.</summary>
        private double[] past;
        /// <summary>While a late shot is being caught up, how many ticks short of the present it still is.</summary>
        private int catching;

        private readonly Rng rng;
        private readonly GlideEnv glideEnv;
        private readonly GlideEnv botEnv;
        private readonly TargetCtx targetCtx;
        private int nextProjectileId = 1;
        private readonly int teamSize;
        /// <summary>Team mode: which team each player (Player or a target id) is on.</summary>
        private readonly Dictionary<int, Team> teamOf = new Dictionary<int, Team>();
        /// <summary>When the player last appeared at a spawn point.</summary>
        private double playerSpawnTime;
        /// <summary>Who last hurt the player (other than themselves), when, and with what.</summary>
        private int playerHitBy = NOBODY;
        private double playerHitTime = -100;
        private int playerHitWeapon = W_ROCKET;
        /// <summary>Filled in by Mark(): whether the one just looked up is on the ground, and when they appeared.</summary>
        private bool markGrounded;
        private double markHover = Consts.GlideHover;
        private double markSpawnTime;

        // Scratch, this world's own (so that several worlds can run at once).
        private readonly Trace tr = new Trace();
        private readonly Vec3 eye = new Vec3();
        private readonly Vec3 fwd = new Vec3();
        private readonly Vec3 start = new Vec3();
        private readonly Vec3 end = new Vec3();
        private readonly Vec3 hitPos = new Vec3();
        private readonly Vec3 hitNormal = new Vec3();
        private readonly Vec3 dir = new Vec3();
        private readonly Vec3 aimAt = new Vec3();
        private readonly Vec3 relVel = new Vec3();
        private readonly Vec3 botFwd = new Vec3();
        private readonly Vec3 spot = new Vec3();
        /// <summary>Where someone a bot is looking at is (the centre of their orb) and how they are moving: see Mark().</summary>
        private readonly Vec3 markPos = new Vec3();
        private readonly Vec3 markVel = new Vec3();
        private readonly Vec3 sawPos = new Vec3();
        private readonly Vec3 sawVel = new Vec3();
        private readonly Vec3 hitAt = new Vec3();
        private readonly List<Target> nearTargets = new List<Target>();
        private readonly List<double> nearDistances = new List<double>();
        private readonly List<int> nearOrder = new List<int>();

        /// <summary>What a person at the controls of a target is taken to be holding before any word has come from them.</summary>
        private static readonly UserCmd Idle = new UserCmd { Ski = true };

        public World(MapData map, uint seed = 1337)
        {
            Map = map;
            RoyaleDef rd = map.Royale;
            Zone = rd == null ? new Zone() : new Zone(rd.Rim ?? Zone.DefaultRim, rd.Close ?? Zone.DefaultClose, rd.Curve ?? 1);
            int size = rd == null ? 1 : rd.TeamSize;
            Mode = rd == null ? GameMode.Deathmatch : size == 2 ? GameMode.Duos : size > 1 ? GameMode.Teams : GameMode.Royale;
            Objective = rd == null ? map.Objective : null;
            if (Objective != null) Mode = Objective.Flags ? GameMode.Ctf : GameMode.Domination;
            Royale = rd != null;
            teamSize = size;
            Heightfield t = map.Terrain;
            Terrain = rd != null ? new Heightfield(t.Cells, t.CellSize, t.Heights) : t;
            rng = new Rng(seed);
            Player = new PlayerState();
            // (A match the Gorbs build in has its own, so that what they build goes when the match does.)
            Solids = map.Solids != null && map.Objective != null && rd == null ? map.Solids.Copy() : map.Solids;
            glideEnv = new GlideEnv { Terrain = Terrain, Solids = Solids, Tuning = Glide, PlayRadius = map.PlayRadius, Ceiling = map.Ceiling, Events = Events };
            // Bots share the terrain and tuning but nobody needs to hear them land.
            botEnv = new GlideEnv { Terrain = Terrain, Solids = Solids, Tuning = Glide, PlayRadius = map.PlayRadius, Ceiling = map.Ceiling, Events = null };
            targetCtx = new TargetCtx { Dt = TICK_DT, Time = 0, Rng = rng, SpeedScale = 1, Glide = botEnv, SafeRadius = map.PlayRadius };
            for (int i = 0; i < Consts.WeaponCount; i++) Stats[i] = new WeaponStats();
            Classes = Sim.Classes.Build(Weapons, Glide);
            Player.Class = Player.NextClass = Sim.Classes.Is(map.PlayerClass) ? map.PlayerClass : Sim.Classes.Rocket;
            for (int i = 0; i < map.Targets.Count; i++)
            {
                Target made = Sim.Targets.Create(i, map.Targets[i], rng, botEnv);
                made.NextClass = Sim.Classes.Is(map.Targets[i].Class) ? map.Targets[i].Class : Sim.Classes.Rocket;
                ApplyClass(made);
                Targets.Add(made);
            }
            NextDropAt = rng.Range(Consts.DropIntervalMin, Consts.DropIntervalMax);
            if (rd != null) LineUp(rd.Ring);
            else if (Objective != null) Muster();
            else RespawnPlayer(0);
        }

        public void ResetStats()
        {
            foreach (WeaponStats s in Stats)
            {
                s.Shots = 0;
                s.Hits = 0;
                s.Damage = 0;
                s.Kills = 0;
            }
            TopSpeed = 0;
            Deaths = 0;
        }

        /// <summary>How many players (you and the skiers) there are in all; in team mode, how many teams.</summary>
        public int Players
        {
            get
            {
                if (Teams.Count > 0) return Teams.Count;
                int n = 1;
                for (int i = 0; i < Targets.Count; i++) if (Targets[i].Body != null) n++;
                return n;
            }
        }

        /// <summary>The player is in the world and on their feet: not knocked out, and not waiting to come back.</summary>
        public bool PlayerUp
        {
            get { return Player.Alive && !Player.Down; }
        }

        /// <summary>Battle royale: how many of them (players, or teams) have not been knocked out of the match.</summary>
        public int Standing
        {
            get
            {
                int n = 0;
                if (Teams.Count > 0)
                {
                    for (int i = 0; i < Teams.Count; i++) if (!Teams[i].Out) n++;
                    return n;
                }
                n = Player.Alive ? 1 : 0;
                for (int i = 0; i < Targets.Count; i++)
                {
                    Target t = Targets[i];
                    if (t.Body != null && !t.Out) n++;
                }
                return n;
            }
        }

        /// <summary>Which team someone (Player or a target id) is on, or null.</summary>
        public Team TeamOf(int id)
        {
            Team team;
            return teamOf.TryGetValue(id, out team) ? team : null;
        }

        /// <summary>Battle royale: everyone evenly spaced round the rim, facing in, with a life in hand.</summary>
        private void LineUp(double ring)
        {
            var bots = new List<Target>();
            for (int i = 0; i < Targets.Count; i++) if (Targets[i].Body != null) bots.Add(Targets[i]);
            int n = bots.Count + 1;
            double turn = rng.Range(0, M.Tau);
            Terrain.CollapseRadius = Zone.Radius;
            int size = teamSize;
            double groups = (double)n / size;
            for (int i = 0; i < n; i++)
            {
                // Teams start together: each team has its own stretch of the rim, its members a short way apart.
                int g = i / size;
                double a = size > 1 ? turn + (g / groups) * Math.PI * 2 + ((i % size) - (size - 1) / 2.0) * (22 / ring) : turn + ((double)i / n) * Math.PI * 2;
                double x = M.Cos(a) * ring;
                double z = M.Sin(a) * ring;
                if (i == 0)
                {
                    PlacePlayer(x, z, M.Atan2(x, z));
                }
                else
                {
                    Target t = bots[i - 1];
                    Sim.Targets.Place(t, rng, 0, botEnv, x, z);
                    ApplyClass(t);
                    t.Lives = Consts.RoyaleStartLives;
                }
                if (size > 1)
                {
                    Team team;
                    if (g < Teams.Count)
                    {
                        team = Teams[g];
                    }
                    else
                    {
                        team = new Team { Id = g, Lives = size, Out = false };
                        Teams.Add(team);
                    }
                    int id = i == 0 ? PLAYER : bots[i - 1].Id;
                    team.Members.Add(id);
                    teamOf[id] = team;
                }
            }
            Player.Lives = Consts.RoyaleStartLives;
            if (size > 1) LifeCap = size + 2;
            ShareLives();
        }

        /// <summary>Are these two (Player or target ids) on the same team? Never, when there are no teams.</summary>
        public bool Allies(int a, int b)
        {
            Team team;
            if (!teamOf.TryGetValue(a, out team)) return false;
            Team other;
            return teamOf.TryGetValue(b, out other) && team == other;
        }

        /// <summary>Teams: show every member the team's stock of lives as their own, which is what everything else reads.</summary>
        private void ShareLives()
        {
            for (int i = 0; i < Teams.Count; i++)
            {
                Team team = Teams[i];
                for (int m = 0; m < team.Members.Count; m++)
                {
                    int id = team.Members[m];
                    if (id == PLAYER) Player.Lives = team.Lives;
                    else Targets[id].Lives = team.Lives;
                }
            }
        }

        /// <summary>Stand the player on the ground at (x, z), good as new.</summary>
        private void PlacePlayer(double x, double z, double yaw)
        {
            PlayerState p = Player;
            // The position only says where; the ground says how high.
            Sim.Glide.PlaceOnTerrain(p, Terrain, x, z);
            PrevOrigin.Copy(p.Origin);
            p.Energy = Consts.EnergyMax;
            p.EnergyDelay = 0;
            p.Yaw = yaw;
            p.Pitch = 0;
            p.Class = p.NextClass;
            p.MaxHealth = Classes[p.Class].Health;
            p.Health = p.MaxHealth;
            p.LastDamageTime = -100;
            p.Alive = true;
            p.Down = false;
            p.DamageUntil = -1;
            p.Heat = 0;
            p.Overheated = false;
            playerSpawnTime = Time;
            playerHitBy = NOBODY;
            {
                GameEvent ev = Events.Emit(EventType.Respawn);
                ev.Yaw = yaw;
            }
        }

        /// <summary>
        /// Move the player to a spawn point (a specific one, or a random one). Not in a battle
        /// royale, where lives are what bring you back.
        /// </summary>
        public void RespawnPlayer(int index = -1)
        {
            if (Royale) return;
            if (Objective != null)
            {
                // At your own base.
                double bx, bz, byaw;
                SpawnSpot(0, out bx, out bz, out byaw);
                PlacePlayer(bx, bz, byaw);
                return;
            }
            List<SpawnPoint> spawns = Map.Spawns;
            PlayerState p = Player;
            int pick = index >= 0 ? index % spawns.Count : rng.Int(spawns.Count);
            if (index < 0 && spawns.Count > 1)
            {
                // Never the spawn nearest to where you are now: respawning should
                // always take you somewhere else, not put you back where you stand.
                int nearest = 0;
                double best = double.PositiveInfinity;
                for (int i = 0; i < spawns.Count; i++)
                {
                    Vec3 s = spawns[i].Pos;
                    double ddx = s.X - p.Origin.X;
                    double ddy = s.Y - p.Origin.Y;
                    double ddz = s.Z - p.Origin.Z;
                    double d = ddx * ddx + ddy * ddy + ddz * ddz;
                    if (d < best)
                    {
                        best = d;
                        nearest = i;
                    }
                }
                if (pick == nearest) pick = (pick + 1 + rng.Int(spawns.Count - 1)) % spawns.Count;
            }
            SpawnPoint sp = spawns[pick];
            PlacePlayer(sp.Pos.X, sp.Pos.Z, sp.Yaw);
        }

        /// <summary>Height of the eye (and of the muzzle) above the player's origin.</summary>
        public double EyeHeight()
        {
            return Classes[Player.Class].Hover;
        }

        /// <summary>
        /// The burst: a shove, all at once, the way the movement keys point (straight ahead with
        /// none held). Whatever speed the body had against it is thrown away first: a burst the
        /// other way sends you the other way. Returns whether it went off (it does nothing unless
        /// asked for and `ready`).
        /// </summary>
        private static bool BurstMove(GlideBody b, UserCmd cmd, bool ready, double pace)
        {
            if (!cmd.Burst || !ready) return false;
            double f = cmd.Forward == 0 && cmd.Right == 0 ? 1 : cmd.Forward;
            double sy = M.Sin(cmd.Yaw);
            double cy = M.Cos(cmd.Yaw);
            double bx = -sy * f + cy * cmd.Right;
            double bz = -cy * f - sy * cmd.Right;
            double bl = M.Or(M.Hypot(bx, bz), 1);
            double ux = bx / bl;
            double uz = bz / bl;
            double along = b.Velocity.X * ux + b.Velocity.Z * uz;
            if (along < 0)
            {
                b.Velocity.X -= ux * along;
                b.Velocity.Z -= uz * along;
            }
            b.Velocity.X += ux * (Consts.BurstSpeed * pace);
            b.Velocity.Z += uz * (Consts.BurstSpeed * pace);
            return true;
        }

        /// <summary>
        /// The player's own movement for one tick: the burst, and the glide. This is all of a tick
        /// that a far-off player's own machine works out ahead of being told (see Net/Client.cs),
        /// so it is kept apart, and can be run `quiet`, saying nothing of what happened, when it
        /// is being gone over again.
        /// </summary>
        public void MovePlayer(UserCmd cmd, double time, bool quiet)
        {
            PlayerState p = Player;
            ClassDef k = Classes[p.Class];
            if (BurstMove(p, cmd, time >= p.BurstAt, k.Pace))
            {
                p.BurstAt = time + Consts.BurstCooldown;
                if (!quiet) Events.Emit(EventType.Burst);
            }
            GlideEnv env = quiet ? botEnv : glideEnv;
            env.Tuning = k.Glide;
            Sim.Glide.Move(p, cmd, TICK_DT, env);
        }

        /// <summary>
        /// A far-off player's own machine, getting ahead of the news: their own movement and their
        /// own triggers for one tick, and the clock. Everything else in the world is as it was
        /// last told.
        /// </summary>
        public void Predict(UserCmd cmd)
        {
            PlayerState p = Player;
            PrevOrigin.Copy(p.Origin);
            p.Yaw = cmd.Yaw;
            p.Pitch = cmd.Pitch;
            if (PlayerUp)
            {
                MovePlayer(cmd, Time, false);
                UpdateGun(p, cmd, TICK_DT, PLAYER);
            }
            Tick++;
            Time = Tick * TICK_DT;
        }

        /// <summary>Put a person at the controls of a target (a skier), in place of the bot. Their inputs go in its `Cmd`.</summary>
        public void SetHuman(int id, bool on = true)
        {
            Target t = id >= 0 && id < Targets.Count ? Targets[id] : null;
            if (t == null || t.Body == null) throw new InvalidOperationException("target " + id + " cannot be played");
            t.Human = on;
            t.Cmd = null;
            t.Prey = NOBODY;
            t.Hunting = false;
        }

        /// <summary>
        /// Online, deathmatch: nobody is in this seat (Player, or a target's id). Whoever was is
        /// gone from the world, and does not come back until someone takes the seat (see Occupy).
        /// </summary>
        public void Vacate(int id)
        {
            if (id == PLAYER)
            {
                PlayerState p = Player;
                p.Down = true;
                p.Health = 0;
                p.RespawnAt = double.PositiveInfinity;
                p.Velocity.Set(0, 0, 0);
                return;
            }
            Target t = Targets[id];
            SetHuman(id, false);
            t.Alive = false;
            t.Health = 0;
            t.RespawnAt = double.PositiveInfinity;
        }

        /// <summary>Online, deathmatch: a person takes a seat: an empty one, which comes to life, or (a target's) a bot's.</summary>
        public void Occupy(int id)
        {
            if (id == PLAYER)
            {
                Player.RespawnAt = Time;
                Scores[PLAYER] = 0;
                return;
            }
            Target t = Targets[id];
            SetHuman(id);
            Scores[id] = 0;
            if (!t.Alive) t.RespawnAt = Math.Min(t.RespawnAt, Time);
        }

        /// <summary>
        /// Online, battle royale: the person in this seat has left, and nobody is taking it over.
        /// They are out of the match, quietly: no kill for anyone, and no lives lost by their team.
        /// </summary>
        public void Drop(int id)
        {
            if (id == PLAYER)
            {
                PlayerState p = Player;
                if (!p.Alive) return;
                p.Alive = false;
                p.Down = false;
                p.Health = 0;
            }
            else
            {
                Target t = Targets[id];
                t.Human = false;
                t.Cmd = null;
                if (t.Out) return;
                t.Alive = false;
                t.Out = true;
                t.Health = 0;
                t.RespawnAt = double.PositiveInfinity;
            }
            MemberOut(id, NOBODY);
            CheckOver();
        }

        /// <summary>Number the shots fired from here on from `n` (so that two numberings need never meet).</summary>
        public void ProjectileIdsFrom(int n)
        {
            nextProjectileId = n;
        }

        /// <summary>One tick of a target with a person at its controls: what the player's own tick is, with their inputs.</summary>
        private void UpdateHuman(Target t, double dt)
        {
            UserCmd cmd = t.Cmd ?? Idle;
            GlideBody b = t.Body;
            ClassDef k = Classes[t.Class];
            if (BurstMove(b, cmd, Time >= t.BurstAt, k.Pace)) t.BurstAt = Time + Consts.BurstCooldown;
            botEnv.Tuning = k.Glide;
            Sim.Glide.Move(b, cmd, dt, botEnv);
            t.Pos.Set(b.Origin.X, b.Origin.Y + t.Hover, b.Origin.Z);
            t.Vel.Copy(b.Velocity);
            UpdateGun(t, cmd, dt, t.Id);
        }

        private bool IsHuman(int id)
        {
            return id >= 0 && id < Targets.Count && Targets[id].Human;
        }

        /// <summary>Bots do less than full damage to people (`BotDamage`); people do all of theirs to one another.</summary>
        private double Soften(int attacker)
        {
            return attacker >= 0 && !Targets[attacker].Human ? BotDamage : 1;
        }

        /// <summary>Advance the whole simulation by one fixed tick.</summary>
        public void Step(UserCmd cmd)
        {
            double dt = TICK_DT;
            PlayerState p = Player;
            bool royale = Royale;

            // Remember where everything was, for interpolated rendering.
            PrevOrigin.Copy(p.Origin);
            for (int i = 0; i < Projectiles.Count; i++)
            {
                Projectile pr = Projectiles[i];
                if (pr.Active) pr.Prev.Copy(pr.Pos);
            }
            for (int i = 0; i < Targets.Count; i++) Targets[i].Prev.Copy(Targets[i].Pos);

            p.Yaw = cmd.Yaw;
            p.Pitch = cmd.Pitch;
            if (p.Down && p.Alive && Time >= p.RespawnAt) RevivePlayer();
            if (PlayerUp)
            {
                MovePlayer(cmd, Time, false);
                // When you are flying, all of your speed counts.
                double speed = M.Hypot(p.Velocity.X, p.Velocity.Y, p.Velocity.Z);
                if (speed > TopSpeed) TopSpeed = speed;
                UpdateGun(p, cmd, dt, PLAYER);
            }
            if (View.Count > 0) Remember();
            UpdateProjectiles(dt);

            if (royale && !Over)
            {
                if (Zone.Advance(dt * ZonePace)) Events.Emit(EventType.Zone);
                Terrain.CollapseRadius = Zone.Radius;
                // Fewer lives can be held as the match goes on: three, then two, then one.
                // (For a team's shared stock: five, then three, then one.)
                int third = Math.Min(2, (int)Math.Floor(Zone.Progress * 3));
                int cap = Teams.Count > 0 ? Math.Max(1, teamSize + 2 - third * 2) : Consts.RoyaleMaxLives - third;
                if (cap < LifeCap)
                {
                    LifeCap = cap;
                    if (p.Lives > cap) p.Lives = cap;
                    for (int i = 0; i < Targets.Count; i++) if (Targets[i].Lives > cap) Targets[i].Lives = cap;
                    for (int i = 0; i < Teams.Count; i++) if (Teams[i].Lives > cap) Teams[i].Lives = cap;
                    {
                        GameEvent ev = Events.Emit(EventType.LifeCap);
                        ev.Cap = cap;
                    }
                }
            }

            TargetCtx ctx = targetCtx;
            ctx.Time = Time;
            ctx.SpeedScale = TargetSpeed;
            ctx.SafeRadius = SafeRadius();
            if (Tick % 60 == 0)
            {
                if (royale || Objective != null) ChoosePrey();
                else AssignHunters();
            }
            if (Objective != null && !Over)
            {
                UpdateObjective(dt);
                DirectBots();
            }
            for (int i = 0; i < Targets.Count; i++)
            {
                Target t = Targets[i];
                if (!t.Alive)
                {
                    if (Time >= t.RespawnAt) ReviveTarget(t);
                    continue;
                }
                if (t.Human)
                {
                    UpdateHuman(t, dt);
                    continue;
                }
                if (t.Body != null && t.Prey != NOBODY) FollowPrey(t);
                // (Each moves as its class does.)
                ClassDef k = Classes[t.Class];
                botEnv.Tuning = k.Glide;
                // (With a long way to go and somewhere to be, they do not dawdle.)
                ctx.SpeedScale = TargetSpeed * k.Pace * (Objective != null ? ObjectiveHurry : 1);
                Sim.Targets.Update(t, ctx);
                if (t.Body != null) UpdateBotFire(t, dt);
            }

            if (Gorbs != null && !Over) UpdateGorbs(dt);
            if (royale && !Over) UpdateFalls();
            UpdatePickups(dt);

            // Health comes back by itself, slowly, for every player.
            double heal = HealthRegen * dt;
            if (heal > 0)
            {
                if (PlayerUp && p.Health < p.MaxHealth) p.Health = Math.Min(p.MaxHealth, p.Health + heal);
                for (int i = 0; i < Targets.Count; i++)
                {
                    Target t = Targets[i];
                    if (t.Body != null && t.Alive && t.Health < t.MaxHealth) t.Health = Math.Min(t.MaxHealth, t.Health + heal);
                }
            }

            ShareLives();
            Tick++;
            Time = Tick * dt;
        }

        private readonly Vec3 wallNormal = new Vec3();

        /// <summary>Is the ground, or something built on it, between these two points?</summary>
        public bool Hidden(double sx, double sy, double sz, double ex, double ey, double ez)
        {
            return Terrain.RayBlocked(sx, sy, sz, ex, ey, ez) || (Solids != null && Solids.Blocked(sx, sy, sz, ex, ey, ez));
        }

        // --- classes -------------------------------------------------------------

        /// <summary>The class of someone (Player, or a target's id).</summary>
        public ClassDef ClassOf(int id)
        {
            return Classes[id == PLAYER ? Player.Class : id >= 0 && id < Targets.Count ? Targets[id].Class : Sim.Classes.Rocket];
        }

        /// <summary>What a target's health starts at and settles back to: its class's, if it is a player.</summary>
        private double BaseHealth(Target t)
        {
            return t.Body != null ? Classes[t.Class].Health : t.Def.Health;
        }

        /// <summary>A skier that has just been put down somewhere becomes the class it is to be: that size, with that health.</summary>
        private void ApplyClass(Target t)
        {
            if (t.Body == null) return;
            t.Class = t.NextClass;
            ClassDef k = Classes[t.Class];
            t.Radius = k.Radius;
            // (Its middle goes up or down with it: its feet stay where they are.)
            t.Pos.Y += k.Hover - t.Hover;
            t.Hover = k.Hover;
            t.MaxHealth = k.Health;
            t.Health = t.MaxHealth;
        }

        /// <summary>The player can change class where they stand: they are not up, or have only just appeared, or it is all over.</summary>
        public bool ClassChangeFree
        {
            get { return Over || !PlayerUp || Time - playerSpawnTime < SpawnGrace; }
        }

        /// <summary>The weapons or the movement of the world have been changed: tell the other classes' from them again.</summary>
        public void RefreshClasses()
        {
            Sim.Classes.Refresh(Classes);
        }

        /// <summary>
        /// Someone (Player, or a target's id) chooses a class. It is what they will be the next
        /// time they appear. Anyone up and about dies of the change, unless they have only just
        /// appeared (within the time nobody is shot at), when they simply become it where they stand.
        /// </summary>
        public void ChooseClass(int id, int to)
        {
            if (!Sim.Classes.Is(to)) return;
            if (id == PLAYER)
            {
                PlayerState p = Player;
                p.NextClass = to;
                if (p.Class == to || !PlayerUp) return;
                if (Over || Time - playerSpawnTime < SpawnGrace)
                {
                    p.Class = to;
                    p.MaxHealth = Classes[to].Health;
                    p.Health = p.MaxHealth;
                }
                else
                {
                    DownPlayer(PLAYER, false, -1);
                }
                return;
            }
            if (id < 0 || id >= Targets.Count || Targets[id].Body == null) return;
            Target t = Targets[id];
            t.NextClass = to;
            if (t.Class == to || !t.Alive) return;
            if (Over || Time - t.SpawnTime < SpawnGrace) ApplyClass(t);
            else DownTarget(t, t.Id, false, -1);
        }

        // --- weapons -------------------------------------------------------------

        /// <summary>
        /// Both weapons are always to hand, each with its own cooldown: the blast on one button,
        /// the repeater on the other. The repeater also runs hot: every shot heats it, it cools
        /// whenever it is not firing, and if it gets all the way hot it shuts off until it is
        /// stone cold again.
        /// </summary>
        private void UpdateGun(IGunner p, UserCmd cmd, double dt, int owner)
        {
            double[] refire = p.Refire;
            bool pulsed = false;
            // (A class with a scope has nothing on the second trigger.)
            bool scope = ClassOf(owner).Scope;
            for (int i = 0; i < Consts.WeaponCount; i++)
            {
                if (refire[i] > 0) refire[i] -= dt;
                bool held = i == W_ROCKET ? cmd.Attack : cmd.Pulse && !p.Overheated && !scope;
                if (!held)
                {
                    // No banking of unused time: only carry the remainder between
                    // consecutive shots so sustained fire holds its exact rate.
                    if (refire[i] < 0) refire[i] = 0;
                }
                else if (refire[i] <= 0)
                {
                    WeaponDef def = ClassOf(owner).Weapons[i];
                    Fire(def, cmd, owner);
                    refire[i] += def.Refire;
                    if (i == W_ORB)
                    {
                        pulsed = true;
                        p.Heat += def.Refire / PulseHeatTime;
                        if (p.Heat >= 1)
                        {
                            p.Heat = 1;
                            p.Overheated = true;
                        }
                    }
                }
                else if (i == W_ORB)
                {
                    pulsed = true; // between shots of a burst: still firing, not cooling
                }
            }
            if (!pulsed && p.Heat > 0)
            {
                p.Heat -= dt / PulseCoolTime;
                if (p.Heat <= 0)
                {
                    p.Heat = 0;
                    p.Overheated = false;
                }
            }
        }

        private void Fire(WeaponDef def, UserCmd cmd, int owner)
        {
            Target t = owner == PLAYER ? null : Targets[owner];
            PlayerState p = Player;
            // The eye is the centre of the orb, whoever's it is.
            if (t != null) eye.Copy(t.Pos);
            else eye.Set(p.Origin.X, p.Origin.Y + EyeHeight(), p.Origin.Z);
            V.AngleVectors(cmd.Yaw, cmd.Pitch, fwd);

            // Shots come from the eye so they land exactly on the crosshair. They
            // start a little way out, unless the ground is closer than that.
            V.Ma(start, eye, fwd, Consts.MuzzleForward);
            Terrain.TraceRay(tr, eye, start);
            if (tr.Fraction < 1) start.Copy(tr.EndPos);
            if (Solids != null)
            {
                // ...or a wall is.
                double wall = Solids.Trace(eye.X, eye.Y, eye.Z, start.X, start.Y, start.Z, null);
                if (wall < 1) V.Lerp(start, eye, start, Math.Max(0, wall - 0.05));
            }

            double lag;
            if (!Lag.TryGetValue(owner, out lag)) lag = 0;
            Launch(def, owner, start, fwd, t != null ? t.Body.Velocity : p.Velocity, lag);
            if (t == null) Stats[def.Id].Shots++;
        }

        /// <summary>Put a projectile into the world. `velocity` is the shooter's own, part of which the shot may carry.</summary>
        private void Launch(WeaponDef def, int owner, Vec3 from, Vec3 direction, Vec3 velocity, double lag = 0)
        {
            Projectile pr = null;
            for (int i = 0; i < Projectiles.Count; i++)
            {
                if (!Projectiles[i].Active)
                {
                    pr = Projectiles[i];
                    break;
                }
            }
            if (pr == null)
            {
                pr = new Projectile();
                Projectiles.Add(pr);
            }
            pr.Id = nextProjectileId++;
            pr.Weapon = def.Id;
            pr.Class = def.Class;
            pr.Owner = owner;
            pr.Active = true;
            pr.Age = 0;
            pr.GoesOff = 0;
            pr.From.Copy(from);
            pr.Pos.Copy(from);
            pr.Prev.Copy(from);
            // Optionally carry some of the shooter's own velocity (see WeaponDef.Inherit).
            double k = def.Inherit;
            pr.Vel.Set(direction.X * def.Speed + velocity.X * k, direction.Y * def.Speed + velocity.Y * k, direction.Z * def.Speed + velocity.Z * k);
            // A far-off player pressed the trigger a moment before the word of it got here: the shot is put
            // where it would by now have been, so that it is where they see it.
            int ticks = (int)Math.Min(MaxLeadTicks, Math.Max(0, M.Round(lag / TICK_DT)));
            // And it meets people where its owner saw them: as long ago as their picture was old, less what has
            // just been made up.
            double view;
            pr.Back = !View.TryGetValue(owner, out view) ? 0 : (int)Math.Max(0, Math.Min(PastTicks - 1, M.Round(Tick + 1 - view) - ticks));
            GameEvent e = Events.Emit(EventType.Fire);
            e.Weapon = def.Id;
            e.Class = def.Class;
            e.ProjId = pr.Id;
            e.Owner = owner;
            e.Pos.Copy(from);
            e.Dir.Copy(direction);
            e.Vel.Copy(pr.Vel);
            if (ticks > 0) e.Lead = ticks * TICK_DT;
            for (int i = 0; i < ticks && pr.Active; i++)
            {
                catching = ticks - i;
                AdvanceProjectile(pr, TICK_DT);
            }
            catching = 0;
        }

        /// <summary>Note where everybody is this tick.</summary>
        private void Remember()
        {
            int n = Targets.Count + 1;
            if (past == null || past.Length != n * PastTicks * PastStride) past = new double[n * PastTicks * PastStride];
            double[] a = past;
            int o = (Tick % PastTicks) * n * PastStride;
            PlayerState p = Player;
            a[o] = p.Origin.X;
            a[o + 1] = p.Origin.Y + EyeHeight();
            a[o + 2] = p.Origin.Z;
            a[o + 3] = p.Velocity.X;
            a[o + 4] = p.Velocity.Y;
            a[o + 5] = p.Velocity.Z;
            a[o + 6] = PlayerUp ? 1 : 0;
            for (int i = 0; i < Targets.Count; i++)
            {
                Target t = Targets[i];
                o += PastStride;
                a[o] = t.Pos.X;
                a[o + 1] = t.Pos.Y;
                a[o + 2] = t.Pos.Z;
                a[o + 3] = t.Vel.X;
                a[o + 4] = t.Vel.Y;
                a[o + 5] = t.Vel.Z;
                a[o + 6] = t.Alive ? 1 : 0;
            }
        }

        /// <summary>
        /// Where somebody (-1 the player, else a target's place in the list) was, and how fast,
        /// `back` ticks ago: into `sawPos` and `sawVel`. False if they were not up then, or it is
        /// too long ago to say.
        /// </summary>
        private bool Saw(int index, int back)
        {
            double[] a = past;
            if (a == null || back >= PastTicks || back > Tick) return false;
            int n = Targets.Count + 1;
            int o = ((Tick - back) % PastTicks) * n * PastStride + (index + 1) * PastStride;
            if (a[o + 6] == 0) return false;
            sawPos.Set(a[o], a[o + 1], a[o + 2]);
            sawVel.Set(a[o + 3], a[o + 4], a[o + 5]);
            return true;
        }

        // --- bots ----------------------------------------------------------------

        /// <summary>Deathmatch: whichever person (the player, or anyone else who is one) is up and nearest to this bot.</summary>
        private int NearestPerson(Target t)
        {
            int who = NOBODY;
            double best = double.PositiveInfinity;
            if (PlayerUp)
            {
                Vec3 p = Player.Origin;
                best = M.Hypot(p.X - t.Pos.X, p.Y + EyeHeight() - t.Pos.Y, p.Z - t.Pos.Z);
                who = PLAYER;
            }
            for (int i = 0; i < Targets.Count; i++)
            {
                Target o = Targets[i];
                if (!o.Human || !o.Alive) continue;
                double d = M.Hypot(o.Pos.X - t.Pos.X, o.Pos.Y - t.Pos.Y, o.Pos.Z - t.Pos.Z);
                if (d < best)
                {
                    best = d;
                    who = o.Id;
                }
            }
            return who;
        }

        /// <summary>Is this player (Player, or a target's id) in the world right now?</summary>
        private bool Living(int id)
        {
            if (id == PLAYER) return PlayerUp;
            return id >= 0 && id < Targets.Count && Targets[id].Alive;
        }

        /// <summary>
        /// Look someone up for a bot that is after them: where the centre of their orb is and how
        /// it is moving go into `markPos` and `markVel`, the rest into the fields beside them.
        /// </summary>
        private void Mark(int id)
        {
            if (id == PLAYER)
            {
                PlayerState p = Player;
                markHover = EyeHeight();
                markPos.Set(p.Origin.X, p.Origin.Y + markHover, p.Origin.Z);
                markVel.Copy(p.Velocity);
                markGrounded = p.OnGround;
                markSpawnTime = playerSpawnTime;
            }
            else
            {
                Target t = Targets[id];
                markHover = t.Hover;
                markPos.Copy(t.Pos);
                markVel.Copy(t.Vel);
                markGrounded = t.Body != null ? t.Body.OnGround : false;
                markSpawnTime = t.SpawnTime;
            }
        }

        /// <summary>Give a bot someone new to go after (or nobody), and have it think again about where it is heading.</summary>
        private void SetPrey(Target t, int prey)
        {
            if (t.Prey == prey) return;
            t.Prey = prey;
            t.Hunting = prey != NOBODY;
            t.Sees = false;
            t.Sight = 0;
            t.Burst = 0;
            t.RetargetAt = Time;
        }

        /// <summary>Keep a hunting bot's idea of where its prey is up to date, and call it off if they are gone.</summary>
        private void FollowPrey(Target t)
        {
            if (!Living(t.Prey))
            {
                SetPrey(t, NOBODY);
            }
            else if (t.Prey == PLAYER)
            {
                t.PreyX = Player.Origin.X;
                t.PreyZ = Player.Origin.Z;
            }
            else
            {
                Target q = Targets[t.Prey];
                t.PreyX = q.Pos.X;
                t.PreyZ = q.Pos.Z;
            }
        }

        /// <summary>Deathmatch: the nearest few skier bots close in on the player; the rest go about their business.</summary>
        private void AssignHunters()
        {
            Vec3 o = Player.Origin;
            nearTargets.Clear();
            nearDistances.Clear();
            nearOrder.Clear();
            for (int i = 0; i < Targets.Count; i++)
            {
                Target t = Targets[i];
                if (t.Body == null) continue;
                double d = t.Alive && PlayerUp && BotsShoot ? M.Hypot(t.Pos.X - o.X, t.Pos.Z - o.Z) : double.PositiveInfinity;
                if (d < BotHuntRange)
                {
                    nearOrder.Add(nearTargets.Count);
                    nearTargets.Add(t);
                    nearDistances.Add(d);
                }
                else
                {
                    SetPrey(t, NOBODY);
                }
            }
            // Nearest first; the lower id first of two exactly as near.
            nearOrder.Sort((a, b) =>
            {
                double da = nearDistances[a];
                double db = nearDistances[b];
                if (da < db) return -1;
                if (da > db) return 1;
                return nearTargets[a].Id - nearTargets[b].Id;
            });
            for (int i = 0; i < nearOrder.Count; i++) SetPrey(nearTargets[nearOrder[i]], i < BotHunters ? PLAYER : NOBODY);
        }

        /// <summary>Battle royale: every bot goes after whoever is nearest to it, the player or another bot.</summary>
        private void ChoosePrey()
        {
            PlayerState p = Player;
            for (int i = 0; i < Targets.Count; i++)
            {
                Target t = Targets[i];
                if (t.Body == null || !t.Alive || t.Human) continue;
                if (!BotsShoot)
                {
                    SetPrey(t, NOBODY);
                    continue;
                }
                int best = NOBODY;
                double bestD = BotHuntRange;
                double current = double.PositiveInfinity;
                if (PlayerUp && !Allies(t.Id, PLAYER))
                {
                    double d = M.Hypot(p.Origin.X - t.Pos.X, p.Origin.Z - t.Pos.Z);
                    if (t.Prey == PLAYER) current = d;
                    if (d < bestD)
                    {
                        bestD = d;
                        best = PLAYER;
                    }
                }
                for (int j = 0; j < Targets.Count; j++)
                {
                    Target q = Targets[j];
                    if (q == t || q.Body == null || !q.Alive || Allies(t.Id, q.Id)) continue;
                    double d = M.Hypot(q.Pos.X - t.Pos.X, q.Pos.Z - t.Pos.Z);
                    if (q.Id == t.Prey) current = d;
                    if (d < bestD)
                    {
                        bestD = d;
                        best = q.Id;
                    }
                }
                // Not forever changing its mind between two who are about as far away.
                if (current < BotHuntRange && current < bestD * BotLoyalty) best = t.Prey;
                SetPrey(t, best);
            }
        }

        /// <summary>
        /// A skier bot's trigger finger. It fires when it has had a clear view of its prey for a
        /// moment, choosing a weapon for the range, aiming where they will be if they carry on as
        /// they are, and missing by an amount that depends on how good it is.
        /// </summary>
        private void UpdateBotFire(Target t, double dt)
        {
            double time = Time;
            // Its repeater cools whenever it is not in the middle of a burst, as yours does when you let go.
            if (t.Burst <= 0 && t.Heat > 0)
            {
                t.Heat -= dt / PulseCoolTime;
                if (t.Heat <= 0)
                {
                    t.Heat = 0;
                    t.Overheated = false;
                }
            }
            bool hard = BotHard;
            // In a deathmatch any bot that can see the player has a go, whether or not it is one of the hunters.
            // (Any person, that is: the nearest of them.)
            int prey = Royale || Objective != null ? t.Prey : NearestPerson(t);
            if (!BotsShoot || Over || prey == NOBODY || !Living(prey))
            {
                if (BotsShoot) BotShootBuild(t);
                t.Sees = false;
                t.Sight = 0;
                t.Burst = 0;
                return;
            }
            Mark(prey);
            if (time - markSpawnTime < SpawnGrace || time - t.SpawnTime < SpawnGrace)
            {
                t.Sees = false;
                t.Sight = 0;
                t.Burst = 0;
                return;
            }
            double px = markPos.X;
            double py = markPos.Y;
            double pz = markPos.Z;
            if (time >= t.NextLook)
            {
                t.NextLook = time + BotLookInterval;
                double d = M.Hypot(px - t.Pos.X, py - t.Pos.Y, pz - t.Pos.Z);
                t.Sees = d < BotRange && !Hidden(t.Pos.X, t.Pos.Y, t.Pos.Z, px, py, pz);
            }
            if (!t.Sees)
            {
                t.Sight = 0;
                t.Burst = 0;
                BotShootBuild(t);
                return;
            }
            t.Sight += dt;
            if (t.Sight < (hard ? BotReaction * 0.5 : BotReaction) || time < t.NextShot) return;

            double dist = M.Hypot(px - t.Pos.X, py - t.Pos.Y, pz - t.Pos.Z);
            double altitude = py - markHover - Terrain.Height(px, pz);
            // Blast at someone near the ground, where a miss still splashes, and the
            // more readily the closer they are; the repeater otherwise, in bursts.
            int weapon;
            if (t.Burst > 0) weapon = W_ORB;
            else if (altitude < 5) weapon = rng.Next() < (dist < 100 ? 0.65 : dist < 170 ? 0.4 : 0.25) ? W_ROCKET : W_ORB;
            else weapon = rng.Next() < 0.12 ? W_ROCKET : W_ORB;
            // An overheated repeater is no use: the blast has to do until it has cooled.
            if (weapon == W_ORB && (t.Overheated || Classes[t.Class].Scope))
            {
                // (Or one that is not there at all.)
                weapon = W_ROCKET;
                t.Burst = 0;
            }
            WeaponDef def = Classes[t.Class].Weapons[weapon];

            // Where they will be when the shot arrives, if they carry on as they are.
            GlideBody body = t.Body;
            relVel.Set(markVel.X - body.Velocity.X * def.Inherit, markVel.Y - body.Velocity.Y * def.Inherit, markVel.Z - body.Velocity.Z * def.Inherit);
            end.Set(px, py, pz);
            double flight = Aim.LeadTarget(t.Pos, end, relVel, def.Speed, markGrounded ? 0 : Glide.Gravity, aimAt);
            // Nobody ends up under the sand.
            double ground = Terrain.Height(aimAt.X, aimAt.Z);
            if (aimAt.Y < ground + markHover) aimAt.Y = ground + markHover;
            // The blast is aimed at the ground under them rather than at them: unless it hardly
            // splashes, or is a shell that would only come off the ground and go on.
            if (weapon == W_ROCKET && aimAt.Y - ground < 5 && def.SplashRadius >= 5 && def.Fuse <= 0) aimAt.Y = ground + 0.3;
            // ...and high enough to allow for how far the shot will fall on the way.
            aimAt.Y += 0.5 * def.Drop * flight * flight;

            double dx = aimAt.X - t.Pos.X;
            double dy = aimAt.Y - t.Pos.Y;
            double dz = aimAt.Z - t.Pos.Z;
            double dl = M.Or(M.Hypot(dx, dy, dz), 1);
            dx /= dl;
            dy /= dl;
            dz /= dl;
            // Miss by a little or a lot. The longer the shot takes to arrive, the
            // more the guess about where they will be is worth doubting.
            double sigma = (BotErrorBest + (BotErrorWorst - BotErrorBest) * (1 - BotAccuracy)) * (1 + flight * 0.5) * (hard ? 0.35 : 1);
            double yawNoise = rng.Next();
            yawNoise += rng.Next();
            double yaw = M.Atan2(-dx, -dz) + (yawNoise - 1) * sigma;
            double pitchNoise = rng.Next();
            pitchNoise += rng.Next();
            double pitch = M.Asin(dy < -1 ? -1 : dy > 1 ? 1 : dy) + (pitchNoise - 1) * sigma;
            V.AngleVectors(yaw, pitch, botFwd);

            V.Ma(start, t.Pos, botFwd, t.Radius + 0.4);
            Launch(def, t.Id, start, botFwd, body.Velocity);
            // A class that can fire more often than the Rocket Guy does, and one that cannot as often, does not.
            double pace = def.Refire / Classes[Sim.Classes.Rocket].Weapons[weapon].Refire;

            if (weapon == W_ORB)
            {
                if (t.Burst <= 0) t.Burst = hard ? BotBurst * 2 : BotBurst;
                t.Burst--;
                t.Heat += def.Refire / PulseHeatTime;
                if (t.Heat >= 1)
                {
                    t.Heat = 1;
                    t.Overheated = true;
                    t.Burst = 0;
                }
                t.NextShot = time + (t.Burst > 0 ? BotBurstSpacing : rng.Range(1.3, 2.2) * (hard ? 0.35 : 1)) * pace;
            }
            else
            {
                t.NextShot = time + rng.Range(1.6, 2.6) * (hard ? 0.55 : 1) * pace;
            }
        }

        /// <summary>Bring a dead target back: where it belongs, or in a battle royale somewhere there is still ground.</summary>
        private void ReviveTarget(Target t)
        {
            if (t.Body != null && Royale)
            {
                SafeSpot(t.Id);
                Sim.Targets.Place(t, rng, Time, botEnv, spot.X, spot.Z);
            }
            else if (t.Body != null && Objective != null)
            {
                double bx, bz, byaw;
                SpawnSpot(SideOf(t.Id), out bx, out bz, out byaw);
                Sim.Targets.Place(t, rng, Time, botEnv, bx, bz);
            }
            else
            {
                Sim.Targets.Place(t, rng, Time, botEnv);
            }
            ApplyClass(t);
            if (t.Human)
            {
                t.BurstAt = 0;
                t.Refire[0] = 0;
                t.Refire[1] = 0;
            }
            {
                GameEvent ev = Events.Emit(EventType.TargetSpawn);
                ev.TargetId = t.Id;
            }
        }

        // --- projectiles -----------------------------------------------------------

        private void UpdateProjectiles(double dt)
        {
            for (int i = 0; i < Projectiles.Count; i++)
            {
                Projectile pr = Projectiles[i];
                if (pr.Active) AdvanceProjectile(pr, dt);
            }
        }

        /// <summary>One shot, one tick: on its way, or into something.</summary>
        private void AdvanceProjectile(Projectile pr, double dt)
        {
            Vec3 bmin = Map.BoundsMin;
            Vec3 bmax = Map.BoundsMax;
            PlayerState p = Player;
            // In a deathmatch a bot's shot passes through everything but the people.
            // In a battle royale it is every bot for itself.
            // ...and in a team game, for its side against the other.
            bool freeForAll = Royale || Objective != null;
            WeaponDef def = Classes[pr.Class].Weapons[pr.Weapon];
            bool mine = pr.Owner == PLAYER;
            pr.Age += dt;
            Vec3 pos = pr.Pos;
            if (pr.Age > def.Lifetime || pos.X < bmin.X || pos.X > bmax.X || pos.Y < bmin.Y || pos.Y > bmax.Y || pos.Z < bmin.Z || pos.Z > bmax.Z)
            {
                pr.Active = false;
                {
                    GameEvent ev = Events.Emit(EventType.ProjectileExpired);
                    ev.ProjId = pr.Id;
                }
                return;
            }

            // A shell that has come off something, and whose moment has come.
            if (pr.GoesOff > 0 && pr.Age >= pr.GoesOff)
            {
                hitPos.Copy(pos);
                hitNormal.Set(0, 1, 0);
                GoOff(pr, def, mine);
                return;
            }

            // Heavy shots fall as they go.
            if (def.Drop > 0) pr.Vel.Y -= def.Drop * dt;
            V.Ma(end, pos, pr.Vel, dt);
            Terrain.TraceRay(tr, pos, end);
            if (Solids != null)
            {
                // Whatever is built on the ground stops a shot as the ground does.
                double wall = Solids.Trace(pos.X, pos.Y, pos.Z, end.X, end.Y, end.Z, wallNormal);
                if (wall < tr.Fraction)
                {
                    tr.Fraction = wall;
                    V.Lerp(tr.EndPos, pos, end, wall);
                    tr.Normal.Copy(wallNormal);
                }
            }
            double best = tr.Fraction;
            Target hitTarget = null;
            bool hitPlayer = false;

            // Orbs are tested in their own frame of reference, so that one moving
            // into a slow projectile registers too.
            // (A shot from a player who sees the world late meets everybody where that player saw them.)
            int back = pr.Back != 0 ? Math.Min(PastTicks - 1, pr.Back + catching) : 0;
            // (And a person's shot is a person's shot, whichever of them fired it; a bot's finds any person.)
            bool anyone = mine || freeForAll || IsHuman(pr.Owner);
            for (int i = 0; i < Targets.Count; i++)
            {
                Target t = Targets[i];
                if (!t.Alive || t.Id == pr.Owner || Allies(pr.Owner, t.Id) || !(anyone || t.Human)) continue;
                if (back > 0)
                {
                    if (!Saw(i, back)) continue;
                }
                else
                {
                    sawPos.Copy(t.Pos);
                    sawVel.Copy(t.Vel);
                }
                ClassDef tk = Classes[t.Class];
                double f = tk.Tall > 0
                    ? Sim.Classes.SegmentBody(tk, pos.X, pos.Y, pos.Z, end.X - sawVel.X * dt, end.Y - sawVel.Y * dt, end.Z - sawVel.Z * dt, sawPos.X, sawPos.Y, sawPos.Z, def.HitRadius)
                    : Collision.SegmentSphere(pos.X, pos.Y, pos.Z, end.X - sawVel.X * dt, end.Y - sawVel.Y * dt, end.Z - sawVel.Z * dt, sawPos.X, sawPos.Y, sawPos.Z, t.Radius + def.HitRadius);
                if (f >= 0 && f < best)
                {
                    best = f;
                    hitTarget = t;
                    hitAt.Copy(sawPos);
                }
            }
            if (!mine && PlayerUp && !Allies(pr.Owner, PLAYER))
            {
                bool there = true;
                if (back > 0)
                {
                    there = Saw(-1, back);
                }
                else
                {
                    sawPos.Set(p.Origin.X, p.Origin.Y + EyeHeight(), p.Origin.Z);
                    sawVel.Copy(p.Velocity);
                }
                double f = there
                    ? Sim.Classes.SegmentBody(Classes[p.Class], pos.X, pos.Y, pos.Z, end.X - sawVel.X * dt, end.Y - sawVel.Y * dt, end.Z - sawVel.Z * dt, sawPos.X, sawPos.Y, sawPos.Z, def.HitRadius)
                    : -1;
                if (f >= 0 && f < best)
                {
                    best = f;
                    hitTarget = null;
                    hitPlayer = true;
                    hitAt.Copy(sawPos);
                }
            }

            if (hitTarget != null || hitPlayer)
            {
                hitPos.Set(pos.X + (end.X - pos.X) * best, pos.Y + (end.Y - pos.Y) * best, pos.Z + (end.Z - pos.Z) * best);
                hitNormal.Set(hitPos.X - hitAt.X, hitPos.Y - hitAt.Y, hitPos.Z - hitAt.Z);
                if (V.Normalize(hitNormal, hitNormal) == 0) V.Normalize(hitNormal, hitNormal.Set(-pr.Vel.X, -pr.Vel.Y, -pr.Vel.Z));
                V.Normalize(dir, pr.Vel);
                pr.Active = false;
                pos.Copy(hitPos);
                // Announce the impact first: what follows may kill and move the player.
                {
                    GameEvent ev = Events.Emit(EventType.Impact);
                    ev.Weapon = def.Id;
                    ev.Class = def.Class;
                    ev.ProjId = pr.Id;
                    ev.Owner = pr.Owner;
                    ev.Pos.Copy(hitPos);
                    ev.Normal.Copy(hitNormal);
                    ev.Direct = true;
                }
                // The further a shot has come, the less it does.
                double reach = Sim.Weapons.DamageAt(def, M.Hypot(hitPos.X - pr.From.X, hitPos.Y - pr.From.Y, hitPos.Z - pr.From.Z));
                bool damaged = false;
                if (hitTarget != null)
                {
                    damaged = DamageTarget(hitTarget, def.Damage * reach * (hitTarget.Human ? Soften(pr.Owner) : 1), pr.Owner, def, hitPos, false, dir);
                }
                else
                {
                    double points = def.Damage * reach * Soften(pr.Owner);
                    KnockPlayer(dir, points * def.Knock);
                    DamagePlayer(points, pr.Owner, def.Id, pr.From);
                }
                if (def.SplashRadius > 0) damaged = Splash(hitPos, def, reach, pr.Owner, pr.From, hitTarget, hitPlayer) || damaged;
                if (mine && damaged) Stats[def.Id].Hits++;
            }
            else if (tr.Fraction < 1)
            {
                hitPos.Copy(tr.EndPos);
                hitNormal.Copy(tr.Normal);
                if (def.Fuse > 0)
                {
                    ComeOff(pr, def);
                    return;
                }
                pos.Copy(hitPos);
                GoOff(pr, def, mine);
            }
            else
            {
                pos.Copy(end);
            }
        }

        /// <summary>A shot bursts where it is (hitPos, on something that faces hitNormal), having hit nobody.</summary>
        private void GoOff(Projectile pr, WeaponDef def, bool mine)
        {
            pr.Active = false;
            {
                GameEvent ev = Events.Emit(EventType.Impact);
                ev.Weapon = def.Id;
                ev.Class = def.Class;
                ev.ProjId = pr.Id;
                ev.Owner = pr.Owner;
                ev.Pos.Copy(hitPos);
                ev.Normal.Copy(hitNormal);
                ev.Direct = false;
            }
            if (def.SplashRadius > 0)
            {
                double reach = Sim.Weapons.DamageAt(def, M.Hypot(hitPos.X - pr.From.X, hitPos.Y - pr.From.Y, hitPos.Z - pr.From.Z));
                if (Splash(hitPos, def, reach, pr.Owner, pr.From, null, false) && mine) Stats[def.Id].Hits++;
            }
        }

        /// <summary>A shell lands on something (at hitPos, which faces hitNormal) and comes off it: slower, lower, and with its fuse running.</summary>
        private void ComeOff(Projectile pr, WeaponDef def)
        {
            Vec3 v = pr.Vel;
            Vec3 n = hitNormal;
            double into = v.X * n.X + v.Y * n.Y + v.Z * n.Z;
            if (into < 0)
            {
                double ax = v.X - n.X * into;
                double ay = v.Y - n.Y * into;
                double az = v.Z - n.Z * into;
                v.Set(ax * def.Skid - n.X * into * def.Bounce, ay * def.Skid - n.Y * into * def.Bounce, az * def.Skid - n.Z * into * def.Bounce);
            }
            // (Clear of what it hit, so that it is not at once inside it.)
            pr.Pos.Set(hitPos.X + n.X * 0.06, hitPos.Y + n.Y * 0.06, hitPos.Z + n.Z * 0.06);
            bool first = pr.GoesOff <= 0;
            if (first) pr.GoesOff = pr.Age + def.Fuse;
            // Heard and seen when it lands with any weight: not for every tick it lies there.
            if (first || into < -6)
            {
                GameEvent ev = Events.Emit(EventType.Bounce);
                ev.Weapon = def.Id;
                ev.Class = def.Class;
                ev.ProjId = pr.Id;
                ev.Owner = pr.Owner;
                ev.Pos.Copy(hitPos);
                ev.Normal.Copy(hitNormal);
                ev.Speed = -into;
            }
        }

        // --- damage --------------------------------------------------------------

        /// <summary>
        /// Hurting another player makes the one who did it a little hardier: their maximum health
        /// goes up by a small part of the damage. (Their health does not: it has to grow into the
        /// room, at the rate health comes back.)
        /// </summary>
        private void Reward(int attacker, double dmg)
        {
            double gain = dmg * HealthGain;
            if (gain <= 0) return;
            if (attacker == PLAYER)
            {
                PlayerState p = Player;
                double cap = Classes[p.Class].Health + Consts.MaxHealthBonus;
                if (p.Alive && p.MaxHealth < cap) p.MaxHealth = Math.Min(cap, p.MaxHealth + gain);
            }
            else if (attacker >= 0)
            {
                Target t = Targets[attacker];
                double cap = BaseHealth(t) + Consts.MaxHealthBonus;
                if (t.Alive && t.MaxHealth < cap) t.MaxHealth = Math.Min(cap, t.MaxHealth + gain);
            }
        }

        /// <summary>How many times the usual damage someone's shots do just now (a pickup doubles it for a while).</summary>
        private double Power(int attacker)
        {
            double until = attacker == PLAYER ? Player.DamageUntil : attacker >= 0 ? Targets[attacker].DamageUntil : -1;
            return Time < until ? Consts.PickupDamageFactor : 1;
        }

        /// <summary>Returns true if the target took damage. `attacker` is Player or another target's id.</summary>
        private bool DamageTarget(Target t, double amount, int attacker, WeaponDef def, Vec3 at, bool splash, Vec3 pushDir)
        {
            if (!t.Alive) return false;
            int weapon = def.Id;
            double dmg = Math.Max(1, M.Round(amount * Power(attacker)));
            t.Health -= dmg;
            t.LastHitTime = Time;
            t.LastHitBy = attacker;
            t.LastHitWeapon = weapon;
            Sim.Targets.Knock(t, pushDir, dmg * def.Knock / Classes[t.Class].Mass);
            if (attacker == PLAYER) Stats[weapon].Damage += dmg;
            if (t.Body != null)
            {
                // A player, as far as the rules about health go: being hurt wears away
                // whatever extra it had earned, and earns the attacker a little.
                double usual = BaseHealth(t);
                if (t.MaxHealth > usual) t.MaxHealth = Math.Max(usual, t.MaxHealth - dmg * Consts.MaxHealthLoss);
                Reward(attacker, dmg);
            }
            bool killed = t.Health <= 0;
            {
                GameEvent ev = Events.Emit(EventType.Hit);
                ev.Weapon = weapon;
                ev.TargetId = t.Id;
                ev.Attacker = attacker;
                ev.Damage = dmg;
                ev.Pos.Copy(at);
                ev.Killed = killed;
                ev.Splash = splash;
            }
            if (killed) DownTarget(t, attacker, false, weapon);
            return true;
        }

        /// <summary>
        /// Splash damage and knockback to everyone around an explosion: the targets it can hurt,
        /// and the player (for whom their own blast is what blast jumps are made of). `reach` is
        /// how much of its strength the shot had left when it landed. `struck` and `struckPlayer`
        /// say who took the direct hit, and so is left out. Returns true if any target was damaged.
        /// </summary>
        private bool Splash(Vec3 origin, WeaponDef def, double reach, int attacker, Vec3 from, Target struck, bool struckPlayer)
        {
            double radius = def.SplashRadius;
            bool hitAny = false;
            if (Builds.Count > 0) SplashBuilds(origin, def, reach, attacker);
            bool anyone = attacker == PLAYER || Royale || Objective != null || IsHuman(attacker);
            for (int i = 0; i < Targets.Count; i++)
            {
                Target t = Targets[i];
                if (!anyone && !t.Human) continue;
                // (A bot's own blast leaves it alone: they are not that careful.)
                // A person's own is another matter: it throws them, as the player's throws the player.
                bool own = t.Id == attacker;
                if (!t.Alive || t == struck || (own ? !t.Human : Allies(attacker, t.Id))) continue;
                double dx = t.Pos.X - origin.X;
                double dy = t.Pos.Y - origin.Y;
                double dz = t.Pos.Z - origin.Z;
                double centre = M.Hypot(dx, dy, dz);
                ClassDef tk = Classes[t.Class];
                double dist = tk.Tall > 0 ? Sim.Classes.Clearance(tk, origin.X, origin.Y, origin.Z, t.Pos.X, t.Pos.Y, t.Pos.Z) : Math.Max(0, centre - t.Radius);
                if (dist >= radius) continue;
                if (Hidden(origin.X, origin.Y, origin.Z, t.Pos.X, t.Pos.Y, t.Pos.Z)) continue;
                double points = def.SplashDamage * reach * (1 - (1 - def.SplashMin) * (dist / radius));
                if (centre > 1e-6) dir.Set(dx / centre, dy / centre, dz / centre);
                else dir.Set(0, 1, 0);
                if (own)
                {
                    // At full strength for the throw, and half for the hurt.
                    Sim.Targets.Knock(t, dir, Math.Min(points, 200) * def.Knock / tk.Mass);
                    HurtSelf(t, points * Consts.SelfDamageScale, def.Id);
                    continue;
                }
                if (DamageTarget(t, t.Human ? points * Soften(attacker) : points, attacker, def, t.Pos, true, dir)) hitAny = true;
            }

            // The player is an orb floating above their contact point.
            PlayerState p = Player;
            if (struckPlayer || !PlayerUp || (attacker != PLAYER && Allies(attacker, PLAYER))) return hitAny;
            Vec3 o = p.Origin;
            double cx = o.X - origin.X;
            ClassDef pk = Classes[p.Class];
            double cy = o.Y + pk.Hover - origin.Y;
            double cz = o.Z - origin.Z;
            double pc = M.Hypot(cx, cy, cz);
            double pd = pk.Tall > 0 ? Sim.Classes.Clearance(pk, origin.X, origin.Y, origin.Z, o.X, o.Y + pk.Hover, o.Z) : Math.Max(0, pc - pk.Radius);
            if (pd >= radius || Hidden(origin.X, origin.Y, origin.Z, o.X, o.Y + pk.Hover, o.Z)) return hitAny;
            double pp = def.SplashDamage * reach * (1 - (1 - def.SplashMin) * (pd / radius));
            if (pc > 1e-6) dir.Set(cx / pc, cy / pc, cz / pc);
            else dir.Set(0, 1, 0);
            if (attacker == PLAYER)
            {
                // Your own blast throws you at full strength and hurts at half.
                KnockPlayer(dir, pp * def.Knock);
                DamagePlayer(pp * Consts.SelfDamageScale, attacker, def.Id, from);
            }
            else
            {
                double k = Soften(attacker);
                KnockPlayer(dir, pp * k * def.Knock);
                DamagePlayer(pp * k, attacker, def.Id, from);
            }
            return hitAny;
        }

        /// <summary>A person at the controls of a target, caught in their own blast.</summary>
        private void HurtSelf(Target t, double amount, int weapon)
        {
            double dmg = M.Round(amount);
            if (dmg <= 0) return;
            t.Health -= dmg;
            double usual = BaseHealth(t);
            if (t.MaxHealth > usual) t.MaxHealth = Math.Max(usual, t.MaxHealth - dmg * Consts.MaxHealthLoss);
            bool killed = t.Health <= 0;
            {
                GameEvent ev = Events.Emit(EventType.Hit);
                ev.Weapon = weapon;
                ev.TargetId = t.Id;
                ev.Attacker = t.Id;
                ev.Damage = dmg;
                ev.Pos.Copy(t.Pos);
                ev.Killed = killed;
                ev.Splash = true;
            }
            if (killed) DownTarget(t, t.Id, false, weapon);
        }

        private void KnockPlayer(Vec3 pushDir, double points)
        {
            PlayerState p = Player;
            double knock = Math.Min(points, 200);
            V.Ma(p.Velocity, p.Velocity, pushDir, knock * Consts.KnockbackPerPoint * KnockbackScale / Classes[p.Class].Mass);
            p.Jolted = true;
        }

        private void DamagePlayer(double amount, int attacker, int weapon, Vec3 from)
        {
            PlayerState p = Player;
            // (Once a match is decided there is nothing left to lose.)
            if (!PlayerUp || Over) return;
            // (Double damage is for other people: your own blast under your feet stays what it was.)
            double dmg = M.Round(attacker == PLAYER ? amount : amount * Power(attacker));
            if (dmg <= 0) return;
            p.Health -= dmg;
            p.LastDamageTime = Time;
            double usual = Classes[p.Class].Health;
            if (p.MaxHealth > usual) p.MaxHealth = Math.Max(usual, p.MaxHealth - dmg * Consts.MaxHealthLoss);
            if (attacker != PLAYER)
            {
                playerHitBy = attacker;
                playerHitTime = Time;
                playerHitWeapon = weapon;
                Reward(attacker, dmg);
            }
            {
                GameEvent ev = Events.Emit(EventType.PlayerDamage);
                ev.Damage = dmg;
                ev.Attacker = attacker;
                ev.Weapon = weapon;
                ev.From.Copy(from);
            }
            if (p.Health <= 0) DownPlayer(attacker, false, weapon);
        }

        // --- deaths, lives and the edge of the world -----------------------------------

        /// <summary>Battle royale: a kill puts a life in the bank, up to a few.</summary>
        private void AwardLife(int killer)
        {
            Team team = TeamOf(killer);
            if (team != null)
            {
                // A team's lives go into what they hold in common.
                if (!team.Out && team.Lives < LifeCap) team.Lives++;
                return;
            }
            if (killer == PLAYER)
            {
                PlayerState p = Player;
                if (p.Alive && p.Lives < LifeCap) p.Lives++;
            }
            else if (killer >= 0)
            {
                Target t = Targets[killer];
                if (!t.Out && t.Lives < LifeCap) t.Lives++;
            }
        }

        /// <summary>A target has been shot down, or (battle royale) has gone over the edge. `weapon` is what did it, or -1 for nothing.</summary>
        private void DownTarget(Target t, int killer, bool fell, int weapon)
        {
            t.Alive = false;
            t.Health = 0;
            DropFlag(t.Id);
            if (t.Body != null) GorbKill(killer, t.Id);
            if (killer == PLAYER) Stats[t.LastHitWeapon].Kills++;
            if (t.Body != null && killer != t.Id) HealKiller(killer);
            if (!Royale && t.Body != null && killer != t.Id) Score(killer);
            if (!Royale || t.Body == null)
            {
                // (In a team game everybody waits as long as the player does.)
                t.RespawnAt = Time + (t.Human || (Objective != null && t.Body != null) ? Consts.RespawnDelay : Sim.Targets.RespawnDelay);
                // (A person going down in a deathmatch is news to them, and to whoever did it. In a
                // team game everybody going down is news: whoever is listening picks what to tell.)
                if (t.Human || Objective != null)
                {
                    GameEvent ev = Events.Emit(EventType.Kill);
                    ev.Killer = killer;
                    ev.Victim = t.Id;
                    ev.Fell = fell;
                    ev.Weapon = weapon;
                    ev.Eliminated = false;
                }
                return;
            }
            if (killer != t.Id) AwardLife(killer);
            Team team = TeamOf(t.Id);
            if (team != null) t.Lives = team.Lives;
            if (t.Lives > 0 && Zone.Radius > LastGround)
            {
                t.Lives--;
                if (team != null) team.Lives = t.Lives;
                t.RespawnAt = Time + Consts.RespawnDelay;
            }
            else
            {
                t.Lives = 0;
                t.Out = true;
                t.RespawnAt = double.PositiveInfinity;
            }
            {
                GameEvent ev = Events.Emit(EventType.Kill);
                ev.Killer = killer;
                ev.Victim = t.Id;
                ev.Fell = fell;
                ev.Weapon = weapon;
                ev.Eliminated = t.Out;
            }
            if (t.Out)
            {
                if (t.Human && Teams.Count == 0)
                {
                    GameEvent ev = Events.Emit(EventType.HumanOver);
                    ev.Id = t.Id;
                    ev.Won = false;
                    ev.Place = Standing + 1;
                    ev.Of = Players;
                }
                MemberOut(t.Id, killer);
                CheckOver();
            }
        }

        /// <summary>The player has been shot down, or has gone over the edge. `weapon` is what did it, or -1 for nothing.</summary>
        private void DownPlayer(int killer, bool fell, int weapon)
        {
            PlayerState p = Player;
            Deaths++;
            DropFlag(PLAYER);
            GorbKill(killer, PLAYER);
            p.Velocity.Set(0, 0, 0);
            p.Boosting = false;
            p.Skiing = false;
            p.DamageUntil = -1;
            if (killer != PLAYER) HealKiller(killer);
            if (!Royale)
            {
                if (killer != PLAYER) Score(killer);
                // Down, and back at a spawn point in a few seconds.
                p.Down = true;
                p.Health = 0;
                p.RespawnAt = Time + Consts.RespawnDelay;
                // (Shot down by another person: that is news to them, too.)
                if (IsHuman(killer))
                {
                    GameEvent ev = Events.Emit(EventType.Kill);
                    ev.Killer = killer;
                    ev.Victim = PLAYER;
                    ev.Fell = fell;
                    ev.Weapon = weapon;
                    ev.Eliminated = false;
                }
                {
                    GameEvent ev = Events.Emit(EventType.PlayerDeath);
                    ev.Attacker = killer;
                    ev.Fell = fell;
                    ev.Eliminated = false;
                }
                return;
            }
            if (killer != PLAYER) AwardLife(killer);
            Team team = TeamOf(PLAYER);
            if (team != null) p.Lives = team.Lives;
            bool eliminated = p.Lives <= 0 || Zone.Radius <= LastGround;
            {
                GameEvent ev = Events.Emit(EventType.Kill);
                ev.Killer = killer;
                ev.Victim = PLAYER;
                ev.Fell = fell;
                ev.Weapon = weapon;
                ev.Eliminated = eliminated;
            }
            {
                GameEvent ev = Events.Emit(EventType.PlayerDeath);
                ev.Attacker = killer;
                ev.Fell = fell;
                ev.Eliminated = eliminated;
            }
            if (!eliminated)
            {
                p.Lives--;
                if (team != null) team.Lives = p.Lives;
                p.Down = true;
                p.Health = 0;
                p.RespawnAt = Time + Consts.RespawnDelay;
                return;
            }

            p.Lives = 0;
            Spectate(killer);
        }

        /// <summary>The player is out of the match: left hanging over what remains of the arena, to watch the rest of it.</summary>
        private void Spectate(int killer)
        {
            PlayerState p = Player;
            p.Alive = false;
            p.Down = false;
            p.Health = 0;
            double x = p.Origin.X;
            double z = p.Origin.Z;
            double r = M.Hypot(x, z);
            double limit = Zone.Radius * 0.7;
            if (r > limit && r > 1e-6)
            {
                x *= limit / r;
                z *= limit / r;
            }
            p.Origin.Set(x, Terrain.Built(x, z) + SpectatorHeight, z);
            PrevOrigin.Copy(p.Origin);
            p.Velocity.Set(0, 0, 0);
            p.OnGround = false;
            p.Boosting = false;
            p.Skiing = false;
            p.OutOfBounds = false;
            if (Teams.Count > 0)
            {
                // The team may yet win without you: it is the team's fate that is announced (see MemberOut).
                MemberOut(PLAYER, killer);
            }
            else
            {
                Place = Standing + 1;
                {
                    GameEvent ev = Events.Emit(EventType.RoyaleOver);
                    ev.Won = false;
                    ev.Place = Place;
                    ev.Of = Players;
                }
            }
            CheckOver();
        }

        /// <summary>Shooting someone down puts a little health back into whoever did it, up to their maximum.</summary>
        private void HealKiller(int killer)
        {
            if (killer == PLAYER)
            {
                PlayerState p = Player;
                if (PlayerUp) p.Health = Math.Min(p.MaxHealth, p.Health + Consts.KillHeal);
                // A kill brings the burst straight back.
                p.BurstAt = 0;
            }
            else if (killer >= 0)
            {
                Target t = Targets[killer];
                if (t.Alive) t.Health = Math.Min(t.MaxHealth, t.Health + Consts.KillHeal);
                if (t.Human) t.BurstAt = 0;
            }
        }

        /// <summary>
        /// Teams: someone has just been knocked out for good. If that was the last of their team,
        /// the team is out, and the team that finished it wins a bonus life for its stock.
        /// </summary>
        private void MemberOut(int id, int killer)
        {
            Team team = TeamOf(id);
            if (team == null || team.Out) return;
            for (int i = 0; i < team.Members.Count; i++)
            {
                int m = team.Members[i];
                if (m == PLAYER ? Player.Alive : !Targets[m].Out) return;
            }
            team.Out = true;
            Team by = TeamOf(killer);
            Team winner = by != null && by != team && !by.Out ? by : null;
            // (A bonus life, on top of the one the last kill brought.)
            if (winner != null && winner.Lives < LifeCap) winner.Lives++;
            {
                GameEvent ev = Events.Emit(EventType.TeamDown);
                ev.Team = team.Id;
                ev.By = winner != null ? winner.Id : -1;
                ev.Fell = false;
                ev.Eliminated = true;
            }
            int place = Standing + 1;
            if (team.Id == 0)
            {
                Place = place;
                {
                    GameEvent ev = Events.Emit(EventType.RoyaleOver);
                    ev.Won = false;
                    ev.Place = place;
                    ev.Of = Players;
                }
            }
            TellTeam(team, false, place);
        }

        /// <summary>Teams: tell each person on a team (other than the world's own player) how it ended for them.</summary>
        private void TellTeam(Team team, bool won, int place)
        {
            for (int i = 0; i < team.Members.Count; i++)
            {
                int m = team.Members[i];
                if (m != PLAYER && Targets[m].Human)
                {
                    GameEvent ev = Events.Emit(EventType.HumanOver);
                    ev.Id = m;
                    ev.Won = won;
                    ev.Place = place;
                    ev.Of = Players;
                }
            }
        }

        /// <summary>
        /// Online: on this machine the player is whoever the server calls `slot`, and the server's
        /// player is the target with that id. The teams are renamed to suit, and the player's made
        /// the first, as everything that draws them expects. Returns which of the server's teams
        /// that is.
        /// </summary>
        public int Adopt(int slot)
        {
            if (slot == PLAYER || Teams.Count == 0) return 0;
            for (int i = 0; i < Teams.Count; i++)
            {
                List<int> members = Teams[i].Members;
                bool mine = false;
                for (int m = 0; m < members.Count; m++)
                {
                    int id = members[m];
                    members[m] = id == PLAYER ? slot : id == slot ? PLAYER : id;
                    if (members[m] == PLAYER) mine = true;
                }
                if (mine)
                {
                    // The player first, the rest as they were.
                    members.Remove(PLAYER);
                    members.Insert(0, PLAYER);
                }
            }
            int g = -1;
            for (int i = 0; i < Teams.Count; i++)
            {
                if (Teams[i].Members.Contains(PLAYER))
                {
                    g = i;
                    break;
                }
            }
            if (g > 0)
            {
                Team mine = Teams[g];
                Teams[g] = Teams[0];
                Teams[0] = mine;
                Teams[g].Id = g;
                mine.Id = 0;
            }
            teamOf.Clear();
            for (int i = 0; i < Teams.Count; i++)
            {
                Team team = Teams[i];
                for (int m = 0; m < team.Members.Count; m++) teamOf[team.Members[m]] = team;
            }
            return Math.Max(0, g);
        }

        /// <summary>The wait is over: back on the ground, somewhere it is worth being.</summary>
        private void RevivePlayer()
        {
            // You come back with the burst ready.
            Player.BurstAt = 0;
            if (!Royale)
            {
                Player.Down = false;
                RespawnPlayer();
            }
            else if (Zone.Radius <= LastGround)
            {
                // Nothing left to come back to: the life in hand is no use now.
                Player.Down = false;
                Player.Lives = 0;
                DownPlayer(NOBODY, true, -1);
            }
            else
            {
                SafeSpot(PLAYER);
                PlacePlayer(spot.X, spot.Z, M.Atan2(spot.X, spot.Z));
            }
        }

        // --- pickups ---------------------------------------------------------------

        /// <summary>Now and then a few things fall from the sky: fewer than there are players, so they are worth a fight.</summary>
        private void UpdatePickups(double dt)
        {
            // (Nothing falls from the sky in the games played for flags and places: there is enough to be going after.)
            if (Objective != null) return;
            double time = Time;
            PlayerState p = Player;
            if (time >= NextDropAt && !Over)
            {
                NextDropAt = time + rng.Range(Consts.DropIntervalMin, Consts.DropIntervalMax);
                int players = (Royale ? Standing : Players) * teamSize;
                int count = Math.Max(1, players / Consts.PlayersPerDrop);
                double reach = SafeRadius() * 0.7;
                int health = 0;
                int damage = 0;
                if (reach > 15)
                {
                    for (int i = 0; i < count; i++)
                    {
                        PickupKind kind = rng.Next() < 0.5 ? PickupKind.Health : PickupKind.Damage;
                        double a = rng.Range(0, M.Tau);
                        double r = Math.Sqrt(rng.Next()) * reach;
                        Pickup pk = null;
                        for (int j = 0; j < Pickups.Count; j++)
                        {
                            if (!Pickups[j].Active)
                            {
                                pk = Pickups[j];
                                break;
                            }
                        }
                        if (pk == null)
                        {
                            pk = new Pickup { Id = Pickups.Count };
                            Pickups.Add(pk);
                        }
                        pk.Kind = kind;
                        pk.Active = true;
                        pk.Falling = true;
                        double x = M.Cos(a) * r;
                        double z = M.Sin(a) * r;
                        pk.Pos.Set(x, Terrain.Height(x, z) + Consts.DropHeight, z);
                        pk.Prev.Copy(pk.Pos);
                        if (kind == PickupKind.Health) health++;
                        else damage++;
                    }
                    {
                        GameEvent ev = Events.Emit(EventType.Drop);
                        ev.DropHealth = health;
                        ev.DropDamage = damage;
                    }
                }
            }

            for (int i = 0; i < Pickups.Count; i++)
            {
                Pickup pk = Pickups[i];
                if (!pk.Active) continue;
                pk.Prev.Copy(pk.Pos);
                // Down to just above the sand, and then wherever the sand goes.
                double rest = Terrain.Height(pk.Pos.X, pk.Pos.Z) + Consts.DropHover;
                if (pk.Falling)
                {
                    pk.Pos.Y -= Consts.DropFallSpeed * dt;
                    if (pk.Pos.Y <= rest) pk.Falling = false;
                }
                if (!pk.Falling) pk.Pos.Y = rest;
                if (Terrain.Sunk(pk.Pos.X, pk.Pos.Z) > VoidDepth)
                {
                    // The ground it was lying on has gone, and it with it.
                    pk.Active = false;
                    continue;
                }
                // Whoever gets to it first has it.
                int who = NOBODY;
                double best = Consts.PickupReach;
                if (PlayerUp)
                {
                    double d = M.Hypot(p.Origin.X - pk.Pos.X, p.Origin.Y + GLIDE_HOVER - pk.Pos.Y, p.Origin.Z - pk.Pos.Z);
                    if (d < best)
                    {
                        best = d;
                        who = PLAYER;
                    }
                }
                for (int j = 0; j < Targets.Count; j++)
                {
                    Target t = Targets[j];
                    if (t.Body == null || !t.Alive) continue;
                    double d = M.Hypot(t.Pos.X - pk.Pos.X, t.Pos.Y - pk.Pos.Y, t.Pos.Z - pk.Pos.Z);
                    if (d < best)
                    {
                        best = d;
                        who = t.Id;
                    }
                }
                if (who == NOBODY) continue;
                pk.Active = false;
                if (who == PLAYER)
                {
                    if (pk.Kind == PickupKind.Health)
                    {
                        p.MaxHealth += Consts.PickupHealth;
                        p.Health += Consts.PickupHealth;
                    }
                    else
                    {
                        p.DamageUntil = time + Consts.PickupDamageTime;
                    }
                }
                else
                {
                    Target t = Targets[who];
                    if (pk.Kind == PickupKind.Health)
                    {
                        t.MaxHealth += Consts.PickupHealth;
                        t.Health += Consts.PickupHealth;
                    }
                    else
                    {
                        t.DamageUntil = time + Consts.PickupDamageTime;
                    }
                }
                {
                    GameEvent ev = Events.Emit(EventType.Pickup);
                    ev.Kind = pk.Kind;
                    ev.Who = who;
                    ev.Pos.Copy(pk.Pos);
                }
            }

            // Bots go out of their way for one that is close.
            if (Tick % 30 == 0)
            {
                for (int i = 0; i < Targets.Count; i++)
                {
                    Target t = Targets[i];
                    if (t.Body == null || !t.Alive) continue;
                    t.Seek = false;
                    double near = 260;
                    for (int j = 0; j < Pickups.Count; j++)
                    {
                        Pickup pk = Pickups[j];
                        if (!pk.Active) continue;
                        double d = M.Hypot(pk.Pos.X - t.Pos.X, pk.Pos.Z - t.Pos.Z);
                        if (d < near)
                        {
                            near = d;
                            t.Seek = true;
                            t.SeekX = pk.Pos.X;
                            t.SeekZ = pk.Pos.Z;
                        }
                    }
                }
            }
        }

        /// <summary>How many kills someone (Player or a target id) has in a deathmatch.</summary>
        public int ScoreOf(int id)
        {
            int n;
            return Scores.TryGetValue(id, out n) ? n : 0;
        }

        /// <summary>Where someone would come in a deathmatch that ended now: one more than the number with more kills.</summary>
        private int PlaceOf(int who)
        {
            int mine = ScoreOf(who);
            int place = 1;
            if (who != PLAYER && ScoreOf(PLAYER) > mine) place++;
            for (int i = 0; i < Targets.Count; i++)
            {
                Target t = Targets[i];
                if (t.Body != null && t.Id != who && ScoreOf(t.Id) > mine) place++;
            }
            return place;
        }

        /// <summary>Deathmatch: a kill for `id`. The first to the limit ends the match, and everyone is told where they came.</summary>
        private void Score(int id)
        {
            if (Over || id == NOBODY) return;
            int n = ScoreOf(id) + 1;
            Scores[id] = n;
            if (n < ScoreLimit) return;
            Over = true;
            int of = Players;
            Place = PlaceOf(PLAYER);
            {
                GameEvent ev = Events.Emit(EventType.RoyaleOver);
                ev.Won = id == PLAYER;
                ev.Place = Place;
                ev.Of = of;
            }
            for (int i = 0; i < Targets.Count; i++)
            {
                Target t = Targets[i];
                if (t.Human)
                {
                    GameEvent ev = Events.Emit(EventType.HumanOver);
                    ev.Id = t.Id;
                    ev.Won = id == t.Id;
                    ev.Place = PlaceOf(t.Id);
                    ev.Of = of;
                }
            }
        }

        /// <summary>Battle royale: is there only one left?</summary>
        private void CheckOver()
        {
            if (Over || Standing > 1) return;
            Over = true;
            if (Teams.Count > 0 ? !Teams[0].Out : Player.Alive)
            {
                Place = 1;
                {
                    GameEvent ev = Events.Emit(EventType.RoyaleOver);
                    ev.Won = true;
                    ev.Place = 1;
                    ev.Of = Players;
                }
            }
            if (Teams.Count > 0)
            {
                for (int i = 0; i < Teams.Count; i++)
                {
                    if (!Teams[i].Out)
                    {
                        TellTeam(Teams[i], true, 1);
                        break;
                    }
                }
            }
            else if (!Player.Alive)
            {
                for (int i = 0; i < Targets.Count; i++)
                {
                    Target t = Targets[i];
                    if (t.Human && !t.Out)
                    {
                        {
                            GameEvent ev = Events.Emit(EventType.HumanOver);
                            ev.Id = t.Id;
                            ev.Won = true;
                            ev.Place = 1;
                            ev.Of = Players;
                        }
                        break;
                    }
                }
            }
        }

        /// <summary>Has someone whose contact point is at `o` dropped into the hole where the ground used to be?</summary>
        private bool Fallen(Vec3 o)
        {
            return Terrain.Sunk(o.X, o.Z) > VoidDepth && o.Y < Terrain.Built(o.X, o.Z) - VoidDepth;
        }

        /// <summary>Battle royale: anyone who has gone over the edge and far enough down is lost.</summary>
        private void UpdateFalls()
        {
            PlayerState p = Player;
            double time = Time;
            if (PlayerUp && Fallen(p.Origin))
            {
                // Knocked over by someone not long since: theirs, and so is the weapon that did it.
                bool pushed = time - playerHitTime < FallCreditTime;
                DownPlayer(pushed ? playerHitBy : NOBODY, true, pushed ? playerHitWeapon : -1);
            }
            for (int i = 0; i < Targets.Count; i++)
            {
                Target t = Targets[i];
                GlideBody b = t.Body;
                if (b != null && t.Alive && Fallen(b.Origin))
                {
                    bool pushed = time - t.LastHitTime < FallCreditTime;
                    DownTarget(t, pushed ? t.LastHitBy : NOBODY, true, pushed ? t.LastHitWeapon : -1);
                }
            }
        }

        /// <summary>
        /// How far from the centre the ground can be trusted: all of the play area in a
        /// deathmatch; in a battle royale, what will still be there for a while yet. Bots keep
        /// inside it, and it is where anyone reappears.
        /// </summary>
        public double SafeRadius()
        {
            double limit = Map.PlayRadius;
            if (!Royale) return limit;
            // The edge never stops coming: keep a margin that is worth a good few seconds of it.
            double r = Zone.Radius;
            return Math.Min(limit, Math.Min(Math.Max(0, r - 45), r * 0.82));
        }

        /// <summary>
        /// Battle royale: somewhere to come back to, into `spot`: just inside the edge, and as far
        /// from everyone else as a few tries can find.
        /// </summary>
        private void SafeSpot(int self)
        {
            PlayerState p = Player;
            // Out near the edge, with the drop at your back: nobody can easily be
            // behind you there. (Far enough in that the edge is not on you at once.)
            double outer = Math.Min(Map.PlayRadius - 20, Zone.Radius);
            double best = -1;
            for (int i = 0; i < 6; i++)
            {
                double a = rng.Range(0, M.Tau);
                double r = Math.Max(0, outer - rng.Range(45, 75));
                double x = M.Cos(a) * r;
                double z = M.Sin(a) * r;
                double nearest = 1e9;
                if (self != PLAYER && PlayerUp) nearest = M.Hypot(p.Origin.X - x, p.Origin.Z - z);
                for (int j = 0; j < Targets.Count; j++)
                {
                    Target t = Targets[j];
                    if (!t.Alive || t.Body == null || t.Id == self) continue;
                    double d = M.Hypot(t.Pos.X - x, t.Pos.Z - z);
                    if (d < nearest) nearest = d;
                }
                if (nearest > best)
                {
                    best = nearest;
                    spot.X = x;
                    spot.Z = z;
                }
            }
        }
    }
}
