// The heads-up display: what it knows and when it changes. Nothing in here draws; HudView reads
// this every frame and paints it.
//
// One of these lives for as long as the game does. The game loop tells it what happened (a hit, a
// kill, a new match) and calls Update once a frame; everything that moves on the HUD is timed
// against the clock that Update advances, so a paused game has a still HUD.
//
// Nothing here makes litter while a match is being played: the figures are words made beforehand
// (see UiWords), and what comes and goes (the lines of the kill feed, the damage numbers) is taken
// from a fixed stock and put back.
//
// Main thread only.

using System;
using System.Collections.Generic;
using System.Text;
using Pit.Sim;

namespace Pit.App
{
    // --- What the game hands over ---------------------------------------------------------------

    /// <summary>What the HUD takes from the player's settings.</summary>
    public struct HudSettings
    {
        public CrosshairStyle CrosshairStyle;
        /// <summary>0xRRGGBB.</summary>
        public uint CrosshairColor;
        /// <summary>0.5 to 2.5.</summary>
        public double CrosshairSize;
        public bool ShowFps;
        /// <summary>The kill feed without its slam, its sweep of light and its pops: lines just appear, and fade.</summary>
        public bool ReduceMotion;
    }

    /// <summary>Who a line of the kill feed is about: `You` did it, it was done to `Me`, or it put somebody `Out`.</summary>
    public enum FeedTone
    {
        None,
        You,
        Me,
        Out,
    }

    /// <summary>One line of the kill feed: who got whom, and with what.</summary>
    public struct FeedKill
    {
        /// <summary>Who did it; null when nobody did, or they did it to themselves.</summary>
        public string Killer;
        public string Victim;
        /// <summary>Each one's own colour, and shape (an index into Looks.ShapeNames, or -1 for a plain circle: you).</summary>
        public Rgb3 KillerColor, VictimColor;
        public int KillerShape, VictimShape;
        /// <summary>What did it: Consts.WRocket or Consts.WOrb, or -1 for nothing at all.</summary>
        public int Weapon;
        /// <summary>Over the edge, rather than shot down; their own blast; that was their last life.</summary>
        public bool Fell, IsSelf, Eliminated;
        /// <summary>`You` did it, or it was done to you (`Me`).</summary>
        public FeedTone Tone;
    }

    /// <summary>How a match went, for the banner at the end of it: the headline numbers, and a table by weapon.</summary>
    public sealed class MatchStats
    {
        public string[] TileNames;
        public string[] TileValues;
        public string[] Columns;
        public string[][] Rows;
    }

    /// <summary>Deathmatch: one of the leaders, for the corner of the screen.</summary>
    public struct HudScoreRow
    {
        public int Place;
        public string Name;
        public int Score;
        public bool Me;

        public HudScoreRow(int place, string name, int score, bool me)
        {
            Place = place;
            Name = name;
            Score = score;
            Me = me;
        }
    }

    // --- What the view reads --------------------------------------------------------------------

    /// <summary>A line in the list of who got whom, as it is drawn.</summary>
    internal sealed class HudFeedLine
    {
        /// <summary>When it was added, by the HUD's clock.</summary>
        public double Born;
        public FeedTone Tone;
        public bool Eliminated;
        /// <summary>News that is not a kill: just the words.</summary>
        public bool IsText;
        public string Words = "";
        public string Killer;
        public string Victim = "";
        /// <summary>0xRRGGBB, already lifted towards white.</summary>
        public uint KillerColor = 0xffffff;
        public uint VictimColor = 0xffffff;
        public int KillerShape = -1;
        public int VictimShape = -1;
        /// <summary>Consts.WRocket, Consts.WOrb, or -1.</summary>
        public int Weapon = -1;
        /// <summary>A ledge beside the weapon (or instead of one): they went over the edge.</summary>
        public bool Edge;
        public bool IsSelf;
    }

    /// <summary>A number floating up from somebody you hit.</summary>
    internal sealed class HudDamageNumber
    {
        public int Key;
        public int Total;
        public double Life;
        /// <summary>How far it has floated up, in points.</summary>
        public double Rise;
        /// <summary>Extra size right after a hit, shrinking back to nothing over PopTime.</summary>
        public double Pop;
        public double PopAge;
        public readonly Vec3 World = new Vec3();
        public string Text = "";
        public bool Killed;
        /// <summary>0xRRGGBB.</summary>
        public uint Color = 0xffffff;
        // As of the last update: whether it is on screen, where (the point it rises from), and how.
        public bool Shown;
        public double X, Y;
        public double Scale = 1;
        public double Opacity;
    }

    /// <summary>What a pickup is, written over it.</summary>
    internal struct HudTag
    {
        public double X, Y;
        public bool Gold;
    }

    internal struct HudScoreCell
    {
        public string Place;
        public string Name;
        public string Score;
        public bool Me;
    }

    /// <summary>Teams: one of the others on your side.</summary>
    /// <summary>Something the match is played for, marked where it is in the world: a flag, a stand, a place to hold.</summary>
    internal sealed class HudMark
    {
        public bool Shown;
        public double X, Y;
        public uint Hex = 0xffffff;
        public string Label = "";
        /// <summary>How far off it is, in words; and the number that was made from.</summary>
        public string Far = "";
        public int FarWas = -1;
    }

