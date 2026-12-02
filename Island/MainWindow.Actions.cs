using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland.Services;
using DynamicIsland.Views;

namespace DynamicIsland;

/// <summary>Home tab: quick actions (screenshots, OCR, QR, colour picker, clean text, recording, command).</summary>
public partial class MainWindow
{
    // colour of each action's icon chip (iOS Control Centre style)
    private static readonly Dictionary<string, (string Top, string Bottom)> ActionColors = new()
    {
        ["capture"] = ("#3A9BFF", "#0A6CE0"),
        ["region"] = ("#3A9BFF", "#0A6CE0"), ["full"] = ("#7B79F7", "#4B49C9"), ["ocr"] = ("#FFB340", "#F08A00"),
        ["qr"] = ("#4AE06F", "#22B348"), ["picker"] = ("#FF5C7F", "#E0264F"), ["cleantext"] = ("#6FDBFF", "#2BA6D6"),
        ["record"] = ("#FF6B61", "#E0352B"),
    };

    private static Brush ChipBrush(string id)
    {
        var (top, bottom) = ActionColors.GetValueOrDefault(id, ("#3A9BFF", "#0A6CE0"));
        var b = new LinearGradientBrush(
            (Color)ColorConverter.ConvertFromString(top), (Color)ColorConverter.ConvertFromString(bottom), 90);
        b.Freeze();
        return b;
    }

    public static readonly (string Id, string Glyph, string Label)[] AllActions =
    [
        ("capture", "\uE722", "Chụp màn hình"),
        ("qr", "\uED14", "Mã QR"),
        ("picker", "\uEF3C", "Lấy màu"),
        ("cleantext", "\uE75C", "Làm sạch chữ"),
        ("record", "\uE714", "Quay màn hình"),
    ];

    private readonly ScreenRecording _recording = new();
    private bool _busy;

    private void InitHome() => BuildHome();

    // All Home actions are compact round buttons in one clean row (Capture opens a submenu for Region / Full / OCR)
    private static readonly HashSet<string> WideActions = [];

    private static Brush TintBrush(string hex, byte alpha = 0x2E)
    {
        var c = (Color)ColorConverter.ConvertFromString(hex);
        var b = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
        b.Freeze();
        return b;
    }

