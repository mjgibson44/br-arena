// The two games played for something other than kills, by two teams, each with a base of its own
// at its end of the map:
//
//   capture the flag   each team's flag stands at its base. Carry the other team's to your own
//                      stand, while your own flag is on it, and that is a capture. A carrier who
//                      goes down drops it where they were; one of its own team touching it sends
//                      it home, and so does leaving it lying long enough.
//
//   domination         there are places to hold. Stand in one with nobody of the other team there
//                      and it comes over to your side; every place held scores, all the time.
//
// Everyone comes back at their own base a few seconds after going down, as often as it takes.
// Nobody can hurt their own side. The player's team is team 0.
//
// (The web version has neither game.)

using System;
using System.Collections.Generic;

namespace Pit.Sim
{
    /// <summary>Present on a map for one of these games.</summary>
    public sealed class ObjectiveDef
    {
        /// <summary>Capture the flag; otherwise, domination.</summary>
        public bool Flags;
        /// <summary>Players a side.</summary>
        public int TeamSize;
        /// <summary>The middle of each team's base.</summary>
        public Vec3[] Bases;
        /// <summary>Where each team's players appear, and which way they face when they do.</summary>
        public List<SpawnPoint>[] Spawns;
        /// <summary>Capture the flag: where each team's flag stands.</summary>
        public Vec3[] Stands;
        /// <summary>Domination: the places to hold.</summary>
        public Vec3[] Points;
        public double PointRadius = 24;
        /// <summary>The score that wins: captures, or points.</summary>
        public int ScoreLimit;
        /// <summary>Seconds the match may last: whoever is ahead then has won.</summary>
        public double TimeLimit;
    }

    public sealed class FlagState
    {
        /// <summary>Whose it is.</summary>
        public int Team;
        public readonly Vec3 Home = new Vec3();
        public readonly Vec3 Pos = new Vec3();
        public readonly Vec3 Prev = new Vec3();
        /// <summary>Who has it (Player, or a target's id), or Nobody.</summary>
        public int Carrier = Consts.Nobody;
        public bool AtHome = true;
        /// <summary>Lying where it was dropped: when it goes home by itself.</summary>
        public double ReturnAt;
    }

    public sealed class PointState
    {
        public readonly Vec3 Pos = new Vec3();
        /// <summary>Which team holds it: 0, 1, or -1 for neither.</summary>
        public int Owner = -1;
        /// <summary>How far over it is: 1 is all team 0's, -1 all team 1's.</summary>
        public double Hold;
        /// <summary>How many of each team are standing in it.</summary>
        public readonly int[] Present = new int[2];
    }

    public sealed partial class World
    {
        /// <summary>A dropped flag goes home by itself after this long.</summary>
        public const double FlagReturnTime = 30;
        /// <summary>How near a flag (or a stand) a body has to come, across and up or down.</summary>
        private const double FlagReach = 5;
        private const double FlagReachUp = 7;
        /// <summary>Seconds one player alone takes to bring a place from nobody's to theirs (and, before that, from the others' to nobody's).</summary>
        private const double PointTime = 6;
        /// <summary>How much faster than usual bots get about in these games.</summary>
        private const double ObjectiveHurry = 1.3;
        /// <summary>A place counts whoever is this far above or below it.</summary>
        private const double PointReachUp = 40;

        /// <summary>What this match is played for, or null.</summary>
        public ObjectiveDef Objective { get; private set; }
        /// <summary>Capture the flag: the two flags, by team. Null otherwise.</summary>
        public FlagState[] Flags { get; private set; }
        /// <summary>Domination: the places. Null otherwise.</summary>
        public PointState[] Points { get; private set; }
        public readonly int[] TeamScore = new int[2];
        /// <summary>Seconds of the match left.</summary>
        public double TimeLeft { get; private set; }
        /// <summary>Who won: a team, -1 for a draw, -2 while it is still going.</summary>
        public int Winner { get; private set; } = -2;
        private double nextScoreAt = 1;

