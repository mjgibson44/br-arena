// Draws a frame of the world.
//
// Built for frame rate, and the same way round as the Metal renderer of the Apple version, which
// this is a port of. All the ground, out to the horizon, is two draw calls; everything that is
// simply "a light" is one more; and there are a handful of small ones besides (the sky, the
// beacons, the dust, blast shells, the pools of light under each orb). Nothing is allocated while
// drawing: what changes from frame to frame is copied into buffers that are made once.
//
// None of Unity's own scene machinery is used: there are no game objects for what is in the world,
// no lights, no culling and no sorting. Each frame is a list of draw commands, in the order they
// are to happen, with the game's own camera matrices. What Unity gives us is one graphics API on
// every machine.

using System;
using System.Collections.Generic;
using Pit.App;
using Pit.Sim;
using UnityEngine;
using UnityEngine.Rendering;
using PitCamera = Pit.App.Camera;
using PitEffects = Pit.App.Effects;

namespace Pit.Engine
{
    /// <summary>What the graphics card holds of one map's ground. Make it on the main thread.</summary>
    public sealed class GroundGpu : IDisposable
    {
        public readonly GroundData Data;
        /// <summary>
        /// Submesh 0 is what is always drawn. After it comes one for each wedge of the rest (see
        /// <see cref="Wedge"/>): which of them to draw changes from frame to frame, and this way the
        /// mesh itself never has to.
        /// </summary>
        public readonly Mesh Mesh;
        public readonly Texture2D Heights;
        public readonly Texture2D Light;
        public readonly Texture2D PoolColors;
        /// <summary>Null on a map with no beacons.</summary>
        public readonly Mesh Beacons;
        /// <summary>Null on a map with nothing built on it.</summary>
        public readonly Mesh Structures;

        /// <summary>Which submesh is wedge `i`, counting on round past the last one to the first again.</summary>
        public static int Wedge(int i)
        {
            return 1 + i % GroundMesh.Wedges;
        }

        public GroundGpu(GroundData data)
        {
            Data = data;
            GroundMesh m = data.Mesh;
            var everywhere = new Bounds(Vector3.zero, new Vector3(1e6f, 1e6f, 1e6f));
            const MeshUpdateFlags quiet = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers;

            int count = m.VertexCount;
            var positions = new Vector3[count];
            for (int i = 0; i < count; i++) positions[i] = new Vector3(m.Positions[i * 3], m.Positions[i * 3 + 1], m.Positions[i * 3 + 2]);

            // One list of triangles: the core, then every wedge, once round. (The mesh's own list goes
            // round twice, for those who draw a run of wedges in one go; here each is drawn by itself.)
            int w = GroundMesh.Wedges;
            int arc = m.Starts[w];
            var indices = new int[m.Core.Length + arc];
            Array.Copy(m.Core, 0, indices, 0, m.Core.Length);
            Array.Copy(m.Arc, 0, indices, m.Core.Length, arc);

            Mesh = new Mesh();
            Mesh.name = "ground";
            Mesh.indexFormat = IndexFormat.UInt32;
            Mesh.SetVertices(positions);
            Mesh.SetIndexBufferParams(indices.Length, IndexFormat.UInt32);
            Mesh.SetIndexBufferData(indices, 0, 0, indices.Length, quiet);
            Mesh.subMeshCount = 1 + w;
            Mesh.SetSubMesh(0, Part(0, m.Core.Length, count, everywhere), quiet);
            for (int i = 0; i < w; i++)
            {
                int start = m.Starts[i];
                Mesh.SetSubMesh(Wedge(i), Part(m.Core.Length + start, m.Starts[i + 1] - start, count, everywhere), quiet);
            }
            Mesh.bounds = everywhere;
            Mesh.UploadMeshData(true);

            // Heights, exactly as the simulation has them: the vertex shader reads them one sample at a time.
            int side = data.Side;
            Heights = new Texture2D(side, side, TextureFormat.RFloat, false, true);
            Heights.name = "heights";
            Heights.filterMode = FilterMode.Point;
            Heights.wrapMode = TextureWrapMode.Clamp;
            Heights.SetPixelData(data.Map.Terrain.Heights, 0);
            Heights.Apply(false, true);

            Light = new Texture2D(side, side, TextureFormat.RGBA32, true, true);
            Light.name = "baked light";
            Light.filterMode = FilterMode.Trilinear;
            Light.wrapMode = TextureWrapMode.Clamp;
            Light.anisoLevel = 1;
            Light.SetPixelData(data.Light, 0);
            Light.Apply(true, true);

            PoolColors = new Texture2D(GroundData.PoolSize, GroundData.PoolSize, TextureFormat.RGBA32, false, true);
            PoolColors.name = "beacon colours";
            PoolColors.filterMode = FilterMode.Point;
            PoolColors.wrapMode = TextureWrapMode.Clamp;
            PoolColors.SetPixelData(data.PoolColors, 0);
            PoolColors.Apply(false, true);

            if (data.BeaconIndices.Length > 0)
            {
                int n = data.BeaconPositions.Length / 3;
                var at = new Vector3[n];
                var shapes = new List<Vector4>(n);
                var colors = new List<Vector4>(n);
                for (int i = 0; i < n; i++)
                {
                    at[i] = new Vector3(data.BeaconPositions[i * 3], data.BeaconPositions[i * 3 + 1], data.BeaconPositions[i * 3 + 2]);
                    shapes.Add(new Vector4(data.BeaconShapes[i * 4], data.BeaconShapes[i * 4 + 1], data.BeaconShapes[i * 4 + 2], data.BeaconShapes[i * 4 + 3]));
                    colors.Add(new Vector4(data.BeaconColors[i * 4], data.BeaconColors[i * 4 + 1], data.BeaconColors[i * 4 + 2], data.BeaconColors[i * 4 + 3]));
                }
                Beacons = new Mesh();
                Beacons.name = "beacons";
                Beacons.indexFormat = n > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                Beacons.SetVertices(at);
                Beacons.SetUVs(0, shapes);
                Beacons.SetUVs(1, colors);
                Beacons.SetTriangles(data.BeaconIndices, 0, false);
                Beacons.bounds = everywhere;
                Beacons.UploadMeshData(true);
            }
            if (data.Structures != null) Structures = Built(data.Structures, everywhere);
        }

