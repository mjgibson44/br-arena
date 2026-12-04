// Reads the keyboard, the mouse and whatever controller is plugged in, and tells the game what it
// found. This is all that knows where input comes from: the game's own Input does the rest.
//
//   W A S D or arrows  steer            Mouse         look
//   Space              boost            Left button   blast orb
//   Shift              burst            Right button  pulse repeater (hold)
//   K                  respawn          P or Esc      pause
//   Enter              new match (when one is over)
//   1 2 3 4            class (as the Gorb: what to build; 5, the black hole)
//   G (or 5)           be your team's Gorb, or come down from it (capture the flag, domination)
//   Q                  as the Gorb: turn a wall or a pad round
//
//   Left stick     steer                    Right stick    look
//   L2 or A        boost                    R2             blast orb
//   L1 or X        burst                    R1             pulse repeater (hold)
//   Y              respawn (deathmatch)     Menu           pause

using System;
using System.Text;
using Pit.App;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using InputAction = Pit.App.InputAction;

namespace Pit.Engine
{
    public sealed class PitInput : IDisposable
    {
        /// <summary>A held key starts repeating after this long, and then this often.</summary>
        private const double RepeatDelay = 0.42;
        private const double RepeatEvery = 0.045;

        private readonly StringBuilder typed = new StringBuilder();
        private Keyboard listeningTo;
        private Vector2 lastPointer;
        private bool wasMenu;
        private bool wasY;
        private bool wasA;
        private bool wasB;
        private readonly double[] heldFor = new double[8];
        /// <summary>Mouse movement to throw away: the jump the pointer makes as it is taken or given back.</summary>
        private int skipMoves;

        /// <summary>Is there a controller the game can be played with?</summary>
        public bool PadConnected
        {
            get { return Gamepad.current != null; }
        }

        private void Listen()
        {
            Keyboard k = Keyboard.current;
            if (k == listeningTo) return;
            if (listeningTo != null) listeningTo.onTextInput -= OnText;
            listeningTo = k;
            if (k != null) k.onTextInput += OnText;
        }

        private void OnText(char c)
        {
            // (Only what can be read: the keys that do things come through as keys.)
            if (c >= ' ' && c != 127 && typed.Length < 64) typed.Append(c);
        }

        /// <summary>The pointer has just been taken for looking with, or given back.</summary>
        public void PointerChanged()
        {
            skipMoves = 2;
        }

        // --- the game -----------------------------------------------------------------------

        /// <summary>
        /// Tell the game what is held and how far the mouse has moved. Call once a frame, before the
        /// game's own frame, whether or not it is being played (it needs to hear keys let go).
        /// </summary>
        public void Play(GameInput input, bool playing, bool looking)
        {
            Listen();
            Keyboard k = Keyboard.current;
            if (k != null)
            {
                input.Key(GameKey.W, playing && k.wKey.isPressed);
                input.Key(GameKey.A, playing && k.aKey.isPressed);
                input.Key(GameKey.S, playing && k.sKey.isPressed);
                input.Key(GameKey.D, playing && k.dKey.isPressed);
                input.Key(GameKey.Up, playing && k.upArrowKey.isPressed);
                input.Key(GameKey.Down, playing && k.downArrowKey.isPressed);
                input.Key(GameKey.Left, playing && k.leftArrowKey.isPressed);
                input.Key(GameKey.Right, playing && k.rightArrowKey.isPressed);
                input.Key(GameKey.Space, playing && k.spaceKey.isPressed);
                input.Key(GameKey.ShiftLeft, playing && k.leftShiftKey.isPressed);
                input.Key(GameKey.ShiftRight, playing && k.rightShiftKey.isPressed);
                if (playing && input.OnAction != null)
                {
                    if (k.escapeKey.wasPressedThisFrame || k.pKey.wasPressedThisFrame) input.OnAction(InputAction.Pause);
                    else if (k.kKey.wasPressedThisFrame) input.OnAction(InputAction.Respawn);
                    else if (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame) input.OnAction(InputAction.Restart);
                    else if (k.digit1Key.wasPressedThisFrame || k.numpad1Key.wasPressedThisFrame) input.OnAction(InputAction.ClassFirst);
                    else if (k.digit2Key.wasPressedThisFrame || k.numpad2Key.wasPressedThisFrame) input.OnAction(InputAction.ClassSecond);
                    else if (k.digit3Key.wasPressedThisFrame || k.numpad3Key.wasPressedThisFrame) input.OnAction(InputAction.ClassThird);
                    else if (k.digit4Key.wasPressedThisFrame || k.numpad4Key.wasPressedThisFrame) input.OnAction(InputAction.ClassFourth);
                    else if (k.digit5Key.wasPressedThisFrame || k.numpad5Key.wasPressedThisFrame) input.OnAction(InputAction.ClassFifth);
                    else if (k.gKey.wasPressedThisFrame) input.OnAction(InputAction.Gorb);
                    else if (k.qKey.wasPressedThisFrame) input.OnAction(InputAction.GorbTurn);
                }
            }
            Mouse m = Mouse.current;
            if (m != null)
            {
                input.MouseButton(0, playing && m.leftButton.isPressed);
                input.MouseButton(1, playing && m.rightButton.isPressed);
                Vector2 d = m.delta.ReadValue();
                if (skipMoves > 0)
                {
                    if (d.x != 0 || d.y != 0) skipMoves--;
                }
                else if (playing && looking)
                {
                    // (Unity counts up the screen; the game counts down it.)
                    input.MouseMoved(d.x, -d.y);
                }
            }
        }

