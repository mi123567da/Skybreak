using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Skybreak;

internal static partial class WireLoopback
{
    // A transparent TCP relay. The test thread pumps both directions while polling.
    // The delay clock starts at each read, so a burst pays one-way latency, not a sleep per message.
    private sealed class Pipe
    {
        private readonly Queue<(long Due, byte[] Data, int Count)> pending =
            new Queue<(long, byte[], int)>();
        public int DelayedBytes { get; private set; }
        public int DiscardedBytes { get; private set; }

        public void Pump(TcpClient source, TcpClient destination, long now, int delay, bool discard)
        {
            int budget = Math.Min(32 * 1024, source.Available);
            while (budget > 0)
            {
                // Split large messages independently of frame boundaries.
                var bytes = new byte[Math.Min(997, budget)];
                int count = source.GetStream().Read(bytes, 0, bytes.Length);
                Check(count > 0, "Relay received EOF mid-read");
                budget -= count;
                if (discard)
                {
                    DiscardedBytes += count;
                    continue;
                }
                Check(pending.Count < 1024, "Relay backlog exceeded test budget");
                if (delay > 0) DelayedBytes += count;
                pending.Enqueue((now + delay, bytes, count));
            }
            while (pending.Count > 0 && pending.Peek().Due <= now)
            {
                var chunk = pending.Dequeue();
                destination.GetStream().Write(chunk.Data, 0, chunk.Count);
            }
        }
    }

    private sealed class Relay : IDisposable
    {
        private readonly TcpListener listener = Listen();
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private TcpClient downstream, upstream;
        public Pipe ToHost { get; private set; }
        public Pipe ToClient { get; private set; }
        public int DelayMs;
        public bool Discard;

        public int Connect(LanWire host, LanWire client, int hostPort)
        {
            Check(downstream == null && upstream == null, "Previous relay connection still open");
            ToHost = new Pipe();
            ToClient = new Pipe();
            Discard = false;
            DelayMs = 0;
            client.Join(Local, ((IPEndPoint)listener.LocalEndpoint).Port);
            Check(listener.Server.Poll(3000000, SelectMode.SelectRead), "Client missed relay");
            downstream = listener.AcceptTcpClient();
            downstream.NoDelay = true;
            downstream.ReceiveTimeout = downstream.SendTimeout = 3000;
            upstream = Raw(hostPort);
            int id = Expect(host, -1, Array.Empty<byte>(), pump: Pump);
            Expect(client, 0, Array.Empty<byte>(), pump: Pump);
            return id;
        }

        public void Pump()
        {
            ToHost.Pump(downstream, upstream, clock.ElapsedMilliseconds, DelayMs, Discard);
            ToClient.Pump(upstream, downstream, clock.ElapsedMilliseconds, DelayMs, Discard);
        }

        public void InterruptFrame()
        {
            // Pass the 8192-byte length and only the first payload byte. Break both TCP legs.
            Read(downstream, 0x20, 0, 0xa5);
            Write(upstream, 0x20, 0, 0xa5);
            downstream.Client.LingerState = new LingerOption(true, 0);
            upstream.Client.LingerState = new LingerOption(true, 0);
            ClosePair();
        }

        public void ClosePair()
        {
            downstream?.Dispose();
            upstream?.Dispose();
            downstream = upstream = null;
        }

        public void Dispose()
        {
            ClosePair();
            listener.Stop();
        }
    }

    private static void NoExtraEvents(LanWire host, LanWire client, Action pump = null)
    {
        var clock = Stopwatch.StartNew();
        do
        {
            pump?.Invoke();
            Quiet(host);
            Quiet(client);
            Thread.Sleep(2);
        } while (clock.ElapsedMilliseconds < 65);
    }

    private static long Exchange(LanWire host, LanWire client, int id, byte tag, Action pump = null)
    {
        byte[] request = { tag, 0x43 };
        byte[] reply = { tag, 0x48 };
        var clock = Stopwatch.StartNew();
        client.Send(0, request);
        Expect(host, id, request, pump: pump);
        host.Send(id, reply);
        Expect(client, 0, reply, pump: pump);
        return clock.ElapsedMilliseconds;
    }

    private static void ActiveDropsAndRejoin()
    {
        using var host = new LanWire();
        using var client = new LanWire();
        int port = FreePort();
        host.Host(port);
        int id = Join(host, client, port);
        Exchange(host, client, id, 0);
        for (byte round = 1; round <= 4; round++)
        {
            int old = id;
            if (round % 2 == 1) client.Drop(0);
            else host.Drop(old);
            Expect(client, 0, null);
            Expect(host, old, null);
            client.Send(0, new byte[] { 0xff });
            NoExtraEvents(host, client);
            id = Join(host, client, port);
            Check(id > old, "Rejoin reused a peer ID");
            host.Send(old, new byte[] { 0xee });
            host.Drop(old);
            Exchange(host, client, id, round);
            NoExtraEvents(host, client);
        }
        Console.WriteLine("  2 client drops + 2 host drops, 4 rejoins on the original instances");
    }

    private static byte[] Numbered(byte side, int sequence)
    {
        var bytes = new byte[sequence % 31 == 0 ? 8192 : 5 + (sequence * 73) % 511];
        bytes[0] = side;
        bytes[1] = (byte)sequence;
        for (int i = 2; i < bytes.Length; i++) bytes[i] = (byte)((i * 37 + sequence) & 255);
        return bytes;
    }

