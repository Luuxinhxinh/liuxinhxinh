using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DynamicIsland;

/// <summary>Mini Task Manager inside the System tab: lightweight, zero-idle-cost process monitor & killer.</summary>
public partial class MainWindow
{
    private sealed record TaskGroupInfo(
        string ProcessName,
        string DisplayName,
        string ExePath,
        int[] Pids,
        bool HasWindow,
        long MemoryBytes,
        double CpuPercent,
        BitmapSource? Icon);

    private readonly Dictionary<int, TimeSpan> _taskPrevCpu = [];
    private DateTime _taskPrevSampleAt = DateTime.MinValue;
    private DateTime _taskLastRefreshAt = DateTime.MinValue;
    private readonly ConcurrentDictionary<string, BitmapSource?> _taskIconCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _taskExePathCache = new(StringComparer.OrdinalIgnoreCase);
    private List<TaskGroupInfo> _taskSnapshot = [];
    private int _taskTotalProcs;
    private bool _taskRefreshing;
    private bool _taskAppsOnly = true;
    private string _taskSortBy = "ram"; // "ram", "cpu", "name"

    private async Task RefreshTaskManagerAsync(bool force = false)
    {
        if (_taskRefreshing) return;
        if (!force && (DateTime.UtcNow - _taskLastRefreshAt).TotalSeconds < 2.2) return;
        _taskRefreshing = true;
        _taskLastRefreshAt = DateTime.UtcNow;

        try
        {
            var result = await Task.Run(SampleTaskGroups);
            _taskSnapshot = result.Groups;
            _taskTotalProcs = result.TotalProcs;
            RenderTaskManagerList();
        }
        catch { }
        finally
        {
            _taskRefreshing = false;
        }
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformation(int infoClass, IntPtr buf, int len, out int retLen);

    /// <summary>
    /// Reads Windows Task Manager's exact "Memory" metric (Private Working Set) for all PIDs in one ~1ms kernel call.
    /// </summary>
    private static Dictionary<int, long> QueryPrivateWorkingSets()
    {
        var map = new Dictionary<int, long>(256);
        int size = 1024 * 1024;
        IntPtr buf = Marshal.AllocHGlobal(size);
        try
        {
            while (NtQuerySystemInformation(5, buf, size, out int needed) == unchecked((int)0xC0000004))
            {
                Marshal.FreeHGlobal(buf);
                size = needed + 65536;
                buf = Marshal.AllocHGlobal(size);
            }
            long offset = 0;
            while (true)
            {
                IntPtr cur = new IntPtr(buf.ToInt64() + offset);
                uint next = (uint)Marshal.ReadInt32(cur, 0);
                long privWs = Marshal.ReadInt64(cur, 8);
                int pid = Marshal.ReadIntPtr(cur, 80).ToInt32();
                map[pid] = privWs;
                if (next == 0) break;
                offset += next;
            }
        }
        catch { }
        finally { Marshal.FreeHGlobal(buf); }
        return map;
    }

    private (List<TaskGroupInfo> Groups, int TotalProcs) SampleTaskGroups()
    {
        var now = DateTime.UtcNow;
        double elapsedSec = _taskPrevSampleAt == DateTime.MinValue ? 0 : Math.Max(0.2, (now - _taskPrevSampleAt).TotalSeconds);
        int cpuCount = Math.Max(1, Environment.ProcessorCount);

        var privWsMap = QueryPrivateWorkingSets();
        var nextCpu = new Dictionary<int, TimeSpan>();
        var grouped = new Dictionary<string, (string Display, string Exe, List<int> Pids, bool HasWin, long Mem, double Cpu)>(StringComparer.OrdinalIgnoreCase);
        int totalProcs = 0;

        Process[] all;
        try { all = Process.GetProcesses(); }
        catch { return ([], 0); }

        foreach (var p in all)
        {
            using (p)
            {
                totalProcs++;
                try
                {
                    if (p.Id <= 4) continue;
                    string pname = p.ProcessName;
                    long mem = 0;
                    if (privWsMap.TryGetValue(p.Id, out long pws) && pws > 0) mem = pws;
                    else { try { mem = p.WorkingSet64; } catch { } }

                    double cpuPct = 0;
                    try
                    {
                        var total = p.TotalProcessorTime;
                        nextCpu[p.Id] = total;
                        if (elapsedSec > 0 && _taskPrevCpu.TryGetValue(p.Id, out var prev))
                        {
                            double delta = (total - prev).TotalSeconds;
                            if (delta > 0) cpuPct = Math.Clamp(delta / (elapsedSec * cpuCount) * 100.0, 0, 100);
                        }
                    }
                    catch { }

                    bool hasWin = false;
                    string winTitle = "";
                    try
                    {
                        if (p.MainWindowHandle != IntPtr.Zero)
                        {
                            hasWin = true;
                            winTitle = p.MainWindowTitle ?? "";
                        }
                    }
                    catch { }

                    bool queryExe = hasWin || !_taskAppsOnly;
                    if (!grouped.TryGetValue(pname, out var g))
                    {
                        string exe = queryExe ? GetCachedExePath(pname, p) : "";
                        string friendly = FriendlyTaskName(pname, winTitle, exe);
                        g = (friendly, exe, new List<int> { p.Id }, hasWin, mem, cpuPct);
                    }
                    else
                    {
                        g.Pids.Add(p.Id);
                        g.Mem += mem;
                        g.Cpu = Math.Min(100, g.Cpu + cpuPct);
                        if (hasWin && !g.HasWin)
                        {
                            g.HasWin = true;
                            if (!string.IsNullOrWhiteSpace(winTitle) && string.Equals(g.Display, pname, StringComparison.OrdinalIgnoreCase))
                                g.Display = FriendlyTaskName(pname, winTitle, g.Exe);
                        }
                        if (queryExe && string.IsNullOrEmpty(g.Exe))
                            g.Exe = GetCachedExePath(pname, p);
                    }
                    grouped[pname] = g;
                }
                catch { }
            }
        }

        _taskPrevCpu.Clear();
        foreach (var kv in nextCpu) _taskPrevCpu[kv.Key] = kv.Value;
        _taskPrevSampleAt = now;

        // Keep icon cache bounded so RAM never grows
        if (_taskIconCache.Count > 80) _taskIconCache.Clear();

        var list = new List<TaskGroupInfo>(grouped.Count);
        foreach (var kv in grouped)
        {
            var g = kv.Value;
            BitmapSource? icon = !string.IsNullOrEmpty(g.Exe) ? GetCachedExeIcon(g.Exe) : null;
            list.Add(new TaskGroupInfo(kv.Key, g.Display, g.Exe, g.Pids.ToArray(), g.HasWin, g.Mem, g.Cpu, icon));
        }

        return (list, totalProcs);
    }

    private string GetCachedExePath(string pname, Process p)
    {
        if (_taskExePathCache.TryGetValue(pname, out var cached)) return cached;
        string path = "";
        try { path = p.MainModule?.FileName ?? ""; } catch { }
        if (_taskExePathCache.Count > 400) _taskExePathCache.Clear();
        _taskExePathCache[pname] = path;
        return path;
    }

    private BitmapSource? GetCachedExeIcon(string exePath)
    {
        return _taskIconCache.GetOrAdd(exePath, path =>
        {
            try
            {
                if (!File.Exists(path)) return null;
                using var ico = System.Drawing.Icon.ExtractAssociatedIcon(path);
                if (ico == null) return null;
                var src = Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(20, 20));
                src.Freeze();
                return src;
            }
            catch { return null; }
        });
    }