        internal static Mesh Built(StructureMesh from, Bounds everywhere)
        {
            int n = from.VertexCount;
            var at = new Vector3[n];
            var facing = new Vector3[n];
            var uvs = new List<Vector2>(n);
            var tints = new List<Vector4>(n);
            for (int i = 0; i < n; i++)
            {
                at[i] = new Vector3(from.Positions[i * 3], from.Positions[i * 3 + 1], from.Positions[i * 3 + 2]);
                facing[i] = new Vector3(from.Normals[i * 3], from.Normals[i * 3 + 1], from.Normals[i * 3 + 2]);
                uvs.Add(new Vector2(from.Uvs[i * 2], from.Uvs[i * 2 + 1]));
                tints.Add(new Vector4(from.Tints[i * 4], from.Tints[i * 4 + 1], from.Tints[i * 4 + 2], from.Tints[i * 4 + 3]));
            }
            var mesh = new Mesh();
            mesh.name = "structures";
            mesh.indexFormat = n > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(at);
            mesh.SetNormals(facing);
            mesh.SetUVs(0, uvs);
            mesh.SetUVs(1, tints);
            mesh.SetTriangles(from.Triangles, 0, false);
            mesh.bounds = everywhere;
            mesh.UploadMeshData(true);
            return mesh;
        }

        private static SubMeshDescriptor Part(int start, int indexCount, int vertexCount, Bounds bounds)
        {
            var d = new SubMeshDescriptor(start, indexCount, MeshTopology.Triangles);
            // (Not worked out for us, since we asked for nothing to be: every part may use any vertex.)
            d.firstVertex = 0;
            d.vertexCount = vertexCount;
            d.bounds = bounds;
            return d;
        }

        public void Dispose()
        {
            UnityEngine.Object.Destroy(Mesh);
            UnityEngine.Object.Destroy(Heights);
            UnityEngine.Object.Destroy(Light);
            UnityEngine.Object.Destroy(PoolColors);
            if (Beacons != null) UnityEngine.Object.Destroy(Beacons);
            if (Structures != null) UnityEngine.Object.Destroy(Structures);
        }
    }