    private static Brush TintText(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    private void BuildHome()
    {
        ActionsGrid.Children.Clear();
        var chosen = AllActions.Where(a => _settings.Actions.Contains(a.Id)).ToList();
        var wide = chosen.Where(a => WideActions.Contains(a.Id)).ToList();
        var round = chosen.Where(a => !WideActions.Contains(a.Id)).ToList();
        double wideWidth = wide.Count == 0 ? 0 : Math.Floor((568 - 8.0 * wide.Count) / wide.Count);
        double roundWidth = round.Count == 0 ? 0 : Math.Floor(Math.Min(113, 566.0 / Math.Max(5, round.Count)));

        foreach (var (id, glyph, label) in wide.Concat(round))
        {
            bool rec = id == "record" && _recording.IsRecording;
            var (top, _) = ActionColors.GetValueOrDefault(id, ("#3A9BFF", "#0A6CE0"));
            var b = new Button
            {
                Style = (Style)FindResource(WideActions.Contains(id) ? "WideAction" : "RoundAction"),
                Tag = rec ? "\uE71A" : glyph,
                Content = rec ? L.T("Стоп") : L.T(label),
                Width = WideActions.Contains(id) ? wideWidth : roundWidth,
            };
            if (WideActions.Contains(id)) b.Background = ChipBrush(id);
            else
            {
                // rich dual-tone gradient squircle with luminous glass rim
                b.Foreground = Brushes.White;
                b.Background = rec ? TintBrush("#FF453A", 0xFF) : ChipBrush(id);
                b.BorderBrush = rec ? TintText("#88FF9E98") : TintText("#52FFFFFF");
            }
            var actionId = id;
            b.Click += (_, _) =>
            {
                if (actionId == "capture") ShowCaptureMenu(b);
                else _ = RunAction(actionId);
            };
            ActionsGrid.Children.Add(b);
        }

        bool actions = _settings.HomeActions && ActionsGrid.Children.Count > 0;
        ActionsGrid.Visibility = actions ? Visibility.Visible : Visibility.Collapsed;
        HomeMusic.Visibility = _settings.HomeMusic ? Visibility.Visible : Visibility.Collapsed;
        HomeWeather.Visibility = _settings.HomeWeather ? Visibility.Visible : Visibility.Collapsed;
        HomeStrips.Visibility = _settings.HomeMusic || _settings.HomeWeather ? Visibility.Visible : Visibility.Collapsed;
        HomeStrips.Margin = new Thickness(4, actions ? 6 : 0, 4, 0);
        HomeApps.Visibility = _settings.HomeApps ? Visibility.Visible : Visibility.Collapsed;

        // weather alone stretches over the whole row
        if (!_settings.HomeMusic)
        {
            Grid.SetColumn(HomeWeather, 0);
            Grid.SetColumnSpan(HomeWeather, 2);
            HomeWeather.Width = double.NaN;
            HomeWeather.Margin = new Thickness(0);
        }
        else
        {
            Grid.SetColumn(HomeWeather, 1);
            Grid.SetColumnSpan(HomeWeather, 1);
            HomeWeather.Width = 176;
            HomeWeather.Margin = new Thickness(8, 0, 0, 0);
        }

        if (!actions && !_settings.HomeMusic && !_settings.HomeWeather)
        {
            // never leave Home empty
            HomeStrips.Visibility = Visibility.Visible;
            HomeMusic.Visibility = Visibility.Visible;
        }
        Remeasure();
    }

    private void ShowCaptureMenu(FrameworkElement anchor)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = anchor,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
        };
        void Add(string label, string action)
        {
            var mi = new MenuItem { Header = label };
            mi.Click += (_, _) => _ = RunAction(action);
            menu.Items.Add(mi);
        }
        Add(L.T("Chụp vùng màn hình"), "region");
        Add(L.T("Chụp toàn màn hình"), "full");
        Add(L.T("Lấy chữ từ màn hình (OCR)"), "ocr");
        menu.IsOpen = true;
    }

    public async Task RunAction(string id)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            switch (id)
            {
                case "region": await RegionScreenshotAsync(); break;
                case "full": await FullScreenshotAsync(); break;
                case "ocr": await OcrFromScreenAsync(); break;
                case "qr": await QrFromScreenAsync(); break;
                case "picker": await PickColorAsync(); break;
                case "cleantext": CleanClipboard(); break;
                case "record": ToggleRecording(); break;
                case "command": RunCommand(); break;
            }
        }
        catch (Exception ex)
        {
            Log.Write($"action {id}: {ex}");
            ShowToast("", L.T("Не получилось"), ex.Message);
        }
        finally { _busy = false; }
    }

    /// <summary>Take a picture of the desktop without the island in it.</summary>
    private async Task<(BitmapSource Image, System.Drawing.Rectangle Bounds)> CaptureWithoutIslandAsync()
    {
        if (_mode != Mode.Compact) SetMode(Mode.Compact);
        Root.BeginAnimation(OpacityProperty, null);
        Root.Opacity = 0;
        await Task.Delay(160);
        try { return CaptureService.CaptureDesktop(); }
        finally { if (!_fullscreenHidden) Root.Opacity = 1; }
    }

    private async Task<BitmapSource?> PickRegionAsync()
    {
        var (desktop, _) = await CaptureWithoutIslandAsync();
        var picked = await RegionPicker.PickRegionAsync(desktop);
        return picked?.Image;
    }

    /// <summary>A full-screen program (a game) is in front: a snapshot must not open windows and take its focus.</summary>
    private bool FullscreenInFront => _hwnd != IntPtr.Zero && Native.IsFullscreenAppActive(_hwnd);

    private async Task RegionScreenshotAsync()
    {
        // in a game the region picker would take the focus: the whole screen is saved instead
        if (FullscreenInFront) { await FullScreenshotAsync(); return; }
        var img = await PickRegionAsync();
        if (img != null) ShotTaken(img);
    }

    private async Task HideForShot()
    {
        if (_mode != Mode.Compact) SetMode(Mode.Compact);
        Root.BeginAnimation(OpacityProperty, null);   // a fade that has ended would hold it visible
        Root.Opacity = 0;
        await Task.Delay(160);
    }

    private async Task FullScreenshotAsync()
    {
        bool game = FullscreenInFront;
        await HideForShot();
        BitmapSource img;
        try { img = CaptureService.CaptureMonitorUnderCursor(); }
        finally { if (!_fullscreenHidden) Root.Opacity = 1; }
        ShotTaken(img, quick: game);
    }

    /// <summary>The editor, or (chosen in Settings, or in a game) saved and copied with only the island's notice.</summary>
    private void ShotTaken(BitmapSource img, bool quick = false)
    {
        if (!quick && !_settings.ScreenshotQuick) { new ScreenshotEditor(img).Show(); return; }
        var path = CaptureService.SavePng(img);
        bool copied = false;
        try { Clipboard.SetImage(img); copied = true; }
        catch (Exception ex) { Log.Write("screenshot to clipboard: " + ex.Message); }   // another program holds the clipboard
        ShowToast("\uE722", copied ? L.T("Снимок сохранён и скопирован") : L.T("Снимок сохранён, но не скопирован: буфер обмена занят"),
            System.IO.Path.GetFileName(path), () => new ScreenshotEditor(img).Show());
        // the user's own choice, as after saving in the editor; never in a game (it would take the game's focus)
        if (_settings.ScreenshotReveal && !quick) CaptureService.Reveal(path);
    }


    private async Task OcrFromScreenAsync()
    {
        var img = await PickRegionAsync();
        if (img == null) return;
        var text = await CaptureService.RecognizeTextAsync(img);
        if (text.Length == 0)
        {
            ShowToast("", L.T("Текст не найден"), L.T("Попробуйте выделить крупнее"));
            return;
        }
        Clipboard.SetText(text);
        ShowToast("", "Текст скопирован", text.Replace(Environment.NewLine, " "), () =>
        {
            var editor = new ScreenshotEditor(img);
            editor.Show();
            _ = editor.RunOcrAsync();
        });
    }

    private async Task QrFromScreenAsync()
    {
        var img = await PickRegionAsync();
        if (img == null) return;
        var text = CaptureService.DecodeQr(img);
        if (text == null)
        {
            ShowToast("", L.T("QR-код не найден"), L.T("Выделите код целиком"));
            return;
        }
        Clipboard.SetText(text);
        bool link = Services.SafeShell.IsWebUrl(text);
        ShowToast("", link ? L.T("Ссылка из QR — нажмите, чтобы открыть") : L.T("QR-код скопирован"), text,
            link ? () => Services.SafeShell.OpenUrl(text) : null, ms: 4500);
    }

    private async Task PickColorAsync()
    {
        var (desktop, _) = await CaptureWithoutIslandAsync();
        var c = await RegionPicker.PickColorAsync(desktop);
        if (c is not Color color) return;
        var hex = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        Clipboard.SetText(hex);
        ShowToast("", L.F("{0} скопирован", hex), $"rgb({color.R}, {color.G}, {color.B})", null, new SolidColorBrush(color));
    }

    private void CleanClipboard()
    {
        if (!Clipboard.ContainsText())
        {
            ShowToast("", L.T("В буфере нет текста"), null);
            return;
        }
        var clean = CaptureService.CleanText(Clipboard.GetText());
        Clipboard.SetText(clean); // plain text only: formatting, links and styles are gone
        ShowToast("", L.T("Текст очищен"), L.T("Без форматирования, лишних пробелов и невидимых символов"));
    }

    private void RunCommand()
    {
        var cmd = _settings.Command.Trim();
        if (cmd.Length == 0)
        {
            OpenSettingsWindow();
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo("cmd.exe", "/c start \"\" " + cmd)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            });
            ShowToast("", L.T("Команда запущена"), cmd);
        }
        catch (Exception e) { ShowToast("", L.T("Не удалось запустить"), e.Message); }
    }

    // ------------------------------------------------------------------ recording

    private void InitRecording()
    {
        _recording.Finished += (path, error) => Dispatcher.BeginInvoke(() =>
        {
            BuildHome();
            UpdateEyesVisibility();
            if (_mode == Mode.Compact) MorphTo(TargetSize(Mode.Compact));
            if (path != null)
                ShowToast("", L.T("Запись сохранена"), System.IO.Path.GetFileName(path),
                    () => Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }), ms: 5000);
            else
            {
                Log.Write("recording failed: " + error);
                ShowToast("", L.T("Запись не удалась"), error);
            }
        });
    }

    private bool _recPrepLoading;

    private void ToggleRecording()
    {
        if (_recording.IsRecording)
        {
            _recording.Stop();
            return;
        }
        OpenRecordPrep();
    }

    private void OpenRecordPrep()
    {
        _recPrepLoading = true;
        RecModeFull.IsChecked = !_settings.RecordRegion;
        RecModeRegion.IsChecked = _settings.RecordRegion;
        RecPrepMicSwitch.IsChecked = _settings.RecordMicrophone;
        RecPrepSysSwitch.IsChecked = _settings.RecordSystemAudio;
        RecClickSwitch.IsChecked = _settings.RecordHighlightClicks;

        string defMic = L.T("Micro mặc định");
        string defSys = L.T("Loa mặc định");
        RecMicCombo.Items.Clear();
        var mics = ScreenRecording.GetMicDevices();
        foreach (var m in mics) RecMicCombo.Items.Add(m);
        if (mics.Count == 0) RecMicCombo.Items.Add(defMic);
        RecMicCombo.SelectedItem = mics.FirstOrDefault(m => m == _settings.RecordMicDevice) ?? RecMicCombo.Items[0];

        RecSysCombo.Items.Clear();
        var outs = ScreenRecording.GetSystemAudioDevices();
        foreach (var o in outs) RecSysCombo.Items.Add(o);
        if (outs.Count == 0) RecSysCombo.Items.Add(defSys);
        RecSysCombo.SelectedItem = outs.FirstOrDefault(o => o == _settings.RecordSysDevice) ?? RecSysCombo.Items[0];

        _recPrepLoading = false;
        UpdateRecPrepSummary();

        // Hide current pages and show the inline RecordPrepPage
        foreach (UIElement child in Pages.Children)
            child.Visibility = child == RecordPrepPage ? Visibility.Visible : Visibility.Collapsed;
        if (_hidden) ShowIsland();
        if (_mode != Mode.Expanded) Expand();
        else Remeasure();
    }

    private void RecPrep_Changed(object sender, RoutedEventArgs e)
    {
        if (_recPrepLoading || RecModeRegion == null || RecPrepMicSwitch == null || RecPrepSysSwitch == null
            || RecClickSwitch == null || RecMicCombo == null || RecSysCombo == null || RecPrepSummary == null) return;
        _settings.RecordRegion = RecModeRegion.IsChecked == true;
        _settings.RecordMicrophone = RecPrepMicSwitch.IsChecked == true;
        _settings.RecordSystemAudio = RecPrepSysSwitch.IsChecked == true;
        _settings.RecordHighlightClicks = RecClickSwitch.IsChecked == true;
        if (RecMicCombo.SelectedItem is string mic && mic != L.T("Micro mặc định") && mic != "Micro mặc định") _settings.RecordMicDevice = mic;
        if (RecSysCombo.SelectedItem is string sys && sys != L.T("Loa mặc định") && sys != "Loa mặc định") _settings.RecordSysDevice = sys;
        _settings.Save();
        UpdateRecPrepSummary();
    }

    private void UpdateRecPrepSummary()
    {
        var what = (_settings.RecordSystemAudio, _settings.RecordMicrophone) switch
        {
            (true, true) => L.T("Ghi micro + âm thanh hệ thống"),
            (true, false) => L.T("Chỉ ghi âm thanh hệ thống"),
            (false, true) => L.T("Chỉ ghi micro"),
            _ => L.T("Quay không âm thanh"),
        };
        RecPrepSummary.Text = $"{what} · {_settings.RecordFps} FPS";
    }

    private void RecPrepCancel_Click(object sender, RoutedEventArgs e)
    {
        RecordPrepPage.Visibility = Visibility.Collapsed;
        var active = PageTabs.FirstOrDefault(t => t.IsChecked == true) ?? TabHome;
        Tab_Checked(active, new RoutedEventArgs());
    }

    private async void RecPrepStart_Click(object sender, RoutedEventArgs e)
    {
        RecordPrepPage.Visibility = Visibility.Collapsed;
        System.Drawing.Rectangle? region = null;
        if (_settings.RecordRegion)
        {
            var (desktop, bounds) = await CaptureWithoutIslandAsync();
            var picked = await RegionPicker.PickRegionAsync(desktop);
            if (picked == null)
            {
                var active = PageTabs.FirstOrDefault(t => t.IsChecked == true) ?? TabHome;
                Tab_Checked(active, new RoutedEventArgs());
                return;
            }
            region = new System.Drawing.Rectangle(
                bounds.Left + picked.Value.Rect.X,
                bounds.Top + picked.Value.Rect.Y,
                picked.Value.Rect.Width,
                picked.Value.Rect.Height);
        }

        try
        {
            _recording.Start(
                _settings.RecordSystemAudio,
                _settings.RecordMicrophone,
                _settings.RecordFps,
                _settings.RecordShowCursor,
                _settings.RecordHighlightClicks,
                _settings.RecordMicDevice,
                _settings.RecordSysDevice,
                region);
        }
        catch (Exception ex)
        {
            Log.Write("record start: " + ex);
            ShowToast("\uE783", L.T("Không thể quay màn hình"), ex.Message);
            return;
        }

        BuildHome();
        if (_mode != Mode.Compact) SetMode(Mode.Compact);
        UpdateEyesVisibility();
        MorphTo(TargetSize(Mode.Compact));
        ShowToast("\uE714", L.T("Đang quay màn hình"), L.F("{0} · Bấm nút Quay để dừng", RecPrepSummary.Text),
            null, (Brush)FindResource("Danger"), ms: 2200);
    }
}