        /// <summary>Which team someone (Player, or a target's id) is on: 0 or 1, or -1 where there are no such teams.</summary>
        public int SideOf(int id)
        {
            Team team;
            return Objective != null && teamOf.TryGetValue(id, out team) ? team.Id : -1;
        }

        /// <summary>Somewhere at a team's base to appear.</summary>
        private void SpawnSpot(int team, out double x, out double z, out double yaw)
        {
            List<SpawnPoint> spots = Objective.Spawns[team];
            SpawnPoint sp = spots[rng.Int(spots.Count)];
            x = sp.Pos.X;
            z = sp.Pos.Z;
            yaw = sp.Yaw;
        }

        /// <summary>The start of one of these games: the two teams, everyone at their own base, and whatever is played for where it begins.</summary>
        private void Muster()
        {
            ObjectiveDef def = Objective;
            for (int k = 0; k < 2; k++) Teams.Add(new Team { Id = k, Lives = 0, Out = false });
            Teams[0].Members.Add(PLAYER);
            teamOf[PLAYER] = Teams[0];
            int n = 1;
            for (int i = 0; i < Targets.Count; i++)
            {
                Target t = Targets[i];
                if (t.Body == null) continue;
                Team team = Teams[n < def.TeamSize ? 0 : 1];
                team.Members.Add(t.Id);
                teamOf[t.Id] = team;
                n++;
            }
            // (Dealt out in order, the player first: nobody starts where somebody else does while there are places left.)
            SpawnPoint first = def.Spawns[0][0];
            PlacePlayer(first.Pos.X, first.Pos.Z, first.Yaw);
            int dealt0 = 1;
            int dealt1 = 0;
            for (int i = 0; i < Targets.Count; i++)
            {
                Target t = Targets[i];
                if (t.Body == null) continue;
                int side = teamOf[t.Id].Id;
                List<SpawnPoint> spots = def.Spawns[side];
                SpawnPoint sp = spots[(side == 0 ? dealt0++ : dealt1++) % spots.Count];
                Sim.Targets.Place(t, rng, 0, botEnv, sp.Pos.X, sp.Pos.Z);
                ApplyClass(t);
                t.Post = -1;
            }
            if (def.Flags)
            {
                Flags = new FlagState[2];
                for (int k = 0; k < 2; k++)
                {
                    var f = new FlagState { Team = k };
                    f.Home.Copy(def.Stands[k]);
                    f.Pos.Copy(f.Home);
                    f.Prev.Copy(f.Home);
                    Flags[k] = f;
                }
            }
            else
            {
                Points = new PointState[def.Points.Length];
                for (int k = 0; k < Points.Length; k++)
                {
                    Points[k] = new PointState();
                    Points[k].Pos.Copy(def.Points[k]);
                }
            }
            TimeLeft = def.TimeLimit;
            RaiseGorbs();
            // (Kills are counted, but it is not kills that end it.)
            ScoreLimit = int.MaxValue;
        }

        /// <summary>Where someone's feet are. False if they are not up and about.</summary>
        private bool Feet(int id, out double x, out double y, out double z)
        {
            if (id == PLAYER)
            {
                Vec3 o = Player.Origin;
                x = o.X;
                y = o.Y;
                z = o.Z;
                return PlayerUp;
            }
            Target t = id >= 0 && id < Targets.Count ? Targets[id] : null;
            if (t == null || t.Body == null)
            {
                x = y = z = 0;
                return false;
            }
            x = t.Pos.X;
            y = t.Pos.Y - t.Hover;
            z = t.Pos.Z;
            return t.Alive;
        }

        /// <summary>Everything the match is played for, for one tick.</summary>
        private void UpdateObjective(double dt)
        {
            if (Flags != null) UpdateFlags();
            else UpdatePoints(dt);
            TimeLeft -= dt;
            int limit = Objective.ScoreLimit;
            if (TeamScore[0] >= limit || TeamScore[1] >= limit || TimeLeft <= 0)
            {
                if (TimeLeft < 0) TimeLeft = 0;
                Over = true;
                Winner = TeamScore[0] > TeamScore[1] ? 0 : TeamScore[1] > TeamScore[0] ? 1 : -1;
                GameEvent ev = Events.Emit(EventType.MatchOver);
                ev.Team = Winner;
                ev.Won = Winner == 0;
            }
        }

