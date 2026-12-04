// What a map is: the ground, where things start, and how it is lit.

using System.Collections.Generic;

namespace Pit.Sim
{
    /// <summary>A colour as linear red, green and blue; may go above 1 for light sources.</summary>
    public struct Rgb
    {
        public double R;
        public double G;
        public double B;

        public Rgb(double r, double g, double b)
        {
            R = r;
            G = g;
            B = b;
        }
    }

    /// <summary>A pillar of light used as a landmark (visual only).</summary>
    public sealed class Beacon
    {
        public double X;
        public double Z;
        public Rgb Color;
        public double Height;
        public double Radius;
    }

    /// <summary>
    /// Present on a battle royale map: everyone (the player and every skier in the map's targets)
    /// starts evenly spaced round a circle of this radius, facing in. In teams the player and the
    /// first skiers are one team, the next few the next, and so on.
    /// </summary>
    public sealed class RoyaleDef
    {
        public double Ring;
        /// <summary>Players per team (1 for every player for themselves).</summary>
        public int TeamSize = 1;
        /// <summary>Where the bowl's rim is, from which the edge closes, and how many seconds that takes (the usual, if left out).</summary>
        public double? Rim;
        public double? Close;
        /// <summary>How front-loaded the closing is (see Zone.Curve; steady, if left out).</summary>
        public double? Curve;
    }

    public sealed class MapData
    {
        public string Name;
        /// <summary>The ground.</summary>
        public Heightfield Terrain;
        /// <summary>Radius of the play area about the origin.</summary>
        public double PlayRadius;
        /// <summary>Boosters fade out as you approach this height: the roof of the arena.</summary>
        public double Ceiling;
        public List<SpawnPoint> Spawns;
        public List<TargetDef> Targets;
        /// <summary>Projectiles leaving this box are removed.</summary>
        public Vec3 BoundsMin;
        public Vec3 BoundsMax;
        /// <summary>Null on a deathmatch map.</summary>
        public RoyaleDef Royale;
        /// <summary>Which class the player starts as (see Classes).</summary>
        public int PlayerClass;
        /// <summary>What is built on the ground (see Solids.cs). Null on a map with nothing built on it.</summary>
        public Solids Solids;
        /// <summary>Capture the flag, or domination: see Objectives.cs. Null on any other map.</summary>
        public ObjectiveDef Objective;

        // --- lighting and look (consumed by the renderer; the simulation ignores these) ---
        /// <summary>Unit vector pointing towards the sun.</summary>
        public Vec3 SunDir;
        public Rgb SunColor;
        /// <summary>Light arriving from the open sky.</summary>
        public Rgb SkyColor;
        /// <summary>Floor of light everywhere, standing in for bounced light.</summary>
        public Rgb AmbientColor;
        public List<Beacon> Beacons;

        /// <summary>The same map with other targets in it.</summary>
        public MapData WithTargets(List<TargetDef> targets)
        {
            var m = (MapData)MemberwiseClone();
            m.Targets = targets;
            return m;
        }
    }
}
