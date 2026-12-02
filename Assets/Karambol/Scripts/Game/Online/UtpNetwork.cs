using System;
using System.Collections.Generic;
using Karambol.Core.Net;
using Unity.Collections;
using Unity.Networking.Transport;
using Unity.Networking.Transport.Error;
using Unity.Networking.Transport.Relay;
using Unity.Networking.Transport.Utilities;
using UnityEngine;

namespace Karambol.Game.Online
{
    /// <summary>
    /// Karambol's messages over Unity Transport: through Unity Relay in the game, or straight to an address
    /// (tests). Messages are byte arrays delivered reliably and in order, split into fragments when large.
    /// <para>
    /// The host's device holds two endpoints: the host (<see cref="HostPeer"/>) and its own player's replica
    /// (<see cref="LocalPeer"/>), which talk in memory; every other player is a connection, given the next
    /// peer id (2, 3, ...) when it arrives. A client holds one endpoint, whose messages all go to the host.
    /// Call <see cref="Pump"/> every frame.
    /// </para>
    /// </summary>
    public sealed class UtpNetwork : IDisposable
    {
        public const int HostPeer = 0;
        public const int LocalPeer = 1;
        private const int FirstRemotePeer = 2;

        /// <summary>Silence after which a peer counts as gone.</summary>
        private const int DisconnectTimeoutMs = 15000;

        /// <summary>Largest message (the state after a stroke is about 1 KB).</summary>
        private const int MaxMessageBytes = 32 * 1024;

        private readonly Dictionary<int, NetworkConnection> connections = new Dictionary<int, NetworkConnection>();
        private readonly Dictionary<NetworkConnection, int> peerOf = new Dictionary<NetworkConnection, int>();
        private readonly Dictionary<int, Queue<byte[]>> waiting = new Dictionary<int, Queue<byte[]>>();
        private readonly List<(Endpoint to, int from, byte[] data)> inMemory = new List<(Endpoint, int, byte[])>();
        private readonly Endpoint host;
        private readonly Endpoint local;
        private NetworkDriver driver;
        private NetworkPipeline pipeline;
        private NetworkConnection hostConnection;
        private int nextPeer = FirstRemotePeer;
        private bool disposed;

        private UtpNetwork(bool isHost, NetworkSettings settings)
        {
            IsHost = isHost;
            driver = NetworkDriver.Create(settings);
            pipeline = driver.CreatePipeline(typeof(FragmentationPipelineStage), typeof(ReliableSequencedPipelineStage));
            if (isHost)
            {
                host = new Endpoint(this, HostPeer);
                local = new Endpoint(this, LocalPeer);
            }
            else
            {
                // A client learns its peer id from the host's MatchStart (MatchReplica.LocalPeer).
                local = new Endpoint(this, -1);
            }
        }

        public bool IsHost { get; }

        /// <summary>The host's endpoint (null on a client).</summary>
        public INetEndpoint Host => host;

        /// <summary>This device's player.</summary>
        public INetEndpoint Local => local;

        /// <summary>Client: connected to the host. Host: listening.</summary>
        public bool IsConnected { get; private set; }

        /// <summary>Why the network could not start or stopped, or null.</summary>
        public string Error { get; private set; }

        /// <summary>Players connected to this host (not counting the host's own).</summary>
        public IEnumerable<int> RemotePeers => connections.Keys;

        /// <summary>Host: where it listens (direct connections; tests).</summary>
        public NetworkEndpoint ListenEndpoint => driver.IsCreated ? driver.GetLocalEndpoint() : default;

        /// <summary>Host: a player connected (its peer id). Client: connected to the host (0).</summary>
        public event Action<int> PeerConnected;

        /// <summary>Client: the host is gone.</summary>
        public event Action HostLost;

        public static UtpNetwork StartHost(RelayServerData relay) => Start(true, Settings(relay), NetworkEndpoint.AnyIpv4, default);

