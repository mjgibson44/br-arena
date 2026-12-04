// Player-adjustable options, kept in a small text file between runs.

using System;
using System.Globalization;
using System.IO;
using System.Text;
using Pit.Sim;

namespace Pit.App
{
    public enum CrosshairStyle
    {
        Cross,
        Dot,
        Circle,
    }

    /// <summary>Allowed range and step for one of the numeric settings.</summary>
    public struct SettingRange
    {
        public readonly double Min;
        public readonly double Max;
        public readonly double Step;

        public SettingRange(double min, double max, double step)
        {
            Min = min;
            Max = max;
            Step = step;
        }

        public double Fit(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return Min;
            return v < Min ? Min : v > Max ? Max : v;
        }

        public static readonly SettingRange Sensitivity = new SettingRange(0.2, 8.0, 0.05);
        public static readonly SettingRange Fov = new SettingRange(70.0, 130.0, 1.0);
        public static readonly SettingRange Volume = new SettingRange(0.0, 1.0, 0.01);
        public static readonly SettingRange RenderScale = new SettingRange(0.5, 1.0, 0.05);
        public static readonly SettingRange CrosshairSize = new SettingRange(0.5, 2.5, 0.1);
    }

    public sealed class SettingsData
    {
        /// <summary>Which game the Play button starts.</summary>
        public GameMode Mode = GameMode.Deathmatch;
        /// <summary>Which class you play (see Pit.Sim.Classes).</summary>
        public int Class = Classes.Rocket;
        /// <summary>In capture the flag and domination, start as your team's Gorb (see Sim/Gorb.cs). `Class` is still what you are on the ground.</summary>
        public bool Gorb;
        /// <summary>
        /// Quake-style: degrees turned = mouse counts x 0.022 x sensitivity. A controller's stick
        /// turns in proportion.
        /// </summary>
        public double Sensitivity = 2.2;
        public bool InvertY;
        /// <summary>Quake-style field of view: horizontal degrees on a 4:3 screen. Wider screens see more.</summary>
        public double Fov = 100.0;
        /// <summary>0...1</summary>
        public double Volume = 0.7;
        public bool ShowFps;
        /// <summary>Hard bots: they shoot a lot more and hit a lot more. Off is the regular game.</summary>
        public bool HardBots;
        public CrosshairStyle CrosshairStyle = CrosshairStyle.Cross;
        /// <summary>0xRRGGBB</summary>
        public uint CrosshairColor = 0x7dff8a;
        public double CrosshairSize = 1.0;
        /// <summary>Fraction of full resolution to draw at (the most, when the resolution is automatic).</summary>
        public double RenderScale = 1.0;
        /// <summary>Lower the resolution as needed to hold the best frame rate the display can show.</summary>
        public bool AutoScale = true;
        /// <summary>The whole screen, or a window.</summary>
        public bool Fullscreen = true;
        /// <summary>Wait for the display before showing each frame (no tearing), or show it the moment it is drawn.</summary>
        public bool VSync = true;
        /// <summary>What other people see you called online ('' for nothing: then you are "Player 2" and the like).</summary>
        public string Name = "";
        /// <summary>The server last typed in on the Multiplayer tab ('' for none yet).</summary>
        public string Server = "";

        public SettingsData Clone()
        {
            return (SettingsData)MemberwiseClone();
        }

        public bool Same(SettingsData o)
        {
            return Mode == o.Mode && Class == o.Class && Gorb == o.Gorb && Sensitivity == o.Sensitivity && InvertY == o.InvertY && Fov == o.Fov && Volume == o.Volume && ShowFps == o.ShowFps
                && HardBots == o.HardBots && CrosshairStyle == o.CrosshairStyle && CrosshairColor == o.CrosshairColor && CrosshairSize == o.CrosshairSize
                && RenderScale == o.RenderScale && AutoScale == o.AutoScale && Fullscreen == o.Fullscreen && VSync == o.VSync && Name == o.Name && Server == o.Server;
        }

        /// <summary>
        /// Only within the ranges the menu offers: a zero field of view from a hand-edited or outdated
        /// save would break the maths downstream.
        /// </summary>
        public void Clamp()
        {
            Sensitivity = SettingRange.Sensitivity.Fit(Sensitivity);
            Fov = SettingRange.Fov.Fit(Fov);
            Volume = SettingRange.Volume.Fit(Volume);
            RenderScale = SettingRange.RenderScale.Fit(RenderScale);
            CrosshairSize = SettingRange.CrosshairSize.Fit(CrosshairSize);
            CrosshairColor &= 0xffffff;
            if (!Classes.Is(Class)) Class = Classes.Rocket;
            if (Name == null) Name = "";
            if (Server == null) Server = "";
            if (Name.Length > 16) Name = Name.Substring(0, 16);
            if (Server.Length > 80) Server = Server.Substring(0, 80);
        }
    }

    /// <summary>
    /// The settings, and where they are kept. Whoever changes anything in <see cref="Data"/> calls
    /// <see cref="Commit"/> afterwards: that is what saves it and has it take effect.
    /// </summary>
    public sealed class GameSettings
    {
        public readonly SettingsData Data;
        /// <summary>A setting changed: apply it live.</summary>
        public Action OnChange;

        private readonly string path;
        private SettingsData saved;

