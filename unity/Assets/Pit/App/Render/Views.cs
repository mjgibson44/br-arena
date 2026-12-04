// What the things in the world look like: the bots, the shots, what falls from the sky, and the
// dust in the air. Each of these turns the simulation's state into sprites and lights every frame;
// none of them owns anything on the graphics card.

using System;
using System.Collections.Generic;
using Pit.Sim;

namespace Pit.App
{
    // --- bots ----------------------------------------------------------------------

    /// <summary>What there is to draw of one bot's body this frame: a solid, and the glow round it.</summary>
    public struct BodyInstance
    {
        /// <summary>xyz: its middle; w: how far its corners are from that.</summary>
        public Float4 PosReach;
        /// <summary>Which way round it is: a quaternion.</summary>
        public Float4 Turn;
        /// <summary>rgb: its colour, as displayed; a: how much of it the haze leaves.</summary>
        public Float4 Color;
        /// <summary>x, y: the size and strength of the wide glow round it; z, w: of the close one.</summary>
        public Float4 Glow;
        /// <summary>0...1: how white a hit has just turned it.</summary>
        public float Flash;
        /// <summary>Which solid: see BodyShapes.</summary>
        public int Shape;
        public double Distance;
    }

    /// <summary>
    /// Bots are solids of light: a body with flat faces (which shape says who it is), a coloured
    /// halo, and a pool of their own light on the ground beneath them (which is also what tells you
    /// how high one is). They hover: each stays upright, turning slowly about its own middle and
    /// swaying a little as it does, which is what shows it to be solid.
    ///
    /// The glow round each says how much health it has: reaching far out when it has plenty, drawn in
    /// close when it is nearly gone. There are no health bars.
    /// </summary>
    public sealed class BotViews
    {
        /// <summary>(Enough for sixty-four players and the five places they fight over.)</summary>
        public const int MaxPools = 160;
        /// <summary>Things that are drawn as the bodies are, and are not bodies: the two flags, and the shots that are solids.</summary>
        private const int Props = 4 + ShotSolids + GorbProps;
        /// <summary>What the Gorbs make that is drawn as a body is, for both sides: two parts to a turret and to a healing station, three arrowheads over a pad, and the heart of a black hole.</summary>
        private const int GorbProps = 2 * (2 * 4 + 2 * 3 + 3 * 4 + 1);
        /// <summary>How many shots at once may be drawn as solids: any more are flat shapes of light for the frame.</summary>
        public const int ShotSolids = 120;

        /// <summary>Draw the bodies as they were before they were solids: flat shapes that face you.</summary>
        public static bool Flat;
        /// <summary>For a picture of them: stand the bots in a row in front of the eye, as one of each class in turn.</summary>
        public static bool Parade;

        private struct View
        {
            public uint Hex;
            /// <summary>The colour as plain display components, for the sprites...</summary>
            public double R, G, B;
            /// <summary>...and as light, for what is lit by it.</summary>
            public double Lr, Lg, Lb;
            /// <summary>1 right after a hit, decaying to 0.</summary>
            public double Flash;
            public double Phase;
            /// <summary>Which polygon its body is (see Looks.ShapeNames), or -1 for a plain round orb.</summary>
            public int Shape;
        }

        private readonly View[] views;
        /// <summary>Pools of light to draw this frame: the first PoolCount of these.</summary>
        public readonly PoolInstance[] Pools = new PoolInstance[MaxPools];
        public int PoolCount;
        /// <summary>Bodies to draw this frame, furthest first: the first BodyCount of these.</summary>
        public readonly BodyInstance[] Bodies;
        public int BodyCount;
        /// <summary>
        /// The walls the Gorbs have built, which are drawn as what is built on the map is, and a
        /// number that changes whenever they do (so that whatever draws them knows to make them again).
        /// </summary>
        public readonly Solids Walls = new Solids();
        public int WallsVersion;
        private int wallsKey;

        /// <summary>Call once a frame with the world, after what is built is drawn: keeps <see cref="Walls"/> up to date.</summary>
        public void SetWalls(World world, bool any)
        {
            int key = 0;
            if (any)
            {
                for (int i = 0; i < world.Builds.Count; i++)
                {
                    Build b = world.Builds[i];
                    if (b.Active && b.Block != null) key = key * 31 + b.Id;
                }
            }
            if (key == wallsKey) return;
            wallsKey = key;
            Walls.Blocks.Clear();
            for (int i = 0; i < world.Builds.Count; i++)
            {
                Build b = world.Builds[i];
                if (b.Active && b.Block != null) Walls.Blocks.Add(b.Block);
            }
            WallsVersion++;
        }

        /// <summary>Distance over which haze dims far-off orbs.</summary>
        private const double HazeDistance = 1500.0;

