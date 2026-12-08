using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DynamicIsland.Services;

public sealed record LyricLine(TimeSpan Time, string Text);

/// <param name="Synced">true = each line has a timestamp; false = plain text only.</param>
/// <param name="Instrumental">The track has no words (LRCLIB says so).</param>
public sealed record Lyrics(IReadOnlyList<LyricLine> Lines, bool Synced, bool Instrumental = false);

/// <summary>A search result, reduced to what choosing one needs.</summary>
public sealed record LyricsCandidate(double Duration, bool Synced, bool Plain, bool Instrumental, string Artist = "");

/// <summary>
/// Lyrics from LRCLIB (lrclib.net): free, no API key, time-synced LRC. Asked once per track and kept on disk
/// (%APPDATA%\DynamicIsland\lyrics), so a song played again needs no network; "not found" is kept for 3 days.
/// </summary>
public sealed partial class LyricsService
{
    private static readonly HttpClient Http = CreateClient();
    private readonly Dictionary<string, Lyrics?> _cache = new();
    private DateTime _pauseUntil;

    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DynamicIsland", "lyrics");

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        // LRCLIB asks clients to say who they are (an identified client also gets a higher rate limit)
        var version = typeof(LyricsService).Assembly.GetName().Version?.ToString(3) ?? "1";
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"liuxinh/{version} (+https://github.com/Luuxinhxinh/liuxinhxinh)");
        return http;
    }

    public async Task<Lyrics?> GetAsync(string artist, string title, TimeSpan duration, string album = "", string? sourceUrl = null)
    {
        (artist, title) = Clean(artist, title);
        (artist, title) = CleanYouTubeNoise(artist, title);
        if (title.Length == 0) return null;

        var ytId = MusicSources.TryExtractYouTubeVideoId(sourceUrl);
        var cacheKey = $"v3|{artist}\n{title}\n{Math.Round(duration.TotalSeconds / 2)}\n{ytId ?? ""}".ToLowerInvariant();
        if (_cache.TryGetValue(cacheKey, out var cached)) return cached;
        if (FromDisk(cacheKey) is { } disk) { _cache[cacheKey] = disk.Lyrics; return disk.Lyrics; }

        try
        {
            Lyrics? result = null;

            // 1) LRCLIB (exact + search + relaxed ±12s duration fallback for MVs)
            if (DateTime.Now >= _pauseUntil)
                result = await TryFetchLrcLibAsync(artist, title, duration, album);

            // 2) YouTube captions / subtitles (CC) when playing a YouTube URL
            if (result == null && !string.IsNullOrEmpty(ytId))
                result = await TryFetchYouTubeCaptionsAsync(ytId);

            // 3) NetEase Cloud Music (synced LRC, strong V-Pop/C-Pop/TikTok/Lofi coverage)
            if (result == null)
                result = await TryFetchNetEaseAsync(artist, title, duration.TotalSeconds);

            // 4) Lyrics.ovh (plain lyrics fallback)
            if (result == null && artist.Length > 0)
                result = await TryFetchLyricsOvhAsync(artist, title);

            _cache[cacheKey] = result;
            if (result != null) ToDisk(cacheKey, result);
            return result;
        }
        catch (Exception e)
        {
            Log.Write("lyrics: " + e.Message);
            return null; // network problem: don't cache, try again next time
        }
    }

    private async Task<Lyrics?> TryFetchLrcLibAsync(string artist, string title, TimeSpan duration, string album)
    {
        double seconds = Math.Round(duration.TotalSeconds);
        Lyrics? result = null;

        // 1) exact match (artist + title + duration within ±2 s on LRCLIB's side; album helps)
        if (artist.Length > 0 && duration > TimeSpan.Zero)
        {
            var url = $"https://lrclib.net/api/get?track_name={E(title)}&artist_name={E(artist)}&duration={seconds}" +
                      (album.Length > 0 ? $"&album_name={E(album)}" : "");
            using var doc = await TryGetJsonAsync(url);
            if (doc != null) result = FromRecord(doc.RootElement);
        }

        if (result != null) return result;

        // Build candidate (artist, title) pairs (handles YouTube "Artist - Title" or "Title - Artist")
        var pairs = BuildSearchPairs(artist, title);
        foreach (var (pairArtist, pairTitle) in pairs)
        {
            var mainArtist = MainArtist(pairArtist);
            foreach (var url in new[]
            {
                mainArtist.Length > 0 ? $"https://lrclib.net/api/search?track_name={E(pairTitle)}&artist_name={E(mainArtist)}" : null,
                $"https://lrclib.net/api/search?q={E((mainArtist + " " + pairTitle).Trim())}",
                mainArtist.Length > 0 && duration > TimeSpan.Zero ? $"https://lrclib.net/api/search?track_name={E(pairTitle)}" : null,
            })
            {
                if (url == null) continue;
                using var doc = await TryGetJsonAsync(url);
                if (doc == null || doc.RootElement.ValueKind != JsonValueKind.Array) continue;
                var items = doc.RootElement.EnumerateArray().ToList();
                bool titleOnly = !url.Contains("artist_name=") && !url.Contains("?q=");
                var candidates = items.Select(ToCandidate).ToList();

                int best = PickBest(candidates, duration.TotalSeconds, titleOnly ? mainArtist : null);
                if (best >= 0) return FromRecord(items[best]);

                // Relaxed ±12s fallback for music videos with intro/outro when artist matches
                if (duration > TimeSpan.Zero && mainArtist.Length > 0)
                {
                    best = PickBestRelaxed(candidates, duration.TotalSeconds, mainArtist, toleranceSeconds: 12);
                    if (best >= 0) return FromRecord(items[best]);
                }
            }
        }
        return null;
    }

    private static int PickBestRelaxed(IReadOnlyList<LyricsCandidate> items, double duration, string artist, double toleranceSeconds)
    {
        int best = -1, bestRank = 0;
        for (int i = 0; i < items.Count; i++)
        {
            var c = items[i];
            if (duration > 0 && c.Duration > 0 && Math.Abs(c.Duration - duration) > toleranceSeconds) continue;
            if (!SameArtist(c.Artist, artist)) continue;
            int rank = c.Synced ? 3 : c.Plain ? 2 : 0;
            if (rank > bestRank) { best = i; bestRank = rank; }
        }
        return best;
    }

    internal static (string Artist, string Title) CleanYouTubeNoise(string artist, string title)
    {
        artist = YouTubeArtistNoise().Replace(artist, "").Trim();
        title = YouTubeTitleNoise().Replace(title, "").Trim();
        // Strip trailing pipe tags like "Bài hát | Nhạc Trẻ Hot TikTok"
        int pipe = title.IndexOf('|');
        if (pipe > 2) title = title[..pipe].Trim();
        return (artist, title);
    }

    private static List<(string Artist, string Title)> BuildSearchPairs(string artist, string title)
    {
        var list = new List<(string, string)> { (artist, title) };
        var sep = title.IndexOf(" - ", StringComparison.Ordinal);
        if (sep < 0) sep = title.IndexOf(" – ", StringComparison.Ordinal);
        if (sep > 1 && sep + 3 < title.Length)
        {
            var left = title[..sep].Trim();
            var right = title[(sep + 3)..].Trim();
            if (left.Length > 0 && right.Length > 0)
            {
                list.Add((left, right));
                if (!string.Equals(left, artist, StringComparison.OrdinalIgnoreCase))
                    list.Add((right, left));
            }
        }
        return list;
    }

    private async Task<Lyrics?> TryFetchYouTubeCaptionsAsync(string videoId)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://www.youtube.com/watch?v={Uri.EscapeDataString(videoId)}&hl=vi");
            req.Headers.TryAddWithoutValidation("Accept-Language", "vi,en-US;q=0.9,en;q=0.8");
            using var resp = await Http.SendAsync(req);
            if (!resp.IsSuccessStatusCode) return null;
            var html = await resp.Content.ReadAsStringAsync();

            var tracksJson = ExtractCaptionTracksJson(html);
            if (tracksJson == null) return null;

            using var tracksDoc = JsonDocument.Parse(tracksJson);
            if (tracksDoc.RootElement.ValueKind != JsonValueKind.Array) return null;

            string? bestUrl = PickBestCaptionTrackUrl(tracksDoc.RootElement);
            if (string.IsNullOrEmpty(bestUrl)) return null;

            var json3Url = bestUrl.Contains("fmt=", StringComparison.OrdinalIgnoreCase)
                ? bestUrl
                : bestUrl + (bestUrl.Contains('?') ? "&" : "?") + "fmt=json3";
            using var capResp = await Http.GetAsync(json3Url);
            if (capResp.IsSuccessStatusCode)
            {
                var body = await capResp.Content.ReadAsStringAsync();
                var lines = ParseYouTubeJson3(body);
                if (lines.Count > 0) return new Lyrics(lines, Synced: true);
            }

            // Fallback to default XML timedtext
            using var xmlResp = await Http.GetAsync(bestUrl);
            if (xmlResp.IsSuccessStatusCode)
            {
                var xml = await xmlResp.Content.ReadAsStringAsync();
                var lines = ParseYouTubeXml(xml);
                if (lines.Count > 0) return new Lyrics(lines, Synced: true);
            }
        }
        catch (Exception e) { Log.Write("lyrics yt: " + e.Message); }
        return null;
    }

    private static string? ExtractCaptionTracksJson(string html)
    {
        const string marker = "\"captionTracks\":";
        int idx = html.IndexOf(marker, StringComparison.Ordinal);
        if (idx < 0) return null;
        int start = html.IndexOf('[', idx + marker.Length);
        if (start < 0) return null;
        int depth = 0;
        bool inStr = false;
        for (int i = start; i < html.Length; i++)
        {
            char c = html[i];
            if (c == '"' && (i == 0 || html[i - 1] != '\\')) inStr = !inStr;
            if (inStr) continue;
            if (c == '[') depth++;
            else if (c == ']' && --depth == 0) return html[start..(i + 1)];
        }
        return null;
    }

    private static string? PickBestCaptionTrackUrl(JsonElement tracks)
    {
        string? bestUrl = null;
        int bestScore = int.MinValue;
        foreach (var t in tracks.EnumerateArray())
        {
            if (!t.TryGetProperty("baseUrl", out var u) || u.ValueKind != JsonValueKind.String) continue;
            var url = u.GetString();
            if (string.IsNullOrEmpty(url)) continue;

            bool isAsr = t.TryGetProperty("kind", out var k) && k.ValueKind == JsonValueKind.String && k.GetString() == "asr";
            var lang = t.TryGetProperty("languageCode", out var l) && l.ValueKind == JsonValueKind.String ? l.GetString() ?? "" : "";
            int score = (isAsr ? 0 : 100) + (lang.StartsWith("vi", StringComparison.OrdinalIgnoreCase) ? 20 : lang.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? 10 : 0);
            if (score > bestScore) { bestScore = score; bestUrl = url; }
        }
        return bestUrl;
    }

    public static List<LyricLine> ParseYouTubeJson3(string json)
    {
        var lines = new List<LyricLine>();
        if (string.IsNullOrWhiteSpace(json)) return lines;
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("events", out var events) || events.ValueKind != JsonValueKind.Array)
            return lines;

        foreach (var ev in events.EnumerateArray())
        {
            if (!ev.TryGetProperty("tStartMs", out var msProp) || msProp.ValueKind != JsonValueKind.Number) continue;
            if (!ev.TryGetProperty("segs", out var segs) || segs.ValueKind != JsonValueKind.Array) continue;

            var sb = new StringBuilder();
            foreach (var seg in segs.EnumerateArray())
            {
                if (seg.TryGetProperty("utf8", out var u) && u.ValueKind == JsonValueKind.String)
                    sb.Append(u.GetString());
            }
            var text = CleanCaptionText(sb.ToString());
            if (text.Length == 0) continue;

            var time = TimeSpan.FromMilliseconds(Math.Max(0, msProp.GetDouble()));
            lines.Add(new LyricLine(time, text));
        }
        lines.Sort((a, b) => a.Time.CompareTo(b.Time));
        return lines;
    }

    public static List<LyricLine> ParseYouTubeXml(string xml)
    {
        var lines = new List<LyricLine>();
        if (string.IsNullOrWhiteSpace(xml)) return lines;
        foreach (Match m in YtXmlCue().Matches(xml))
        {
            if (!double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var sec)) continue;
            var text = CleanCaptionText(WebUtility.HtmlDecode(m.Groups[2].Value));
            if (text.Length == 0) continue;
            lines.Add(new LyricLine(TimeSpan.FromSeconds(Math.Max(0, sec)), text));
        }
        lines.Sort((a, b) => a.Time.CompareTo(b.Time));
        return lines;
    }

    private static string CleanCaptionText(string raw)
    {
        var text = WebUtility.HtmlDecode(raw).Replace('\r', ' ').Replace('\n', ' ').Trim();
        text = MultiSpace().Replace(text, " ");
        if (text.StartsWith('[') && text.EndsWith(']') && text.Length <= 24) return "";
        if (text.StartsWith('(') && text.EndsWith(')') && text.Length <= 24) return "";
        return text is "♪" or "♫" or "🎵" ? "" : text;
    }

    private async Task<Lyrics?> TryFetchNetEaseAsync(string artist, string title, double durationSec)
    {
        try
        {
            var query = string.IsNullOrWhiteSpace(artist) ? title : $"{title} {MainArtist(artist)}";
            var searchUrl = $"https://music.163.com/api/search/get/web?s={E(query)}&type=1&offset=0&total=true&limit=5";
            using var searchReq = new HttpRequestMessage(HttpMethod.Get, searchUrl);
            searchReq.Headers.TryAddWithoutValidation("Referer", "https://music.163.com/");
            using var searchResp = await Http.SendAsync(searchReq);
            if (!searchResp.IsSuccessStatusCode) return null;

            using var searchDoc = JsonDocument.Parse(await searchResp.Content.ReadAsStringAsync());
            if (!searchDoc.RootElement.TryGetProperty("result", out var res) ||
                !res.TryGetProperty("songs", out var songs) ||
                songs.ValueKind != JsonValueKind.Array)
                return null;

            long bestId = 0;
            foreach (var s in songs.EnumerateArray())
            {
                if (!s.TryGetProperty("id", out var idProp) || idProp.ValueKind != JsonValueKind.Number) continue;
                double sDur = s.TryGetProperty("duration", out var dProp) && dProp.ValueKind == JsonValueKind.Number
                    ? dProp.GetDouble() / 1000.0
                    : 0;
                if (durationSec > 0 && sDur > 0 && Math.Abs(sDur - durationSec) > 12) continue;

                var sTitle = s.TryGetProperty("name", out var nProp) && nProp.ValueKind == JsonValueKind.String ? nProp.GetString() ?? "" : "";
                if (!TitlesRoughlyMatch(sTitle, title)) continue;

                bestId = idProp.GetInt64();
                break;
            }
            if (bestId == 0) return null;

            var lyricUrl = $"https://music.163.com/api/song/lyric?id={bestId}&lv=1&tv=-1";
            using var lyricReq = new HttpRequestMessage(HttpMethod.Get, lyricUrl);
            lyricReq.Headers.TryAddWithoutValidation("Referer", "https://music.163.com/");
            using var lyricResp = await Http.SendAsync(lyricReq);
            if (!lyricResp.IsSuccessStatusCode) return null;

            using var lyricDoc = JsonDocument.Parse(await lyricResp.Content.ReadAsStringAsync());
            if (!lyricDoc.RootElement.TryGetProperty("lrc", out var lrcObj) ||
                !lrcObj.TryGetProperty("lyric", out var lrcProp) ||
                lrcProp.ValueKind != JsonValueKind.String)
                return null;

            return ParseLrcOrPlain(lrcProp.GetString() ?? "");
        }
        catch (Exception e) { Log.Write("lyrics netease: " + e.Message); return null; }
    }

    private async Task<Lyrics?> TryFetchLyricsOvhAsync(string artist, string title)
    {
        try
        {
            var url = $"https://api.lyrics.ovh/v1/{Uri.EscapeDataString(MainArtist(artist))}/{Uri.EscapeDataString(title)}";
            using var doc = await TryGetJsonAsync(url);
            if (doc == null || !doc.RootElement.TryGetProperty("lyrics", out var p) || p.ValueKind != JsonValueKind.String)
                return null;
            var lines = (p.GetString() ?? "").Split('\n')
                .Select(l => l.Trim())
                .Where(l => l.Length > 0 && !l.StartsWith("Paroles de la chanson", StringComparison.OrdinalIgnoreCase))
                .Select(l => new LyricLine(TimeSpan.Zero, l))
                .ToList();
            return lines.Count > 0 ? new Lyrics(lines, Synced: false) : null;
        }
        catch { return null; }
    }

    public static Lyrics? ParseLrcOrPlain(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var synced = ParseLrc(raw);
        if (synced.Count > 0) return new Lyrics(synced, Synced: true);
        var plain = raw.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('['))
            .Select(l => new LyricLine(TimeSpan.Zero, l))
            .ToList();
        return plain.Count > 0 ? new Lyrics(plain, Synced: false) : null;
    }

    private static bool TitlesRoughlyMatch(string a, string b)
    {
        static string Norm(string s) => NonAlnumUnicode().Replace(s.ToLowerInvariant(), "");
        var na = Norm(a);
        var nb = Norm(b);
        if (na.Length == 0 || nb.Length == 0) return false;
        return na.Contains(nb, StringComparison.Ordinal) || nb.Contains(na, StringComparison.Ordinal);
    }

    [GeneratedRegex(@"\s*[-–]?\s*\b(topic|official|vevo)\b\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex YouTubeArtistNoise();

    [GeneratedRegex(@"\s*[\(\[](?:official\s*(?:music\s*)?video|official\s*mv|official\s*audio|lyric(?:s)?\s*video|lyrics?|vietsub[^)\]]*|lofi[^)\]]*|remix[^)\]]*|speed\s*up|sped\s*up|karaoke|cover|live|full\s*mv|audio|hd|4k)[\)\]]|\b(?:lyrics?\s*video|official\s*mv|official\s*audio|vietsub)\b", RegexOptions.IgnoreCase)]
    private static partial Regex YouTubeTitleNoise();

    [GeneratedRegex(@"<text\s+start=""([^""]+)""[^>]*>([\s\S]*?)</text>", RegexOptions.IgnoreCase)]
    private static partial Regex YtXmlCue();

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultiSpace();

    [GeneratedRegex(@"[^\p{L}\p{N}]")]
    private static partial Regex NonAlnumUnicode();

    private async Task<JsonDocument?> TryGetJsonAsync(string url)
    {
        using var response = await Http.GetAsync(url);
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(60);
            _pauseUntil = DateTime.Now + wait + TimeSpan.FromSeconds(Random.Shared.NextDouble() * wait.TotalSeconds * 0.3);
            throw new HttpRequestException($"LRCLIB asks to wait {wait.TotalSeconds:0} s");
        }
        if (!response.IsSuccessStatusCode) return null;
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private static LyricsCandidate ToCandidate(JsonElement e) => new(
        e.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() : 0,
        HasText(e, "syncedLyrics"), HasText(e, "plainLyrics"),
        e.TryGetProperty("instrumental", out var i) && i.ValueKind == JsonValueKind.True,
        e.TryGetProperty("artistName", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString()! : "");

    /// <summary>
    /// The best search result for a track of this length: only those within ±2 s (when the length is known),
    /// synced before plain, words before "instrumental". −1 when none fits.
    /// </summary>
    public static int PickBest(IReadOnlyList<LyricsCandidate> items, double duration, string? artist = null)
    {
        int best = -1, bestRank = 0;
        for (int i = 0; i < items.Count; i++)
        {
            var c = items[i];
            if (duration > 0 && c.Duration > 0 && Math.Abs(c.Duration - duration) > 2) continue;
            if (artist != null && !SameArtist(c.Artist, artist)) continue;
            int rank = c.Synced ? 3 : c.Plain ? 2 : c.Instrumental ? 1 : 0;
            if (rank > bestRank) { best = i; bestRank = rank; }
        }
        return best;
    }

    private static bool HasText(JsonElement e, string prop) =>
        e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String && v.GetString()!.Length > 0;

    private static Lyrics? FromRecord(JsonElement e)
    {
        if (HasText(e, "syncedLyrics"))
        {
            var lines = ParseLrc(e.GetProperty("syncedLyrics").GetString()!);
            if (lines.Count > 0) return new Lyrics(lines, true);
        }
        if (HasText(e, "plainLyrics"))
        {
            var lines = e.GetProperty("plainLyrics").GetString()!
                .Split('\n')
                .Select(l => l.Trim())
                .Where(l => l.Length > 0)
                .Select(l => new LyricLine(TimeSpan.Zero, l))
                .ToList();
            if (lines.Count > 0) return new Lyrics(lines, false);
        }
        if (e.TryGetProperty("instrumental", out var i) && i.ValueKind == JsonValueKind.True) return new Lyrics([], false, Instrumental: true);
        return null;
    }

    /// <summary>
    /// LRC to lines: "[mm:ss.xx]text" (also [mm:ss:xx] and [mm:ss]), several stamps on one line, tags like
    /// [ar:…] skipped; [offset:+250] moves every line earlier by 250 ms (negative: later).
    /// </summary>
    public static List<LyricLine> ParseLrc(string lrc)
    {
        var result = new List<LyricLine>();
        double offsetMs = 0;
        foreach (var raw in lrc.Split('\n'))
        {
            var off = OffsetTag().Match(raw);
            if (off.Success) { offsetMs = double.Parse(off.Groups[1].Value, CultureInfo.InvariantCulture); continue; }
            var stamps = TimeTag().Matches(raw);
            if (stamps.Count == 0) continue;
            var text = TimeTag().Replace(raw, "").Trim();
            foreach (Match m in stamps)
            {
                var minutes = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                var seconds = double.Parse(m.Groups[2].Value.Replace(':', '.'), CultureInfo.InvariantCulture);
                result.Add(new LyricLine(TimeSpan.FromSeconds(minutes * 60 + seconds), text));
            }
        }
        if (offsetMs != 0)
            for (int i = 0; i < result.Count; i++)
                result[i] = result[i] with { Time = TimeSpan.FromMilliseconds(Math.Max(0, result[i].Time.TotalMilliseconds - offsetMs)) };
        result.Sort((a, b) => a.Time.CompareTo(b.Time));
        return result;
    }

    /// <summary>The line being sung at t (the last one that started at or before t), −1 before the first.</summary>
    public static int LineAt(IReadOnlyList<LyricLine> lines, TimeSpan t)
    {
        int lo = 0, hi = lines.Count - 1, found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (lines[mid].Time <= t) { found = mid; lo = mid + 1; } else hi = mid - 1;
        }
        return found;
    }

    // ------------------------------------------------------------------ disk cache

    private sealed record Stored(bool Found, bool Synced, bool Instrumental, List<double> Times, List<string> Texts, DateTime At);

    private static string FileFor(string key) =>
        Path.Combine(Folder, Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key)))[..20] + ".json");

    private static (Lyrics? Lyrics, bool Hit)? FromDisk(string key)
    {
        try
        {
            var path = FileFor(key);
            if (!File.Exists(path)) return null;
            var s = JsonSerializer.Deserialize<Stored>(File.ReadAllText(path));
            if (s == null) return null;
            if (!s.Found) return DateTime.Now - s.At < TimeSpan.FromDays(3) ? (null, true) : null;   // ask again after a few days
            var lines = s.Times.Zip(s.Texts, (t, x) => new LyricLine(TimeSpan.FromMilliseconds(t), x)).ToList();
            return (new Lyrics(lines, s.Synced, s.Instrumental), true);
        }
        catch (Exception e) { Log.Write("lyrics cache read: " + e.Message); return null; }
    }

    private static void ToDisk(string key, Lyrics? l)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var s = new Stored(l != null, l?.Synced ?? false, l?.Instrumental ?? false,
                               l?.Lines.Select(x => x.Time.TotalMilliseconds).ToList() ?? [], l?.Lines.Select(x => x.Text).ToList() ?? [], DateTime.Now);
            var path = FileFor(key);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(s));
            File.Move(path + ".tmp", path, overwrite: true);
        }
        catch (Exception e) { Log.Write("lyrics cache write: " + e.Message); }
    }

    /// <summary>
    /// One artist is the other, ignoring case, ё/е, spaces and punctuation ("Би-2" = "би 2"), and Cyrillic against
    /// Latin ("Анна Асти" = "ANNA ASTI"): Yandex and VK often spell an artist one way and LRCLIB the other.
    /// </summary>
    public static bool SameArtist(string a, string b)
    {
        static string N(string s) => new(s.ToLowerInvariant().Replace('ё', 'е').Where(char.IsLetterOrDigit).ToArray());
        static bool In(string x, string y) => x.Length > 0 && y.Length > 0 && (x.Contains(y) || y.Contains(x));
        string x = N(a), y = N(b);
        return In(x, y) || In(Latin(x), Latin(y));
    }

    private static string Latin(string s)
    {
        var sb = new StringBuilder(s.Length + 8);
        foreach (var c in s)
            sb.Append(c switch
            {
                'а' => "a", 'б' => "b", 'в' => "v", 'г' => "g", 'ґ' => "g", 'д' => "d", 'е' => "e", 'є' => "ye", 'ж' => "zh",
                'з' => "z", 'и' => "i", 'і' => "i", 'ї' => "yi", 'й' => "y", 'к' => "k", 'л' => "l", 'м' => "m", 'н' => "n",
                'о' => "o", 'п' => "p", 'р' => "r", 'с' => "s", 'т' => "t", 'у' => "u", 'ф' => "f", 'х' => "h", 'ц' => "ts",
                'ч' => "ch", 'ш' => "sh", 'щ' => "sch", 'ъ' or 'ь' => "", 'ы' => "y", 'э' => "e", 'ю' => "yu", 'я' => "ya",
                _ => c.ToString(),
            });
        // spellings the Latin side varies in: "kh"/"h", "j"/"y", "x"/"ks"
        return sb.Replace("kh", "h").Replace('j', 'y').Replace("x", "ks").ToString();
    }

    /// <summary>
    /// What players put around a song's name, taken away: "(Official Video)", "(feat. X)", "(prod. by Y)",
    /// "[Explicit]", "(OST …)", " - Remastered", emoji; "Artist - Song" and "Artist — Song" titles (YouTube, VK in
    /// a browser) are split into artist and song.
    /// </summary>
    public static (string artist, string title) Clean(string artist, string title)
    {
        title = NoEmoji(title); artist = NoEmoji(artist);
        var pipe = title.IndexOf(" | ", StringComparison.Ordinal);   // "Song | NCS Release"
        if (pipe > 0) title = title[..pipe];
        title = Junk().Replace(title, "").Trim();
        title = Extra().Replace(title, "").Trim();
        title = Featuring().Replace(title, "").Trim();               // "(feat. X)" confuses search
        title = VersionSuffix().Replace(title, "").Trim();   // "Song - Remastered 2011" -> "Song"
        artist = artist.Replace(" - Topic", "", StringComparison.OrdinalIgnoreCase).Trim();

        // YouTube or VK in a browser: artist = channel name, title = "Artist - Song" (or with a long dash)
        var m = TitleDash().Match(title);
        if (m.Success)
        {
            var left = title[..m.Index].Trim();
            var right = title[(m.Index + m.Length)..].Trim();
            if (left.Length > 0 && right.Length > 0)
            {
                artist = left;
                title = right;
            }
        }
        return (Spaces().Replace(artist, " ").Trim(), Spaces().Replace(title, " ").Trim());
    }

    private static string NoEmoji(string s) =>
        new(s.Where(c => !char.IsSurrogate(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.OtherSymbol && c != (char)0xFE0F).ToArray());   // FE0F: "show as emoji"

    private static string MainArtist(string artist)
    {
        var cut = MainArtistSplit().Split(artist);
        return cut.Length > 0 ? cut[0].Trim() : artist;
    }

    private static string E(string s) => Uri.EscapeDataString(s);

    [GeneratedRegex(@"\[(\d+):(\d+(?:[.:]\d+)?)\]")]
    private static partial Regex TimeTag();

    [GeneratedRegex(@"^\s*\[offset:\s*([+-]?\d+)\s*\]", RegexOptions.IgnoreCase)]
    private static partial Regex OffsetTag();

    [GeneratedRegex(@"\s*[\(\[][^\)\]]*(official|video|audio|lyric|clip|клип|visuali[sz]er|remaster|\bmv\b|\bhd\b|4k)[^\)\]]*[\)\]]",
        RegexOptions.IgnoreCase)]
    private static partial Regex Junk();

    [GeneratedRegex(@"\s*[\(\[](?:prod\.?|produced|explicit|ost|саундтрек|из (?:к/ф|фильма|сериала))(?![a-zа-я])[^\)\]]*[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex Extra();

    [GeneratedRegex(@"\s+[-–—]\s+")]
    private static partial Regex TitleDash();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\s*[\(\[](?:feat\.?|ft\.?|featuring|при уч\.)\s[^\)\]]*[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex Featuring();

    [GeneratedRegex(@"\s+-\s+[^-]*(remaster|live|version|edit|mix|mono|stereo|acoustic|demo)[^-]*$", RegexOptions.IgnoreCase)]
    private static partial Regex VersionSuffix();

    [GeneratedRegex(@"\s+(?:feat\.?|ft\.?|featuring|x|&)\s+|,\s*", RegexOptions.IgnoreCase)]
    private static partial Regex MainArtistSplit();
}
