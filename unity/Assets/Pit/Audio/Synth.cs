// The game's sound, made from nothing: there are no audio files. Each effect is a few oscillators
// and bursts of filtered noise with envelopes on them.
//
// The web version (src/audio/sfx.ts) builds every sound out of Web Audio nodes. This is the same
// arithmetic done by hand, so that a sound here is the sound there: oscillators with a pitch
// sweep, white noise through a swept two-pole filter, gains that rise in a straight line and die
// away exponentially, a panner for the ones out in the world, the three humming and rumbling
// layers of gliding, and a compressor over the lot. The numbers in the sounds themselves (at the
// bottom of this file) are the web version's, one for one.
//
// This is the native version's Synth.swift, line for line. Given the same seed, the same calls
// and the same blocks to fill, the two put out the same samples, to the last bit on one machine
// (unity/Tools/AudioDump/parity/check.sh sets them against each other).
//
// A Synth knows nothing of the audio hardware, nor of Unity: it fills a buffer of floats when
// asked, which is all `Sfx` asks of it, and all a test needs in order to render a sound without
// playing it.
//
// Two threads meet here. The game calls the sounds, the listener and the ambience from its own
// thread; the audio system calls `Render` from another, where nothing may wait or allocate. So
// every voice lives in a pool allocated once; the game only writes new voices into a small queue
// under a lock held for a few instructions, and `Render` only *tries* that lock: on the rare
// block it does not get it, the new voices simply start one block later. Nothing here allocates
// once it is built, on either thread: there is no garbage to collect, so no hitch from collecting it.

using System;
using System.Runtime.CompilerServices;
using System.Threading;
using Pit.Sim;

namespace Pit.Audio
{
    public sealed class Synth
    {
        private enum Wave : byte { Sine, Square, Sawtooth, Triangle }
        private enum Filter : byte { Lowpass, Highpass, Bandpass }

        // --- Limits ---

        /// <summary>Sounds out in the world further off than this are not played at all.</summary>
        private const double Earshot = 320.0;
        /// <summary>How many sounds out in the world may be going at once; past that, only ones this close are let in.</summary>
        private const int WorldSounds = 18;
        private const double WorldSoundsNear = 70.0;
        private const int WorldSoundsHard = 28;
        /// <summary>Roughly how long one of them lasts, for the count.</summary>
        private const double WorldSoundTime = 0.35;
        /// <summary>Sources keep running this many times their nominal duration so the decay finishes.</summary>
        private const double Tail = 1.6;

        /// <summary>Every voice there can be at once. A sound is two to five of them.</summary>
        private const int PoolSize = 128;
        /// <summary>
        /// Voices handed over by the game and not yet picked up by the audio thread. (Room for every
        /// sound out in the world that may start at once, each at its fullest, and then some.)
        /// </summary>
        private const int QueueSize = 128;
        /// <summary>The compressor looks this far ahead (frames; a power of two, more than 6 ms at any rate in use).</summary>
        private const int DelaySize = 4096;
        /// <summary>
        /// The most frames worked out at one go. Unity asks for 256 to 1024 as a rule; anything
        /// longer than this is simply done in pieces.
        /// </summary>
        private const int BlockSize = 4096;

        // Decibels per natural-log unit of level, and back.
        private const double DbPerLn = 8.685889638065035;
        private const double LnPerDb = 0.11512925464970229;

        // --- Pieces ---
        //
        // (All of these are structs: a voice is copied from the queue into the pool, never
        // allocated. A struct here starts as all zeroes, so the ones that start as anything else
        // have a function that says what.)

        /// <summary>
        /// A second-order filter with the Web Audio API's BiquadFilterNode coefficients. (Note that
        /// its low-pass and high-pass take their Q in decibels, and its band-pass does not.)
        /// </summary>
        private struct Biquad
        {
            public double B0, B1, B2, A1, A2;
            public double X1, X2, Y1, Y2;

            /// <summary>`resonance` is Q as a plain ratio (see `Resonance`).</summary>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Set(Filter kind, double frequency, double resonance, double sampleRate)
            {
                // Cutoff as a fraction of the highest frequency there is.
                double c = 2 * frequency / sampleRate;
                if (!(c > 0)) c = 0;
                else if (c > 1) c = 1;
                double p0 = 0.0, p1 = 0.0, p2 = 0.0, q1 = 0.0, q2 = 0.0;
                double w = Math.PI * c;
                switch (kind)
                {
                    case Filter.Lowpass:
                        if (c >= 1)
                        {
                            p0 = 1;
                        }
                        else if (c > 0)
                        {
                            double alpha = Math.Sin(w) / (2 * resonance);
                            double cosw = Math.Cos(w);
                            double inv = 1 / (1 + alpha);
                            double beta = (1 - cosw) * 0.5;
                            p0 = beta * inv;
                            p1 = 2 * beta * inv;
                            p2 = p0;
                            q1 = -2 * cosw * inv;
                            q2 = (1 - alpha) * inv;
                        }
                        break;
                    case Filter.Highpass:
                        if (c >= 1)
                        {
                            // Nothing gets through.
                        }
                        else if (c > 0)
                        {
                            double alpha = Math.Sin(w) / (2 * resonance);
                            double cosw = Math.Cos(w);
                            double inv = 1 / (1 + alpha);
                            double beta = (1 + cosw) * 0.5;
                            p0 = beta * inv;
                            p1 = -2 * beta * inv;
                            p2 = p0;
                            q1 = -2 * cosw * inv;
                            q2 = (1 - alpha) * inv;
                        }
                        else
                        {
                            p0 = 1;
                        }
                        break;
                    case Filter.Bandpass:
                        if (c > 0 && c < 1)
                        {
                            if (resonance > 0)
                            {
                                double alpha = Math.Sin(w) / (2 * resonance);
                                double inv = 1 / (1 + alpha);
                                p0 = alpha * inv;
                                p2 = -p0;
                                q1 = -2 * Math.Cos(w) * inv;
                                q2 = (1 - alpha) * inv;
                            }
                            else
                            {
                                p0 = 1;
                            }
                        }
                        break;
                }
                B0 = p0;
                B1 = p1;
                B2 = p2;
                A1 = q1;
                A2 = q2;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public double Tick(double x)
            {
                double y = B0 * x + B1 * X1 + B2 * X2 - A1 * Y1 - A2 * Y2;
                X2 = X1;
                X1 = x;
                Y2 = Y1;
                Y1 = y;
                return y;
            }
        }

        /// <summary>
        /// Q as the filter arithmetic wants it: a plain ratio for a band-pass, and for the other two
        /// the node's value read as decibels.
        /// </summary>
        private static double Resonance(Filter kind, double q)
        {
            return kind == Filter.Bandpass ? Math.Max(0, q) : Math.Pow(10, q / 20);
        }

        /// <summary>One oscillator or one burst of noise, with its envelope: the `tone` and `burst` of the web version.</summary>
        private struct Voice
        {
            public bool Live;
            public bool Noise;
            public Wave Wave;
            public Filter Filter;
            /// <summary>Frames still to wait before it starts, frames played, and the frame its source stops at.</summary>
            public int Delay;
            public int Pos;
            public int End;

            // Loudness: up in a straight line over the attack, then dying away exponentially.
            public double Gain;
            public double AttackFrames;
            public int DecayStart;
            public double Env;
            public double DecayMul;

            // Pitch of the oscillator, or cutoff of the filter: an exponential slide over the sound's
            // nominal length, then held. (`FreqMul` is per frame for a tone and per filter update for a burst.)
            public double Freq;
            public double FreqEnd;
            public double FreqMul;
            public int SweepEnd;

            public double Phase;
            public uint Seed;
            public double Resonance;
            public Biquad Biquad;