        /// <summary>`looks` gives each bot (by id) its own colour and shape.</summary>
        public BotViews(World world, Look[] looks)
        {
            views = new View[world.Targets.Count];
            Bodies = new BodyInstance[views.Length + Props];
            for (int i = 0; i < views.Length; i++)
            {
                Target t = world.Targets[i];
                Look look = t.Id >= 0 && t.Id < looks.Length ? looks[t.Id] : new Look(Looks.BotName(t.Id), 0xff3d78, 0);
                Rgb3 c = look.Color;
                View v;
                v.Hex = look.Hex;
                v.R = c.R;
                v.G = c.G;
                v.B = c.B;
                v.Lr = Looks.SrgbToLinear(c.R);
                v.Lg = Looks.SrgbToLinear(c.G);
                v.Lb = Looks.SrgbToLinear(c.B);
                v.Flash = 0;
                v.Phase = t.Id * 1.7;
                v.Shape = look.Shape;
                views[i] = v;
            }
        }

        public uint Hex(int id)
        {
            return id >= 0 && id < views.Length ? views[id].Hex : 0xffffff;
        }

        /// <summary>A bot's colour as light.</summary>
        public Rgb3 Light(int id)
        {
            return id >= 0 && id < views.Length ? new Rgb3(views[id].Lr, views[id].Lg, views[id].Lb) : Rgb3.White;
        }

        public void OnHit(int id)
        {
            if (id >= 0 && id < views.Length) views[id].Flash = 1;
        }

