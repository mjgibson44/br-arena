// A network that is not there: for the tests.
//
// Every machine in a test has an address on one of these, and packets between
// them go through it. It has a clock of its own, which the test moves; and it
// can be as bad a line as is wanted: slow, uneven, losing some packets,
// sending some twice, and letting some be overtaken. Which packets those are
// comes from a seed, so that a test goes the same way every time it is run.

using System;
using System.Collections.Generic;

namespace Pit.Net
{
    /// <summary>How bad a line is.</summary>
    public sealed class LinkConditions
    {
        /// <summary>Seconds a packet takes to arrive, give or take `Jitter`.</summary>
        public double Latency;
        public double Jitter;
        /// <summary>How many of the packets are lost, 0 to 1.</summary>
        public double Loss;
        /// <summary>How many arrive twice.</summary>
        public double Duplicate;
        /// <summary>How many are held back (by `ReorderDelay` seconds), to arrive after ones sent later.</summary>
        public double Reorder;
        public double ReorderDelay = 0.03;

        public static LinkConditions Clean(double latency = 0)
        {
            return new LinkConditions { Latency = latency };
        }

        /// <summary>A poor line: 80 ms give or take 20, one packet in twenty lost, a few repeated and a few out of order.</summary>
        public static LinkConditions Bad()
        {
            return new LinkConditions { Latency = 0.08, Jitter = 0.02, Loss = 0.05, Duplicate = 0.03, Reorder = 0.05 };
        }
    }

    public sealed class MemoryNetwork
    {
        /// <summary>The time, in seconds: whoever runs the test moves it on.</summary>
        public double Time;
        /// <summary>How every line is, unless one end has conditions of its own.</summary>
        public LinkConditions Link = new LinkConditions();

        public long Sent;
        public long Lost;
        public long Delivered;

        private readonly List<MemoryTransport> ends = new List<MemoryTransport>();
        private uint state;
        private int nextPort = 50000;
        private long order;

        public MemoryNetwork(uint seed = 1)
        {
            state = seed == 0 ? 1 : seed;
        }

        /// <summary>The network's clock, for handing to whatever wants one.</summary>
        public double Now()
        {
            return Time;
        }

        private double Chance()
        {
            // (xorshift: small, and the same on every machine.)
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return state / 4294967296.0;
        }

        /// <summary>A machine on this network, at `address` (port 0: any that is free).</summary>
        public MemoryTransport Bind(NetAddress address)
        {
            if (address.Port == 0) address = new NetAddress(address.Ip, nextPort++);
            var t = new MemoryTransport(this, address);
            ends.Add(t);
            return t;
        }

        /// <summary>A machine with an address made up for it.</summary>
        public MemoryTransport Bind()
        {
            return Bind(new NetAddress(10, 0, 0, 1 + ends.Count % 250, 0));
        }

        internal void Unbind(MemoryTransport t)
        {
            ends.Remove(t);
        }

        internal void Route(MemoryTransport from, NetAddress to, byte[] data, int length)
        {
            for (int i = 0; i < ends.Count; i++)
            {
                MemoryTransport t = ends[i];
                if (t == from) continue;
                // (A packet for everybody goes to everybody listening on that port.)
                if (to.IsBroadcast ? t.Local.Port != to.Port : t.Local != to) continue;
                Sent++;
                LinkConditions link = from.Link ?? t.Link ?? Link;
                if (Chance() < link.Loss)
                {
                    Lost++;
                    continue;
                }
                int copies = Chance() < link.Duplicate ? 2 : 1;
                for (int c = 0; c < copies; c++)
                {
                    double at = Time + link.Latency + (Chance() * 2 - 1) * link.Jitter;
                    if (Chance() < link.Reorder) at += link.ReorderDelay;
                    if (at < Time) at = Time;
                    var copy = new byte[length];
                    Buffer.BlockCopy(data, 0, copy, 0, length);
                    t.Deliver(at, order++, from.Local, copy);
                }
            }
        }
    }

    public sealed class MemoryTransport : ITransport
    {
        private struct Packet
        {
            public double At;
            public long Order;
            public NetAddress From;
            public byte[] Data;
        }

        private readonly MemoryNetwork network;
        private readonly NetAddress address;
        private readonly List<Packet> waiting = new List<Packet>();
        private bool closed;

        /// <summary>This end's own line, if it is not to be the network's usual one.</summary>
        public LinkConditions Link;
        /// <summary>Unplugged: nothing gets out, and nothing gets in.</summary>
        public bool Unplugged;

        internal MemoryTransport(MemoryNetwork network, NetAddress address)
        {
            this.network = network;
            this.address = address;
        }

        public NetAddress Local
        {
            get { return address; }
        }

        public void Send(NetAddress to, byte[] data, int length)
        {
            if (closed || Unplugged) return;
            network.Route(this, to, data, length);
        }

        internal void Deliver(double at, long order, NetAddress from, byte[] data)
        {
            if (closed) return;
            // Kept in the order they arrive in: by time, and by when they were sent for two at the same moment.
            int i = waiting.Count;
            while (i > 0 && (waiting[i - 1].At > at || (waiting[i - 1].At == at && waiting[i - 1].Order > order))) i--;
            waiting.Insert(i, new Packet { At = at, Order = order, From = from, Data = data });
        }

        public bool Receive(byte[] buffer, out int length, out NetAddress from)
        {
            length = 0;
            from = default(NetAddress);
            while (waiting.Count > 0 && waiting[0].At <= network.Time + 1e-9)
            {
                Packet p = waiting[0];
                waiting.RemoveAt(0);
                if (Unplugged) continue;
                network.Delivered++;
                from = p.From;
                length = Math.Min(p.Data.Length, buffer.Length);
                Buffer.BlockCopy(p.Data, 0, buffer, 0, length);
                return true;
            }
            return false;
        }

        public void WaitForData(double seconds)
        {
            // Time here is whatever the test says it is: there is nothing to wait for.
        }

        public void Close()
        {
            closed = true;
            waiting.Clear();
            network.Unbind(this);
        }
    }
}
