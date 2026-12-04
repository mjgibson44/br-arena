// Renders every sound the game makes without playing any of them, writes each to a file to be
// listened to, and checks what came out.
//
//   AudioDump <out-dir> [--ref <dir>] [--scripts]
//
// Each sound is made as the game makes it (through Sfx) and rendered as Unity would ask for it:
// in blocks of 256, 512 and 1024 frames by turns, once at 48 kHz and once at 44.1 kHz. For each
// it writes <out-dir>/<sound>_<rate>.wav (16-bit stereo) and prints how long the sound lasted,
// its peak and its RMS level, and for the ones out in the world how it was balanced between the
// ears. How long each lasts is checked against the numbers in the Synth (the longest of its
// voices: delay + 1.6 × duration + 0.02 s, and the compressor's 6 ms on top), and the balance
// against the Web Audio API's panner worked out separately here.
//
// Then it checks the things a sound card would never tell you: that a block is the same whatever
// size of piece it is asked for in, that one channel and six get what they should, that pausing
// stops the clock, that a change of sample rate starts again cleanly, and that Render does not
// wait when the game's thread has the lock; that nothing allocates, and how long the worst case
// takes. Last, a stress pass: a second thread makes sounds as fast as it can while this one
// renders a minute of audio, and neither is allowed to allocate a byte, nor any sample to pass
// full scale.
//
// It also writes <out-dir>/script/<sound>_<rate>.txt: every call and every block of that take,
// with its numbers exact. Play the same script to the native version's Synth.swift (parity/check.sh
// does) and the samples can be set against these with --ref, which wants <dir>/<sound>_<rate>.f32:
// the two ears side by side, 32-bit floats. With --scripts, the scripts are all that is written.
//
// The exit status is zero only if everything passed.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using Pit.Audio;
using Pit.Sim;

namespace Pit.Tools
{
    public static class Program
    {
        private static readonly int[] Rates = { 48000, 44100 };
        private static readonly int[] Blocks = { 256, 512, 1024 };
        /// <summary>What every take is left to chance by: the same each run, so that the files are.</summary>
        private const ulong Seed = 0x51ed270b0a7f39c5UL;

        // Where the listener is for every take, and which way they face: nothing lined up with an
        // axis, and looking a little downhill, so that the panner has some work to do.
        private static readonly Vec3 EarPos = new Vec3(40, 12, -25);
        private static readonly Vec3 EarFwd = Unit(new Vec3(0.5, -0.15, -0.85));
        private static readonly Vec3 EarRight = Unit(Cross(EarFwd, new Vec3(0, 1, 0)));
        private static readonly Vec3 EarUp = Cross(EarRight, EarFwd);

        private static int failures;

        private static Vec3 Cross(Vec3 a, Vec3 b)
        {
            return new Vec3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        }

        private static Vec3 Unit(Vec3 a)
        {
            double l = Math.Sqrt(a.X * a.X + a.Y * a.Y + a.Z * a.Z);
            return new Vec3(a.X / l, a.Y / l, a.Z / l);
        }

        /// <summary>A place in the world, given as the listener would: so far ahead, to the right and above.</summary>
        private static Vec3 At(double ahead, double right, double up)
        {
            return new Vec3(
                EarPos.X + ahead * EarFwd.X + right * EarRight.X + up * EarUp.X,
                EarPos.Y + ahead * EarFwd.Y + right * EarRight.Y + up * EarUp.Y,
                EarPos.Z + ahead * EarFwd.Z + right * EarRight.Z + up * EarUp.Z);
        }

        /// <summary>When a voice's source stops, by the Synth's rule: 1.6 times its length and a little, after its delay.</summary>
        private static double Ends(double delay, double dur)
        {
            return delay + dur * 1.6 + 0.02;
        }

        private static string F(string format, params object[] args)
        {
            return string.Format(CultureInfo.InvariantCulture, format, args);
        }

        private static void Check(bool ok, string what)
        {
            if (!ok) failures++;
            Console.WriteLine((ok ? "  ok    " : "  FAIL  ") + what);
        }

        // --- A take: one scene played through from a fresh start ---

        private sealed class Take
        {
            public readonly Sfx Sfx;
            public readonly int Rate;
            /// <summary>Every call made and every block asked for, in order: enough to do it all again elsewhere.</summary>
            public readonly StringBuilder Script = new StringBuilder();
            /// <summary>What came out, the two ears side by side.</summary>
            public float[] Data = new float[1 << 16];
            public int Frames;
            /// <summary>The frame the scene itself starts at: the block before it is only there to settle the sample rate.</summary>
            public int Origin;
            /// <summary>When the last voice asked for should stop, in seconds from the origin; less than zero if that is not known.</summary>
            public double ExpectedEnd = -1;
            /// <summary>For a scene to keep its place in.</summary>
            public int Stage;
            private int block;
            private readonly float[][] buffers;

            public Take(int rate, int[] blocks)
            {
                Rate = rate;
                // (Made as the game makes it, knowing nothing of the rate: the first block says.)
                Sfx = new Sfx(seed: Seed);
                Sfx.Start();
                buffers = new float[blocks.Length][];
                for (int i = 0; i < blocks.Length; i++) buffers[i] = new float[blocks[i] * 2];
                Script.Append("synth ").Append(rate.ToString(CultureInfo.InvariantCulture)).Append(' ')
                    .Append(Seed.ToString(CultureInfo.InvariantCulture)).Append('\n');
            }

            /// <summary>Seconds into the scene.</summary>
            public double Now
            {
                get { return (double)(Frames - Origin) / Rate; }
            }

            /// <summary>Note that something just asked for runs for this long from now.</summary>
            public void Expect(double nominal)
            {
                double end = Now + nominal + (double)(int)(0.006 * Rate) / Rate;
                if (end > ExpectedEnd) ExpectedEnd = end;
            }

            private Take Op(string name)
            {
                Script.Append(name);
                return this;
            }

            private Take Arg(double v)
            {
                Script.Append(' ').Append(BitConverter.DoubleToInt64Bits(v).ToString("x16", CultureInfo.InvariantCulture));
                return this;
            }

            private Take Arg(int v)
            {
                Script.Append(' ').Append(v.ToString(CultureInfo.InvariantCulture));
                return this;
            }

            private Take Arg(Vec3 v)
            {
                return Arg(v.X).Arg(v.Y).Arg(v.Z);
            }

            private void Done()
            {
                Script.Append('\n');
            }

            public void Render()
            {
                float[] buf = buffers[block % buffers.Length];
                block++;
                int n = buf.Length / 2;
                // (Anything left in the buffer from last time must not survive.)
                for (int i = 0; i < buf.Length; i++) buf[i] = 0.5f;
                Sfx.Render(buf, 2, Rate);
                if ((Frames + n) * 2 > Data.Length) Array.Resize(ref Data, Data.Length * 2);
                Array.Copy(buf, 0, Data, Frames * 2, n * 2);
                Frames += n;
                Op("render").Arg(n).Done();
            }

            public void Listener(Vec3 pos, Vec3 fwd)
            {
                Sfx.SetListener(pos, fwd);
                Op("listener").Arg(pos).Arg(fwd).Done();
            }

            public void Ambience(double speed, bool skiing, bool boosting)
            {
                Sfx.SetAmbience(speed, skiing, boosting);
                Op("ambience").Arg(speed).Arg(skiing ? 1 : 0).Arg(boosting ? 1 : 0).Done();
            }

            public void Volume(double v)
            {
                Sfx.SetVolume(v);
                Op("volume").Arg(v).Done();
            }

