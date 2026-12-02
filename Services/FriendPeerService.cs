using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace DynamicIsland.Services;

public sealed class PeerPresence
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Pet { get; set; } = "owl";
    public string Activity { get; set; } = "";
    public string LanUrl { get; set; } = "";
    public string RemoteIp { get; set; } = "";
    public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;
    public bool IsOnline => (DateTime.UtcNow - LastSeenUtc).TotalSeconds < 14;
}

public sealed class PeerPacket
{
    public string Type { get; set; } = "";        // "presence" | "pair" | "pair_ack" | "sticker" | "ping_msg" | "unpair"
    public string TargetCode { get; set; } = "";  // specific friend code, "*" for direct IP pair, or "" for broadcast
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Pet { get; set; } = "owl";
    public string Activity { get; set; } = "";
    public string LanUrl { get; set; } = "";
    public string Emo { get; set; } = "";
    public string Text { get; set; } = "";
}

/// <summary>
/// Lightweight zero-server 2-way LAN peer service for Friends (UDP port 47893):
/// - Real-time online/offline & live activity sync (music track / active app / pet avatar)
/// - 1-way code entry automatically pairs BOTH machines ("nhập mã 1 phía, tự hiện danh sách cả 2 bên")
/// - Instant 2-way Pet Stickers & quick Island Ping messages
/// </summary>
public sealed class FriendPeerService : IDisposable
{
    public const int Port = 47893;

    private readonly Func<(string Code, string Name, string Pet, string Activity, string LanUrl)> _selfProvider;
    private readonly ConcurrentDictionary<string, PeerPresence> _peers = new(StringComparer.OrdinalIgnoreCase);
    private UdpClient? _udp;
    private CancellationTokenSource? _cts;
    private Timer? _beaconTimer;

    public event Action? PresenceChanged;
    public event Action<PeerPresence, bool>? PairCompleted; // (peer, isIncomingAutoAdded)
    public event Action<string, string, string>? StickerReceived; // (fromName, emoTag, label)
    public event Action<string, string>? MessageReceived; // (fromName, message)