    private static string FriendlyTaskName(string processName, string winTitle, string exePath)
    {
        var known = Services.ProgressWatcher.Friendly(processName);
        if (!string.Equals(known, processName, StringComparison.OrdinalIgnoreCase)) return known;
        if (!string.IsNullOrEmpty(exePath))
        {
            try
            {
                var desc = FileVersionInfo.GetVersionInfo(exePath).FileDescription;
                if (!string.IsNullOrWhiteSpace(desc) && desc.Length <= 32) return desc.Trim();
            }
            catch { }
        }
        return processName;
    }

    private void RenderTaskManagerList()
    {
        if (SysTaskList == null) return;

        string query = (SysTaskSearch?.Text ?? "").Trim();
        if (SysTaskSearchHint != null)
            SysTaskSearchHint.Visibility = string.IsNullOrEmpty(query) ? Visibility.Visible : Visibility.Collapsed;

        // Update filter/sort pill highlights
        UpdateTaskPillStyle(SysTaskFilterApps, _taskAppsOnly);
        UpdateTaskPillStyle(SysTaskFilterAll, !_taskAppsOnly);
        UpdateTaskPillStyle(SysTaskSortRam, _taskSortBy == "ram");
        UpdateTaskPillStyle(SysTaskSortCpu, _taskSortBy == "cpu");
        UpdateTaskPillStyle(SysTaskSortName, _taskSortBy == "name");

        IEnumerable<TaskGroupInfo> items = _taskSnapshot;
        if (!string.IsNullOrEmpty(query))
        {
            items = items.Where(x =>
                x.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                x.ProcessName.Contains(query, StringComparison.OrdinalIgnoreCase));
        }
        else if (_taskAppsOnly)
        {
            items = items.Where(x => x.HasWindow);
        }

        items = _taskSortBy switch
        {
            "cpu" => items.OrderByDescending(x => x.CpuPercent).ThenByDescending(x => x.MemoryBytes),
            "name" => items.OrderBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase),
            _ => items.OrderByDescending(x => x.MemoryBytes),
        };

