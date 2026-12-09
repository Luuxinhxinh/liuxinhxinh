using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Automation;

namespace DynamicIsland.Services;

/// <summary>
/// Where a liked track was playing, and how to find it there again. Windows tells which program plays, not which
/// track page: the track is opened as a search in the same service (Spotify in its app, the rest on their sites).
/// </summary>
public static class MusicSources
{
    /// <summary>A service and its search address ({0} = the escaped "Artist Title").</summary>
    public sealed record Source(string Name, string Search);

    private static readonly (string[] Hints, Source Source)[] Known =
    [
        (["spotify"], new("Spotify", "spotify:search:{0}")),
        (["cinhimbnkkghhklpknlkffjgod", "youtube music"], new("YouTube Music", "https://music.youtube.com/search?q={0}")),
        (["yandex.desktop.music", "yandex.music", "yandexmusic", "яндекс музыка", "yandex music"], new("Яндекс Музыка", "https://music.yandex.ru/search?text={0}")),
        (["applemusic", "apple music"], new("Apple Music", "https://music.apple.com/search?term={0}")),
        (["deezer"], new("Deezer", "https://www.deezer.com/search/{0}")),
        (["soundcloud"], new("SoundCloud", "https://soundcloud.com/search?q={0}")),
        (["vk.com", "vk music", "vk музыка", "вконтакте"], new("VK Музыка", "https://vk.com/audio?q={0}")),
        (["youtube"], new("YouTube", "https://www.youtube.com/results?search_query={0}")),
    ];

    /// <summary>
    /// The service from the player's id (AUMID) or, for a browser, the title of its window with the track in it
    /// ("Time is Running Out - YouTube Music"). Null: a local player, or a site that isn't known.
    /// </summary>
    public static Source? Find(string appId, string? windowTitle = null)
    {
        foreach (var text in new[] { appId, windowTitle })
        {
            if (string.IsNullOrEmpty(text)) continue;
            var t = text.ToLowerInvariant();
            foreach (var (hints, source) in Known)
                if (hints.Any(t.Contains)) return source;
        }
        return null;
    }

    /// <summary>A service by its name (as kept with a liked track).</summary>
    public static Source? Named(string? name) => Known.Select(k => k.Source).FirstOrDefault(s => s.Name == name);

    /// <summary>The address that finds this track in that service.</summary>
    public static string SearchFor(Source source, string query) =>
        string.Format(source.Search, Uri.EscapeDataString(query.Replace(" — ", " ")));

    /// <summary>For a browser: the title of its window that shows the track (the page title names the site).</summary>
    public static string? BrowserTitleWith(string title)
    {
        if (title.Length == 0) return null;
        foreach (var name in new[] { "chrome", "msedge", "firefox", "browser", "opera", "brave", "vivaldi" })
        {
            var all = Process.GetProcessesByName(name);
            try
            {
                foreach (var p in all)
                {
                    string t;
                    try { t = p.MainWindowTitle; } catch (InvalidOperationException) { continue; }   // exited meanwhile
                    if (t.Contains(title, StringComparison.OrdinalIgnoreCase)) return t;
                }
            }
            finally { foreach (var p in all) p.Dispose(); }
        }
        return null;
    }

    /// <summary>Tries to read the active tab's URL from a browser window playing <paramref name="title"/>.</summary>
    public static string? TryGetBrowserUrl(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        foreach (var name in new[] { "chrome", "msedge", "brave", "opera", "vivaldi", "firefox", "browser" })
        {
            var all = Process.GetProcessesByName(name);
            try
            {
                foreach (var p in all)
                {
                    IntPtr hwnd;
                    string t;
                    try { hwnd = p.MainWindowHandle; t = p.MainWindowTitle; }
                    catch { continue; }
                    if (hwnd == IntPtr.Zero || !t.Contains(title, StringComparison.OrdinalIgnoreCase)) continue;
                    var url = ReadAddressBarUrl(hwnd);
                    if (!string.IsNullOrEmpty(url)) return url;
                }
            }
            finally { foreach (var p in all) p.Dispose(); }
        }
        return null;
    }

