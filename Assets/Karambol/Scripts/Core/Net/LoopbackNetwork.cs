using System;
using System.Collections.Generic;

namespace Karambol.Core.Net
{
    /// <summary>
    /// One peer's connection to the match. A real transport (sockets to a game server, a relay service, …)
    /// implements this; the match code only ever sees these calls. Messages are reliable and ordered.
    /// </summary>
    public interface INetEndpoint
    {
        /// <summary>This peer's id. The host is always 0.</summary>
        int Id { get; }

        void Send(int to, byte[] data);

        /// <summary>To every other connected peer.</summary>
        void Broadcast(byte[] data);

        /// <summary>(sender, bytes)</summary>
        event Action<int, byte[]> Received;

        /// <summary>Another peer disconnected.</summary>
        event Action<int> PeerLeft;
    }

    /// <summary>
    /// An in-process stand-in for the network: endpoints in the same program exchange encoded messages through
    /// queues, optionally delayed by a few <see cref="Pump"/> calls. Lets online matches run end to end (host,
    /// the local player, simulated remote players) before a real server exists, and in tests.
    /// </summary>
    public sealed class LoopbackNetwork
    {
        private readonly List<Endpoint> endpoints = new List<Endpoint>();
        private readonly List<(int from, int to, byte[] data, int due)> queue = new List<(int, int, byte[], int)>();
        private int tick;

        /// <summary>Pump calls a message waits before delivery (0 = next pump).</summary>
        public int LatencyTicks { get; set; }

        /// <summary>Messages and bytes delivered so far (for tests and stats).</summary>
        public int MessagesDelivered { get; private set; }
        public long BytesDelivered { get; private set; }

        /// <summary>Adds a peer. The first endpoint created is the host (id 0).</summary>
        public INetEndpoint CreateEndpoint()
        {
            var e = new Endpoint(this, endpoints.Count);
            endpoints.Add(e);
            return e;
        }

        /// <summary>Delivers every message that is due. Returns how many were delivered.</summary>
        public int Pump()
        {
            tick++;
            int delivered = 0;
            // Deliver in send order; anything sent while delivering waits for the next pump.
            var due = queue.FindAll(m => m.due <= tick);
            queue.RemoveAll(m => m.due <= tick);
            foreach ((int from, int to, byte[] data, int _) in due)
            {
                Endpoint target = endpoints[to];
                if (!target.Connected || !endpoints[from].Connected)
                {
                    continue;
                }

                MessagesDelivered++;
                BytesDelivered += data.Length;
                delivered++;
                target.Deliver(from, data);
            }

            return delivered;
        }

        /// <summary>Pumps until nothing is left in flight (tests).</summary>
        public void Flush(int maxPumps = 10000)
        {
            for (int i = 0; i < maxPumps && queue.Count > 0; i++)
            {
                Pump();
            }
        }

        /// <summary>Drops a peer as if its connection was lost; the others are told.</summary>
        public void Disconnect(int id)
        {
            Endpoint gone = endpoints[id];
            if (!gone.Connected)
            {
                return;
            }

            gone.Connected = false;
            foreach (Endpoint e in endpoints)
            {
                if (e.Connected)
                {
                    e.NotifyLeft(id);
                }
            }
        }

        private void Enqueue(int from, int to, byte[] data) => queue.Add((from, to, data, tick + 1 + LatencyTicks));

        private sealed class Endpoint : INetEndpoint
        {
            private readonly LoopbackNetwork network;

            public Endpoint(LoopbackNetwork network, int id)
            {
                this.network = network;
                Id = id;
            }

            public int Id { get; }
            public bool Connected { get; set; } = true;

            public event Action<int, byte[]> Received;
            public event Action<int> PeerLeft;

            public void Send(int to, byte[] data)
            {
                if (Connected && to != Id && to >= 0 && to < network.endpoints.Count)
                {
                    network.Enqueue(Id, to, data);
                }
            }

            public void Broadcast(byte[] data)
            {
                foreach (Endpoint e in network.endpoints)
                {
                    if (e.Id != Id && e.Connected)
                    {
                        Send(e.Id, data);
                    }
                }
            }

            public void Deliver(int from, byte[] data) => Received?.Invoke(from, data);

            public void NotifyLeft(int id) => PeerLeft?.Invoke(id);
        }
    }
}