            public void Fire(int weapon)
            {
                Sfx.Fire(weapon);
                Op("fire").Arg(weapon).Done();
            }

            public void Fire(int weapon, Vec3 at)
            {
                Sfx.Fire(weapon, at);
                Op("fireat").Arg(weapon).Arg(at).Done();
            }

            public void Impact(int weapon, Vec3 at)
            {
                Sfx.Impact(weapon, at);
                Op("impact").Arg(weapon).Arg(at).Done();
            }

            public void Hit(double damage)
            {
                Sfx.Hit(damage);
                Op("hit").Arg(damage).Done();
            }

            public void Kill()
            {
                Sfx.Kill();
                Op("kill").Done();
            }

            public void TargetPop(Vec3 at)
            {
                Sfx.TargetPop(at);
                Op("targetpop").Arg(at).Done();
            }

            public void Pain()
            {
                Sfx.Pain();
                Op("pain").Done();
            }

            public void Land(double speed)
            {
                Sfx.Land(speed);
                Op("land").Arg(speed).Done();
            }

            public void Rush()
            {
                Sfx.Rush();
                Op("rush").Done();
            }

            public void Respawn()
            {
                Sfx.Respawn();
                Op("respawn").Done();
            }

            public void Collapse()
            {
                Sfx.Collapse();
                Op("collapse").Done();
            }

            public void Life()
            {
                Sfx.Life();
                Op("life").Done();
            }

            public void Squad()
            {
                Sfx.Squad();
                Op("squad").Done();
            }

            public void Down()
            {
                Sfx.Down();
                Op("down").Done();
            }

            public void Victory()
            {
                Sfx.Victory();
                Op("victory").Done();
            }
        }

        // --- The scenes ---

        /// <summary>What to do before each block of a take is rendered; `block` counts from zero.</summary>
        private delegate void Play(Take t, int block);

        private sealed class Scene
        {
            public string Name;
            /// <summary>How long to go on rendering for.</summary>
            public double Seconds;
            public Play Play;
            /// <summary>For one sound out in the world: where it is, as `At` takes it.</summary>
            public bool Placed;
            public double Ahead, Right, Up;
            /// <summary>Nothing in it has a place: both ears should get exactly the same.</summary>
            public bool Middle;
            /// <summary>The sizes of block to render it in, by turns, if not the usual ones.</summary>
            public int[] Blocks;
            /// <summary>For the ones with no single moment they should end at: the earliest and the latest that will do.</summary>
            public double EndsFrom = -1, EndsBy = -1;
        }

        /// <summary>A sound made once, at the start.</summary>
        private static Scene Once(string name, double nominal, Action<Take> call)
        {
            var s = new Scene();
            s.Name = name;
            s.Seconds = nominal + 0.5;
            s.Middle = true;
            s.Play = (t, block) =>
            {
                if (block != 0) return;
                call(t);
                t.Expect(nominal);
            };
            return s;
        }

        /// <summary>A sound made once, at the start, somewhere out in the world.</summary>
        private static Scene World(string name, double nominal, double ahead, double right, double up, Action<Take, Vec3> call)
        {
            Vec3 at = At(ahead, right, up);
            Scene s = Once(name, nominal, t => call(t, at));
            s.Placed = true;
            s.Middle = false;
            s.Ahead = ahead;
            s.Right = right;
            s.Up = up;
            return s;
        }

        private static List<Scene> Scenes()
        {
            var s = new List<Scene>();

            // Each of the game's calls, as heard in your own head. (The length given is that of the
            // longest voice in it: see the bottom of Synth.cs.)
            s.Add(Once("fire_blast", Ends(0, 0.46), t => t.Fire(Consts.WRocket)));
            s.Add(Once("fire_pulse", Ends(0, 0.09), t => t.Fire(Consts.WOrb)));
            s.Add(Once("hit_10", Ends(0, 0.1), t => t.Hit(10)));
            s.Add(Once("hit_30", Ends(0, 0.1), t => t.Hit(30)));
            s.Add(Once("hit_50", Ends(0, 0.1), t => t.Hit(50)));
            s.Add(Once("hit_80", Ends(0, 0.1), t => t.Hit(80)));
            s.Add(Once("kill", Ends(0.11, 0.24), t => t.Kill()));
            s.Add(Once("pain", Ends(0, 0.14), t => t.Pain()));
            s.Add(Once("land_soft", Ends(0, 0.11), t => t.Land(4)));
            s.Add(Once("land_hard", Ends(0, 0.11), t => t.Land(20)));
            s.Add(Once("rush", Ends(0, 0.28), t => t.Rush()));
            s.Add(Once("respawn", Ends(0, 0.3), t => t.Respawn()));
            s.Add(Once("collapse", Ends(0, 2.6), t => t.Collapse()));
            s.Add(Once("life", Ends(0.26, 0.22), t => t.Life()));
            s.Add(Once("squad", Ends(0.24, 0.7), t => t.Squad()));
            s.Add(Once("down", Ends(0, 0.8), t => t.Down()));
            s.Add(Once("victory", Ends(0.42, 0.9), t => t.Victory()));

            // The ones that have a place, at a few places round the listener.
            s.Add(World("fire_blast_right", Ends(0, 0.46), 20, 20, 0, (t, at) => t.Fire(Consts.WRocket, at)));
            s.Add(World("fire_blast_left_far", Ends(0, 0.46), 60, -100, 5, (t, at) => t.Fire(Consts.WRocket, at)));
            s.Add(World("fire_pulse_right", Ends(0, 0.09), 10, 20, 0, (t, at) => t.Fire(Consts.WOrb, at)));
            s.Add(World("fire_pulse_behind", Ends(0, 0.09), -40, 0, 10, (t, at) => t.Fire(Consts.WOrb, at)));
            s.Add(World("impact_blast_ahead", Ends(0, 1.2), 15, 0, 0, (t, at) => t.Impact(Consts.WRocket, at)));
            s.Add(World("impact_blast_left", Ends(0, 1.2), 20, -60, 0, (t, at) => t.Impact(Consts.WRocket, at)));
            s.Add(World("impact_pulse_right", Ends(0, 0.1), 3, 8, 0, (t, at) => t.Impact(Consts.WOrb, at)));
            s.Add(World("impact_pulse_left", Ends(0, 0.1), -20, -25, 2, (t, at) => t.Impact(Consts.WOrb, at)));
            s.Add(World("targetpop_ahead", Ends(0, 0.22), 20, 0, -1, (t, at) => t.TargetPop(at)));
            s.Add(World("targetpop_right", Ends(0, 0.22), 15, 50, 3, (t, at) => t.TargetPop(at)));

            // Six seconds of gliding, a silence, and half a second more.
            var glide = new Scene();
            glide.Name = "ambience_sweep";
            glide.Seconds = 10;
            glide.Play = Glide;
            glide.Middle = true;
            // (The last of it is told to fade at 7.5 s, and the hum takes a second and a bit to.)
            glide.EndsFrom = 8.5;
            glide.EndsBy = 9.2;
            s.Add(glide);

            // Sounds out in the world as the listener goes past them, turning.
            var flyby = new Scene();
            flyby.Name = "flyby";
            flyby.Seconds = Ends(0, 1.2) + 0.5;
            flyby.Play = Flyby;
            s.Add(flyby);

            // More out in the world at once than is allowed.
            var crowd = new Scene();
            crowd.Name = "crowd";
            crowd.Seconds = 1.8;
            crowd.Play = Crowd;
            s.Add(crowd);

            // More voices at once than there are, and more in one block than can be handed over.
            var flood = new Scene();
            flood.Name = "flood";
            flood.Seconds = 1.4;
            flood.Play = Flood;
            flood.Middle = true;
            s.Add(flood);

            // Blocks so long that a voice starts and finishes inside one.
            var slow = new Scene();
            slow.Name = "long_blocks";
            slow.Seconds = 1.0;
            slow.Blocks = new[] { 4096 };
            slow.Play = (t, block) =>
            {
                if (block != 0 && block != 3) return;
                t.Fire(Consts.WOrb);
                t.Impact(Consts.WOrb, At(4, -3, 0));
                t.Expect(Ends(0, 0.1));
            };
            s.Add(slow);

            // And everything loud together, for the compressor.
            Scene pileup = Once("pileup", Ends(0, 2.6), t =>
            {
                t.Fire(Consts.WRocket);
                t.Impact(Consts.WRocket, At(6, 3, 0));
                t.Collapse();
                t.Victory();
                t.Squad();
                t.Down();
                t.Kill();
            });
            pileup.Middle = false;
            s.Add(pileup);
            return s;
        }