        // --- capture the flag --------------------------------------------------------------------

        private void UpdateFlags()
        {
            for (int k = 0; k < 2; k++)
            {
                FlagState f = Flags[k];
                f.Prev.Copy(f.Pos);
                double x, y, z;
                if (f.Carrier != NOBODY)
                {
                    // Carried: it goes where its carrier goes.
                    if (!Feet(f.Carrier, out x, out y, out z))
                    {
                        DropFlag(f.Carrier);
                        continue;
                    }
                    f.Pos.Set(x, y, z);
                    // Home, with their own flag on its stand: a capture.
                    FlagState own = Flags[1 - k];
                    if (own.AtHome && Near(x, y, z, own.Home))
                    {
                        int who = f.Carrier;
                        SendHome(f);
                        TeamScore[1 - k]++;
                        GameEvent ev = Events.Emit(EventType.FlagCaptured);
                        ev.Team = 1 - k;
                        ev.Who = who;
                    }
                    continue;
                }
                if (!f.AtHome && Time >= f.ReturnAt)
                {
                    SendHome(f);
                    GameEvent ev = Events.Emit(EventType.FlagReturned);
                    ev.Team = k;
                    ev.Who = NOBODY;
                    continue;
                }
                // Who is touching it? One of the other team takes it; one of its own sends it home.
                for (int team = 0; team < 2 && f.Carrier == NOBODY; team++)
                {
                    List<int> members = Teams[team].Members;
                    if (team == k && f.AtHome) continue;
                    for (int m = 0; m < members.Count; m++)
                    {
                        int id = members[m];
                        if (!Feet(id, out x, out y, out z) || !Near(x, y, z, f.Pos)) continue;
                        if (team == k)
                        {
                            SendHome(f);
                            GameEvent ev = Events.Emit(EventType.FlagReturned);
                            ev.Team = k;
                            ev.Who = id;
                        }
                        else
                        {
                            f.Carrier = id;
                            f.AtHome = false;
                            GameEvent ev = Events.Emit(EventType.FlagTaken);
                            ev.Team = k;
                            ev.Who = id;
                        }
                        break;
                    }
                    if (f.AtHome) break;
                }
            }
        }

        private static bool Near(double x, double y, double z, Vec3 at)
        {
            double dx = x - at.X;
            double dz = z - at.Z;
            double dy = y - at.Y;
            return dx * dx + dz * dz < FlagReach * FlagReach && dy > -FlagReachUp && dy < FlagReachUp;
        }

        private void SendHome(FlagState f)
        {
            f.Carrier = NOBODY;
            f.AtHome = true;
            f.Pos.Copy(f.Home);
            f.Prev.Copy(f.Home);
        }

        /// <summary>Whoever this is has gone down: if they had a flag, it lies where they were.</summary>
        private void DropFlag(int id)
        {
            if (Flags == null) return;
            for (int k = 0; k < 2; k++)
            {
                FlagState f = Flags[k];
                if (f.Carrier != id) continue;
                f.Carrier = NOBODY;
                // On whatever is under it: the sand, or something built on the sand.
                double ground = Terrain.Height(f.Pos.X, f.Pos.Z);
                if (Solids != null) ground = Solids.Under(f.Pos.X, f.Pos.Z, f.Pos.Y + 0.5, ground);
                f.Pos.Y = ground;
                f.ReturnAt = Time + FlagReturnTime;
                GameEvent ev = Events.Emit(EventType.FlagDropped);
                ev.Team = k;
                ev.Who = id;
            }
        }

        // --- domination --------------------------------------------------------------------------

