// The way out, and the way in: something that takes a packet for an address,
// and hands over the packets that have arrived.
//
// Nothing above this knows what carries the packets. In the game it is a UDP
// socket (below); in the tests it is a made-up network that loses, repeats
// and shuffles them on purpose (MemoryTransport.cs). Either way a packet may
// not arrive, may arrive twice, and may arrive after one sent later: making
// something dependable of that is Connection.cs's business.
//
// Nothing here waits. The game asks once a frame whether anything has come
// and carries on; the server, which has nothing else to do between ticks,
// may sleep until something does (WaitForData).

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;

namespace Pit.Net
{
    /// <summary>Where a machine is: an IPv4 address and a port.</summary>
    public struct NetAddress : IEquatable<NetAddress>
    {
        /// <summary>The four numbers of the address, the first in the top byte.</summary>
        public readonly uint Ip;
        public readonly int Port;

        public NetAddress(uint ip, int port)
        {
            Ip = ip;
            Port = port;
        }

        public NetAddress(int a, int b, int c, int d, int port)
        {
            Ip = ((uint)a << 24) | ((uint)b << 16) | ((uint)c << 8) | (uint)d;
            Port = port;
        }

        /// <summary>This machine.</summary>
        public static NetAddress Loopback(int port)
        {
            return new NetAddress(127, 0, 0, 1, port);
        }

        /// <summary>Every machine on the local network.</summary>
        public static NetAddress Broadcast(int port)
        {
            return new NetAddress(0xffffffffu, port);
        }

        public bool IsBroadcast
        {
            get { return Ip == 0xffffffffu; }
        }

        public bool Equals(NetAddress other)
        {
            return Ip == other.Ip && Port == other.Port;
        }

        public override bool Equals(object obj)
        {
            return obj is NetAddress && Equals((NetAddress)obj);
        }

        public override int GetHashCode()
        {
            return unchecked((int)Ip * 31 + Port);
        }

        public static bool operator ==(NetAddress a, NetAddress b)
        {
            return a.Equals(b);
        }

        public static bool operator !=(NetAddress a, NetAddress b)
        {
            return !a.Equals(b);
        }

        public override string ToString()
        {
            return (Ip >> 24) + "." + ((Ip >> 16) & 255) + "." + ((Ip >> 8) & 255) + "." + (Ip & 255) + ":" + Port;
        }

        /// <summary>"1.2.3.4" or "1.2.3.4:5678" (the port is `defaultPort` if none is given). Names are not looked up: see TryResolve.</summary>
        public static bool TryParse(string text, int defaultPort, out NetAddress address)
        {
            address = default(NetAddress);
            if (string.IsNullOrEmpty(text)) return false;
            string host = text.Trim();
            int port = defaultPort;
            int colon = host.LastIndexOf(':');
            if (colon >= 0)
            {
                if (!int.TryParse(host.Substring(colon + 1), out port) || port <= 0 || port > 65535) return false;
                host = host.Substring(0, colon);
            }
            string[] parts = host.Split('.');
            if (parts.Length != 4) return false;
            uint ip = 0;
            for (int i = 0; i < 4; i++)
            {
                int n;
                if (!int.TryParse(parts[i], out n) || n < 0 || n > 255) return false;
                ip = (ip << 8) | (uint)n;
            }
            address = new NetAddress(ip, port);
            return true;
        }

        /// <summary>
        /// As TryParse, but a name ("example.com:24642", "localhost") is looked up too. That can
        /// take a moment, and stops whoever calls it for as long: not something to do every frame.
        /// </summary>
        public static bool TryResolve(string text, int defaultPort, out NetAddress address)
        {
            if (TryParse(text, defaultPort, out address)) return true;
            if (string.IsNullOrEmpty(text)) return false;
            string host = text.Trim();
            int port = defaultPort;
            int colon = host.LastIndexOf(':');
            if (colon >= 0)
            {
                if (!int.TryParse(host.Substring(colon + 1), out port) || port <= 0 || port > 65535) return false;
                host = host.Substring(0, colon);
            }
            try
            {
                foreach (IPAddress a in Dns.GetHostAddresses(host))
                {
                    if (a.AddressFamily != AddressFamily.InterNetwork) continue;
                    address = From(a, port);
                    return true;
                }
            }
            catch (Exception)
            {
                // Nobody by that name.
            }
            return false;
        }

        internal static NetAddress From(IPAddress a, int port)
        {
            byte[] b = a.GetAddressBytes();
            return new NetAddress(b[0], b[1], b[2], b[3], port);
        }

        internal IPEndPoint ToEndPoint()
        {
            return new IPEndPoint(new IPAddress(new byte[] { (byte)(Ip >> 24), (byte)(Ip >> 16), (byte)(Ip >> 8), (byte)Ip }), Port);
        }
    }

    /// <summary>Packets out and packets in. Not to be used from two threads at once.</summary>
    public interface ITransport
    {
        /// <summary>Where the packets sent from here say they are from.</summary>
        NetAddress Local { get; }

        /// <summary>Send the first `length` bytes of `data` to `to`. Nothing says whether it got there.</summary>
        void Send(NetAddress to, byte[] data, int length);

        /// <summary>
        /// Take the next packet that has arrived, if there is one: false if there is not. (True
        /// with a length of nothing is a packet with nothing in it, or one that could not be
        /// read: ask again.)
        /// </summary>
        bool Receive(byte[] buffer, out int length, out NetAddress from);

        /// <summary>
        /// Do nothing until something arrives, or for this many seconds at the most. Only the
        /// server does this, and only on a thread of its own.
        /// </summary>
        void WaitForData(double seconds);