        /// <summary>`camera` is only wanted for the parade.</summary>
        public void Update(World world, double alpha, double dt, Vec3 eye, Effects effects, Camera camera = null)
        {
            double time = world.Time;
            ParticleSystem glows = effects.Additive;
            PoolCount = 0;
            BodyCount = 0;
            List<Target> bots = world.Targets;

            for (int i = 0; i < bots.Count && i < views.Length; i++)
            {
                Target t = bots[i];
                if (!t.Alive)
                {
                    views[i].Flash = 0;
                    continue;
                }
                double x = t.Prev.X + (t.Pos.X - t.Prev.X) * alpha;
                double y = t.Prev.Y + (t.Pos.Y - t.Prev.Y) * alpha;
                double z = t.Prev.Z + (t.Pos.Z - t.Prev.Z) * alpha;
                // On parade: one of each class, lightest first, stood in a row on the ground ahead
                // of you. (Only those: the rest are not drawn.)
                ClassDef parade = null;
                if (Parade && camera != null)
                {
                    if (i >= Classes.Count) continue;
                    parade = world.Classes[Classes.Order[i]];
                    double along = (i - (Classes.Count - 1) * 0.5) * 8.5;
                    const double away = 30;
                    double ahead = Math.Max(1e-6, Math.Sqrt(camera.Forward.X * camera.Forward.X + camera.Forward.Z * camera.Forward.Z));
                    x = eye.X + camera.Forward.X / ahead * away + camera.Right.X * along;
                    z = eye.Z + camera.Forward.Z / ahead * away + camera.Right.Z * along;
                    y = world.Terrain.Height(x, z) + parade.Hover;
                }

                // Swell into existence with a little overshoot.
                double age = (time - t.SpawnTime) / 0.3;
                double s = 1.0;
                if (age < 1)
                {
                    double k = age - 1;
                    s = Math.Max(0.01, 1 + 2.2 * k * k * k + 1.2 * k * k);
                }
                if (views[i].Flash > 0) views[i].Flash = Math.Max(0, views[i].Flash - dt * 8);
                View v = views[i];
                // A player is the shape of its class, which it may change between one life and the next.
                int wear = t.Body != null ? Looks.ClassShape(parade != null ? parade.Id : t.Class) : v.Shape;
                double f = v.Flash;
                double breathe = 1 + Math.Sin(time * 3.1 + v.Phase) * 0.05;

                double dist = M.Hypot(x - eye.X, y - eye.Y, z - eye.Z);
                // Far-off orbs dim into the haze but never shrink to nothing: they are what you navigate by.
                double haze = Math.Exp(-Math.Pow(dist / HazeDistance, 1.5));
                double R = (parade != null ? parade.Radius : t.Radius) * s;
                // Health is the glow around the body: a soft light of its own colour that reaches a
                // long way out at full health (further still for a maximum raised past the usual) and
                // draws in as the health goes, until someone nearly gone is little more than the bare shape.
                double hp = Math.Max(0, t.Health / World.HealthBase);
                // (Nor to the same thing: a long way off, the big are still the big and the small the small.)
                double size = Math.Max(R * 2, dist * 0.006 / Looks.Zoom * Math.Max(0.7, R / Consts.GlideRadius)) * (1 + f * 0.15);
                double wide = size * (1.3 + 2.2 * hp) * breathe;
                double wideStrength = (0.08 + 0.1 * Math.Min(1, hp) + f * 0.3) * haze;
                double close = size * (1.15 + 1.1 * hp) * breathe * (1 + f * 0.5);
                double closeStrength = 0.34 * haze;
                // The body itself is always at full strength: a shape the size of what a shot has to
                // hit, which flares white when one does.
                if (Flat)
                {
                    glows.Sprite(x, y, z, wide, v.R, v.G, v.B, wideStrength);
                    glows.Sprite(x, y, z, close, v.R, v.G, v.B, closeStrength);
                    double br = v.R + (1 - v.R) * f;
                    double bg = v.G + (1 - v.G) * f;
                    double bb = v.B + (1 - v.B) * f;
                    // (A polygon is drawn a little over size, so that it covers what a shot has to hit.
                    // Your own side in a team game is plain and round: no corners to tell apart.)
                    if (wear >= 0) effects.Solid.Poly(x, y, z, size * 1.22, br, bg, bb, Math.Min(1, 0.4 + haze), wear < Looks.Polygons ? wear : 1);
                    else effects.Solid.Disc(x, y, z, size, br, bg, bb, Math.Min(1, 0.4 + haze));
                }
                else if (BodyCount < Bodies.Length - Props)
                {
                    // A solid, and its glow with it: whatever draws them draws each body over its own
                    // glow, so the glow is seen round the body and not across the front of it.
                    // (On parade, one of each.)
                    int shape = BodyShapes.Index(wear);
                    BodyInstance body;
                    body.PosReach = new Float4(x, y, z, size * 0.5 * BodyShapes.Reach(shape));
                    body.Turn = Hover(time, v.Phase);
                    body.Color = new Float4(v.R, v.G, v.B, Math.Min(1, 0.4 + haze));
                    // (The close glow a little stronger than it was for the flat shapes, which it lay across and lit.)
                    body.Glow = new Float4(wide, Math.Min(1, wideStrength), close, closeStrength * 1.3);
                    body.Flash = (float)f;
                    body.Shape = shape;
                    body.Distance = dist;
                    Add(body);
                }

                // Double damage shows as a ring of gold standing off from the body, turning slowly brighter and dimmer.
                if (t.DamageUntil > time) glows.Ring(x, y, z, size * 2.6, 1.0, 0.82, 0.25, (0.75 + 0.25 * Math.Sin(time * 9)) * haze);

                // Pool of light on the sand underneath.
                double sy;
                double snx;
                double sny;
                double snz;
                world.Terrain.Sample(x, z, out sy, out snx, out sny, out snz);
                // (Or on whatever is built there, if it is over that.)
                double rides = parade != null ? parade.Hover : t.Hover;
                if (world.Solids != null) world.Solids.Floor(x, z, y - rides + 0.5, ref sy, ref snx, ref sny, ref snz);
                // (How far off the ground it is, over where it rides when it is on it.)
                double height = y - sy - rides + (Consts.GlideHover - Consts.GlideRadius);
                if (height < 26 && sny > 0.3 && PoolCount < MaxPools)
                {
                    double k = Math.Max(0, 1 - height / 26);
                    double strength = (0.5 * k * k + f * 0.25) * haze;
                    if (strength > 0.01)
                    {
                        double poolSize = R * (5 + Math.Max(0, height) * 0.45);
                        // Additive, so dimming the colour is the same as lowering opacity.
                        Pools[PoolCount].PosSize = new Float4(x + snx * 0.12, sy + sny * 0.12, z + snz * 0.12, poolSize);
                        Pools[PoolCount].Normal = new Float4(snx, sny, snz, 0);
                        Pools[PoolCount].Color = new Float4(Looks.LinearToSrgb(v.Lr * strength), Looks.LinearToSrgb(v.Lg * strength), Looks.LinearToSrgb(v.Lb * strength), 1);
                        PoolCount++;
                    }
                }
            }
        }

        /// <summary>Kept furthest first, so that a nearer one's glow falls across a further one's body.</summary>
        private void Add(BodyInstance body)
        {
            int at = BodyCount++;
            while (at > 0 && Bodies[at - 1].Distance < body.Distance)
            {
                Bodies[at] = Bodies[at - 1];
                at--;
            }
            Bodies[at] = body;
        }

