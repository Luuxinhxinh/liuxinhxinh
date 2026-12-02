using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace DynamicIsland;

/// <summary>
/// Agent tab:
/// - Antigravity Live: real-time mirror of the active Antigravity conversation (Antigravity-style turn groups, tool steps, and rich markdown).
/// - CLI Agents: interactive chat with locally installed Claude Code / Gemini CLI / Codex CLI.
/// </summary>
public partial class MainWindow
{
    public sealed record AgentCliOption(string Id, string Name, string Hint, string Binary);

    private static readonly AgentCliOption[] AgentClis =
    [
        new("antigravity", "Antigravity Live", "realtime", ""),
        new("claude", "Claude Code", "claude", "claude"),
        new("gemini", "Gemini CLI", "gemini", "gemini"),
        new("codex", "Codex CLI", "codex", "codex"),
    ];

    private static readonly Regex AnsiEscapeRegex = new(@"\x1B\[[0-9;?]*[ -/]*[@-~]", RegexOptions.Compiled);
    private static readonly Regex UserRequestRegex = new(@"<USER_REQUEST>\s*(.*?)\s*</USER_REQUEST>", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex OrderedListRegex = new(@"^(\s*)(\d+\.)\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex UnorderedListRegex = new(@"^(\s*)[-*+]\s+(.*)$", RegexOptions.Compiled);

    // Antigravity visual tokens (frozen once)
    private static readonly Brush AgyPrimaryFg = FreezeBrush(Color.FromRgb(0xF3, 0xF6, 0xFC));
    private static readonly Brush AgyMutedFg = FreezeBrush(Color.FromRgb(0x9C, 0xA8, 0xBD));
    private static readonly Brush AgySubtleFg = FreezeBrush(Color.FromRgb(0x7D, 0x89, 0x9F));
    private static readonly Brush AgyUserBg = FreezeBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF));
    private static readonly Brush AgyUserBorder = FreezeBrush(Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF));
    private static readonly Brush AgyInlineCodeBg = FreezeBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
    private static readonly Brush AgyInlineCodeBorder = FreezeBrush(Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF));
    private static readonly Brush AgyInlineCodeFg = FreezeBrush(Color.FromRgb(0xB4, 0xD1, 0xFF));
    private static readonly Brush AgyCodeBlockBg = FreezeBrush(Color.FromArgb(0x96, 0x06, 0x08, 0x0D));
    private static readonly Brush AgyCodeBlockBorder = FreezeBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
    private static readonly Brush AgyCodeBlockFg = FreezeBrush(Color.FromRgb(0xD8, 0xE4, 0xFF));
    private static readonly Brush AgyLinkBg = FreezeBrush(Color.FromArgb(0x24, 0x4B, 0x8B, 0xF4));
    private static readonly Brush AgyLinkBorder = FreezeBrush(Color.FromArgb(0x40, 0x6D, 0x9B, 0xFF));
    private static readonly Brush AgyLinkFg = FreezeBrush(Color.FromRgb(0x92, 0xBC, 0xFF));
    private static readonly Brush AgyThreadLine = FreezeBrush(Color.FromArgb(0x32, 0xFF, 0xFF, 0xFF));
    private static readonly Brush AgyRuleBg = FreezeBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
    private static readonly Brush AgyQuoteBorder = FreezeBrush(Color.FromArgb(0x88, 0x6D, 0x9B, 0xFF));
    private static readonly Brush AgyQuoteFg = FreezeBrush(Color.FromRgb(0xCB, 0xD6, 0xE8));
    private static readonly Brush AgySelectionBg = FreezeBrush(Color.FromArgb(0x55, 0x4B, 0x8B, 0xF4));
    private static readonly FontFamily AgyMonoFont = new("Cascadia Mono, Consolas");

    private static SolidColorBrush FreezeBrush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private sealed class AgyTurnGroup
    {
        public required StackPanel Root { get; init; }
        public required TextBlock HeaderText { get; init; }
        public required TextBlock Chevron { get; init; }
        public required Border BodyWrap { get; init; }
        public required StackPanel Body { get; init; }
        public DateTime? StartTime { get; set; }
        public int ThoughtCount { get; set; }
        public int ToolCount { get; set; }
        public string? LiveFocus { get; set; }
        public bool IsFinalized { get; set; }
    }

    private bool _agentInitialized;
    private bool _agentCliLoading;
    private bool _agentHasTurn;
    private Process? _agentProcess;
    private CancellationTokenSource? _agentCts;

    // Antigravity Live watcher state
    private readonly DispatcherTimer _agyTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private string? _agyTranscriptPath;
    private long _agyByteOffset;
    private int _agyLastStepIndex = -1;
    private int _agyScanCounter;
    private AgyTurnGroup? _agyCurrentTurn;
    private DateTime? _agyTurnStartTime;
    private string _agyLastReplyMarkdown = "";

    private AgentCliOption SelectedAgentCli =>
        (AgentCliBox.SelectedItem as AgentCliOption)
        ?? AgentClis.FirstOrDefault(a => a.Id == _settings.AgentCli)
        ?? AgentClis[0];

    private bool IsAntigravityLive => SelectedAgentCli.Id == "antigravity";

    private string AgentWorkingDir =>
        !string.IsNullOrWhiteSpace(_settings.AgentCwd) && Directory.Exists(_settings.AgentCwd)
            ? _settings.AgentCwd
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private void InitAgentTab()
    {
        if (!_agentInitialized)
        {
            _agentInitialized = true;
            _agyTimer.Tick += (_, _) => PollAntigravityTranscript();

            _agentCliLoading = true;
            AgentCliBox.Items.Clear();
            foreach (var opt in AgentClis) AgentCliBox.Items.Add(opt);
            AgentCliBox.SelectedItem = AgentClis.FirstOrDefault(a => a.Id == _settings.AgentCli) ?? AgentClis[0];
            _agentCliLoading = false;

            UpdateAgentCwdButton();
            ApplyAgentModeUi(resetMessages: true);
        }
        else if (IsAntigravityLive)
        {
            _agyTimer.Start();
            PollAntigravityTranscript(forceScan: true);
        }

        if (!IsAntigravityLive)
            Dispatcher.BeginInvoke(() => AgentInput.Focus(), DispatcherPriority.Input);
    }

    private void ResetAntigravityTranscriptView()
    {
        _agyTranscriptPath = null;
        _agyByteOffset = 0;
        _agyLastStepIndex = -1;
        _agyCurrentTurn = null;
        _agyTurnStartTime = null;
        _agyLastReplyMarkdown = "";
        AgentMessages.Children.Clear();
        AgentCopyLastButton.Visibility = Visibility.Collapsed;
    }

    private void ApplyAgentModeUi(bool resetMessages)
    {
        if (IsAntigravityLive)
        {
            StopAgentProcess();
            AgentCwdButton.Visibility = Visibility.Collapsed;
            AgentLiveBadge.Visibility = Visibility.Visible;
            AgentInputRow.Visibility = Visibility.Collapsed;
            AgentLiveBar.Visibility = Visibility.Visible;
            AgentStopButton.Visibility = Visibility.Collapsed;
            AgentResetButton.ToolTip = L.T("Tải lại phiên Antigravity mới nhất");

            if (resetMessages)
                ResetAntigravityTranscriptView();

            _agyTimer.Start();
            PollAntigravityTranscript(forceScan: true);
        }
        else
        {
            _agyTimer.Stop();
            AgentCwdButton.Visibility = Visibility.Visible;
            AgentLiveBadge.Visibility = Visibility.Collapsed;
            AgentInputRow.Visibility = Visibility.Visible;
            AgentLiveBar.Visibility = Visibility.Collapsed;
            AgentStatusText.Visibility = Visibility.Collapsed;
            AgentResetButton.ToolTip = L.T("Phiên chat mới");

            if (resetMessages)
            {
                _agentHasTurn = false;
                _agyCurrentTurn = null;
                _agyLastReplyMarkdown = "";
                AgentCopyLastButton.Visibility = Visibility.Collapsed;
                AgentMessages.Children.Clear();
                AddAgentSystemNote(L.F("Sẵn sàng chat với {0}. Nhập lệnh bên dưới (Enter để gửi, Shift+Enter để xuống dòng).", SelectedAgentCli.Name));
            }
        }
    }

    private void UpdateAgentCwdButton()
    {
        var dir = AgentWorkingDir.TrimEnd('\\', '/');
        var name = Path.GetFileName(dir);
        if (string.IsNullOrEmpty(name)) name = dir;
        if (name.Length > 18) name = name[..17] + "…";
        AgentCwdLabel.Text = name;
        AgentCwdButton.ToolTip = L.F("Thư mục làm việc: {0}", AgentWorkingDir);
    }

    private void AgentCli_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_agentCliLoading || AgentCliBox.SelectedItem is not AgentCliOption opt) return;
        _settings.AgentCli = opt.Id;
        _settings.Save();
        ApplyAgentModeUi(resetMessages: true);
    }

    private void AgentCwd_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = L.T("Chọn thư mục làm việc cho CLI Agent"),
            InitialDirectory = AgentWorkingDir,
        };
        if (ShowModalDialog(() => dlg.ShowDialog(this) == true) && !string.IsNullOrWhiteSpace(dlg.FolderName))
        {
            _settings.AgentCwd = dlg.FolderName;
            _settings.Save();
            _agentHasTurn = false;
            UpdateAgentCwdButton();
            AddAgentSystemNote(L.F("Thư mục làm việc: {0}", dlg.FolderName));
        }
    }

    private void AgentReset_Click(object sender, RoutedEventArgs e)
    {
        if (IsAntigravityLive)
        {
            ResetAntigravityTranscriptView();
            PollAntigravityTranscript(forceScan: true);
            return;
        }

        StopAgentProcess();
        _agentHasTurn = false;
        _agyLastReplyMarkdown = "";
        AgentCopyLastButton.Visibility = Visibility.Collapsed;
        AgentMessages.Children.Clear();
        AddAgentSystemNote(L.F("Phiên mới với {0} tại {1}", SelectedAgentCli.Name, AgentWorkingDir));
    }

    private void AgentCopyLast_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_agyLastReplyMarkdown)) return;
        try
        {
            Clipboard.SetText(_agyLastReplyMarkdown);
            AgentStatusText.Text = L.T("Đã copy câu trả lời");
            AgentStatusText.Visibility = Visibility.Visible;
        }
        catch { }
    }

    private void AgentStop_Click(object sender, RoutedEventArgs e)
    {
        StopAgentProcess();
        SetAgentBusy(false);
        AddAgentSystemNote(L.T("Đã dừng lệnh."));
    }

    private void AgentInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            e.Handled = true;
            _ = SendAgentPromptAsync();
        }
    }

    private void AgentSend_Click(object sender, RoutedEventArgs e) => _ = SendAgentPromptAsync();

    // ================================================================ Antigravity Live (real-time transcript mirror)

    private void AgyQuotaBar_Click(object sender, MouseButtonEventArgs e)
    {
        TabAgent.IsChecked = true;
        Expand();
    }

    private DateTime _lastQuotaRefresh = DateTime.MinValue;

    private void RefreshAntigravityQuotaBar(bool force = false)
    {
        if (!force && (DateTime.UtcNow - _lastQuotaRefresh) < TimeSpan.FromSeconds(8)) return;
        _lastQuotaRefresh = DateTime.UtcNow;

        _ = Task.Run(() =>
        {
            var (model, ctxTokens, todayTokens, todayTurns, lastTime) = ReadAntigravityUsageSummary();
            Dispatcher.BeginInvoke(() =>
            {
                if (string.IsNullOrEmpty(model))
                {
                    AgyQuotaModel.Text = L.T("Chưa có phiên hoạt động hôm nay");
                    AgyQuotaPct.Text = "—";
                    AgyQuotaArc.Data = null;
                    AgyQuotaTokens.Text = "0 tok";
                    AgyQuotaTime.Text = L.T("0 lượt");
                    AgentLiveModelText.Text = "Realtime";
                    return;
                }

                // Accurate current conversation context usage (out of 1M context window)
                double frac = Math.Clamp(ctxTokens / 1_000_000.0, 0, 1);
                int usedPct = Math.Clamp((int)Math.Round(frac * 100.0), 0, 100);
                AgyQuotaModel.Text = model;
                AgyQuotaPct.Text = $"{usedPct}%";
                AgyQuotaArc.Data = frac > 0.005 ? RingGeometry(30, 2.5, Math.Max(0.03, frac)) : null;
                AgyQuotaArc.Stroke = new SolidColorBrush(usedPct < 65
                    ? Color.FromRgb(0x6D, 0x9B, 0xFF)
                    : usedPct < 85 ? Color.FromRgb(0xFF, 0xD6, 0x0A) : Color.FromRgb(0xFF, 0x45, 0x3A));
                AgyQuotaTokens.Text = FormatTokens(ctxTokens);
                AgyQuotaTime.Text = L.F("{0} lượt · {1}", todayTurns, lastTime.ToLocalTime().ToString("HH:mm"));
                AgentLiveModelText.Text = $"{model} · {usedPct}%";
            });
        });
    }

    private static (string Model, long CtxTokens, long TodayTokens, int TodayTurns, DateTime LastTime) ReadAntigravityUsageSummary()
    {
        var brainRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".gemini", "antigravity", "brain");
        if (!Directory.Exists(brainRoot)) return ("", 0, 0, 0, DateTime.MinValue);

        string latestModel = "";
        long latestCtx = 0;
        long todayTokens = 0;
        int todayTurns = 0;
        DateTime latestTime = DateTime.MinValue;
        var todayLocal = DateTime.Now.Date;

        try
        {
            foreach (var convDir in Directory.EnumerateDirectories(brainRoot))
            {
                var path = Path.Combine(convDir, ".system_generated", "logs", "transcript.jsonl");
                if (!File.Exists(path)) continue;
                if (File.GetLastWriteTime(path).Date < todayLocal.AddDays(-1)) continue;

                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var sr = new StreamReader(fs, Encoding.UTF8);
                string? line;
                while ((line = sr.ReadLine()) != null)
                {
                    if (!line.Contains("\"PLANNER_RESPONSE\"")) continue;
                    try
                    {
                        using var doc = JsonDocument.Parse(line);
                        var r = doc.RootElement;
                        DateTime ts = r.TryGetProperty("created_at", out var ca) && DateTime.TryParse(ca.GetString(), out var parsed)
                            ? parsed.ToUniversalTime() : File.GetLastWriteTimeUtc(path);

                        long inp = r.TryGetProperty("input_tokens", out var pIn) && pIn.TryGetInt64(out var vi) ? vi : 0;
                        long cache = r.TryGetProperty("cache_read_tokens", out var pCa) && pCa.TryGetInt64(out var vc) ? vc : 0;
                        long outp = r.TryGetProperty("output_tokens", out var pOut) && pOut.TryGetInt64(out var vo) ? vo : 0;

                        if (ts.ToLocalTime().Date == todayLocal)
                        {
                            todayTokens += inp + outp;
                            todayTurns++;
                        }

                        if (ts >= latestTime)
                        {
                            latestTime = ts;
                            if (r.TryGetProperty("model", out var pMod))
                                latestModel = PrettifyModelName(pMod.GetString() ?? "");
                            if (inp + cache > 0) latestCtx = inp + cache;
                        }
                    }
                    catch { }
                }
            }
        }
        catch { }

        return (latestModel, latestCtx, todayTokens, todayTurns, latestTime);
    }

    private static string PrettifyModelName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "Antigravity";
        var parts = raw.Split(['-', '_'], StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', parts.Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
    }

    private static string FormatTokens(long n) =>
        n >= 1_000_000 ? $"{n / 1_000_000.0:0.0}M tok"
        : n >= 1_000 ? $"{n / 1_000.0:0.0}K tok"
        : $"{n} tok";

    private static string? FindLatestAntigravityTranscript()
    {
        var brainRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".gemini", "antigravity", "brain");
        if (!Directory.Exists(brainRoot)) return null;

        string? bestPath = null;
        DateTime bestTime = DateTime.MinValue;

        try
        {
            foreach (var convDir in Directory.EnumerateDirectories(brainRoot))
            {
                var full = Path.Combine(convDir, ".system_generated", "logs", "transcript_full.jsonl");
                var path = File.Exists(full) ? full : Path.Combine(convDir, ".system_generated", "logs", "transcript.jsonl");
                if (!File.Exists(path)) continue;
                var wt = File.GetLastWriteTimeUtc(path);
                if (wt > bestTime)
                {
                    bestTime = wt;
                    bestPath = path;
                }
            }
        }
        catch { }

        return bestPath;
    }

    private void PollAntigravityTranscript(bool forceScan = false)
    {
        if (!IsAntigravityLive)
        {
            _agyTimer.Stop();
            return;
        }

        // Only poll actively while the Agent tab is open (saves CPU when folded)
        if (!forceScan && (_mode != Mode.Expanded || TabAgent.IsChecked != true))
            return;

        _agyScanCounter++;
        if (forceScan || _agyTranscriptPath == null || _agyScanCounter % 4 == 0)
        {
            var latest = FindLatestAntigravityTranscript();
            if (latest == null)
            {
                if (AgentMessages.Children.Count == 0)
                    AddAgentSystemNote(L.T("Chưa tìm thấy phiên chat Antigravity nào trong ~/.gemini/antigravity/brain."));
                AgentLiveInfo.Text = L.T("Chưa có phiên Antigravity");
                return;
            }

            if (!string.Equals(latest, _agyTranscriptPath, StringComparison.OrdinalIgnoreCase))
            {
                ResetAntigravityTranscriptView();
                _agyTranscriptPath = latest;
                LoadAntigravityInitialTail(latest);
                return;
            }
        }

        if (_agyTranscriptPath == null || !File.Exists(_agyTranscriptPath)) return;

        try
        {
            var fi = new FileInfo(_agyTranscriptPath);
            if (fi.Length == _agyByteOffset) return;
            if (fi.Length < _agyByteOffset)
            {
                ResetAntigravityTranscriptView();
                var samePath = FindLatestAntigravityTranscript() ?? _agyTranscriptPath;
                _agyTranscriptPath = samePath;
                LoadAntigravityInitialTail(samePath);
                return;
            }

            using var fs = new FileStream(_agyTranscriptPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            fs.Seek(_agyByteOffset, SeekOrigin.Begin);
            using var sr = new StreamReader(fs, Encoding.UTF8);

            bool added = false;
            string? line;
            while ((line = sr.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                if (RenderAntigravityStep(line, isLive: true)) added = true;
            }
            _agyByteOffset = fs.Position;

            if (added)
            {
                TrimAgentMessages();
                AgentScroll.ScrollToEnd();
            }
        }
        catch { }
    }

    private void LoadAntigravityInitialTail(string path)
    {
        try
        {
            var convId = Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(path)))) ?? "";
            var shortId = convId.Length > 8 ? convId[..8] : convId;
            AgentLiveInfo.Text = L.F("Live · phiên {0}", shortId);

            var lines = new List<string>();
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var sr = new StreamReader(fs, Encoding.UTF8))
            {
                string? line;
                while ((line = sr.ReadLine()) != null)
                {
                    if (!string.IsNullOrWhiteSpace(line)) lines.Add(line);
                }
                _agyByteOffset = fs.Position;
            }

            int start = Math.Max(0, lines.Count - 50);
            for (int i = start; i < lines.Count; i++)
                RenderAntigravityStep(lines[i]);

            AgentScroll.ScrollToEnd();
        }
        catch (Exception ex)
        {
            AddAgentSystemNote(L.T("Không đọc được transcript Antigravity: ") + ex.Message);
        }
    }

    private bool RenderAntigravityStep(string jsonLine, bool isLive = false)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonLine);
            var root = doc.RootElement;

            int stepIndex = root.TryGetProperty("step_index", out var si) && si.TryGetInt32(out var s) ? s : -1;
            if (stepIndex >= 0 && stepIndex <= _agyLastStepIndex) return false;
            if (stepIndex >= 0) _agyLastStepIndex = stepIndex;

            var type = root.TryGetProperty("type", out var tp) ? tp.GetString() ?? "" : "";
            var source = root.TryGetProperty("source", out var src) ? src.GetString() ?? "" : "";
            DateTime? stepTime = root.TryGetProperty("created_at", out var ca) && DateTime.TryParse(ca.GetString(), out var parsedTs)
                ? parsedTs.ToUniversalTime()
                : null;

            if (type == "USER_INPUT" && source == "USER_EXPLICIT")
            {
                var raw = root.TryGetProperty("content", out var c) ? c.GetString() ?? "" : "";
                var m = UserRequestRegex.Match(raw);
                var userText = m.Success ? m.Groups[1].Value.Trim() : raw.Trim();
                if (string.IsNullOrEmpty(userText)) return false;

                FinalizeTurnGroup(_agyCurrentTurn, stepTime, collapse: true);
                _agyCurrentTurn = null;
                _agyTurnStartTime = stepTime;

                AddUserBubble(userText);
                AgentStatusText.Text = L.T("Đang suy nghĩ…");
                AgentStatusText.Visibility = Visibility.Visible;
                return true;
            }

            if (type == "PLANNER_RESPONSE")
            {
                if (root.TryGetProperty("model", out var modProp))
                {
                    var mName = PrettifyModelName(modProp.GetString() ?? "");
                    if (!string.IsNullOrEmpty(mName) && !AgentLiveModelText.Text.StartsWith(mName, StringComparison.Ordinal))
                        AgentLiveModelText.Text = mName;
                }

                bool rendered = false;
                string? thinking = root.TryGetProperty("thinking", out var th) ? th.GetString()?.Trim() : null;
                var tools = ParseToolCalls(root);
                string? content = root.TryGetProperty("content", out var ct) ? ct.GetString()?.Trim() : null;

                if (!string.IsNullOrEmpty(thinking) || tools.Count > 0)
                {
                    var turn = EnsureTurnGroup(stepTime);

                    if (!string.IsNullOrEmpty(thinking))
                    {
                        AddTurnThought(turn, thinking);
                        rendered = true;
                    }

                    if (tools.Count > 0)
                    {
                        AddTurnTools(turn, tools);
                        rendered = true;
                    }

                    UpdateTurnHeader(turn, stepTime);
                }

                if (!string.IsNullOrEmpty(content))
                {
                    FinalizeTurnGroup(_agyCurrentTurn, stepTime, collapse: true);
                    _agyCurrentTurn = null;
                    _agyTurnStartTime = stepTime;

                    AddAssistantMarkdownReply(content, stepTime);
                    _agyLastReplyMarkdown = content;
                    AgentCopyLastButton.Visibility = Visibility.Visible;
                    AgentStatusText.Visibility = Visibility.Collapsed;

                    if (isLive && _settings.PetEnabled)
                    {
                        PetOrbChar.Cheer();
                        Character.Cheer();
                        MenuBuddy.Cheer();
                    }
                    rendered = true;
                }

                return rendered;
            }
        }
        catch { }

        return false;
    }

    private List<(string Glyph, string Verb, string Target)> ParseToolCalls(JsonElement root)
    {
        var list = new List<(string Glyph, string Verb, string Target)>();
        if (!root.TryGetProperty("tool_calls", out var tcs) || tcs.ValueKind != JsonValueKind.Array)
            return list;

        foreach (var tc in tcs.EnumerateArray())
        {
            var name = tc.TryGetProperty("name", out var nm) ? nm.GetString() ?? "" : "";
            if (string.IsNullOrEmpty(name)) continue;

            tc.TryGetProperty("args", out var args);

            if (name == "update_focus")
            {
                if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("focus", out var fp))
                {
                    var focus = fp.GetString()?.Trim();
                    if (!string.IsNullOrEmpty(focus))
                    {
                        AgentStatusText.Text = focus;
                        AgentStatusText.Visibility = Visibility.Visible;
                        if (_agyCurrentTurn != null) _agyCurrentTurn.LiveFocus = focus;
                    }
                }
                continue;
            }

            if (name == "update_steps")
            {
                if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("steps", out var st) && st.ValueKind == JsonValueKind.Array)
                {
                    foreach (var sItem in st.EnumerateArray())
                    {
                        var stStatus = sItem.TryGetProperty("status", out var ss) ? ss.GetString() : "";
                        var stTitle = sItem.TryGetProperty("title", out var stt) ? stt.GetString() : "";
                        if (stStatus == "in_progress" && !string.IsNullOrEmpty(stTitle))
                        {
                            AgentStatusText.Text = stTitle;
                            AgentStatusText.Visibility = Visibility.Visible;
                            break;
                        }
                    }
                }
                continue;
            }

            string glyph = "\uE90F";
            string verb = PrettifyToolVerb(name);
            string target = "";

            if (args.ValueKind == JsonValueKind.Object)
            {
                if (name == "call_mcp_tool")
                {
                    glyph = "\uE90F";
                    var toolName = args.TryGetProperty("ToolName", out var tn) ? tn.GetString() ?? "" : "";
                    var srv = args.TryGetProperty("ServerName", out var sn) ? sn.GetString() ?? "" : "";
                    verb = string.IsNullOrEmpty(toolName) ? "MCP Tool" : toolName;
                    target = srv;
                }
                else if (name == "read_file" && args.TryGetProperty("Path", out var rp))
                {
                    glyph = "\uE7C3";
                    verb = L.T("Đọc");
                    target = Path.GetFileName(rp.GetString() ?? "");
                    if (args.TryGetProperty("StartLine", out var sl) && sl.TryGetInt32(out var sline))
                        target += $"#L{sline}";
                }
                else if ((name == "edit_file" || name == "write_file") && args.TryGetProperty("Path", out var ep))
                {
                    glyph = name == "write_file" ? "\uE710" : "\uE70F";
                    verb = name == "write_file" ? L.T("Tạo") : L.T("Sửa");
                    target = Path.GetFileName(ep.GetString() ?? "");
                }
                else if (name == "run_command")
                {
                    glyph = "\uE756";
                    verb = L.T("Chạy lệnh");
                    if (args.TryGetProperty("toolSummary", out var ts)) target = ts.GetString() ?? "";
                    else if (args.TryGetProperty("CommandLine", out var cl)) target = cl.GetString() ?? "";
                }
                else if (name == "search_web" && args.TryGetProperty("query", out var sq))
                {
                    glyph = "\uE721";
                    verb = L.T("Tìm web");
                    target = sq.GetString() ?? "";
                }
                else if (name is "invoke_subagent" or "manage_subagents")
                {
                    glyph = "\uE716";
                    verb = "Subagent";
                    if (args.TryGetProperty("Role", out var rl)) target = rl.GetString() ?? "";
                    else if (args.TryGetProperty("Action", out var act)) target = act.GetString() ?? "";
                }
                else
                {
                    if (args.TryGetProperty("toolSummary", out var ts)) target = ts.GetString() ?? "";
                    else if (args.TryGetProperty("Path", out var p)) target = Path.GetFileName(p.GetString() ?? "");
                    else if (args.TryGetProperty("query", out var q)) target = q.GetString() ?? "";
                    else if (args.TryGetProperty("CommandLine", out var cl)) target = cl.GetString() ?? "";
                }
            }

            if (target.Length > 54) target = target[..53] + "…";
            list.Add((glyph, verb, target));
        }

        return list;
    }

    private static string PrettifyToolVerb(string name)
    {
        if (name.StartsWith("mcp_", StringComparison.Ordinal))
        {
            var last = name.Split('_').LastOrDefault();
            if (!string.IsNullOrEmpty(last)) return last;
        }
        return name.Replace('_', ' ');
    }

    private void TrimAgentMessages()
    {
        while (AgentMessages.Children.Count > 70)
            AgentMessages.Children.RemoveAt(0);
    }

    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);

    private void AgentOpenAntigravity_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var proc = Process.GetProcessesByName("Antigravity")
                .FirstOrDefault(p => p.MainWindowHandle != IntPtr.Zero);
            if (proc != null)
            {
                ShowWindow(proc.MainWindowHandle, 9); // SW_RESTORE
                SetForegroundWindow(proc.MainWindowHandle);
            }
            else
            {
                Process.Start(new ProcessStartInfo("antigravity.cmd") { UseShellExecute = true });
            }
        }
        catch { }
    }

    // ================================================================ CLI Agent runner (Claude / Gemini / Codex)

    private void SetAgentBusy(bool busy, string? status = null)
    {
        AgentSendButton.IsEnabled = !busy;
        AgentStopButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        AgentStatusText.Text = status ?? "";
        AgentStatusText.Visibility = !string.IsNullOrEmpty(status) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void StopAgentProcess()
    {
        _agyTimer.Stop();
        try { _agentCts?.Cancel(); } catch { }
        try
        {
            if (_agentProcess is { HasExited: false })
                _agentProcess.Kill(entireProcessTree: true);
        }
        catch { }
        _agentProcess?.Dispose();
        _agentProcess = null;
        _agentCts?.Dispose();
        _agentCts = null;
    }

    private async Task SendAgentPromptAsync()
    {
        var prompt = AgentInput.Text.Trim();
        if (string.IsNullOrEmpty(prompt) || _agentProcess != null || IsAntigravityLive) return;

        AgentInput.Clear();
        AddUserBubble(prompt);

        var cli = SelectedAgentCli;
        var (replyHost, streamingBox) = AddStreamingAssistantHost();
        var sb = new StringBuilder();
        var errSb = new StringBuilder();

        SetAgentBusy(true, L.F("{0} đang trả lời…", cli.Name));
        _agentCts = new CancellationTokenSource();
        var ct = _agentCts.Token;

        try
        {
            var psi = BuildAgentProcessStartInfo(cli, _agentHasTurn, AgentWorkingDir);
            var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            _agentProcess = proc;

            void AppendChunk(string? line, bool isError)
            {
                if (line == null) return;
                var clean = AnsiEscapeRegex.Replace(line, "");
                if (isError)
                {
                    lock (errSb) { if (errSb.Length > 0) errSb.AppendLine(); errSb.Append(clean); }
                }
                else
                {
                    lock (sb) { if (sb.Length > 0) sb.AppendLine(); sb.Append(clean); }
                    var text = sb.ToString();
                    Dispatcher.BeginInvoke(() =>
                    {
                        streamingBox.Text = text;
                        AgentScroll.ScrollToEnd();
                    });
                }
            }

            proc.OutputDataReceived += (_, a) => AppendChunk(a.Data, isError: false);
            proc.ErrorDataReceived += (_, a) => AppendChunk(a.Data, isError: true);

            proc.Start();
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            await proc.StandardInput.WriteAsync(prompt);
            await proc.StandardInput.FlushAsync();
            proc.StandardInput.Close();

            await proc.WaitForExitAsync(ct);

            var finalOut = sb.ToString().Trim();
            var finalErr = errSb.ToString().Trim();

            if (!string.IsNullOrEmpty(finalOut))
            {
                FinalizeAssistantHostWithMarkdown(replyHost, finalOut);
                _agyLastReplyMarkdown = finalOut;
                AgentCopyLastButton.Visibility = Visibility.Visible;
                _agentHasTurn = true;
            }
            else if (!string.IsNullOrEmpty(finalErr))
            {
                streamingBox.Text = finalErr;
            }
            else if (proc.ExitCode != 0)
            {
                streamingBox.Text = L.F("CLI thoát với mã lỗi {0}. Kiểm tra xem `{1}` đã cài đặt và đăng nhập chưa.", proc.ExitCode, cli.Binary);
            }
            else
            {
                streamingBox.Text = L.T("(Không có nội dung trả về)");
            }
        }
        catch (OperationCanceledException)
        {
            if (sb.Length == 0) streamingBox.Text = L.T("(Đã hủy)");
        }
        catch (Exception ex)
        {
            streamingBox.Text = L.F("Không chạy được `{0}`: {1}", cli.Binary, ex.Message);
        }
        finally
        {
            StopAgentProcess();
            SetAgentBusy(false);
            AgentScroll.ScrollToEnd();
        }
    }

    private static ProcessStartInfo BuildAgentProcessStartInfo(AgentCliOption cli, bool continueSession, string cwd)
    {
        var cmdArgs = cli.Id switch
        {
            "claude" => continueSession
                ? "claude -p --continue --output-format text"
                : "claude -p --output-format text",
            "gemini" => "gemini",
            "codex" => "codex exec -",
            _ => cli.Binary,
        };

        var psi = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/d /s /c \"{cmdArgs}\"",
            WorkingDirectory = cwd,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        psi.Environment["NO_COLOR"] = "1";
        return psi;
    }

    // ================================================================ Antigravity-style Turn & Markdown UI

    private void AddUserBubble(string text)
    {
        var tb = new TextBox
        {
            Text = text,
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Foreground = AgyPrimaryFg,
            SelectionBrush = AgySelectionBg,
            FontSize = 12.5,
            Padding = new Thickness(0),
            IsTabStop = false,
        };

        var border = new Border
        {
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(13, 8, 13, 8),
            Margin = new Thickness(88, 6, 0, 8),
            HorizontalAlignment = HorizontalAlignment.Right,
            MaxWidth = 500,
            Background = AgyUserBg,
            BorderBrush = AgyUserBorder,
            BorderThickness = new Thickness(1),
            Child = tb,
        };

        AgentMessages.Children.Add(border);
        AgentScroll.ScrollToEnd();
    }

    private AgyTurnGroup EnsureTurnGroup(DateTime? stepTime)
    {
        if (_agyCurrentTurn != null) return _agyCurrentTurn;

        var iconFont = (FontFamily)FindResource("IconFont");
        var root = new StackPanel { Margin = new Thickness(2, 2, 12, 4) };

        var headerBtn = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Cursor = Cursors.Hand,
            Background = Brushes.Transparent,
            Margin = new Thickness(0, 2, 0, 2),
        };
        var headerText = new TextBlock
        {
            Text = L.T("Đang xử lý…"),
            FontSize = 11.5,
            FontWeight = FontWeights.Medium,
            Foreground = AgyMutedFg,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var chevron = new TextBlock
        {
            Text = "\uE76C",
            FontFamily = iconFont,
            FontSize = 9,
            Foreground = AgySubtleFg,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 1, 0, 0),
        };
        headerBtn.Children.Add(headerText);
        headerBtn.Children.Add(chevron);

        var body = new StackPanel();
        var bodyWrap = new Border
        {
            BorderThickness = new Thickness(1.5, 0, 0, 0),
            BorderBrush = AgyThreadLine,
            Padding = new Thickness(10, 2, 0, 2),
            Margin = new Thickness(3, 4, 0, 4),
            Visibility = Visibility.Collapsed,
            Child = body,
        };

        headerBtn.MouseLeftButtonUp += (_, e) =>
        {
            bool open = bodyWrap.Visibility != Visibility.Visible;
            bodyWrap.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            chevron.Text = open ? "\uE70D" : "\uE76C";
            e.Handled = true;
        };

        root.Children.Add(headerBtn);
        root.Children.Add(bodyWrap);
        AgentMessages.Children.Add(root);

        _agyCurrentTurn = new AgyTurnGroup
        {
            Root = root,
            HeaderText = headerText,
            Chevron = chevron,
            BodyWrap = bodyWrap,
            Body = body,
            StartTime = _agyTurnStartTime ?? stepTime,
        };
        return _agyCurrentTurn;
    }

    private static void AddTurnThought(AgyTurnGroup turn, string thinking)
    {
        turn.ThoughtCount++;
        var clipped = thinking.Length > 1800 ? thinking[..1800].TrimEnd() + "…" : thinking;
        var tb = new TextBlock
        {
            Text = clipped,
            FontSize = 11.5,
            Foreground = AgyMutedFg,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 4),
        };
        turn.Body.Children.Add(tb);
    }

    private void AddTurnTools(AgyTurnGroup turn, List<(string Glyph, string Verb, string Target)> tools)
    {
        var iconFont = (FontFamily)FindResource("IconFont");
        foreach (var (glyph, verb, target) in tools)
        {
            turn.ToolCount++;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
            row.Children.Add(new TextBlock
            {
                Text = glyph,
                FontFamily = iconFont,
                FontSize = 10.5,
                Foreground = AgyLinkFg,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 7, 0),
            });
            row.Children.Add(new TextBlock
            {
                Text = verb,
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                Foreground = AgyPrimaryFg,
                VerticalAlignment = VerticalAlignment.Center,
            });
            if (!string.IsNullOrEmpty(target))
            {
                var badge = new Border
                {
                    CornerRadius = new CornerRadius(5),
                    Background = AgyInlineCodeBg,
                    BorderBrush = AgyInlineCodeBorder,
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(6, 1, 6, 1),
                    Margin = new Thickness(7, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = target,
                        FontFamily = AgyMonoFont,
                        FontSize = 10.5,
                        Foreground = AgyInlineCodeFg,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        MaxWidth = 360,
                    },
                };
                row.Children.Add(badge);
            }
            turn.Body.Children.Add(row);
        }
    }

    private static void UpdateTurnHeader(AgyTurnGroup turn, DateTime? currentTime)
    {
        if (turn.IsFinalized) return;
        var label = FormatWorkDuration(turn.StartTime, currentTime, turn.ToolCount, finished: false);
        if (!string.IsNullOrEmpty(turn.LiveFocus))
            label += $" · {turn.LiveFocus}";
        turn.HeaderText.Text = label;
    }

    private static void FinalizeTurnGroup(AgyTurnGroup? turn, DateTime? endTime, bool collapse)
    {
        if (turn == null || turn.IsFinalized) return;
        turn.IsFinalized = true;
        turn.HeaderText.Text = FormatWorkDuration(turn.StartTime, endTime, turn.ToolCount, finished: true);
        if (collapse)
        {
            turn.BodyWrap.Visibility = Visibility.Collapsed;
            turn.Chevron.Text = "\uE76C";
        }
    }

    private static string FormatWorkDuration(DateTime? start, DateTime? end, int toolCount, bool finished)
    {
        if (start is DateTime s && end is DateTime e && e > s)
        {
            var secs = Math.Max(1, (int)Math.Round((e - s).TotalSeconds));
            string dur = secs >= 60
                ? (secs % 60 == 0 ? $"{secs / 60}m" : $"{secs / 60}m {secs % 60}s")
                : $"{secs}s";
            string baseText = finished ? $"Worked for {dur}" : $"Working · {dur}";
            return toolCount > 0 ? $"{baseText} · {toolCount} tool" : baseText;
        }
        return finished
            ? (toolCount > 0 ? $"Worked · {toolCount} tools" : "Thought")
            : L.T("Đang xử lý…");
    }

    private void AddAssistantMarkdownReply(string markdown, DateTime? time)
    {
        var wrap = new StackPanel { Margin = new Thickness(2, 2, 12, 10) };
        RenderMarkdownInto(wrap, markdown);

        // Subtle Antigravity-style action footer (copy + timestamp)
        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 4, 0, 0),
            Opacity = 0.72,
        };
        var iconFont = (FontFamily)FindResource("IconFont");
        var copyLabel = new TextBlock
        {
            Text = "\uE8C8",
            FontFamily = iconFont,
            FontSize = 10.5,
            Foreground = AgySubtleFg,
            Cursor = Cursors.Hand,
            ToolTip = L.T("Copy nội dung"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        };
        copyLabel.MouseLeftButtonUp += (_, e) =>
        {
            try
            {
                Clipboard.SetText(markdown);
                copyLabel.Text = "\uE73E";
                copyLabel.Foreground = AgyLinkFg;
            }
            catch { }
            e.Handled = true;
        };
        footer.Children.Add(copyLabel);

        if (time is DateTime ts)
        {
            footer.Children.Add(new TextBlock
            {
                Text = ts.ToLocalTime().ToString("HH:mm"),
                FontSize = 10.5,
                Foreground = AgySubtleFg,
                VerticalAlignment = VerticalAlignment.Center,
            });
        }
        wrap.Children.Add(footer);

        AgentMessages.Children.Add(wrap);
        AgentScroll.ScrollToEnd();
    }

    private (StackPanel Host, TextBox StreamBox) AddStreamingAssistantHost()
    {
        var host = new StackPanel { Margin = new Thickness(2, 2, 12, 10) };
        var box = new TextBox
        {
            Text = "…",
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Foreground = AgyPrimaryFg,
            FontSize = 12.5,
            Padding = new Thickness(0),
            IsTabStop = false,
        };
        host.Children.Add(box);
        AgentMessages.Children.Add(host);
        AgentScroll.ScrollToEnd();
        return (host, box);
    }

    private void FinalizeAssistantHostWithMarkdown(StackPanel host, string markdown)
    {
        host.Children.Clear();
        RenderMarkdownInto(host, markdown);
        AgentScroll.ScrollToEnd();
    }

    private void RenderMarkdownInto(StackPanel host, string markdown)
    {
        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        var para = new StringBuilder();
        var code = new StringBuilder();
        bool inCode = false;
        string codeLang = "";

        void FlushParagraph()
        {
            if (para.Length == 0) return;
            var text = para.ToString().Trim();
            para.Clear();
            if (text.Length == 0) return;
            host.Children.Add(CreateMarkdownParagraph(text, 12.5, FontWeights.Normal, AgyPrimaryFg, new Thickness(0, 2, 0, 5)));
        }

        void FlushCode()
        {
            var body = code.ToString().TrimEnd('\n');
            code.Clear();
            host.Children.Add(CreateCodeBlockCard(body, codeLang));
            codeLang = "";
        }

        foreach (var rawLine in lines)
        {
            var line = rawLine;
            var trimmed = line.Trim();

            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                if (!inCode)
                {
                    FlushParagraph();
                    inCode = true;
                    codeLang = trimmed[3..].Trim();
                }
                else
                {
                    inCode = false;
                    FlushCode();
                }
                continue;
            }

            if (inCode)
            {
                if (code.Length > 0) code.Append('\n');
                code.Append(line);
                continue;
            }

            if (trimmed.Length == 0)
            {
                FlushParagraph();
                continue;
            }

            if (trimmed is "---" or "***" or "___")
            {
                FlushParagraph();
                host.Children.Add(new Border
                {
                    Height = 1,
                    Background = AgyRuleBg,
                    Margin = new Thickness(0, 6, 0, 6),
                });
                continue;
            }

            if (trimmed.StartsWith("### ", StringComparison.Ordinal))
            {
                FlushParagraph();
                host.Children.Add(CreateMarkdownParagraph(trimmed[4..], 13.5, FontWeights.SemiBold, AgyPrimaryFg, new Thickness(0, 8, 0, 3)));
                continue;
            }
            if (trimmed.StartsWith("## ", StringComparison.Ordinal))
            {
                FlushParagraph();
                host.Children.Add(CreateMarkdownParagraph(trimmed[3..], 14.5, FontWeights.SemiBold, AgyPrimaryFg, new Thickness(0, 9, 0, 4)));
                continue;
            }
            if (trimmed.StartsWith("# ", StringComparison.Ordinal))
            {
                FlushParagraph();
                host.Children.Add(CreateMarkdownParagraph(trimmed[2..], 15.5, FontWeights.SemiBold, AgyPrimaryFg, new Thickness(0, 10, 0, 4)));
                continue;
            }

            if (trimmed.StartsWith("> ", StringComparison.Ordinal))
            {
                FlushParagraph();
                host.Children.Add(new Border
                {
                    BorderThickness = new Thickness(2.5, 0, 0, 0),
                    BorderBrush = AgyQuoteBorder,
                    Padding = new Thickness(10, 2, 0, 2),
                    Margin = new Thickness(0, 3, 0, 5),
                    Child = CreateMarkdownParagraph(trimmed[2..], 12.2, FontWeights.Normal, AgyQuoteFg, new Thickness(0)),
                });
                continue;
            }

            var bulletMatch = UnorderedListRegex.Match(line);
            if (bulletMatch.Success)
            {
                FlushParagraph();
                int indent = Math.Min(3, bulletMatch.Groups[1].Value.Length / 2);
                host.Children.Add(CreateListRow("•", bulletMatch.Groups[2].Value, indent));
                continue;
            }

            var ordMatch = OrderedListRegex.Match(line);
            if (ordMatch.Success)
            {
                FlushParagraph();
                int indent = Math.Min(3, ordMatch.Groups[1].Value.Length / 2);
                host.Children.Add(CreateListRow(ordMatch.Groups[2].Value, ordMatch.Groups[3].Value, indent));
                continue;
            }

            if (para.Length > 0) para.Append(' ');
            para.Append(trimmed);
        }

        if (inCode) FlushCode();
        FlushParagraph();
    }

    private UIElement CreateListRow(string marker, string bodyText, int indentLevel)
    {
        var g = new Grid { Margin = new Thickness(4 + indentLevel * 14, 1.5, 0, 2.5) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        g.Children.Add(new TextBlock
        {
            Text = marker,
            FontSize = 12,
            Foreground = AgyMutedFg,
            Margin = new Thickness(0, 1, 0, 0),
        });

        var content = CreateMarkdownParagraph(bodyText, 12.5, FontWeights.Normal, AgyPrimaryFg, new Thickness(0));
        Grid.SetColumn(content, 1);
        g.Children.Add(content);
        return g;
    }

    private TextBlock CreateMarkdownParagraph(string text, double fontSize, FontWeight weight, Brush fg, Thickness margin)
    {
        var tb = new TextBlock
        {
            FontSize = fontSize,
            FontWeight = weight,
            Foreground = fg,
            LineHeight = Math.Round(fontSize * 1.55),
            TextWrapping = TextWrapping.Wrap,
            Margin = margin,
        };
        AppendMarkdownInlines(tb.Inlines, text, fg, fontSize);
        return tb;
    }

    private Border CreateCodeBlockCard(string code, string lang)
    {
        var stack = new StackPanel();
        var topBar = new DockPanel { Margin = new Thickness(10, 6, 8, 2) };
        var langText = new TextBlock
        {
            Text = string.IsNullOrEmpty(lang) ? "code" : lang,
            FontFamily = AgyMonoFont,
            FontSize = 10.5,
            Foreground = AgySubtleFg,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var copyBtn = new TextBlock
        {
            Text = "Copy",
            FontSize = 10.5,
            Foreground = AgyMutedFg,
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
        };
        copyBtn.MouseLeftButtonUp += (_, e) =>
        {
            try
            {
                Clipboard.SetText(code);
                copyBtn.Text = "Copied";
                copyBtn.Foreground = AgyLinkFg;
            }
            catch { }
            e.Handled = true;
        };
        DockPanel.SetDock(copyBtn, Dock.Right);
        topBar.Children.Add(copyBtn);
        topBar.Children.Add(langText);
        stack.Children.Add(topBar);

        var sv = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = 220,
            Padding = new Thickness(10, 2, 10, 8),
        };
        sv.Content = new TextBox
        {
            Text = code,
            IsReadOnly = true,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Foreground = AgyCodeBlockFg,
            SelectionBrush = AgySelectionBg,
            FontFamily = AgyMonoFont,
            FontSize = 11.5,
            Padding = new Thickness(0),
            IsTabStop = false,
        };
        stack.Children.Add(sv);

        return new Border
        {
            CornerRadius = new CornerRadius(9),
            Background = AgyCodeBlockBg,
            BorderBrush = AgyCodeBlockBorder,
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 4, 0, 6),
            Child = stack,
        };
    }

    private void AppendMarkdownInlines(InlineCollection inlines, string text, Brush baseFg, double fontSize)
    {
        int i = 0;
        var plain = new StringBuilder();

        void FlushPlain()
        {
            if (plain.Length == 0) return;
            inlines.Add(new Run(plain.ToString()) { Foreground = baseFg });
            plain.Clear();
        }

        while (i < text.Length)
        {
            // 1. Inline code `...`
            if (text[i] == '`')
            {
                int end = text.IndexOf('`', i + 1);
                if (end > i + 1)
                {
                    FlushPlain();
                    var codeStr = text[(i + 1)..end];
                    inlines.Add(CreateInlineCodePill(codeStr, Math.Max(10.5, fontSize - 1)));
                    i = end + 1;
                    continue;
                }
            }

            // 2. Markdown link [label](url)
            if (text[i] == '[')
            {
                int closeBracket = text.IndexOf(']', i + 1);
                if (closeBracket > i + 1 && closeBracket + 1 < text.Length && text[closeBracket + 1] == '(')
                {
                    int closeParen = text.IndexOf(')', closeBracket + 2);
                    if (closeParen > closeBracket + 2)
                    {
                        FlushPlain();
                        var label = text[(i + 1)..closeBracket];
                        var url = text[(closeBracket + 2)..closeParen];
                        inlines.Add(CreateInlineLinkChip(label, url));
                        i = closeParen + 1;
                        continue;
                    }
                }
            }

            // 3. Bold **...**
            if (i + 1 < text.Length && text[i] == '*' && text[i + 1] == '*')
            {
                int end = text.IndexOf("**", i + 2, StringComparison.Ordinal);
                if (end > i + 2)
                {
                    FlushPlain();
                    var boldText = text[(i + 2)..end];
                    inlines.Add(new Run(boldText) { FontWeight = FontWeights.SemiBold, Foreground = Brushes.White });
                    i = end + 2;
                    continue;
                }
            }

            // 4. Italic *...* (avoid breaking arithmetic spacing like a * b)
            if (text[i] == '*' && i + 1 < text.Length && !char.IsWhiteSpace(text[i + 1]))
            {
                int end = text.IndexOf('*', i + 1);
                if (end > i + 1 && !char.IsWhiteSpace(text[end - 1]))
                {
                    FlushPlain();
                    inlines.Add(new Run(text[(i + 1)..end]) { FontStyle = FontStyles.Italic, Foreground = baseFg });
                    i = end + 1;
                    continue;
                }
            }

            plain.Append(text[i]);
            i++;
        }

        FlushPlain();
    }

    private static InlineUIContainer CreateInlineCodePill(string code, double fontSize)
    {
        var pill = new Border
        {
            CornerRadius = new CornerRadius(5),
            Background = AgyInlineCodeBg,
            BorderBrush = AgyInlineCodeBorder,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(5, 0.5, 5, 0.5),
            Margin = new Thickness(1.5, 0, 1.5, 0),
            Child = new TextBlock
            {
                Text = code,
                FontFamily = AgyMonoFont,
                FontSize = fontSize,
                Foreground = AgyInlineCodeFg,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        return new InlineUIContainer(pill) { BaselineAlignment = BaselineAlignment.Center };
    }

    private InlineUIContainer CreateInlineLinkChip(string label, string url)
    {
        bool isFile = url.StartsWith("file://", StringComparison.OrdinalIgnoreCase);
        var iconFont = (FontFamily)FindResource("IconFont");

        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        if (isFile)
        {
            sp.Children.Add(new TextBlock
            {
                Text = "\uE8A5",
                FontFamily = iconFont,
                FontSize = 10,
                Foreground = AgyLinkFg,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0),
            });
        }
        sp.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 11.5,
            FontWeight = FontWeights.Medium,
            Foreground = AgyLinkFg,
            VerticalAlignment = VerticalAlignment.Center,
        });

        var chip = new Border
        {
            CornerRadius = new CornerRadius(5),
            Background = AgyLinkBg,
            BorderBrush = AgyLinkBorder,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(5, 0.5, 6, 0.5),
            Margin = new Thickness(1.5, 0, 1.5, 0),
            Cursor = Cursors.Hand,
            ToolTip = url,
            Child = sp,
        };
        chip.MouseLeftButtonUp += (_, e) =>
        {
            OpenAgentLink(url);
            e.Handled = true;
        };
        return new InlineUIContainer(chip) { BaselineAlignment = BaselineAlignment.Center };
    }

    private static void OpenAgentLink(string url)
    {
        try
        {
            if (url.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            {
                var uri = new Uri(url.Split('#')[0]);
                var local = uri.LocalPath;
                if (File.Exists(local))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{local}\"") { UseShellExecute = true });
                    return;
                }
                if (Directory.Exists(local))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"\"{local}\"") { UseShellExecute = true });
                    return;
                }
            }
            if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
        }
        catch { }
    }

    private void AddAgentSystemNote(string text)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontSize = 11.5,
            Foreground = AgyMutedFg,
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(8, 10, 8, 8),
        };
        AgentMessages.Children.Add(tb);
        AgentScroll.ScrollToEnd();
    }
}