            // Where it is in the world, if it is anywhere, and how loud that makes it in each ear.
            public bool Spatial;
            public bool Placed;
            public double X, Y, Z;
            public double RefDistance;
            public double Gl, Gr;

            /// <summary>One that is nothing yet: a silent sine in the middle, going nowhere.</summary>
            public static Voice Fresh()
            {
                var v = new Voice();
                v.Wave = Wave.Sine;
                v.Filter = Filter.Lowpass;
                v.DecayMul = 1.0;
                v.FreqMul = 1.0;
                v.Seed = 1;
                v.Resonance = 1.0;
                v.RefDistance = 1.0;
                v.Gl = 1.0;
                v.Gr = 1.0;
                return v;
            }
        }

        /// <summary>The listener: where, and which way is to their right and above them.</summary>
        private struct Ear
        {
            public double X, Y, Z;
            public double Rx, Ry, Rz;
            public double Ux, Uy, Uz;

            /// <summary>At the origin, upright: right is +X and up is +Y.</summary>
            public static Ear Level()
            {
                var e = new Ear();
                e.Rx = 1.0;
                e.Uy = 1.0;
                return e;
            }
        }

        /// <summary>What the continuous layers are heading for.</summary>
        private struct AmbienceTargets
        {
            public bool On;
            public double Hum;
            public double HumFreq;
            public double OverFreq;
            public double Cutoff;
            public double Flutter;
            public double Boost;
            public double BoostTone;

            /// <summary>Not yet asked for. (These are the values the web version's nodes are made with.)</summary>
            public static AmbienceTargets Off()
            {
                var t = new AmbienceTargets();
                t.HumFreq = 70.0;
                t.OverFreq = 105.0;
                t.Cutoff = 260.0;
                t.Flutter = 7.0;
                return t;
            }
        }

        /// <summary>The continuous layers of gliding: a fluttering hum over the ground, and the booster's rumble.</summary>
        private struct Ambience
        {
            public bool On;
            public AmbienceTargets To;
            // Where each has got to. (These are the values the web version's nodes are made with.)
            public double Hum;
            public double HumFreq;
            public double OverFreq;
            public double Cutoff;
            public double Flutter;
            public double Boost;
            public double BoostTone;
            // Oscillator phases: the hum and its overtone, the flutter, the booster's tone.
            public double P1, P2, P3, P4;
            public Biquad HumFilter;
            public Biquad BoostFilter;
            public uint Seed;
            public int Step;

            public static Ambience Fresh()
            {
                var a = new Ambience();
                a.To = AmbienceTargets.Off();
                a.HumFreq = 70.0;
                a.OverFreq = 105.0;
                a.Cutoff = 260.0;
                a.Flutter = 7.0;
                a.Seed = 0x9e3779b9u;
                return a;
            }
        }

        /// <summary>
        /// The Web Audio API's DynamicsCompressorNode, as Chromium and WebKit implement it: a detector
        /// that lets go slowly, a gain that follows it at the attack and release rates, a look-ahead
        /// of 6 ms, and make-up gain that depends only on the settings. It is here, rather than
        /// something simpler, because it shapes every sound: the make-up gain alone is +4.3 dB.
        /// </summary>
        private struct Compressor
        {
            // The curve: straight up to the threshold, a soft knee, then a constant ratio.
            public double Threshold;
            public double KneeEnd;
            public double KneeEndDb;
            public double KneeEndOutDb;
            public double Slope;
            public double K;
            public double Makeup;
            public double AttackFrames;
            public double SatReleaseFrames;
            public double RestRate;
            // Release time against how hard it is compressing: a quartic through four points.
            public double KA, KB, KC, KD, KE;

            public double Detector;
            public double Gain;
            public double MaxAttackDiffDb;
            /// <summary>Where the gain is heading and how fast, worked out once per division of 32 frames.</summary>
            public double Wanted;
            public double Rate;
            public int Division;
            public int Read;
            public int Write;