        public static UtpNetwork StartClient(RelayServerData relay) => Start(false, Settings(relay), NetworkEndpoint.AnyIpv4, relay.Endpoint);

        /// <summary>A host listening straight on <paramref name="listen"/> (port 0: any free port). For tests.</summary>
        public static UtpNetwork StartDirectHost(NetworkEndpoint listen) => Start(true, Settings(null), listen, default);

        /// <summary>A client connecting straight to <paramref name="address"/>. For tests.</summary>
        public static UtpNetwork StartDirectClient(NetworkEndpoint address) => Start(false, Settings(null), NetworkEndpoint.AnyIpv4, address);

        private static NetworkSettings Settings(RelayServerData? relay)
        {
            var settings = new NetworkSettings();

            // A device that vanished (app closed, no network) counts as gone after this, not the default 30 s:
            // the table moves to a new host sooner. Short drops below it are ridden out.
            settings.WithNetworkConfigParameters(disconnectTimeoutMS: DisconnectTimeoutMs);
            settings.WithFragmentationStageParameters(payloadCapacity: MaxMessageBytes);
            settings.WithReliableStageParameters(windowSize: 64);
            if (relay.HasValue)
            {
                RelayServerData data = relay.Value;
                settings.WithRelayParameters(ref data);
            }

            return settings;
        }

        private static UtpNetwork Start(bool isHost, NetworkSettings settings, NetworkEndpoint bind, NetworkEndpoint connectTo)
        {
            var net = new UtpNetwork(isHost, settings);
            if (net.driver.Bind(bind) != 0)
            {
                net.Error = $"cannot bind {bind}";
                return net;
            }

            if (isHost)
            {
                if (net.driver.Listen() != 0)
                {
                    net.Error = "cannot listen";
                    return net;
                }

                net.IsConnected = true;
            }
            else
            {
                net.hostConnection = net.driver.Connect(connectTo);
            }

            return net;
        }

        /// <summary>Sends, receives and accepts; delivers messages to the endpoints. Every frame.</summary>
        public void Pump()
        {
            if (disposed || !driver.IsCreated)
            {
                return;
            }

            driver.ScheduleUpdate().Complete();

            if (IsHost)
            {
                NetworkConnection c;
                while ((c = driver.Accept()) != default)
                {
                    int peer = nextPeer++;
                    connections[peer] = c;
                    peerOf[c] = peer;
                    PeerConnected?.Invoke(peer);
                }
            }

            NetworkEvent.Type type;
            while ((type = driver.PopEvent(out NetworkConnection connection, out DataStreamReader reader)) != NetworkEvent.Type.Empty)
            {
                switch (type)
                {
                    case NetworkEvent.Type.Connect:
                        if (!IsHost)
                        {
                            IsConnected = true;
                            PeerConnected?.Invoke(HostPeer);
                        }

                        break;

                    case NetworkEvent.Type.Data:
                    {
                        var bytes = new byte[reader.Length];
                        reader.ReadBytes(new Span<byte>(bytes));
                        if (!IsHost)
                        {
                            local.Deliver(HostPeer, bytes);
                        }
                        else if (peerOf.TryGetValue(connection, out int from))
                        {
                            host.Deliver(from, bytes);
                        }

                        break;
                    }

                    case NetworkEvent.Type.Disconnect:
                        if (IsHost)
                        {
                            if (peerOf.TryGetValue(connection, out int peer))
                            {
                                Forget(peer, connection);
                                host.Left(peer);
                            }
                        }
                        else
                        {
                            IsConnected = false;
                            hostConnection = default;
                            local.Left(HostPeer);
                            HostLost?.Invoke();
                        }

                        break;
                }
            }

            // The host and its own player, in the order sent; anything sent while delivering waits a frame.
            if (inMemory.Count > 0)
            {
                var due = inMemory.ToArray();
                inMemory.Clear();
                foreach ((Endpoint to, int from, byte[] data) in due)
                {
                    to.Deliver(from, data);
                }
            }

            FlushWaiting();
        }