    internal sealed class HudMate
    {
        public int Id;
        public string Name = "";
        public string NameCaps = "";
        /// <summary>How full their bar is (0...1); red when low; and whether they are out of the match for good.</summary>
        public double Health;
        public bool Low;
        public bool Gone;
        /// <summary>The pin over them: whether it is in view, and where its point is.</summary>
        public bool PinShown;
        public double PinX, PinY;
    }

    public sealed class HudModel
    {
        private const double DamageLife = 0.9;
        private const double PopTime = 0.16;
        /// <summary>How long a line stays in the list of who got whom.</summary>
        internal const double FeedLife = 7.0;
        private const int FeedMax = 5;
        private const int DamageMax = 24;
        /// <summary>
        /// How far off someone's name can be read, metres; and how near the middle of the screen they must
        /// be (as a slope, with a few metres' grace up close).
        /// </summary>
        private const double NameRange = 220.0;
        private const double NameCone = 0.09;
        private const double NameNear = 3.0;
        /// <summary>How long the health bar takes to catch up with your health, and the toast to come and go.</summary>
        internal const double HealthSlide = 0.12;
        internal const double TileFade = 0.15;
        private const double ToastFadeTime = 0.25;
        /// <summary>How many team mates there can be: a team of three is you and two more.</summary>
        internal const int MateMax = 2;

        /// <summary>What each weapon's numbers are written in.</summary>
        private static readonly uint[] WeaponHex = { 0xff7a2a, 0x3fe8ff };

        // --- Set by the game ---

        /// <summary>What someone is called (Consts.Player, or the id of a target): a bot's name, or a person's.</summary>
        public Func<int, string> NameOf = NoName;
        /// <summary>What is written under the two tiles: whatever fires the burst and the repeater on the device in hand.</summary>
        public string BurstLabel = "SHIFT";
        public string PulseLabel = "RMB";
        /// <summary>
        /// A Sniper has a scope where the others have a repeater: which step it is on (see
        /// GameInput.ZoomSteps). Nothing is drawn over the view for it: the view closes in, and the
        /// second tile says by how much.
        /// </summary>
        public int ZoomStep;
        /// <summary>The second tile is the scope's, and not the repeater's.</summary>
        internal bool Scope;
        internal double ScopeFlipAt = -100.0;
        private int lastZoomStep;
        internal static readonly string[] ZoomTexts = { "1×", "4×", "8×" };
        /// <summary>The last line of the banner at the end of a match: how to get out of it.</summary>
        public string BannerHint = "Enter — new match · Esc — menu";
        /// <summary>
        /// Time the game itself spends on a frame, milliseconds (smoothed), and the fraction of full
        /// resolution in use: for the FPS readout.
        /// </summary>
        public double FrameMs;
        public double RenderScale = 1.0;
        /// <summary>Online: milliseconds for word to reach the server and come back, or -1 when not online. Shown top right.</summary>
        public double PingMs = -1;
        /// <summary>The menu is up over the game: the end-of-match banner is in the menu while it is, not here.</summary>
        public bool MenuUp;

        // --- The Gorb, when the player is one (set by the game each frame) ---

        /// <summary>The player is their team's Gorb: what is shown is what it has, not health and weapons.</summary>
        public bool Gorb;
        /// <summary>Orbos in hand, written out.</summary>
        public string GorbOrbos = "";
        /// <summary>What is chosen (a GorbTool, as a number).</summary>
        public int GorbChosen;
        /// <summary>A line for each thing it can do: its name, what it costs, how many are up.</summary>
        public readonly string[] GorbLines = { "", "", "", "", "", "" };
        public readonly bool[] GorbAfford = new bool[6];
        /// <summary>Under the list: why the last thing asked for could not be done, or how to use what is chosen.</summary>
        public string GorbHint = "";
        public bool GorbHintBad;
        /// <summary>Where the cursor is on the screen, in the HUD's own units, and whether what is chosen can go where it points.</summary>
        public bool CursorShown;
        public double CursorX, CursorY;
        public bool CursorOk;

        // --- Read by the view ---

        internal HudSettings Settings;
        internal bool Visible = true;
        /// <summary>Out of the match (or down) and watching: no crosshair, no hit marker.</summary>
        internal bool Spectating;
        /// <summary>The HUD's own clock: seconds of Update.</summary>
        internal double Now;
        internal bool Royale;
        /// <summary>A team game: the count top left is of teams, and your team mates are listed under it.</summary>
        internal bool Teams;

        // Health.
        /// <summary>What class you are (its name, and its shape: see Looks.ClassShape), and what you are about to be if that is something else.</summary>
        internal string ClassName = "";
        internal int ClassShape = -1;
        internal string ClassNext = "";
        private int lastClass = -1;
        private int lastNextClass = -1;
        internal string HealthText = "";
        internal bool HealthRaised;
        internal bool HealthLow;
        private double healthFrac = 1.0;
        private double healthFrom = 1.0;
        private double healthSlideAt = -100.0;

        // The burst and the repeater: how much of each tile is uncovered (0...1), and what is written on it.
        internal double BurstDone = 1.0;
        internal bool BurstReady = true;
        internal string BurstText = "";
        internal double HeatDone = 1.0;
        internal bool HeatOver;
        internal string HeatText = "";
        /// <summary>When each tile last lit up or went dark: its rim and its glow take a moment (TileFade) to follow.</summary>
        internal double BurstFlipAt = -100.0;
        internal double HeatFlipAt = -100.0;
        internal double EnergyFrac = 1.0;