        /// <summary>
        /// Standing, then skiing faster and faster with the booster coming in, slowing with it off,
        /// boosting again at a steady pace, and then stopping. Then, after a silence (through which
        /// the hum's pitch goes on gliding unheard), off again for a moment.
        /// </summary>
        private static void Glide(Take t, int block)
        {
            double s = t.Now;
            if (s < 0.5) t.Ambience(0, false, false);
            else if (s < 2.5) t.Ambience((s - 0.5) * 45, true, s >= 1.5);
            else if (s < 3.5) t.Ambience(90 - (s - 2.5) * 60, false, false);
            else if (s < 4.5) t.Ambience(30, true, true);
            else if (s < 5.5) t.Ambience(0.5, true, false);
            else if (s < 7.0) t.Ambience(0, false, false);
            else if (s < 7.5) t.Ambience(40, true, false);
            else t.Ambience(0, false, false);
        }

        /// <summary>
        /// A blast going off to the left and another being fired to the right, while the listener
        /// flies on past them, turning all the while, looks straight up for a moment (where there is
        /// no left or right), and has the volume turned down and up again.
        /// </summary>
        private static void Flyby(Take t, int block)
        {
            if (block == 0)
            {
                t.Impact(Consts.WRocket, At(30, -20, 0));
                t.Fire(Consts.WRocket, At(10, 40, 5));
                t.Expect(Ends(0, 1.2));
            }
            double turn = 0.03 * block;
            var pos = new Vec3(EarPos.X + 0.5 * block * EarFwd.X, EarPos.Y + 0.02 * block, EarPos.Z + 0.5 * block * EarFwd.Z);
            var fwd = new Vec3(
                EarFwd.X * Math.Cos(turn) - EarFwd.Z * Math.Sin(turn), EarFwd.Y, EarFwd.X * Math.Sin(turn) + EarFwd.Z * Math.Cos(turn));
            if (block >= 40 && block < 45) fwd = new Vec3(0, 1, 0);
            t.Listener(pos, fwd);
            if (block == 20) t.Volume(0.3);
            if (block == 60) t.Volume(1);
        }

        /// <summary>
        /// Ninety voices, then ninety more on top of them (there is room for 128: the ones nearest
        /// their end give way), then a hundred and fifty in a single block (128 can be handed over
        /// at once: the rest are never heard).
        /// </summary>
        private static void Flood(Take t, int block)
        {
            if (block == 0 || block == 1)
            {
                for (int i = 0; i < 30; i++) t.Fire(Consts.WOrb);
                t.Expect(Ends(0, 0.09));
            }
            else if (block == 2)
            {
                for (int i = 0; i < 50; i++) t.Fire(Consts.WRocket);
                t.Expect(Ends(0, 0.46));
            }
        }

        /// <summary>
        /// Repeaters all round, further and further off, all at once. Only so many are let in (18,
        /// and ten more if they are close), so the blasts that come after them, which would ring
        /// for two seconds, must not be heard at all. Then, as those have their time (a third of a
        /// second each, for the count), more in their places, wave after wave.
        /// </summary>
        private static void Crowd(Take t, int block)
        {
            if (block == 0)
            {
                for (int i = 0; i < 40; i++)
                {
                    double far = 10 + 9 * i;
                    t.Fire(Consts.WOrb, At(far * Math.Cos(0.7 * i), far * Math.Sin(0.7 * i), 0));
                }
                for (int i = 0; i < 12; i++) t.Fire(Consts.WOrb, At(20, 4 * i - 22, 1));
                for (int i = 0; i < 6; i++) t.Impact(Consts.WRocket, At(8, i - 3, 0));
                t.Expect(Ends(0, 0.09));
            }
            else if (t.Stage == 0 && t.Now >= 0.4)
            {
                t.Stage = 1;
                for (int i = 0; i < 10; i++) t.Fire(Consts.WOrb, At(30 - 5 * i, 12 * i - 50, 2));
                t.Impact(Consts.WOrb, At(5, 2, 0));
                t.Expect(Ends(0, 0.1));
            }
            else if (t.Stage == 1 && t.Now >= 0.6)
            {
                t.Stage = 2;
                for (int i = 0; i < 20; i++) t.Fire(Consts.WOrb, At(15 + i, 3 * i - 30, 0));
                t.Expect(Ends(0, 0.09));
            }
            else if (t.Stage == 2 && t.Now >= 0.8)
            {
                t.Stage = 3;
                for (int i = 0; i < 14; i++) t.Fire(Consts.WOrb, At(-10 - i, 25 - 4 * i, 1));
                t.Expect(Ends(0, 0.09));
            }
            else if (t.Stage == 3 && t.Now >= 1.0)
            {
                t.Stage = 4;
                for (int i = 0; i < 5; i++) t.Impact(Consts.WOrb, At(6 + i, 2 * i - 4, 0));
                t.Expect(Ends(0, 0.1));
            }
        }

        private static Take Run(Scene scene, int rate)
        {
            var t = new Take(rate, scene.Blocks ?? Blocks);
            t.Listener(EarPos, EarFwd);
            t.Render();
            t.Origin = t.Frames;
            int block = 0;
            while (t.Now < scene.Seconds)
            {
                scene.Play(t, block);
                t.Render();
                block++;
            }
            return t;
        }

        // --- Measuring ---

        private struct Stats
        {
            /// <summary>Frames up to and including the last that is not exactly silent.</summary>
            public int Length;
            public double Peak;
            public double Rms, RmsL, RmsR;
            public bool NotNumbers;
            public bool Clipped;
        }

        /// <summary>Look over `frames` frames of stereo starting at frame `first`.</summary>
        private static Stats Measure(float[] data, int first, int frames)
        {
            var s = new Stats();
            for (int i = frames - 1; i >= 0; i--)
            {
                if (data[(first + i) * 2] != 0f || data[(first + i) * 2 + 1] != 0f)
                {
                    s.Length = i + 1;
                    break;
                }
            }
            double sl = 0, sr = 0;
            for (int i = 0; i < frames; i++)
            {
                float l = data[(first + i) * 2], r = data[(first + i) * 2 + 1];
                if (float.IsNaN(l) || float.IsInfinity(l) || float.IsNaN(r) || float.IsInfinity(r))
                {
                    s.NotNumbers = true;
                    continue;
                }
                double a = Math.Max(Math.Abs(l), Math.Abs(r));
                if (a > s.Peak) s.Peak = a;
                if (a > 1) s.Clipped = true;
                sl += (double)l * l;
                sr += (double)r * r;
            }
            int n = Math.Max(1, s.Length);
            s.RmsL = Math.Sqrt(sl / n);
            s.RmsR = Math.Sqrt(sr / n);
            s.Rms = Math.Sqrt((sl + sr) / (2.0 * n));
            return s;
        }

