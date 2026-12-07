using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace DynamicIsland.Services;

public sealed class PeerPresence
{
    public string DeviceId { get; set; } = "";
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Pet { get; set; } = "owl";
    public string Activity { get; set; } = "";
    public string LanUrl { get; set; } = "";
    public string RemoteIp { get; set; } = "";
    public string PetModelJson { get; set; } = "";
    public string PetImageB64 { get; set; } = "";
    public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;
    public bool IsOnline => (DateTime.UtcNow - LastSeenUtc).TotalSeconds < 14;
}

public sealed class PeerPacket
{
    public string Type { get; set; } = "";        // "presence" | "pair" | "pair_ack" | "sticker" | "ping_msg" | "code_sync"
    public string DeviceId { get; set; } = "";    // persistent per-machine ID so regenerating friend code keeps pairing alive
    public string TargetCode { get; set; } = "";  // specific friend code/DeviceId, "*" for direct IP pair, or "" for broadcast
    public string TargetName { get; set; } = "";  // optional display-name target when pairing by name
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Pet { get; set; } = "owl";
    public string Activity { get; set; } = "";
    public string LanUrl { get; set; } = "";
    public string Emo { get; set; } = "";
    public string Text { get; set; } = "";
    public string PetModelJson { get; set; } = "";
    public string PetImageB64 { get; set; } = "";
}

internal sealed class FriendFileHeader
{
    public string DeviceId { get; set; } = "";
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string FileName { get; set; } = "";
    public long Size { get; set; }
}

/// <summary>
/// Lightweight zero-server 2-way LAN peer service for Friends (UDP port 47893 + direct TCP file transfer port 47894):
/// - Persistent DeviceId pairing: survives app restarts and friend-code regeneration
/// - Real-time online/offline &amp; live activity sync
/// - Direct P2P file transfer inside Friends UI (no Share tab redirect)
/// - Instant 2-way Pet Reactions (sender's pet + emotion) &amp; quick Island messages
/// </summary>
public sealed class FriendPeerService : IDisposable
{
    public const int Port = 47893;
    public const int FilePort = 47894;

    private readonly Func<(string DeviceId, string Code, string Name, string Pet, string Activity, string LanUrl)> _selfProvider;
    private readonly ConcurrentDictionary<string, PeerPresence> _peers = new(StringComparer.OrdinalIgnoreCase);
    private UdpClient? _udp;
    private TcpListener? _fileServer;
    private CancellationTokenSource? _cts;
    private Timer? _beaconTimer;

    public event Action? PresenceChanged;
    public event Action<PeerPresence, bool>? PairCompleted;                                  // (peer, isIncomingAutoAdded)
    public event Action<string, string, string, string, string, string>? StickerReceived;   // (fromName, fromPet, petModelJson, petImageB64, emoTag, label)
    public event Action<string, string, string, string>? MessageReceived;                    // (deviceId, code, fromName, message)
    public event Action<string, string, string, string, string>? FileReceived;               // (deviceId, code, fromName, fileName, savedPath)

    public FriendPeerService(Func<(string DeviceId, string Code, string Name, string Pet, string Activity, string LanUrl)> selfProvider)
    {
        _selfProvider = selfProvider;
    }

    public void Start()
    {
        if (_udp != null) return;
        try
        {
            var sock = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            sock.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            sock.EnableBroadcast = true;
            sock.Bind(new IPEndPoint(IPAddress.Any, Port));

            _udp = new UdpClient { Client = sock, EnableBroadcast = true };
            _cts = new CancellationTokenSource();
            _ = ReceiveLoopAsync(_cts.Token);
            StartFileServer(_cts.Token);
            _beaconTimer = new Timer(_ => SendPresenceAndSync(), null, 300, 3500);
        }
        catch (Exception ex)
        {
            Log.Write("friend peer start: " + ex.Message);
        }
    }

    private void StartFileServer(CancellationToken ct)
    {
        try
        {
            _fileServer = new TcpListener(IPAddress.Any, FilePort);
            _fileServer.Start();
            _ = AcceptFilesLoopAsync(ct);
        }
        catch (Exception ex)
        {
            Log.Write("friend file server: " + ex.Message);
        }
    }

    private static string PeerKey(string? deviceId, string? code, string? ip) =>
        !string.IsNullOrWhiteSpace(deviceId) ? deviceId.Trim()
        : !string.IsNullOrWhiteSpace(code) ? code.Trim()
        : (ip ?? "");

