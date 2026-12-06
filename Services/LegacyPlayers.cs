using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DynamicIsland.Services;

/// <summary>
/// AIMP and Winamp don't always report to Windows media controls,
/// so we read them directly from their windows and control them via their remote APIs.
/// </summary>
public static class LegacyPlayers
{
    public sealed record Track(string App, string Artist, string Title, bool Playing);

    // Winamp IPC
    private const int IPC_ISPLAYING = 104;
    private const int WA_PREV = 40044, WA_PLAY = 40045, WA_PAUSE = 40046, WA_NEXT = 40048;

    // AIMP remote API (apiRemote.h)
    private const int AIMP_RA_WM_COMMAND = Native.WM_USER + 0x75;
    private const int AIMP_PLAYPAUSE = 14, AIMP_NEXT = 17, AIMP_PREV = 18;

    private static readonly string[] YandexNames = ["Яндекс Музыка", "Yandex Music", "YandexMusic", "Y.Music"];

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(IntPtr hWnd);
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    private static readonly Dictionary<uint, bool> YandexPids = [];
    private static int _pollTick;

    private static IntPtr Winamp => Native.FindWindow("Winamp v1.x", null);
    private static IntPtr AimpRemote => Native.FindWindow("AIMP2_RemoteInfo", "AIMP2_RemoteInfo");
    private static IntPtr AimpMain => Native.FindWindow("TAIMPMainForm", null);

    public static Track? Detect()
    {
        var wa = Winamp;
        if (wa != IntPtr.Zero && !IsHungAppWindow(wa))
        {
            var title = Native.WindowText(wa);
            var state = (int)Native.SendMessage(wa, Native.WM_USER, 0, IPC_ISPLAYING);
            title = System.Text.RegularExpressions.Regex.Replace(title, @"^\d+\.\s*", "");
            title = title.Replace(" - Winamp", "").Replace("[Paused]", "").Replace("[Stopped]", "").Trim();
            if (title.Length > 0 && !title.Equals("Winamp", StringComparison.OrdinalIgnoreCase))
            {
                var (artist, song) = Split(title);
                return new Track("Winamp", artist, song, state == 1);
            }
        }

        // Fast AIMP check via class name (0.002 ms when AIMP is not running; zero Process.GetProcesses calls)
        var aimpWnd = AimpMain;
        if (aimpWnd != IntPtr.Zero && !IsHungAppWindow(aimpWnd))
        {
            var aimp = Native.WindowText(aimpWnd).Trim();
            if (aimp.Length > 0 && !aimp.StartsWith("AIMP", StringComparison.OrdinalIgnoreCase))
            {
                var (artist, song) = Split(aimp);
                return new Track("AIMP", artist, song, true);
            }
        }

        // Lightweight EnumWindows with PID cache for Yandex Music (avoids NtQuerySystemInformation stalls)
        foreach (var title in YandexWindowTitles())
        {
            if (title.Length == 0 || YandexNames.Any(n => title.Equals(n, StringComparison.OrdinalIgnoreCase)) ||
                title.StartsWith("Яндекс Музыка", StringComparison.OrdinalIgnoreCase) || title.StartsWith("Yandex Music", StringComparison.OrdinalIgnoreCase))
                continue;
            var t = title;
            int cut = t.IndexOf(". Слушать", StringComparison.Ordinal);
            if (cut > 0) t = t[..cut];
            var i = t.IndexOf(" — ", StringComparison.Ordinal);
            if (i < 0) i = t.IndexOf(" - ", StringComparison.Ordinal);
            return i > 0
                ? new Track("Яндекс Музыка", t[(i + 3)..].Trim(), t[..i].Trim(), true)
                : new Track("Яндекс Музыка", "", t, true);
        }
        return null;
    }

    private static List<string> YandexWindowTitles()
    {
        var titles = new List<string>();
        lock (YandexPids)
        {
            if (++_pollTick % 120 == 0) YandexPids.Clear();
            EnumWindows((h, _) =>
            {
                if (!IsWindowVisible(h)) return true;
                Native.GetWindowThreadProcessId(h, out uint pid);
                if (pid == 0) return true;
                if (!YandexPids.TryGetValue(pid, out bool isYandex))
                {
                    string pname = "";
                    try { using var p = Process.GetProcessById((int)pid); pname = p.ProcessName; } catch { }
                    isYandex = pname.Length > 0 && YandexNames.Any(y => pname.Equals(y, StringComparison.OrdinalIgnoreCase));
                    YandexPids[pid] = isYandex;
                }
                if (!isYandex || IsHungAppWindow(h)) return true;
                var t = Native.WindowText(h).Trim();
                if (t.Length > 0) titles.Add(t);
                return true;
            }, IntPtr.Zero);
        }
        return titles;
    }

    private static (string, string) Split(string s)
    {
        var i = s.IndexOf(" - ", StringComparison.Ordinal);
        return i > 0 ? (s[..i].Trim(), s[(i + 3)..].Trim()) : ("", s);
    }

    public static void PlayPause(Track t)
    {
        if (t.App == "Winamp" && Winamp != IntPtr.Zero)
            Native.SendMessage(Winamp, Native.WM_COMMAND, t.Playing ? WA_PAUSE : WA_PLAY, 0);
        else if (t.App == "AIMP" && AimpRemote != IntPtr.Zero)
            Native.SendMessage(AimpRemote, AIMP_RA_WM_COMMAND, AIMP_PLAYPAUSE, 0);
        else
            Native.PressKey(0xB3); // VK_MEDIA_PLAY_PAUSE
    }

    public static void Next(Track t)
    {
        if (t.App == "Winamp" && Winamp != IntPtr.Zero)
            Native.SendMessage(Winamp, Native.WM_COMMAND, WA_NEXT, 0);
        else if (t.App == "AIMP" && AimpRemote != IntPtr.Zero)
            Native.SendMessage(AimpRemote, AIMP_RA_WM_COMMAND, AIMP_NEXT, 0);
        else
            Native.PressKey(0xB0); // VK_MEDIA_NEXT_TRACK
    }

    public static void Previous(Track t)
    {
        if (t.App == "Winamp" && Winamp != IntPtr.Zero)
            Native.SendMessage(Winamp, Native.WM_COMMAND, WA_PREV, 0);
        else if (t.App == "AIMP" && AimpRemote != IntPtr.Zero)
            Native.SendMessage(AimpRemote, AIMP_RA_WM_COMMAND, AIMP_PREV, 0);
        else
            Native.PressKey(0xB1); // VK_MEDIA_PREV_TRACK
    }
}