        // Double damage, while it lasts.
        internal bool BuffShown;
        internal string BuffText = "";

        // Shot down.
        internal bool DeathShown;
        internal string DeathTitle = "";
        internal string DeathSub = "";
        internal string DeathCount = "";

        // Battle royale: who is left, and lives in hand.
        internal string AliveLabel = "ALIVE";
        internal string AliveText = "0";
        internal int Lives;
        internal int LifeCap = Consts.RoyaleMaxLives;

        // Teams: the others on your side.
        internal readonly HudMate[] Mates = { new HudMate(), new HudMate() };
        internal int MateCount;

        // The team games: the two scores, the clock, and what is being fought over.
        internal bool Objective;
        internal bool FlagGame;
        internal readonly string[] SideScore = { "0", "0" };
        internal string ClockText = "";
        internal string GoalText = "";
        /// <summary>Each team's flag: 0 on its stand, 1 carried off, 2 lying where it fell.</summary>
        internal readonly int[] FlagAt = new int[2];
        /// <summary>You are carrying the other side's.</summary>
        internal bool HaveFlag;
        internal const int PlaceMax = 8;
        internal int PlaceCount;
        /// <summary>Each place: who holds it (-1 nobody), how far over it is (1 all the first team's, -1 all the second's), whether both sides are in it, whether you are.</summary>
        internal readonly int[] PlaceOwner = new int[PlaceMax];
        internal readonly double[] PlaceHold = new double[PlaceMax];
        internal readonly bool[] PlaceFought = new bool[PlaceMax];
        internal readonly bool[] PlaceHere = new bool[PlaceMax];
        internal readonly HudMark[] Marks = { new HudMark(), new HudMark(), new HudMark(), new HudMark(), new HudMark(), new HudMark(), new HudMark(), new HudMark() };
        internal int MarkCount;
        private readonly int[] lastSide = { -1, -1 };
        private int lastClock = -1;
        private static readonly string[] PlaceLetters = { "A", "B", "C", "D", "E", "F", "G", "H" };

        // Deathmatch: the leaders.
        internal string ScoreLabel = "";
        internal readonly HudScoreCell[] ScoreCells = new HudScoreCell[8];
        internal int ScoreCount;
        private int scoreLimit = -1;
        private readonly HudScoreRow[] scoreRows = new HudScoreRow[8];

        internal string FpsText = "";

        // The red flash on being hurt, and the hit marker: when each last went off.
        internal double HurtAt = -100.0;
        internal double HurtStrength;
        internal double HitAt = -100.0;
        internal bool HitKilled;

        internal string ToastText = "";
        private string toastSaid;
        /// <summary>0 (gone) to 1 (there), moving at a steady rate; the view eases it.</summary>
        internal double ToastFade;
        private bool toastShow;
        private double toastTimer;

        internal string AnnounceTitle = "";
        internal string AnnounceSub = "";
        internal double AnnounceAt = -100.0;

        internal readonly HudDamageNumber[] Numbers = new HudDamageNumber[DamageMax];
        internal readonly HudTag[] Tags = new HudTag[16];
        internal int TagCount;
        internal bool NameTagShown;
        internal string NameTagText = "";
        internal double NameTagX, NameTagY;
        private int named = Consts.Nobody;

        /// <summary>The lines showing, oldest first. (They are the same few objects over and over: see `spare`.)</summary>
        internal readonly List<HudFeedLine> Feed = new List<HudFeedLine>(FeedMax + 1);
        private readonly List<HudFeedLine> spare = new List<HudFeedLine>(FeedMax + 1);

        internal bool BannerShown;
        internal string BannerTitle = "";
        internal string BannerSub = "";
        internal bool BannerWon;
        internal MatchStats BannerStats;

        // What was last shown, to tell when something has changed.
        private int lastHealth = -1;
        private int lastMax = -1;
        private int lastBurst = -1;
        private int lastHeat = -1;
        private int lastHeatTenths = -1;
        private int lastEnergy = -1;
        private int lastBuff = -1;
        private int lastCount = -1;
        private int lastAlive = -1;
        private double fpsAccum;
        private int fpsFrames;
        /// <summary>The longest gap between two frames since the readout last changed: a hitch shows here and nowhere else.</summary>
        private double fpsWorst;
        private readonly StringBuilder fpsBuilder = new StringBuilder(96);
        private readonly string[] backIn = new string[16];
        private readonly string[] doubleDamage = new string[32];
        private readonly Vec3 probe = new Vec3();

        private static string NoName(int id)
        {
            return "";
        }

        public HudModel()
        {
            Settings.CrosshairStyle = CrosshairStyle.Cross;
            Settings.CrosshairColor = 0x7dff8a;
            Settings.CrosshairSize = 1.0;
            for (int i = 0; i < Numbers.Length; i++) Numbers[i] = new HudDamageNumber();
            for (int i = 0; i <= FeedMax; i++) spare.Add(new HudFeedLine());
            for (int i = 0; i < backIn.Length; i++) backIn[i] = "Back in " + UiWords.Number(i);
            for (int i = 0; i < doubleDamage.Length; i++) doubleDamage[i] = "DOUBLE DAMAGE " + UiWords.Number(i);
        }

        // --- What the game tells it ---

        public void SetVisible(bool v)
        {
            Visible = v;
        }