        /// <summary>Host: drops a player (e.g. a different game version).</summary>
        public void Disconnect(int peer)
        {
            if (IsHost && connections.TryGetValue(peer, out NetworkConnection c))
            {
                driver.Disconnect(c);
                Forget(peer, c);
            }
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            if (driver.IsCreated)
            {
                // Say goodbye so the others learn at once instead of after a timeout.
                foreach (NetworkConnection c in connections.Values) driver.Disconnect(c);
                if (hostConnection != default) driver.Disconnect(hostConnection);
                driver.ScheduleUpdate().Complete();
                driver.Dispose();
            }

            connections.Clear();
            peerOf.Clear();
            waiting.Clear();
            inMemory.Clear();
            IsConnected = false;
        }

        private void Forget(int peer, NetworkConnection c)
        {
            connections.Remove(peer);
            peerOf.Remove(c);
            waiting.Remove(peer);
        }

        // ---- routing ----

        private void Route(Endpoint from, int to, byte[] data)
        {
            if (IsHost)
            {
                if (from == host)
                {
                    if (to == LocalPeer) inMemory.Add((local, HostPeer, data));
                    else SendTo(to, data);
                }
                else if (to == HostPeer)
                {
                    inMemory.Add((host, LocalPeer, data));
                }
            }
            else if (to == HostPeer)
            {
                SendTo(HostPeer, data);
            }
        }

        private void RouteAll(Endpoint from, byte[] data)
        {
            if (IsHost && from == host)
            {
                inMemory.Add((local, HostPeer, data));
                foreach (int peer in connections.Keys) SendTo(peer, data);
            }
            else
            {
                // A player's broadcast goes through the host, which passes on what the others need.
                Route(from, HostPeer, data);
            }
        }

        private void SendTo(int peer, byte[] data)
        {
            if (IsHost && !connections.ContainsKey(peer))
            {
                return;
            }

            if (!waiting.TryGetValue(peer, out Queue<byte[]> queue))
            {
                queue = new Queue<byte[]>();
                waiting[peer] = queue;
            }

            queue.Enqueue(data);
            FlushWaiting();
        }

        /// <summary>Sends what waits, in order, while the reliable window has room.</summary>
        private void FlushWaiting()
        {
            if (!IsConnected)
            {
                return;
            }

            foreach (KeyValuePair<int, Queue<byte[]>> pair in waiting)
            {
                NetworkConnection c = IsHost ? connections[pair.Key] : hostConnection;
                Queue<byte[]> queue = pair.Value;
                while (queue.Count > 0)
                {
                    int status = TrySend(c, queue.Peek());
                    if (status == (int)StatusCode.NetworkSendQueueFull)
                    {
                        break;   // the window is full: try again next frame
                    }

                    if (status < 0)
                    {
                        Debug.LogWarning($"[Online] dropped a {queue.Peek().Length}-byte message: {(StatusCode)status}");
                    }

                    queue.Dequeue();
                }
            }
        }

        private int TrySend(NetworkConnection c, byte[] data)
        {
            int status = driver.BeginSend(pipeline, c, out DataStreamWriter writer, data.Length);
            if (status < 0)
            {
                return status;
            }

            writer.WriteBytes(new Span<byte>(data));
            return driver.EndSend(writer);
        }

        private sealed class Endpoint : INetEndpoint
        {
            private readonly UtpNetwork net;

            public Endpoint(UtpNetwork net, int id)
            {
                this.net = net;
                Id = id;
            }

            public int Id { get; }

            public event Action<int, byte[]> Received;
            public event Action<int> PeerLeft;

            public void Send(int to, byte[] data) => net.Route(this, to, data);

            public void Broadcast(byte[] data) => net.RouteAll(this, data);

            public void Deliver(int from, byte[] data) => Received?.Invoke(from, data);

            public void Left(int peer) => PeerLeft?.Invoke(peer);
        }
    }
}