        /// <summary>
        /// How much louder the left ear should be than the right for a sound at this place: the Web
        /// Audio API's 'equalpower' panner, from its specification. The sound's direction is flattened
        /// into the listener's own horizontal, the angle round from straight ahead (or straight
        /// behind) is taken as a position between the ears, and the two get its cosine and its sine.
        /// </summary>
        private static double Balance(double ahead, double right)
        {
            double flat = Math.Sqrt(ahead * ahead + right * right);
            double azimuth = flat > 0 ? Math.Atan2(right, Math.Abs(ahead)) : 0;
            double x = (azimuth + Math.PI / 2) / Math.PI;
            return Math.Cos(x * Math.PI / 2) / Math.Sin(x * Math.PI / 2);
        }

        private static void WriteWav(string path, float[] data, int first, int frames, int rate)
        {
            using (var w = new BinaryWriter(File.Create(path)))
            {
                int bytes = frames * 4;
                w.Write(Encoding.ASCII.GetBytes("RIFF"));
                w.Write(36 + bytes);
                w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                w.Write(16);
                w.Write((short)1);
                w.Write((short)2);
                w.Write(rate);
                w.Write(rate * 4);
                w.Write((short)4);
                w.Write((short)16);
                w.Write(Encoding.ASCII.GetBytes("data"));
                w.Write(bytes);
                for (int i = first * 2; i < (first + frames) * 2; i++)
                {
                    double x = data[i];
                    if (double.IsNaN(x)) x = 0;
                    if (x > 1) x = 1;
                    if (x < -1) x = -1;
                    w.Write((short)Math.Round(x * 32767.0));
                }
            }
        }

        /// <summary>The native version's samples for a take, if they are there: the two ears side by side.</summary>
        private static float[] ReadReference(string dir, string name)
        {
            string path = Path.Combine(dir, name + ".f32");
            if (!File.Exists(path)) return null;
            byte[] bytes = File.ReadAllBytes(path);
            var f = new float[bytes.Length / 4];
            Buffer.BlockCopy(bytes, 0, f, 0, f.Length * 4);
            return f;
        }

        // --- The table of sounds ---

        private static void Sounds(string outDir, string refDir, bool scriptsOnly)
        {
            string scriptDir = Path.Combine(outDir, "script");
            Directory.CreateDirectory(scriptDir);
            if (!scriptsOnly)
            {
                Console.WriteLine(F("{0,-22}{1,6}{2,9}{3,9}{4,8}{5,8}{6,9}{7,8}{8,8}  {9}",
                    "sound", "rate", "secs", "expect", "peak", "rms", "NaN/clip", "L/R", "expect", refDir != null ? "against native" : ""));
            }
            double worst = 0;
            int compared = 0;
            foreach (Scene scene in Scenes())
            {
                foreach (int rate in Rates)
                {
                    Take t = Run(scene, rate);
                    string name = scene.Name + "_" + rate.ToString(CultureInfo.InvariantCulture);
                    File.WriteAllText(Path.Combine(scriptDir, name + ".txt"), t.Script.ToString());
                    if (scriptsOnly) continue;

                    int frames = t.Frames - t.Origin;
                    Stats m = Measure(t.Data, t.Origin, frames);
                    double secs = (double)m.Length / rate;
                    int keep = Math.Min(frames, m.Length + rate / 20);
                    WriteWav(Path.Combine(outDir, name + ".wav"), t.Data, t.Origin, keep, rate);

                    var wrong = new List<string>();
                    if (m.NotNumbers) wrong.Add("NaN or infinity");
                    if (m.Clipped) wrong.Add("past full scale");
                    if (!(m.Peak > 0.005)) wrong.Add("nothing to hear");
                    if (Measure(t.Data, 0, t.Origin).Length != 0) wrong.Add("the block before the sound was not silent");
                    if (frames - m.Length < rate / 10) wrong.Add("still going when the take ended");
                    if (t.ExpectedEnd >= 0 && Math.Abs(secs - t.ExpectedEnd) > 0.0015) wrong.Add("wrong length");
                    if (scene.EndsBy >= 0 && (secs < scene.EndsFrom || secs > scene.EndsBy)) wrong.Add("wrong length");

                    string balance = "", balanceWanted = "";
                    if (scene.Placed)
                    {
                        double got = m.RmsL / m.RmsR;
                        double wanted = Balance(scene.Ahead, scene.Right);
                        balance = F("{0:F3}", got);
                        balanceWanted = F("{0:F3}", wanted);
                        // (Only the soft ceiling treats the ears differently, and only at the very loudest.)
                        if (Math.Abs(got / wanted - 1) > 0.03) wrong.Add("wrong balance");
                    }
                    else if (scene.Middle && m.RmsL != m.RmsR)
                    {
                        wrong.Add("not in the middle");
                    }

                    string against = "";
                    if (refDir != null)
                    {
                        float[] theirs = ReadReference(refDir, name);
                        if (theirs == null)
                        {
                            wrong.Add("no native samples to compare with");
                        }
                        else if (theirs.Length != t.Frames * 2)
                        {
                            wrong.Add("the native take is a different length");
                        }
                        else
                        {
                            double diff = 0;
                            int differing = 0;
                            for (int i = 0; i < theirs.Length; i++)
                            {
                                double d = Math.Abs((double)theirs[i] - t.Data[i]);
                                if (!(d <= diff)) diff = d;
                                if (theirs[i] != t.Data[i]) differing++;
                            }
                            compared++;
                            if (!(diff <= worst)) worst = diff;
                            against = differing == 0 ? "identical" : F("{0} of {1} samples differ, by at most {2:E1}", differing, theirs.Length, diff);
                            // (Bit for bit on one machine. Across machines the last digit of a sine may
                            // not agree, and this much is still far below hearing: 100 dB down.)
                            if (!(diff <= 1e-5)) wrong.Add("not the native version's samples");
                        }
                    }

                    failures += wrong.Count;
                    string verdict = wrong.Count == 0 ? against : "FAIL: " + string.Join("; ", wrong) + (against.Length > 0 ? " (" + against + ")" : "");
                    string bad = m.NotNumbers && m.Clipped ? "both" : m.NotNumbers ? "NaN" : m.Clipped ? "clip" : "none";
                    Console.WriteLine(F("{0,-22}{1,6}{2,9:F4}{3,9}{4,8:F4}{5,8:F4}{6,9}{7,8}{8,8}  {9}",
                        scene.Name, rate, secs, t.ExpectedEnd >= 0 ? F("{0:F4}", t.ExpectedEnd) : "", m.Peak, m.Rms, bad, balance, balanceWanted, verdict));
                }
            }
            if (refDir != null && !scriptsOnly)
            {
                Console.WriteLine();
                Check(compared > 0 && worst <= 1e-5, F("{0} takes set against the native version's samples: the most any sample differs by is {1:E1}", compared, worst));
            }
        }

        // --- Things a sound card would never tell you ---

        /// <summary>Render `frames` frames of stereo onto the end of `into`, `block` frames at a time.</summary>
        private static void Pull(Sfx sfx, List<float> into, int frames, int block, int rate)
        {
            var buf = new float[block * 2];
            for (int done = 0; done < frames; done += block)
            {
                sfx.Render(buf, 2, rate);
                into.AddRange(buf);
            }
        }