        /// <summary>Take the crosshair and the rest from the settings as they now are.</summary>
        public void ApplySettings(HudSettings s)
        {
            Settings = s;
            if (Settings.CrosshairSize <= 0) Settings.CrosshairSize = 1;
        }

        /// <summary>Flash the hit marker.</summary>
        public void Hit(bool killed)
        {
            HitKilled = killed;
            HitAt = Now;
        }

        /// <summary>
        /// Floating damage number. Hits on the same target in quick succession add up into one number
        /// rather than spamming the screen.
        /// </summary>
        public void Damage(int key, Vec3 at, int amount, int weapon, bool killed)
        {
            HudDamageNumber n = null;
            for (int i = 0; i < Numbers.Length; i++)
            {
                if (Numbers[i].Key == key && Numbers[i].Life > 0.25)
                {
                    n = Numbers[i];
                    break;
                }
            }
            if (n == null)
            {
                for (int i = 0; i < Numbers.Length; i++)
                {
                    if (Numbers[i].Life <= 0)
                    {
                        n = Numbers[i];
                        break;
                    }
                }
                if (n == null) return;
                n.Total = 0;
                n.Rise = 0;
                n.Key = key;
                n.Shown = false;
            }
            n.Total += amount;
            n.Life = DamageLife;
            n.World.Copy(at);
            n.Text = UiWords.Number(n.Total);
            n.Killed = killed;
            n.Color = killed ? 0xffe27au : WeaponHex[weapon < 0 ? 0 : weapon >= WeaponHex.Length ? WeaponHex.Length - 1 : weapon];
            // The pop is part of the number's own size (see Update), so it swells about its centre.
            n.Pop = killed ? 0.7 : 0.35;
            n.PopAge = 0;
        }

        /// <summary>Red flash when you are hurt.</summary>
        public void Hurt(double amount)
        {
            HurtStrength = Math.Min(0.75, 0.2 + amount / 60);
            HurtAt = Now;
        }

        /// <summary>A new match has begun: show what its mode calls for, and forget the last one.</summary>
        public void NewMatch(World world)
        {
            Royale = world.Royale;
            Objective = world.Objective != null;
            FlagGame = Objective && world.Objective.Flags;
            GoalText = Objective ? "FIRST TO " + world.Objective.ScoreLimit : "";
            lastSide[0] = -1;
            lastSide[1] = -1;
            lastClock = -1;
            MarkCount = 0;
            PlaceCount = 0;
            HaveFlag = false;
            // (The two sides of those games are not teams as a team royale has them: nobody is listed.)
            Teams = world.Teams.Count > 0 && !Objective;
            AliveLabel = Teams ? "TEAMS" : "ALIVE";
            scoreLimit = -1;
            ScoreCount = 0;
            ScoreLabel = "";
            while (Feed.Count > 0) DropFeed(0);
            BannerShown = false;
            Spectating = false;
            for (int i = 0; i < Numbers.Length; i++)
            {
                Numbers[i].Life = 0;
                Numbers[i].Shown = false;
            }
            TagCount = 0;
            NameTagShown = false;
            named = Consts.Nobody;
            lastAlive = -1;
            lastCount = -2;
            lastBuff = -1;
            // Whoever else is on your side, in the order the team has them.
            MateCount = 0;
            if (Teams)
            {
                List<int> members = world.Teams[0].Members;
                for (int i = 0; i < members.Count && MateCount < MateMax; i++)
                {
                    if (members[i] == Consts.Player) continue;
                    HudMate mate = Mates[MateCount++];
                    mate.Id = members[i];
                    mate.Health = 1;
                    mate.Low = false;
                    mate.Gone = false;
                    mate.PinShown = false;
                }
            }
            RefreshNames();
        }

        /// <summary>
        /// Somebody is called something else now (online, a person has come or gone): ask again what the
        /// team mates, and whoever is being looked at, are called.
        /// </summary>
        public void RefreshNames()
        {
            for (int i = 0; i < MateCount; i++)
            {
                HudMate mate = Mates[i];
                mate.Name = UiWords.Collapse(NameOf(mate.Id) ?? "");
                mate.NameCaps = UiWords.Upper(mate.Name);
            }
            named = Consts.Nobody;
        }

        /// <summary>Add a line to the list of who got whom. `tone` picks it out: `You` did it, it was done to `Me`, or it put somebody `Out`.</summary>
        public void FeedLine(string text, FeedTone tone = FeedTone.None)
        {
            HudFeedLine line = TakeFeed();
            line.IsText = true;
            line.Words = UiWords.Collapse(text);
            line.Tone = tone;
            line.Eliminated = tone == FeedTone.Out;
            line.Killer = null;
            line.Victim = "";
            line.Weapon = -1;
            line.Edge = false;
            line.IsSelf = false;
            PushFeed(line);
        }

        /// <summary>A colour that glows as a name over the dark plate: their own, lifted towards white.</summary>
        private static uint NameHex(Rgb3 c)
        {
            return Lift(c.R) << 16 | Lift(c.G) << 8 | Lift(c.B);
        }

        private static uint Lift(double v)
        {
            double k = (0.3 + 0.7 * (v < 0 ? 0 : v > 1 ? 1 : v)) * 255;
            double r = Math.Floor(k + 0.5);
            return (uint)(r < 0 ? 0 : r > 255 ? 255 : r);
        }