        /// <summary>
        /// Something to draw this frame as the bodies are drawn, with a glow of its own colour
        /// round its middle: `shape` is which solid (see BodyShapes), `size` how many metres one
        /// unit of it is, `yaw` how far it is turned about its upright. Call after Update.
        /// </summary>
        public void Prop(int shape, double x, double y, double z, double size, double yaw, Rgb3 c, double glow, double glowStrength, Vec3 eye)
        {
            Solid(shape, x, y, z, size, new Float4(0, Math.Sin(yaw * 0.5), 0, Math.Cos(yaw * 0.5)), c, glow, glowStrength, 0, eye);
        }

        /// <summary>Whether there is room this frame for another thing drawn as the bodies are.</summary>
        public bool Room
        {
            get { return BodyCount < Bodies.Length; }
        }

        /// <summary>
        /// The same, turned any way at all (`turn` is a quaternion), and whitened by `flash` (0 for
        /// its own colour, 1 for white): for a shot, which is hotter than a body is.
        /// </summary>
        public void Solid(int shape, double x, double y, double z, double size, Float4 turn, Rgb3 c, double glow, double glowStrength, double flash, Vec3 eye)
        {
            if (BodyCount >= Bodies.Length) return;
            double dist = M.Hypot(x - eye.X, y - eye.Y, z - eye.Z);
            double haze = Math.Exp(-Math.Pow(dist / HazeDistance, 1.5));
            BodyInstance body;
            body.PosReach = new Float4(x, y, z, size);
            body.Turn = turn;
            body.Color = new Float4(c.R, c.G, c.B, Math.Min(1, 0.4 + haze));
            double wide = Math.Max(glow, dist * 0.012 / Looks.Zoom);
            body.Glow = new Float4(wide, Math.Min(1, glowStrength * haze), wide * 0.45, glowStrength * 1.2 * haze);
            body.Flash = (float)flash;
            body.Shape = shape;
            body.Distance = dist;
            Add(body);
        }

        /// <summary>A pool of light to draw this frame, lying on ground that faces (nx, ny, nz). Call after Update.</summary>
        public void Pool(double x, double y, double z, double nx, double ny, double nz, double size, double r, double g, double b)
        {
            if (PoolCount >= MaxPools) return;
            Pools[PoolCount].PosSize = new Float4(x + nx * 0.12, y + ny * 0.12, z + nz * 0.12, size);
            Pools[PoolCount].Normal = new Float4(nx, ny, nz, 0);
            Pools[PoolCount].Color = new Float4(r, g, b, 1);
            PoolCount++;
        }

        /// <summary>How fast a hovering body turns about its upright, in radians a second: once round in about eight.</summary>
        private const double HoverTurn = 0.8;
        /// <summary>How far it leans as it sways, in radians: a few degrees.</summary>
        private const double HoverSway = 0.1;

        /// <summary>
        /// Which way round a hovering body is at `time` (a quaternion): turned about its upright by
        /// however long it has been turning, and then leant a little, this way and that. `phase`
        /// keeps any two from doing it in step.
        /// </summary>
        private static Float4 Hover(double time, double phase)
        {
            double half = (time * HoverTurn + phase) * 0.5;
            double by = Math.Sin(half);
            double bw = Math.Cos(half);
            // The lean: a small turn about a level axis, which wanders.
            double tx = HoverSway * Math.Sin(time * 0.8 + phase);
            double tz = HoverSway * Math.Cos(time * 0.63 + phase * 1.7);
            double lean = Math.Sqrt(tx * tx + tz * tz);
            double k = lean > 1e-9 ? Math.Sin(lean * 0.5) / lean : 0.5;
            double ax = tx * k;
            double az = tz * k;
            double aw = Math.Cos(lean * 0.5);
            // (The lean) times (the turn): the turn is made first, in the body's own frame.
            return new Float4(ax * bw - az * by, aw * by, ax * by + az * bw, aw * bw);
        }
    }

    // --- shots ---------------------------------------------------------------------

    /// <summary>
    /// What projectiles look like. The simulation's projectiles always travel the exact line from the
    /// eye through the crosshair; here the player's own are drawn starting low and to one side and
    /// eased onto that true line over the first few metres, so shots look like they leave a weapon but
    /// land on the crosshair.
    ///
    /// Every shot is a ball of light in the colour of whoever fired it: a halo and a white-hot core, a
    /// light on the sand beneath it, and a wake.
    /// </summary>
    public sealed class ProjectileViews
    {
        private struct ShotLook
        {
            public double HaloAlpha;
            /// <summary>Halo and core diameters in metres, and the smallest they may appear (as a fraction of distance).</summary>
            public double HaloSize, HaloMin, CoreSize, CoreMin;
            /// <summary>Radius of the light thrown on the ground.</summary>
            public double LightRadius;
            /// <summary>Distance over which a shot of yours eases from where it seems to leave onto its true path.</summary>
            public double Blend;
            /// <summary>Wake: metres between motes.</summary>
            public double Wake;
        }