        private static bool Same(List<float> a, List<float> b, int count)
        {
            if (a.Count < count || b.Count < count) return false;
            for (int i = 0; i < count; i++)
            {
                if (BitConverter.SingleToInt32Bits(a[i]) != BitConverter.SingleToInt32Bits(b[i])) return false;
            }
            return true;
        }

        private static bool Silent(List<float> a, int from, int count)
        {
            for (int i = from; i < from + count; i++)
            {
                if (a[i] != 0f) return false;
            }
            return true;
        }

        private static double PeakOf(List<float> a)
        {
            double peak = 0;
            for (int i = 0; i < a.Count; i++)
            {
                double x = Math.Abs(a[i]);
                if (!(x <= peak)) peak = x;
            }
            return peak;
        }

        /// <summary>
        /// The lock the Synth inside an Sfx shares between its two threads. Nothing is meant to reach
        /// it, and nothing in the game can; this tool goes in by the back door so that it can hold
        /// the lock and see what each thread does then.
        /// </summary>
        private static object GateOf(Sfx sfx)
        {
            const BindingFlags inside = BindingFlags.Instance | BindingFlags.NonPublic;
            FieldInfo synth = typeof(Sfx).GetField("synth", inside);
            FieldInfo gate = typeof(Synth).GetField("gate", inside);
            return synth == null || gate == null ? null : gate.GetValue(synth.GetValue(sfx));
        }

        /// <summary>
        /// Take a lock on another thread and keep it until `release` is set (or for three seconds,
        /// so that a Render that does wait for it shows up as slow rather than as never coming back).
        /// </summary>
        private static Thread Hold(object gate, ManualResetEventSlim release)
        {
            var held = new ManualResetEventSlim(false);
            var holder = new Thread(() =>
            {
                lock (gate)
                {
                    held.Set();
                    release.Wait(3000);
                }
            });
            holder.IsBackground = true;
            holder.Start();
            held.Wait();
            return holder;
        }

        /// <summary>A started Sfx with the usual listener, one block in: where every sound of the game begins.</summary>
        private static Sfx Begin(int rate, List<float> into = null)
        {
            var sfx = new Sfx(seed: Seed);
            sfx.Start();
            sfx.SetListener(EarPos, EarFwd);
            Pull(sfx, into ?? new List<float>(), 256, 256, rate);
            return sfx;
        }

