// What the player is asking for, whatever they are asking with.
//
// Looking is applied the instant the hand moves (not once per simulation tick) so the view never
// lags it; everything else is sampled into a UserCmd each tick. The keyboard and mouse and game
// controllers both end up here: whatever reads the hardware (Unity's side of things) calls the
// methods below, and knows nothing more about the game than that.

using System;
using Pit.Sim;

namespace Pit.App
{
    public enum InputAction
    {
        Pause,
        Respawn,
        Restart,
        /// <summary>Become a class: these four in the order the classes are offered in (Classes.Order).</summary>
        ClassFirst,
        ClassSecond,
        ClassThird,
        ClassFourth,
        /// <summary>The 5 key: as the Gorb, the black hole; otherwise, go up to be the Gorb.</summary>
        ClassFifth,
        /// <summary>Capture the flag and domination: go up to be your team's Gorb, or come down from it.</summary>
        Gorb,
        /// <summary>As the Gorb: turn what is about to be built (a wall, a pad) a quarter of the way round.</summary>
        GorbTurn,
    }

    /// <summary>The keys that are gameplay state: which are held is all that matters.</summary>
    public enum GameKey
    {
        W,
        A,
        S,
        D,
        Up,
        Down,
        Left,
        Right,
        Space,
        ShiftLeft,
        ShiftRight,
        Count,
    }

    /// <summary>A game controller, as last seen.</summary>
    public struct PadState
    {
        /// <summary>Left stick: -1...1, right and forwards positive.</summary>
        public double MoveX, MoveY;
        /// <summary>Right stick: -1...1, right and up positive.</summary>
        public double LookX, LookY;
        public bool Boost, Burst, Fire, Pulse;
    }

    /// <summary>What was pressed on the controller this frame that is not gameplay state.</summary>
    public struct PadPresses
    {
        public bool Menu;
        public bool Respawn;
        /// <summary>A: the main button of whatever is on screen.</summary>
        public bool Confirm;
        /// <summary>B: back.</summary>
        public bool Back;
        /// <summary>The D-pad: 1...4 for the class asked for (up, right, down, left: in the order they are offered in), 0 for none.</summary>
        public int ClassSlot;
    }

    public sealed class GameInput
    {
        private const double PitchLimit = 89 * Math.PI / 180;
        /// <summary>Degrees per mouse count at sensitivity 1.</summary>
        private const double MYaw = 0.022;
        /// <summary>How long a fire press is remembered if the weapon isn't ready yet.</summary>
        private const double AttackBuffer = 0.15;
        /// <summary>A controller's stick at full tilt turns this fast (degrees per second) at the default sensitivity.</summary>
        private const double StickYaw = 230.0;
        private const double StickPitch = 150.0;
        private const double StickDead = 0.14;
        private const double DefaultSensitivity = 2.2;

        public double Yaw;
        public double Pitch;
        /// <summary>True while the game should respond to input.</summary>
        public bool Active;
        /// <summary>
        /// The second trigger is a scope, not a weapon (the game says so, every frame: it is while
        /// you are a Sniper and up). Each press goes to the next of ZoomSteps, and round again.
        /// </summary>
        public bool Scoped;
        public int ZoomStep;
        /// <summary>How many times each step of the scope magnifies.</summary>
        public static readonly double[] ZoomSteps = { 1, 4, 8 };

        /// <summary>How many times the view is to be magnified: the hand turns it that much less far.</summary>
        public double Zoom
        {
            get { return Scoped ? ZoomSteps[ZoomStep] : 1; }
        }
        /// <summary>
        /// The player is their team's Gorb (the game says so, every frame): the mouse moves a cursor
        /// over the map below instead of turning the view, and the buttons use what the Gorb has.
        /// </summary>
        public bool GorbMode;
        /// <summary>Where the Gorb's cursor is on the screen: -1...1 across (left to right) and down (top to bottom).</summary>
        public double CursorX, CursorY;
        /// <summary>How wide the screen is over how high, for moving the cursor as far up as across.</summary>
        public double Aspect = 16.0 / 9.0;
        /// <summary>As the Gorb: the main button was pressed (use what is chosen) or the other (fire the laser), and not yet taken.</summary>
        public bool GorbUse, GorbLaser;
        /// <summary>The controller was the last thing touched (so prompts should name its buttons).</summary>
        public bool UsingPad;
        /// <summary>Keys and buttons that aren't gameplay state.</summary>
        public Action<InputAction> OnAction;