        private static readonly ShotLook[] ShotLooks =
        {
            new ShotLook { HaloAlpha = 0.85, HaloSize = 3.0, HaloMin = 0.014, CoreSize = 1.15, CoreMin = 0.006, LightRadius = 11, Blend = 12, Wake = 0.5 },
            new ShotLook { HaloAlpha = 0.9, HaloSize = 1.3, HaloMin = 0.009, CoreSize = 0.5, CoreMin = 0.004, LightRadius = 3.5, Blend = 16, Wake = 0.9 },
        };

        /// <summary>The most wake motes one shot may leave in one frame.</summary>
        private const double WakePerFrame = 12.0;

        private sealed class View
        {
            public bool Active;
            public int Weapon;
            public Rgb3 Halo;
            public Rgb3 Core;
            public Rgb3 Light;
            public Projectile Proj;
            public int ProjId;
            /// <summary>Visual offset from the true path at launch (world space).</summary>
            public double Ox, Oy, Oz;
            /// <summary>Where the projectile started, to measure distance travelled.</summary>
            public double Sx, Sy, Sz;
            /// <summary>Last wake emission point.</summary>
            public double Tx, Ty, Tz;
            public double Spin;
            /// <summary>How big it is beside the usual shot of its kind: a heavy's are bigger, a light's smaller.</summary>
            public double Scale;
            /// <summary>What it is drawn as: see the Forms.</summary>
            public int Form;
        }

        /// <summary>A ball of light: the Rocket Guy's shots, and the Heavy's, which are bigger.</summary>
        public const int FormOrb = 0;
        /// <summary>A little solid the shape the Light is, tumbling as it goes.</summary>
        public const int FormDiamond = 1;
        /// <summary>A long thin rod, lying along the way it is going: the Sniper's.</summary>
        public const int FormRod = 2;

        /// <summary>The diamond among the bodies' shapes (see Looks.ShapeNames).</summary>
        private const int Diamond = 2;
        /// <summary>Further off than this a shot is too small for it to matter that it is a solid.</summary>
        private const double SolidWithin = 320;
        /// <summary>Half the length of a Sniper's shot, in metres.</summary>
        private const double RodHalf = 4.5;

        private readonly List<View> views = new List<View>(64);

        private static double Smooth(double t)
        {
            double c = t < 0 ? 0 : t > 1 ? 1 : t;
            return c * c * (3 - 2 * c);
        }