        /// <summary>`path`: the file they are kept in, or null to keep them nowhere (a test).</summary>
        public GameSettings(string path = null)
        {
            this.path = path;
            Data = new SettingsData();
            Load();
            Data.Clamp();
            saved = Data.Clone();
        }

        public HudSettings Hud
        {
            get
            {
                var h = new HudSettings();
                h.CrosshairStyle = Data.CrosshairStyle;
                h.CrosshairColor = Data.CrosshairColor;
                h.CrosshairSize = Data.CrosshairSize;
                h.ShowFps = Data.ShowFps;
                return h;
            }
        }

        /// <summary>Something in Data was changed: keep it, and say so.</summary>
        public void Commit()
        {
            Data.Clamp();
            if (Data.Same(saved)) return;
            saved = Data.Clone();
            Save();
            if (OnChange != null) OnChange();
        }

        // One "name=value" to a line. Only what is there and makes sense is taken from a save:
        // anything else keeps its default.
        private void Load()
        {
            if (path == null) return;
            string[] lines;
            try
            {
                if (!File.Exists(path)) return;
                lines = File.ReadAllLines(path, Encoding.UTF8);
            }
            catch (Exception)
            {
                return;
            }
            CultureInfo inv = CultureInfo.InvariantCulture;
            foreach (string line in lines)
            {
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim();
                string v = line.Substring(eq + 1);
                double d;
                bool isNumber = double.TryParse(v, NumberStyles.Float, inv, out d);
                bool b = v == "true";
                switch (key)
                {
                    case "mode":
                        GameMode mode;
                        if (Modes.TryParse(v, out mode)) Data.Mode = mode;
                        break;
                    case "class":
                        if (Classes.Parse(v) >= 0) Data.Class = Classes.Parse(v);
                        break;
                    case "gorb": Data.Gorb = b; break;
                    case "sensitivity": if (isNumber) Data.Sensitivity = d; break;
                    case "invertY": Data.InvertY = b; break;
                    case "fov": if (isNumber) Data.Fov = d; break;
                    case "volume": if (isNumber) Data.Volume = d; break;
                    case "showFps": Data.ShowFps = b; break;
                    case "hardBots": Data.HardBots = b; break;
                    case "crosshairStyle":
                        if (v == "cross") Data.CrosshairStyle = CrosshairStyle.Cross;
                        else if (v == "dot") Data.CrosshairStyle = CrosshairStyle.Dot;
                        else if (v == "circle") Data.CrosshairStyle = CrosshairStyle.Circle;
                        break;
                    case "crosshairColor": if (isNumber && d >= 0 && d <= 0xffffff) Data.CrosshairColor = (uint)d; break;
                    case "crosshairSize": if (isNumber) Data.CrosshairSize = d; break;
                    case "renderScale": if (isNumber) Data.RenderScale = d; break;
                    case "autoScale": Data.AutoScale = b; break;
                    case "fullscreen": Data.Fullscreen = b; break;
                    case "vsync": Data.VSync = b; break;
                    case "name": Data.Name = v; break;
                    case "server": Data.Server = v; break;
                }
            }
        }

        private void Save()
        {
            if (path == null) return;
            CultureInfo inv = CultureInfo.InvariantCulture;
            SettingsData s = Data;
            var sb = new StringBuilder();
            sb.Append("mode=").Append(Modes.Name(s.Mode)).Append('\n');
            sb.Append("class=").Append(Classes.Keys[Classes.Is(s.Class) ? s.Class : Classes.Rocket]).Append('\n');
            sb.Append("gorb=").Append(s.Gorb ? "true" : "false").Append('\n');
            sb.Append("sensitivity=").Append(s.Sensitivity.ToString("R", inv)).Append('\n');
            sb.Append("invertY=").Append(s.InvertY ? "true" : "false").Append('\n');
            sb.Append("fov=").Append(s.Fov.ToString("R", inv)).Append('\n');
            sb.Append("volume=").Append(s.Volume.ToString("R", inv)).Append('\n');
            sb.Append("showFps=").Append(s.ShowFps ? "true" : "false").Append('\n');
            sb.Append("hardBots=").Append(s.HardBots ? "true" : "false").Append('\n');
            sb.Append("crosshairStyle=").Append(s.CrosshairStyle == CrosshairStyle.Dot ? "dot" : s.CrosshairStyle == CrosshairStyle.Circle ? "circle" : "cross").Append('\n');
            sb.Append("crosshairColor=").Append(s.CrosshairColor.ToString(inv)).Append('\n');
            sb.Append("crosshairSize=").Append(s.CrosshairSize.ToString("R", inv)).Append('\n');
            sb.Append("renderScale=").Append(s.RenderScale.ToString("R", inv)).Append('\n');
            sb.Append("autoScale=").Append(s.AutoScale ? "true" : "false").Append('\n');
            sb.Append("fullscreen=").Append(s.Fullscreen ? "true" : "false").Append('\n');
            sb.Append("vsync=").Append(s.VSync ? "true" : "false").Append('\n');
            sb.Append("name=").Append(s.Name.Replace("\n", " ").Replace("\r", " ")).Append('\n');
            sb.Append("server=").Append(s.Server.Replace("\n", " ").Replace("\r", " ")).Append('\n');
            try
            {
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception)
            {
                // Nowhere to keep them: they still hold for this run.
            }
        }
    }
}