    private static void DelayedOrderAndRecovery()
    {
        using var host = new LanWire();
        using var client = new LanWire();
        using var relay = new Relay();
        int port = FreePort();
        host.Host(port);
        int id = relay.Connect(host, client, port);
        const int latency = 150, count = 96;
        relay.DelayMs = latency;
        int framedBytes = 0;
        for (int i = 0; i < count; i++)
        {
            var request = Numbered(1, i);
            framedBytes += 2 + request.Length;
            client.Send(0, request);
            host.Send(id, Numbered(2, i));
        }
        for (int i = 0; i < count; i++)
        {
            Expect(host, id, Numbered(1, i), pump: relay.Pump);
            Expect(client, 0, Numbered(2, i), pump: relay.Pump);
        }
        Check(relay.ToHost.DelayedBytes >= framedBytes && relay.ToClient.DelayedBytes >= framedBytes,
            "The burst did not travel through both delay queues");
        long delayed = Exchange(host, client, id, 101, relay.Pump);
        Check(delayed >= 2 * latency - 2, $"Relay delay bypassed, RTT {delayed} ms");

        relay.DelayMs = 0;
        long recovered = long.MaxValue;
        for (byte i = 102; i < 105; i++)
            recovered = Math.Min(recovered, Exchange(host, client, id, i, relay.Pump));
        Check(recovered < delayed, $"RTT did not recover after delay removal ({delayed} -> {recovered} ms)");
        NoExtraEvents(host, client, relay.Pump);
        Console.WriteLine($"  {count} ordered messages each way, {latency} ms/leg, " +
            $"RTT {delayed} ms -> best of 3 {recovered} ms without reconnect");
    }

    private static void RejoinThroughRelay(LanWire host, LanWire client, int port, Relay relay, int old)
    {
        NoExtraEvents(host, client);
        int id = relay.Connect(host, client, port);
        Check(id > old, "Lost connection retained its old peer ID");
        host.Send(old, new byte[] { 0x77 });
        Exchange(host, client, id, 0x55, relay.Pump);
        NoExtraEvents(host, client, relay.Pump);
        Console.WriteLine($"  Same instances, same relay and host ports, peer {old} -> {id}");
    }

    private static void InterruptedFrameAndRejoin()
    {
        using var host = new LanWire();
        using var client = new LanWire();
        using var relay = new Relay();
        int port = FreePort();
        host.Host(port);
        int id = relay.Connect(host, client, port);
        Exchange(host, client, id, 0x01, relay.Pump);
        var message = new byte[8192];
        message[0] = 0xa5;
        client.Send(0, message);
        relay.InterruptFrame();
        // The next event must be the disconnect, never a partial application message.
        Expect(host, id, null);
        Expect(client, 0, null);
        RejoinThroughRelay(host, client, port, relay, id);
    }

    private static void SilentLossAndRejoin()
    {
        using var host = new LanWire();
        using var client = new LanWire();
        using var bystander = new LanWire();
        using var relay = new Relay();
        int port = FreePort();
        host.Host(port);
        int healthy = Join(host, bystander, port);
        int id = relay.Connect(host, client, port);
        Exchange(host, client, id, 0x11, relay.Pump);

        // Leave both sockets open. Consume both streams without forwarding data or heartbeats.
        relay.Discard = true;
        var clock = Stopwatch.StartNew();
        client.Send(0, new byte[] { 0x42 });
        host.Send(id, new byte[] { 0x43 });
        long hostLeft = -1, clientLeft = -1;
        while (clock.ElapsedMilliseconds < 11500 && (hostLeft < 0 || clientLeft < 0))
        {
            relay.Pump();
            if (host.Poll(out int h, out byte[] fromClient))
            {
                Check(h == id && fromClient == null && hostLeft < 0, "Unexpected host event during outage");
                hostLeft = clock.ElapsedMilliseconds;
            }
            if (client.Poll(out int c, out byte[] fromHost))
            {
                Check(c == 0 && fromHost == null && clientLeft < 0, "Unexpected client event during outage");
                clientLeft = clock.ElapsedMilliseconds;
            }
            Quiet(bystander);
            Thread.Sleep(2);
        }
        Console.WriteLine($"  Silent disconnect ms: host={hostLeft}, client={clientLeft}, " +
            $"discarded bytes to host/client={relay.ToHost.DiscardedBytes}/{relay.ToClient.DiscardedBytes}");
        Check(hostLeft >= 7000 && clientLeft >= 7000, "Missing or premature silent disconnect");
        Check(relay.ToHost.DiscardedBytes >= 5 && relay.ToClient.DiscardedBytes >= 5,
            "Expected a framed byte and at least one heartbeat in each discarded stream");
        relay.ClosePair();
        Exchange(host, bystander, healthy, 0x33);
        RejoinThroughRelay(host, client, port, relay, id);
        Exchange(host, bystander, healthy, 0x34);

        // Complete shutdown through observable events before the standalone Mono process exits.
        host.Dispose();
        Expect(bystander, 0, null);
        relay.ClosePair();
        Expect(client, 0, null);
        NoExtraEvents(bystander, client);
    }
}