        /// <summary>The controller's state now, and what has been pressed on it since the last call.</summary>
        public void Pad(out PadState state, out PadPresses presses)
        {
            state = new PadState();
            presses = new PadPresses();
            Gamepad g = Gamepad.current;
            if (g == null)
            {
                wasMenu = false;
                wasY = false;
                wasA = false;
                wasB = false;
                return;
            }
            Vector2 move = g.leftStick.ReadValue();
            Vector2 look = g.rightStick.ReadValue();
            state.MoveX = move.x;
            state.MoveY = move.y;
            state.LookX = look.x;
            state.LookY = look.y;
            state.Boost = g.leftTrigger.ReadValue() > 0.25f || g.buttonSouth.isPressed;
            state.Burst = g.leftShoulder.isPressed || g.buttonWest.isPressed;
            state.Fire = g.rightTrigger.ReadValue() > 0.25f;
            state.Pulse = g.rightShoulder.isPressed;

            bool menu = g.startButton.isPressed;
            bool y = g.buttonNorth.isPressed;
            bool a = g.buttonSouth.isPressed;
            bool b = g.buttonEast.isPressed;
            presses.Menu = menu && !wasMenu;
            presses.Respawn = y && !wasY;
            presses.Confirm = a && !wasA;
            presses.Back = b && !wasB;
            presses.ClassSlot = g.dpad.up.wasPressedThisFrame ? 1 : g.dpad.right.wasPressedThisFrame ? 2 : g.dpad.down.wasPressedThisFrame ? 3 : g.dpad.left.wasPressedThisFrame ? 4 : 0;
            wasMenu = menu;
            wasY = y;
            wasA = a;
            wasB = b;
        }

        // --- the menus ----------------------------------------------------------------------

        private bool Repeating(int slot, ButtonControl key, double dt)
        {
            if (key == null || !key.isPressed)
            {
                heldFor[slot] = 0;
                return false;
            }
            double before = heldFor[slot];
            heldFor[slot] = before + dt;
            if (before == 0) return true;
            if (heldFor[slot] < RepeatDelay) return false;
            // Once for every RepeatEvery that has gone by since the delay ran out.
            double a = Math.Floor((before - RepeatDelay) / RepeatEvery);
            double b = Math.Floor((heldFor[slot] - RepeatDelay) / RepeatEvery);
            return before < RepeatDelay || b > a;
        }

