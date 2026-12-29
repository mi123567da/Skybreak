using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Skybreak;

// Standalone TCP tests. Compile with WireRecovery.cs and the real transport, never Fixture.cs.
internal static partial class WireLoopback
{
    private const string Local = "127.0.0.1";
    private static readonly byte[] ClientHello = { 83, 75, 89, 66, 3, 67 };
    private static readonly byte[] HostHello = { 83, 75, 89, 66, 3, 72 };

    private static void Check(bool ok, string error)
    {
        if (!ok) throw new InvalidOperationException(error);
    }

    // Use high loopback ports even if the OS ephemeral range has been customized.
    private static readonly Random Ports = new Random();

    private static TcpListener Listen()
    {
        for (int i = 0; i < 32; i++)
        {
            var listener = new TcpListener(IPAddress.Loopback, Ports.Next(49152, 65536));
            try
            {
                // Configure the socket before bind. On .NET 9 the TcpListener property can
                // reapply the option on the first Server getter after Start, which throws.
                listener.Server.ExclusiveAddressUse = true;
                listener.Start();
                return listener;
            }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AddressAlreadyInUse ||
                                             ex.SocketErrorCode == SocketError.AccessDenied)
            {
                listener.Stop();
            }
        }
        throw new InvalidOperationException("No available high loopback port");
    }

    private static int FreePort()
    {
        var listener = Listen();
        try { return ((IPEndPoint)listener.LocalEndpoint).Port; }
        finally { listener.Stop(); }
    }

    private static void Same(byte[] got, byte[] want)
    {
        if (want == null || got == null)
        {
            Check(got == want, want == null ? "Expected disconnect" : "Unexpected disconnect");
            return;
        }
        Check(got.Length == want.Length, $"Length {got.Length}, expected {want.Length}");
        for (int i = 0; i < want.Length; i++)
            if (got[i] != want[i]) throw new InvalidOperationException($"Wrong byte at offset {i}");
    }

    private static int Expect(LanWire wire, int expectedPeer, byte[] expected, int timeout = 3000,
                              Action pump = null)
    {
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < timeout)
        {
            pump?.Invoke();
            if (wire.Poll(out int peer, out byte[] bytes))
            {
                Check(expectedPeer < 0 ? peer > 0 : peer == expectedPeer, $"Unexpected peer {peer}");
                Same(bytes, expected);
                return peer;
            }
            Thread.Sleep(1);
        }
        throw new TimeoutException($"No event from peer {expectedPeer}, expected length {expected?.Length ?? -1}");
    }

    private static void Quiet(LanWire wire)
    {
        Check(!wire.Poll(out int peer, out byte[] data),
            $"Extra event for {peer}, length {data?.Length ?? -1}");
    }

    private static int Join(LanWire host, LanWire client, int port)
    {
        client.Join(Local, port);
        int id = Expect(host, -1, Array.Empty<byte>());
        Expect(client, 0, Array.Empty<byte>());
        return id;
    }

    private static TcpClient Raw(int port)
    {
        var raw = new TcpClient(AddressFamily.InterNetwork)
        {
            NoDelay = true, ReceiveTimeout = 3000, SendTimeout = 3000
        };
        raw.Connect(IPAddress.Loopback, port);
        return raw;
    }

    private static void Write(TcpClient raw, params byte[] bytes)
    {
        raw.GetStream().Write(bytes, 0, bytes.Length);
    }

    private static void Read(TcpClient raw, params byte[] want)
    {
        var bytes = new byte[want.Length];
        int offset = 0;
        while (offset < bytes.Length)
        {
            int count = raw.GetStream().Read(bytes, offset, bytes.Length - offset);
            Check(count > 0, "Unexpected EOF");
            offset += count;
        }
        Same(bytes, want);
    }

    private static void Closed(TcpClient raw)
    {
        try { Check(raw.GetStream().ReadByte() == -1, "Expected EOF"); }
        catch (IOException ex) when (ex.InnerException is SocketException se &&
            (se.SocketErrorCode == SocketError.ConnectionReset || se.SocketErrorCode == SocketError.ConnectionAborted)) { }
    }

    private static int Introduce(LanWire host, TcpClient raw)
    {
        Write(raw, ClientHello);
        Read(raw, HostHello);
        return Expect(host, -1, Array.Empty<byte>());
    }

    private static void TwoPlayers()
    {
        Check(LanWire.Port == 27941, "Wrong default port");
        using var host = new LanWire();
        using var a = new LanWire();
        using var b = new LanWire();
        int port = FreePort();
        host.Host(port);
        int first = Join(host, a, port);
        int second = Join(host, b, port);
        Check(second > first, "Peer IDs did not increase");
        host.Send(first, null);
        host.Send(first, Array.Empty<byte>());
        host.Send(first, new byte[8193]);
        host.Send(0, new byte[] { 0 });
        host.Drop(-1);
        var source = new byte[] { 7 };
        host.Send(first, source);
        source[0] = 99;
        Expect(a, 0, new byte[] { 7 });
        var big = new byte[8192];
        new Random(6).NextBytes(big);
        b.Send(0, big);
        Expect(host, second, big);
        host.Send(second, big);
        Expect(b, 0, big);
        for (byte i = 0; i < 160; i++) a.Send(0, new byte[] { i });
        for (byte i = 0; i < 160; i++) Expect(host, first, new byte[] { i });
        host.Drop(first);
        host.Drop(first);
        Expect(host, first, null);
        Expect(a, 0, null);
        int third = Join(host, a, port);
        Check(third > second, "Reused peer ID");
        host.Send(first, big);
        host.Send(third, new byte[] { 34 });
        Expect(a, 0, new byte[] { 34 });
        b.Drop(0);
        Expect(b, 0, null);
        Expect(host, second, null);
        a.Dispose();
        Expect(host, third, null);
        Quiet(host);
        Quiet(b);
    }

    private static void FailureAndRestart()
    {
        using var host = new LanWire();
        using var other = new LanWire();
        using var client = new LanWire();
        int port = FreePort();
        host.Host(port);
        bool thrown = false;
        try { other.Host(port); }
        catch (SocketException) { thrown = true; }
        Check(thrown, "Bind conflict was not reported by Host");
        foreach (string ip in new[] { null, "", "bad-ip", "0.0.0.0", "::1", "127.1", "0x7f000001" })
        {
            client.Join(ip, port);
            Expect(client, 0, null);
            Quiet(client);
        }
        client.Join(Local, 65536);
        Expect(client, 0, null);
        client.Join(Local, FreePort());
        Expect(client, 0, null, 6500);
        Join(host, client, port);
        host.Dispose();
        host.Dispose();
        other.Host(port);
        Expect(client, 0, null);
        int id = Join(other, client, port);
        Quiet(host);
        other.Host(port);
        Expect(client, 0, null);
        int next = Join(other, client, port);
        Check(next > id, "Restart reused an ID");
        client.Dispose();
        Expect(other, next, null);
        other.Dispose();
        other.Send(next, new byte[] { 1 });
        other.Drop(next);
        Quiet(other);
    }

    private static void CapacityAndSwitch()
    {
        using var host = new LanWire();
        using var backup = new LanWire();
        using var client = new LanWire();
        int port = FreePort();
        host.Host(port);
        int secondPort = FreePort();
        backup.Host(secondPort);
        var full = new TcpClient[16];
        try
        {
            int last = 0;
            for (int i = 0; i < full.Length; i++)
            {
                full[i] = Raw(port);
                int id = Introduce(host, full[i]);
                Check(id > last, "IDs must increase");
                last = id;
            }
            client.Join(Local, port);
            Expect(client, 0, null);
            Quiet(host);
            full[15].Dispose();
            Expect(host, last, null);
            int oldId = Join(host, client, port);
            Check(oldId > last, "Room did not recover a slot");
            host.Send(oldId, new byte[] { 33 });
            Thread.Sleep(60);
            int active = Join(backup, client, secondPort);
            Expect(host, oldId, null);
            backup.Send(active, new byte[] { 44 });
            Expect(client, 0, new byte[] { 44 });
            Quiet(client);
            Quiet(host);
        }
        finally
        {
            foreach (TcpClient raw in full) raw?.Dispose();
        }
    }

    private static void ByteStream()
    {
        using var host = new LanWire();
        int port = FreePort();
        host.Host(port);
        using (var raw = Raw(port))
        {
            Write(raw, ClientHello[0], ClientHello[1]);
            Thread.Sleep(35);
            Quiet(host);
            Write(raw, ClientHello[2], ClientHello[3], ClientHello[4], ClientHello[5]);
            Read(raw, HostHello);
            int id = Expect(host, -1, Array.Empty<byte>());
            Write(raw, 0);
            Thread.Sleep(35);
            Write(raw, 3, 20);
            Thread.Sleep(35);
            Quiet(host);
            Write(raw, 21, 22, 255, 255, 0, 1, 23, 0, 2, 24, 25);
            Expect(host, id, new byte[] { 20, 21, 22 });
            Expect(host, id, new byte[] { 23 });
            Expect(host, id, new byte[] { 24, 25 });
            host.Send(id, new byte[] { 51, 52 });
            Read(raw, 0, 2, 51, 52);
            Write(raw, 0, 7, 1, 2);
            raw.Client.Shutdown(SocketShutdown.Send);
            Expect(host, id, null);
        }
        foreach (int size in new[] { 0, 8193, 65534 })
        {
            using var raw = Raw(port);
            int id = Introduce(host, raw);
            Write(raw, (byte)(size >> 8), (byte)(size & 255));
            Expect(host, id, null);
            Closed(raw);
        }
        Quiet(host);
    }

    private static void InvalidHandshakes()
    {
        using var host = new LanWire();
        using var client = new LanWire();
        int port = FreePort();
        host.Host(port);
        foreach (int index in new[] { 0, 4, 5 })
        {
            using var raw = Raw(port);
            var hello = (byte[])ClientHello.Clone();
            if (index == 4) hello[index] = 2; // pre-0.8 clients
            else hello[index]++;
            Write(raw, hello);
            Closed(raw);
            Quiet(host);
        }
        var server = Listen();
        try
        {
            int fakePort = ((IPEndPoint)server.LocalEndpoint).Port;
            foreach (int index in new[] { 0, 4, 5, -1 })
            {
                client.Join(Local, fakePort);
                Check(server.Server.Poll(3000000, SelectMode.SelectRead), "Dial failed");
                using var raw = server.AcceptTcpClient();
                raw.ReceiveTimeout = 3000;
                Read(raw, ClientHello);
                if (index == -1) client.Drop(0);
                else
                {
                    var hello = (byte[])HostHello.Clone();
                    hello[index]++;
                    Write(raw, hello);
                }
                Expect(client, 0, null);
                Closed(raw);
                Quiet(client);
            }
        }
        finally { server.Stop(); }
        Join(host, client, port);
    }

    private static void Backpressure()
    {
        using var host = new LanWire();
        int port = FreePort();
        host.Host(port);
        foreach (int size in new[] { 1, 8192 })
        {
            using var raw = Raw(port);
            int id = Introduce(host, raw);
            int max = size == 1 ? 256 : 64;
            var data = new byte[size];
            var flood = new byte[(max + 1) * (size + 2)];
            for (int i = 0; i < flood.Length; i += size + 2)
            {
                flood[i] = (byte)(size >> 8);
                flood[i + 1] = (byte)(size & 255);
            }
            Write(raw, flood);
            Closed(raw); // Do not Poll until overflow has forced a disconnect.
            for (int i = 0; i < max; i++) Expect(host, id, data);
            Expect(host, id, null);
            Quiet(host);
        }
        using (var stuck = Raw(port))
        {
            stuck.ReceiveBufferSize = 4096;
            int id = Introduce(host, stuck);
            var big = new byte[8192];
            var clock = Stopwatch.StartNew();
            for (int i = 0; i < 4096; i++) host.Send(id, big);
            Check(clock.ElapsedMilliseconds < 2000, "Send blocked on a non-reading peer");
            Expect(host, id, null);
        }
        using var healthy = new LanWire();
        Join(host, healthy, port);
        healthy.Send(0, new byte[] { 48 });
        Expect(host, -1, new byte[] { 48 });
    }

    private static void IdleAndTimeout()
    {
        using var host = new LanWire();
        using var client = new LanWire();
        int port = FreePort();
        host.Host(port);
        int healthy = Join(host, client, port);
        using var waiting = new LanWire();
        var fake = Listen();
        TcpClient noReply;
        try
        {
            waiting.Join(Local, ((IPEndPoint)fake.LocalEndpoint).Port);
            Check(fake.Server.Poll(3000000, SelectMode.SelectRead), "Timeout test dial failed");
            noReply = fake.AcceptTcpClient();
        }
        finally { fake.Stop(); }
        using var unresponsive = noReply;
        unresponsive.ReceiveTimeout = 3000;
        Read(unresponsive, ClientHello);
        using var pending = Raw(port);
        using var silent = Raw(port);
        int stale = Introduce(host, silent);
        Write(pending, 83);
        Write(silent, 0, 3, 1);
        var clock = Stopwatch.StartNew();
        pending.ReceiveTimeout = 6500;
        Closed(pending);
        Check(clock.ElapsedMilliseconds >= 4000, "Handshake timed out prematurely");
        Expect(waiting, 0, null, 1500);
        Closed(unresponsive);
        Read(silent, 255, 255);
        Expect(host, stale, null, 5500);
        Check(clock.ElapsedMilliseconds >= 7000, "Silent peer timed out prematurely");
        Quiet(host);
        Quiet(client);
        client.Send(0, new byte[] { 8 });
        Expect(host, healthy, new byte[] { 8 });
        host.Send(healthy, new byte[] { 9 });
        Expect(client, 0, new byte[] { 9 });
        using var replacement = new LanWire();
        Check(Join(host, replacement, port) > stale, "Could not reconnect after timeout");
        host.Dispose();
        Expect(client, 0, null);
        Expect(replacement, 0, null);
        Quiet(host);
        Quiet(client);
        Quiet(replacement);
    }

    private static void Run(string suite, Action[] tests)
    {
        foreach (Action test in tests)
        {
            Console.WriteLine($"RUN  {test.Method.Name}");
            var clock = Stopwatch.StartNew();
            test();
            Console.WriteLine($"PASS {test.Method.Name} ({clock.ElapsedMilliseconds} ms)");
        }
        Console.WriteLine($"{suite} {tests.Length}/{tests.Length} passed");
    }

    public static int Main(string[] args)
    {
        try
        {
            Check(args.Length == 0 || (args.Length == 1 && args[0] == "--recovery-only"), "Invalid option");
            if (args.Length == 0)
                Run("Baseline", new Action[] { TwoPlayers, FailureAndRestart, CapacityAndSwitch,
                    ByteStream, InvalidHandshakes, Backpressure, IdleAndTimeout });
            Run("Recovery", new Action[] { ActiveDropsAndRejoin, DelayedOrderAndRecovery,
                InterruptedFrameAndRejoin, SilentLossAndRejoin });
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }
}