    private static string? ReadAddressBarUrl(IntPtr hwnd)
    {
        try
        {
            var root = AutomationElement.FromHandle(hwnd);
            if (root == null) return null;
            var edits = root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
            foreach (AutomationElement el in edits)
            {
                if (!el.TryGetCurrentPattern(ValuePattern.Pattern, out var pat) || pat is not ValuePattern vp) continue;
                var val = vp.Current.Value?.Trim();
                if (string.IsNullOrEmpty(val) || val.Contains(' ')) continue;
                if (val.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || val.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                    return val;
                if (val.Contains('.') && val.Contains('/'))
                    return "https://" + val;
            }
        }
        catch { }
        return null;
    }

    /// <summary>Opens any saved URL or deep link; false when it could not be opened.</summary>
    public static bool OpenUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            SafeShell.OpenUrl(url);
            return true;
        }
        try { using var _ = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); return true; }
        catch (Exception ex) { Log.Write($"liked: open url: {ex.GetType().Name}: {ex.Message}"); return false; }
    }

    /// <summary>Opens the search; false when it could not be opened.</summary>
    public static bool Open(Source source, string query) => OpenUrl(SearchFor(source, query));

    /// <summary>Detects a clean source label ("YouTube", "SoundCloud", "Spotify", etc.) from a URL or fallback name.</summary>
    public static string DetectSourceLabel(string? url, string? fallbackSource = null)
    {
        if (!string.IsNullOrWhiteSpace(url))
        {
            var u = url.ToLowerInvariant();
            if (u.Contains("youtube.com") || u.Contains("youtu.be")) return "YouTube";
            if (u.Contains("soundcloud.com")) return "SoundCloud";
            if (u.StartsWith("spotify:") || u.Contains("open.spotify.com")) return "Spotify";
            if (u.Contains("zingmp3.vn")) return "Zing MP3";
            if (u.Contains("nhaccuatui.com")) return "NhacCuaTui";
            if (u.Contains("music.apple.com")) return "Apple Music";
            if (u.Contains("tiktok.com")) return "TikTok";
            if (u.Contains("deezer.com")) return "Deezer";
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host))
                return uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;
        }
        return string.IsNullOrWhiteSpace(fallbackSource) ? "Web" : fallbackSource;
    }

    /// <summary>Extracts a YouTube 11-char video ID from watch, youtu.be, or shorts URLs.</summary>
    public static string? TryExtractYouTubeVideoId(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
        var host = uri.Host.ToLowerInvariant();
        if (host.Contains("youtu.be"))
        {
            var seg = uri.AbsolutePath.Trim('/');
            return seg.Length >= 6 ? seg.Split('/')[0] : null;
        }
        if (host.Contains("youtube.com"))
        {
            if (uri.AbsolutePath.StartsWith("/shorts/", StringComparison.OrdinalIgnoreCase))
            {
                var seg = uri.AbsolutePath["/shorts/".Length..].Trim('/');
                return seg.Length >= 6 ? seg.Split('/')[0] : null;
            }
            var q = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries);
            foreach (var part in q)
            {
                var kv = part.Split('=', 2);
                if (kv.Length == 2 && kv[0] == "v" && kv[1].Length >= 6) return kv[1];
            }
        }
        return null;
    }

    /// <summary>Combines multiple YouTube URLs into a single watch_videos playlist URL (1 browser tab).</summary>
    public static string? BuildYouTubeBatchUrl(IEnumerable<string?> urls)
    {
        var ids = urls.Select(TryExtractYouTubeVideoId).Where(id => !string.IsNullOrEmpty(id)).Distinct().Take(50).ToList();
        if (ids.Count == 0) return null;
        if (ids.Count == 1) return $"https://www.youtube.com/watch?v={ids[0]}";
        return "https://www.youtube.com/watch_videos?video_ids=" + string.Join(",", ids);
    }

    // ------------------------------------------------------------------ focus active playing tab / window (no new tab)

    private static readonly HashSet<string> BrowserProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "brave", "firefox", "opera", "vivaldi", "browser", "coccoc", "arc", "zen", "waterfox", "floorp", "thorium", "chromium"
    };

    private sealed record TopWindow(IntPtr Hwnd, uint Pid, string ProcName, string Title, bool IsBrowser, bool MatchesApp);

    /// <summary>
    /// Switches directly to the already-open browser tab or desktop app window that is currently playing the track.
    /// Never opens a new tab or launches a new window.
    /// </summary>
    public static bool FocusPlayingSource(string appId, string title, string artist = "", string sourceApp = "")
    {
        var windows = EnumerateCandidateWindows(appId, title, sourceApp);
        if (windows.Count == 0) return false;

        // 1. Fast path: an active window title already matches the playing track (active browser tab or desktop player).
        var direct = windows
            .Select(w => (Win: w, Score: ScoreTabTitle(w.Title, title, artist, sourceApp, w.MatchesApp)))
            .Where(x => x.Score >= 70)
            .OrderByDescending(x => x.Win.MatchesApp)
            .ThenByDescending(x => x.Score)
            .FirstOrDefault();
        if (direct.Win != null)
            return Native.ActivateWindow(direct.Win.Hwnd);

        // 2. Browser tab scan (UI Automation): find the exact background tab playing this track and select it.
        var browserWindows = windows
            .Where(w => w.IsBrowser)
            .OrderByDescending(w => w.MatchesApp)
            .ToList();

        (TopWindow Win, AutomationElement Tab, int Score) bestTab = default;
        foreach (var win in browserWindows)
        {
            var found = FindBestBrowserTab(win.Hwnd, title, artist, sourceApp, win.MatchesApp);
            if (found.Tab != null && found.Score > bestTab.Score)
            {
                bestTab = (win, found.Tab, found.Score);
                if (bestTab.Score >= 100 && win.MatchesApp) break; // exact match in the exact browser
            }
        }

        if (bestTab.Tab != null && bestTab.Win != null)
        {
            Native.ActivateWindow(bestTab.Win.Hwnd);
            TrySelectTab(bestTab.Tab);
            return true;
        }

        // 3. Fallback: focus the matching desktop app window (e.g. Spotify, Apple Music, AIMP) or matching browser window.
        var fallback = windows
            .Where(w => w.MatchesApp)
            .OrderByDescending(w => !w.IsBrowser)
            .ThenByDescending(w => ScoreTabTitle(w.Title, title, artist, sourceApp, true))
            .FirstOrDefault();
        if (fallback != null)
            return Native.ActivateWindow(fallback.Hwnd);

        return false;
    }

    private static List<TopWindow> EnumerateCandidateWindows(string appId, string title, string sourceApp)
    {
        int myPid = Environment.ProcessId;
        var list = new List<TopWindow>();
        var procCache = new Dictionary<uint, string>();

        Native.EnumWindows((hwnd, _) =>
        {
            if (!Native.IsWindowVisible(hwnd) || Native.GetWindowTextLength(hwnd) == 0) return true;
            Native.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0 || pid == myPid) return true;

            if (!procCache.TryGetValue(pid, out var procName))
            {
                var path = Native.ProcessPath(pid);
                procName = string.IsNullOrEmpty(path) ? "" : Path.GetFileNameWithoutExtension(path);
                procCache[pid] = procName;
            }
            if (string.IsNullOrEmpty(procName)) return true;

            var winTitle = Native.WindowText(hwnd);
            if (string.IsNullOrWhiteSpace(winTitle)) return true;

            bool isBrowser = BrowserProcessNames.Contains(procName);
            bool matchesApp = ProcessMatchesAppId(appId, procName, winTitle, sourceApp);
            if (!matchesApp && !string.IsNullOrEmpty(appId) && appId.Contains('_'))
            {
                var pkg = Native.PackageFamilyOf((int)pid);
                if (!string.IsNullOrEmpty(pkg) && appId.StartsWith(pkg, StringComparison.OrdinalIgnoreCase))
                    matchesApp = true;
            }

            if (isBrowser || matchesApp || (!string.IsNullOrWhiteSpace(title) && winTitle.Contains(title, StringComparison.OrdinalIgnoreCase)))
                list.Add(new TopWindow(hwnd, pid, procName, winTitle, isBrowser, matchesApp));
            return true;
        }, IntPtr.Zero);

        return list;
    }

    internal static bool ProcessMatchesAppId(string appId, string procName, string windowTitle = "", string sourceApp = "")
    {
        if (string.IsNullOrWhiteSpace(procName)) return false;
        if (!string.IsNullOrWhiteSpace(appId))
        {
            var id = appId.Trim();
            // Installed Chromium PWA: "Chrome._crx_<id>", "MSEdge._crx_<id>"
            var crx = id.IndexOf("._crx_", StringComparison.OrdinalIgnoreCase);
            if (crx > 0)
            {
                var host = id[..crx];
                if (procName.Equals(host, StringComparison.OrdinalIgnoreCase)) return true;
            }
            // Executable or full path ending with .exe
            var exe = id;
            var slash = exe.LastIndexOfAny(['\\', '/']);
            if (slash >= 0) exe = exe[(slash + 1)..];
            var bang = exe.LastIndexOf('!');
            if (bang >= 0) exe = exe[(bang + 1)..];
            if (exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe = exe[..^4];
            if (exe.Length > 0 && procName.Equals(exe, StringComparison.OrdinalIgnoreCase)) return true;
            if (id.Contains(procName, StringComparison.OrdinalIgnoreCase) && procName.Length >= 4) return true;
            // Firefox / Chromium hash AUMID (e.g. 308046B0AF4A39CB)
            if (id.Length >= 12 && id.All(Uri.IsHexDigit) && BrowserProcessNames.Contains(procName)) return true;
        }
        // UWP apps hosted inside ApplicationFrameHost.exe: match by window title vs sourceApp
        if (procName.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(sourceApp) &&
            windowTitle.Contains(sourceApp, StringComparison.OrdinalIgnoreCase))
            return true;

        return false;
    }

    private static (AutomationElement? Tab, int Score) FindBestBrowserTab(IntPtr hwnd, string title, string artist, string sourceApp, bool isPreferredProcess)
    {
        try
        {
            var root = AutomationElement.FromHandle(hwnd);
            if (root == null) return default;

            var tabs = CollectBrowserTabs(root);
            AutomationElement? best = null;
            int bestScore = 0;
            foreach (var tab in tabs)
            {
                string name;
                try { name = tab.Current.Name ?? ""; }
                catch { continue; }
                if (string.IsNullOrWhiteSpace(name)) continue;

                int score = ScoreTabTitle(name, title, artist, sourceApp, isPreferredProcess);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = tab;
                    if (score >= 110) break;
                }
            }
            return bestScore >= 45 ? (best, bestScore) : default;
        }
        catch { return default; }
    }

    /// <summary>Walks browser chrome UI only (skips web Document subtrees) to collect TabItem elements quickly.</summary>
    private static List<AutomationElement> CollectBrowserTabs(AutomationElement root)
    {
        var tabs = new List<AutomationElement>();
        var walker = TreeWalker.ControlViewWalker;
        var queue = new Queue<(AutomationElement El, int Depth)>();
        queue.Enqueue((root, 0));
        int visited = 0;

        while (queue.Count > 0 && visited < 600)
        {
            var (el, depth) = queue.Dequeue();
            visited++;
            if (depth > 9) continue;

            AutomationElement? child;
            try { child = walker.GetFirstChild(el); }
            catch { continue; }

            while (child != null && visited < 600)
            {
                try
                {
                    var ct = child.Current.ControlType;
                    if (ct == ControlType.TabItem)
                    {
                        tabs.Add(child);
                    }
                    else if (ct != ControlType.Document && ct != ControlType.Text && ct != ControlType.Image && ct != ControlType.Button)
                    {
                        queue.Enqueue((child, depth + 1));
                    }
                    child = walker.GetNextSibling(child);
                }
                catch { break; }
            }
        }
        return tabs;
    }

    private static void TrySelectTab(AutomationElement tab)
    {
        try
        {
            if (tab.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var sel) && sel is SelectionItemPattern sip)
            {
                sip.Select();
                return;
            }
            if (tab.TryGetCurrentPattern(InvokePattern.Pattern, out var inv) && inv is InvokePattern ip)
            {
                ip.Invoke();
                return;
            }
            tab.SetFocus();
        }
        catch { }
    }

    internal static int ScoreTabTitle(string tabName, string title, string artist, string sourceApp, bool isPreferredProcess)
    {
        if (string.IsNullOrWhiteSpace(tabName)) return 0;
        var lower = tabName.ToLowerInvariant();
        bool audioPlaying = HasAudioIndicator(lower);
        int bonus = audioPlaying ? 10 : 0;

        if (!string.IsNullOrWhiteSpace(title))
        {
            var cleanTitle = title.Trim();
            if (cleanTitle.Length >= 2 && tabName.Contains(cleanTitle, StringComparison.OrdinalIgnoreCase))
                return 100 + bonus;

            var normTab = NormalizeForMatch(tabName);
            var normTitle = NormalizeForMatch(cleanTitle);
            if (normTitle.Length >= 3 && normTab.Contains(normTitle, StringComparison.Ordinal))
                return 95 + bonus;

            var strippedTitle = NormalizeForMatch(LyricsService.CleanYouTubeNoise(artist, cleanTitle).Title);
            if (strippedTitle.Length >= 3 && normTab.Contains(strippedTitle, StringComparison.Ordinal))
                return 90 + bonus;

            // Token overlap match (handles truncated or reformatted tab titles)
            var titleTokens = normTitle.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(t => t.Length >= 2).Distinct().ToArray();
            if (titleTokens.Length >= 2)
            {
                int hit = titleTokens.Count(t => normTab.Contains(t, StringComparison.Ordinal));
                if (hit * 100 >= titleTokens.Length * 60)
                {
                    int artistHit = !string.IsNullOrWhiteSpace(artist) && normTab.Contains(NormalizeForMatch(artist), StringComparison.Ordinal) ? 10 : 0;
                    return 75 + artistHit + bonus;
                }
            }
        }

        if (audioPlaying)
        {
            if (!string.IsNullOrWhiteSpace(artist) && artist.Trim().Length >= 2 &&
                tabName.Contains(artist.Trim(), StringComparison.OrdinalIgnoreCase))
                return 65;
            if (!string.IsNullOrWhiteSpace(sourceApp) && sourceApp.Trim().Length >= 3 &&
                tabName.Contains(sourceApp.Trim(), StringComparison.OrdinalIgnoreCase))
                return 55;
            if (isPreferredProcess)
                return 45;
        }

        return 0;
    }

    private static bool HasAudioIndicator(string lowerTabName)
    {
        if (lowerTabName.Contains("muted") || lowerTabName.Contains("tắt tiếng") || lowerTabName.Contains("без звука"))
            return false;
        return lowerTabName.Contains("audio playing") ||
               lowerTabName.Contains("playing audio") ||
               lowerTabName.Contains("đang phát âm thanh") ||
               lowerTabName.Contains("phát âm thanh") ||
               lowerTabName.Contains("воспроизведение звука") ||
               lowerTabName.Contains("sound playing");
    }

    private static string NormalizeForMatch(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var sb = new StringBuilder(s.Length);
        bool prevSpace = true;
        foreach (var ch in s.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(ch);
                prevSpace = false;
            }
            else if (!prevSpace)
            {
                sb.Append(' ');
                prevSpace = true;
            }
        }
        return sb.ToString().Trim();
    }
}
