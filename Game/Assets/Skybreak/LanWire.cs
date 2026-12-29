using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace Skybreak
{
    /// <summary>TCP transport for a LAN room. Poll from Update. A new Host/Join replaces the room.</summary>
    public sealed class LanWire : IDisposable
    {
        public const int Port = 27941;

        // Bump for any incompatible change to the game's messages as well as the wire format.
        private const byte Version = 3;
        private static readonly byte[] ClientHello = { 83, 75, 89, 66, Version, 67 }; // SKYB v C
        private static readonly byte[] HostHello   = { 83, 75, 89, 66, Version, 72 }; // SKYB v H
        private static readonly byte[] Heartbeat   = { 255, 255 };
        private const int MaxPayload = 8192;
        private const int MaxPeers = 16; // Includes half-open handshakes.
        private const int MaxPending = 256, MaxPendingBytes = 512 * 1024; // Per direction, per peer.
        private const int MaxEvents = 2048, MaxEventBytes = 4 * 1024 * 1024;
        private const int HandshakeMs = 5000, HeartbeatMs = 2000, TimeoutMs = 8000;
        private const int PollIntervalMs = 1;
        public const int SocketBufferBytes = 64 * 1024;
        public const bool TcpNoDelayEnabled = true;

        private struct OutFrame
        {
            public byte[] Data;
            public int Length;
            public bool Pooled;
        }

        // Only the worker touches the accepted sockets and partial frames. The lock protects
        // publication and queues, and is never held across a send, receive, connect or wait.
        private sealed class Link
        {
            public Socket Socket;
            public bool Connecting, Ready;
            public volatile bool Dropped;
            public int Id;
            public long LastRead, LastWrite;
            public readonly byte[] Header = new byte[2];
            public byte[] Input = new byte[ClientHello.Length];
            public OutFrame Output;
            public int ReadOffset, WriteOffset;
            public readonly Queue<OutFrame> Pending = new Queue<OutFrame>();
            public int SendBytes, ReceiveBytes, ReceiveCount;
        }

        private static readonly int[] PoolBuckets = { 64, 128, 256, 512, 1024, 2048, 4096, MaxPayload + 2 };
        private readonly Stack<byte[]>[] framePool = CreateFramePool();

        private static Stack<byte[]>[] CreateFramePool()
        {
            var pools = new Stack<byte[]>[PoolBuckets.Length];
            for (int i = 0; i < pools.Length; i++) pools[i] = new Stack<byte[]>(8);
            return pools;
        }

        private static int BucketIndex(int size)
        {
            for (int i = 0; i < PoolBuckets.Length; i++)
                if (size <= PoolBuckets[i]) return i;
            return -1;
        }

        private byte[] RentFrameLocked(int size)
        {
            int idx = BucketIndex(size);
            if (idx >= 0 && framePool[idx].Count > 0) return framePool[idx].Pop();
            return new byte[idx >= 0 ? PoolBuckets[idx] : size];
        }

        private void ReturnFrameLocked(OutFrame frame)
        {
            if (!frame.Pooled || frame.Data == null) return;
            int idx = BucketIndex(frame.Data.Length);
            if (idx >= 0 && frame.Data.Length == PoolBuckets[idx] && framePool[idx].Count < 32)
                framePool[idx].Push(frame.Data);
        }

        private sealed class Room
        {
            public Socket Listener;
            public readonly AutoResetEvent Wake = new AutoResetEvent(false);
        }

        private readonly object gate = new object();
        private readonly Dictionary<int, Link> peers = new Dictionary<int, Link>();
        private readonly Queue<(int Peer, byte[] Data)> events = new Queue<(int, byte[])>();
        private volatile Room current;
        private int eventBytes, lastId;
        private bool disposed;

        /// <summary>Listen synchronously on IPv4. Binding errors are returned to the caller.</summary>
        public void Host(int port = Port, bool loopbackOnly = false)
        {
            lock (gate)
            {
                Reset();
                var listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                try
                {
                    listener.ExclusiveAddressUse = true;
                    listener.Blocking = false;
                    listener.Bind(new IPEndPoint(loopbackOnly ? IPAddress.Loopback : IPAddress.Any, port));
                    listener.Listen(MaxPeers);
                    Start(new Room { Listener = listener }, null, port);
                }
                catch
                {
                    listener.Dispose();
                    throw;
                }
            }
        }

        /// <summary>Connect to a dotted IPv4 address. Poll reports any dial or handshake failure.</summary>
        public void Join(string ip, int port = Port)
        {
            lock (gate)
            {
                Reset();
                Start(new Room(), ip, port);
            }
        }

        private void Start(Room room, string ip, int port)
        {
            current = room;
            Link client = null;
            if (room.Listener == null)
            {
                client = new Link();
                peers.Add(0, client); // Allow Drop(0) even while connecting.
            }
            try
            {
                new Thread(() => Run(room, client, ip, port))
                    { IsBackground = true, Name = "Skybreak LAN" }.Start();
            }
            catch
            {
                current = null;
                peers.Clear();
                room.Wake.Dispose();
                throw;
            }
        }

        /// <summary>Copies valid payloads. A stalled peer is disconnected on overflow.</summary>
        public void Send(int peer, byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0 || bytes.Length > MaxPayload) return;
            lock (gate)
            {
                if (!peers.TryGetValue(peer, out Link link) || !link.Ready || link.Dropped) return;
                int size = bytes.Length + 2;
                if (link.Pending.Count >= MaxPending || link.SendBytes + size > MaxPendingBytes)
                {
                    link.Dropped = true;
                }
                else
                {
                    byte[] frame = RentFrameLocked(size);
                    frame[0] = (byte)(bytes.Length >> 8);
                    frame[1] = (byte)(bytes.Length & 255);
                    Buffer.BlockCopy(bytes, 0, frame, 2, bytes.Length);
                    link.Pending.Enqueue(new OutFrame { Data = frame, Length = size, Pooled = true });
                    link.SendBytes += size;
                }
                current.Wake.Set();
            }
        }

        public void Drop(int peer)
        {
            lock (gate)
            {
                if (!peers.TryGetValue(peer, out Link link)) return;
                link.Dropped = true;
                current.Wake.Set();
            }
        }

        /// <summary>Empty array = joined, null = left or join failed, otherwise one payload.</summary>
        public bool Poll(out int peer, out byte[] bytes)
        {
            lock (gate)
            {
                if (events.Count == 0)
                {
                    peer = 0;
                    bytes = null;
                    return false;
                }
                (peer, bytes) = events.Dequeue();
                if (bytes != null && bytes.Length != 0)
                {
                    eventBytes -= bytes.Length;
                    if (peers.TryGetValue(peer, out Link link))
                    {
                        link.ReceiveCount--;
                        link.ReceiveBytes -= bytes.Length;
                    }
                }
                return true;
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed) return;
                Reset();
                disposed = true;
            }
        }

        private void Reset()
        {
            if (disposed) throw new ObjectDisposedException(nameof(LanWire));
            Room old = current;
            current = null;
            if (old != null)
            {
                foreach (Link link in peers.Values) link.Dropped = true;
                old.Listener?.Dispose(); // Release the port before the next Host.
                old.Wake.Set();
            }
            peers.Clear();
            events.Clear();
            eventBytes = 0;
        }

        private void Run(Room room, Link client, string ip, int port)
        {
            var clock = Stopwatch.StartNew();
            var links = new List<Link>(MaxPeers);
            try
            {
                if (client != null)
                {
                    links.Add(client);
                    if (current != room || client.Dropped || !Dial(client, ip, port)) return;
                }

                while (current == room)
                {
                    long now = clock.ElapsedMilliseconds;
                    if (client == null) Accept(room.Listener, links, now);
                    for (int i = links.Count - 1; i >= 0; i--)
                    {
                        Link link = links[i];
                        try
                        {
                            if (Step(room, link, now)) continue;
                        }
                        catch (SocketException) { }
                        links.RemoveAt(i);
                        Close(room, link);
                    }
                    if (client != null && links.Count == 0) break;
                    room.Wake.WaitOne(PollIntervalMs);
                }
            }
            catch (SocketException) { } // Dial failed or listener was closed.
            catch (ObjectDisposedException) { } // Reset during accept.
            finally
            {
                foreach (Link link in links) Close(room, link);
                lock (gate)
                {
                    if (current == room) current = null;
                    room.Listener?.Dispose();
                    room.Wake.Dispose();
                }
            }
        }

        private static void Configure(Socket socket)
        {
            socket.NoDelay = TcpNoDelayEnabled;
            socket.SendBufferSize = SocketBufferBytes;
            socket.ReceiveBufferSize = SocketBufferBytes;
            socket.Blocking = false;
        }

        private static bool Dial(Link link, string ip, int port)
        {
            // TryParse also accepts abbreviated, hexadecimal and octal addresses.
            ip = ip?.Trim();
            if (port < 1 || port > 65535 || !IPAddress.TryParse(ip, out IPAddress address) ||
                address.AddressFamily != AddressFamily.InterNetwork || address.ToString() != ip ||
                address.Equals(IPAddress.Any) || address.Equals(IPAddress.Broadcast))
                return false;

            link.Socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            Configure(link.Socket);
            link.Output = new OutFrame { Data = ClientHello, Length = ClientHello.Length };
            try
            {
                link.Socket.Connect(new IPEndPoint(address, port));
            }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.WouldBlock ||
                                             ex.SocketErrorCode == SocketError.InProgress ||
                                             ex.SocketErrorCode == SocketError.AlreadyInProgress)
            {
                link.Connecting = true;
            }
            return true;
        }

        private static void Accept(Socket listener, List<Link> links, long now)
        {
            // Budget work per pass so existing players keep moving through connection bursts.
            for (int i = 0; i < 8 && listener.Poll(0, SelectMode.SelectRead); i++)
            {
                Socket socket = null;
                try
                {
                    socket = listener.Accept();
                    if (links.Count == MaxPeers) continue;
                    Configure(socket);
                    links.Add(new Link { Socket = socket, LastRead = now, LastWrite = now });
                    socket = null; // Ownership passed to links.
                }
                catch (SocketException) { return; }
                finally { socket?.Dispose(); }
            }
        }

        private bool Step(Room room, Link link, long now)
        {
            int timeout = link.Ready ? TimeoutMs : HandshakeMs;
            if (link.Dropped || now - link.LastRead >= timeout || now - link.LastWrite >= timeout)
                return false;
            if (link.Connecting)
            {
                if (link.Socket.Poll(0, SelectMode.SelectError)) return false;
                if (!link.Socket.Poll(0, SelectMode.SelectWrite)) return true;
                if ((int)link.Socket.GetSocketOption(SocketOptionLevel.Socket, SocketOptionName.Error) != 0)
                    return false;
                link.Connecting = false;
            }
            return Receive(room, link, now) && Flush(link, now);
        }

        private bool Receive(Room room, Link link, long now)
        {
            for (int i = 0; i < 64 && link.Socket.Poll(0, SelectMode.SelectRead); i++)
            {
                byte[] buffer = link.Input;
                int n = link.Socket.Receive(buffer, link.ReadOffset, buffer.Length - link.ReadOffset,
                    SocketFlags.None, out SocketError error);
                if (error == SocketError.WouldBlock) break;
                if (error != SocketError.Success || n == 0) return false;
                link.ReadOffset += n;
                if (link.ReadOffset < buffer.Length) continue;
                link.ReadOffset = 0;
                link.Input = link.Header;

                if (!link.Ready)
                {
                    bool host = room.Listener != null;
                    byte[] expected = host ? ClientHello : HostHello;
                    for (int j = 0; j < expected.Length; j++)
                        if (buffer[j] != expected[j]) return false;
                    if (host) link.Output = new OutFrame { Data = HostHello, Length = HostHello.Length };
                    if (!Publish(room, link, Array.Empty<byte>())) return false;
                }
                else if (buffer == link.Header)
                {
                    int size = (buffer[0] << 8) | buffer[1];
                    if (size != ushort.MaxValue) // Reserved for transport heartbeats.
                    {
                        if (size == 0 || size > MaxPayload) return false;
                        link.Input = new byte[size];
                        continue;
                    }
                }
                else if (!Publish(room, link, buffer)) return false;

                // A trickle of bytes cannot keep an incomplete hello or frame alive.
                link.LastRead = now;
            }
            return true;
        }

        private bool Publish(Room room, Link link, byte[] data)
        {
            lock (gate)
            {
                // Leave space for one terminal event for every live link, even if Update stalls.
                if (current != room || link.Dropped || events.Count >= MaxEvents - MaxPeers ||
                    eventBytes + data.Length > MaxEventBytes || link.ReceiveCount >= MaxPending ||
                    link.ReceiveBytes + data.Length > MaxPendingBytes) return false;
                if (!link.Ready)
                {
                    if (room.Listener != null)
                    {
                        if (lastId == int.MaxValue) return false;
                        link.Id = ++lastId;
                        peers.Add(link.Id, link);
                    }
                    link.Ready = true;
                }
                else
                {
                    link.ReceiveCount++;
                    link.ReceiveBytes += data.Length;
                    eventBytes += data.Length;
                }
                events.Enqueue((link.Id, data));
                return true;
            }
        }

        private bool Flush(Link link, long now)
        {
            for (int i = 0; i < 32 && !link.Dropped; i++)
            {
                if (link.Output.Data == null)
                {
                    if (!link.Ready) break;
                    lock (gate)
                    {
                        if (link.Pending.Count != 0)
                        {
                            link.Output = link.Pending.Dequeue();
                            link.SendBytes -= link.Output.Length;
                        }
                    }
                    if (link.Output.Data == null)
                    {
                        if (now - link.LastWrite < HeartbeatMs) break;
                        link.Output = new OutFrame { Data = Heartbeat, Length = Heartbeat.Length };
                    }
                }
                OutFrame frame = link.Output;
                int n = link.Socket.Send(frame.Data, link.WriteOffset, frame.Length - link.WriteOffset,
                    SocketFlags.None, out SocketError error);
                if (error == SocketError.WouldBlock || error == SocketError.NoBufferSpaceAvailable) break;
                if (error != SocketError.Success || n == 0) return false;
                link.WriteOffset += n;
                if (link.WriteOffset < frame.Length) break;
                link.WriteOffset = 0;
                link.Output = default;
                if (frame.Pooled) lock (gate) ReturnFrameLocked(frame);
                link.LastWrite = now;
            }
            return !link.Dropped;
        }

        private void Close(Room room, Link link)
        {
            link.Socket?.Dispose();
            lock (gate)
            {
                if (link.Output.Pooled) { ReturnFrameLocked(link.Output); link.Output = default; }
                while (link.Pending.Count > 0) ReturnFrameLocked(link.Pending.Dequeue());
                link.SendBytes = 0;
                if (current != room || (room.Listener != null && !link.Ready)) return;
                peers.Remove(link.Id);
                events.Enqueue((link.Id, null));
            }
        }
    }
}
