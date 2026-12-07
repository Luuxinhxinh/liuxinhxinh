using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace DynamicIsland.Services;

/// <summary>
/// Updates from the project's GitHub releases. Checks the latest release, compares versions,
/// downloads the installer (only from GitHub, verified against the SHA-256 digest GitHub publishes)
/// and runs it silently; the installer closes the island, updates it in place and starts it again.
/// A portable copy (no installer next to it) just opens the release page.
/// </summary>
public static class Updater
{
    public const string Repo = "Luuxinhxinh/liuxinhxinh";
    public static string ReleasesPage => $"https://github.com/{Repo}/releases/latest";

    public sealed record UpdateInfo(Version Version, string Tag, string? SetupUrl, long SetupSize, string? Sha256, string PageUrl);

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("liuxinh-Updater");   // GitHub requires a user agent; nothing personal in it
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    }

    public static Version Current
    {
        get
        {
            // LIUXINH_FAKE_VERSION or ATOLL_FAKE_VERSION=0.9.0 pretends to be an older build (for testing the updater)
            var fakeEnv = Environment.GetEnvironmentVariable("LIUXINH_FAKE_VERSION") ?? Environment.GetEnvironmentVariable("ATOLL_FAKE_VERSION");
            if (Version.TryParse(fakeEnv, out var fake)) return fake;
            var v = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
    }

    /// <summary>True when this copy can replace itself in place (setup install or standalone liuxinh.exe).</summary>
    public static bool CanSelfUpdate => !Uninstaller.IsDevBuild && !AppPackage.IsPackaged;

    /// <summary>The newer release, or null when this is the latest.</summary>
    public static async Task<UpdateInfo?> CheckAsync(CancellationToken ct = default)
    {
        return Parse(await Http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest", ct), Current);
    }

    /// <summary>GitHub's answer about the latest release: the update, or null when it is not newer than <paramref name="current"/>.</summary>
    internal static UpdateInfo? Parse(string json, Version current)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var latest)) return null;
        latest = new Version(latest.Major, latest.Minor, Math.Max(0, latest.Build));
        if (latest <= current) return null;

        string? url = null, sha = null;
        long size = 0;
        bool preferSetup = Uninstaller.InstalledUninstaller != null;
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            var name = asset.GetProperty("name").GetString() ?? "";
            bool isSetup = name.EndsWith("-setup.exe", StringComparison.OrdinalIgnoreCase);
            bool isSingleExe = name.Equals("liuxinh.exe", StringComparison.OrdinalIgnoreCase);
            if (!isSetup && !isSingleExe) continue;
            if (url != null && ((preferSetup && !isSetup) || (!preferSetup && !isSingleExe))) continue;
            url = asset.GetProperty("browser_download_url").GetString();
            size = asset.TryGetProperty("size", out var sz) && sz.ValueKind == JsonValueKind.Number ? sz.GetInt64() : 0;
            if (asset.TryGetProperty("digest", out var d) && d.GetString() is string digest && digest.StartsWith("sha256:"))
                sha = digest["sha256:".Length..];
            if ((preferSetup && isSetup) || (!preferSetup && isSingleExe)) break;
        }
        var page = root.TryGetProperty("html_url", out var h) ? h.GetString() ?? ReleasesPage : ReleasesPage;
        return new UpdateInfo(latest, tag, url, size, sha, page);
    }

    /// <summary>Download the update binary to a temp file and verify SHA-256 when provided. Reports 0..1.</summary>
    public static async Task<string> DownloadAsync(UpdateInfo info, IProgress<double>? progress, CancellationToken ct = default)
    {
        if (info.SetupUrl == null || !Uri.TryCreate(info.SetupUrl, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || (!uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) && !uri.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("No downloadable executable in this release");

        bool isSetup = info.SetupUrl.EndsWith("-setup.exe", StringComparison.OrdinalIgnoreCase);
        var path = Path.Combine(Path.GetTempPath(), isSetup ? $"liuxinh-{info.Version}-setup.exe" : $"liuxinh-{info.Version}.exe");
        using (var resp = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            resp.EnsureSuccessStatusCode();
            long total = resp.Content.Headers.ContentLength ?? info.SetupSize;
            await using var src = await resp.Content.ReadAsStreamAsync(ct);
            await using var dst = File.Create(path);
            var buf = new byte[81920];
            long done = 0;
            int n;
            while ((n = await src.ReadAsync(buf, ct)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct);
                done += n;
                if (total > 0) progress?.Report((double)done / total);
            }
        }

        if (!string.IsNullOrWhiteSpace(info.Sha256) && info.Sha256.Length == 64)
        {
            await using var f = File.OpenRead(path);
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(f, ct));
            if (!hash.Equals(info.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(path);
                throw new InvalidOperationException("The downloaded update failed the SHA-256 integrity check");
            }
        }
        return path;
    }

    /// <summary>Run setup quietly or swap single-file liuxinh.exe in place and relaunch.</summary>
    public static void Install(string downloadedPath)
    {
        if (downloadedPath.EndsWith("-setup.exe", StringComparison.OrdinalIgnoreCase))
        {
            Process.Start(new ProcessStartInfo(downloadedPath, "/SILENT /SUPPRESSMSGBOXES /NORESTART /RELAUNCH=1") { UseShellExecute = true });
            return;
        }
        var targetExe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(targetExe) || !File.Exists(targetExe))
        {
            Process.Start(new ProcessStartInfo(downloadedPath) { UseShellExecute = true });
            return;
        }
        int pid = Environment.ProcessId;
        var ps = $"Wait-Process -Id {pid} -ErrorAction SilentlyContinue; Start-Sleep -Milliseconds 350; Move-Item -LiteralPath '{downloadedPath.Replace("'", "''")}' -Destination '{targetExe.Replace("'", "''")}' -Force; Start-Process -FilePath '{targetExe.Replace("'", "''")}'";
        Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -WindowStyle Hidden -Command \"{ps}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        });
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => System.Windows.Application.Current.Shutdown());
    }
}