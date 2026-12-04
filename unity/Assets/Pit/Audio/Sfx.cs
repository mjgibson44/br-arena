// The game's sound effects, as the game sees them: one call per sound.
//
// All of the sound itself is in Synth.cs, which makes it out of arithmetic and knows nothing of
// the audio hardware. In the native version this is the other half, with an audio engine in it
// (Sfx.swift). Here the hardware is Unity's, and Unity's half is one small component that calls
// `Render` from its audio callback; so what is left is the part the game talks to: started when
// the player first presses Play (the web version's `unlock()`), and paused and resumed with the
// game. Nothing in here knows of Unity either, so the sounds can be made and listened to without it.
//
// Sound must never be able to stop the game. Until `Start()`, and between `Suspend()` and
// `Resume()`, every call here simply does nothing and `Render` fills its buffer with silence.
//
// Any thread may call any of this, though `Render` is for one thread at a time: the audio
// system's. The sounds go straight to the Synth, which keeps its own counsel; starting and
// stopping is done under a lock.

using System;
using System.Diagnostics;
using Pit.Sim;

namespace Pit.Audio
{
    public sealed class Sfx
    {
        private readonly Synth synth;

        // Everything below is only written with `state` held.
        private readonly object state = new object();
        /// <summary>`Start()` has been called: there is something to resume.</summary>
        private bool started;
        /// <summary>
        /// The game wants sound running: it has been started, and not suspended since. (The audio
        /// thread reads this without the lock, which is why it is volatile.)
        /// </summary>
        private volatile bool running;

        /// <summary>
        /// `sampleRate` is only a first guess: `Render` is told the real one. `seed` settles the
        /// little that is left to chance (the noise, and the pitch of each pulse); zero takes it
        /// from the clock, so that no two runs are quite the same.
        /// </summary>
        public Sfx(double sampleRate = 48000, ulong seed = 0)
        {
            synth = new Synth(sampleRate, seed != 0 ? seed : unchecked((ulong)Stopwatch.GetTimestamp()));
            // Nothing is heard until sound is started, so nothing is taken until then either.
            synth.SetAccepting(false);
        }

        // --- Starting and stopping ---

        /// <summary>Start the audio if it is not running. Safe to call again and again (it is called on every Play).</summary>
        public void Start()
        {
            lock (state)
            {
                started = true;
                running = true;
                synth.SetAccepting(true);
            }
        }

        /// <summary>Stop the audio clock: sounds in flight hang where they are until `Resume()`.</summary>
        public void Suspend()
        {
            lock (state)
            {
                running = false;
                synth.SetAccepting(false);
            }
        }

        /// <summary>Carry on after `Suspend()`. Does nothing if sound was never started.</summary>
        public void Resume()
        {
            lock (state)
            {
                if (!started) return;
                running = true;
                synth.SetAccepting(true);
            }
        }

        /// <summary>0 to 1.</summary>
        public void SetVolume(double v)
        {
            synth.SetVolume(v);
        }

        /// <summary>
        /// The audio thread's one call: fill `data` (`data.Length / channels` frames, the channels
        /// of each side by side, to be played at `sampleRate`) with what comes next. Unity's
        /// OnAudioFilterRead hands over exactly this. Never waits, never allocates. While sound is
        /// not running it is silence, and the Synth is left exactly where it was.
        /// </summary>
        public void Render(float[] data, int channels, int sampleRate)
        {
            if (data == null) return;
            if (!running)
            {
                Array.Clear(data, 0, data.Length);
                return;
            }
            synth.Render(data, channels, sampleRate);
        }

        // --- The listener and the continuous layers ---

        /// <summary>Keep the listener at the camera so positional sounds pan and attenuate.</summary>
        public void SetListener(Vec3 pos, Vec3 fwd)
        {
            synth.SetListener(pos, fwd);
        }

        /// <summary>
        /// Continuous movement sound for gliding, set every frame. Pass zero speed and false to fade
        /// everything out (paused, or not gliding).
        /// </summary>
        public void SetAmbience(double speed, bool skiing, bool boosting)
        {
            synth.SetAmbience(speed, skiing, boosting);
        }

        // --- Weapons ---

        /// <summary>A weapon firing: your own (no position), or someone else's out in the world.</summary>
        /// <summary>`cls` is the class of whoever fired: each class's weapons have their own sound.</summary>
        public void Fire(int weapon, Vec3 at = null, int cls = Classes.Rocket)
        {
            synth.Fire(weapon, at, cls);
        }

        public void Impact(int weapon, Vec3 at, int cls = Classes.Rocket)
        {
            synth.Impact(weapon, at, cls);
        }

        /// <summary>A Heavy's shell coming off something.</summary>
        public void Bounce(Vec3 at, double speed)
        {
            synth.Bounce(at, speed);
        }

        // --- Feedback ---

        /// <summary>Hit confirmation. Bigger hits ring lower, so you can hear damage.</summary>
        public void Hit(double damage)
        {
            synth.Hit(damage);
        }

        public void Kill()
        {
            synth.Kill();
        }

        public void TargetPop(Vec3 at)
        {
            synth.TargetPop(at);
        }

        public void Pain()
        {
            synth.Pain();
        }

        // --- Movement ---

        public void Land(double speed)
        {
            synth.Land(speed);
        }

        /// <summary>The burst: a short rush of air.</summary>
        public void Rush()
        {
            synth.Rush();
        }

        public void Respawn()
        {
            synth.Respawn();
        }

        // --- Battle royale ---

        /// <summary>The ground has started to go: a low horn over a long rumble.</summary>
        public void Collapse()
        {
            synth.Collapse();
        }

        /// <summary>A life gained.</summary>
        public void Life()
        {
            synth.Life();
        }

        /// <summary>A whole team put out, by yours: three rising notes over a low thump.</summary>
        public void Squad()
        {
            synth.Squad();
        }

        /// <summary>Shot down, or over the edge.</summary>
        public void Down()
        {
            synth.Down();
        }

        public void Victory()
        {
            synth.Victory();
        }
    }
}