            public static Compressor Create(double sampleRate, int delay)
            {
                // The settings the web version gives its compressor.
                const double dbThreshold = -14.0, dbKnee = 12.0, ratio = 6.0, attack = 0.003, release = 0.18;

                var c = new Compressor();
                c.Detector = 1.0;
                c.Gain = 1.0;
                c.MaxAttackDiffDb = -1.0;
                c.Wanted = 1.0;

                c.Threshold = Math.Pow(10, dbThreshold / 20);
                c.Slope = 1 / ratio;
                c.KneeEndDb = dbThreshold + dbKnee;
                c.KneeEnd = Math.Pow(10, c.KneeEndDb / 20);
                // The knee's sharpness is whatever makes it meet the ratio's slope where the knee ends.
                double lo = 0.1, hi = 10000.0;
                c.K = 5;
                for (int i = 0; i < 15; i++)
                {
                    double x2 = c.KneeEnd * 1.001;
                    double m = (Math.Log(c.KneeCurve(x2)) - Math.Log(c.KneeCurve(c.KneeEnd))) / (Math.Log(x2) - Math.Log(c.KneeEnd));
                    if (m < c.Slope) hi = c.K;
                    else lo = c.K;
                    c.K = Math.Sqrt(lo * hi);
                }
                c.KneeEndOutDb = DbPerLn * Math.Log(c.KneeCurve(c.KneeEnd));
                c.Makeup = Math.Pow(1 / c.Saturate(1), 0.6);

                c.AttackFrames = Math.Max(0.001, attack) * sampleRate;
                c.SatReleaseFrames = 0.0025 * sampleRate;
                c.RestRate = Math.Exp(2 / c.SatReleaseFrames * LnPerDb) - 1;
                double releaseFrames = release * sampleRate;
                double y1 = releaseFrames * 0.09, y2 = releaseFrames * 0.16, y3 = releaseFrames * 0.42, y4 = releaseFrames * 0.98;
                c.KA = 0.9999999999999998 * y1 + 1.8432219684323923e-16 * y2 - 1.9373394351676423e-16 * y3 + 8.824516011816245e-18 * y4;
                c.KB = -1.5788320352845888 * y1 + 2.3305837032074286 * y2 - 0.9141194204840429 * y3 + 0.1623677525612032 * y4;
                c.KC = 0.5334142869106424 * y1 - 1.272736789213631 * y2 + 0.9258856042207512 * y3 - 0.18656310191776226 * y4;
                c.KD = 0.08783463138207234 * y1 - 0.1694162967925622 * y2 + 0.08588057951595272 * y3 - 0.00429891410546283 * y4;
                c.KE = -0.042416883008123074 * y1 + 0.1115693827987602 * y2 - 0.09764676325265872 * y3 + 0.028494263462021576 * y4;

                c.Read = 0;
                c.Write = delay;
                return c;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public double KneeCurve(double x)
            {
                return x < Threshold ? x : Threshold + (1 - Math.Exp(-K * (x - Threshold))) / K;
            }

            /// <summary>What a level comes out as.</summary>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public double Saturate(double x)
            {
                if (x < KneeEnd) return KneeCurve(x);
                double db = KneeEndOutDb + Slope * (DbPerLn * Math.Log(x) - KneeEndDb);
                return Math.Exp(db * LnPerDb);
            }

            /// <summary>Nothing held down, nothing in flight.</summary>
            public void Rest()
            {
                Detector = 1;
                Gain = 1;
                MaxAttackDiffDb = -1;
                Wanted = 1;
                Rate = 0;
                Division = 0;
            }

            public void BeginDivision()
            {
                if (!IsFinite(Detector)) Detector = 1;
                // (The gain goes through a sine on its way out; this undoes that in advance.)
                double scaled = Math.Asin(Detector) / (0.5 * Math.PI);
                Wanted = scaled;
                double diffDb = DbPerLn * Math.Log(Gain / scaled);
                if (scaled > Gain)
                {
                    // Letting go: faster the more it is holding down.
                    MaxAttackDiffDb = -1;
                    if (!IsFinite(diffDb)) diffDb = -1;
                    double x = diffDb < -12 ? -12 : (diffDb > 0 ? 0 : diffDb);
                    x = 0.25 * (x + 12);
                    double x2 = x * x;
                    double frames = KA + KB * x + KC * x2 + KD * x2 * x + KE * x2 * x2;
                    Rate = Math.Exp(5 / frames * LnPerDb);
                }
                else
                {
                    // Clamping down: at a rate set by the most it has had to in this attack.
                    if (!IsFinite(diffDb)) diffDb = 1;
                    if (MaxAttackDiffDb == -1 || MaxAttackDiffDb < diffDb) MaxAttackDiffDb = diffDb;
                    double eff = MaxAttackDiffDb < 0.5 ? 0.5 : MaxAttackDiffDb;
                    Rate = 1 - Math.Pow(0.25 / eff, 1 / AttackFrames);
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool IsFinite(double x)
        {
            return !double.IsNaN(x) && !double.IsInfinity(x);
        }

        /// <summary>A rate sound can be made at; anything else is taken to be the usual one.</summary>
        private static double UsableRate(double rate)
        {
            return IsFinite(rate) && rate >= 8000 && rate <= 384000 ? rate : 48000;
        }

        // --- State ---

        /// <summary>Frames a second: the rate of the last block asked for.</summary>
        public double SampleRate
        {
            get { return sampleRate; }
        }

        private double sampleRate;

        // Shared between the two threads, and only touched with the lock held.
        private readonly object gate = new object();
        private readonly Voice[] queue = new Voice[QueueSize];
        private int queued;
        private bool accepting = true;
        private long publishedClock;
        private double sharedVolume = 0.7;
        private Ear sharedEar = Ear.Level();
        private AmbienceTargets sharedAmbience = AmbienceTargets.Off();

        // The game's side only (with the lock held, so that it may be any thread).
        /// <summary>
        /// When each sound now playing out in the world will be done, by the audio clock: the
        /// oldest at `worldFirst`, and round the end of the array from there.
        /// </summary>
        private readonly double[] worldVoices = new double[WorldSoundsHard];
        private int worldFirst;
        private int worldCount;
        private ulong random;

        // The audio thread's side only.
        private readonly Voice[] voices = new Voice[PoolSize];
        private readonly Voice[] staging = new Voice[QueueSize];
        private readonly float[] delayL = new float[DelaySize];
        private readonly float[] delayR = new float[DelaySize];
        /// <summary>The block being worked out, one ear in each, before it is laid into the caller's buffer.</summary>
        private readonly float[] left = new float[BlockSize];
        private readonly float[] right = new float[BlockSize];
        private int liveCount;
        private long clock;
        private int quietFrames;
        private Ear ear = Ear.Level();
        private Ambience ambience = Ambience.Fresh();
        private Compressor compressor;
        private double volume = 0.7;
        private double volumeTarget = 0.7;
        // How far a smoothed value closes on its target each frame, for each of the time constants in use.
        private double volumeK;
        private double humK;
        private double glideK;
        private double boostK;
        private double humResonance = 1.0;

        // --- Setting up ---

        public Synth(double sampleRate = 48000, ulong seed = 0x2545f4914f6cdd1dUL)
        {
            this.sampleRate = sampleRate;
            random = seed;
            // (A lock that has only ever been taken by one thread at a time is a few bits in the
            // object's header, and some runtimes make the real thing the first time a second thread
            // finds it taken: a small allocation, on whichever thread that happens to be. An object
            // that has been asked for its hash code has no room left in its header for those bits,
            // so asking now has the real lock made here, by the lock in Configure, and never later.)
            RuntimeHelpers.GetHashCode(gate);
            Configure(sampleRate);
        }

        /// <summary>
        /// Set the rate the sound is made at, and start from silence. Only ever call this while
        /// nothing is calling `Render`: it is for before the audio starts. (There is seldom any
        /// need: `Render` is told the rate with every block, and does this itself when it changes.)
        /// </summary>
        public void Configure(double sampleRate)
        {
            lock (gate)
            {
                Reset(sampleRate);
            }
        }

        /// <summary>The work of `Configure`. (The lock held.)</summary>
        private void Reset(double rate)
        {
            double sr = UsableRate(rate);
            sampleRate = sr;
            queued = 0;
            publishedClock = 0;
            worldFirst = 0;
            worldCount = 0;

            for (int i = 0; i < PoolSize; i++) voices[i].Live = false;
            liveCount = 0;
            clock = 0;
            quietFrames = (int)sr;
            Array.Clear(delayL, 0, DelaySize);
            Array.Clear(delayR, 0, DelaySize);
            compressor = Compressor.Create(sr, Math.Min(DelaySize - 1, (int)(0.006 * sr)));
            volume = sharedVolume;
            volumeTarget = sharedVolume;
            volumeK = 1 - Math.Exp(-1 / (0.02 * sr));
            humK = 1 - Math.Exp(-1 / (0.1 * sr));
            glideK = 1 - Math.Exp(-1 / (0.15 * sr));
            boostK = 1 - Math.Exp(-1 / (0.05 * sr));
            humResonance = Resonance(Filter.Lowpass, 0.7);
            sharedAmbience = AmbienceTargets.Off();
            ambience = Ambience.Fresh();
            ambience.HumFilter.Set(Filter.Lowpass, 260, humResonance, sr);
            ambience.BoostFilter.Set(Filter.Lowpass, 240, Resonance(Filter.Lowpass, 1.1), sr);
            ear = sharedEar;
        }

        /// <summary>
        /// Whether sounds are taken at all. While they are not, every call to make one does nothing
        /// (and any waiting to start are dropped): for when there is no audio running to hear them.
        /// </summary>
        public void SetAccepting(bool on)
        {
            lock (gate)
            {
                accepting = on;
                if (!on) queued = 0;
            }
        }

        /// <summary>Overall loudness, 0 to 1. It is eased to, not jumped to.</summary>
        public void SetVolume(double v)
        {
            if (!IsFinite(v)) return;
            lock (gate)
            {
                sharedVolume = Math.Min(1, Math.Max(0, v));
            }
        }

        /// <summary>Keep the listener at the camera so sounds out in the world come from where they are.</summary>
        public void SetListener(Vec3 pos, Vec3 fwd)
        {
            if (pos == null || fwd == null) return;
            if (!IsFinite(pos.X + pos.Y + pos.Z + fwd.X + fwd.Y + fwd.Z)) return;
            Ear e = Ear.Level();
            e.X = pos.X;
            e.Y = pos.Y;
            e.Z = pos.Z;
            // Right is forward × up, and up is always +Y; then the up that is square to both.
            double rl = Math.Sqrt(fwd.X * fwd.X + fwd.Z * fwd.Z);
            double fl = Math.Sqrt(fwd.X * fwd.X + fwd.Y * fwd.Y + fwd.Z * fwd.Z);
            if (rl > 1e-9 && fl > 1e-9)
            {
                e.Rx = -fwd.Z / rl;
                e.Ry = 0;
                e.Rz = fwd.X / rl;
                double fx = fwd.X / fl, fy = fwd.Y / fl, fz = fwd.Z / fl;
                e.Ux = -e.Rz * fy;
                e.Uy = e.Rz * fx - e.Rx * fz;
                e.Uz = e.Rx * fy;
            }
            else
            {
                // Looking straight up or down: there is no left or right, and everything is in the middle.
                e.Rx = 0;
                e.Uy = 0;
            }
            lock (gate)
            {
                if (accepting) sharedEar = e;
            }
        }

        /// <summary>
        /// Continuous movement sound for gliding, set every frame: a fluttering hum while moving,
        /// higher and louder the faster you go, and the booster's rumble. Pass zero speed and false
        /// to fade everything out (paused, or not gliding).
        /// </summary>
        public void SetAmbience(double speed, bool skiing, bool boosting)
        {
            if (!IsFinite(speed)) speed = 0;
            lock (gate)
            {
                if (!accepting) return;
                if (!sharedAmbience.On)
                {
                    if (speed <= 0 && !boosting) return; // nothing to play yet
                    sharedAmbience.On = true;
                }
                // (No rushing air: the web version's wind layer is left silent, so there is none here.)
                double h = Math.Min(1, speed / 80);
                sharedAmbience.Hum = speed > 1 ? 0.02 + h * 0.075 : 0;
                sharedAmbience.HumFreq = 58 + h * 46;
                sharedAmbience.OverFreq = (58 + h * 46) * 2;
                sharedAmbience.Cutoff = 240 + h * 240;
                sharedAmbience.Flutter = 6 + h * 6;
                sharedAmbience.Boost = boosting ? 0.5 : 0;
                sharedAmbience.BoostTone = boosting ? 0.26 : 0;
            }
        }

        // --- Rendering (the audio thread) ---

        /// <summary>
        /// Fill `data` with what comes next: `data.Length / channels` frames, the channels of each
        /// frame side by side, as Unity's audio callback hands them over. The sound is in stereo:
        /// one channel gets the two ears averaged, and of more than two the first two get an ear
        /// each and the rest are left silent. Returns true when all of it is pure silence. Never
        /// waits, never allocates.
        ///
        /// `sampleRate` is the rate this block will be played at. When that is not what the last
        /// block was made at (the first block, if the Synth was made expecting another rate, or the
        /// output device has changed since), everything starts again from silence at the new rate:
        /// sounds in flight are cut off, and any handed over in that moment are lost. The hum of
        /// gliding comes back by itself, since the game asks for it every frame.
        /// </summary>
        public bool Render(float[] data, int channels, int sampleRate)
        {
            if (data == null) return true;
            if (channels <= 0)
            {
                Array.Clear(data, 0, data.Length);
                return true;
            }
            int frames = data.Length / channels;

            double rate = UsableRate(sampleRate);
            if (rate != this.sampleRate)
            {
                // (Starting again touches what the game's thread reads, so it needs the lock, and
                // here that can only be tried: without it, this block is silent and the next tries again.)
                bool mine = false;
                try
                {
                    Monitor.TryEnter(gate, ref mine);
                    if (mine) Reset(rate);
                }
                finally
                {
                    if (mine) Monitor.Exit(gate);
                }
                if (!mine)
                {
                    Array.Clear(data, 0, data.Length);
                    return true;
                }
            }

            bool quiet = true;
            int done = 0;
            while (done < frames)
            {
                int n = frames - done;
                if (n > BlockSize) n = BlockSize;
                int at = done * channels;
                if (RenderBlock(n))
                {
                    Array.Clear(data, at, n * channels);
                }
                else
                {
                    quiet = false;
                    float[] l = left, r = right;
                    if (channels == 2)
                    {
                        for (int i = 0; i < n; i++)
                        {
                            data[at] = l[i];
                            data[at + 1] = r[i];
                            at += 2;
                        }
                    }
                    else if (channels == 1)
                    {
                        for (int i = 0; i < n; i++) data[at + i] = (l[i] + r[i]) * 0.5f;
                    }
                    else
                    {
                        Array.Clear(data, at, n * channels);
                        for (int i = 0; i < n; i++)
                        {
                            data[at] = l[i];
                            data[at + 1] = r[i];
                            at += channels;
                        }
                    }
                }
                done += n;
            }
            // (A buffer that is not a whole number of frames: the odd samples at the end say nothing.)
            int whole = frames * channels;
            if (whole < data.Length) Array.Clear(data, whole, data.Length - whole);
            return quiet;
        }

        /// <summary>
        /// Fill the first `frames` frames of `left` and `right` with what comes next. Returns true
        /// when that is pure silence. Never waits, never allocates.
        /// </summary>
        private bool RenderBlock(int frames)
        {
            if (frames <= 0) return true;

            // Whatever the game has handed over since the last block.
            int staged = 0;
            bool mine = false;
            try
            {
                Monitor.TryEnter(gate, ref mine);
                if (mine)
                {
                    staged = queued;
                    if (staged > 0)
                    {
                        Array.Copy(queue, 0, staging, 0, staged);
                        queued = 0;
                    }
                    publishedClock = clock;
                    volumeTarget = sharedVolume;
                    ear = sharedEar;
                    ambience.To = sharedAmbience;
                }
            }
            finally
            {
                if (mine) Monitor.Exit(gate);
            }
            clock += frames;
            for (int s = 0; s < staged; s++) Adopt(ref staging[s]);
            if (!ambience.On && ambience.To.On) ambience.On = true;

            Array.Clear(left, 0, frames);
            Array.Clear(right, 0, frames);

            // (A voice can start and finish inside one long block, so "was there anything in this
            // block" is asked before the voices are played, not after.)
            bool voiced = liveCount > 0 || staged > 0;
            int live = 0;
            if (voiced)
            {
                Ear e = ear;
                for (int j = 0; j < PoolSize; j++)
                {
                    if (voices[j].Live)
                    {
                        Play(ref voices[j], frames, in e);
                        if (voices[j].Live) live++;
                    }
                }
            }
            liveCount = live;
            bool humming = RenderAmbience(frames);

            if (!voiced && !humming)
            {
                // Once the compressor has had time to let go and empty its look-ahead, there is nothing to work out.
                if (quietFrames >= (int)sampleRate)
                {
                    compressor.Rest();
                    volume = volumeTarget;
                    return true;
                }
                quietFrames += frames;
            }
            else
            {
                quietFrames = 0;
            }
            Master(frames);
            return false;
        }

        /// <summary>
        /// Put a new voice in the pool: in a free place if there is one, and otherwise in place of
        /// the one with the least left to play (which is the one that has died away the furthest).
        /// </summary>
        private void Adopt(ref Voice fresh)
        {
            int pick = 0;
            int least = int.MaxValue;
            for (int j = 0; j < PoolSize; j++)
            {
                if (!voices[j].Live)
                {
                    pick = j;
                    break;
                }
                int remaining = voices[j].End - voices[j].Pos + voices[j].Delay;
                if (remaining < least)
                {
                    least = remaining;
                    pick = j;
                }
            }
            voices[pick] = fresh;
        }

        /// <summary>
        /// The correction that turns a sudden step (two high, upwards, at phase 0) into one with no
        /// more treble in it than the sample rate can carry.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static double Blep(double t, double dt)
        {
            if (t < dt)
            {
                double x = t / dt;
                return x + x - x * x - 1;
            }
            if (t > 1 - dt)
            {
                double x = (t - 1) / dt;
                return x * x + x + x + 1;
            }
            return 0;
        }

        /// <summary>The same for a corner, `x` samples away.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static double Blamp(double x)
        {
            double a = 1 - Math.Abs(x);
            return a > 0 ? a * a * a * (1.0 / 6.0) : 0;
        }

        /// <summary>Add one voice's next `frames` frames to the mix.</summary>
        private void Play(ref Voice slot, int frames, in Ear e)
        {
            Voice v = slot;
            int n = 0;
            if (v.Delay > 0)
            {
                if (v.Delay >= frames)
                {
                    slot.Delay = v.Delay - frames;
                    return;
                }
                n = v.Delay;
                v.Delay = 0;
            }

            // Where it is heard from: the Web Audio panner's 'equalpower' panning and 'inverse'
            // distance model, worked out afresh each block as the listener moves and eased across it.
            double gl = 1.0, gr = 1.0, dgl = 0.0, dgr = 0.0;
            if (v.Spatial)
            {
                double dx = v.X - e.X, dy = v.Y - e.Y, dz = v.Z - e.Z;
                double d = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                // How far round to the right it is, -1...1, once flattened into the listener's own horizontal.
                double side = 0.0;
                if (d > 1e-9)
                {
                    double sx = dx / d, sy = dy / d, sz = dz / d;
                    double up = sx * e.Ux + sy * e.Uy + sz * e.Uz;
                    double px = sx - up * e.Ux, py = sy - up * e.Uy, pz = sz - up * e.Uz;
                    double pl = Math.Sqrt(px * px + py * py + pz * pz);
                    if (pl > 1e-9) side = (px * e.Rx + py * e.Ry + pz * e.Rz) / pl;
                    if (side > 1) side = 1;
                    else if (side < -1) side = -1;
                }
                double angle = (Math.Asin(side) + 0.5 * Math.PI) * 0.5;
                double near = v.RefDistance / (d > v.RefDistance ? d : v.RefDistance);
                double tl = Math.Cos(angle) * near, tr = Math.Sin(angle) * near;
                if (v.Placed)
                {
                    gl = v.Gl;
                    gr = v.Gr;
                    dgl = (tl - gl) / (double)frames;
                    dgr = (tr - gr) / (double)frames;
                }
                else
                {
                    gl = tl;
                    gr = tr;
                    v.Placed = true;
                }
                v.Gl = tl;
                v.Gr = tr;
            }

            int stop = n + (v.End - v.Pos);
            if (stop > frames) stop = frames;
            double perFrame = 1 / sampleRate;
            float[] l = left, r = right;

            if (v.Noise)
            {
                double sr = sampleRate;
                while (n < stop)
                {
                    // The filter follows its sweep every eight frames, which is far finer than can be heard.
                    if ((v.Pos & 7) == 0)
                    {
                        double f = v.FreqEnd;
                        if (v.Pos < v.SweepEnd)
                        {
                            f = v.Freq;
                            v.Freq = f * v.FreqMul;
                        }
                        v.Biquad.Set(v.Filter, f, v.Resonance, sr);
                    }
                    int chunk = n + 8 - (v.Pos & 7);
                    if (chunk > stop) chunk = stop;
                    while (n < chunk)
                    {
                        double env = v.Env;
                        if (v.Pos < v.DecayStart)
                        {
                            env = v.Gain * (double)v.Pos / v.AttackFrames;
                        }
                        else
                        {
                            v.Env = env * v.DecayMul;
                        }
                        v.Seed ^= v.Seed << 13;
                        v.Seed ^= v.Seed >> 17;
                        v.Seed ^= v.Seed << 5;
                        double white = (double)unchecked((int)v.Seed) * (1.0 / 2147483648.0);
                        double o = v.Biquad.Tick(white) * env;
                        l[n] += (float)(o * gl);
                        r[n] += (float)(o * gr);
                        gl += dgl;
                        gr += dgr;
                        v.Pos += 1;
                        n += 1;
                    }
                }
            }
            else
            {
                Wave wave = v.Wave;
                while (n < stop)
                {
                    double env = v.Env;
                    if (v.Pos < v.DecayStart)
                    {
                        env = v.Gain * (double)v.Pos / v.AttackFrames;
                    }
                    else
                    {
                        v.Env = env * v.DecayMul;
                    }
                    double f = v.Freq;
                    v.Freq = v.Pos < v.SweepEnd ? f * v.FreqMul : v.FreqEnd;
                    double dt = f * perFrame;
                    if (dt > 0.25) dt = 0.25;
                    double p = v.Phase;
                    double o;
                    // Each starts from zero and rises, as the Web Audio API's do. The square and the
                    // sawtooth are 0.848 of full height, as they are there: its wavetables are
                    // scaled so that the overshoot at their edges peaks at 1.
                    switch (wave)
                    {
                        case Wave.Square:
                            o = p < 0.5 ? 1 : -1;
                            o += Blep(p, dt) - Blep(p < 0.5 ? p + 0.5 : p - 0.5, dt);
                            o *= 0.848;
                            break;
                        case Wave.Sawtooth:
                            {
                                double q = p < 0.5 ? p + 0.5 : p - 0.5;
                                o = (2 * q - 1 - Blep(q, dt)) * 0.848;
                            }
                            break;
                        case Wave.Triangle:
                            o = p < 0.25 ? 4 * p : (p < 0.75 ? 2 - 4 * p : 4 * p - 4);
                            o += 8 * dt * (Blamp((p - 0.75) / dt) - Blamp((p - 0.25) / dt));
                            break;
                        default:
                            o = Math.Sin(2 * Math.PI * p);
                            break;
                    }
                    double next = p + dt;
                    if (next >= 1) next -= 1;
                    v.Phase = next;
                    o *= env;
                    l[n] += (float)(o * gl);
                    r[n] += (float)(o * gr);
                    gl += dgl;
                    gr += dgr;
                    v.Pos += 1;
                    n += 1;
                }
            }

            if (v.Pos >= v.End) v.Live = false;
            slot = v;
        }

        /// <summary>Add the continuous layers to the mix. Returns whether there was anything of them to hear.</summary>
        private bool RenderAmbience(int frames)
        {
            if (!ambience.On) return false;
            Ambience a = ambience;
            double sr = sampleRate;
            bool humOn = a.Hum != 0 || a.To.Hum != 0;
            bool boostOn = a.Boost != 0 || a.To.Boost != 0 || a.BoostTone != 0 || a.To.BoostTone != 0;

            if (!humOn && !boostOn)
            {
                // Silent, but the hum's pitch goes on gliding to wherever it is told, as it would if it could be heard.
                double g = 1 - Math.Exp(-(double)frames / (0.15 * sr));
                a.HumFreq += (a.To.HumFreq - a.HumFreq) * g;
                a.OverFreq += (a.To.OverFreq - a.OverFreq) * g;
                a.Cutoff += (a.To.Cutoff - a.Cutoff) * g;
                a.Flutter += (a.To.Flutter - a.Flutter) * g;
                ambience = a;
                return false;
            }

            double perFrame = 1 / sr;
            const double twoPi = 2 * Math.PI;
            double kHum = humK, kGlide = glideK, kBoost = boostK;
            double res = humResonance;
            float[] l = left, r = right;
            for (int i = 0; i < frames; i++)
            {
                a.Hum += (a.To.Hum - a.Hum) * kHum;
                a.HumFreq += (a.To.HumFreq - a.HumFreq) * kGlide;
                a.OverFreq += (a.To.OverFreq - a.OverFreq) * kGlide;
                a.Cutoff += (a.To.Cutoff - a.Cutoff) * kGlide;
                a.Flutter += (a.To.Flutter - a.Flutter) * kGlide;
                a.Boost += (a.To.Boost - a.Boost) * kBoost;
                a.BoostTone += (a.To.BoostTone - a.BoostTone) * kBoost;

                double o = 0.0;
                if (humOn)
                {
                    // Two sines an octave apart through a low-pass that opens with speed, with a flutter on top.
                    if (a.Step == 0) a.HumFilter.Set(Filter.Lowpass, a.Cutoff, res, sr);
                    a.Step = (a.Step + 1) & 7;
                    double tone = a.HumFilter.Tick(Math.Sin(twoPi * a.P1) + Math.Sin(twoPi * a.P2));
                    o = tone * (0.65 + 0.18 * Math.Sin(twoPi * a.P3)) * a.Hum;
                    a.P1 += a.HumFreq * perFrame;
                    if (a.P1 >= 1) a.P1 -= 1;
                    a.P2 += a.OverFreq * perFrame;
                    if (a.P2 >= 1) a.P2 -= 1;
                    a.P3 += a.Flutter * perFrame;
                    if (a.P3 >= 1) a.P3 -= 1;
                }
                if (boostOn)
                {
                    // Low-passed noise over a deep steady tone.
                    a.Seed ^= a.Seed << 13;
                    a.Seed ^= a.Seed >> 17;
                    a.Seed ^= a.Seed << 5;
                    double white = (double)unchecked((int)a.Seed) * (1.0 / 2147483648.0);
                    o += a.BoostFilter.Tick(white) * a.Boost + Math.Sin(twoPi * a.P4) * a.BoostTone;
                    a.P4 += 58 * perFrame;
                    if (a.P4 >= 1) a.P4 -= 1;
                }
                float f = (float)o;
                l[i] += f;
                r[i] += f;
            }

            // A fade-out never quite arrives; call it done when it is far below hearing.
            if (a.To.Hum == 0 && a.Hum < 1e-7) a.Hum = 0;
            if (a.To.Boost == 0 && a.Boost < 1e-7) a.Boost = 0;
            if (a.To.BoostTone == 0 && a.BoostTone < 1e-7) a.BoostTone = 0;
            ambience = a;
            return true;
        }

        /// <summary>The end of the chain: the volume, the compressor, and a soft ceiling so that nothing can clip.</summary>
        private void Master(int frames)
        {
            Compressor c = compressor;
            float[] dl = delayL, dr = delayR;
            float[] l = left, r = right;
            const int mask = DelaySize - 1;
            double vol = volume;
            double volTo = volumeTarget, volK = volumeK;
            const double halfPi = 0.5 * Math.PI;

            for (int i = 0; i < frames; i++)
            {
                vol += (volTo - vol) * volK;
                double xl = (double)l[i] * vol;
                double xr = (double)r[i] * vol;
                double la = Math.Abs(xl), ra = Math.Abs(xr);
                double level = la > ra ? la : ra;
                // (Nothing here should ever produce a number that is not one, or an absurd one; if
                // something did, it stops here rather than at the loudspeaker.)
                if (!(level < 16))
                {
                    xl = 0;
                    xr = 0;
                }

                if (c.Division == 0)
                {
                    c.BeginDivision();
                    c.Division = 32;
                }
                c.Division -= 1;

                // The detector listens to what is coming; what goes out is what came in 6 ms ago.
                dl[c.Write] = (float)xl;
                dr[c.Write] = (float)xr;
                double attenuation = 1.0;
                double release = c.RestRate;
                if (level >= c.Threshold && level < 16)
                {
                    attenuation = c.Saturate(level) / level;
                    double db = -DbPerLn * Math.Log(attenuation);
                    if (db < 2) db = 2;
                    release = Math.Exp(db / c.SatReleaseFrames * LnPerDb) - 1;
                }
                if (attenuation > c.Detector)
                {
                    c.Detector += (attenuation - c.Detector) * release;
                    if (c.Detector > 1) c.Detector = 1;
                }
                else
                {
                    c.Detector = attenuation;
                }
                if (c.Rate < 1)
                {
                    c.Gain += (c.Wanted - c.Gain) * c.Rate;
                }
                else
                {
                    c.Gain *= c.Rate;
                    if (c.Gain > 1) c.Gain = 1;
                }
                double g = (c.Gain >= 1 ? 1 : Math.Sin(halfPi * c.Gain)) * c.Makeup;

                l[i] = (float)Ceiling((double)dl[c.Read] * g);
                r[i] = (float)Ceiling((double)dr[c.Read] * g);
                c.Read = (c.Read + 1) & mask;
                c.Write = (c.Write + 1) & mask;
            }

            if (Math.Abs(volTo - vol) < 1e-9) vol = volTo;
            volume = vol;
            compressor = c;
        }

        /// <summary>
        /// Untouched up to 0.8 of full scale, then bent over so that it approaches full scale and
        /// never passes it. (A browser simply clips there. The compressor leaves little for this to do.)
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static double Ceiling(double x)
        {
            double a = Math.Abs(x);
            if (a <= 0.8) return x;
            double y = 0.8 + 0.2 * Math.Tanh((a - 0.8) * 5);
            return x < 0 ? -y : y;
        }

        // --- Building blocks (the game's thread, lock held) ---

        /// <summary>Where a sound goes: straight to both ears, or out into the world at a position.</summary>
        private struct Out
        {
            public bool Spatial;
            public double X, Y, Z;
            public double RefDistance;
        }

        /// <summary>Uniform in [0, 1).</summary>
        private double Rand()
        {
            unchecked
            {
                random += 0x9e3779b97f4a7c15UL;
                ulong z = random;
                z = (z ^ (z >> 30)) * 0xbf58476d1ce4e5b9UL;
                z = (z ^ (z >> 27)) * 0x94d049bb133111ebUL;
                z ^= z >> 31;
                return (double)(z >> 11) * (1.0 / 9007199254740992.0);
            }
        }

        /// <summary>Output for a sound in both ears: false if it is not to be played at all.</summary>
        private bool TryOut(out Out o)
        {
            return TryOut(null, 6, out o);
        }

        /// <summary>Output for a sound, out in the world if it is given a place: false if it is not to be played at all.</summary>
        private bool TryOut(Vec3 at, double refDistance, out Out o)
        {
            o = new Out();
            o.RefDistance = 1.0;
            if (!accepting) return false;
            if (at == null) return true;
            // A match can have dozens of repeaters going at once, and every shot is several voices. So: nothing
            // that is too far off to matter, and only so many at a time, the near ones first.
            double dx = at.X - sharedEar.X, dy = at.Y - sharedEar.Y, dz = at.Z - sharedEar.Z;
            double far = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (!(far < Earshot)) return false;
            double now = (double)publishedClock / sampleRate;
            while (worldCount > 0 && worldVoices[worldFirst] <= now)
            {
                worldFirst = (worldFirst + 1) % WorldSoundsHard;
                worldCount--;
            }
            if (worldCount >= WorldSoundsHard || (worldCount >= WorldSounds && far > WorldSoundsNear))
            {
                return false;
            }
            worldVoices[(worldFirst + worldCount) % WorldSoundsHard] = now + WorldSoundTime;
            worldCount++;
            o.Spatial = true;
            o.X = at.X;
            o.Y = at.Y;
            o.Z = at.Z;
            o.RefDistance = Math.Max(1e-6, refDistance);
            return true;
        }

        /// <summary>
        /// The part of a voice that tones and bursts share: when it starts and stops, how its
        /// loudness goes (quick attack, then a natural exponential decay that is about 40 dB down
        /// after `dur` seconds and inaudible by the time the source stops), and where it is.
        /// </summary>
        private Voice NewVoice(Out o, double dur, double gain, double delay, double attack)
        {
            double sr = sampleRate;
            Voice v = Voice.Fresh();
            v.Live = true;
            v.Delay = (int)Math.Round(Math.Max(0, delay) * sr, MidpointRounding.AwayFromZero);
            v.End = Math.Max(1, (int)Math.Round((dur * Tail + 0.02) * sr, MidpointRounding.AwayFromZero));
            v.Gain = gain;
            v.AttackFrames = Math.Max(0, attack) * sr;
            v.DecayStart = (int)Math.Ceiling(v.AttackFrames);
            double decayFrames = Math.Max(1e-6, dur / 4.5) * sr;
            v.DecayMul = Math.Exp(-1 / decayFrames);
            // (The decay starts from the very top of the attack, wherever between two frames that falls.)
            v.Env = gain * Math.Exp(-((double)v.DecayStart - v.AttackFrames) / decayFrames);
            v.SweepEnd = (int)Math.Round(dur * sr, MidpointRounding.AwayFromZero);
            v.Spatial = o.Spatial;
            v.X = o.X;
            v.Y = o.Y;
            v.Z = o.Z;
            v.RefDistance = o.RefDistance;
            return v;
        }

        private void Enqueue(ref Voice v)
        {
            if (queued < QueueSize)
            {
                queue[queued] = v;
                queued += 1;
            }
        }

        /// <summary>Oscillator with a pitch sweep and a decaying envelope.</summary>
        private void Tone(Out o, Wave type, double f0, double f1, double dur, double gain, double delay = 0, double attack = 0.003)
        {
            Voice v = NewVoice(o, dur, gain, delay, attack);
            v.Wave = type;
            v.Freq = Math.Max(1, f0);
            v.FreqEnd = Math.Max(1, f1);
            v.FreqMul = Math.Exp(Math.Log(v.FreqEnd / v.Freq) / Math.Max(1, dur * sampleRate));
            Enqueue(ref v);
        }

        /// <summary>Burst of filtered noise with a filter sweep and a decaying envelope.</summary>
        private void Burst(
            Out o, Filter type, double f0, double f1, double dur, double gain, double q = 0.8, double delay = 0, double attack = 0.002)
        {
            Voice v = NewVoice(o, dur, gain, delay, attack);
            v.Noise = true;
            v.Filter = type;
            v.Resonance = Resonance(type, q);
            v.Freq = Math.Max(1, f0);
            v.FreqEnd = Math.Max(20, f1);
            v.FreqMul = Math.Exp(Math.Log(v.FreqEnd / v.Freq) * 8 / Math.Max(1, dur * sampleRate));
            v.Seed = unchecked((uint)(ulong)(Rand() * 4294967296.0)) | 1u;
            Enqueue(ref v);
        }

        // --- Weapons ---
        //
        // (The simulation's two weapons go by the web version's names: WRocket is the blast orb and
        // WOrb is the pulse repeater.)

        /// <summary>A weapon firing: your own (no position), or someone else's out in the world.</summary>
        /// <summary>
        /// A weapon going off: yours (no place given), or somebody's out in the world. Each class's
        /// are its own. The heavier the shot, the lower and longer it sounds; the quicker, the
        /// higher and shorter; and the Sniper's is a crack with a whine after it, like nothing else.
        /// (The Rocket Guy's are the ones there always were.)
        /// </summary>
        public void Fire(int weapon, Vec3 at = null, int cls = Classes.Rocket)
        {
            lock (gate)
            {
                Out o;
                if (!(at != null ? TryOut(at, cls == Classes.Heavy ? 38 : cls == Classes.Sniper ? 42 : 30, out o) : TryOut(out o))) return;
                double jitter = 1 + (Rand() - 0.5) * 0.06;
                if (cls == Classes.Light)
                {
                    if (weapon == Consts.WRocket)
                    {
                        // A quick, light thwip.
                        Tone(o, Wave.Sine, 210, 72, 0.2, 0.7);
                        Burst(o, Filter.Bandpass, 1700, 420, 0.24, 0.42, 0.9);
                        Burst(o, Filter.Highpass, 2800, 1400, 0.045, 0.2);
                    }
                    else
                    {
                        Tone(o, Wave.Square, 1180 * jitter, 330 * jitter, 0.065, 0.11);
                        Tone(o, Wave.Sine, 590 * jitter, 180, 0.06, 0.2);
                        Burst(o, Filter.Bandpass, 2700, 1300, 0.03, 0.1, 1.2);
                    }
                }
                else if (cls == Classes.Sniper)
                {
                    // A crack, the whine of something leaving very fast, and the report rolling after it.
                    Burst(o, Filter.Highpass, 4400, 1500, 0.05, 0.6);
                    Tone(o, Wave.Sawtooth, 1700 * jitter, 130, 0.17, 0.2);
                    Tone(o, Wave.Sine, 250, 58, 0.24, 0.62);
                    Burst(o, Filter.Bandpass, 2300, 420, 0.42, 0.3, 1.4, 0.02);
                }
                else if (cls == Classes.Heavy)
                {
                    if (weapon == Consts.WRocket)
                    {
                        // A deep thump, felt as much as heard.
                        Tone(o, Wave.Sine, 64, 22, 0.52, 1.0);
                        Tone(o, Wave.Triangle, 128, 40, 0.3, 0.32);
                        Burst(o, Filter.Lowpass, 520, 90, 0.5, 0.7, 0.6);
                        Burst(o, Filter.Bandpass, 380, 90, 0.3, 0.28, 0.7);
                    }
                    else
                    {
                        Tone(o, Wave.Square, 410 * jitter, 96 * jitter, 0.13, 0.15);
                        Tone(o, Wave.Sine, 205 * jitter, 60, 0.12, 0.34);
                        Burst(o, Filter.Bandpass, 1000, 400, 0.06, 0.14, 1.0);
                    }
                }
                else if (weapon == Consts.WRocket)
                {
                    Tone(o, Wave.Sine, 105, 30, 0.32, 0.95);
                    Burst(o, Filter.Bandpass, 900, 170, 0.46, 0.55, 0.7);
                    Burst(o, Filter.Highpass, 1900, 950, 0.06, 0.2);
                }
                else if (weapon == Consts.WOrb)
                {
                    Tone(o, Wave.Square, 760 * jitter, 180 * jitter, 0.09, 0.14);
                    Tone(o, Wave.Sine, 380 * jitter, 110, 0.08, 0.26);
                    Burst(o, Filter.Bandpass, 1900, 850, 0.04, 0.12, 1.2);
                }
            }
        }

        /// <summary>A shot going off where it landed. (One with no place given is not played.)</summary>
        public void Impact(int weapon, Vec3 at, int cls = Classes.Rocket)
        {
            if (at == null) return;
            lock (gate)
            {
                Out o;
                if (cls == Classes.Light)
                {
                    if (weapon == Consts.WRocket)
                    {
                        // A smaller, sharper burst.
                        if (!TryOut(at, 22, out o)) return;
                        Burst(o, Filter.Lowpass, 2500, 140, 0.7, 0.95, 0.6);
                        Tone(o, Wave.Sine, 128, 40, 0.4, 0.8);
                        Burst(o, Filter.Highpass, 2300, 800, 0.05, 0.35);
                    }
                    else
                    {
                        if (!TryOut(at, 10, out o)) return;
                        Burst(o, Filter.Bandpass, 2000, 700, 0.07, 0.38, 1.5);
                        Tone(o, Wave.Sine, 480, 140, 0.07, 0.26);
                    }
                }
                else if (cls == Classes.Sniper)
                {
                    // It hardly bursts at all: a snap, and what it struck ringing.
                    if (!TryOut(at, 24, out o)) return;
                    Burst(o, Filter.Highpass, 3300, 900, 0.09, 0.7);
                    Tone(o, Wave.Triangle, 920, 210, 0.13, 0.3);
                    Burst(o, Filter.Bandpass, 1200, 300, 0.3, 0.35, 1.0);
                }
                else if (cls == Classes.Heavy)
                {
                    if (weapon == Consts.WRocket)
                    {
                        // The biggest thing there is to hear: long, low, and from a long way off.
                        if (!TryOut(at, 44, out o)) return;
                        Burst(o, Filter.Lowpass, 950, 38, 2.0, 1.3, 0.6);
                        Tone(o, Wave.Sine, 50, 17, 1.25, 1.2);
                        Tone(o, Wave.Sine, 100, 30, 0.6, 0.35);
                        Burst(o, Filter.Highpass, 1200, 400, 0.08, 0.3);
                        Burst(o, Filter.Bandpass, 220, 50, 1.4, 0.5, 0.5, 0.06);
                    }
                    else
                    {
                        if (!TryOut(at, 13, out o)) return;
                        Burst(o, Filter.Bandpass, 820, 260, 0.14, 0.5, 1.3);
                        Tone(o, Wave.Sine, 205, 55, 0.14, 0.4);
                    }
                }
                else if (weapon == Consts.WRocket)
                {
                    if (!TryOut(at, 26, out o)) return;
                    Burst(o, Filter.Lowpass, 1600, 60, 1.2, 1.3, 0.6);
                    Tone(o, Wave.Sine, 78, 24, 0.7, 1.25);
                    Burst(o, Filter.Highpass, 1700, 600, 0.06, 0.4);
                    Burst(o, Filter.Bandpass, 340, 80, 0.8, 0.5, 0.5, 0.05);
                }
                else if (weapon == Consts.WOrb)
                {
                    if (!TryOut(at, 11, out o)) return;
                    Burst(o, Filter.Bandpass, 1400, 450, 0.1, 0.45, 1.5);
                    Tone(o, Wave.Sine, 330, 90, 0.1, 0.32);
                }
            }
        }

        /// <summary>A shell coming off the ground or a wall: a dull knock, harder the faster it landed.</summary>
        public void Bounce(Vec3 at, double speed)
        {
            if (at == null) return;
            lock (gate)
            {
                Out o;
                if (!TryOut(at, 16, out o)) return;
                double k = Math.Min(1, Math.Max(0.25, speed / 50));
                Tone(o, Wave.Triangle, 170, 68, 0.09, 0.42 * k);
                Burst(o, Filter.Lowpass, 720, 200, 0.07, 0.3 * k);
            }
        }

        // --- Feedback ---

        /// <summary>Hit confirmation. Bigger hits ring lower, so you can hear damage.</summary>
        public void Hit(double damage)
        {
            lock (gate)
            {
                Out o;
                if (!TryOut(out o)) return;
                double f = damage >= 75 ? 540.0 : damage >= 45 ? 700.0 : damage >= 22 ? 880.0 : 1080.0;
                Tone(o, Wave.Triangle, f, f * 0.96, 0.1, 0.62, 0, 0.002);
                Tone(o, Wave.Sine, f * 2, f * 1.9, 0.06, 0.2);
            }
        }

        public void Kill()
        {
            lock (gate)
            {
                Out o;
                if (!TryOut(out o)) return;
                Tone(o, Wave.Triangle, 780, 780, 0.1, 0.5, 0.03);
                Tone(o, Wave.Triangle, 1170, 1170, 0.18, 0.55, 0.11);
                Tone(o, Wave.Sine, 1560, 1560, 0.24, 0.2, 0.11);
            }
        }

        /// <summary>A practice target bursting. (One with no place given is not played.)</summary>
        public void TargetPop(Vec3 at)
        {
            if (at == null) return;
            lock (gate)
            {
                Out o;
                if (!TryOut(at, 16, out o)) return;
                Burst(o, Filter.Bandpass, 1800, 400, 0.22, 0.6, 0.8);
                Tone(o, Wave.Sine, 300, 70, 0.22, 0.5);
            }
        }

        public void Pain()
        {
            lock (gate)
            {
                Out o;
                if (!TryOut(out o)) return;
                Tone(o, Wave.Sawtooth, 130, 70, 0.14, 0.3);
                Burst(o, Filter.Lowpass, 600, 200, 0.12, 0.3);
            }
        }

        // --- Movement ---

        public void Land(double speed)
        {
            lock (gate)
            {
                Out o;
                if (!TryOut(out o)) return;
                double v = Math.Min(1, speed / 14);
                if (!(v >= 0.12)) return;
                Tone(o, Wave.Sine, 120, 46, 0.11, 0.25 + 0.5 * v);
                Burst(o, Filter.Lowpass, 700, 180, 0.09, 0.12 + 0.3 * v);
            }
        }

        /// <summary>The burst: a short rush of air.</summary>
        public void Rush()
        {
            lock (gate)
            {
                Out o;
                if (!TryOut(out o)) return;
                Burst(o, Filter.Bandpass, 500, 2600, 0.28, 0.5, 0.8, 0, 0.02);
                Tone(o, Wave.Sine, 140, 320, 0.2, 0.3, 0, 0.01);
            }
        }

        public void Respawn()
        {
            lock (gate)
            {
                Out o;
                if (!TryOut(out o)) return;
                Tone(o, Wave.Sine, 300, 900, 0.25, 0.25, 0, 0.03);
                Burst(o, Filter.Bandpass, 800, 2400, 0.3, 0.14, 1, 0, 0.05);
            }
        }

        // --- Battle royale ---

        /// <summary>The ground has started to go: a low horn over a long rumble.</summary>
        public void Collapse()
        {
            lock (gate)
            {
                Out o;
                if (!TryOut(out o)) return;
                Tone(o, Wave.Sawtooth, 196, 185, 0.7, 0.22, 0, 0.04);
                Tone(o, Wave.Sawtooth, 147, 139, 0.9, 0.22, 0.32, 0.04);
                Burst(o, Filter.Lowpass, 220, 60, 2.6, 0.7, 0.7, 0, 0.3);
            }
        }

        /// <summary>A life gained.</summary>
        public void Life()
        {
            lock (gate)
            {
                Out o;
                if (!TryOut(out o)) return;
                Tone(o, Wave.Triangle, 880, 880, 0.12, 0.3, 0.16);
                Tone(o, Wave.Triangle, 1320, 1320, 0.22, 0.34, 0.26);
            }
        }

        /// <summary>A whole team put out, by yours: three rising notes over a low thump.</summary>
        public void Squad()
        {
            lock (gate)
            {
                Out o;
                if (!TryOut(out o)) return;
                Tone(o, Wave.Sine, 90, 40, 0.5, 0.9);
                Tone(o, Wave.Triangle, 392, 392, 0.2, 0.45, 0, 0.01);
                Tone(o, Wave.Triangle, 523, 523, 0.2, 0.45, 0.12, 0.01);
                Tone(o, Wave.Triangle, 784, 784, 0.7, 0.45, 0.24, 0.01);
                Tone(o, Wave.Sine, 1568, 1568, 0.7, 0.14, 0.24, 0.01);
            }
        }

        /// <summary>Shot down, or over the edge.</summary>
        public void Down()
        {
            lock (gate)
            {
                Out o;
                if (!TryOut(out o)) return;
                Tone(o, Wave.Sawtooth, 320, 60, 0.7, 0.4);
                Burst(o, Filter.Lowpass, 900, 120, 0.8, 0.5, 0.7);
            }
        }

        public void Victory()
        {
            lock (gate)
            {
                Out o;
                if (!TryOut(out o)) return;
                Tone(o, Wave.Triangle, 523, 523, 0.22, 0.42, 0, 0.01);
                Tone(o, Wave.Triangle, 659, 659, 0.22, 0.42, 0.14, 0.01);
                Tone(o, Wave.Triangle, 784, 784, 0.22, 0.42, 0.28, 0.01);
                Tone(o, Wave.Triangle, 1047, 1047, 0.9, 0.42, 0.42, 0.01);
                Tone(o, Wave.Sine, 1568, 1568, 0.9, 0.16, 0.42, 0.01);
            }
        }
    }
}