        void Close();
    }

    /// <summary>
    /// A UDP socket, IPv4, that is asked rather than waited on.
    ///
    /// The server's is open to anyone (Open): each packet says where it is from. A player's is
    /// tied to the one server (Connect): the system then turns away anything from anywhere else
    /// before it gets this far, and (what matters more, in a game that must not stutter)
    /// receiving makes no garbage, which taking an address with every packet would.
    /// </summary>
    public sealed class UdpTransport : ITransport
    {
        private Socket socket;
        private bool connected;
        private NetAddress remote;
        private NetAddress local;
        private EndPoint from = new IPEndPoint(IPAddress.Any, 0);
        private readonly Dictionary<NetAddress, IPEndPoint> ends = new Dictionary<NetAddress, IPEndPoint>();
        private int errors;

        /// <summary>Why the last Open or Connect failed.</summary>
        public string Error = "";

        public NetAddress Local
        {
            get { return local; }
        }

        public bool IsOpen
        {
            get { return socket != null; }
        }

        private bool Make(int port, bool broadcast)
        {
            Close();
            try
            {
                var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                s.Blocking = false;
                try
                {
                    // Room for a burst: everything that arrives while a tick is being worked out.
                    s.ReceiveBufferSize = 1 << 20;
                    s.SendBufferSize = 1 << 20;
                }
                catch (Exception)
                {
                    // Whatever size the system will give is the size it is.
                }
                if (broadcast) s.EnableBroadcast = true;
                Quiet(s);
                s.Bind(new IPEndPoint(IPAddress.Any, port));
                socket = s;
                var bound = (IPEndPoint)s.LocalEndPoint;
                local = new NetAddress(0, bound.Port);
                return true;
            }
            catch (Exception e)
            {
                Error = e.Message;
                socket = null;
                return false;
            }
        }

        /// <summary>
        /// On Windows a packet sent to a port nobody is listening on comes back as an error on
        /// the next receive, as if the whole socket had failed. One player quitting would look
        /// like that to the server. Ask for it not to be told.
        /// </summary>
        private static void Quiet(Socket s)
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return;
            try
            {
                const int SioUdpConnReset = -1744830452;
                s.IOControl(SioUdpConnReset, new byte[] { 0, 0, 0, 0 }, null);
            }
            catch (Exception)
            {
                // Not every system has it to ask for; Receive puts up with the errors instead.
            }
        }

        /// <summary>
        /// Listen on `port` for packets from anyone (0: any port that is free; `Local` then says
        /// which). `broadcast`: packets may also be sent to every machine on the local network.
        /// </summary>
        public bool Open(int port, bool broadcast = false)
        {
            connected = false;
            return Make(port, broadcast);
        }

        /// <summary>Talk to `server` and to nobody else, from any port that is free.</summary>
        public bool Connect(NetAddress server)
        {
            if (!Make(0, false)) return false;
            try
            {
                socket.Connect(server.ToEndPoint());
                remote = server;
                connected = true;
                return true;
            }
            catch (Exception e)
            {
                Error = e.Message;
                Close();
                return false;
            }
        }

        public void Send(NetAddress to, byte[] data, int length)
        {
            Socket s = socket;
            if (s == null) return;
            try
            {
                if (connected)
                {
                    SocketError err;
                    s.Send(data, 0, length, SocketFlags.None, out err);
                    return;
                }
                IPEndPoint ep;
                if (!ends.TryGetValue(to, out ep))
                {
                    // (Kept, so that each packet to somebody does not make a new one of these.)
                    if (ends.Count > 4096) ends.Clear();
                    ep = to.ToEndPoint();
                    ends[to] = ep;
                }
                s.SendTo(data, 0, length, SocketFlags.None, ep);
            }
            catch (SocketException)
            {
                // No room to send just now, or no way there: the packet is lost, as any packet may be.
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public bool Receive(byte[] buffer, out int length, out NetAddress sender)
        {
            length = 0;
            sender = remote;
            Socket s = socket;
            if (s == null) return false;
            try
            {
                if (!s.Poll(0, SelectMode.SelectRead)) return false;
                if (connected)
                {
                    SocketError err;
                    int n = s.Receive(buffer, 0, buffer.Length, SocketFlags.None, out err);
                    if (err == SocketError.WouldBlock) return false;
                    if (err != SocketError.Success)
                    {
                        // (The server is not there, most likely: said once for each packet that found nobody.)
                        return ++errors < 64;
                    }
                    errors = 0;
                    length = n;
                    return true;
                }
                int got = s.ReceiveFrom(buffer, 0, buffer.Length, SocketFlags.None, ref from);
                var ep = (IPEndPoint)from;
                sender = NetAddress.From(ep.Address, ep.Port);
                length = got;
                errors = 0;
                return true;
            }
            catch (SocketException)
            {
                // Somebody's packet could not be read (too big, or word that one of ours found nobody): on to the next.
                return ++errors < 64;
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
        }

        public void WaitForData(double seconds)
        {
            Socket s = socket;
            if (s == null || seconds <= 0) return;
            try
            {
                s.Poll((int)Math.Min(seconds * 1e6, 1e6), SelectMode.SelectRead);
            }
            catch (SocketException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
            errors = 0;
        }

        public void Close()
        {
            Socket s = socket;
            socket = null;
            connected = false;
            ends.Clear();
            if (s == null) return;
            try
            {
                s.Close();
            }
            catch (Exception)
            {
            }
        }
    }
}