    public PeerPresence? GetPresence(FriendEntry friend)
    {
        if (!string.IsNullOrWhiteSpace(friend.DeviceId) && _peers.TryGetValue(friend.DeviceId, out var byId))
            return byId;
        if (!string.IsNullOrWhiteSpace(friend.Code))
        {
            var byCode = _peers.Values.FirstOrDefault(x => string.Equals(x.Code, friend.Code, StringComparison.OrdinalIgnoreCase));
            if (byCode != null) return byCode;
        }
        if (!string.IsNullOrWhiteSpace(friend.LastIp))
            return _peers.Values.FirstOrDefault(x => string.Equals(x.RemoteIp, friend.LastIp, StringComparison.OrdinalIgnoreCase));
        return null;
    }

    public PeerPresence? GetPresence(string code, string? fallbackIp = null) =>
        GetPresence(new FriendEntry { Code = code, LastIp = fallbackIp ?? "" });

    public IReadOnlyCollection<PeerPresence> AllPeers => _peers.Values.ToArray();

    /// <summary>Initiates 1-sided pairing by Friend Name, Code, or IP; remote peer auto-adds us and replies with pair_ack.</summary>
    public void RequestPair(string nameCodeOrIp)
    {
        var self = _selfProvider();
        if (string.IsNullOrWhiteSpace(self.Code)) return;

        string cleaned = nameCodeOrIp.Trim();
        if (string.IsNullOrEmpty(cleaned)) return;
        bool looksLikeIp = IPAddress.TryParse(cleaned.Split(':')[0], out var directIp);

        var pkt = new PeerPacket
        {
            Type = "pair",
            DeviceId = self.DeviceId,
            TargetCode = looksLikeIp ? "*" : cleaned.ToUpperInvariant(),
            TargetName = looksLikeIp ? "" : cleaned,
            Code = self.Code,
            Name = self.Name,
            Pet = self.Pet,
            Activity = self.Activity,
            LanUrl = self.LanUrl,
        };

        if (looksLikeIp && directIp != null)
        {
            SendTo(pkt, new IPEndPoint(directIp, Port));
        }
        else
        {
            var known = _peers.Values.FirstOrDefault(x =>
                string.Equals(x.Code, pkt.TargetCode, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(x.Name, cleaned, StringComparison.OrdinalIgnoreCase));
            if (known != null && IPAddress.TryParse(known.RemoteIp, out var kip))
                SendTo(pkt, new IPEndPoint(kip, Port));
            Broadcast(pkt);
        }
    }

    /// <summary>Broadcasts &amp; directly notifies paired friends when our FriendCode changes so connections stay intact.</summary>
    public void NotifyCodeChanged()
    {
        var self = _selfProvider();
        if (string.IsNullOrWhiteSpace(self.Code)) return;
        var pkt = new PeerPacket
        {
            Type = "code_sync",
            DeviceId = self.DeviceId,
            Code = self.Code,
            Name = self.Name,
            Pet = self.Pet,
            Activity = self.Activity,
            LanUrl = self.LanUrl,
        };
        foreach (var f in Settings.Current.Friends.ToArray())
            SendToFriend(f, pkt);
        Broadcast(pkt);
    }

    public void SendStickerToFriends(IEnumerable<FriendEntry> friends, string emoTag, string label)
    {
        var self = _selfProvider();
        var (petJson, petB64) = CustomPetStore.ExportCompactSnapshot(self.Pet);
        foreach (var f in friends)
        {
            var pkt = new PeerPacket
            {
                Type = "sticker",
                DeviceId = self.DeviceId,
                TargetCode = !string.IsNullOrEmpty(f.DeviceId) ? f.DeviceId : f.Code,
                Code = self.Code,
                Name = self.Name,
                Pet = self.Pet,
                PetModelJson = petJson ?? "",
                PetImageB64 = petB64 ?? "",
                Emo = emoTag,
                Text = label,
            };
            SendToFriend(f, pkt);
        }
    }

    public void SendMessageToFriend(FriendEntry friend, string text)
    {
        var self = _selfProvider();
        var pkt = new PeerPacket
        {
            Type = "ping_msg",
            DeviceId = self.DeviceId,
            TargetCode = !string.IsNullOrEmpty(friend.DeviceId) ? friend.DeviceId : friend.Code,
            Code = self.Code,
            Name = self.Name,
            Pet = self.Pet,
            Text = text,
        };
        SendToFriend(friend, pkt);
    }

    public async Task<(bool Ok, string Error)> SendFileToFriendAsync(FriendEntry friend, string filePath)
    {
        var p = GetPresence(friend);
        string? ipStr = !string.IsNullOrWhiteSpace(p?.RemoteIp) ? p.RemoteIp : friend.LastIp;
        if (string.IsNullOrWhiteSpace(ipStr) || !IPAddress.TryParse(ipStr, out var ip))
            return (false, "Bạn bè đang ngoại tuyến hoặc chưa rõ địa chỉ IP");

        try
        {
            var self = _selfProvider();
            var fi = new FileInfo(filePath);
            if (!fi.Exists) return (false, "Không tìm thấy file");

            using var tcp = new TcpClient();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            await tcp.ConnectAsync(ip, FilePort, cts.Token).ConfigureAwait(false);

            await using var stream = tcp.GetStream();
            var hdrJson = JsonSerializer.Serialize(new FriendFileHeader
            {
                DeviceId = self.DeviceId,
                Code = self.Code,
                Name = self.Name,
                FileName = fi.Name,
                Size = fi.Length,
            });
            byte[] hdrBytes = Encoding.UTF8.GetBytes(hdrJson);
            byte[] lenPrefix = BitConverter.GetBytes(IPAddress.HostToNetworkOrder(hdrBytes.Length));
            await stream.WriteAsync(lenPrefix).ConfigureAwait(false);
            await stream.WriteAsync(hdrBytes).ConfigureAwait(false);

            await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true);
            await fs.CopyToAsync(stream, 65536).ConfigureAwait(false);
            await stream.FlushAsync().ConfigureAwait(false);
            return (true, "");
        }
        catch (Exception ex)
        {
            Log.Write("friend send file: " + ex.Message);
            return (false, ex.Message);
        }
    }

