using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Skybreak
{
    public struct RelayProbeResult
    {
        public string Uri;
        public int RttMs;
        public bool Reachable;
    }

    /// <summary>
    /// Manages an optional bundled EasyTier (--no-tun) sidecar process for zero-UAC
    /// cross-network room-code multiplayer. Never modifies system routes or requires admin.
    /// </summary>
    public static class EasyTierBridge
    {
        public const int DefaultProbeTimeoutMs = 1200;
        const int DefaultRelayPort = 11010;
        const int BackgroundProbeCooldownMs = 60000;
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
        static string customRelay = "";
        static string selectedRelayUri = "";
        static string selectedRelayLabel = "优选节点 · 待测速";
        static int lastBestRttMs = -1;
        static string[] probedPeers;
        static bool probing;
        static long lastProbeTickMs = -BackgroundProbeCooldownMs;
        static readonly Stopwatch ProbeClock = Stopwatch.StartNew();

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
        public static bool IsProbing { get { lock (Gate) return probing; } }
        public static int LastBestRttMs { get { lock (Gate) return lastBestRttMs; } }
        public static string SelectedRelayUri { get { lock (Gate) return selectedRelayUri ?? ""; } }
        public static string SelectedRelayLabel { get { lock (Gate) return selectedRelayLabel ?? "优选节点 · 待测速"; } }

        public static string CustomRelay
        {
            get { lock (Gate) return customRelay ?? ""; }
            set
            {
                lock (Gate)
                {
                    if (string.IsNullOrWhiteSpace(value))
                    {
                        customRelay = "";
                        RefreshSelectedLabelLocked();
                        return;
                    }
                    if (!TryNormalizeRelayUri(value, out string normalized))
                        return;
                    customRelay = normalized;
                    RefreshSelectedLabelLocked();
                }
            }
        }

        static bool hasProbedOnce;

        static void RefreshSelectedLabelLocked()
        {
            if (!string.IsNullOrEmpty(customRelay))
            {
                selectedRelayUri = customRelay;
                selectedRelayLabel = FormatRelayLabel(customRelay, -1, true);
                return;
            }
            if (probedPeers != null && probedPeers.Length > 0 && lastBestRttMs >= 0)
            {
                selectedRelayUri = probedPeers[0];
                selectedRelayLabel = FormatRelayLabel(probedPeers[0], lastBestRttMs, false);
                return;
            }
            if (probing)
            {
                selectedRelayUri = probedPeers != null && probedPeers.Length > 0 ? probedPeers[0] : DefaultPeers[0];
                selectedRelayLabel = "优选节点 · 测速中";
                return;
            }
            if (hasProbedOnce)
            {
                selectedRelayUri = "";
                selectedRelayLabel = "无可用公共中继（可填私有中继）";
                return;
            }
            selectedRelayUri = DefaultPeers[0];
            selectedRelayLabel = "优选节点 · 待测速";
        }

        public static string FormatRelayLabel(string uri, int rttMs, bool isCustom = false)
        {
            string host = ShortHost(uri);
            if (isCustom)
            {
                if (rttMs >= 0) return $"私有中继 {host} · {rttMs} ms";
                return string.IsNullOrEmpty(host) ? "私有中继" : $"私有中继 {host}";
            }
            if (rttMs >= 0)
                return string.IsNullOrEmpty(host) ? $"优选节点 · {rttMs} ms" : $"优选节点 {host} · {rttMs} ms";
            return string.IsNullOrEmpty(host) ? "优选节点 · 待测速" : $"优选节点 {host} · 待测速";
        }

        static string ShortHost(string uri)
        {
            if (string.IsNullOrWhiteSpace(uri)) return "";
            if (TryParseRelayEndpoint(uri, out string host, out int port))
                return port == DefaultRelayPort ? host : $"{host}:{port}";
            string s = uri.Trim();
            int scheme = s.IndexOf("://", StringComparison.Ordinal);
            return scheme >= 0 ? s.Substring(scheme + 3) : s;
        }

        public static bool TryNormalizeRelayUri(string raw, out string uri)
        {
            uri = null;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string s = raw.Trim();
            if (s.IndexOfAny(new[] { ' ', '\t', '\r', '\n', '"', '\'' }) >= 0) return false;
            if (s.IndexOf("://", StringComparison.Ordinal) < 0)
                s = "tcp://" + s;
            if (!TryParseRelayEndpoint(s, out string host, out int port)) return false;
            int idx = s.IndexOf("://", StringComparison.Ordinal);
            string scheme = s.Substring(0, idx).ToLowerInvariant();
            if (scheme != "tcp" && scheme != "udp" && scheme != "ws" && scheme != "wss" && scheme != "wg")
                return false;
            uri = $"{scheme}://{host}:{port}";
            return true;
        }

        static bool TryParseRelayEndpoint(string uri, out string host, out int port)
        {
            host = null;
            port = DefaultRelayPort;
            if (string.IsNullOrWhiteSpace(uri)) return false;
            string s = uri.Trim();
            int schemeIdx = s.IndexOf("://", StringComparison.Ordinal);
            if (schemeIdx <= 0) return false;
            string rest = s.Substring(schemeIdx + 3);
            int slashIdx = rest.IndexOf('/');
            if (slashIdx >= 0) rest = rest.Substring(0, slashIdx);
            if (rest.Length == 0) return false;

            int colon = rest.LastIndexOf(':');
            if (colon >= 0)
            {
                host = rest.Substring(0, colon);
                string portText = rest.Substring(colon + 1);
                if (!int.TryParse(portText, out port) || port < 1 || port > 65535)
                    return false;
            }
            else
            {
                host = rest;
                port = DefaultRelayPort;
            }
            if (string.IsNullOrWhiteSpace(host) || host.IndexOfAny(new[] { ' ', ':' }) >= 0)
                return false;
            return true;
        }

        public static string[] SortRelaysByRtt(IEnumerable<RelayProbeResult> results)
        {
            var list = new List<RelayProbeResult>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (results != null)
            {
                foreach (var r in results)
                {
                    if (string.IsNullOrWhiteSpace(r.Uri)) continue;
                    string u = r.Uri.Trim();
                    if (!seen.Add(u)) continue;
                    list.Add(new RelayProbeResult
                    {
                        Uri = u,
                        RttMs = r.RttMs,
                        Reachable = r.Reachable && r.RttMs >= 0
                    });
                }
            }
            list.Sort((a, b) =>
            {
                if (a.Reachable != b.Reachable) return a.Reachable ? -1 : 1;
                if (a.Reachable && a.RttMs != b.RttMs) return a.RttMs.CompareTo(b.RttMs);
                return string.Compare(a.Uri, b.Uri, StringComparison.OrdinalIgnoreCase);
            });
            var ordered = new string[list.Count];
            for (int i = 0; i < list.Count; i++) ordered[i] = list[i].Uri;
            return ordered;
        }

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

        public static string[] LoadConfiguredPeers(string binaryPath = null)
        {
            var list = new List<string>();
            try
            {
                string bin = string.IsNullOrEmpty(binaryPath) ? FindBinary() : binaryPath;
                string dir = string.IsNullOrEmpty(bin) ? null : Path.GetDirectoryName(bin);
                string peerFile = string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, "peers.txt");
                if (!string.IsNullOrEmpty(peerFile) && File.Exists(peerFile))
                {
                    foreach (string raw in File.ReadAllLines(peerFile, Encoding.UTF8))
                    {
                        string line = raw.Trim();
                        if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                        if (TryNormalizeRelayUri(line, out string uri))
                            list.Add(uri);
                    }
                }
            }
            catch { }
            return list.Count > 0 ? list.ToArray() : (string[])DefaultPeers.Clone();
        }

        static string[] LoadPeers(string binaryPath)
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string custom;
            string[] cached;
            lock (Gate)
            {
                custom = customRelay;
                cached = probedPeers;
            }

            if (!string.IsNullOrEmpty(custom) && seen.Add(custom))
                result.Add(custom);
            if (cached != null)
            {
                foreach (string p in cached)
                    if (!string.IsNullOrEmpty(p) && seen.Add(p)) result.Add(p);
            }
            foreach (string p in LoadConfiguredPeers(binaryPath))
                if (!string.IsNullOrEmpty(p) && seen.Add(p)) result.Add(p);

            return result.Count > 0 ? result.ToArray() : (string[])DefaultPeers.Clone();
        }

        public static void EnsureProbedInBackground(bool force = false)
        {
            lock (Gate)
            {
                long now = ProbeClock.ElapsedMilliseconds;
                if (probing) return;
                if (!force && probedPeers != null && now - lastProbeTickMs < BackgroundProbeCooldownMs)
                    return;
                probing = true;
                lastProbeTickMs = now;
                RefreshSelectedLabelLocked();
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await ProbeRelaysAsync(null, DefaultProbeTimeoutMs, CancellationToken.None).ConfigureAwait(false);
                }
                catch { }
                finally
                {
                    lock (Gate)
                    {
                        probing = false;
                        RefreshSelectedLabelLocked();
                    }
                }
            });
        }

        static int probeGeneration;

        public static async Task<RelayProbeResult[]> ProbeRelaysAsync(
            IEnumerable<string> relays = null,
            int timeoutMs = DefaultProbeTimeoutMs,
            CancellationToken cancellationToken = default)
        {
            int myGen = System.Threading.Interlocked.Increment(ref probeGeneration);
            if (timeoutMs <= 0) timeoutMs = DefaultProbeTimeoutMs;
            var targets = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (relays != null)
            {
                foreach (string raw in relays)
                {
                    if (TryNormalizeRelayUri(raw, out string uri) && seen.Add(uri))
                        targets.Add(uri);
                }
            }
            else
            {
                foreach (string p in LoadConfiguredPeers())
                {
                    if (!string.IsNullOrEmpty(p) && seen.Add(p))
                        targets.Add(p);
                }
            }

            if (targets.Count == 0)
                return Array.Empty<RelayProbeResult>();

            var tasks = new Task<RelayProbeResult>[targets.Count];
            for (int i = 0; i < targets.Count; i++)
                tasks[i] = ProbeSingleAsync(targets[i], timeoutMs, cancellationToken);

            RelayProbeResult[] results = await Task.WhenAll(tasks).ConfigureAwait(false);
            string[] sorted = SortRelaysByRtt(results);

            int bestRtt = -1;
            string bestUri = sorted.Length > 0 ? sorted[0] : "";
            for (int i = 0; i < results.Length; i++)
            {
                if (results[i].Reachable && results[i].RttMs >= 0 &&
                    (bestRtt < 0 || results[i].RttMs < bestRtt))
                {
                    bestRtt = results[i].RttMs;
                    bestUri = results[i].Uri;
                }
            }

            lock (Gate)
            {
                if (myGen == probeGeneration && !cancellationToken.IsCancellationRequested)
                {
                    if (relays == null)
                        hasProbedOnce = true;
                    if (relays == null || sorted.Length > 0)
                    {
                        probedPeers = bestRtt >= 0 ? sorted : Array.Empty<string>();
                        lastBestRttMs = bestRtt;
                        if (!string.IsNullOrEmpty(customRelay))
                        {
                            selectedRelayUri = customRelay;
                            selectedRelayLabel = FormatRelayLabel(customRelay, -1, true);
                        }
                        else if (bestRtt >= 0 && !string.IsNullOrEmpty(bestUri))
                        {
                            selectedRelayUri = bestUri;
                            selectedRelayLabel = FormatRelayLabel(bestUri, bestRtt, false);
                        }
                        else
                        {
                            selectedRelayUri = "";
                            selectedRelayLabel = "无可用公共中继（可填私有中继）";
                        }
                    }
                    lastProbeTickMs = ProbeClock.ElapsedMilliseconds;
                }
            }

            Array.Sort(results, (a, b) =>
            {
                if (a.Reachable != b.Reachable) return a.Reachable ? -1 : 1;
                if (a.Reachable && a.RttMs != b.RttMs) return a.RttMs.CompareTo(b.RttMs);
                return string.Compare(a.Uri, b.Uri, StringComparison.OrdinalIgnoreCase);
            });
            return results;
        }

        static async Task<RelayProbeResult> ProbeSingleAsync(string uri, int timeoutMs, CancellationToken ct)
        {
            var res = new RelayProbeResult { Uri = uri, RttMs = -1, Reachable = false };
            if (string.IsNullOrWhiteSpace(uri))
                return res;
            if (uri.StartsWith("udp://", StringComparison.OrdinalIgnoreCase) || uri.StartsWith("wg://", StringComparison.OrdinalIgnoreCase))
                return res;
            if (!TryParseRelayEndpoint(uri, out string host, out int port))
                return res;

            var sw = Stopwatch.StartNew();
            using var client = new TcpClient();
            try
            {
                client.NoDelay = true;
                Task connectTask = client.ConnectAsync(host, port);
                Task delayTask = Task.Delay(timeoutMs, ct);
                Task finished = await Task.WhenAny(connectTask, delayTask).ConfigureAwait(false);
                if (finished != connectTask)
                {
                    // Observe any faulted background connect task to avoid unobserved exceptions.
                    _ = connectTask.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                    return res;
                }
                await connectTask.ConfigureAwait(false);
                sw.Stop();
                res.RttMs = (int)Math.Max(1, sw.ElapsedMilliseconds);
                res.Reachable = true;
            }
            catch
            {
                res.Reachable = false;
                res.RttMs = -1;
            }
            return res;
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
                    for (int probeStep = 0; probeStep < 4; probeStep++)
                    {
                        if (worker.HasExited)
                        {
                            int codeExit = 0;
                            try { codeExit = worker.ExitCode; } catch { }
                            error = $"EasyTier 进程启动后立即退出 (code={codeExit})";
                            lastError = error;
                            StopLocked();
                            return false;
                        }
                        Thread.Sleep(50);
                    }
                    activeCode = code;
                    isHost = host;
                    lastError = "";
                    if (!string.IsNullOrEmpty(customRelay))
                    {
                        selectedRelayUri = customRelay;
                        selectedRelayLabel = FormatRelayLabel(customRelay, -1, true);
                    }
                    else if (peers.Length > 0)
                    {
                        selectedRelayUri = peers[0];
                        if (lastBestRttMs >= 0)
                            selectedRelayLabel = FormatRelayLabel(peers[0], lastBestRttMs, false);
                    }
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
                if (!worker.HasExited)
                {
                    worker.Kill();
                    worker.WaitForExit(300);
                }
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogWarning("[EasyTier] StopLocked Kill 失败: " + ex.Message);
            }
            try { worker.Dispose(); } catch { }
            worker = null;
        }
    }
}