        private void UpdatePoints(double dt)
        {
            double radius = Objective.PointRadius;
            for (int k = 0; k < Points.Length; k++)
            {
                Points[k].Present[0] = 0;
                Points[k].Present[1] = 0;
            }
            for (int team = 0; team < 2; team++)
            {
                List<int> members = Teams[team].Members;
                for (int m = 0; m < members.Count; m++)
                {
                    double x, y, z;
                    if (!Feet(members[m], out x, out y, out z)) continue;
                    for (int k = 0; k < Points.Length; k++)
                    {
                        Vec3 c = Points[k].Pos;
                        double dx = x - c.X;
                        double dz = z - c.Z;
                        if (dx * dx + dz * dz < radius * radius && Math.Abs(y - c.Y) < PointReachUp) Points[k].Present[team]++;
                    }
                }
            }
            for (int k = 0; k < Points.Length; k++)
            {
                PointState pt = Points[k];
                int a = pt.Present[0];
                int b = pt.Present[1];
                double want;
                double rate;
                if (a > 0 && b > 0) continue;
                if (a > 0 || b > 0)
                {
                    // One team alone: it comes over to them, faster for two or three than for one.
                    want = a > 0 ? 1 : -1;
                    rate = (0.6 + 0.4 * Math.Min(3, a + b)) / PointTime;
                }
                else if (pt.Owner >= 0)
                {
                    // Nobody there: whoever holds it has it back as it was, slowly.
                    want = pt.Owner == 0 ? 1 : -1;
                    rate = 0.5 / PointTime;
                }
                else
                {
                    continue;
                }
                double before = pt.Hold;
                pt.Hold = want > 0 ? Math.Min(1, pt.Hold + rate * dt) : Math.Max(-1, pt.Hold - rate * dt);
                int owner = pt.Owner;
                if (pt.Hold >= 1) owner = 0;
                else if (pt.Hold <= -1) owner = 1;
                else if ((owner == 0 && pt.Hold <= 0) || (owner == 1 && pt.Hold >= 0)) owner = -1;
                if (owner != pt.Owner)
                {
                    pt.Owner = owner;
                    GameEvent ev = Events.Emit(EventType.PointTaken);
                    ev.Id = k;
                    ev.Team = owner;
                }
                else if (before == pt.Hold)
                {
                    continue;
                }
            }
            // Every place held scores, once a second.
            if (Time >= nextScoreAt)
            {
                nextScoreAt += 1;
                for (int k = 0; k < Points.Length; k++)
                {
                    if (Points[k].Owner >= 0) TeamScore[Points[k].Owner]++;
                }
            }
        }

        // --- what the bots make of it ------------------------------------------------------------

        private readonly int[] posted = new int[32];

        /// <summary>Send every bot where its team needs it. (It shoots at whoever it sees on the way, as ever.)</summary>
        private void DirectBots()
        {
            bool choose = Tick % 30 == 0;
            for (int i = 0; i < Targets.Count; i++)
            {
                Target t = Targets[i];
                if (t.Body == null || !t.Alive || t.Human) continue;
                int team = SideOf(t.Id);
                if (team < 0) continue;
                double gx, gz;
                bool go = Flags != null ? FlagGoal(t, team, out gx, out gz) : PointGoal(t, team, choose && (t.Id + Tick / 30) % 4 == 0, out gx, out gz);
                t.Seek = go;
                t.SeekX = gx;
                t.SeekZ = gz;
            }
        }

        /// <summary>A place to be near (cx, cz) that moves round it, a different one for each bot: so that those waiting about do not stand in a heap.</summary>
        private void Around(Target t, double cx, double cz, double radius, out double x, out double z)
        {
            double a = t.Id * 2.4 + Math.Floor(Time / 5 + t.Id * 0.37) * 1.9;
            x = cx + M.Cos(a) * radius;
            z = cz + M.Sin(a) * radius;
        }

