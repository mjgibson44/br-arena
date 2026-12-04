// What the interface and whatever draws it say to each other.
//
// Everything on screen that is not the world itself (the HUD, the menus) is worked out here, in plain
// C#, as one list of triangles a frame. The engine's part is small: fill in a UiInput, hand over a
// font, and draw the list with one mesh and one shader that does nothing clever. These shapes are
// that agreement; both sides are written against them, so they do not change.

using System;
using System.Runtime.InteropServices;

namespace Pit.App
{
    /// <summary>
    /// One corner of a triangle. X and Y are in pixels from the top left of the screen, y down; Z is
    /// always 0. Color is four bytes, in memory order red, green, blue, alpha: straight (not
    /// premultiplied) and as displayed (no conversion to or from linear light anywhere). U below zero
    /// means "no texture": the pixel is just the colour. Otherwise (U, V) is a place in the font's
    /// atlas, and the pixel is the colour with its alpha multiplied by the atlas's.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct UiVertex
    {
        public float X, Y, Z;
        public uint Color;
        public float U, V;
    }

    /// <summary>Triangles, to be drawn in order and blended over what is already there.</summary>
    public sealed class DrawList
    {
        public UiVertex[] Vertices = new UiVertex[8192];
        public int VertexCount;
        public int[] Indices = new int[24576];
        public int IndexCount;

        public void Clear()
        {
            VertexCount = 0;
            IndexCount = 0;
        }

        /// <summary>Make room for this many more of each. (The arrays only ever grow: after the first few frames, nothing is allocated.)</summary>
        public void Reserve(int vertices, int indices)
        {
            if (VertexCount + vertices > Vertices.Length)
            {
                int size = Vertices.Length * 2;
                while (size < VertexCount + vertices) size *= 2;
                Array.Resize(ref Vertices, size);
            }
            if (IndexCount + indices > Indices.Length)
            {
                int size = Indices.Length * 2;
                while (size < IndexCount + indices) size *= 2;
                Array.Resize(ref Indices, size);
            }
        }
    }

    /// <summary>One character of a font, at one size.</summary>
    public struct UiGlyph
    {
        /// <summary>The quad, in pixels relative to the pen position on the baseline, y down (Y0 is the top, and negative).</summary>
        public float X0, Y0, X1, Y1;
        /// <summary>Where in the atlas the quad's top-left, top-right, bottom-right and bottom-left corners are (a glyph can lie on its side there).</summary>
        public float U0, V0, U1, V1, U2, V2, U3, V3;
        /// <summary>How far the pen moves on, in pixels.</summary>
        public float Advance;
    }

    public interface IUiFont
    {
        /// <summary>Called for every string, every frame, before its glyphs are asked for.</summary>
        void Request(string text, int pixelSize, bool bold);

        /// <summary>False: nothing to draw (a space, say), but the pen still moves on by glyph.Advance.</summary>
        bool Glyph(char c, int pixelSize, bool bold, out UiGlyph glyph);

        float Ascent(int pixelSize);
        float LineHeight(int pixelSize);
    }

    /// <summary>What the player's hands did since the last frame. Filled in by the engine's side, once a frame.</summary>
    public struct UiInput
    {
        /// <summary>Where the pointer is, in pixels from the top left.</summary>
        public float PointerX, PointerY;
        public bool PointerDown, PointerPressed, PointerReleased;
        public bool PointerMoved;
        /// <summary>Notches of the wheel this frame: positive scrolls towards the top of a list.</summary>
        public float Wheel;
        /// <summary>Characters typed this frame ("" if none).</summary>
        public string Typed;
        /// <summary>Pressed this frame (with key repeat where it makes sense).</summary>
        public bool Up, Down, Left, Right, Enter, Escape, Tab, Backspace, Delete, Home, End;
        /// <summary>A controller's buttons, pressed this frame.</summary>
        public bool PadConfirm, PadBack, PadUp, PadDown, PadLeft, PadRight, PadTabLeft, PadTabRight;
        public bool Paste;
        public string Clipboard;
    }
}