        var shown = items.Take(string.IsNullOrEmpty(query) ? 18 : 30).ToList();
        int appCount = _taskSnapshot.Count(x => x.HasWindow);
        if (SysTaskCountText != null)
            SysTaskCountText.Text = L.F("{0} app · {1} tiến trình", appCount, _taskTotalProcs);

        SysTaskList.Children.Clear();
        if (shown.Count == 0)
        {
            SysTaskList.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(query) ? L.T("Đang tải danh sách tiến trình…") : L.F("Không tìm thấy «{0}»", query),
                Style = (Style)FindResource("Muted"),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 24, 0, 0),
            });
            return;
        }

        foreach (var item in shown)
        {
            var row = new Border
            {
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(7, 4, 5, 4),
                Margin = new Thickness(0, 0, 0, 3),
                Background = (Brush)FindResource("ChipBg"),
                ToolTip = string.IsNullOrEmpty(item.ExePath)
                    ? L.F("{0}.exe ({1} tiến trình)", item.ProcessName, item.Pids.Length)
                    : $"{item.ProcessName}.exe · {item.ExePath}",
            };

            var dock = new DockPanel();

            // Right actions: End Task + Open folder
            var killBtn = new Button
            {
                Content = "\uE711",
                FontFamily = (FontFamily)FindResource("IconFont"),
                FontSize = 9.5,
                Width = 22,
                Height = 22,
                Style = (Style)FindResource("IconButton"),
                ToolTip = L.F("Tắt {0} ({1} tiến trình)", item.DisplayName, item.Pids.Length),
            };
            killBtn.SetResourceReference(Button.ForegroundProperty, "Danger");
            var captured = item;
            killBtn.Click += (_, _) => EndTaskGroup(captured);
            DockPanel.SetDock(killBtn, Dock.Right);
            dock.Children.Add(killBtn);

            if (!string.IsNullOrEmpty(item.ExePath))
            {
                var openBtn = new Button
                {
                    Content = "\uE838",
                    FontFamily = (FontFamily)FindResource("IconFont"),
                    FontSize = 10,
                    Width = 22,
                    Height = 22,
                    Style = (Style)FindResource("IconButton"),
                    ToolTip = L.T("Mở thư mục chứa file"),
                };
                openBtn.SetResourceReference(Button.ForegroundProperty, "Fg2");
                var exe = item.ExePath;
                openBtn.Click += (_, _) =>
                {
                    try { Process.Start("explorer.exe", $"/select,\"{exe}\""); } catch { }
                };
                DockPanel.SetDock(openBtn, Dock.Right);
                dock.Children.Add(openBtn);
            }

            // Metrics: RAM + CPU
            var metrics = new StackPanel
            {
                Orientation = Orientation.Vertical,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 4, 0),
                Width = 62,
            };
            var ramText = new TextBlock
            {
                Text = FormatTaskRam(item.MemoryBytes),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                TextAlignment = TextAlignment.Right,
            };
            ramText.SetResourceReference(TextBlock.ForegroundProperty, item.MemoryBytes >= 1024L * 1024 * 1024 ? "Warm" : "Fg");
            var cpuText = new TextBlock
            {
                Text = item.CpuPercent >= 0.1 ? $"{item.CpuPercent:0.0}% CPU" : "0% CPU",
                FontSize = 9.5,
                TextAlignment = TextAlignment.Right,
            };
            cpuText.SetResourceReference(TextBlock.ForegroundProperty, item.CpuPercent >= 25 ? "Danger" : "Fg2");
            metrics.Children.Add(ramText);
            metrics.Children.Add(cpuText);
            DockPanel.SetDock(metrics, Dock.Right);
            dock.Children.Add(metrics);

            // Left icon (18x18 real app icon or fallback glyph)
            FrameworkElement iconEl;
            if (item.Icon != null)
            {
                iconEl = new Image
                {
                    Source = item.Icon,
                    Width = 18,
                    Height = 18,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 7, 0),
                };
            }
            else
            {
                iconEl = new TextBlock
                {
                    Text = item.HasWindow ? "\uE737" : "\uE756",
                    FontFamily = (FontFamily)FindResource("IconFont"),
                    FontSize = 13,
                    Width = 18,
                    TextAlignment = TextAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 7, 0),
                    Foreground = (Brush)FindResource("Fg2"),
                };
            }
            DockPanel.SetDock(iconEl, Dock.Left);
            dock.Children.Add(iconEl);

            // Center: app name + process count
            var nameStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            string title = item.Pids.Length > 1 ? $"{item.DisplayName} ({item.Pids.Length})" : item.DisplayName;
            var nameTb = new TextBlock
            {
                Text = title,
                FontSize = 12,
                FontWeight = item.HasWindow ? FontWeights.Medium : FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            nameTb.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
            nameStack.Children.Add(nameTb);
            if (!string.Equals(item.DisplayName, item.ProcessName, StringComparison.OrdinalIgnoreCase))
            {
                var subTb = new TextBlock
                {
                    Text = $"{item.ProcessName}.exe",
                    FontSize = 9.5,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                };
                subTb.SetResourceReference(TextBlock.ForegroundProperty, "Fg2");
                nameStack.Children.Add(subTb);
            }
            dock.Children.Add(nameStack);

            row.Child = dock;
            SysTaskList.Children.Add(row);
        }
    }

    private static readonly Brush TaskSegActiveBg = new SolidColorBrush(Color.FromArgb(0x32, 0xFF, 0xFF, 0xFF));
    private static readonly Brush TaskSegActiveBorder = new SolidColorBrush(Color.FromArgb(0x42, 0xFF, 0xFF, 0xFF));
    private static readonly Brush TaskSegInactiveFg = new SolidColorBrush(Color.FromRgb(0x9C, 0xA8, 0xBD));

    private void UpdateTaskPillStyle(Button? btn, bool active)
    {
        if (btn == null) return;
        btn.Background = active ? TaskSegActiveBg : Brushes.Transparent;
        btn.BorderBrush = active ? TaskSegActiveBorder : Brushes.Transparent;
        btn.Foreground = active ? Brushes.White : TaskSegInactiveFg;
        btn.FontWeight = active ? FontWeights.SemiBold : FontWeights.Medium;
    }

    private void EndTaskGroup(TaskGroupInfo group)
    {
        int killed = 0, failed = 0;
        int myPid = Environment.ProcessId;
        foreach (int pid in group.Pids)
        {
            if (pid == myPid) continue;
            try
            {
                using var p = Process.GetProcessById(pid);
                p.Kill(entireProcessTree: false);
                killed++;
            }
            catch { failed++; }
        }

        if (killed > 0)
            ShowToast("\uE711", L.F("Đã tắt {0}", group.DisplayName), failed > 0 ? L.F("Đã tắt {0}, còn {1} tiến trình cần quyền Admin", killed, failed) : L.F("Đã đóng {0} tiến trình", killed), ms: 2200);
        else
            ShowToast("\uE783", L.F("Không tắt được {0}", group.DisplayName), L.T("Tiến trình hệ thống hoặc yêu cầu quyền Admin"), ms: 2600);

        _ = RefreshTaskManagerAsync(force: true);
    }

    private static string FormatTaskRam(long bytes)
    {
        double mb = bytes / (1024.0 * 1024.0);
        return mb >= 1024 ? $"{mb / 1024.0:0.00} GB" : $"{mb:0} MB";
    }

    private void SysTaskSearch_TextChanged(object sender, TextChangedEventArgs e) => RenderTaskManagerList();

    private void SysTaskFilterApps_Click(object sender, RoutedEventArgs e)
    {
        _taskAppsOnly = true;
        RenderTaskManagerList();
    }

    private void SysTaskFilterAll_Click(object sender, RoutedEventArgs e)
    {
        _taskAppsOnly = false;
        RenderTaskManagerList();
    }

    private void SysTaskSort_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string sort)
        {
            _taskSortBy = sort;
            RenderTaskManagerList();
        }
    }

    private void SysTaskRefresh_Click(object sender, RoutedEventArgs e) => _ = RefreshTaskManagerAsync(force: true);
}