        /// <summary>
        /// Start drawing a newly fired projectile. For the player's own shots `from` is where the shot
        /// should seem to leave from, in world space; anyone else's start exactly where the simulation
        /// says (pass null).
        /// </summary>
        public void Spawn(World world, int projId, int weapon, Vec3 from, Rgb3 color, double scale = 1, int form = FormOrb)
        {
            // A point-blank shot can already have hit by the time we hear about it.
            Projectile proj = null;
            List<Projectile> all = world.Projectiles;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Active && all[i].Id == projId)
                {
                    proj = all[i];
                    break;
                }
            }
            if (proj == null) return;
            View v = null;
            for (int i = 0; i < views.Count; i++)
            {
                if (!views[i].Active)
                {
                    v = views[i];
                    break;
                }
            }
            if (v == null)
            {
                v = new View();
                views.Add(v);
            }
            Vec3 start = proj.Prev;
            v.Active = true;
            v.Weapon = weapon;
            v.Halo = color;
            v.Core = new Rgb3(color.R * 0.25 + 0.75, color.G * 0.25 + 0.75, color.B * 0.25 + 0.75);
            v.Light = new Rgb3(color.R * 1.6, color.G * 1.6, color.B * 1.6);
            v.Proj = proj;
            v.ProjId = projId;
            v.Ox = from != null ? from.X - start.X : 0;
            v.Oy = from != null ? from.Y - start.Y : 0;
            v.Oz = from != null ? from.Z - start.Z : 0;
            v.Sx = start.X;
            v.Sy = start.Y;
            v.Sz = start.Z;
            v.Tx = start.X + v.Ox;
            v.Ty = start.Y + v.Oy;
            v.Tz = start.Z + v.Oz;
            v.Spin = 0;
            v.Scale = scale;
            v.Form = form;
        }

        /// <summary>The quaternion that turns the upright to point along (x, y, z), which is one long.</summary>
        private static Float4 Along(double x, double y, double z)
        {
            double w = 1 + y;
            if (w < 1e-6) return new Float4(1, 0, 0, 0);
            double n = Math.Sqrt(z * z + x * x + w * w);
            return new Float4(z / n, 0, -x / n, w / n);
        }

        /// <summary>A turn of `angle` about an axis that leans, so that what tumbles shows every side of itself.</summary>
        private static Float4 Tumble(double angle)
        {
            double s = Math.Sin(angle * 0.5);
            // (0.36, 0.8, 0.48) is one long, as an axis has to be.
            return new Float4(0.36 * s, 0.8 * s, 0.48 * s, Math.Cos(angle * 0.5));
        }

        // On parade (see BotViews.Parade): one of each kind of shot, hung in a row over the bots.
        private static readonly int[] ParadeWeapon = { Consts.WRocket, Consts.WOrb, Consts.WRocket, Consts.WOrb, Consts.WRocket, Consts.WRocket, Consts.WOrb };
        private static readonly int[] ParadeForm = { FormOrb, FormOrb, FormDiamond, FormDiamond, FormRod, FormOrb, FormOrb };
        private static readonly double[] ParadeScale = { 1, 1, 0.7, 0.7, 1, 2.0, 1.6 };
        private Projectile[] parade;

        /// <summary>
        /// For a picture of them: the Rocket Guy's two shots, the Light's two, the Sniper's bolt and
        /// the Heavy's two, held still in a row in front of the eye, each as it is drawn in flight
        /// (going from left to right). Call every frame, before Update.
        /// </summary>
        public void Parade(Camera camera, Rgb3 color)
        {
            int n = ParadeForm.Length;
            if (parade == null)
            {
                parade = new Projectile[n];
                for (int i = 0; i < n; i++)
                {
                    var p = new Projectile();
                    p.Id = -100 - i;
                    p.Active = true;
                    p.Weapon = ParadeWeapon[i];
                    parade[i] = p;
                    var v = new View();
                    v.Active = true;
                    v.Weapon = ParadeWeapon[i];
                    v.Halo = color;
                    v.Core = new Rgb3(color.R * 0.25 + 0.75, color.G * 0.25 + 0.75, color.B * 0.25 + 0.75);
                    v.Light = new Rgb3(color.R * 1.6, color.G * 1.6, color.B * 1.6);
                    v.Proj = p;
                    v.ProjId = p.Id;
                    v.Scale = ParadeScale[i];
                    v.Form = ParadeForm[i];
                    // (Fired from a long way off: nothing here is still easing onto its path.)
                    v.Sx = 1e6;
                    views.Add(v);
                }
            }
            Vec3 e = camera.Eye;
            for (int i = 0; i < n; i++)
            {
                double across = (i - (n - 1) * 0.5) * 5.5;
                Projectile p = parade[i];
                p.Pos.Set(
                    e.X + camera.Forward.X * 22 + camera.Right.X * across + camera.Up.X * 4.5,
                    e.Y + camera.Forward.Y * 22 + camera.Right.Y * across + camera.Up.Y * 4.5,
                    e.Z + camera.Forward.Z * 22 + camera.Right.Z * across + camera.Up.Z * 4.5);
                p.Prev.Copy(p.Pos);
                p.Vel.Set(camera.Right.X * 100, camera.Right.Y * 100, camera.Right.Z * 100);
            }
        }

        /// <summary>Forget every shot being drawn (the world they belonged to is gone).</summary>
        public void Clear()
        {
            parade = null;
            for (int i = 0; i < views.Count; i++)
            {
                views[i].Active = false;
                views[i].Proj = null;
            }
        }

        /// <summary>The projectile hit something or timed out.</summary>
        public void End(int projId)
        {
            for (int i = 0; i < views.Count; i++)
            {
                if (views[i].Active && views[i].ProjId == projId)
                {
                    views[i].Active = false;
                    views[i].Proj = null;
                    return;
                }
            }
        }

        /// <summary>Submit this frame's shots. Call before Effects.Update().</summary>
        public void Update(double alpha, double dt, Vec3 eye, Effects fx, BotViews bots = null)
        {
            ParticleSystem glows = fx.Additive;
            int solids = 0;
            for (int i = 0; i < views.Count; i++)
            {
                View v = views[i];
                if (!v.Active) continue;
                Projectile p = v.Proj;
                if (p == null || !p.Active || p.Id != v.ProjId)
                {
                    v.Active = false;
                    v.Proj = null;
                    continue;
                }
                ShotLook look = ShotLooks[v.Weapon == Consts.WOrb ? 1 : 0];

                // True position this frame, eased over from where it appeared to leave.
                double x = p.Prev.X + (p.Pos.X - p.Prev.X) * alpha;
                double y = p.Prev.Y + (p.Pos.Y - p.Prev.Y) * alpha;
                double z = p.Prev.Z + (p.Pos.Z - p.Prev.Z) * alpha;
                double travelled = M.Hypot(x - v.Sx, y - v.Sy, z - v.Sz);
                double k = 1 - Smooth(travelled / look.Blend);
                double vx = x + v.Ox * k;
                double vy = y + v.Oy * k;
                double vz = z + v.Oz * k;

                // The orb. Far-off shots keep a minimum size on screen, so you can follow them.
                double dist = M.Hypot(vx - eye.X, vy - eye.Y, vz - eye.Z);
                double pulse = 1.0;
                if (v.Weapon == Consts.WRocket)
                {
                    // A slow throb, so the heavy orb feels alive.
                    v.Spin += dt * 14;
                    pulse = 1 + Math.Sin(v.Spin) * 0.08;
                }
                bool solid = v.Form != FormOrb && bots != null && bots.Room && solids < BotViews.ShotSolids && dist < SolidWithin * Looks.Zoom;
                if (v.Form == FormDiamond)
                {
                    // The Light's: a little diamond, turning over and over, in a small glow.
                    v.Spin += dt * 11;
                    double corner = Math.Max(look.CoreSize * 0.62 * v.Scale, dist * look.CoreMin * 0.8 / Looks.Zoom);
                    if (solid)
                    {
                        bots.Solid(Diamond, vx, vy, vz, corner, Tumble(v.Spin), v.Halo, corner * 3.2, 0.5, 0.3, eye);
                        solids++;
                    }
                    else
                    {
                        glows.Sprite(vx, vy, vz, Math.Max(look.HaloSize * 0.6 * v.Scale, dist * look.HaloMin / Looks.Zoom), v.Halo.R, v.Halo.G, v.Halo.B, look.HaloAlpha * 0.7);
                        glows.Poly(vx, vy, vz, corner * 2, v.Core.R, v.Core.G, v.Core.B, 1, Diamond);
                    }
                }
                else if (v.Form == FormRod)
                {
                    // The Sniper's: a long rod with its point where the shot is, and a spark there
                    // that keeps it findable from a long way off.
                    double speed = M.Hypot(p.Vel.X, p.Vel.Y, p.Vel.Z);
                    double ax = speed > 1e-6 ? p.Vel.X / speed : 0;
                    double ay = speed > 1e-6 ? p.Vel.Y / speed : 1;
                    double az = speed > 1e-6 ? p.Vel.Z / speed : 0;
                    // (No longer than how far it has come, or it would stick out behind whoever fired it.)
                    double half = Math.Min(RodHalf, Math.Max(0.3, travelled * 0.5));
                    if (solid)
                    {
                        bots.Solid(BodyShapes.RodShape, vx - ax * half, vy - ay * half, vz - az * half, half, Along(ax, ay, az), v.Halo, 1.6, 0.55, 0.45, eye);
                        solids++;
                    }
                    else
                    {
                        for (int j = 0; j < 4; j++) glows.Sprite(vx - ax * half * 0.5 * j, vy - ay * half * 0.5 * j, vz - az * half * 0.5 * j, Math.Max(0.5, dist * look.CoreMin / Looks.Zoom), v.Core.R, v.Core.G, v.Core.B, 0.9);
                    }
                    glows.Sprite(vx, vy, vz, Math.Max(0.9, dist * look.HaloMin * 0.7 / Looks.Zoom), v.Halo.R, v.Halo.G, v.Halo.B, look.HaloAlpha);
                }
                else
                {
                    glows.Sprite(vx, vy, vz, Math.Max(look.HaloSize * v.Scale, dist * look.HaloMin / Looks.Zoom) * pulse, v.Halo.R, v.Halo.G, v.Halo.B, look.HaloAlpha);
                    glows.Sprite(vx, vy, vz, Math.Max(look.CoreSize * v.Scale, dist * look.CoreMin / Looks.Zoom) * pulse, v.Core.R, v.Core.G, v.Core.B, 1);
                }
                fx.FrameLight(vx, vy, vz, v.Light.R, v.Light.G, v.Light.B, look.LightRadius * (v.Form == FormOrb ? v.Scale : 0.6));

                // Wake: motes at even spacing along the path. A shot that outruns its allowance for
                // the frame drops the part of the wake furthest behind rather than letting it fall
                // further back every frame.
                double spacing = look.Wake;
                double dx = vx - v.Tx;
                double dy = vy - v.Ty;
                double dz = vz - v.Tz;
                double d = M.Hypot(dx, dy, dz);
                double reach = spacing * WakePerFrame;
                if (d > reach)
                {
                    double skip = (d - reach) / d;
                    v.Tx += dx * skip;
                    v.Ty += dy * skip;
                    v.Tz += dz * skip;
                    dx = vx - v.Tx;
                    dy = vy - v.Ty;
                    dz = vz - v.Tz;
                    d = reach;
                }
                while (d >= spacing)
                {
                    v.Tx += (dx / d) * spacing;
                    v.Ty += (dy / d) * spacing;
                    v.Tz += (dz / d) * spacing;
                    if (v.Weapon == Consts.WRocket) fx.BlastTrail(v.Tx, v.Ty, v.Tz, v.Halo);
                    else fx.OrbTrail(v.Tx, v.Ty, v.Tz, v.Halo);
                    dx = vx - v.Tx;
                    dy = vy - v.Ty;
                    dz = vz - v.Tz;
                    d = M.Hypot(dx, dy, dz);
                }
            }
        }
    }

    // --- pickups -------------------------------------------------------------------

    public static class PickupViews
    {
        /// <summary>What has fallen from the sky: an orb of its colour under a tall streak of light, to be seen from afar.</summary>
        public static void Draw(World world, double alpha, Vec3 eye, Effects effects)
        {
            ParticleSystem glows = effects.Additive;
            List<Pickup> pickups = world.Pickups;
            for (int i = 0; i < pickups.Count; i++)
            {
                Pickup pk = pickups[i];
                if (!pk.Active) continue;
                double x = pk.Pos.X;
                double y = pk.Prev.Y + (pk.Pos.Y - pk.Prev.Y) * alpha;
                double z = pk.Pos.Z;
                bool gold = pk.Kind == PickupKind.Damage;
                double r = gold ? 1.0 : 0.3;
                double g = gold ? 0.8 : 1.0;
                double b = gold ? 0.2 : 0.45;
                double dist = M.Hypot(x - eye.X, y - eye.Y, z - eye.Z);
                double pulse = 1 + Math.Sin(world.Time * 5 + pk.Id) * 0.12;
                glows.Sprite(x, y, z, Math.Max(9, dist * 0.03 / Looks.Zoom) * pulse, r, g, b, 0.55);
                glows.Disc(x, y, z, Math.Max(2.4, dist * 0.008 / Looks.Zoom), r, g, b, 1);
                glows.Ring(x, y, z, Math.Max(5, dist * 0.016 / Looks.Zoom) * pulse, r, g, b, 0.9);
                // A pillar of light standing over it, to be found by from anywhere in the arena.
                double wide = Math.Max(5, dist * 0.014 / Looks.Zoom);
                for (int k = 1; k <= 26; k++) glows.Sprite(x, y + k * 15, z, wide, r, g, b, 0.6 * (1 - k / 27.0));
                effects.FrameLight(x, y, z, r * 0.8, g * 0.8, b * 0.8, 14);
            }
        }
    }

    // --- dust ----------------------------------------------------------------------

    /// <summary>
    /// Motes of dust hanging in the air around the camera.
    ///
    /// Smooth, untextured sand gives the eye nothing to judge speed by, so this puts a sparse field of
    /// faint streaks in the air: still, they drift on the wind; at speed they stretch and rush past.
    /// </summary>
    public sealed class Dust
    {
        /// <summary>The side of the box of motes round the camera, metres; and how many motes are in it.</summary>
        public const double Box = 80.0;
        public const int Motes = 520;

        private const double WindX = 2.4;
        private const double WindY = 0.15;
        private const double WindZ = 1.3;

        private double driftX;
        private double driftY;
        private double driftZ;

        /// <summary>Where the camera is in the box of motes (0...1 each way).</summary>
        public float OffsetX, OffsetY, OffsetZ;
        /// <summary>How far each mote is smeared by our own motion.</summary>
        public float StreakX, StreakY, StreakZ;
        public float Strength = 0.3f;

        private static float Wrap(double v)
        {
            double u = v / Box;
            return (float)(u - Math.Floor(u));
        }

        /// <summary>`velocity` is the camera's own velocity; streaks trail opposite to it.</summary>
        public void Update(double dt, Vec3 eye, Vec3 velocity)
        {
            driftX += WindX * dt;
            driftY += WindY * dt;
            driftZ += WindZ * dt;
            // Where the camera is in the box of motes. (Worked out here, in full precision: the
            // shader's own arithmetic is too coarse this far from the origin.)
            OffsetX = Wrap(eye.X - driftX);
            OffsetY = Wrap(eye.Y - driftY);
            OffsetZ = Wrap(eye.Z - driftZ);
            // Apparent motion of the air past us, held for about a thirtieth of a second.
            const double hold = 0.03;
            StreakX = (float)((velocity.X - WindX) * hold);
            StreakY = (float)((velocity.Y - WindY) * hold);
            StreakZ = (float)((velocity.Z - WindZ) * hold);
            double speed = M.Hypot(velocity.X, velocity.Y, velocity.Z);
            Strength = (float)(0.22 + Math.Min(0.4, speed / 150));
        }
    }
}