    private async Task AcceptFilesLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _fileServer != null)
        {
            try
            {
                var client = await _fileServer.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                _ = HandleIncomingFileAsync(client, ct);
            }
            catch (OperationCanceledException) { break; }
            catch { await Task.Delay(300, ct).ConfigureAwait(false); }
        }
    }

    private async Task HandleIncomingFileAsync(TcpClient client, CancellationToken ct)
    {
        try
        {
            using (client)
            await using (var stream = client.GetStream())
            {
                var lenBuf = new byte[4];
                if (!await ReadExactAsync(stream, lenBuf, ct).ConfigureAwait(false)) return;
                int hdrLen = IPAddress.NetworkToHostOrder(BitConverter.ToInt32(lenBuf, 0));
                if (hdrLen <= 0 || hdrLen > 16384) return;

                var hdrBuf = new byte[hdrLen];
                if (!await ReadExactAsync(stream, hdrBuf, ct).ConfigureAwait(false)) return;
                var hdr = JsonSerializer.Deserialize<FriendFileHeader>(Encoding.UTF8.GetString(hdrBuf));
                if (hdr == null || string.IsNullOrWhiteSpace(hdr.FileName) || hdr.Size < 0) return;

                string remoteIp = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "";
                var friend = FindAuthorizedFriend(hdr.DeviceId, hdr.Code, remoteIp);
                if (friend == null) return;

                string saveDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "liuxinh");
                Directory.CreateDirectory(saveDir);
                string cleanName = Path.GetFileName(hdr.FileName);
                if (string.IsNullOrWhiteSpace(cleanName)) cleanName = "file";
                string savePath = UniquePath(Path.Combine(saveDir, cleanName));

                await using (var fs = new FileStream(savePath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true))
                {
                    var buf = new byte[65536];
                    long remaining = hdr.Size;
                    while (remaining > 0)
                    {
                        int toRead = (int)Math.Min(buf.Length, remaining);
                        int read = await stream.ReadAsync(buf.AsMemory(0, toRead), ct).ConfigureAwait(false);
                        if (read <= 0) break;
                        await fs.WriteAsync(buf.AsMemory(0, read), ct).ConfigureAwait(false);
                        remaining -= read;
                    }
                }

                string senderName = !string.IsNullOrWhiteSpace(friend.Name) ? friend.Name : hdr.Name;
                FileReceived?.Invoke(friend.DeviceId, friend.Code, senderName, cleanName, savePath);
            }
        }
        catch (Exception ex)
        {
            Log.Write("friend recv file: " + ex.Message);
        }
    }

    private static async Task<bool> ReadExactAsync(Stream s, byte[] buf, CancellationToken ct)
    {
        int offset = 0;
        while (offset < buf.Length)
        {
            int n = await s.ReadAsync(buf.AsMemory(offset, buf.Length - offset), ct).ConfigureAwait(false);
            if (n <= 0) return false;
            offset += n;
        }
        return true;
    }

    private static string UniquePath(string path)
    {
        if (!File.Exists(path)) return path;
        string dir = Path.GetDirectoryName(path) ?? "";
        string stem = Path.GetFileNameWithoutExtension(path);
        string ext = Path.GetExtension(path);
        for (int i = 1; i < 1000; i++)
        {
            string candidate = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!File.Exists(candidate)) return candidate;
        }
        return Path.Combine(dir, $"{stem}_{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}{ext}");
    }

    private void SendToFriend(FriendEntry f, PeerPacket pkt)
    {
        var p = GetPresence(f);
        if (p != null && IPAddress.TryParse(p.RemoteIp, out var ip))
        {
            SendTo(pkt, new IPEndPoint(ip, Port));
            return;
        }
        if (!string.IsNullOrEmpty(f.LastIp) && IPAddress.TryParse(f.LastIp, out var lip))
        {
            SendTo(pkt, new IPEndPoint(lip, Port));
            return;
        }
        Broadcast(pkt);
    }

    private void SendPresenceAndSync()
    {
        try
        {
            var self = _selfProvider();
            if (string.IsNullOrWhiteSpace(self.Code)) return;

            var beacon = new PeerPacket
            {
                Type = "presence",
                DeviceId = self.DeviceId,
                Code = self.Code,
                Name = self.Name,
                Pet = self.Pet,
                Activity = self.Activity,
                LanUrl = self.LanUrl,
            };
            Broadcast(beacon);

            foreach (var f in Settings.Current.Friends.ToArray())
            {
                if (!string.IsNullOrEmpty(f.LastIp) && IPAddress.TryParse(f.LastIp, out var fip))
                    SendTo(beacon, new IPEndPoint(fip, Port));

                if (!string.IsNullOrEmpty(f.Code) && f.Code != "LAN" && string.IsNullOrEmpty(f.LastIp))
                {
                    var syncPkt = new PeerPacket
                    {
                        Type = "pair",
                        DeviceId = self.DeviceId,
                        TargetCode = f.Code,
                        Code = self.Code,
                        Name = self.Name,
                        Pet = self.Pet,
                        Activity = self.Activity,
                        LanUrl = self.LanUrl,
                    };
                    Broadcast(syncPkt);
                }
            }
        }
        catch { }
    }

    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _udp != null)
        {
            try
            {
                var res = await _udp.ReceiveAsync(ct);
                var json = Encoding.UTF8.GetString(res.Buffer);
                var pkt = JsonSerializer.Deserialize<PeerPacket>(json);
                if (pkt == null || (string.IsNullOrWhiteSpace(pkt.Code) && string.IsNullOrWhiteSpace(pkt.DeviceId))) continue;

                var self = _selfProvider();
                if ((!string.IsNullOrEmpty(self.DeviceId) && string.Equals(pkt.DeviceId, self.DeviceId, StringComparison.OrdinalIgnoreCase)) ||
                    string.Equals(pkt.Code, self.Code, StringComparison.OrdinalIgnoreCase))
                    continue; // ignore our own broadcasts

                string remoteIp = res.RemoteEndPoint.Address.ToString();
                string key = PeerKey(pkt.DeviceId, pkt.Code, remoteIp);
                bool wasOnline = _peers.TryGetValue(key, out var prev) && prev.IsOnline;
                string prevAct = prev?.Activity ?? "";
                string prevCode = prev?.Code ?? "";

                var peer = _peers.AddOrUpdate(
                    key,
                    _ => new PeerPresence
                    {
                        DeviceId = pkt.DeviceId ?? "",
                        Code = pkt.Code,
                        Name = string.IsNullOrWhiteSpace(pkt.Name) ? pkt.Code : pkt.Name,
                        Pet = string.IsNullOrWhiteSpace(pkt.Pet) ? "owl" : pkt.Pet,
                        Activity = pkt.Activity ?? "",
                        LanUrl = pkt.LanUrl ?? "",
                        RemoteIp = remoteIp,
                        LastSeenUtc = DateTime.UtcNow,
                    },
                    (_, existing) =>
                    {
                        if (!string.IsNullOrWhiteSpace(pkt.DeviceId)) existing.DeviceId = pkt.DeviceId;
                        if (!string.IsNullOrWhiteSpace(pkt.Code)) existing.Code = pkt.Code;
                        if (!string.IsNullOrWhiteSpace(pkt.Name)) existing.Name = pkt.Name;
                        if (!string.IsNullOrWhiteSpace(pkt.Pet)) existing.Pet = pkt.Pet;
                        if (!string.IsNullOrWhiteSpace(pkt.PetModelJson)) existing.PetModelJson = pkt.PetModelJson;
                        if (!string.IsNullOrWhiteSpace(pkt.PetImageB64)) existing.PetImageB64 = pkt.PetImageB64;
                        if (pkt.Type is "presence" or "pair" or "pair_ack" or "code_sync") existing.Activity = pkt.Activity ?? "";
                        if (!string.IsNullOrWhiteSpace(pkt.LanUrl)) existing.LanUrl = pkt.LanUrl;
                        existing.RemoteIp = remoteIp;
                        existing.LastSeenUtc = DateTime.UtcNow;
                        return existing;
                    });

                // Keep existing friend metadata (including updated Code after regeneration) synced via persistent DeviceId
                SyncExistingFriendMetadata(peer);

                bool isForMe = pkt.TargetCode == "*"
                    || (!string.IsNullOrEmpty(self.DeviceId) && string.Equals(pkt.TargetCode, self.DeviceId, StringComparison.OrdinalIgnoreCase))
                    || string.Equals(pkt.TargetCode, self.Code, StringComparison.OrdinalIgnoreCase)
                    || (pkt.Type == "pair" && !string.IsNullOrWhiteSpace(pkt.TargetName) && string.Equals(pkt.TargetName.Trim(), self.Name.Trim(), StringComparison.OrdinalIgnoreCase));

                if (pkt.Type is "presence" or "code_sync")
                {
                    if (!wasOnline || prevAct != peer.Activity || prevCode != peer.Code)
                        PresenceChanged?.Invoke();
                }
                else if (pkt.Type == "pair" && isForMe)
                {
                    bool newlyAdded = EnsureMutualFriendSaved(peer);
                    var ack = new PeerPacket
                    {
                        Type = "pair_ack",
                        DeviceId = self.DeviceId,
                        TargetCode = !string.IsNullOrEmpty(pkt.DeviceId) ? pkt.DeviceId : pkt.Code,
                        Code = self.Code,
                        Name = self.Name,
                        Pet = self.Pet,
                        Activity = self.Activity,
                        LanUrl = self.LanUrl,
                    };
                    SendTo(ack, new IPEndPoint(res.RemoteEndPoint.Address, Port));
                    PairCompleted?.Invoke(peer, newlyAdded);
                    PresenceChanged?.Invoke();
                }
                else if (pkt.Type == "pair_ack" && isForMe)
                {
                    EnsureMutualFriendSaved(peer);
                    PairCompleted?.Invoke(peer, false);
                    PresenceChanged?.Invoke();
                }
                else if (pkt.Type == "sticker" && isForMe)
                {
                    var fr = FindAuthorizedFriend(pkt.DeviceId, pkt.Code, remoteIp);
                    if (fr != null)
                        StickerReceived?.Invoke(peer.Name, peer.Pet, peer.PetModelJson, peer.PetImageB64, pkt.Emo, pkt.Text);
                }
                else if (pkt.Type == "ping_msg" && isForMe)
                {
                    var fr = FindAuthorizedFriend(pkt.DeviceId, pkt.Code, remoteIp);
                    if (fr != null)
                        MessageReceived?.Invoke(fr.DeviceId, fr.Code, peer.Name, pkt.Text);
                }
            }
            catch (OperationCanceledException) { break; }
            catch { await Task.Delay(500, ct).ConfigureAwait(false); }
        }
    }

    private static FriendEntry? FindAuthorizedFriend(string? deviceId, string? code, string? remoteIp)
    {
        var friends = Settings.Current.Friends;
        if (!string.IsNullOrWhiteSpace(deviceId))
        {
            var byId = friends.FirstOrDefault(f => string.Equals(f.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase));
            if (byId != null) return byId;
        }
        if (!string.IsNullOrWhiteSpace(code))
        {
            var byCode = friends.FirstOrDefault(f => string.Equals(f.Code, code, StringComparison.OrdinalIgnoreCase));
            if (byCode != null) return byCode;
        }
        if (!string.IsNullOrWhiteSpace(remoteIp))
        {
            var byIp = friends.FirstOrDefault(f => string.Equals(f.LastIp, remoteIp, StringComparison.OrdinalIgnoreCase));
            if (byIp != null) return byIp;
        }
        return null;
    }

    private static void SyncExistingFriendMetadata(PeerPresence peer)
    {
        var s = Settings.Current;
        var match = FindAuthorizedFriend(peer.DeviceId, peer.Code, peer.RemoteIp);
        if (match == null) return;

        bool changed = false;
        if (!string.IsNullOrWhiteSpace(peer.DeviceId) && match.DeviceId != peer.DeviceId) { match.DeviceId = peer.DeviceId; changed = true; }
        if (!string.IsNullOrWhiteSpace(peer.Code) && match.Code != peer.Code) { match.Code = peer.Code; changed = true; }
        if (!string.IsNullOrWhiteSpace(peer.Name) && match.Name != peer.Name) { match.Name = peer.Name; changed = true; }
        if (!string.IsNullOrWhiteSpace(peer.LanUrl) && match.LanUrl != peer.LanUrl) { match.LanUrl = peer.LanUrl; changed = true; }
        if (!string.IsNullOrWhiteSpace(peer.Pet) && match.Pet != peer.Pet) { match.Pet = peer.Pet; changed = true; }
        if (match.LastIp != peer.RemoteIp) { match.LastIp = peer.RemoteIp; changed = true; }
        if (changed) s.SaveSoon();
    }

    private static bool EnsureMutualFriendSaved(PeerPresence peer)
    {
        var s = Settings.Current;
        var existing = FindAuthorizedFriend(peer.DeviceId, peer.Code, peer.RemoteIp);

        if (existing != null)
        {
            if (!string.IsNullOrWhiteSpace(peer.DeviceId)) existing.DeviceId = peer.DeviceId;
            if (!string.IsNullOrWhiteSpace(peer.Code)) existing.Code = peer.Code;
            if (!string.IsNullOrWhiteSpace(peer.Name)) existing.Name = peer.Name;
            if (!string.IsNullOrWhiteSpace(peer.LanUrl)) existing.LanUrl = peer.LanUrl;
            if (!string.IsNullOrWhiteSpace(peer.Pet)) existing.Pet = peer.Pet;
            existing.LastIp = peer.RemoteIp;
            s.Save();
            return false;
        }

        if (s.Friends.Count >= 20) return false;
        s.Friends.Insert(0, new FriendEntry
        {
            DeviceId = peer.DeviceId,
            Code = peer.Code,
            Name = string.IsNullOrWhiteSpace(peer.Name) ? $"Bạn {peer.Code}" : peer.Name,
            LanUrl = peer.LanUrl,
            Pet = peer.Pet,
            LastIp = peer.RemoteIp,
        });
        s.Save();
        return true;
    }

    private void Broadcast(PeerPacket pkt)
    {
        if (_udp == null) return;
        byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(pkt));
        var targets = new HashSet<IPAddress> { IPAddress.Broadcast };

        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork || ua.IPv4Mask == null) continue;
                    byte[] ip = ua.Address.GetAddressBytes();
                    byte[] mask = ua.IPv4Mask.GetAddressBytes();
                    byte[] bcast = new byte[4];
                    for (int i = 0; i < 4; i++) bcast[i] = (byte)(ip[i] | ~mask[i]);
                    targets.Add(new IPAddress(bcast));
                }
            }
        }
        catch { }

        foreach (var addr in targets)
        {
            try { _udp.Send(bytes, bytes.Length, new IPEndPoint(addr, Port)); } catch { }
        }
    }

    private void SendTo(PeerPacket pkt, IPEndPoint ep)
    {
        if (_udp == null) return;
        try
        {
            byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(pkt));
            _udp.Send(bytes, bytes.Length, ep);
        }
        catch { }
    }

    public void Dispose()
    {
        try { _beaconTimer?.Dispose(); } catch { }
        try { _cts?.Cancel(); } catch { }
        try { _fileServer?.Stop(); } catch { }
        try { _udp?.Close(); _udp?.Dispose(); } catch { }
        _fileServer = null;
        _udp = null;
    }
}