        private static void Behaviour()
        {
            Console.WriteLine();
            Console.WriteLine("Behaviour");

            // Before Start(), nothing.
            {
                var sfx = new Sfx(seed: Seed);
                var heard = new List<float>();
                sfx.Kill();
                sfx.SetAmbience(60, true, true);
                Pull(sfx, heard, 4096, 512, 48000);
                sfx.Resume();
                sfx.Victory();
                Pull(sfx, heard, 4096, 512, 48000);
                Check(Silent(heard, 0, heard.Count), "silent until Start(), and Resume() before it does nothing");
                sfx.Start();
                sfx.Kill();
                heard.Clear();
                Pull(sfx, heard, 4096, 512, 48000);
                Check(PeakOf(heard) > 0.05, "sounds once started");
            }

            // The same samples whatever size of piece they are asked for in.
            foreach (int rate in Rates)
            {
                var small = new List<float>();
                var big = new List<float>();
                int frames = 3 * 4096 + 123;
                for (int pass = 0; pass < 2; pass++)
                {
                    List<float> into = pass == 0 ? small : big;
                    Sfx sfx = Begin(rate);
                    sfx.SetAmbience(55, true, true);
                    sfx.Impact(Consts.WRocket, At(20, -60, 0));
                    sfx.Fire(Consts.WOrb);
                    sfx.Hit(50);
                    if (pass == 0)
                    {
                        for (int done = 0, i = 0; done < frames; i++)
                        {
                            int n = Math.Min(frames - done, Blocks[i % Blocks.Length]);
                            Pull(sfx, into, n, n, rate);
                            done += n;
                        }
                    }
                    else
                    {
                        // (More than the Synth works out at one go, so this is the pieces it cuts for itself.)
                        Pull(sfx, into, frames, frames, rate);
                    }
                }
                Check(small.Count == frames * 2 && Same(small, big, frames * 2) && PeakOf(big) > 0.05,
                    F("{0} Hz: one block of {1} frames is the same samples as blocks of 256, 512 and 1024", rate, frames));
            }

            // One channel is the two ears averaged; of six, the first two are the ears and the rest silent.
            {
                var two = new List<float>();
                Sfx a = Begin(48000);
                a.Impact(Consts.WRocket, At(20, -60, 0));
                Pull(a, two, 8192, 512, 48000);

                Sfx b = Begin(48000);
                b.Impact(Consts.WRocket, At(20, -60, 0));
                var one = new float[512];
                bool mono = true;
                for (int block = 0; block < 16; block++)
                {
                    b.Render(one, 1, 48000);
                    for (int i = 0; i < 512; i++)
                    {
                        float want = (two[(block * 512 + i) * 2] + two[(block * 512 + i) * 2 + 1]) * 0.5f;
                        if (one[i] != want) mono = false;
                    }
                }
                Check(mono, "one channel gets the two ears averaged");

                Sfx c = Begin(48000);
                c.Impact(Consts.WRocket, At(20, -60, 0));
                var six = new float[512 * 6];
                bool surround = true;
                for (int block = 0; block < 16; block++)
                {
                    for (int i = 0; i < six.Length; i++) six[i] = 0.5f;
                    c.Render(six, 6, 48000);
                    for (int i = 0; i < 512; i++)
                    {
                        if (six[i * 6] != two[(block * 512 + i) * 2] || six[i * 6 + 1] != two[(block * 512 + i) * 2 + 1]) surround = false;
                        for (int ch = 2; ch < 6; ch++)
                        {
                            if (six[i * 6 + ch] != 0f) surround = false;
                        }
                    }
                }
                Check(surround, "six channels get an ear in each of the first two and silence in the rest");
            }

            // Suspended, the clock stops; resumed, it carries on from the very sample.
            {
                var whole = new List<float>();
                Sfx a = Begin(48000);
                a.Victory();
                Pull(a, whole, 96000, 512, 48000);

                var before = new List<float>();
                var during = new List<float>();
                var after = new List<float>();
                Sfx b = Begin(48000);
                b.Victory();
                Pull(b, before, 20 * 512, 512, 48000);
                b.Suspend();
                b.Kill();
                b.SetAmbience(60, true, true);
                Pull(b, during, 30 * 512, 512, 48000);
                b.Resume();
                Pull(b, after, 96000, 512, 48000);
                before.AddRange(after);
                Check(Silent(during, 0, during.Count), "silent while suspended");
                Check(Same(whole, before, whole.Count) && PeakOf(whole) > 0.05,
                    "resumed, a sound carries on from the very sample it stopped at, and what was asked for meanwhile is not heard");
            }

            // A change of sample rate under a sound: silence, and then everything as if new.
            {
                var fresh = new List<float>();
                Sfx a = Begin(44100, fresh);
                a.Victory();
                Pull(a, fresh, 88200, 512, 44100);

                var first = new List<float>();
                var changed = new List<float>();
                Sfx b = Begin(48000);
                b.Victory();
                b.SetAmbience(60, true, true);
                Pull(b, first, 14400, 480, 48000);
                Pull(b, changed, 256, 256, 44100);
                b.Victory();
                Pull(b, changed, 88200, 512, 44100);
                Check(PeakOf(first) > 0.05 && Silent(changed, 0, 512), "a change of sample rate cuts off what was playing");
                Check(Same(fresh, changed, fresh.Count), "and from then on it is as if it had always been at the new rate");

                // Told the rate when it is made, rather than finding out: the same again.
                var told = new List<float>();
                var c = new Sfx(44100, Seed);
                c.Start();
                c.SetListener(EarPos, EarFwd);
                Pull(c, told, 256, 256, 44100);
                c.Victory();
                Pull(c, told, 88200, 512, 44100);
                Check(Same(fresh, told, fresh.Count), "an Sfx made at 44.1 kHz and one that found out at its first block are the same");

                // And a rate that will not stay still.
                var mad = new List<float>();
                Sfx d = Begin(48000);
                int[] rates = { 48000, 44100, 96000, 22050, 0, -5, 8000, 192000, 44100, 44100, 48000, 48000, 48000 };
                for (int i = 0; i < 400; i++)
                {
                    d.Fire(Consts.WRocket);
                    d.Impact(Consts.WOrb, At(5, 3, 0));
                    d.SetAmbience(70, true, true);
                    Pull(d, mad, 512, 512, rates[i % rates.Length]);
                }
                Stats m = Measure(mad.ToArray(), 0, mad.Count / 2);
                Check(!m.NotNumbers && !m.Clipped && m.Peak > 0.05, "a sample rate that changes every block does no harm");
            }

            // The lock in the game's hands: Render does not wait for it. What had been handed over
            // starts when the lock is next free, and is otherwise just as it would have been.
            {
                var usual = new List<float>();
                Sfx a = Begin(48000);
                a.Kill();
                Pull(a, usual, 48000, 512, 48000);

                var during = new List<float>();
                var late = new List<float>();
                Sfx b = Begin(48000);
                object gate = GateOf(b);
                if (gate == null)
                {
                    Check(false, "the Synth's lock is where this tool looks for it");
                }
                else
                {
                    b.Kill();
                    var release = new ManualResetEventSlim(false);
                    Thread holder = Hold(gate, release);
                    var clock = Stopwatch.StartNew();
                    Pull(b, during, 3 * 512, 512, 48000);
                    double waited = clock.Elapsed.TotalSeconds;
                    release.Set();
                    holder.Join();
                    Pull(b, late, 48000, 512, 48000);
                    Check(waited < 1 && Silent(during, 0, during.Count),
                        F("Render does not wait for a lock that is taken (three blocks in {0:F0} microseconds), and plays on without what is behind it", waited * 1e6));
                    Check(Same(usual, late, usual.Count) && PeakOf(late) > 0.05, "what was handed over starts once the lock is free, exactly as it would have");

                    // Nor can the sample rate change without it: silence until it can.
                    during.Clear();
                    late.Clear();
                    release = new ManualResetEventSlim(false);
                    holder = Hold(gate, release);
                    clock.Restart();
                    Pull(b, during, 3 * 512, 512, 44100);
                    waited = clock.Elapsed.TotalSeconds;
                    release.Set();
                    holder.Join();
                    Pull(b, late, 256, 256, 44100);
                    b.Kill();
                    Pull(b, late, 48000, 512, 44100);
                    var fresh = new List<float>();
                    Sfx c = Begin(44100, fresh);
                    c.Kill();
                    Pull(c, fresh, 48000, 512, 44100);
                    Check(waited < 1 && Silent(during, 0, during.Count) && Same(fresh, late, fresh.Count),
                        "a change of sample rate while the lock is taken is silence until it is free, and then the change");
                }
            }

            // Volume: eased to, and all the way to nothing.
            {
                var heard = new List<float>();
                Sfx a = Begin(48000);
                a.SetVolume(0);
                a.Victory();
                Pull(a, heard, 48000, 512, 48000);
                heard.Clear();
                a.Victory();
                Pull(a, heard, 48000, 512, 48000);
                Check(Silent(heard, 0, heard.Count), "volume 0 is silence");
                a.SetVolume(5);
                a.SetVolume(double.NaN);
                heard.Clear();
                for (int i = 0; i < 8; i++)
                {
                    a.Fire(Consts.WRocket);
                    a.Impact(Consts.WRocket, At(4, 0, 0));
                }
                Pull(a, heard, 48000, 512, 48000);
                double peak = PeakOf(heard);
                Check(peak > 0.5 && peak <= 1, F("volume past 1 is 1, and eight blasts at once still peak at {0:F4}", peak));
            }

            // Nonsense from the game does nothing; nonsense from the audio system does nothing.
            {
                bool threw = false;
                var heard = new List<float>();
                try
                {
                    Sfx a = Begin(48000);
                    var nowhere = new Vec3(double.NaN, 0, 0);
                    var far = new Vec3(1e6, 0, 0);
                    a.SetListener(null, null);
                    a.SetListener(nowhere, EarFwd);
                    a.SetListener(EarPos, new Vec3(0, 0, 0));
                    a.SetListener(EarPos, EarFwd);
                    a.Fire(Consts.WRocket, nowhere);
                    a.Fire(Consts.WRocket, far);
                    a.Fire(99);
                    a.Fire(-1, At(1, 1, 1));
                    a.Impact(Consts.WRocket, null);
                    a.Impact(Consts.WOrb, nowhere);
                    a.Impact(7, At(1, 1, 1));
                    a.TargetPop(null);
                    a.TargetPop(far);
                    a.Land(double.NaN);
                    a.Land(-3);
                    a.Land(1);
                    a.SetAmbience(double.NaN, true, false);
                    a.SetAmbience(0, false, false);
                    a.Render(null, 2, 48000);
                    a.Render(new float[64], 0, 48000);
                    a.Render(new float[0], 2, 48000);
                    Pull(a, heard, 24000, 500, 48000);
                    Check(Silent(heard, 0, heard.Count), "sounds with no sense in them (no place, too far, no such weapon, too soft a landing) are not played");

                    // (A buffer that is not a whole number of frames, and a rate that is no rate.)
                    a.Kill();
                    var odd = new float[1025];
                    odd[1024] = 0.5f;
                    a.Render(odd, 2, 48000);
                    a.SetAmbience(double.PositiveInfinity, true, true);
                    a.Hit(double.NaN);
                    Pull(a, heard, 48000, 512, 48000);
                    Stats m = Measure(heard.ToArray(), 0, heard.Count / 2);
                    Check(odd[1024] == 0f && !m.NotNumbers && !m.Clipped && m.Peak > 0.05, "an odd-sized buffer is filled to the end, and an infinite speed is no speed");
                }
                catch (Exception e)
                {
                    threw = true;
                    Console.WriteLine(e);
                }
                Check(!threw, "nothing thrown, whatever is passed");
            }
        }

        // --- Allocation, and two threads at once ---

        /// <summary>Everything the game can ask for, once. (`at`, `pos` and `fwd` are the caller's to reuse.)</summary>
        private static void EveryCall(Sfx sfx, Vec3 at, Vec3 pos, Vec3 fwd, int i)
        {
            pos.Set(i % 7, 2, -(i % 5));
            fwd.Set(Math.Sin(i * 0.1), 0.1, -Math.Cos(i * 0.1));
            at.Set(pos.X + 10 + i % 40, 3, pos.Z - 15);
            sfx.Start();
            sfx.SetListener(pos, fwd);
            sfx.SetAmbience(i % 90, (i & 1) == 0, (i & 2) == 0);
            sfx.SetVolume(0.7);
            sfx.Fire(Consts.WRocket);
            sfx.Fire(Consts.WOrb);
            sfx.Fire(Consts.WRocket, at);
            sfx.Fire(Consts.WOrb, at);
            sfx.Impact(Consts.WRocket, at);
            sfx.Impact(Consts.WOrb, at);
            sfx.Hit(i % 100);
            sfx.Kill();
            sfx.TargetPop(at);
            sfx.Pain();
            sfx.Land(i % 20);
            sfx.Rush();
            sfx.Respawn();
            sfx.Collapse();
            sfx.Life();
            sfx.Squad();
            sfx.Down();
            sfx.Victory();
            if (i % 97 == 96)
            {
                sfx.Suspend();
                sfx.Resume();
            }
        }

