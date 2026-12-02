using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace DynamicIsland.Services;

public sealed class LanClientDevice
{
    public string DeviceId { get; init; } = "";
    public string Name { get; set; } = "Thiết bị LAN";
    public string RemoteIp { get; set; } = "";
    public string UserAgent { get; set; } = "";
    public string Status { get; set; } = "Approved"; // Approved, Pending, Blocked
    public DateTime FirstSeen { get; init; } = DateTime.Now;
    public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;
    public bool IsOnline => (DateTime.UtcNow - LastSeenUtc) < TimeSpan.FromSeconds(7);
}

public sealed class SharedFileEntry
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..8];
    public string FilePath { get; init; } = "";
    public string FileName { get; init; } = "";
    public long Size { get; init; }
    public string TargetDeviceId { get; set; } = "";   // empty = all approved devices
    public string TargetDeviceName { get; set; } = "Tất cả thiết bị";
    public int Downloads { get; set; }
}

public sealed class LanTransferEntry
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..8];
    public string FileName { get; init; } = "";
    public string SavedPath { get; set; } = "";
    public bool IsIncoming { get; init; } // true = Device -> PC, false = PC -> Device
    public string DeviceId { get; init; } = "";
    public string DeviceName { get; set; } = "Thiết bị LAN";
    public long TotalBytes { get; init; }
    public long TransferredBytes { get; set; }
    public double SpeedBytesPerSec { get; set; }
    public string State { get; set; } = "Running"; // Running, Pending, Done, Discarded, Error
    public string Error { get; set; } = "";
    public DateTime StartedAt { get; init; } = DateTime.Now;
}

public sealed class SharedTextEntry
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..8];
    public string Text { get; init; } = "";
    public bool IsFromPhone { get; init; }
    public string SenderName { get; init; } = "";
    public string TargetDeviceId { get; set; } = "";
    public DateTime CreatedAt { get; init; } = DateTime.Now;
}

/// <summary>
/// Two-way LAN file sharing server over raw TcpListener (no admin rights needed).
/// Supports per-device identification, naming, access approval/blocking, targeted file sharing,
/// and 64KB chunk streaming with live progress on both PC and remote browsers.
/// </summary>
public sealed class LanShareService : IDisposable
{
    public const int DefaultPort = 47892;

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private readonly object _lock = new();
    private readonly List<SharedFileEntry> _shared = [];
    private readonly List<SharedTextEntry> _texts = [];
    private readonly List<LanTransferEntry> _transfers = [];
    private readonly Dictionary<string, LanClientDevice> _devices = new(StringComparer.OrdinalIgnoreCase);
    private long _lastNotifyTicks;

    public bool Running { get; private set; }
    public int Port { get; private set; } = DefaultPort;
    public string LanIp { get; private set; } = "127.0.0.1";
    public string Url => $"http://{LanIp}:{Port}";
    public bool RequireApproval { get; set; }

    public int OnlineDeviceCount
    {
        get { lock (_lock) return _devices.Values.Count(d => d.IsOnline && d.Status != "Blocked"); }
    }

    public bool PhoneConnected => Running && OnlineDeviceCount > 0;

    public IReadOnlyList<LanClientDevice> Devices
    {
        get
        {
            lock (_lock)
            {
                return _devices.Values
                    .OrderByDescending(d => d.Status == "Pending")
                    .ThenByDescending(d => d.IsOnline)
                    .ThenByDescending(d => d.LastSeenUtc)
                    .Select(d => new LanClientDevice
                    {
                        DeviceId = d.DeviceId,
                        Name = d.Name,
                        RemoteIp = d.RemoteIp,
                        UserAgent = d.UserAgent,
                        Status = d.Status,
                        FirstSeen = d.FirstSeen,
                        LastSeenUtc = d.LastSeenUtc,
                    })
                    .ToList();
            }
        }
    }