        private readonly GameSettings settings;
        private readonly bool[] held = new bool[(int)GameKey.Count];
        /// <summary>Order keys were pressed in, for last-pressed-wins on opposing directions.</summary>
        private int pressSeq;
        private readonly int[] pressedAt = new int[(int)GameKey.Count];
        private bool fireHeld;
        private bool pulseHeld;
        private double attackBuffer;
        private PadState pad;

        public GameInput(GameSettings settings)
        {
            this.settings = settings;
        }

        public void ReleaseAll()
        {
            for (int i = 0; i < held.Length; i++)
            {
                held[i] = false;
                pressedAt[i] = 0;
            }
            fireHeld = false;
            pulseHeld = false;
            attackBuffer = 0;
            ZoomStep = 0;
            GorbUse = false;
            GorbLaser = false;
            pad = new PadState();
        }

        /// <summary>Called when a shot actually fires, so a buffered press isn't used twice.</summary>
        public void ConsumeAttack()
        {
            attackBuffer = 0;
        }

        public void SetView(double yaw, double pitch)
        {
            Yaw = yaw;
            Pitch = pitch;
        }

        // --- keyboard and mouse ------------------------------------------------------

        public void Key(GameKey key, bool down)
        {
            int k = (int)key;
            if (!down)
            {
                held[k] = false;
                return;
            }
            if (!Active || held[k]) return;
            UsingPad = false;
            held[k] = true;
            pressedAt[k] = ++pressSeq;
        }

        /// <summary>0 is the main button (the blast orb), 1 the other (the repeater).</summary>
        public void MouseButton(int button, bool down)
        {
            if (!Active)
            {
                if (!down)
                {
                    fireHeld = false;
                    pulseHeld = false;
                }
                return;
            }
            UsingPad = false;
            if (GorbMode)
            {
                if (button == 0 && down && !fireHeld) GorbUse = true;
                if (button == 1 && down && !pulseHeld) GorbLaser = true;
                if (button == 0) fireHeld = down;
                else if (button == 1) pulseHeld = down;
                return;
            }
            if (button == 0)
            {
                // (Told every frame while it is held: only the press itself is remembered.)
                if (down && !fireHeld) attackBuffer = AttackBuffer;
                fireHeld = down;
            }
            else if (button == 1)
            {
                if (down && !pulseHeld && Scoped) ZoomStep = (ZoomStep + 1) % ZoomSteps.Length;
                pulseHeld = down;
            }
        }

        /// <summary>The mouse moved by this many counts (right and down positive).</summary>
        public void MouseMoved(double dx, double dy)
        {
            if (!Active) return;
            // A single absurd delta now and then is the cursor being repositioned, not the hand.
            if (Math.Abs(dx) > 3000 || Math.Abs(dy) > 3000) return;
            if (dx == 0 && dy == 0) return;
            UsingPad = false;
            if (GorbMode)
            {
                MoveCursor(dx * CursorPerCount * settings.Data.Sensitivity / DefaultSensitivity, dy * CursorPerCount * settings.Data.Sensitivity / DefaultSensitivity);
                return;
            }
            double s = settings.Data.Sensitivity * MYaw * Math.PI / 180 / Zoom;
            Turn(-dx * s, -dy * s * (settings.Data.InvertY ? -1 : 1));
        }

        /// <summary>How far one mouse count moves the Gorb's cursor, as a part of the screen's height, at the usual sensitivity.</summary>
        private const double CursorPerCount = 0.0022;

        /// <summary>Move the Gorb's cursor (as parts of the screen's height), keeping it on the screen.</summary>
        private void MoveCursor(double dx, double dy)
        {
            CursorX = Math.Max(-1, Math.Min(1, CursorX + dx / Aspect * 2));
            CursorY = Math.Max(-1, Math.Min(1, CursorY + dy * 2));
        }