        /// <summary>What the hands did since the last frame, for the menus. `pointerFree` is false while the mouse is the game's.</summary>
        public UiInput Menus(double dt, bool pointerFree, int heightPx)
        {
            Listen();
            var ui = new UiInput();
            ui.Typed = "";
            ui.Clipboard = "";

            Mouse m = Mouse.current;
            if (m != null && pointerFree)
            {
                Vector2 p = m.position.ReadValue();
                // (Unity measures up from the bottom of the window; the interface measures down from the top.)
                ui.PointerX = p.x;
                ui.PointerY = heightPx - p.y;
                ui.PointerMoved = p != lastPointer;
                lastPointer = p;
                ui.PointerDown = m.leftButton.isPressed;
                ui.PointerPressed = m.leftButton.wasPressedThisFrame;
                ui.PointerReleased = m.leftButton.wasReleasedThisFrame;
                float wheel = m.scroll.ReadValue().y;
                // (A notch is 1 on some machines and 120 on others.)
                if (Mathf.Abs(wheel) >= 20) wheel /= 120f;
                ui.Wheel = Mathf.Clamp(wheel, -4f, 4f);
            }
            else
            {
                ui.PointerX = -1;
                ui.PointerY = -1;
            }

            Keyboard k = Keyboard.current;
            if (k != null)
            {
                ui.Up = Repeating(0, k.upArrowKey, dt);
                ui.Down = Repeating(1, k.downArrowKey, dt);
                ui.Left = Repeating(2, k.leftArrowKey, dt);
                ui.Right = Repeating(3, k.rightArrowKey, dt);
                ui.Backspace = Repeating(4, k.backspaceKey, dt);
                ui.Delete = Repeating(5, k.deleteKey, dt);
                ui.Enter = k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame;
                ui.Escape = k.escapeKey.wasPressedThisFrame;
                ui.Tab = k.tabKey.wasPressedThisFrame;
                ui.Home = k.homeKey.wasPressedThisFrame;
                ui.End = k.endKey.wasPressedThisFrame;
                bool command = k.leftCtrlKey.isPressed || k.rightCtrlKey.isPressed || k.leftCommandKey.isPressed || k.rightCommandKey.isPressed;
                if (command && k.vKey.wasPressedThisFrame)
                {
                    ui.Paste = true;
                    ui.Clipboard = GUIUtility.systemCopyBuffer ?? "";
                    // (The V itself is not text.)
                    typed.Length = 0;
                }
                else if (command)
                {
                    typed.Length = 0;
                }
            }
            if (typed.Length > 0)
            {
                ui.Typed = typed.ToString();
                typed.Length = 0;
            }

            Gamepad g = Gamepad.current;
            if (g != null)
            {
                ui.PadConfirm = g.buttonSouth.wasPressedThisFrame;
                ui.PadBack = g.buttonEast.wasPressedThisFrame;
                Vector2 stick = g.leftStick.ReadValue();
                bool down;
                bool left;
                bool up = Flicked(6, stick.y > 0.6f, stick.y < -0.6f, out down);
                bool right = Flicked(7, stick.x > 0.6f, stick.x < -0.6f, out left);
                ui.PadUp = up || g.dpad.up.wasPressedThisFrame;
                ui.PadDown = down || g.dpad.down.wasPressedThisFrame;
                ui.PadLeft = left || g.dpad.left.wasPressedThisFrame;
                ui.PadRight = right || g.dpad.right.wasPressedThisFrame;
                ui.PadTabLeft = g.leftShoulder.wasPressedThisFrame;
                ui.PadTabRight = g.rightShoulder.wasPressedThisFrame;
            }
            return ui;
        }

        /// <summary>A stick pushed over counts once, as a press, when it gets there. True for the positive way; `negative` for the other.</summary>
        private bool Flicked(int slot, bool positive, bool negative, out bool negativePressed)
        {
            double was = heldFor[slot];
            double now = positive ? 1 : negative ? -1 : 0;
            heldFor[slot] = now;
            negativePressed = now < 0 && was >= 0;
            return now > 0 && was <= 0;
        }

        public void Dispose()
        {
            if (listeningTo != null) listeningTo.onTextInput -= OnText;
            listeningTo = null;
        }
    }
}