    public sealed class PitRenderer : IDisposable
    {
        /// <summary>
        /// Never shade more than roughly a 1440p frame, however dense the display is: frame rate matters
        /// more than pixel count here.
        /// </summary>
        private const double MaxPixels = 2560.0 * 1440.0;
        private const int VeilSegments = 768;
        private const int ShellAround = 40;
        private const int ShellDown = 24;
        private const double FogDensity = 1.0 / 1500.0;
        private const int Samples = 4;
        /// <summary>The sky is drawn this far along the view, as a part of the way to the far plane: behind everything, and just inside it.</summary>
        private const double SkyDepth = 0.9995;

        /// <summary>What an empty frame is: the colour of the night behind everything.</summary>
        public static readonly Color ClearColor = new Color(0x15 / 255f, 0x16 / 255f, 0x1c / 255f, 1f);

        private static readonly int CamPosId = Shader.PropertyToID("_PitCamPos");
        private static readonly int CamRightId = Shader.PropertyToID("_PitCamRight");
        private static readonly int CamUpId = Shader.PropertyToID("_PitCamUp");
        private static readonly int CamFwdId = Shader.PropertyToID("_PitCamFwd");
        private static readonly int SunDirId = Shader.PropertyToID("_PitSunDir");
        private static readonly int SunColorId = Shader.PropertyToID("_PitSunColor");
        private static readonly int SkyColorId = Shader.PropertyToID("_PitSkyColor");
        private static readonly int AmbientId = Shader.PropertyToID("_PitAmbient");
        private static readonly int FogWarmId = Shader.PropertyToID("_PitFogWarm");
        private static readonly int FogCoolId = Shader.PropertyToID("_PitFogCool");
        private static readonly int SkyMidId = Shader.PropertyToID("_PitSkyMid");
        private static readonly int SkyZenithId = Shader.PropertyToID("_PitSkyZenith");
        private static readonly int CollapseId = Shader.PropertyToID("_PitCollapse");
        private static readonly int ClipId = Shader.PropertyToID("_PitClip");
        private static readonly int DustOffsetId = Shader.PropertyToID("_PitDustOffset");
        private static readonly int DustStreakId = Shader.PropertyToID("_PitDustStreak");
        private static readonly int DlPosId = Shader.PropertyToID("_PitDlPos");
        private static readonly int DlColorId = Shader.PropertyToID("_PitDlColor");
        private static readonly int RingPosId = Shader.PropertyToID("_PitRingPos");
        private static readonly int RingColId = Shader.PropertyToID("_PitRingCol");
        private static readonly int HeightTexId = Shader.PropertyToID("_PitHeightTex");
        private static readonly int LightTexId = Shader.PropertyToID("_PitLightTex");
        private static readonly int PoolTexId = Shader.PropertyToID("_PitPoolTex");
        private static readonly int SpritesId = Shader.PropertyToID("_PitSprites");
        private static readonly int PoolsId = Shader.PropertyToID("_PitPools");
        private static readonly int DstBlendId = Shader.PropertyToID("_PitDstBlend");
        private static readonly int ShellPosRadiusId = Shader.PropertyToID("_PitShellPosRadius");
        private static readonly int ShellColorId = Shader.PropertyToID("_PitShellColor");
        private static readonly int BodyPosReachId = Shader.PropertyToID("_PitBodyPosReach");
        private static readonly int BodyTurnId = Shader.PropertyToID("_PitBodyTurn");
        private static readonly int BodyColorId = Shader.PropertyToID("_PitBodyColor");
        private static readonly int BodyFlashId = Shader.PropertyToID("_PitBodyFlash");
        private static readonly int HaloPosId = Shader.PropertyToID("_PitHaloPos");
        private static readonly int HaloColorId = Shader.PropertyToID("_PitHaloColor");
        private static readonly int HaloGlowId = Shader.PropertyToID("_PitHaloGlow");

        private readonly Material ground;
        private readonly Material sky;
        private readonly Material veil;
        private readonly Material beacon;
        private readonly Material pool;
        private readonly Material dust;
        private readonly Material glow;
        private readonly Material body;
        private readonly Material shell;
        private readonly Material solid;
        private readonly Material halo;
        private readonly Material stone;
        /// <summary>The walls the Gorbs have built, for the bots' views they came from, as of that version of them.</summary>
        private Mesh walls;
        private BotViews wallsFor;
        private int wallsVersion;

        private readonly Mesh veilMesh;
        private readonly Mesh sphereMesh;
        private readonly Mesh dustMesh;
        // One for each of the solids a bot can be: see BodyShapes.
        private readonly Mesh[] bodyMeshes;