        /// <summary>Add a kill to the feed: killer, what did it, victim, and whether that put them out.</summary>
        public void FeedKill(FeedKill k)
        {
            HudFeedLine line = TakeFeed();
            line.IsText = false;
            line.Words = "";
            line.Tone = k.Tone;
            line.Eliminated = k.Eliminated;
            // (The plates are in capitals.)
            line.Killer = k.Killer == null ? null : UiWords.Upper(UiWords.Collapse(k.Killer));
            line.Victim = UiWords.Upper(UiWords.Collapse(k.Victim));
            line.KillerColor = NameHex(k.KillerColor);
            line.VictimColor = NameHex(k.VictimColor);
            line.KillerShape = k.KillerShape;
            line.VictimShape = k.VictimShape;
            // How: the weapon, and a ledge if they went over the edge (pushed, or with nobody near).
            line.Weapon = k.Weapon == Consts.WRocket || k.Weapon == Consts.WOrb ? k.Weapon : -1;
            line.Edge = k.Fell || line.Weapon < 0;
            line.IsSelf = k.IsSelf;
            PushFeed(line);
        }

        private HudFeedLine TakeFeed()
        {
            // (There is always one to spare: the list is never let grow past what the stock holds, less one.)
            if (spare.Count == 0) DropFeed(0);
            HudFeedLine line = spare[spare.Count - 1];
            spare.RemoveAt(spare.Count - 1);
            return line;
        }

        private void DropFeed(int index)
        {
            spare.Add(Feed[index]);
            Feed.RemoveAt(index);
        }

        private void PushFeed(HudFeedLine line)
        {
            line.Born = Now;
            Feed.Add(line);
            while (Feed.Count > FeedMax) DropFeed(0);
        }

        /// <summary>How the match ended for the player, across the middle of the screen until the next one.</summary>
        public void ShowBanner(string title, string sub, bool won, MatchStats stats = null)
        {
            BannerStats = stats;
            // (The labels of the headline numbers, and the heads of the table, are in capitals.)
            if (stats != null)
            {
                var caps = new MatchStats();
                caps.TileValues = stats.TileValues ?? new string[0];
                caps.TileNames = new string[stats.TileNames == null ? 0 : stats.TileNames.Length];
                for (int i = 0; i < caps.TileNames.Length; i++) caps.TileNames[i] = (stats.TileNames[i] ?? "").ToUpperInvariant();
                caps.Columns = new string[stats.Columns == null ? 0 : stats.Columns.Length];
                for (int i = 0; i < caps.Columns.Length; i++) caps.Columns[i] = (stats.Columns[i] ?? "").ToUpperInvariant();
                caps.Rows = stats.Rows ?? new string[0][];
                BannerStats = caps;
            }
            // (Whatever was being said a moment ago, this is the last word.)
            toastTimer = 0;
            toastShow = false;
            BannerTitle = UiWords.Collapse(title);
            BannerSub = UiWords.Collapse(sub);
            BannerWon = won;
            BannerShown = true;
        }

        public void HideBanner()
        {
            BannerShown = false;
        }

        /// <summary>
        /// Deathmatch: the leaders, best first (and you, if you are not among them), under how many
        /// kills win it. Cheap to call every frame: nothing happens unless something has changed.
        /// </summary>
        public void SetScores(int limit, List<HudScoreRow> rows)
        {
            int n = Math.Min(rows.Count, scoreRows.Length);
            bool same = limit == scoreLimit && n == ScoreCount;
            for (int i = 0; same && i < n; i++)
            {
                HudScoreRow a = rows[i];
                HudScoreRow b = scoreRows[i];
                same = a.Place == b.Place && a.Score == b.Score && a.Me == b.Me && string.Equals(a.Name, b.Name);
            }
            if (same) return;
            if (limit != scoreLimit) ScoreLabel = "FIRST TO " + UiWords.Number(limit);
            scoreLimit = limit;
            ScoreCount = n;
            for (int i = 0; i < n; i++)
            {
                HudScoreRow r = rows[i];
                scoreRows[i] = r;
                ScoreCells[i].Place = UiWords.Number(r.Place);
                ScoreCells[i].Name = r.Name ?? "";
                ScoreCells[i].Score = UiWords.Number(r.Score);
                ScoreCells[i].Me = r.Me;
            }
        }

        /// <summary>Say what brought the player down. The screen itself shows for as long as they are down.</summary>
        public void SetDeath(string title, string sub)
        {
            DeathTitle = UiWords.Collapse(title);
            DeathSub = UiWords.Collapse(sub);
        }

        public void ClearDeath()
        {
            DeathTitle = "";
            DeathSub = "";
        }

        /// <summary>Out of the match and watching: no crosshair, no hit marker.</summary>
        public void SetSpectating(bool v)
        {
            Spectating = v;
        }

        /// <summary>Something worth stopping for: big letters across the middle of the upper screen, and a line under them.</summary>
        public void Announce(string title, string sub)
        {
            AnnounceTitle = UiWords.Collapse(title);
            AnnounceSub = UiWords.Collapse(sub);
            AnnounceAt = Now;
        }

        public void Toast(string text, double seconds = 1.2)
        {
            // (The same words said again are not worked out again.)
            if (!ReferenceEquals(text, toastSaid))
            {
                toastSaid = text;
                ToastText = UiWords.Collapse(text);
            }
            toastShow = true;
            toastTimer = seconds;
        }

        // --- Every frame ---