    public FriendPeerService(Func<(string Code, string Name, string Pet, string Activity, string LanUrl)> selfProvider)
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
            _beaconTimer = new Timer(_ => SendPresenceAndSync(), null, 300, 3500);
        }
        catch (Exception ex)
        {
            Log.Write("friend peer start: " + ex.Message);
        }
    }

    public PeerPresence? GetPresence(string code, string? fallbackIp = null)
    {
        if (!string.IsNullOrWhiteSpace(code) && _peers.TryGetValue(code.Trim(), out var p))
            return p;
        if (!string.IsNullOrWhiteSpace(fallbackIp))
            return _peers.Values.FirstOrDefault(x => string.Equals(x.RemoteIp, fallbackIp, StringComparison.OrdinalIgnoreCase));
        return null;
    }

    public IReadOnlyCollection<PeerPresence> AllPeers => _peers.Values.ToArray();

    /// <summary>Initiates 1-sided pairing by Friend Code or IP; remote peer auto-adds us and replies with pair_ack.</summary>
    public void RequestPair(string codeOrIp)
    {
        var self = _selfProvider();
        if (string.IsNullOrWhiteSpace(self.Code)) return;

        string cleaned = codeOrIp.Trim();
        bool looksLikeIp = IPAddress.TryParse(cleaned.Split(':')[0], out var directIp);

        var pkt = new PeerPacket
        {
            Type = "pair",
            TargetCode = looksLikeIp ? "*" : cleaned.ToUpperInvariant(),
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
            if (_peers.TryGetValue(pkt.TargetCode, out var known) && IPAddress.TryParse(known.RemoteIp, out var kip))
                SendTo(pkt, new IPEndPoint(kip, Port));
            Broadcast(pkt);
        }
    }

    public void SendStickerToFriends(IEnumerable<FriendEntry> friends, string emoTag, string label)
    {
        var self = _selfProvider();
        foreach (var f in friends)
        {
            var pkt = new PeerPacket
            {
                Type = "sticker",
                TargetCode = f.Code,
                Code = self.Code,
                Name = self.Name,
                Pet = self.Pet,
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
            TargetCode = friend.Code,
            Code = self.Code,
            Name = self.Name,
            Pet = self.Pet,
            Text = text,
        };
        SendToFriend(friend, pkt);
    }

    private void SendToFriend(FriendEntry f, PeerPacket pkt)
    {
        var p = GetPresence(f.Code, f.LastIp);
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
                Code = self.Code,
                Name = self.Name,
                Pet = self.Pet,
                Activity = self.Activity,
                LanUrl = self.LanUrl,
            };
            Broadcast(beacon);

            // Also directly ping known friend IPs & auto-complete any pending 1-way code adds!
            foreach (var f in Settings.Current.Friends.ToArray())
            {
                if (!string.IsNullOrEmpty(f.LastIp) && IPAddress.TryParse(f.LastIp, out var fip))
                    SendTo(beacon, new IPEndPoint(fip, Port));

                // If we added a friend by code while they were offline, as soon as we see them or periodically sync, ensure mutual 2-way link:
                if (!string.IsNullOrEmpty(f.Code) && f.Code != "LAN" && string.IsNullOrEmpty(f.LastIp))
                {
                    var syncPkt = new PeerPacket
                    {
                        Type = "pair",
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
                if (pkt == null || string.IsNullOrWhiteSpace(pkt.Code)) continue;

                var self = _selfProvider();
                if (string.Equals(pkt.Code, self.Code, StringComparison.OrdinalIgnoreCase))
                    continue; // ignore our own broadcasts

                string remoteIp = res.RemoteEndPoint.Address.ToString();
                bool wasOnline = _peers.TryGetValue(pkt.Code, out var prev) && prev.IsOnline;
                string prevAct = prev?.Activity ?? "";

                var peer = _peers.AddOrUpdate(
                    pkt.Code,
                    _ => new PeerPresence
                    {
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
                        if (!string.IsNullOrWhiteSpace(pkt.Name)) existing.Name = pkt.Name;
                        if (!string.IsNullOrWhiteSpace(pkt.Pet)) existing.Pet = pkt.Pet;
                        if (pkt.Type is "presence" or "pair" or "pair_ack") existing.Activity = pkt.Activity ?? "";
                        if (!string.IsNullOrWhiteSpace(pkt.LanUrl)) existing.LanUrl = pkt.LanUrl;
                        existing.RemoteIp = remoteIp;
                        existing.LastSeenUtc = DateTime.UtcNow;
                        return existing;
                    });

                // Keep existing friend metadata synced
                SyncExistingFriendMetadata(peer);

                if (pkt.Type == "presence")
                {
                    if (!wasOnline || prevAct != peer.Activity)
                        PresenceChanged?.Invoke();
                }
                else if (pkt.Type == "pair" &&
                         (pkt.TargetCode == "*" || string.Equals(pkt.TargetCode, self.Code, StringComparison.OrdinalIgnoreCase)))
                {
                    bool newlyAdded = EnsureMutualFriendSaved(peer);
                    var ack = new PeerPacket
                    {
                        Type = "pair_ack",
                        TargetCode = pkt.Code,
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
                else if (pkt.Type == "pair_ack" &&
                         string.Equals(pkt.TargetCode, self.Code, StringComparison.OrdinalIgnoreCase))
                {
                    EnsureMutualFriendSaved(peer);
                    PairCompleted?.Invoke(peer, false);
                    PresenceChanged?.Invoke();
                }
                else if (pkt.Type == "sticker" &&
                         string.Equals(pkt.TargetCode, self.Code, StringComparison.OrdinalIgnoreCase))
                {
                    if (Settings.Current.Friends.Any(f => string.Equals(f.Code, pkt.Code, StringComparison.OrdinalIgnoreCase)))
                        StickerReceived?.Invoke(peer.Name, pkt.Emo, pkt.Text);
                }
                else if (pkt.Type == "ping_msg" &&
                         string.Equals(pkt.TargetCode, self.Code, StringComparison.OrdinalIgnoreCase))
                {
                    if (Settings.Current.Friends.Any(f => string.Equals(f.Code, pkt.Code, StringComparison.OrdinalIgnoreCase)))
                        MessageReceived?.Invoke(peer.Name, pkt.Text);
                }
            }
            catch (OperationCanceledException) { break; }
            catch { await Task.Delay(500, ct).ConfigureAwait(false); }
        }
    }

    private static void SyncExistingFriendMetadata(PeerPresence peer)
    {
        var s = Settings.Current;
        var match = s.Friends.FirstOrDefault(f =>
            string.Equals(f.Code, peer.Code, StringComparison.OrdinalIgnoreCase) ||
            (f.Code == "LAN" && string.Equals(f.LastIp, peer.RemoteIp, StringComparison.OrdinalIgnoreCase)));
        if (match == null) return;

        bool changed = false;
        if (match.Code == "LAN") { match.Code = peer.Code; changed = true; }
        if (!string.IsNullOrWhiteSpace(peer.Name) && match.Name != peer.Name) { match.Name = peer.Name; changed = true; }
        if (!string.IsNullOrWhiteSpace(peer.LanUrl) && match.LanUrl != peer.LanUrl) { match.LanUrl = peer.LanUrl; changed = true; }
        if (!string.IsNullOrWhiteSpace(peer.Pet) && match.Pet != peer.Pet) { match.Pet = peer.Pet; changed = true; }
        if (match.LastIp != peer.RemoteIp) { match.LastIp = peer.RemoteIp; changed = true; }
        if (changed) s.SaveSoon();
    }

    private static bool EnsureMutualFriendSaved(PeerPresence peer)
    {
        var s = Settings.Current;
        var existing = s.Friends.FirstOrDefault(f =>
            string.Equals(f.Code, peer.Code, StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrEmpty(f.LastIp) && string.Equals(f.LastIp, peer.RemoteIp, StringComparison.OrdinalIgnoreCase)));

        if (existing != null)
        {
            existing.Code = peer.Code;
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
        try { _udp?.Close(); _udp?.Dispose(); } catch { }
        _udp = null;
    }
}
