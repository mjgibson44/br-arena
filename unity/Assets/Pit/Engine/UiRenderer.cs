// Draws the HUD and the menus: one mesh of coloured triangles, made afresh every frame from the
// list the interface worked out, and one font.

using System;
using Pit.App;
using UnityEngine;
using UnityEngine.Rendering;

namespace Pit.Engine
{
    /// <summary>
    /// The system's own font, drawn by Unity into a texture a glyph at a time as they are asked for.
    /// </summary>
    public sealed class UnityFont : IUiFont, IDisposable
    {
        private readonly Font font;
        private readonly float baseSize;

        /// <summary>
        /// Set when the texture has been laid out afresh, which moves every glyph in it: what was
        /// worked out with the old places is wrong, and has to be worked out again.
        /// </summary>
        public bool Rebuilt;

        public UnityFont()
        {
            string[] names = Application.platform == RuntimePlatform.WindowsPlayer || Application.platform == RuntimePlatform.WindowsEditor
                ? new[] { "Segoe UI", "Tahoma", "Arial" }
                : new[] { "Helvetica Neue", "Helvetica", "Arial" };
            font = Font.CreateDynamicFontFromOSFont(names, 16);
            baseSize = font.fontSize > 0 ? font.fontSize : 16;
            Font.textureRebuilt += OnRebuilt;
        }

        private void OnRebuilt(Font which)
        {
            if (which == font) Rebuilt = true;
        }

        /// <summary>Where the glyphs are: how much of each pixel a letter covers is in the alpha.</summary>
        public Texture Texture
        {
            get { return font.material != null ? font.material.mainTexture : null; }
        }

        public void Request(string text, int pixelSize, bool bold)
        {
            if (string.IsNullOrEmpty(text)) return;
            font.RequestCharactersInTexture(text, pixelSize, bold ? FontStyle.Bold : FontStyle.Normal);
        }

        public bool Glyph(char c, int pixelSize, bool bold, out UiGlyph glyph)
        {
            glyph = new UiGlyph();
            CharacterInfo info;
            if (!font.GetCharacterInfo(c, out info, pixelSize, bold ? FontStyle.Bold : FontStyle.Normal)) return false;
            // (Unity measures up from the baseline; the interface measures down.)
            glyph.X0 = info.minX;
            glyph.X1 = info.maxX;
            glyph.Y0 = -info.maxY;
            glyph.Y1 = -info.minY;
            glyph.U0 = info.uvTopLeft.x;
            glyph.V0 = info.uvTopLeft.y;
            glyph.U1 = info.uvTopRight.x;
            glyph.V1 = info.uvTopRight.y;
            glyph.U2 = info.uvBottomRight.x;
            glyph.V2 = info.uvBottomRight.y;
            glyph.U3 = info.uvBottomLeft.x;
            glyph.V3 = info.uvBottomLeft.y;
            glyph.Advance = info.advance;
            return info.maxX > info.minX && info.maxY > info.minY;
        }

        public float Ascent(int pixelSize)
        {
            float a = font.ascent;
            return a > 0 ? a * pixelSize / baseSize : pixelSize * 0.8f;
        }

        public float LineHeight(int pixelSize)
        {
            float h = font.lineHeight;
            return h > 0 ? h * pixelSize / baseSize : pixelSize * 1.2f;
        }

        public void Dispose()
        {
            Font.textureRebuilt -= OnRebuilt;
        }
    }

    public sealed class UiRenderer : IDisposable
    {
        private static readonly int FontTexId = Shader.PropertyToID("_PitFontTex");

        // The same as UiVertex, a field at a time.
        private static readonly VertexAttributeDescriptor[] Layout =
        {
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2),
        };

        private const MeshUpdateFlags Quiet = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers;

        private readonly Material material;
        private readonly Mesh mesh;
        private readonly Bounds everywhere = new Bounds(Vector3.zero, new Vector3(1e6f, 1e6f, 1e6f));
        private int vertexRoom;
        private int indexRoom;
        private int indexCount;

        public UiRenderer()
        {
            material = new Material(PitRenderer.LoadShader("Ui"));
            material.name = "interface";
            material.hideFlags = HideFlags.HideAndDontSave;
            mesh = new Mesh();
            mesh.name = "interface";
            mesh.MarkDynamic();
            mesh.bounds = everywhere;
        }

        /// <summary>Take this frame's triangles.</summary>
        public void Upload(DrawList list)
        {
            indexCount = list.IndexCount;
            if (list.VertexCount == 0 || list.IndexCount == 0)
            {
                indexCount = 0;
                return;
            }
            // (The list's arrays only ever grow, and seldom: so then do the mesh's.)
            if (vertexRoom != list.Vertices.Length)
            {
                vertexRoom = list.Vertices.Length;
                mesh.SetVertexBufferParams(vertexRoom, Layout);
            }
            if (indexRoom != list.Indices.Length)
            {
                indexRoom = list.Indices.Length;
                mesh.SetIndexBufferParams(indexRoom, IndexFormat.UInt32);
            }
            mesh.SetVertexBufferData(list.Vertices, 0, 0, list.VertexCount, 0, Quiet);
            mesh.SetIndexBufferData(list.Indices, 0, 0, list.IndexCount, Quiet);
            var part = new SubMeshDescriptor(0, list.IndexCount, MeshTopology.Triangles);
            part.firstVertex = 0;
            part.vertexCount = list.VertexCount;
            part.bounds = everywhere;
            mesh.subMeshCount = 1;
            mesh.SetSubMesh(0, part, Quiet);
        }

        /// <summary>Add to `cmd` the drawing of what was last uploaded, over whatever is already in `target` (which is `widthPx` by `heightPx`).</summary>
        public void Draw(CommandBuffer cmd, RenderTargetIdentifier target, int widthPx, int heightPx, Texture fontTexture)
        {
            if (indexCount == 0) return;
            cmd.SetRenderTarget(target);
            // Pixels, from the top left, y down.
            cmd.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.Ortho(0, widthPx, heightPx, 0, -1, 1));
            if (fontTexture != null) cmd.SetGlobalTexture(FontTexId, fontTexture);
            cmd.DrawMesh(mesh, Matrix4x4.identity, material, 0, 0);
        }

        public void Dispose()
        {
            UnityEngine.Object.Destroy(mesh);
            UnityEngine.Object.Destroy(material);
        }
    }
}