        private readonly ComputeBuffer glowBuffer;
        private readonly ComputeBuffer bodyBuffer;
        private readonly ComputeBuffer poolBuffer;
        private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();

        private readonly Vector4[] dlPos = new Vector4[PitEffects.TerrainDlights];
        private readonly Vector4[] dlColor = new Vector4[PitEffects.TerrainDlights];
        private readonly Vector4[] ringPos = new Vector4[PitEffects.TerrainRings];
        private readonly Vector4[] ringCol = new Vector4[PitEffects.TerrainRings];

        private readonly Dictionary<GroundData, GroundGpu> grounds = new Dictionary<GroundData, GroundGpu>();
        private RenderTexture target;

        /// <summary>What the world was last drawn into, or null if it never has been.</summary>
        public RenderTexture Target
        {
            get { return target; }
        }

        public static Shader LoadShader(string name)
        {
            var s = Resources.Load<Shader>("PitShaders/" + name);
            if (s == null) throw new InvalidOperationException("The shader PitShaders/" + name + " is missing from the build");
            if (!s.isSupported) throw new InvalidOperationException("This machine's graphics cannot run the shader " + name);
            return s;
        }

        private static Material Make(string shader)
        {
            var m = new Material(LoadShader(shader));
            m.name = shader;
            m.hideFlags = HideFlags.HideAndDontSave;
            return m;
        }

