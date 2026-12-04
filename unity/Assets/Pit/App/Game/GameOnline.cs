// Playing online: not in yet.
//
// This first version is the single-player game, the same as the Mac app. The game loop already
// asks the questions an online match needs answered (is the match on screen the server's? what did
// it say this frame?), and for now the answer to every one of them is "there is no such match".
// The beginnings of the network code are in Assets/Pit/Net, which is left out of the build until
// it is finished (it is only compiled when PIT_ONLINE is defined).

using Pit.Sim;

namespace Pit.App
{
    public sealed partial class Game
    {
        /// <summary>Not online at all: neither in a match nor waiting for one.</summary>
        private bool OnlineOff
        {
            get { return true; }
        }

        /// <summary>In a match on a server (whether or not the menu is up over it).</summary>
        private bool OnlinePlaying
        {
            get { return false; }
        }

        /// <summary>The match on screen is a server's: it goes on whatever this machine is doing.</summary>
        private bool NetLive
        {
            get { return false; }
        }

        private void WireOnline()
        {
        }

        /// <summary>Once a frame, whatever is on screen: hear what the server has said.</summary>
        private void OnlineFrame(double now)
        {
        }

        /// <summary>Before, during and after the ticks of a frame of a server's match.</summary>
        private void NetBefore(double dt)
        {
        }

        private void NetTick(UserCmd cmd)
        {
        }

        private void NetAfter()
        {
        }

        /// <summary>Whatever is left of a correction to where you are, being eased away: added to the eye.</summary>
        private void NetOffset(Vec3 eye)
        {
        }

        /// <summary>Ask for another match.</summary>
        private void NetAgain()
        {
        }

        /// <summary>With no bots, a seat nobody is in is nobody.</summary>
        private bool NetSeatEmpty(int id)
        {
            return false;
        }

        /// <summary>Call the people among the bots by their names.</summary>
        private void NamePeople()
        {
            people.Clear();
        }

        /// <summary>What you are called online.</summary>
        private string MyName()
        {
            return string.IsNullOrEmpty(Settings.Data.Name) ? "Player 1" : Settings.Data.Name;
        }

        /// <summary>Stop playing online (or stop waiting to), and say why if there is a reason.</summary>
        private void LeaveOnline(string note)
        {
        }
    }
}
