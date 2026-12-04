// The menu: what it is showing, and what its buttons do. How it looks is in MenuView.

using System;
using Pit.Sim;

namespace Pit.App
{
    /// <summary>The tabs along the top of the menu.</summary>
    public enum MenuTab
    {
        /// <summary>The match under way (only while there is one).</summary>
        Match,
        Play,
        Settings,
    }

    public sealed class MenuModel
    {
        /// <summary>What the Settings tab changes, and where the chosen mode is kept.</summary>
        public readonly GameSettings Settings;

        public bool Visible;
        /// <summary>How far along building the arena is (0...1), or null once it is built.</summary>
        public double? Loading;
        /// <summary>A match is under way behind the menu...</summary>
        public bool Paused;
        /// <summary>...in this mode...</summary>
        public GameMode SessionMode = GameMode.Deathmatch;
        /// <summary>...and it is decided, or over for you.</summary>
        public bool SessionOver;
        public MenuTab Tab = MenuTab.Play;
        /// <summary>A line along the bottom of the card, when there is something to say: that the arena could not be built.</summary>
        public string Note = "";
        /// <summary>How the match ended for you, in a headline and a line under it.</summary>
        public string ResultTitle = "";
        public string ResultSub = "";
        public MatchStats Stats { get; private set; }
        public bool PadConnected;

        /// <summary>Play in the chosen mode, or carry on with the match behind the menu.</summary>
        public Action OnPlay;
        /// <summary>Start again from scratch in the chosen mode, and play.</summary>
        public Action OnNewMatch;
        /// <summary>Give up the match in progress, and go back to choosing one.</summary>
        public Action OnLeave;
        /// <summary>Close the game.</summary>
        public Action OnQuit;

        /// <summary>
        /// It has only just come up. The press that brought it (Esc, as a rule) is not also a press on
        /// it: whoever draws it lets one frame go by before listening for Esc and Enter.
        /// </summary>
        internal bool Fresh;

        public MenuModel(GameSettings settings)
        {
            Settings = settings;
        }

        public static string ModeTitle(GameMode mode)
        {
            switch (mode)
            {
                case GameMode.Royale: return "Solo Royale";
                case GameMode.Teams: return "Team Royale";
                case GameMode.Duos: return "Duos";
                case GameMode.Ctf: return "Capture the Flag";
                case GameMode.Domination: return "Domination";
                default: return "Deathmatch";
            }
        }

        public void Show(bool paused, GameMode mode = GameMode.Deathmatch, bool over = false)
        {
            Paused = paused;
            SessionMode = mode;
            SessionOver = over;
            Tab = paused ? MenuTab.Match : MenuTab.Play;
            Visible = true;
            Fresh = true;
        }

        public void Hide()
        {
            Visible = false;
        }

        /// <summary>How the match went, to show on its tab. All null for nothing to show.</summary>
        public void SetResult(string title, string sub, MatchStats stats)
        {
            Stats = stats;
            ResultTitle = title ?? "";
            ResultSub = sub ?? "";
        }

        /// <summary>The main button of whatever is showing (Enter, or a controller's A). False if there is none.</summary>
        public bool Primary()
        {
            if (!Visible || Loading != null) return false;
            if (Tab == MenuTab.Match && SessionOver)
            {
                if (OnNewMatch != null) OnNewMatch();
                return true;
            }
            if (Tab != MenuTab.Settings)
            {
                if (OnPlay != null) OnPlay();
                return true;
            }
            return false;
        }

        /// <summary>
        /// Esc, or a controller's B: out of the settings, or back into the match. False if there was
        /// nowhere to go back to.
        /// </summary>
        public bool Back()
        {
            if (!Visible) return false;
            if (Tab == MenuTab.Settings)
            {
                Tab = Paused ? MenuTab.Match : MenuTab.Play;
                return true;
            }
            if (Paused && !SessionOver)
            {
                if (OnPlay != null) OnPlay();
                return true;
            }
            return false;
        }
    }
}