        /// <summary>How full the health bar is drawn just now: it slides to where it should be rather than jumping.</summary>
        internal double HealthShown
        {
            get
            {
                double t = (Now - healthSlideAt) / HealthSlide;
                if (t >= 1) return healthFrac;
                return healthFrom + (healthFrac - healthFrom) * UiEase.Out(Math.Max(0, t));
            }
        }

        private static int HalfUp(double v)
        {
            return (int)Math.Floor(v + 0.5);
        }

        /// <summary>
        /// `camera` says where a point in the world is on the HUD, and where the eye is, for telling who
        /// is under the crosshair; `width` and `height` are the HUD's own size in points.
        /// </summary>
        public void Update(double dt, World world, Camera camera, double width, double height)
        {
            Now += dt;
            PlayerState p = world.Player;

            // --- vitals ---
            // Health is shown against the most it can be just now, which hurting other players raises a little.
            int hp = Math.Max(0, (int)Math.Ceiling(p.Health));
            int most = (int)Math.Floor(p.MaxHealth);
            if (p.Class != lastClass || p.NextClass != lastNextClass)
            {
                lastClass = p.Class;
                lastNextClass = p.NextClass;
                ClassName = Classes.Names[Classes.Is(p.Class) ? p.Class : Classes.Rocket].ToUpperInvariant();
                ClassShape = Looks.ClassShape(p.Class);
                ClassNext = p.NextClass == p.Class || !Classes.Is(p.NextClass) ? "" : "NEXT  " + Classes.Names[p.NextClass].ToUpperInvariant();
                // (What counts as low, and as raised, goes by the class.)
                lastHealth = -1;
            }
            if (hp != lastHealth || most != lastMax)
            {
                bool first = lastHealth < 0;
                lastHealth = hp;
                lastMax = most;
                double healthBase = world.Classes[Classes.Is(p.Class) ? p.Class : Classes.Rocket].Health;
                HealthText = UiWords.Number(hp);
                HealthRaised = most > healthBase;
                HealthLow = hp <= healthBase * 0.3;
                double frac = Math.Min(1, (double)hp / Math.Max(1, most));
                healthFrom = first ? frac : HealthShown;
                healthFrac = frac;
                healthSlideAt = Now;
            }
            // The burst: seconds until it is back, then ready, lit up.
            double wait = Math.Max(0, p.BurstAt - world.Time);
            int ready = HalfUp((1 - wait / Consts.BurstCooldown) * 200);
            // (Whether it is back is part of what is shown: the last sliver of the wait rounds to the same fraction as none.)
            int burstKey = ready + (wait <= 0 ? 1000 : 0);
            if (burstKey != lastBurst)
            {
                if (lastBurst >= 0 && BurstReady != (wait <= 0)) BurstFlipAt = Now;
                lastBurst = burstKey;
                BurstDone = ready / 200.0;
                BurstReady = wait <= 0;
                BurstText = wait <= 0 ? "" : UiWords.Number((int)Math.Ceiling(wait));
            }
            // (Or, for a Sniper, the scope.)
            Scope = world.Classes[p.Class].Scope;
            if (ZoomStep != lastZoomStep)
            {
                if ((ZoomStep > 0) != (lastZoomStep > 0)) ScopeFlipAt = Now;
                lastZoomStep = ZoomStep;
            }
            // The repeater: how much firing it has left; when it has overheated, the seconds until it is back.
            int heatKey = HalfUp((1 - p.Heat) * 200) + (p.Overheated ? 1000 : 0);
            if (heatKey != lastHeat)
            {
                if (lastHeat >= 0 && HeatOver != p.Overheated) HeatFlipAt = Now;
                lastHeat = heatKey;
                HeatDone = 1 - p.Heat;
                HeatOver = p.Overheated;
            }
            int heatTenths = p.Overheated ? HalfUp(p.Heat * world.PulseCoolTime * 10) : -1;
            if (heatTenths != lastHeatTenths)
            {
                lastHeatTenths = heatTenths;
                HeatText = heatTenths < 0 ? "" : UiWords.OnePlace(heatTenths / 10.0);
            }
            int energy = HalfUp(p.Energy);
            if (energy != lastEnergy)
            {
                lastEnergy = energy;
                EnergyFrac = Math.Max(0, Math.Min(1, p.Energy / Consts.EnergyMax));
            }
            // --- double damage, while it lasts ---
            int boost = (int)Math.Ceiling(Math.Max(0, p.DamageUntil - world.Time));
            if (boost != lastBuff)
            {
                lastBuff = boost;
                BuffShown = boost > 0;
                BuffText = boost < doubleDamage.Length ? doubleDamage[boost] : "DOUBLE DAMAGE " + UiWords.Number(boost);
            }

            // --- shot down: count the seconds until you are back ---
            // (Up in the cloud as the Gorb is not waiting for anything.)
            bool waiting = p.Down && p.Alive && !world.PlayerGorb && !double.IsInfinity(p.RespawnAt);
            int count = waiting ? (int)Math.Ceiling(Math.Max(0, p.RespawnAt - world.Time)) : -1;
            if (count != lastCount)
            {
                lastCount = count;
                DeathShown = waiting;
                Spectating = waiting || !p.Alive;
                if (waiting) DeathCount = count < backIn.Length ? backIn[count] : "Back in " + UiWords.Number(count);
            }

            if (world.Royale)
            {
                int alive = world.Standing;
                if (alive != lastAlive)
                {
                    lastAlive = alive;
                    AliveText = UiWords.Number(alive);
                }
                Lives = p.Lives;
                // Fewer can be held as the match goes on: the places that are gone, go.
                LifeCap = world.LifeCap;
            }

            if (Objective) Mission(world, camera, width, height);

            // --- teams: how the others on your side are doing, and where they are ---
            for (int i = 0; i < MateCount; i++)
            {
                HudMate mate = Mates[i];
                Target t = mate.Id >= 0 && mate.Id < world.Targets.Count ? world.Targets[mate.Id] : null;
                // (An empty bar for one who is down; a dim one for one who is out for good.)
                mate.Gone = t == null || t.Out;
                mate.Health = mate.Gone || !t.Alive ? 0 : HalfUp(Math.Min(1, t.Health / Math.Max(1, t.MaxHealth)) * 200) / 200.0;
                mate.Low = !mate.Gone && mate.Health <= 0.3;
                mate.PinShown = false;
                if (t == null || !t.Alive || t.Out) continue;
                probe.Set(t.Pos.X, t.Pos.Y + 2.4, t.Pos.Z);
                mate.PinShown = camera.Project(probe, width, height, out mate.PinX, out mate.PinY);
            }

            // --- fps, and ping ---
            // Frames per second as displayed, the time the game itself spends on a frame (so there is
            // something to read when the display is the limit), the resolution when it has been
            // lowered to keep up, and online how long word takes to get to the server and back.
            if (Settings.ShowFps || PingMs >= 0)
            {
                fpsAccum += dt;
                fpsFrames++;
                fpsWorst = Math.Max(fpsWorst, dt);
                if (fpsAccum >= 0.5)
                {
                    StringBuilder sb = fpsBuilder;
                    sb.Length = 0;
                    if (Settings.ShowFps)
                    {
                        sb.Append(UiWords.Number(HalfUp(fpsFrames / fpsAccum))).Append(" fps · ");
                        sb.Append(UiWords.OnePlace(FrameMs)).Append(" ms · worst ").Append(UiWords.Number(HalfUp(fpsWorst * 1000))).Append(" ms");
                        if (RenderScale < 0.995) sb.Append(" · ").Append(UiWords.Number(HalfUp(RenderScale * 100))).Append("% res");
                    }
                    if (PingMs >= 0)
                    {
                        if (sb.Length > 0) sb.Append(" · ");
                        sb.Append("ping ").Append(UiWords.Number(HalfUp(PingMs))).Append(" ms");
                    }
                    // (Only a new string when what it says is new.)
                    if (!Same(sb, FpsText)) FpsText = sb.ToString();
                    fpsWorst = 0;
                    fpsAccum = 0;
                    fpsFrames = 0;
                }
            }
            else if (FpsText.Length > 0)
            {
                FpsText = "";
            }

            // --- toast ---
            if (toastTimer > 0)
            {
                toastTimer -= dt;
                if (toastTimer <= 0) toastShow = false;
            }
            if (toastShow) ToastFade = Math.Min(1, ToastFade + dt / ToastFadeTime);
            else if (ToastFade > 0) ToastFade = Math.Max(0, ToastFade - dt / ToastFadeTime);

            // --- the kill feed: lines go when their time is up ---
            while (Feed.Count > 0 && Now - Feed[0].Born >= FeedLife) DropFeed(0);

            // --- what each pickup is: "2x" over double damage, "+100" over health ---
            TagCount = 0;
            for (int i = 0; i < world.Pickups.Count && TagCount < Tags.Length; i++)
            {
                Pickup pk = world.Pickups[i];
                if (!pk.Active) continue;
                probe.Set(pk.Pos.X, pk.Pos.Y + 3.2, pk.Pos.Z);
                double x;
                double y;
                if (!camera.Project(probe, width, height, out x, out y)) continue;
                Tags[TagCount].X = x;
                Tags[TagCount].Y = y;
                Tags[TagCount].Gold = pk.Kind == PickupKind.Damage;
                TagCount++;
            }

            LookAt(world, camera, width, height);

            // --- damage numbers ---
            for (int i = 0; i < Numbers.Length; i++)
            {
                HudDamageNumber n = Numbers[i];
                if (n.Life <= 0) continue;
                n.Life -= dt;
                if (n.Life <= 0)
                {
                    n.Shown = false;
                    continue;
                }
                n.Rise += dt * 42;
                if (!camera.Project(n.World, width, height, out n.X, out n.Y))
                {
                    n.Shown = false;
                    continue;
                }
                n.PopAge += dt;
                double k = Math.Max(0, 1 - n.PopAge / PopTime);
                n.Scale = 1 + n.Pop * k * k;
                n.Opacity = Math.Min(1, n.Life / 0.3);
                n.Shown = true;
            }
        }