        public PitRenderer()
        {
            ground = Make("Ground");
            sky = Make("Sky");
            veil = Make("Veil");
            beacon = Make("Beacon");
            pool = Make("Pool");
            dust = Make("Dust");
            shell = Make("Shell");
            solid = Make("Body");
            halo = Make("Halo");
            stone = Make("Stone");
            // One shader for every sprite, blended two ways.
            glow = Make("Sprite");
            glow.SetFloat(DstBlendId, (float)BlendMode.One);
            body = Make("Sprite");
            body.SetFloat(DstBlendId, (float)BlendMode.OneMinusSrcAlpha);

            glowBuffer = new ComputeBuffer(PitEffects.AdditiveMax, 32, ComputeBufferType.Structured);
            bodyBuffer = new ComputeBuffer(PitEffects.SolidMax, 32, ComputeBufferType.Structured);
            poolBuffer = new ComputeBuffer(BotViews.MaxPools, 48, ComputeBufferType.Structured);
            glow.SetBuffer(SpritesId, glowBuffer);
            body.SetBuffer(SpritesId, bodyBuffer);
            pool.SetBuffer(PoolsId, poolBuffer);

            var everywhere = new Bounds(Vector3.zero, new Vector3(1e6f, 1e6f, 1e6f));

            // The veil of dust over the break (battle royale): one strip round the whole edge, a unit
            // circle whose vertices find the ground for themselves.
            var veilAt = new Vector3[(VeilSegments + 1) * 2];
            var veilAngle = new Vector2[(VeilSegments + 1) * 2];
            var veilIndex = new int[VeilSegments * 6];
            for (int i = 0; i <= VeilSegments; i++)
            {
                double a = (double)i / VeilSegments * Math.PI * 2;
                for (int row = 0; row < 2; row++)
                {
                    veilAt[i * 2 + row] = new Vector3((float)Math.Cos(a), row, (float)Math.Sin(a));
                    veilAngle[i * 2 + row] = new Vector2((float)a, 0);
                }
                if (i < VeilSegments)
                {
                    int k = i * 2;
                    int o = i * 6;
                    veilIndex[o] = k;
                    veilIndex[o + 1] = k + 1;
                    veilIndex[o + 2] = k + 2;
                    veilIndex[o + 3] = k + 2;
                    veilIndex[o + 4] = k + 1;
                    veilIndex[o + 5] = k + 3;
                }
            }
            veilMesh = new Mesh();
            veilMesh.name = "veil";
            veilMesh.SetVertices(veilAt);
            veilMesh.SetUVs(0, veilAngle);
            veilMesh.SetTriangles(veilIndex, 0, false);
            veilMesh.bounds = everywhere;
            veilMesh.UploadMeshData(true);

            // A unit sphere, for blast shells.
            var sphereAt = new Vector3[(ShellDown + 1) * (ShellAround + 1)];
            var sphereIndex = new List<int>(ShellDown * ShellAround * 6);
            for (int j = 0; j <= ShellDown; j++)
            {
                double v = (double)j / ShellDown * Math.PI;
                for (int i = 0; i <= ShellAround; i++)
                {
                    double u = (double)i / ShellAround * Math.PI * 2;
                    sphereAt[j * (ShellAround + 1) + i] = new Vector3((float)(-Math.Cos(u) * Math.Sin(v)), (float)Math.Cos(v), (float)(Math.Sin(u) * Math.Sin(v)));
                }
            }
            for (int j = 0; j < ShellDown; j++)
            {
                for (int i = 0; i < ShellAround; i++)
                {
                    int a = j * (ShellAround + 1) + i;
                    int b = (j + 1) * (ShellAround + 1) + i;
                    if (j != 0)
                    {
                        sphereIndex.Add(a);
                        sphereIndex.Add(b);
                        sphereIndex.Add(a + 1);
                    }
                    if (j != ShellDown - 1)
                    {
                        sphereIndex.Add(b);
                        sphereIndex.Add(b + 1);
                        sphereIndex.Add(a + 1);
                    }
                }
            }
            sphereMesh = new Mesh();
            sphereMesh.name = "shell";
            sphereMesh.SetVertices(sphereAt);
            sphereMesh.SetTriangles(sphereIndex, 0, false);
            sphereMesh.bounds = everywhere;
            sphereMesh.UploadMeshData(true);

            // The solids the bots are.
            bodyMeshes = new Mesh[BodyShapes.All];
            for (int k = 0; k < bodyMeshes.Length; k++)
            {
                BodyShape shape = BodyShapes.Build(k);
                int count = shape.VertexCount;
                var at = new Vector3[count];
                var facing = new Vector3[count];
                var rim = new Vector2[count];
                for (int i = 0; i < count; i++)
                {
                    at[i] = new Vector3(shape.Positions[i * 3], shape.Positions[i * 3 + 1], shape.Positions[i * 3 + 2]);
                    facing[i] = new Vector3(shape.Normals[i * 3], shape.Normals[i * 3 + 1], shape.Normals[i * 3 + 2]);
                    rim[i] = new Vector2(shape.Rim[i], 0);
                }
                var mesh = new Mesh();
                mesh.name = shape.Name;
                mesh.SetVertices(at);
                mesh.SetNormals(facing);
                mesh.SetUVs(0, rim);
                mesh.SetTriangles(shape.Triangles, 0, false);
                mesh.bounds = everywhere;
                mesh.UploadMeshData(true);
                bodyMeshes[k] = mesh;
            }

            // Dust: a fixed scatter of motes, each a line from its head to its tail.
            var random = new System.Random(20260);
            var seeds = new Vector3[Dust.Motes * 2];
            var ends = new Vector2[Dust.Motes * 2];
            var lines = new int[Dust.Motes * 2];
            for (int i = 0; i < Dust.Motes; i++)
            {
                var s = new Vector3((float)random.NextDouble(), (float)random.NextDouble(), (float)random.NextDouble());
                seeds[i * 2] = s;
                seeds[i * 2 + 1] = s;
                ends[i * 2] = new Vector2(0, 0);
                ends[i * 2 + 1] = new Vector2(1, 0);
                lines[i * 2] = i * 2;
                lines[i * 2 + 1] = i * 2 + 1;
            }
            dustMesh = new Mesh();
            dustMesh.name = "dust";
            dustMesh.SetVertices(seeds);
            dustMesh.SetUVs(0, ends);
            dustMesh.SetIndices(lines, MeshTopology.Lines, 0, false);
            dustMesh.bounds = everywhere;
            dustMesh.UploadMeshData(true);
        }

        /// <summary>
        /// The size, in pixels, to draw the world at for a window of this many pixels on a screen of
        /// `pixelsPerPoint`, at `renderScale` of full resolution.
        /// </summary>
        public static void DrawableSize(int widthPx, int heightPx, double pixelsPerPoint, double renderScale, out int width, out int height)
        {
            double w = Math.Max(1, widthPx);
            double h = Math.Max(1, heightPx);
            // (Never denser than two pixels to the point.)
            double ratio = pixelsPerPoint > 2 ? 2 / pixelsPerPoint : 1;
            double budget = MaxPixels / (w * h * ratio * ratio);
            if (budget < 1) ratio *= Math.Sqrt(budget);
            ratio *= renderScale;
            width = (int)Math.Max(1, Math.Round(w * ratio));
            height = (int)Math.Max(1, Math.Round(h * ratio));
        }