        private static void Allocation()
        {
            Console.WriteLine();
            Console.WriteLine("Allocation");
            var sfx = new Sfx(seed: Seed);
            var at = new Vec3();
            var pos = new Vec3();
            var fwd = new Vec3();
            var buf = new float[1024];
            var mono = new float[512];
            var wide = new float[6 * 5000];
            // Once round first, so that whatever is only ever done once has been done.
            for (int i = 0; i < 100; i++)
            {
                EveryCall(sfx, at, pos, fwd, i);
                sfx.Render(buf, 2, 48000);
                sfx.Render(mono, 1, 44100);
                sfx.Render(wide, 6, 48000);
            }

            long calls = 0, renders = 0;
            const int rounds = 3000;
            for (int i = 0; i < rounds; i++)
            {
                long a = GC.GetAllocatedBytesForCurrentThread();
                EveryCall(sfx, at, pos, fwd, i);
                long b = GC.GetAllocatedBytesForCurrentThread();
                sfx.Render(buf, 2, 48000);
                if (i % 100 == 50) sfx.Render(mono, 1, 44100);
                if (i % 100 == 51) sfx.Render(wide, 6, 48000);
                long c = GC.GetAllocatedBytesForCurrentThread();
                calls += b - a;
                renders += c - b;
            }
            Check(calls == 0, F("{0} rounds of every call the game can make allocated {1} bytes", rounds, calls));
            Check(renders == 0, F("{0} calls of Render between them (some mono, some six channels, some a change of rate) allocated {1} bytes", rounds, renders));
        }

        /// <summary>The game, in a hurry: sounds of every kind from a thread of its own for as long as it is let.</summary>
        private sealed class Caller
        {
            public Sfx Sfx;
            /// <summary>Warmed up, and waiting to be told the lock is taken.</summary>
            public volatile bool Warm;
            /// <summary>The lock is taken: make a call, and so wait for it.</summary>
            public volatile bool Held;
            public volatile bool Ready;
            public volatile bool Stop;
            /// <summary>How many blocks the other thread has rendered: all this one knows of the time.</summary>
            public int Blocks;
            public long Calls;
            public long Allocated;
            public string Error;

            private ulong random = 0x9e3779b97f4a7c15UL;
            private readonly Vec3 at = new Vec3();
            private readonly Vec3 pos = new Vec3();
            private readonly Vec3 fwd = new Vec3(0, 0, -1);
            private readonly Vec3 nowhere = new Vec3(double.NaN, double.NaN, double.NaN);
            private double heading;
            private int odd;

            private double Next()
            {
                unchecked
                {
                    random ^= random << 13;
                    random ^= random >> 7;
                    random ^= random << 17;
                    return (double)(random >> 11) * (1.0 / 9007199254740992.0);
                }
            }

            public void Run()
            {
                try
                {
                    for (int i = 0; i < 100; i++) EveryCall(Sfx, at, pos, fwd, i);
                    for (int i = 0; i < 2000; i++) One();
                    // One call made while the other thread sits on the lock, before anything is
                    // counted. (The first time a thread has to sleep on a lock, the runtime this tool
                    // runs on makes itself a few small things to do it with, once for the lock and once
                    // for the thread: 120 and 192 bytes. A wait that short spinning gets through makes
                    // nothing, which is nearly all of them, so left to chance that happens in one run
                    // in a dozen. Done here on purpose, what is counted below is the calls alone.)
                    Warm = true;
                    while (!Held) Thread.SpinWait(20);
                    Sfx.Kill();
                    Calls = 0;
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    Ready = true;
                    int seen = -1;
                    while (!Stop)
                    {
                        // Round and round: flat out, then a busy fight, then a quiet one, then nothing
                        // at all for long enough that the Synth has nothing left to work out.
                        int block = Volatile.Read(ref Blocks);
                        int phase = block % 1600;
                        if (phase < 300)
                        {
                            One();
                            Thread.SpinWait((int)(Next() * 200));
                        }
                        else if (block != seen)
                        {
                            seen = block;
                            if (phase < 800)
                            {
                                One();
                                One();
                            }
                            else if (phase < 1100)
                            {
                                if (Next() < 0.17) One();
                            }
                            else
                            {
                                Sfx.SetAmbience(0, false, false);
                                Move();
                            }
                        }
                        else
                        {
                            Thread.SpinWait(20);
                        }
                    }
                    Allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                }
                catch (Exception e)
                {
                    Error = e.ToString();
                    Ready = true;
                }
            }

            private void Move()
            {
                heading += (Next() - 0.5) * 0.4;
                pos.Set(pos.X + (Next() - 0.5) * 8, 2 + Next() * 30, pos.Z + (Next() - 0.5) * 8);
                fwd.Set(Math.Sin(heading), Next() - 0.5, -Math.Cos(heading));
                Sfx.SetListener(pos, fwd);
            }

            private void One()
            {
                Calls++;
                // Somewhere within a few hundred metres: most in earshot, some not.
                at.Set(pos.X + (Next() - 0.5) * 500, pos.Y + (Next() - 0.5) * 60, pos.Z + (Next() - 0.5) * 500);
                if (Next() < 0.5) at.Set(pos.X + (Next() - 0.5) * 80, pos.Y, pos.Z + (Next() - 0.5) * 80);
                double r = Next();
                if (r < 0.30) Sfx.Fire(Consts.WOrb, at);
                else if (r < 0.38) Sfx.Fire(Consts.WRocket, at);
                else if (r < 0.46) Sfx.Fire(Next() < 0.5 ? Consts.WOrb : Consts.WRocket);
                else if (r < 0.56) Sfx.Impact(Next() < 0.6 ? Consts.WOrb : Consts.WRocket, at);
                else if (r < 0.62) Sfx.Hit(Next() * 100);
                else if (r < 0.65) Sfx.Kill();
                else if (r < 0.69) Sfx.TargetPop(at);
                else if (r < 0.72) Sfx.Pain();
                else if (r < 0.75) Sfx.Land(Next() * 30);
                else if (r < 0.77) Sfx.Rush();
                else if (r < 0.78) Sfx.Respawn();
                else if (r < 0.785) Sfx.Collapse();
                else if (r < 0.80) Sfx.Life();
                else if (r < 0.805) Sfx.Squad();
                else if (r < 0.815) Sfx.Down();
                else if (r < 0.82) Sfx.Victory();
                else if (r < 0.90) Move();
                else if (r < 0.97) Sfx.SetAmbience(Next() * 120, Next() < 0.5, Next() < 0.4);
                else if (r < 0.985) Sfx.SetVolume(0.6 + 0.4 * Next());
                else if (r < 0.997) Odd();
                else
                {
                    Sfx.Suspend();
                    Sfx.Fire(Consts.WOrb);
                    Sfx.Resume();
                }
            }