    public string ReceiveFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "liuxinh");

    private string StagingFolder { get; } = Path.Combine(Path.GetTempPath(), "liuxinh-share");

    public event Action? Changed;
    public event Action<SharedTextEntry>? TextReceived;

    public IReadOnlyList<SharedFileEntry> SharedFiles
    {
        get { lock (_lock) return _shared.ToList(); }
    }

    public IReadOnlyList<SharedTextEntry> SharedTexts
    {
        get { lock (_lock) return _texts.ToList(); }
    }

    public void AddSharedText(string text, string? targetDeviceId = null)
    {
        text = text.Trim();
        if (text.Length == 0) return;
        lock (_lock)
        {
            _texts.Insert(0, new SharedTextEntry
            {
                Text = text,
                IsFromPhone = false,
                SenderName = Environment.MachineName,
                TargetDeviceId = targetDeviceId ?? "",
            });
            if (_texts.Count > 40) _texts.RemoveRange(40, _texts.Count - 40);
        }
        Notify(force: true);
    }

    public void RemoveSharedText(string id)
    {
        lock (_lock) _texts.RemoveAll(x => x.Id == id);
        Notify(force: true);
    }

    public IReadOnlyList<LanTransferEntry> Transfers
    {
        get { lock (_lock) return _transfers.ToList(); }
    }

    public static (string Glyph, string Hex, string Emoji, string Kind) GetFileTypeVisual(string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext switch
        {
            ".jpg" or ".jpeg" or ".png" or ".webp" or ".gif" or ".bmp" or ".heic" or ".svg"
                => ("\uEB9F", "#22B8FF", "🖼️", "Ảnh"),
            ".mp4" or ".mkv" or ".mov" or ".avi" or ".webm" or ".flv"
                => ("\uE714", "#A855F7", "🎬", "Video"),
            ".mp3" or ".wav" or ".flac" or ".m4a" or ".aac" or ".ogg"
                => ("\uE8D6", "#EC4899", "🎵", "Nhạc"),
            ".pdf"
                => ("\uEA90", "#FF4D6D", "📕", "PDF"),
            ".doc" or ".docx" or ".rtf" or ".txt" or ".md"
                => ("\uE8A5", "#3B82F6", "📄", "Tài liệu"),
            ".xls" or ".xlsx" or ".csv"
                => ("\uE80A", "#22C55E", "📊", "Bảng tính"),
            ".ppt" or ".pptx"
                => ("\uE8A1", "#F97316", "📽️", "Slide"),
            ".zip" or ".rar" or ".7z" or ".tar" or ".gz"
                => ("\uF012", "#F59E0B", "📦", "Nén"),
            ".exe" or ".msi" or ".apk" or ".bat" or ".ps1"
                => ("\uE756", "#14B8A6", "⚙️", "Ứng dụng"),
            _ => ("\uE8A5", "#64748B", "📁", "Tệp"),
        };
    }

    public void Start()
    {
        if (Running)
        {
            RefreshIp();
            return;
        }
        LanIp = DetectLanIp();
        Directory.CreateDirectory(ReceiveFolder);

        for (int p = DefaultPort; p < DefaultPort + 10; p++)
        {
            try
            {
                var l = new TcpListener(IPAddress.Any, p);
                l.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                l.Start();
                _listener = l;
                Port = p;
                break;
            }
            catch (Exception ex)
            {
                Log.Write($"LanShare: port {p} bind failed: {ex.Message}");
            }
        }

        if (_listener == null)
        {
            Log.Write("LanShare: failed to bind any port");
            return;
        }

        Running = true;
        _cts = new CancellationTokenSource();
        Log.Write($"LanShare: listening on {Url}");
        _ = Task.Run(() => AcceptLoopAsync(_cts.Token));
        Notify(force: true);
    }

    public void RefreshIp()
    {
        var ip = DetectLanIp();
        if (!string.Equals(ip, LanIp, StringComparison.Ordinal))
        {
            LanIp = ip;
            Log.Write($"LanShare: IP updated to {Url}");
            Notify(force: true);
        }
    }

    public void SetDeviceStatus(string deviceId, string status)
    {
        lock (_lock)
        {
            if (_devices.TryGetValue(deviceId, out var dev))
                dev.Status = status;
        }
        Notify(force: true);
    }

    public void RenameDevice(string deviceId, string newName)
    {
        newName = newName.Trim();
        if (string.IsNullOrEmpty(newName)) return;
        lock (_lock)
        {
            if (_devices.TryGetValue(deviceId, out var dev))
                dev.Name = newName;
            foreach (var f in _shared.Where(x => string.Equals(x.TargetDeviceId, deviceId, StringComparison.OrdinalIgnoreCase)))
                f.TargetDeviceName = newName;
            foreach (var t in _transfers.Where(x => string.Equals(x.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase)))
                t.DeviceName = newName;
        }
        Notify(force: true);
    }

    public void RemoveDevice(string deviceId)
    {
        lock (_lock) _devices.Remove(deviceId);
        Notify(force: true);
    }

    public void SetRequireApproval(bool required)
    {
        RequireApproval = required;
        Notify(force: true);
    }

    private LanClientDevice TouchDevice(string? rawId, string? rawName, string remoteIp, string userAgent)
    {
        string id = !string.IsNullOrWhiteSpace(rawId)
            ? new string(rawId.Trim().Where(c => char.IsLetterOrDigit(c) || c is '-' or '_').Take(24).ToArray())
            : "";
        if (string.IsNullOrEmpty(id))
            id = "ip_" + remoteIp.Replace('.', '_').Replace(':', '_');

        lock (_lock)
        {
            if (!_devices.TryGetValue(id, out var dev))
            {
                string defaultName = !string.IsNullOrWhiteSpace(rawName)
                    ? rawName.Trim()
                    : ParseFriendlyDeviceName(userAgent, remoteIp);
                dev = new LanClientDevice
                {
                    DeviceId = id,
                    Name = defaultName,
                    RemoteIp = remoteIp,
                    UserAgent = userAgent,
                    Status = RequireApproval ? "Pending" : "Approved",
                };
                _devices[id] = dev;
                Notify(force: true);
            }
            else
            {
                bool wasOffline = !dev.IsOnline;
                dev.LastSeenUtc = DateTime.UtcNow;
                if (!string.IsNullOrEmpty(remoteIp)) dev.RemoteIp = remoteIp;
                if (!string.IsNullOrWhiteSpace(rawName) && rawName.Trim() != dev.Name)
                    dev.Name = rawName.Trim();
                if (wasOffline) Notify(force: true);
            }
            return dev;
        }
    }

    private static string ParseFriendlyDeviceName(string ua, string ip)
    {
        var u = ua.ToLowerInvariant();
        string os = u.Contains("iphone") ? "iPhone"
                  : u.Contains("ipad") ? "iPad"
                  : u.Contains("android") ? "Android"
                  : u.Contains("windows") ? "Windows PC"
                  : u.Contains("mac os") || u.Contains("macintosh") ? "Mac"
                  : "Thiết bị";
        string browser = u.Contains("edg/") ? "Edge"
                       : u.Contains("zalo") ? "Zalo"
                       : u.Contains("crios") || u.Contains("chrome") ? "Chrome"
                       : u.Contains("safari") ? "Safari"
                       : "";
        string suffix = ip.Split('.').LastOrDefault() ?? "";
        return string.IsNullOrEmpty(browser)
            ? (string.IsNullOrEmpty(suffix) ? os : $"{os} (.{suffix})")
            : $"{os} · {browser}";
    }

    private static bool? _fwRuleCached;

    public static bool IsFirewallRulePresent(bool refresh = false)
    {
        if (!refresh && _fwRuleCached is bool cached) return cached;
        try
        {
            var psi = new ProcessStartInfo("netsh", "advfirewall firewall show rule name=\"liuxinh LAN Share\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var p = Process.Start(psi);
            if (p == null) return false;
            var outText = p.StandardOutput.ReadToEnd();
            p.WaitForExit(3000);
            bool ok = p.ExitCode == 0 && outText.Contains("47892", StringComparison.Ordinal);
            _fwRuleCached = ok;
            return ok;
        }
        catch { return false; }
    }

    public static bool OpenFirewallPort()
    {
        try
        {
            var psi = new ProcessStartInfo("netsh",
                "advfirewall firewall add rule name=\"liuxinh LAN Share\" dir=in action=allow protocol=TCP localport=47892-47902 profile=private,public")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            using var p = Process.Start(psi);
            if (p == null) return false;
            p.WaitForExit(15000);
            _fwRuleCached = null;
            return p.ExitCode == 0 && IsFirewallRulePresent(refresh: true);
        }
        catch (Exception ex)
        {
            Log.Write($"LanShare: OpenFirewallPort failed: {ex.Message}");
            return false;
        }
    }

    public void Stop()
    {
        if (!Running) return;
        Running = false;
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        _listener = null;
        _cts?.Dispose();
        _cts = null;
        CleanupStaging();
        Notify(force: true);
    }

    public string? AcceptIncoming(string transferId)
    {
        LanTransferEntry? tx;
        lock (_lock) tx = _transfers.FirstOrDefault(t => t.Id == transferId && t.IsIncoming && t.State == "Pending");
        if (tx == null || !File.Exists(tx.SavedPath)) return null;

        try
        {
            Directory.CreateDirectory(ReceiveFolder);
            var dest = UniquePath(ReceiveFolder, tx.FileName);
            File.Move(tx.SavedPath, dest, overwrite: false);
            tx.SavedPath = dest;
            tx.State = "Done";
            Notify(force: true);
            return dest;
        }
        catch (Exception ex)
        {
            tx.State = "Error";
            tx.Error = ex.Message;
            Notify(force: true);
            return null;
        }
    }

    public void DiscardIncoming(string transferId)
    {
        LanTransferEntry? tx;
        lock (_lock) tx = _transfers.FirstOrDefault(t => t.Id == transferId && t.IsIncoming);
        if (tx == null) return;
        try
        {
            if (tx.State == "Pending" && File.Exists(tx.SavedPath)) File.Delete(tx.SavedPath);
        }
        catch { }
        tx.State = "Discarded";
        Notify(force: true);
    }

    private void CleanupStaging()
    {
        try
        {
            if (Directory.Exists(StagingFolder))
                Directory.Delete(StagingFolder, recursive: true);
        }
        catch { }
    }

    public void AddFiles(IEnumerable<string> paths, string targetDeviceId = "")
    {
        bool added = false;
        lock (_lock)
        {
            string targetName = "Tất cả thiết bị";
            if (!string.IsNullOrEmpty(targetDeviceId) && _devices.TryGetValue(targetDeviceId, out var dev))
                targetName = dev.Name;

            foreach (var p in paths)
            {
                if (!File.Exists(p)) continue;
                var existing = _shared.FirstOrDefault(x => string.Equals(x.FilePath, p, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    // Allow retargeting an already shared file to the newly picked device
                    existing.TargetDeviceId = targetDeviceId;
                    existing.TargetDeviceName = targetName;
                    added = true;
                    continue;
                }
                var fi = new FileInfo(p);
                _shared.Insert(0, new SharedFileEntry
                {
                    FilePath = p,
                    FileName = fi.Name,
                    Size = fi.Length,
                    TargetDeviceId = targetDeviceId,
                    TargetDeviceName = targetName,
                });
                added = true;
            }
        }
        if (added) Notify(force: true);
    }

    public void RetargetFile(string id, string targetDeviceId)
    {
        lock (_lock)
        {
            var entry = _shared.FirstOrDefault(x => x.Id == id);
            if (entry == null) return;
            entry.TargetDeviceId = targetDeviceId;
            entry.TargetDeviceName = !string.IsNullOrEmpty(targetDeviceId) && _devices.TryGetValue(targetDeviceId, out var d)
                ? d.Name
                : "Tất cả thiết bị";
        }
        Notify(force: true);
    }

    public void RemoveSharedFile(string id)
    {
        lock (_lock) _shared.RemoveAll(x => x.Id == id);
        Notify(force: true);
    }

    public void ClearTransfers()
    {
        lock (_lock) _transfers.RemoveAll(t => t.State != "Running");
        Notify(force: true);
    }

    private void Notify(bool force = false)
    {
        long now = Environment.TickCount64;
        if (!force && now - _lastNotifyTicks < 140) return;
        _lastNotifyTicks = now;
        Changed?.Invoke();
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener != null)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(ct); }
            catch { break; }
            _ = Task.Run(() => HandleClientAsync(client, ct), ct);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;
                string remoteIp = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.MapToIPv4().ToString() ?? "";
                using var stream = client.GetStream();

                var headerBuf = new byte[16384];
                int headerRead = 0;
                int headerEnd = -1;

                using (var hdrCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    hdrCts.CancelAfter(5000);
                    while (headerRead < headerBuf.Length)
                    {
                        int n = await stream.ReadAsync(headerBuf.AsMemory(headerRead, headerBuf.Length - headerRead), hdrCts.Token);
                        if (n <= 0) return;
                        headerRead += n;
                        headerEnd = FindHeaderEnd(headerBuf, headerRead);
                        if (headerEnd >= 0) break;
                    }
                }
                if (headerEnd < 0) return;

                var headerText = Encoding.UTF8.GetString(headerBuf, 0, headerEnd);
                var lines = headerText.Split("\r\n");
                if (lines.Length == 0) return;

                var reqParts = lines[0].Split(' ');
                if (reqParts.Length < 2) return;
                var method = reqParts[0].ToUpperInvariant();
                var rawTarget = reqParts[1];

                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 1; i < lines.Length; i++)
                {
                    int colon = lines[i].IndexOf(':');
                    if (colon > 0)
                        headers[lines[i][..colon].Trim()] = lines[i][(colon + 1)..].Trim();
                }

                int bodyOffset = headerEnd + 4;
                int leftoverLen = headerRead - bodyOffset;

                var qIdx = rawTarget.IndexOf('?');
                var path = qIdx >= 0 ? rawTarget[..qIdx] : rawTarget;
                var query = qIdx >= 0 ? rawTarget[(qIdx + 1)..] : "";

                if (path == "/favicon.ico")
                {
                    await WriteResponseAsync(stream, "204 No Content", "image/x-icon", "", ct);
                    return;
                }

                string ua = headers.TryGetValue("User-Agent", out var u) ? u : "";
                string did = ExtractQueryParam(query, "did");
                if (string.IsNullOrEmpty(did) && headers.TryGetValue("X-Device-Id", out var hdid)) did = hdid;
                string dname = ExtractQueryParam(query, "dname");
                if (string.IsNullOrEmpty(dname) && headers.TryGetValue("X-Device-Name", out var hdname)) dname = hdname;

                if ((method == "GET" || method == "HEAD") && (path == "/" || path == "/index.html"))
                {
                    await WriteResponseAsync(stream, "200 OK", "text/html; charset=utf-8", MobileHtml, ct, headOnly: method == "HEAD");
                    return;
                }

                var dev = TouchDevice(did, dname, remoteIp, ua);

                if ((method == "GET" || method == "HEAD") && path == "/api/state")
                {
                    var stateJson = BuildStateJson(dev);
                    await WriteResponseAsync(stream, "200 OK", "application/json; charset=utf-8", stateJson, ct, headOnly: method == "HEAD");
                    return;
                }

                if (method == "POST" && path == "/api/rename")
                {
                    var newName = ExtractQueryParam(query, "name");
                    if (!string.IsNullOrWhiteSpace(newName)) RenameDevice(dev.DeviceId, newName);
                    await WriteResponseAsync(stream, "200 OK", "application/json; charset=utf-8", "{\"ok\":true}", ct);
                    return;
                }

                if (dev.Status == "Blocked" || (RequireApproval && dev.Status != "Approved"))
                {
                    await WriteResponseAsync(stream, "403 Forbidden", "application/json; charset=utf-8", "{\"error\":\"Device not approved\"}", ct);
                    return;
                }

                if (method == "GET" && path.StartsWith("/download/"))
                {
                    var id = path["/download/".Length..];
                    await HandleDownloadAsync(stream, id, dev, ct);
                    return;
                }

                if (method == "POST" && path == "/upload")
                {
                    long contentLen = headers.TryGetValue("Content-Length", out var cl) && long.TryParse(cl, out var v) ? v : -1;
                    var fileName = ExtractQueryParam(query, "name");
                    if (string.IsNullOrWhiteSpace(fileName)) fileName = $"file_{DateTime.Now:HHmmss}.bin";
                    await HandleUploadAsync(stream, fileName, contentLen, dev, headerBuf, bodyOffset, leftoverLen, ct);
                    return;
                }

                if (method == "POST" && path == "/api/text")
                {
                    long contentLen = headers.TryGetValue("Content-Length", out var cl) && long.TryParse(cl, out var v) ? v : 0;
                    await HandleTextUploadAsync(stream, contentLen, dev, headerBuf, bodyOffset, leftoverLen, ct);
                    return;
                }

                await WriteResponseAsync(stream, "404 Not Found", "text/plain; charset=utf-8", "Not found", ct);
            }
            catch { }
            finally
            {
                try { client.Client.Shutdown(SocketShutdown.Send); } catch { }
            }
        }
    }

    private async Task HandleDownloadAsync(NetworkStream stream, string id, LanClientDevice dev, CancellationToken ct)
    {
        SharedFileEntry? entry;
        lock (_lock)
        {
            entry = _shared.FirstOrDefault(x => x.Id == id &&
                (string.IsNullOrEmpty(x.TargetDeviceId) || string.Equals(x.TargetDeviceId, dev.DeviceId, StringComparison.OrdinalIgnoreCase)));
        }
        if (entry == null || !File.Exists(entry.FilePath))
        {
            await WriteResponseAsync(stream, "404 Not Found", "text/plain; charset=utf-8", "File not found", ct);
            return;
        }

        var fi = new FileInfo(entry.FilePath);
        var transfer = new LanTransferEntry
        {
            FileName = entry.FileName,
            SavedPath = entry.FilePath,
            IsIncoming = false,
            DeviceId = dev.DeviceId,
            DeviceName = dev.Name,
            TotalBytes = fi.Length,
            State = "Running",
        };
        lock (_lock)
        {
            _transfers.Insert(0, transfer);
            if (_transfers.Count > 30) _transfers.RemoveAt(_transfers.Count - 1);
        }
        Notify(force: true);

        try
        {
            var encodedName = Uri.EscapeDataString(entry.FileName);
            var hdr = $"HTTP/1.1 200 OK\r\n" +
                      $"Content-Type: application/octet-stream\r\n" +
                      $"Content-Length: {fi.Length}\r\n" +
                      $"Content-Disposition: attachment; filename*=UTF-8''{encodedName}\r\n" +
                      $"Connection: close\r\n\r\n";
            var hdrBytes = Encoding.UTF8.GetBytes(hdr);
            await stream.WriteAsync(hdrBytes, ct);

            var sw = Stopwatch.StartNew();
            var buf = new byte[65536];
            using var fs = new FileStream(entry.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536, useAsync: true);
            int n;
            while ((n = await fs.ReadAsync(buf, ct)) > 0)
            {
                await stream.WriteAsync(buf.AsMemory(0, n), ct);
                transfer.TransferredBytes += n;
                double sec = Math.Max(0.05, sw.Elapsed.TotalSeconds);
                transfer.SpeedBytesPerSec = transfer.TransferredBytes / sec;
                Notify();
            }

            entry.Downloads++;
            transfer.State = "Done";
            Notify(force: true);
        }
        catch (Exception ex)
        {
            transfer.State = "Error";
            transfer.Error = ex.Message;
            Notify(force: true);
        }
    }

    private async Task HandleUploadAsync(
        NetworkStream stream, string rawFileName, long contentLength, LanClientDevice dev,
        byte[] initialBuf, int bodyOffset, int leftoverLen, CancellationToken ct)
    {
        if (contentLength < 0)
        {
            await WriteResponseAsync(stream, "400 Bad Request", "application/json", "{\"error\":\"Missing Content-Length\"}", ct);
            return;
        }

        var safeName = SanitizeFileName(rawFileName);
        Directory.CreateDirectory(StagingFolder);
        var savePath = UniquePath(StagingFolder, safeName);

        var transfer = new LanTransferEntry
        {
            FileName = safeName,
            SavedPath = savePath,
            IsIncoming = true,
            DeviceId = dev.DeviceId,
            DeviceName = dev.Name,
            TotalBytes = contentLength,
            State = "Running",
        };
        lock (_lock)
        {
            _transfers.Insert(0, transfer);
            if (_transfers.Count > 30) _transfers.RemoveAt(_transfers.Count - 1);
        }
        Notify(force: true);

        try
        {
            var sw = Stopwatch.StartNew();
            using (var fs = new FileStream(savePath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true))
            {
                long remaining = contentLength;
                if (leftoverLen > 0)
                {
                    int take = (int)Math.Min(leftoverLen, remaining);
                    await fs.WriteAsync(initialBuf.AsMemory(bodyOffset, take), ct);
                    remaining -= take;
                    transfer.TransferredBytes += take;
                }

                var buf = new byte[65536];
                while (remaining > 0)
                {
                    int toRead = (int)Math.Min(buf.Length, remaining);
                    using var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    readCts.CancelAfter(30000);
                    int n = await stream.ReadAsync(buf.AsMemory(0, toRead), readCts.Token);
                    if (n <= 0) throw new IOException("Kết nối bị ngắt giữa chừng");
                    await fs.WriteAsync(buf.AsMemory(0, n), ct);
                    remaining -= n;
                    transfer.TransferredBytes += n;
                    double sec = Math.Max(0.05, sw.Elapsed.TotalSeconds);
                    transfer.SpeedBytesPerSec = transfer.TransferredBytes / sec;
                    Notify();
                }
            }

            transfer.State = "Pending";
            Notify(force: true);
            await WriteResponseAsync(stream, "200 OK", "application/json; charset=utf-8",
                JsonSerializer.Serialize(new { ok = true, file = transfer.FileName }), ct);
        }
        catch (Exception ex)
        {
            transfer.State = "Error";
            transfer.Error = ex.Message;
            try { if (File.Exists(savePath)) File.Delete(savePath); } catch { }
            Notify(force: true);
            try { await WriteResponseAsync(stream, "500 Internal Server Error", "application/json", "{\"ok\":false}", ct); } catch { }
        }
    }

    private async Task HandleTextUploadAsync(NetworkStream stream, long contentLen, LanClientDevice dev, byte[] headerBuf, int bodyOffset, int leftoverLen, CancellationToken ct)
    {
        if (contentLen <= 0 || contentLen > 65536)
        {
            await WriteResponseAsync(stream, "400 Bad Request", "application/json", "{\"ok\":false}", ct);
            return;
        }
        var data = new byte[contentLen];
        int filled = 0;
        if (leftoverLen > 0)
        {
            int copy = (int)Math.Min(leftoverLen, contentLen);
            Array.Copy(headerBuf, bodyOffset, data, 0, copy);
            filled = copy;
        }
        while (filled < contentLen)
        {
            int n = await stream.ReadAsync(data.AsMemory(filled, (int)contentLen - filled), ct);
            if (n <= 0) break;
            filled += n;
        }
        var raw = Encoding.UTF8.GetString(data, 0, filled).Trim();
        string text = raw;
        if (raw.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(raw);
                if (doc.RootElement.TryGetProperty("text", out var t)) text = t.GetString()?.Trim() ?? "";
            }
            catch { }
        }
        if (string.IsNullOrWhiteSpace(text))
        {
            await WriteResponseAsync(stream, "400 Bad Request", "application/json", "{\"ok\":false}", ct);
            return;
        }
        var entry = new SharedTextEntry
        {
            Text = text,
            IsFromPhone = true,
            SenderName = dev.Name,
            TargetDeviceId = dev.DeviceId,
        };
        lock (_lock)
        {
            _texts.Insert(0, entry);
            if (_texts.Count > 40) _texts.RemoveRange(40, _texts.Count - 40);
        }
        Notify(force: true);
        try { TextReceived?.Invoke(entry); } catch { }
        await WriteResponseAsync(stream, "200 OK", "application/json; charset=utf-8", "{\"ok\":true}", ct);
    }

    private string BuildStateJson(LanClientDevice dev)
    {
        bool allowed = dev.Status != "Blocked" && (!RequireApproval || dev.Status == "Approved");
        lock (_lock)
        {
            return JsonSerializer.Serialize(new
            {
                pcName = Environment.MachineName,
                deviceId = dev.DeviceId,
                deviceName = dev.Name,
                deviceStatus = dev.Status == "Blocked" ? "Blocked" : (allowed ? "Approved" : "Pending"),
                files = allowed
                    ? _shared
                        .Where(f => string.IsNullOrEmpty(f.TargetDeviceId) || string.Equals(f.TargetDeviceId, dev.DeviceId, StringComparison.OrdinalIgnoreCase))
                        .Select(f =>
                        {
                            var vis = GetFileTypeVisual(f.FileName);
                            return new
                            {
                                id = f.Id,
                                name = f.FileName,
                                emoji = vis.Emoji,
                                kind = vis.Kind,
                                targeted = !string.IsNullOrEmpty(f.TargetDeviceId),
                                size = f.Size,
                                sizeText = FormatSize(f.Size),
                                downloads = f.Downloads,
                            };
                        })
                    : [],
                texts = allowed
                    ? _texts
                        .Where(x => string.IsNullOrEmpty(x.TargetDeviceId) || string.Equals(x.TargetDeviceId, dev.DeviceId, StringComparison.OrdinalIgnoreCase))
                        .Select(x => new
                        {
                            id = x.Id,
                            text = x.Text,
                            fromPhone = x.IsFromPhone,
                            sender = x.SenderName,
                            time = x.CreatedAt.ToString("HH:mm"),
                        })
                    : [],
                transfers = allowed
                    ? _transfers
                        .Where(t => string.Equals(t.DeviceId, dev.DeviceId, StringComparison.OrdinalIgnoreCase))
                        .Take(12)
                        .Select(t =>
                        {
                            var vis = GetFileTypeVisual(t.FileName);
                            return new
                            {
                                id = t.Id,
                                name = t.FileName,
                                emoji = vis.Emoji,
                                incoming = t.IsIncoming,
                                deviceName = t.DeviceName,
                                total = t.TotalBytes,
                                done = t.TransferredBytes,
                                pct = t.TotalBytes > 0 ? Math.Min(100, (int)(t.TransferredBytes * 100 / t.TotalBytes)) : 100,
                                speedText = t.SpeedBytesPerSec > 0 ? $"{FormatSize((long)t.SpeedBytesPerSec)}/s" : "",
                                state = t.State,
                            };
                        })
                    : [],
            });
        }
    }

    private static async Task WriteResponseAsync(NetworkStream stream, string status, string contentType, string body, CancellationToken ct, bool headOnly = false)
    {
        var bodyBytes = Encoding.UTF8.GetBytes(body);
        var hdr = $"HTTP/1.1 {status}\r\n" +
                  $"Content-Type: {contentType}\r\n" +
                  $"Content-Length: {bodyBytes.Length}\r\n" +
                  $"Cache-Control: no-store\r\n" +
                  $"Connection: close\r\n\r\n";
        var hdrBytes = Encoding.UTF8.GetBytes(hdr);
        await stream.WriteAsync(hdrBytes, ct);
        if (!headOnly && bodyBytes.Length > 0)
            await stream.WriteAsync(bodyBytes, ct);
        await stream.FlushAsync(ct);
    }

    private static int FindHeaderEnd(byte[] buf, int len)
    {
        for (int i = 0; i <= len - 4; i++)
            if (buf[i] == '\r' && buf[i + 1] == '\n' && buf[i + 2] == '\r' && buf[i + 3] == '\n')
                return i;
        return -1;
    }

    private static string ExtractQueryParam(string query, string key)
    {
        foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            if (eq > 0 && string.Equals(part[..eq], key, StringComparison.OrdinalIgnoreCase))
                return Uri.UnescapeDataString(part[(eq + 1)..].Replace('+', ' '));
        }
        return "";
    }

    private static string SanitizeFileName(string name)
    {
        name = Path.GetFileName(name);
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return string.IsNullOrWhiteSpace(name) ? $"file_{DateTime.Now:HHmmss}.bin" : name;
    }

    private static string UniquePath(string dir, string name)
    {
        var path = Path.Combine(dir, name);
        if (!File.Exists(path)) return path;
        var stem = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name);
        for (int i = 2; i < 9999; i++)
        {
            var candidate = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!File.Exists(candidate)) return candidate;
        }
        return Path.Combine(dir, $"{stem}_{Guid.NewGuid():N}{ext}");
    }

    public static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:0.0} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024):0.0} MB";
        return $"{bytes / (1024.0 * 1024 * 1024):0.00} GB";
    }

    public static string DetectLanIp()
    {
        string? fallback = null;
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var desc = (ni.Description + " " + ni.Name).ToLowerInvariant();
                if (desc.Contains("virtual") || desc.Contains("vmware") || desc.Contains("vbox") ||
                    desc.Contains("vethernet") || desc.Contains("wsl") || desc.Contains("hyper-v") ||
                    desc.Contains("tailscale") || desc.Contains("zerotier") || desc.Contains("wireguard") ||
                    desc.Contains("nordlynx") || desc.Contains("clash") || desc.Contains("sing-box") ||
                    desc.Contains("radmin") || desc.Contains("hamachi") || desc.Contains("wintun"))
                    continue;

                var props = ni.GetIPProperties();
                bool hasGateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork);
                foreach (var ua in props.UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var ip = ua.Address.ToString();
                    if (ip.StartsWith("169.254.")) continue;
                    if (hasGateway && (ip.StartsWith("192.168.") || ip.StartsWith("10.") || ip.StartsWith("172.")))
                        return ip;
                    fallback ??= ip;
                }
            }
        }
        catch { }
        return fallback ?? "127.0.0.1";
    }

    public void Dispose() => Stop();

    private const string MobileHtml = """
<!DOCTYPE html>
<html lang="vi">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1,maximum-scale=1">
<title>liuxinh · LAN Share</title>
<style>
  :root { --bg:#0d0d10; --card:#18181d; --stroke:#2b2b33; --fg:#f5f5f7; --fg2:#9a9aa4; --accent:#30d158; --blue:#0a84ff; --red:#ff453a; --warn:#ffd60a; }
  * { box-sizing:border-box; font-family:-apple-system,BlinkMacSystemFont,"Segoe UI",Roboto,sans-serif; }
  body { margin:0; padding:16px; background:var(--bg); color:var(--fg); max-width:560px; margin-inline:auto; }
  .hdr { display:flex; align-items:center; justify-content:space-between; margin-bottom:10px; gap:8px; }
  .title { font-size:19px; font-weight:700; letter-spacing:-0.3px; }
  .pill { font-size:12px; padding:4px 10px; border-radius:99px; background:#14281b; color:var(--accent); display:flex; align-items:center; gap:6px; white-space:nowrap; }
  .dot { width:7px; height:7px; border-radius:50%; background:var(--accent); }
  .devbar { display:flex; align-items:center; justify-content:space-between; background:#14161e; border:1px solid #262936; border-radius:12px; padding:8px 12px; margin-bottom:12px; font-size:12.5px; }
  .editbtn { background:#232838; color:#93c5fd; border:none; border-radius:8px; padding:4px 10px; font-size:11.5px; font-weight:600; cursor:pointer; }
  .card { background:var(--card); border:1px solid var(--stroke); border-radius:16px; padding:14px; margin-bottom:12px; }
  .sec { font-size:12px; font-weight:600; color:var(--fg2); text-transform:uppercase; letter-spacing:0.6px; margin-bottom:10px; }
  .drop { display:block; width:100%; padding:18px 12px; text-align:center; border:1.5px dashed #3a3a46; border-radius:12px; background:#131318; color:var(--fg); font-size:14px; font-weight:600; cursor:pointer; }
  .drop small { display:block; color:var(--fg2); font-weight:400; font-size:12px; margin-top:4px; }
  input[type=file] { display:none; }
  .row { display:flex; align-items:center; justify-content:space-between; gap:10px; padding:10px 0; border-top:1px solid #23232b; }
  .row:first-child { border-top:none; padding-top:2px; }
  .fleft { display:flex; align-items:center; gap:10px; min-width:0; }
  .ficon { width:34px; height:34px; border-radius:9px; background:#2b3246; border:1px solid #444e6b; display:flex; align-items:center; justify-content:center; font-size:17px; flex-shrink:0; }
  .name { font-size:13.5px; font-weight:500; word-break:break-word; }
  .sub { font-size:11.5px; color:var(--fg2); margin-top:2px; }
  .btn { text-decoration:none; padding:7px 14px; border-radius:99px; background:var(--blue); color:#fff; font-size:12.5px; font-weight:600; white-space:nowrap; }
  .bar-bg { width:100%; height:6px; background:#262630; border-radius:99px; overflow:hidden; margin-top:6px; }
  .bar { height:100%; background:var(--accent); transition:width 0.15s; }
  .empty { color:var(--fg2); font-size:13px; text-align:center; padding:10px 0; }
  .badge { font-size:10.5px; padding:2px 7px; border-radius:99px; font-weight:600; }
  .b-in { background:#13263a; color:#5ac8fa; }
  .b-out { background:#14281b; color:var(--accent); }
  .b-priv { background:#2a1d3a; color:#d8b4fe; margin-left:4px; }
  .gate { text-align:center; padding:32px 18px; }
</style>
</head>
<body>
  <div class="hdr">
    <div class="title">liuxinh LAN Share</div>
    <div class="pill"><span class="dot" id="sdot"></span><span id="pc">Đang kết nối…</span></div>
  </div>

  <div class="devbar">
    <span>Thiết bị của bạn: <strong id="dname">...</strong></span>
    <button class="editbtn" id="renameBtn">✎ Đổi tên</button>
  </div>

  <div id="gateCard" class="card gate" style="display:none">
    <div style="font-size:28px;margin-bottom:8px" id="gateIcon">⏳</div>
    <div style="font-size:15px;font-weight:700;margin-bottom:6px" id="gateTitle">Đang chờ chủ máy cho phép</div>
    <div class="sub" id="gateSub">Bấm «Duyệt» bên cạnh tên thiết bị của bạn trong tab Share trên PC.</div>
  </div>

  <div id="mainApp">
    <div class="card">
      <div class="sec">Gửi từ thiết bị này → <span id="pcTarget">Laptop</span></div>
      <label class="drop">
        + Chọn ảnh / video / tài liệu để gửi
        <small>Tốc độ LAN trực tiếp · Giữ nguyên chất lượng gốc</small>
        <input id="picker" type="file" multiple>
      </label>
      <div style="display:flex;gap:8px;margin-top:10px">
        <input id="txtBox" type="text" placeholder="Dán link hoặc nhập chữ gửi sang PC…" style="flex:1;min-width:0;padding:9px 12px;border-radius:10px;border:1px solid #303443;background:#121319;color:#f5f5f7;font-size:13px;outline:none">
        <button id="sendTxtBtn" class="btn" style="border:none;cursor:pointer">Gửi chữ</button>
      </div>
      <div id="upList" style="margin-top:8px"></div>
    </div>

    <div class="card">
      <div class="sec">Link &amp; chữ đã chia sẻ</div>
      <div id="pcTexts" class="empty">Chưa có chữ hoặc link nào</div>
    </div>

    <div class="card">
      <div class="sec">File dành cho bạn từ <span id="pcSrc">Laptop</span></div>
      <div id="pcFiles" class="empty">Chưa có file nào được chia sẻ</div>
    </div>

    <div class="card">
      <div class="sec">Lịch sử truyền tải của thiết bị này</div>
      <div id="txList" class="empty">Chưa có phiên truyền tải nào</div>
    </div>
  </div>

<script>
let did = localStorage.getItem('lx_did');
if (!did) {
  did = 'd_' + Math.random().toString(36).slice(2, 10);
  localStorage.setItem('lx_did', did);
}
let customName = localStorage.getItem('lx_dname') || '';

const picker = document.getElementById('picker');
const upList = document.getElementById('upList');
const pcFiles = document.getElementById('pcFiles');
const txList = document.getElementById('txList');
const pcLabel = document.getElementById('pc');
const dnameEl = document.getElementById('dname');
const gateCard = document.getElementById('gateCard');
const mainApp = document.getElementById('mainApp');

function fmt(b) {
  if (b < 1024) return b + ' B';
  if (b < 1048576) return (b/1024).toFixed(1) + ' KB';
  if (b < 1073741824) return (b/1048576).toFixed(1) + ' MB';
  return (b/1073741824).toFixed(2) + ' GB';
}

document.getElementById('renameBtn').addEventListener('click', async () => {
  const next = prompt('Nhập tên dễ nhận biết cho thiết bị này (VD: iPhone của Minh):', dnameEl.textContent);
  if (!next || !next.trim()) return;
  customName = next.trim();
  localStorage.setItem('lx_dname', customName);
  dnameEl.textContent = customName;
  await fetch(`/api/rename?did=${encodeURIComponent(did)}&name=${encodeURIComponent(customName)}`, { method: 'POST' });
  refresh();
});

picker.addEventListener('change', async () => {
  const files = Array.from(picker.files || []);
  picker.value = '';
  for (const f of files) {
    await uploadOne(f);
  }
  refresh();
});

function uploadOne(file) {
  return new Promise((resolve) => {
    const row = document.createElement('div');
    row.className = 'row';
    row.style.flexDirection = 'column';
    row.style.alignItems = 'stretch';
    row.innerHTML = `<div style="display:flex;justify-content:space-between;gap:8px"><span class="name">${esc(file.name)}</span><span class="sub" data-st>0%</span></div><div class="bar-bg"><div class="bar" style="width:0%"></div></div>`;
    upList.prepend(row);
    const st = row.querySelector('[data-st]');
    const bar = row.querySelector('.bar');
    const t0 = performance.now();

    const xhr = new XMLHttpRequest();
    xhr.open('POST', `/upload?did=${encodeURIComponent(did)}&name=${encodeURIComponent(file.name)}`);
    xhr.upload.onprogress = (e) => {
      if (!e.lengthComputable) return;
      const pct = Math.round(e.loaded * 100 / e.total);
      const sec = Math.max(0.05, (performance.now() - t0) / 1000);
      bar.style.width = pct + '%';
      st.textContent = `${pct}% · ${fmt(e.loaded / sec)}/s`;
    };
    xhr.onload = () => {
      bar.style.width = '100%';
      st.textContent = xhr.status === 200 ? '✓ Đã gửi xong' : '✕ Không có quyền hoặc lỗi';
      if (xhr.status !== 200) bar.style.background = 'var(--red)';
      resolve();
    };
    xhr.onerror = () => {
      st.textContent = '✕ Mất kết nối';
      bar.style.background = 'var(--red)';
      resolve();
    };
    xhr.send(file);
  });
}

function esc(s) {
  return String(s).replace(/[&<>"']/g, m => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[m]));
}

async function copyText(val, btn) {
  try {
    if (navigator.clipboard && navigator.clipboard.writeText) {
      await navigator.clipboard.writeText(val);
    } else {
      const ta = document.createElement('textarea');
      ta.value = val; document.body.appendChild(ta); ta.select(); document.execCommand('copy'); ta.remove();
    }
    if (btn) { const old = btn.textContent; btn.textContent = '✓ Đã copy'; setTimeout(() => btn.textContent = old, 1400); }
  } catch {}
}

async function sendTextFromPhone() {
  const box = document.getElementById('txtBox');
  const val = (box.value || '').trim();
  if (!val) return;
  const btn = document.getElementById('sendTxtBtn');
  btn.disabled = true;
  try {
    const q = `did=${encodeURIComponent(did)}` + (customName ? `&dname=${encodeURIComponent(customName)}` : '');
    const r = await fetch(`/api/text?${q}`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ text: val }) });
    if (r.ok) { box.value = ''; refresh(); }
  } finally { btn.disabled = false; }
}
document.getElementById('sendTxtBtn').addEventListener('click', sendTextFromPhone);
document.getElementById('txtBox').addEventListener('keydown', e => { if (e.key === 'Enter') sendTextFromPhone(); });

async function refresh() {
  try {
    const q = `did=${encodeURIComponent(did)}` + (customName ? `&dname=${encodeURIComponent(customName)}` : '');
    const r = await fetch(`/api/state?${q}`, { cache: 'no-store' });
    if (!r.ok) return;
    const d = await r.json();
    pcLabel.textContent = d.pcName || 'Đã kết nối';
    document.getElementById('pcTarget').textContent = d.pcName || 'Laptop';
    document.getElementById('pcSrc').textContent = d.pcName || 'Laptop';
    dnameEl.textContent = d.deviceName || customName || 'Thiết bị của bạn';

    if (d.deviceStatus !== 'Approved') {
      mainApp.style.display = 'none';
      gateCard.style.display = 'block';
      if (d.deviceStatus === 'Blocked') {
        document.getElementById('gateIcon').textContent = '⛔';
        document.getElementById('gateTitle').textContent = 'Thiết bị đã bị chặn truy cập';
        document.getElementById('gateSub').textContent = 'Chủ máy đã tạm khóa kết nối từ thiết bị này.';
        document.getElementById('sdot').style.background = 'var(--red)';
      } else {
        document.getElementById('gateIcon').textContent = '⏳';
        document.getElementById('gateTitle').textContent = 'Đang chờ chủ máy cho phép';
        document.getElementById('gateSub').textContent = 'Yêu cầu của «' + dnameEl.textContent + '» đang hiện trên màn hình PC.';
        document.getElementById('sdot').style.background = 'var(--warn)';
      }
      return;
    }

    gateCard.style.display = 'none';
    mainApp.style.display = 'block';
    document.getElementById('sdot').style.background = 'var(--accent)';

    const pcTexts = document.getElementById('pcTexts');
    if (!d.texts || d.texts.length === 0) {
      pcTexts.innerHTML = '<div class="empty">Chưa có chữ hoặc link nào</div>';
    } else {
      pcTexts.innerHTML = d.texts.map(x => {
        const isUrl = /^https?:\/\//i.test(x.text || '');
        const dir = x.fromPhone ? '<span class="badge b-in">Từ điện thoại</span>' : '<span class="badge b-out">Từ PC</span>';
        return `<div class="row">
          <div style="min-width:0;flex:1">
            <div class="name">${isUrl ? '🔗' : '💬'} ${esc(x.text)}</div>
            <div class="sub">${dir} · ${esc(x.sender || '')} · ${esc(x.time || '')}</div>
          </div>
          <div style="display:flex;gap:6px;flex-shrink:0">
            ${isUrl ? `<a class="btn" style="background:#232838;color:#93c5fd" href="${esc(x.text)}" target="_blank" rel="noopener">Mở</a>` : ''}
            <button class="btn" style="border:none;cursor:pointer" data-copy="${esc(x.text)}" onclick="copyText(this.getAttribute('data-copy'), this)">Copy</button>
          </div>
        </div>`;
      }).join('');
    }

    if (!d.files || d.files.length === 0) {
      pcFiles.innerHTML = '<div class="empty">Chưa có file nào được chia sẻ cho thiết bị này</div>';
    } else {
      pcFiles.innerHTML = d.files.map(f => `
        <div class="row">
          <div class="fleft">
            <div class="ficon">${esc(f.emoji || '📁')}</div>
            <div style="min-width:0">
              <div class="name">${esc(f.name)}</div>
              <div class="sub">${esc(f.kind || '')} · ${esc(f.sizeText)}${f.targeted ? '<span class="badge b-priv">Gửi riêng cho bạn</span>' : ''}${f.downloads > 0 ? ' · Đã tải ' + f.downloads + ' lần' : ''}</div>
            </div>
          </div>
          <a class="btn" href="/download/${encodeURIComponent(f.id)}?did=${encodeURIComponent(did)}">Tải về</a>
        </div>`).join('');
    }

    if (!d.transfers || d.transfers.length === 0) {
      txList.innerHTML = '<div class="empty">Chưa có phiên truyền tải nào</div>';
    } else {
      txList.innerHTML = d.transfers.map(t => {
        const dir = t.incoming ? '<span class="badge b-in">Gửi lên PC</span>' : '<span class="badge b-out">Tải về máy</span>';
        const st = t.state === 'Done' ? '✓ Hoàn tất'
          : (t.state === 'Pending' ? '⏳ Đã gửi · Chờ PC lưu'
          : (t.state === 'Discarded' ? '✕ PC đã bỏ qua'
          : (t.state === 'Error' ? '✕ Lỗi' : `${t.pct}% ${t.speedText}`)));
        return `<div class="row" style="flex-direction:column;align-items:stretch">
          <div style="display:flex;justify-content:space-between;align-items:center;gap:8px">
            <div class="name">${esc(t.emoji || '📁')} ${dir} ${esc(t.name)}</div>
            <div class="sub">${esc(st)}</div>
          </div>
          <div class="bar-bg"><div class="bar" style="width:${t.pct}%;background:${t.state==='Error'?'var(--red)':'var(--accent)'}"></div></div>
        </div>`;
      }).join('');
    }
  } catch {
    pcLabel.textContent = 'Mất kết nối';
  }
}

refresh();
setInterval(refresh, 1500);
</script>
</body>
</html>
""";
}