        /// <summary>The team games: what the scores are, how long is left, and where everything that matters is.</summary>
        private void Mission(World world, Camera camera, double width, double height)
        {
            for (int k = 0; k < 2; k++)
            {
                if (world.TeamScore[k] == lastSide[k]) continue;
                lastSide[k] = world.TeamScore[k];
                SideScore[k] = UiWords.Number(world.TeamScore[k]);
            }
            int seconds = Math.Max(0, (int)Math.Ceiling(world.TimeLeft));
            if (seconds != lastClock)
            {
                lastClock = seconds;
                int s = seconds % 60;
                ClockText = UiWords.Number(seconds / 60) + (s < 10 ? ":0" : ":") + UiWords.Number(s);
            }
            MarkCount = 0;
            FlagState[] flags = world.Flags;
            if (flags != null)
            {
                HaveFlag = false;
                for (int k = 0; k < flags.Length && k < 2; k++)
                {
                    FlagState f = flags[k];
                    FlagAt[k] = f.AtHome ? 0 : f.Carrier != Consts.Nobody ? 1 : 2;
                    if (f.Carrier == Consts.Player)
                    {
                        HaveFlag = true;
                        continue;
                    }
                    Mark(camera, width, height, f.Pos.X, f.Pos.Y + (f.Carrier != Consts.Nobody ? 9.5 : 7.5), f.Pos.Z, Looks.TeamHex[k], k == 0 ? "YOUR FLAG" : "GOLD FLAG");
                }
                // With theirs in hand and yours away from home, the stand still wants finding.
                if (HaveFlag && FlagAt[0] != 0) Mark(camera, width, height, flags[0].Home.X, flags[0].Home.Y + 7.5, flags[0].Home.Z, Looks.TeamHex[0], "YOUR STAND");
            }
            PointState[] points = world.Points;
            if (points != null)
            {
                PlaceCount = Math.Min(points.Length, PlaceMax);
                Vec3 o = world.Player.Origin;
                double r = world.Objective.PointRadius;
                for (int k = 0; k < PlaceCount; k++)
                {
                    PointState pt = points[k];
                    PlaceOwner[k] = pt.Owner;
                    PlaceHold[k] = pt.Hold;
                    PlaceFought[k] = pt.Present[0] > 0 && pt.Present[1] > 0;
                    double dx = o.X - pt.Pos.X;
                    double dz = o.Z - pt.Pos.Z;
                    PlaceHere[k] = world.PlayerUp && dx * dx + dz * dz < r * r;
                    Mark(camera, width, height, pt.Pos.X, pt.Pos.Y + 18, pt.Pos.Z, pt.Owner >= 0 ? Looks.TeamHex[pt.Owner] : Looks.NeutralHex, PlaceLetters[k]);
                }
            }
        }

