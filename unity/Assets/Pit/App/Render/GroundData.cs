// Everything about a map that is drawn from: made once, and slowly (a second or so), so off the
// main thread. Nothing here knows about the graphics card: these are the numbers, and Unity's side
// of things hands them to it.

using System;
using System.Collections.Generic;
using Pit.Sim;

namespace Pit.App
{
    public sealed class GroundData
    {
        public const double BeaconStrength = 1.7;
        public const int BeaconSides = 16;
        public const int PoolSize = 64;

        public readonly MapData Map;
        public readonly GroundMesh Mesh;
        /// <summary>Samples along one side of the terrain, and so of the two textures laid over it.</summary>
        public readonly int Side;
        /// <summary>Four bytes a sample: the normal's x and z, how much sun gets there, how much of a beacon's light.</summary>
        public readonly byte[] Light;
        /// <summary>The colour of the nearest beacon, PoolSize by PoolSize, four bytes each.</summary>
        public readonly byte[] PoolColors;

        // Landmark pillars of light, all in one mesh.
        /// <summary>x, y, z for each vertex.</summary>
        public readonly float[] BeaconPositions;
        /// <summary>For each vertex: 0 at the foot and 1 at the top, then which way the surface faces in x and in z, then nothing.</summary>
        public readonly float[] BeaconShapes;
        /// <summary>r, g, b and nothing for each vertex.</summary>
        public readonly float[] BeaconColors;
        public readonly int[] BeaconIndices;
        /// <summary>What is built on the map, as triangles; null where nothing is.</summary>
        public readonly StructureMesh Structures;

        public int Triangles
        {
            get { return (Mesh.Core.Length + Mesh.Arc.Length / 2) / 3; }
        }

        /// <summary>`progress` is told how far along it is, 0...1.</summary>
        public GroundData(MapData map, Action<double> progress = null)
        {
            Map = map;
            Heightfield t = map.Terrain;
            Side = t.Cells + 1;

            Mesh = new GroundMesh(t.CellSize);
            if (map.Solids != null && map.Solids.Blocks.Count > 0) Structures = new StructureMesh(map.Solids);
            if (progress != null) progress(0.1);

            // Light, baked: the slow part.
            Light = TerrainLight.Bake(t, map, progress == null ? (Action<double>)null : k => progress(0.1 + 0.8 * k));
            if (progress != null) progress(0.9);
            PoolColors = TerrainLight.BakePoolColors(t, map, PoolSize);

            var positions = new List<float>();
            var shapes = new List<float>();
            var colors = new List<float>();
            var indices = new List<int>();
            if (map.Beacons != null)
            {
                foreach (Beacon b in map.Beacons)
                {
                    double foot = t.Height(b.X, b.Z) - 4;
                    int first = positions.Count / 3;
                    for (int row = 0; row < 2; row++)
                    {
                        // (Top row first, the foot row second.)
                        double up = row == 0 ? 1.0 : 0.0;
                        for (int k = 0; k <= BeaconSides; k++)
                        {
                            double a = (double)k / BeaconSides * Math.PI * 2;
                            positions.Add((float)(b.X + Math.Sin(a) * b.Radius));
                            positions.Add((float)(foot + up * b.Height));
                            positions.Add((float)(b.Z + Math.Cos(a) * b.Radius));
                            shapes.Add((float)up);
                            shapes.Add((float)Math.Sin(a));
                            shapes.Add((float)Math.Cos(a));
                            shapes.Add(0);
                            colors.Add((float)(b.Color.R * BeaconStrength));
                            colors.Add((float)(b.Color.G * BeaconStrength));
                            colors.Add((float)(b.Color.B * BeaconStrength));
                            colors.Add(0);
                        }
                    }
                    for (int k = 0; k < BeaconSides; k++)
                    {
                        int a = first + k;
                        int c = first + BeaconSides + 1 + k;
                        indices.Add(a);
                        indices.Add(c);
                        indices.Add(a + 1);
                        indices.Add(c);
                        indices.Add(c + 1);
                        indices.Add(a + 1);
                    }
                }
            }
            BeaconPositions = positions.ToArray();
            BeaconShapes = shapes.ToArray();
            BeaconColors = colors.ToArray();
            BeaconIndices = indices.ToArray();
            if (progress != null) progress(1);
        }
    }
}
