using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Skybreak
{
    /// <summary>
    /// Manages an optional bundled EasyTier (--no-tun) sidecar process for zero-UAC
    /// cross-network room-code multiplayer. Never modifies system routes or requires admin.
    /// </summary>
    public static class EasyTierBridge
    {
        const string HostVirtualIp = "10.144.200.1";
        const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

        static readonly string[] DefaultPeers =
        {
            "tcp://183.230.36.171:11010",
            "tcp://183.66.27.22:39409",
            "tcp://easytier.weiai.org.cn:11010"
        };

        static readonly object Gate = new object();
        static Process worker;
        static string activeCode;
        static bool isHost;
        static string lastError;

        public static bool Active
        {
            get
            {
                lock (Gate) return worker != null && !worker.HasExited;
            }
        }

        public static string ActiveCode { get { lock (Gate) return activeCode ?? ""; } }
        public static bool IsHost { get { lock (Gate) return isHost; } }
        public static string LastError { get { lock (Gate) return lastError ?? ""; } }
        public static bool BinaryAvailable => !string.IsNullOrEmpty(FindBinary());

        public static string GenerateRoomCode()
        {
            var rng = new Random(Guid.NewGuid().GetHashCode());
            var chars = new char[6];
            for (int i = 0; i < chars.Length; i++) chars[i] = Alphabet[rng.Next(Alphabet.Length)];
            return new string(chars);
        }

        public static bool TryNormalizeRoomCode(string raw, out string code)
        {
            code = null;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string s = raw.Trim().ToUpperInvariant();
            if (s.IndexOf('.') >= 0 || s.IndexOf(':') >= 0) return false;
            if (s.StartsWith("SKY-", StringComparison.Ordinal)) s = s.Substring(4);
            else if (s.StartsWith("SKY", StringComparison.Ordinal) && s.Length == 9) s = s.Substring(3);
            if (s.Length != 6) return false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (!((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))) return false;
            }
            code = s;
            return true;
        }

        public static string FindBinary()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory ?? "";
            var candidates = new List<string>(4);
            if (!string.IsNullOrEmpty(baseDir))
            {
                candidates.Add(Path.Combine(baseDir, "EasyTier", "easytier-core.exe"));
                candidates.Add(Path.Combine(baseDir, "..", "EasyTier", "easytier-core.exe"));
                candidates.Add(Path.Combine(baseDir, "..", "Tools", "EasyTier", "easytier-core.exe"));
                candidates.Add(Path.Combine(baseDir, "..", "..", "Tools", "EasyTier", "easytier-core.exe"));
            }
            candidates.Add(@"F:\EasyTier\easytier-core.exe");

            foreach (string path in candidates)
            {
                try
                {
                    string full = Path.GetFullPath(path);
                    if (File.Exists(full)) return full;
                }
                catch { }
            }
            return null;
        }

        static string[] LoadPeers(string binaryPath)
        {
            var list = new List<string>();
            try
            {
                string dir = Path.GetDirectoryName(binaryPath);
                string peerFile = string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, "peers.txt");
                if (!string.IsNullOrEmpty(peerFile) && File.Exists(peerFile))
                {
                    foreach (string raw in File.ReadAllLines(peerFile, Encoding.UTF8))
                    {
                        string line = raw.Trim();
                        if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                        if (line.IndexOf("://", StringComparison.Ordinal) > 0 && line.IndexOf(' ') < 0)
                            list.Add(line);
                    }
                }
            }
            catch { }
            return list.Count > 0 ? list.ToArray() : DefaultPeers;
        }

        static int AllocateLocalPort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            try
            {
                listener.Start();
                return ((IPEndPoint)listener.LocalEndpoint).Port;
            }
            finally
            {
                listener.Stop();
            }
        }

        public static bool StartHost(string roomCode, out string error)
        {
            error = null;
            if (!TryNormalizeRoomCode(roomCode, out string code))
            {
                error = "房间码格式无效（需 6 位字母或数字）";
                return false;
            }
            return Launch(code, true, 0, out error);
        }

        public static bool StartClient(string roomCode, out int localPort, out string error)
        {
            localPort = 0;
            error = null;
            if (!TryNormalizeRoomCode(roomCode, out string code))
            {
                error = "房间码格式无效（需 6 位字母或数字）";
                return false;
            }
            try { localPort = AllocateLocalPort(); }
            catch (Exception ex)
            {
                error = "无法分配本地转发端口: " + ex.Message;
                return false;
            }
            if (!Launch(code, false, localPort, out error))
            {
                localPort = 0;
                return false;
            }
            return true;
        }

        static bool Launch(string code, bool host, int localPort, out string error)
        {
            error = null;
            string bin = FindBinary();
            if (string.IsNullOrEmpty(bin))
            {
                error = "未找到 EasyTier\\easytier-core.exe";
                lock (Gate) lastError = error;
                return false;
            }

            string[] peers = LoadPeers(bin);
            var sb = new StringBuilder(256);
            sb.Append("--no-tun ");
            if (host) sb.Append("--ipv4 ").Append(HostVirtualIp).Append(' ');
            else sb.Append("--dhcp ");
            sb.Append("--network-name skybreak-r-").Append(code).Append(' ');
            sb.Append("--network-secret skybreak-s-").Append(code).Append(' ');
            sb.Append("--latency-first --multi-thread --enable-kcp-proxy --no-listener --rpc-portal 0 ");
            if (!host && localPort > 0)
            {
                sb.Append("--port-forward tcp://127.0.0.1:").Append(localPort)
                  .Append('/').Append(HostVirtualIp).Append(':').Append(LanWire.Port).Append(' ');
            }
            foreach (string p in peers) sb.Append("-p ").Append(p).Append(' ');

            lock (Gate)
            {
                StopLocked();
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = bin,
                        Arguments = sb.ToString().Trim(),
                        WorkingDirectory = Path.GetDirectoryName(bin) ?? "",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WindowStyle = ProcessWindowStyle.Hidden
                    };
                    worker = Process.Start(psi);
                    if (worker == null)
                    {
                        error = "EasyTier 进程启动返回空";
                        lastError = error;
                        return false;
                    }
                    activeCode = code;
                    isHost = host;
                    lastError = "";
                    return true;
                }
                catch (Exception ex)
                {
                    error = "启动 EasyTier 失败: " + ex.Message;
                    lastError = error;
                    StopLocked();
                    return false;
                }
            }
        }

        public static void Stop()
        {
            lock (Gate) StopLocked();
        }

        static void StopLocked()
        {
            activeCode = null;
            isHost = false;
            if (worker == null) return;
            try
            {
                if (!worker.HasExited) worker.Kill();
            }
            catch { }
            try { worker.Dispose(); } catch { }
            worker = null;
        }
    }
}