        /// <summary>
        /// The way to somewhere a long way off: not straight at it but down a lane of the bot's
        /// own, off to one side or the other, until it is near. (So the two teams do not simply
        /// run into each other in the middle, and a base is come at from every side.)
        /// </summary>
        private void ByLane(Target t, double tx, double tz, out double gx, out double gz)
        {
            double dx = tx - t.Pos.X;
            double far = dx < 0 ? -dx : dx;
            if (far < 420)
            {
                gx = tx;
                gz = tz;
                return;
            }
            double lane = ((t.Id * 37) % 7 - 3) * 105;
            gx = tx - (dx < 0 ? -380 : 380);
            gz = tz + lane;
        }

        private bool FlagGoal(Target t, int team, out double gx, out double gz)
        {
            FlagState ours = Flags[team];
            FlagState theirs = Flags[1 - team];
            // With their flag: home.
            if (theirs.Carrier == t.Id)
            {
                ByLane(t, ours.Home.X, ours.Home.Z, out gx, out gz);
                // (If ours is not there to come home to, wait near the stand rather than on it.)
                if (!ours.AtHome && M.Hypot(ours.Home.X - t.Pos.X, ours.Home.Z - t.Pos.Z) < 420) Around(t, ours.Home.X, ours.Home.Z, 30, out gx, out gz);
                return true;
            }
            // One in four keeps to their own end.
            bool keeper = t.Id % 4 == 0;
            double dx = ours.Pos.X - t.Pos.X;
            double dz = ours.Pos.Z - t.Pos.Z;
            double away = M.Hypot(dx, dz);
            // (All but one in four of them, wherever it has got to: or two teams each sit on the
            // other's flag for the rest of the match.)
            if (!ours.AtHome && (t.Id % 4 != 1 || away < 300))
            {
                // Ours is out: get to it, lying or carried.
                gx = ours.Pos.X;
                gz = ours.Pos.Z;
                return true;
            }
            if (keeper)
            {
                Around(t, ours.Home.X, ours.Home.Z, 45, out gx, out gz);
                // (With somebody to fight in view, fight them.)
                return !t.Sees;
            }
            if (theirs.Carrier == NOBODY)
            {
                ByLane(t, theirs.Pos.X, theirs.Pos.Z, out gx, out gz);
                return true;
            }
            // One of ours has it: go with them.
            Around(t, theirs.Pos.X, theirs.Pos.Z, 20, out gx, out gz);
            return true;
        }

        private bool PointGoal(Target t, int team, bool choose, out double gx, out double gz)
        {
            PointState[] points = Points;
            if (t.Post < 0 || t.Post >= points.Length || choose)
            {
                // How many of its team are bound for each place already.
                for (int k = 0; k < points.Length; k++) posted[k] = 0;
                List<int> members = Teams[team].Members;
                for (int m = 0; m < members.Count; m++)
                {
                    int id = members[m];
                    if (id == PLAYER || id == t.Id) continue;
                    int at = Targets[id].Post;
                    if (at >= 0 && at < points.Length && Targets[id].Alive) posted[at]++;
                }
                double share = Math.Max(1, members.Count / (double)points.Length);
                int best = 0;
                double bestScore = double.NegativeInfinity;
                for (int k = 0; k < points.Length; k++)
                {
                    PointState pt = points[k];
                    // A place that is not ours is worth going to; one of ours with the others in it nearly as much; one safely ours hardly at all.
                    double need = pt.Owner != team ? 1 : pt.Present[1 - team] > 0 ? 0.9 : 0.12;
                    double d = M.Hypot(pt.Pos.X - t.Pos.X, pt.Pos.Z - t.Pos.Z);
                    double score = need / (1 + d / 500) / (1 + posted[k] / share);
                    // (Not forever changing its mind.)
                    if (k == t.Post) score *= 1.25;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = k;
                    }
                }
                t.Post = best;
            }
            PointState to = points[t.Post];
            double away = M.Hypot(to.Pos.X - t.Pos.X, to.Pos.Z - t.Pos.Z);
            if (away > Objective.PointRadius * 0.7)
            {
                gx = to.Pos.X;
                gz = to.Pos.Z;
                return true;
            }
            // There: keep moving about inside it.
            Around(t, to.Pos.X, to.Pos.Z, Objective.PointRadius * 0.5, out gx, out gz);
            return true;
        }
    }
}