        /// <summary>Hand a map's ground to the graphics card now, rather than in the first frame that draws it.</summary>
        public GroundGpu Prepare(GroundData data)
        {
            GroundGpu g;
            if (!grounds.TryGetValue(data, out g))
            {
                g = new GroundGpu(data);
                grounds[data] = g;
            }
            return g;
        }

        private void Aim(int width, int height)
        {
            if (target != null && target.width == width && target.height == height) return;
            if (target != null)
            {
                target.Release();
                UnityEngine.Object.Destroy(target);
            }
            target = new RenderTexture(width, height, 32, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            target.name = "the world";
            target.filterMode = FilterMode.Bilinear;
            target.wrapMode = TextureWrapMode.Clamp;
            // The bodies have hard edges against the sky, which nothing else here has: each pixel's edge
            // is taken at four points, or they would be drawn in steps.
            target.antiAliasing = Samples;
            target.useMipMap = false;
            target.Create();
        }

        private static Vector4 V(Vec3 v, double w)
        {
            return new Vector4((float)v.X, (float)v.Y, (float)v.Z, (float)w);
        }

        private static Vector4 V(Rgb c, double w)
        {
            return new Vector4((float)c.R, (float)c.G, (float)c.B, (float)w);
        }

        private static Vector4 V(Rgb3 c, double w)
        {
            return new Vector4((float)c.R, (float)c.G, (float)c.B, (float)w);
        }

        private static Vector4 V(Float4 f)
        {
            return new Vector4(f.X, f.Y, f.Z, f.W);
        }

        /// <summary>
        /// Add to `cmd` everything that draws one frame of the world into <see cref="Target"/>, made
        /// `width` by `height` pixels. `time` is seconds of play (it only moves the veil);
        /// `collapseRadius` is how far out the ground ends, or GroundMesh.NoCollapse. `bots` may be null.
        /// With no ground yet, the frame is the night and nothing else.
        /// </summary>
        public void Draw(CommandBuffer cmd, GroundData data, PitCamera camera, double time, double collapseRadius, Dust air, PitEffects effects, BotViews bots, int width, int height)
        {
            Aim(width, height);
            cmd.SetRenderTarget(target);
            cmd.ClearRenderTarget(true, true, ClearColor);
            if (data == null) return;

            GroundGpu g = Prepare(data);
            MapData map = data.Map;
            Heightfield t = map.Terrain;
            double n = data.Side;
            Vec3 eye = camera.Eye;
            Vec3 fwd = camera.Forward;
            Vec3 right = camera.Right;
            Vec3 up = camera.Up;

            // World to eye space: x to the right, y up, looking down -z. (Which is how Unity has it too.)
            var view = new Matrix4x4();
            view.SetRow(0, new Vector4((float)right.X, (float)right.Y, (float)right.Z, (float)-Pit.Sim.V.Dot(right, eye)));
            view.SetRow(1, new Vector4((float)up.X, (float)up.Y, (float)up.Z, (float)-Pit.Sim.V.Dot(up, eye)));
            view.SetRow(2, new Vector4((float)-fwd.X, (float)-fwd.Y, (float)-fwd.Z, (float)Pit.Sim.V.Dot(fwd, eye)));
            view.SetRow(3, new Vector4(0, 0, 0, 1));
            Matrix4x4 proj = Matrix4x4.Perspective((float)(camera.FovY / PitCamera.Deg), (float)camera.Aspect, (float)PitCamera.Near, (float)PitCamera.Far);
            // (After the target is set: which way up the projection goes depends on what is drawn into.)
            cmd.SetViewProjectionMatrices(view, proj);

            // The ground mesh is centred on the eye, in whole steps so its vertices never slide over the heights.
            double snap = data.Mesh.Snap;
            double clipX = Math.Floor(eye.X / snap + 0.5) * snap;
            double clipZ = Math.Floor(eye.Z / snap + 0.5) * snap;
            double azLength = Math.Max(Math.Sqrt(map.SunDir.X * map.SunDir.X + map.SunDir.Z * map.SunDir.Z), 1e-9);
            if (double.IsInfinity(collapseRadius) || collapseRadius > GroundMesh.NoCollapse) collapseRadius = GroundMesh.NoCollapse;

            cmd.SetGlobalVector(CamPosId, V(eye, time));
            cmd.SetGlobalVector(CamRightId, V(right, camera.TanHalfX));
            cmd.SetGlobalVector(CamUpId, V(up, camera.TanHalfY));
            cmd.SetGlobalVector(CamFwdId, V(fwd, FogDensity));
            cmd.SetGlobalVector(SunDirId, V(map.SunDir, t.Origin));
            cmd.SetGlobalVector(SunColorId, V(map.SunColor, 1 / t.CellSize));
            cmd.SetGlobalVector(SkyColorId, V(map.SkyColor, n));
            // Texel centres sit exactly on the height samples.
            cmd.SetGlobalVector(AmbientId, V(map.AmbientColor, 1 / (n * t.CellSize)));
            cmd.SetGlobalVector(FogWarmId, V(Dusk.HorizonWarm, (0.5 - t.Origin / t.CellSize) / n));
            cmd.SetGlobalVector(FogCoolId, V(Dusk.HorizonCool, effects.LightCount));
            cmd.SetGlobalVector(SkyMidId, V(Dusk.Mid, effects.RingCount));
            cmd.SetGlobalVector(SkyZenithId, V(Dusk.Zenith, Dust.Box));
            cmd.SetGlobalVector(CollapseId, new Vector4((float)collapseRadius, (float)(1 / t.CollapseWidth), (float)t.CollapseDepth, (float)(PitCamera.Far * SkyDepth)));
            cmd.SetGlobalVector(ClipId, new Vector4((float)clipX, (float)clipZ, (float)(map.SunDir.X / azLength), (float)(map.SunDir.Z / azLength)));
            cmd.SetGlobalVector(DustOffsetId, new Vector4(air.OffsetX, air.OffsetY, air.OffsetZ, air.Strength));
            cmd.SetGlobalVector(DustStreakId, new Vector4(air.StreakX, air.StreakY, air.StreakZ, 0));
            for (int i = 0; i < PitEffects.TerrainDlights; i++)
            {
                dlPos[i] = V(effects.LightPos[i]);
                dlColor[i] = V(effects.LightColor[i]);
            }
            for (int i = 0; i < PitEffects.TerrainRings; i++)
            {
                ringPos[i] = V(effects.RingPos[i]);
                ringCol[i] = V(effects.RingCol[i]);
            }
            cmd.SetGlobalVectorArray(DlPosId, dlPos);
            cmd.SetGlobalVectorArray(DlColorId, dlColor);
            cmd.SetGlobalVectorArray(RingPosId, ringPos);
            cmd.SetGlobalVectorArray(RingColId, ringCol);
            cmd.SetGlobalTexture(HeightTexId, g.Heights);
            cmd.SetGlobalTexture(LightTexId, g.Light);
            cmd.SetGlobalTexture(PoolTexId, g.PoolColors);

            Matrix4x4 here = Matrix4x4.identity;

            // The ground: what is always drawn, then only the part of the rest the view can take in.
            cmd.DrawMesh(g.Mesh, here, ground, 0, 0);
            int first;
            int wedges;
            GroundMesh.AimWedges(camera.Yaw, camera.Pitch, camera.FovY, camera.Aspect, out first, out wedges);
            for (int i = 0; i < wedges; i++) cmd.DrawMesh(g.Mesh, here, ground, GroundGpu.Wedge(first + i), 0);

            // What is built on it: solid, like the ground, and drawn with it.
            if (g.Structures != null) cmd.DrawMesh(g.Structures, here, stone, 0, 0);
            // ...and what the Gorbs have built since the match began, made again whenever that changes.
            if (bots != null && (bots != wallsFor || bots.WallsVersion != wallsVersion))
            {
                if (walls != null) UnityEngine.Object.Destroy(walls);
                walls = null;
                wallsFor = bots;
                wallsVersion = bots.WallsVersion;
                if (bots.Walls.Blocks.Count > 0) walls = GroundGpu.Built(new StructureMesh(bots.Walls), new Bounds(Vector3.zero, Vector3.one * 100000));
            }
            if (walls != null && bots == wallsFor) cmd.DrawMesh(walls, here, stone, 0, 0);

            // The sky, wherever the ground left a gap.
            cmd.DrawProcedural(here, sky, 0, MeshTopology.Triangles, 3, 1);

            // Battle royale: lit dust standing over the edge of what is left.
            if (collapseRadius < GroundMesh.NoCollapse && collapseRadius > 0) cmd.DrawMesh(veilMesh, here, veil, 0, 0);

            // The bots: each one's glow and then the solid itself, which covers the middle of it; and
            // furthest first, so that a nearer one's glow falls across a further one's body. They are
            // the only things here besides the ground that hide what is behind them, so they come
            // before every light that might be either side of one.
            int solids = bots != null ? Math.Min(bots.BodyCount, bots.Bodies.Length) : 0;
            for (int i = 0; i < solids; i++)
            {
                BodyInstance b = bots.Bodies[i];
                var middle = new Vector4(b.PosReach.X, b.PosReach.Y, b.PosReach.Z, 1);
                var colour = new Vector4(b.Color.X, b.Color.Y, b.Color.Z, b.Color.W);
                block.SetVector(HaloPosId, middle);
                block.SetVector(HaloColorId, colour);
                block.SetVector(HaloGlowId, V(b.Glow));
                cmd.DrawProcedural(here, halo, 0, MeshTopology.Triangles, 12, 1, block);
                block.SetVector(BodyPosReachId, V(b.PosReach));
                block.SetVector(BodyTurnId, V(b.Turn));
                block.SetVector(BodyColorId, colour);
                block.SetVector(BodyFlashId, new Vector4(b.Flash, 0, 0, 0));
                cmd.DrawMesh(bodyMeshes[b.Shape >= 0 && b.Shape < bodyMeshes.Length ? b.Shape : BodyShapes.Round], here, solid, 0, 0, block);
            }

            if (g.Beacons != null) cmd.DrawMesh(g.Beacons, here, beacon, 0, 0);

            // Pools of light on the sand under each orb, drawn a hair above it.
            int poolCount = bots != null ? Math.Min(bots.PoolCount, BotViews.MaxPools) : 0;
            if (poolCount > 0)
            {
                poolBuffer.SetData(bots.Pools, 0, 0, poolCount);
                cmd.DrawProcedural(here, pool, 0, MeshTopology.Triangles, poolCount * 6, 1);
            }

            cmd.DrawMesh(dustMesh, here, dust, 0, 0);

            // Bodies drawn the old way, as flat shapes (BotViews.Flat), so that each keeps its colour whatever is behind it.
            int bodies = Math.Min(effects.Solid.InstanceCount, PitEffects.SolidMax);
            if (bodies > 0)
            {
                bodyBuffer.SetData(effects.Solid.Instances, 0, 0, bodies);
                cmd.DrawProcedural(here, body, 0, MeshTopology.Triangles, bodies * 6, 1);
            }

            for (int i = 0; i < effects.ShellCount; i++)
            {
                block.SetVector(ShellPosRadiusId, V(effects.ShellInstances[i].PosRadius));
                block.SetVector(ShellColorId, V(effects.ShellInstances[i].Color));
                cmd.DrawMesh(sphereMesh, here, shell, 0, 0, block);
            }

            // And everything that is simply a light, in one call.
            int glows = Math.Min(effects.Additive.InstanceCount, PitEffects.AdditiveMax);
            if (glows > 0)
            {
                glowBuffer.SetData(effects.Additive.Instances, 0, 0, glows);
                cmd.DrawProcedural(here, glow, 0, MeshTopology.Triangles, glows * 6, 1);
            }
        }

        /// <summary>Let go of a ground that will not be drawn again.</summary>
        public void Forget(GroundData data)
        {
            GroundGpu g;
            if (data != null && grounds.TryGetValue(data, out g))
            {
                grounds.Remove(data);
                g.Dispose();
            }
        }

        public void Dispose()
        {
            foreach (GroundGpu g in grounds.Values) g.Dispose();
            grounds.Clear();
            glowBuffer.Release();
            bodyBuffer.Release();
            poolBuffer.Release();
            if (target != null)
            {
                target.Release();
                UnityEngine.Object.Destroy(target);
                target = null;
            }
            UnityEngine.Object.Destroy(veilMesh);
            UnityEngine.Object.Destroy(sphereMesh);
            UnityEngine.Object.Destroy(dustMesh);
            foreach (Mesh m in bodyMeshes) UnityEngine.Object.Destroy(m);
            Material[] all = { ground, sky, veil, beacon, pool, dust, glow, body, shell, solid, halo, stone };
            foreach (Material m in all) UnityEngine.Object.Destroy(m);
        }
    }
}