            /// <summary>The calls a game should never make, by turns.</summary>
            private void Odd()
            {
                switch (odd++ % 14)
                {
                    case 0: Sfx.Fire(Consts.WOrb, nowhere); break;
                    case 1: Sfx.SetVolume(double.NaN); break;
                    case 2: Sfx.SetVolume(7); break;
                    case 3: Sfx.SetAmbience(double.PositiveInfinity, true, true); break;
                    case 4: Sfx.SetAmbience(double.NaN, false, true); break;
                    case 5: Sfx.Land(double.NaN); break;
                    case 6: Sfx.Hit(double.NaN); break;
                    case 7: Sfx.Fire(99); break;
                    case 8: Sfx.Impact(-1, at); break;
                    case 9: Sfx.Impact(Consts.WOrb, null); break;
                    case 10: Sfx.TargetPop(null); break;
                    case 11: Sfx.SetListener(null, fwd); break;
                    case 12: Sfx.SetListener(pos, nowhere); break;
                    default:
                        // Looking straight up: there is no left or right.
                        fwd.Set(0, 1, 0);
                        Sfx.SetListener(pos, fwd);
                        break;
                }
            }
        }

        /// <summary>How long the worst case takes: every voice there is sounding, and the hum and the booster under them.</summary>
        private static void Speed()
        {
            Console.WriteLine();
            Console.WriteLine("Speed");
            var buf = new float[512 * 2];
            foreach (int rate in Rates)
            {
                Sfx sfx = Begin(rate);
                var clock = new Stopwatch();
                int blocks = 10 * rate / 512;
                for (int pass = 0; pass < 2; pass++)
                {
                    // (The first pass is only to have everything compiled.)
                    clock.Restart();
                    for (int i = 0; i < blocks; i++)
                    {
                        // Six blasts a block is eighteen voices, each of them good for dozens of blocks.
                        for (int k = 0; k < 6; k++) sfx.Fire(Consts.WRocket);
                        sfx.SetAmbience(60, true, true);
                        sfx.Render(buf, 2, rate);
                    }
                    clock.Stop();
                }
                double took = clock.Elapsed.TotalSeconds;
                double audio = (double)blocks * 512 / rate;
                Check(audio / took > 4, F("{0} Hz: {1:F1} s with all 128 voices sounding rendered in {2:F3} s: {3:F0} times faster than it plays, {4:F0} microseconds a block of 512",
                    rate, audio, took, audio / took, took / blocks * 1e6));
            }
        }

        private static void Stress()
        {
            Console.WriteLine();
            Console.WriteLine("Two threads");
            const double seconds = 60;
            var sfx = new Sfx(seed: Seed ^ 0xabcdefUL);
            sfx.Start();
            float[][] buffers = { new float[256 * 2], new float[512 * 2], new float[1024 * 2], new float[4099 * 2] };

            var caller = new Caller();
            caller.Sfx = sfx;
            var thread = new Thread(caller.Run);
            thread.IsBackground = true;
            thread.Start();
            // (Rendering while it warms up, at both rates, so that this thread has been everywhere too.)
            while (!caller.Warm && !caller.Ready)
            {
                sfx.Render(buffers[0], 2, 48000);
                sfx.Render(buffers[3], 2, 44100);
                sfx.Render(buffers[1], 2, 48000);
            }
            // Then sit on the lock until the other thread has gone to sleep waiting for it (see Caller.Run).
            object gate = GateOf(sfx);
            bool slept = false;
            if (gate != null && caller.Error == null)
            {
                lock (gate)
                {
                    caller.Held = true;
                    var limit = Stopwatch.StartNew();
                    while (limit.ElapsedMilliseconds < 2000 && (thread.ThreadState & System.Threading.ThreadState.WaitSleepJoin) == 0) Thread.Sleep(1);
                    slept = (thread.ThreadState & System.Threading.ThreadState.WaitSleepJoin) != 0;
                    Thread.Sleep(20);
                }
            }
            caller.Held = true;
            while (!caller.Ready) Thread.Yield();

            double rendered = 0;
            int blocks = 0, silentBlocks = 0;
            long notNumbers = 0;
            float peak = 0;
            double squares = 0;
            long samples = 0;
            var clock = Stopwatch.StartNew();
            long before = GC.GetAllocatedBytesForCurrentThread();
            while (rendered < seconds)
            {
                // Twenty seconds at each rate and back again; a long block now and then.
                int rate = rendered >= 20 && rendered < 40 ? 44100 : 48000;
                float[] buf = blocks % 50 == 49 ? buffers[3] : buffers[blocks % 3];
                sfx.Render(buf, 2, rate);
                float loudest = 0;
                for (int i = 0; i < buf.Length; i++)
                {
                    float x = buf[i];
                    if (float.IsNaN(x) || float.IsInfinity(x))
                    {
                        notNumbers++;
                        continue;
                    }
                    float a = Math.Abs(x);
                    if (a > loudest) loudest = a;
                    squares += (double)x * x;
                }
                if (loudest > peak) peak = loudest;
                if (loudest == 0) silentBlocks++;
                samples += buf.Length;
                rendered += (double)(buf.Length / 2) / rate;
                blocks++;
                Volatile.Write(ref caller.Blocks, blocks);
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            clock.Stop();
            caller.Stop = true;
            thread.Join();

            double took = clock.Elapsed.TotalSeconds;
            Console.WriteLine(F("  {0:F0} s of audio in {1} blocks, rendered in {2:F2} s ({3:F0} times faster than it plays) while {4} calls were made",
                rendered, blocks, took, rendered / took, caller.Calls));
            Console.WriteLine(F("  peak {0:F4}, rms {1:F4}, {2} blocks of pure silence", peak, Math.Sqrt(squares / Math.Max(1, samples)), silentBlocks));
            Check(slept, "the game's thread was made to sleep on the lock once before the count began");
            Check(caller.Error == null, "no exception on the game's thread" + (caller.Error != null ? ": " + caller.Error : ""));
            Check(caller.Calls >= 5000, F("several thousand calls made meanwhile ({0})", caller.Calls));
            Check(notNumbers == 0, F("no NaN or infinity ({0} samples)", notNumbers));
            Check(peak <= 1f && peak > 0.5f, F("loud, and never past full scale (peak {0:F6})", peak));
            Check(silentBlocks > 0 && silentBlocks < blocks / 2, "it went quiet when left alone, and not otherwise");
            Check(allocated == 0, F("Render allocated {0} bytes over {1} calls", allocated, blocks));
            Check(caller.Allocated == 0, F("the game's calls allocated {0} bytes over {1} calls", caller.Allocated, caller.Calls));
        }

        public static int Main(string[] args)
        {
            string outDir = null, refDir = null;
            bool scriptsOnly = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--ref" && i + 1 < args.Length) refDir = args[++i];
                else if (args[i] == "--scripts") scriptsOnly = true;
                else if (outDir == null && !args[i].StartsWith("--", StringComparison.Ordinal)) outDir = args[i];
                else outDir = "";
            }
            if (string.IsNullOrEmpty(outDir))
            {
                Console.Error.WriteLine("usage: AudioDump <out-dir> [--ref <dir>] [--scripts]");
                return 2;
            }
            Directory.CreateDirectory(outDir);

            Sounds(outDir, refDir, scriptsOnly);
            if (scriptsOnly) return 0;
            Behaviour();
            Allocation();
            Speed();
            Stress();

            Console.WriteLine();
            Console.WriteLine(failures == 0 ? "All passed." : F("{0} FAILED.", failures));
            return failures == 0 ? 0 : 1;
        }
    }
}