        /// <summary>Mark something in the world, if it is in front of the eye and on the screen.</summary>
        private void Mark(Camera camera, double width, double height, double x, double y, double z, uint hex, string label)
        {
            if (MarkCount >= Marks.Length) return;
            probe.Set(x, y, z);
            double sx, sy;
            if (!camera.Project(probe, width, height, out sx, out sy)) return;
            if (sx < 20 || sx > width - 20 || sy < 60 || sy > height - 40) return;
            HudMark m = Marks[MarkCount++];
            m.Shown = true;
            m.X = sx;
            m.Y = sy;
            m.Hex = hex;
            m.Label = label;
            // (To the nearest twenty-five metres: a number that is forever changing cannot be read.)
            Vec3 eye = camera.Eye;
            int far = (int)Math.Floor(M.Hypot(x - eye.X, y - eye.Y, z - eye.Z) / 25 + 0.5) * 25;
            if (far != m.FarWas)
            {
                m.FarWas = far;
                m.Far = UiWords.Number(far) + " m";
            }
        }

        private static bool Same(StringBuilder sb, string s)
        {
            if (sb.Length != s.Length) return false;
            for (int i = 0; i < s.Length; i++)
            {
                if (sb[i] != s[i]) return false;
            }
            return true;
        }

        /// <summary>
        /// Whoever you are looking at, near enough to make out: their name over their head. (Team mates
        /// have a pin already.) Only one at a time: the one nearest the middle of the screen.
        /// </summary>
        private void LookAt(World world, Camera camera, double width, double height)
        {
            PlayerState p = world.Player;
            int best = Consts.Nobody;
            if (p.Alive && !p.Down)
            {
                Vec3 eye = camera.Eye;
                Vec3 look = camera.Forward;
                double bestOff = double.PositiveInfinity;
                for (int i = 0; i < world.Targets.Count; i++)
                {
                    Target t = world.Targets[i];
                    if (t.Body == null || !t.Alive || t.Out) continue;
                    if (Teams && world.Allies(Consts.Player, t.Id)) continue;
                    double dx = t.Pos.X - eye.X;
                    double dy = t.Pos.Y - eye.Y;
                    double dz = t.Pos.Z - eye.Z;
                    double along = dx * look.X + dy * look.Y + dz * look.Z;
                    if (along < 1 || along > NameRange) continue;
                    // How far off the line you are looking along they are: a few metres up close, a few degrees further off.
                    double off = Math.Sqrt(Math.Max(0, dx * dx + dy * dy + dz * dz - along * along));
                    if (off > Math.Max(NameNear, along * NameCone) || off / along >= bestOff) continue;
                    if (world.Terrain.RayBlocked(eye.X, eye.Y, eye.Z, t.Pos.X, t.Pos.Y + 1, t.Pos.Z)) continue;
                    best = t.Id;
                    bestOff = off / along;
                }
            }
            if (best == Consts.Nobody)
            {
                NameTagShown = false;
                named = Consts.Nobody;
                return;
            }
            Target who = world.Targets[best];
            if (best != named)
            {
                named = best;
                NameTagText = NameOf(best) ?? "";
            }
            probe.Set(who.Pos.X, who.Pos.Y + 2.2, who.Pos.Z);
            NameTagShown = camera.Project(probe, width, height, out NameTagX, out NameTagY);
        }
    }
}