        private void Turn(double dYaw, double dPitch)
        {
            Yaw += dYaw;
            Pitch += dPitch;
            if (Pitch > PitchLimit) Pitch = PitchLimit;
            else if (Pitch < -PitchLimit) Pitch = -PitchLimit;
            if (Yaw > Math.PI) Yaw -= Math.PI * 2;
            else if (Yaw < -Math.PI) Yaw += Math.PI * 2;
        }

        // --- controller --------------------------------------------------------------

        private static double ShapedLook(double v)
        {
            double m = Math.Abs(v);
            if (m < StickDead) return 0;
            // Fine near the middle, fast at the rim.
            double k = Math.Min(1, (m - StickDead) / (1 - StickDead));
            return (v < 0 ? -1 : 1) * k * (0.35 + 0.65 * k);
        }

        private static double ShapedMove(double v)
        {
            // The stick: all the way over well before the rim, and nothing near the middle.
            double m = Math.Abs(v);
            if (m < StickDead) return 0;
            return (v < 0 ? -1 : 1) * Math.Min(1, (m - StickDead) / (0.85 - StickDead));
        }

        /// <summary>Take the controller's state for this frame, and turn the view by its right stick.</summary>
        public void SetPad(PadState state, double dt)
        {
            if (!Active)
            {
                pad = new PadState();
                return;
            }
            if (GorbMode)
            {
                if (state.Fire && !pad.Fire) GorbUse = true;
                if (state.Pulse && !pad.Pulse) GorbLaser = true;
            }
            else if (state.Fire && !pad.Fire) attackBuffer = AttackBuffer;
            if (state.Pulse && !pad.Pulse && Scoped) ZoomStep = (ZoomStep + 1) % ZoomSteps.Length;
            pad = state;

            double lx = ShapedLook(state.LookX);
            double ly = ShapedLook(state.LookY);
            if (lx != 0 || ly != 0 || Math.Abs(state.MoveX) > 0.3 || Math.Abs(state.MoveY) > 0.3 || state.Boost || state.Fire || state.Pulse || state.Burst) UsingPad = true;
            if (GorbMode)
            {
                // The right stick moves the cursor: across the screen in about a second.
                MoveCursor(lx * dt * 1.2, -ly * dt * 1.2);
            }
            else if (lx != 0 || ly != 0)
            {
                double scale = settings.Data.Sensitivity / DefaultSensitivity * Math.PI / 180 * dt / Zoom;
                Turn(-lx * StickYaw * scale, ly * StickPitch * scale * (settings.Data.InvertY ? -1 : 1));
            }
        }

        // --- sampling ----------------------------------------------------------------

        /// <summary>Sample the current input state into a command for one simulation tick.</summary>
        public void BuildCmd(UserCmd cmd, double dt)
        {
            double forward = Axis(GameKey.W, GameKey.Up, GameKey.S, GameKey.Down);
            double right = Axis(GameKey.D, GameKey.Right, GameKey.A, GameKey.Left);
            if (forward == 0 && right == 0)
            {
                forward = ShapedMove(pad.MoveY);
                right = ShapedMove(pad.MoveX);
            }
            cmd.Forward = forward;
            cmd.Right = right;
            // You are always skiing: there is one movement key, and it is the booster.
            cmd.Ski = true;
            cmd.Boost = held[(int)GameKey.Space] || pad.Boost;
            cmd.Burst = held[(int)GameKey.ShiftLeft] || held[(int)GameKey.ShiftRight] || pad.Burst;
            cmd.Attack = fireHeld || pad.Fire || attackBuffer > 0;
            cmd.Pulse = !Scoped && (pulseHeld || pad.Pulse);
            cmd.Yaw = Yaw;
            cmd.Pitch = Pitch;
            if (attackBuffer > 0) attackBuffer -= dt;
        }

        /// <summary>+1 / -1 / 0 for a pair of opposing directions; the most recent press wins.</summary>
        private double Axis(GameKey posA, GameKey posB, GameKey negA, GameKey negB)
        {
            int pos = Math.Max(HeldSeq(posA), HeldSeq(posB));
            int neg = Math.Max(HeldSeq(negA), HeldSeq(negB));
            if (pos == 0 && neg == 0) return 0;
            return pos > neg ? 1 : -1;
        }

        private int HeldSeq(GameKey key)
        {
            return held[(int)key] ? pressedAt[(int)key] : 0;
        }
    }
}
