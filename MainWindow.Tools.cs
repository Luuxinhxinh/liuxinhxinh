using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>Timer, clipboard history, notes, calendar tabs and dropping files on the island.</summary>
public partial class MainWindow
{
    // ================================================================ timer tab

    private static readonly int[] TimerPresetMinutes = [1, 3, 5, 10, 15, 25, 45, 60];

    private void InitTimerPage()
    {
        foreach (var m in TimerPresetMinutes)
        {
            var b = new Button
            {
                Style = (Style)FindResource("Pill"),
                Content = m < 60 ? L.F("{0} мин", m) : L.T("1 ч"),
                Padding = new Thickness(11, 5, 11, 5),
                Margin = new Thickness(0, 0, 6, 6),
            };
            b.Click += (_, _) =>
            {
                _timer.SetKind(TimerKind.Timer);
                _timer.SetDuration(TimeSpan.FromMinutes(m));
                TimerMinutesBox.Text = m.ToString();
                _timer.Start();
                RenderTimer();
            };
            TimerPresets.Children.Add(b);
        }
        RenderTimer();
    }

    private void TimerMode_Checked(object sender, RoutedEventArgs e)
    {
        if (TimerPresets == null) return; // XAML still loading
        var kind = TimerModePomodoro.IsChecked == true ? TimerKind.Pomodoro
                 : TimerModeStopwatch.IsChecked == true ? TimerKind.Stopwatch : TimerKind.Timer;
        if (_timer.Kind != kind)
        {
            if (_focusByPomodoro) { FocusMode.End(); _focusByPomodoro = false; }
            _timer.SetKind(kind);
            if (kind == TimerKind.Timer && int.TryParse(TimerMinutesBox.Text, out var m) && m > 0)
                _timer.SetDuration(TimeSpan.FromMinutes(m));
        }
        RenderTimer();
    }

    private void RenderTimer()
    {
        if (TimerPresets == null) return;
        var kind = _timer.Kind;
        (kind == TimerKind.Pomodoro ? TimerModePomodoro : kind == TimerKind.Stopwatch ? TimerModeStopwatch : TimerModeTimer).IsChecked = true;
        TimerPresets.Visibility = kind == TimerKind.Timer ? Visibility.Visible : Visibility.Collapsed;
        TimerCustomRow.Visibility = kind == TimerKind.Timer ? Visibility.Visible : Visibility.Collapsed;
        PomodoroFocusSwitch.Visibility = kind == TimerKind.Pomodoro ? Visibility.Visible : Visibility.Collapsed;
        UpdateTimerPage();
        Remeasure();
    }

    private void UpdateTimerPage()
    {
        TimerBig.Text = _timer.Display;
        TimerPhase.Text = _timer.Phase;
        TimerRing.Data = _timer.Progress > 0 ? RingGeometry(132, 7, _timer.Progress) : null;
        TimerRing.Stroke = (Brush)FindResource(_timer.Kind == TimerKind.Pomodoro && !_timer.PomodoroWork ? "AccentBlue" : "Accent");
        TimerStartButton.Content = _timer.Running ? L.T("Пауза") : _timer.Active ? L.T("Продолжить") : L.T("Старт");
    }

    private void TimerStart_Click(object sender, RoutedEventArgs e)
    {
        if (_timer.Running) { _timer.Pause(); UpdateTimerPage(); return; }

        if (_timer.Kind == TimerKind.Timer && !_timer.Active)
        {
            if (!int.TryParse(TimerMinutesBox.Text.Trim(), out var m) || m <= 0 || m > 600) m = 5;
            _timer.SetDuration(TimeSpan.FromMinutes(m));
        }
        _timer.Start();
        if (_timer.Kind == TimerKind.Pomodoro && _timer.PomodoroWork && _settings.PomodoroFocus && !FocusMode.IsOn)
        {
            FocusMode.Start(_timer.Remaining);
            _focusByPomodoro = true;
        }
        UpdateTimerPage();
    }

    private void TimerReset_Click(object sender, RoutedEventArgs e)
    {
        _timer.Reset();
        if (_focusByPomodoro) { FocusMode.End(); _focusByPomodoro = false; }
        UpdateTimerPage();
    }

    private void TimerMinutesBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        TimerStart_Click(sender, e);
        Keyboard.ClearFocus();
    }

    private void PomodoroFocus_Click(object sender, RoutedEventArgs e)
    {
        _settings.PomodoroFocus = PomodoroFocusSwitch.IsChecked == true;
        _settings.Save();
    }

    // ================================================================ clipboard history

    private sealed class ClipItem
    {
        public string? Text { get; init; }
        /// <summary>Compact downscaled thumbnail (<= 320 px wide) kept in RAM; full pixels live in ImagePath/PngBytes.</summary>
        public BitmapSource? Image { get; init; }
        public string? ImagePath { get; init; }
        public byte[]? PngBytes { get; init; }
        public int PixelWidth { get; init; }
        public int PixelHeight { get; init; }
        public string[]? Files { get; init; }
        public DateTime At { get; init; }
        public string? ImageSig { get; init; }
        public string Folder { get; set; } = "";

        public ClipItem(string? text, BitmapSource? image, string[]? files, DateTime at, string? imageSig = null,
            string? imagePath = null, byte[]? pngBytes = null, int pixelWidth = 0, int pixelHeight = 0)
        {
            Text = text;
            Image = image;
            Files = files;
            At = at;
            ImageSig = imageSig;
            ImagePath = imagePath;
            PngBytes = pngBytes;
            PixelWidth = pixelWidth > 0 ? pixelWidth : image?.PixelWidth ?? 0;
            PixelHeight = pixelHeight > 0 ? pixelHeight : image?.PixelHeight ?? 0;
        }
    }

    private string _activeClipFolder = "";

    private static string ClipTempDir => Path.Combine(Path.GetTempPath(), "liuxinh-clip");

    private static BitmapSource MakeClipThumb(BitmapSource full)
    {
        BitmapSource src = full;
        if (full.PixelWidth > 320)
        {
            double scale = 320.0 / full.PixelWidth;
            src = new TransformedBitmap(full, new ScaleTransform(scale, scale));
        }
        // Copy into an independent WriteableBitmap so TransformedBitmap never keeps full-res Source alive in RAM
        if (src.Format != PixelFormats.Pbgra32 && src.Format != PixelFormats.Bgra32)
            src = new FormatConvertedBitmap(src, PixelFormats.Pbgra32, null, 0);
        var wb = new WriteableBitmap(src);
        wb.Freeze();
        return wb;
    }

    private static ClipItem CreateImageClip(BitmapSource full, DateTime at)
    {
        if (!full.IsFrozen) full.Freeze();
        int pw = full.PixelWidth, ph = full.PixelHeight;
        string sig = ComputeImageSig(full) ?? Guid.NewGuid().ToString("N")[..12];
        string safe = sig.Replace(':', '_');
        string? savedPath = null;
        byte[]? fallbackBytes = null;
        try
        {
            Directory.CreateDirectory(ClipTempDir);
            var path = Path.Combine(ClipTempDir, $"clip_{safe}.png");
            if (!File.Exists(path))
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(full));
                using var fs = File.Create(path);
                enc.Save(fs);
            }
            savedPath = path;
        }
        catch
        {
            try
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(full));
                using var ms = new MemoryStream();
                enc.Save(ms);
                fallbackBytes = ms.ToArray();
            }
            catch { }
        }
        return new ClipItem(null, MakeClipThumb(full), null, at, sig, savedPath, fallbackBytes, pw, ph);
    }

    private static BitmapSource? LoadFullClipBitmap(ClipItem c)
    {
        try
        {
            if (!string.IsNullOrEmpty(c.ImagePath) && File.Exists(c.ImagePath))
            {
                var bytes = File.ReadAllBytes(c.ImagePath);
                using var ms = new MemoryStream(bytes);
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.StreamSource = ms;
                bi.EndInit();
                bi.Freeze();
                return bi;
            }
            if (c.PngBytes is { Length: > 0 })
            {
                using var ms = new MemoryStream(c.PngBytes);
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.StreamSource = ms;
                bi.EndInit();
                bi.Freeze();
                return bi;
            }
        }
        catch { }
        return c.Image;
    }

    private static string? EnsureClipImageFile(ClipItem c)
    {
        if (!string.IsNullOrEmpty(c.ImagePath) && File.Exists(c.ImagePath)) return c.ImagePath;
        if (c.Image == null) return null;
        try
        {
            Directory.CreateDirectory(ClipTempDir);
            var safe = (c.ImageSig ?? Guid.NewGuid().ToString("N")[..8]).Replace(':', '_');
            var path = Path.Combine(ClipTempDir, $"clip_{safe}.png");
            if (!File.Exists(path))
            {
                if (c.PngBytes is { Length: > 0 })
                    File.WriteAllBytes(path, c.PngBytes);
                else
                {
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(c.Image));
                    using var fs = File.Create(path);
                    enc.Save(fs);
                }
            }
            return path;
        }
        catch { return null; }
    }

    private void StartClipDragOut(Border tile, ClipItem c)
    {
        var data = new DataObject();
        if (c.Text != null)
        {
            data.SetData(DataFormats.UnicodeText, c.Text);
            data.SetData(DataFormats.Text, c.Text);
        }
        else if (c.Files != null && c.Files.Length > 0)
        {
            data.SetData(DataFormats.FileDrop, c.Files);
        }
        else if (c.Image != null)
        {
            var file = EnsureClipImageFile(c);
            if (file != null) data.SetData(DataFormats.FileDrop, new[] { file });
            data.SetData(DataFormats.Bitmap, LoadFullClipBitmap(c) ?? c.Image);
        }
        else return;

        _draggingOut = true;
        try { DragDrop.DoDragDrop(tile, data, DragDropEffects.Copy); }
        catch { }
        finally { _draggingOut = false; }
    }

    private static string? ComputeImageSig(BitmapSource? bmp)
    {
        if (bmp == null) return null;
        try
        {
            int w = bmp.PixelWidth, h = bmp.PixelHeight;
            if (w <= 0 || h <= 0) return null;
            int sampleW = Math.Min(w, 32);
            int sampleH = Math.Min(h, 8);
            int bpp = Math.Max(1, (bmp.Format.BitsPerPixel + 7) / 8);
            int stride = sampleW * bpp;
            var buf = new byte[stride * sampleH];
            bmp.CopyPixels(new Int32Rect(0, 0, sampleW, sampleH), buf, stride, 0);
            uint hash = 2166136261u;
            foreach (byte b in buf) { hash ^= b; hash *= 16777619u; }
            return $"{w}x{h}:{hash:X8}";
        }
        catch { return null; }
    }

    private readonly List<ClipItem> _clips = [];
    private IntPtr _lastExternalWindow;

    private bool OwnsWindow(IntPtr h)
    {
        Native.GetWindowThreadProcessId(h, out uint pid);
        return pid == (uint)Environment.ProcessId;
    }

    /// <summary>
    /// Password managers (KeePass, Bitwarden, 1Password, Windows itself…) mark copied secrets as
    /// "not for clipboard history / monitors". Such copies never enter the island's history.
    /// </summary>
    private static bool IsPrivateClip()
    {
        try
        {
            if (Clipboard.ContainsData("ExcludeClipboardContentFromMonitorProcessing")) return true;
            if (Clipboard.ContainsData("Clipboard Viewer Ignore")) return true;
            foreach (var f in new[] { "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard" })
            {
                if (!Clipboard.ContainsData(f)) continue;
                if (Clipboard.GetData(f) is System.IO.MemoryStream ms && ms.Length >= 4)
                {
                    var b = ms.ToArray();
                    if (BitConverter.ToInt32(b, 0) == 0) return true;
                }
            }
        }
        catch { /* clipboard busy: the copy is read (or skipped) as usual */ }
        return false;
    }

    private bool _winClipLoaded;

    /// <summary>Loads existing Windows Win+V clipboard history (text &amp; images) so liuxinh matches Win+V on startup.</summary>
    private async Task LoadWindowsClipboardHistoryAsync()
    {
        if (_winClipLoaded) return;
        _winClipLoaded = true;
        try
        {
            var res = await Windows.ApplicationModel.DataTransfer.Clipboard.GetHistoryItemsAsync();
            if (res.Status != Windows.ApplicationModel.DataTransfer.ClipboardHistoryItemsResultStatus.Success) return;
            var imported = new List<ClipItem>();
            foreach (var h in res.Items.Take(50))
            {
                try
                {
                    var content = h.Content;
                    var at = h.Timestamp.LocalDateTime;
                    if (content.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Text))
                    {
                        var text = await content.GetTextAsync();
                        if (!string.IsNullOrWhiteSpace(text) && text.Length < 200_000)
                            imported.Add(new ClipItem(text, null, null, at));
                    }
                    else if (content.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Bitmap))
                    {
                        var streamRef = await content.GetBitmapAsync();
                        using var winStream = await streamRef.OpenReadAsync();
                        using var netStream = System.IO.WindowsRuntimeStreamExtensions.AsStreamForRead(winStream);
                        using var ms = new MemoryStream();
                        await netStream.CopyToAsync(ms);
                        ms.Position = 0;
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.StreamSource = ms;
                        bmp.EndInit();
                        bmp.Freeze();
                        imported.Add(CreateImageClip(bmp, at));
                    }
                }
                catch { }
            }

            if (imported.Count == 0) return;
            foreach (var item in imported)
            {
                if (item.Text != null && _clips.Any(c => c.Text == item.Text)) continue;
                if (item.ImageSig != null && _clips.Any(c => c.ImageSig == item.ImageSig)) continue;
                _clips.Add(item);
            }
            TrimClips();
            if (_mode == Mode.Expanded && TabClip.IsChecked == true && ClipSegHistory.IsChecked == true)
                RenderClipboard();
        }
        catch { }
    }

    private void TrimClips()
    {
        if (_clips.Count > 45) _clips.RemoveRange(45, _clips.Count - 45);
        int imgs = 0;
        for (int i = 0; i < _clips.Count; i++)
        {
            if (_clips[i].Image == null) continue;
            imgs++;
            if (imgs > 18) _clips.RemoveAt(i--);
        }
    }

    private async Task OnClipboardChanged()
    {
        UiStep("clipboard");
        if (IsPrivateClip()) return;
        _copiedAt = DateTime.Now;   // the smart island opens on the clipboard right after you copy
        ClipItem? item = null;
        for (int attempt = 0; attempt < 3 && item == null; attempt++)
        {
            try
            {
                if (Clipboard.ContainsText())
                {
                    var t = Clipboard.GetText();
                    if (!string.IsNullOrWhiteSpace(t) && t.Length < 200_000) item = new ClipItem(t, null, null, DateTime.Now);
                }
                else if (Clipboard.ContainsImage())
                {
                    var img = Clipboard.GetImage();
                    if (img != null) item = CreateImageClip(img, DateTime.Now);
                }
                else if (Clipboard.ContainsFileDropList())
                {
                    var files = Clipboard.GetFileDropList().Cast<string>().ToArray();
                    if (files.Length > 0) item = new ClipItem(null, null, files, DateTime.Now);
                }
                break;
            }
            catch { await Task.Delay(60); } // clipboard busy
        }
        if (item == null) return;

        if (item.Text != null) _clips.RemoveAll(c => c.Text == item.Text); // copying again moves it up
        if (item.ImageSig != null) _clips.RemoveAll(c => c.ImageSig == item.ImageSig);
        _clips.Insert(0, item);
        TrimClips();
        if (_mode == Mode.Expanded && TabClip.IsChecked == true && ClipSegHistory.IsChecked == true) RenderClipboard();
    }

    private void RenderClipboard()
    {
        ClipList.Children.Clear();

        // Folder filter pills (only shown when user has created folders in Settings → Thư mục)
        if (ClipFolderBar != null)
        {
            ClipFolderBar.Children.Clear();
            if (_settings.ClipFolders.Count > 0)
            {
                ClipFolderBar.Visibility = Visibility.Visible;
                void AddFolderChip(string folderKey, string label)
                {
                    bool sel = string.Equals(_activeClipFolder, folderKey, StringComparison.OrdinalIgnoreCase);
                    var b = new Button
                    {
                        Style = (Style)FindResource(sel ? "AccentPill" : "GhostPill"),
                        Content = label,
                        FontSize = 11,
                        Padding = new Thickness(10, 3, 10, 3),
                        Margin = new Thickness(0, 0, 6, 4),
                    };
                    b.Click += (_, _) => { _activeClipFolder = folderKey; RenderClipboard(); };
                    ClipFolderBar.Children.Add(b);
                }
                AddFolderChip("", L.T("Tất cả"));
                foreach (var f in _settings.ClipFolders) AddFolderChip(f, f);
            }
            else
            {
                _activeClipFolder = "";
                ClipFolderBar.Visibility = Visibility.Collapsed;
            }
        }

        var filtered = string.IsNullOrEmpty(_activeClipFolder)
            ? _clips
            : _clips.Where(c => string.Equals(c.Folder, _activeClipFolder, StringComparison.OrdinalIgnoreCase)).ToList();

        if (filtered.Count == 0)
        {
            ClipList.Children.Add(new TextBlock
            {
                Text = L.T("Copy nội dung bất kỳ (Ctrl+C) — sẽ tự hiện ở đây"),
                Style = (Style)FindResource("Muted"),
                Margin = new Thickness(4, 6, 0, 6),
            });
            Remeasure();
            return;
        }

        foreach (var c in filtered)
        {
            var item = c;
            // Compact 3-column grid card (198 x 86) for fast visual scanning & drag-out
            var body = new Grid();
            body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            FrameworkElement content = c.Image != null
                ? new Border
                {
                    CornerRadius = new CornerRadius(6),
                    ClipToBounds = true,
                    Child = new Image { Source = c.Image, Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                }
                : new TextBlock
                {
                    Text = c.Text ?? string.Join(", ", c.Files!.Select(Path.GetFileName)),
                    TextWrapping = TextWrapping.Wrap,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    FontSize = 11.5,
                    LineHeight = 16,
                };
            body.Children.Add(content);

            var meta = new TextBlock
            {
                Text = (c.Image != null ? L.T("Ảnh") + " · " : c.Files != null ? "File · " : "") + c.At.ToString("HH:mm"),
                Style = (Style)FindResource("Muted"),
                FontSize = 10,
                Margin = new Thickness(0, 4, 0, 0),
            };
            Grid.SetRow(meta, 1);
            body.Children.Add(meta);

            var tile = new Border
            {
                Style = (Style)FindResource("Tile"),
                Width = 198,
                Height = 86,
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(9, 7, 9, 6),
                Margin = new Thickness(0, 0, 7, 7),
                Cursor = Cursors.Hand,
                Child = body,
            };

            if (c.Image != null)
            {
                var previewTip = new ToolTip
                {
                    Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x12, 0x15, 0x1E)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0x45, 0xFF, 0xFF, 0xFF)),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(8),
                    Content = L.T("Đang tải xem trước..."),
                };
                previewTip.Opened += (_, _) =>
                {
                    var tipSp = new StackPanel();
                    tipSp.Children.Add(new Border
                    {
                        CornerRadius = new CornerRadius(8),
                        ClipToBounds = true,
                        Background = new SolidColorBrush(Color.FromRgb(0x10, 0x13, 0x1B)),
                        Child = new Image
                        {
                            Source = item.Image,
                            MaxWidth = 420,
                            MaxHeight = 280,
                            Stretch = Stretch.Uniform,
                        },
                    });
                    tipSp.Children.Add(new TextBlock
                    {
                        Text = L.F("{0} × {1} px · Bấm để dán · Kéo ra ngoài để thả", item.PixelWidth, item.PixelHeight),
                        FontSize = 11,
                        Foreground = Brushes.White,
                        Margin = new Thickness(2, 6, 2, 0),
                    });
                    previewTip.Content = tipSp;
                    _menusOpen++;
                    if (PresentationSource.FromVisual(previewTip) is System.Windows.Interop.HwndSource src)
                        Native.KeepTopmost(src.Handle);
                };
                previewTip.Closed += (_, _) =>
                {
                    previewTip.Content = null;
                    _menusOpen = Math.Max(0, _menusOpen - 1);
                };
                tile.ToolTip = previewTip;
                ToolTipService.SetInitialShowDelay(tile, 220);
                ToolTipService.SetShowDuration(tile, 20000);
            }
            else
            {
                tile.ToolTip = L.T("Bấm để dán · Kéo ra ngoài để thả vào ứng dụng khác · Chuột phải để tùy chọn");
            }
            tile.MouseEnter += (_, _) => tile.SetResourceReference(Border.BackgroundProperty, "TileBgHover");
            tile.MouseLeave += (_, _) => tile.SetResourceReference(Border.BackgroundProperty, "TileBg");

            Point? dragStart = null;
            bool dragged = false;
            tile.MouseLeftButtonDown += (_, me) =>
            {
                dragStart = me.GetPosition(tile);
                dragged = false;
                me.Handled = true; // prevent island window drag when dragging a clip card
            };
            tile.MouseMove += (_, me) =>
            {
                if (dragStart == null || me.LeftButton != MouseButtonState.Pressed) return;
                var pos = me.GetPosition(tile);
                if (Math.Abs(pos.X - dragStart.Value.X) > 6 || Math.Abs(pos.Y - dragStart.Value.Y) > 6)
                {
                    dragStart = null;
                    dragged = true;
                    StartClipDragOut(tile, item);
                }
            };
            tile.MouseLeftButtonUp += async (_, me) =>
            {
                dragStart = null;
                if (dragged) { dragged = false; return; }
                me.Handled = true;
                await PasteClipAsync(item);
            };
            tile.MouseRightButtonUp += (_, me) =>
            {
                me.Handled = true;
                var cm = new ContextMenu { PlacementTarget = tile };
                var miPaste = new MenuItem { Header = L.T("Dán ngay (Ctrl+V)") };
                miPaste.Click += async (_, _) => await PasteClipAsync(item);
                cm.Items.Add(miPaste);
                if (item.Image != null)
                {
                    var miView = new MenuItem { Header = L.T("Xem ảnh phóng to") };
                    miView.Click += (_, _) =>
                    {
                        var f = EnsureClipImageFile(item);
                        if (f != null) try { Process.Start(new ProcessStartInfo(f) { UseShellExecute = true }); } catch { }
                    };
                    cm.Items.Add(miView);
                }
                if (_settings.ClipFolders.Count > 0)
                {
                    var miFold = new MenuItem { Header = L.T("Xếp vào thư mục") };
                    var miNone = new MenuItem { Header = L.T("(Không thư mục)") };
                    miNone.Click += (_, _) => { item.Folder = ""; RenderClipboard(); };
                    miFold.Items.Add(miNone);
                    foreach (var fname in _settings.ClipFolders)
                    {
                        var f = fname;
                        var mif = new MenuItem { Header = (item.Folder == f ? "✓ " : "") + f };
                        mif.Click += (_, _) => { item.Folder = f; RenderClipboard(); };
                        miFold.Items.Add(mif);
                    }
                    cm.Items.Add(miFold);
                }
                var miDel = new MenuItem { Header = L.T("Xóa mục này") };
                miDel.Click += (_, _) => { _clips.Remove(item); RenderClipboard(); };
                cm.Items.Add(miDel);
                cm.IsOpen = true;
            };
            ClipList.Children.Add(tile);
        }
        Remeasure();
    }

    private async Task PasteClipAsync(ClipItem c)
    {
        try
        {
            if (c.Text != null) Clipboard.SetText(c.Text);
            else if (c.Image != null) Clipboard.SetImage(LoadFullClipBitmap(c) ?? c.Image);
            else if (c.Files != null) FileDropActions.CopyFiles(c.Files);
        }
        catch { ShowToast("", L.T("Буфер обмена занят"), null); return; }

        SetMode(Mode.Compact);
        var target = _lastExternalWindow;
        if (target != IntPtr.Zero && Native.IsWindow(target))
        {
            Native.SetForegroundWindow(target);
            await Task.Delay(160);
            // Ctrl+V into the window the user was typing in
            Native.keybd_event(0x11, 0, 0, UIntPtr.Zero);
            Native.keybd_event(0x56, 0, 0, UIntPtr.Zero);
            Native.keybd_event(0x56, 0, 2, UIntPtr.Zero);
            Native.keybd_event(0x11, 0, 2, UIntPtr.Zero);
        }
        else ShowToast("", L.T("Скопировано"), L.T("Вставьте Ctrl+V"));
    }

    private void ClipClear_Click(object sender, RoutedEventArgs e)
    {
        if (ClipSegShelf.IsChecked == true) { _settings.Shelf.Clear(); _settings.Save(); }
        else if (ClipSegText.IsChecked == true) { TextToolsBox.Clear(); QrFrame.Visibility = Visibility.Collapsed; }
        else _clips.Clear();
        RenderClipSection();
    }

    // ================================================================ notes

    /// <summary>Enter saves the note, Shift+Enter starts a new line (pasted text keeps all its lines).</summary>
    private void NewNoteBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return;   // the box adds the line break itself
        var text = NewNoteBox.Text.Trim();
        e.Handled = true;
        if (text.Length == 0) return;
        NotesStore.Notes.Insert(0, new Note { Text = text });
        NotesStore.Save();
        NewNoteBox.Clear();
        RenderNotes();
    }

    private void NewNoteBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_mode == Mode.Expanded && TabNotes.IsChecked == true) Remeasure();   // the box grows: so does the island
    }

    private readonly HashSet<Note> _openNotes = [];

    private void RenderNotes() => RenderNotesUpgraded();

    private void RenderNotesLegacy()
    {
        NotesList.Children.Clear();
        foreach (var n in NotesStore.Notes)
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var body = new StackPanel();
            bool open = _openNotes.Contains(n);
            var text = new TextBlock { Text = n.Text, TextWrapping = TextWrapping.Wrap, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis };
            if (!open) text.MaxHeight = 80;
            body.Children.Add(text);
            body.Children.Add(new TextBlock { Text = n.Created.ToString("d MMMM, HH:mm"), Style = (Style)FindResource("Muted"), FontSize = 10.5, Margin = new Thickness(0, 4, 0, 0) });
            row.Children.Add(body);

            var note = n;
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
            var copy = new Views.CopyButton(null) { Style = (Style)FindResource("IconButton"), Width = 28, Height = 28, FontSize = 12, ToolTip = L.T("Скопировать"), Text = () => note.Text };
            var del = new Button { Style = (Style)FindResource("IconButton"), Content = "", Width = 28, Height = 28, FontSize = 12, ToolTip = L.T("Удалить") };
            del.Click += (_, _) => { NotesStore.Notes.Remove(note); _openNotes.Remove(note); NotesStore.Save(); RenderNotes(); };
            buttons.Children.Add(copy);
            buttons.Children.Add(del);
            Grid.SetColumn(buttons, 1);
            row.Children.Add(buttons);

            var tile = new Border { Style = (Style)FindResource("Tile"), Padding = new Thickness(12, 9, 6, 9), Margin = new Thickness(0, 0, 0, 6), Cursor = Cursors.Hand, Child = row };
            // a click opens a long note in full (and folds it again)
            body.MouseLeftButtonUp += (_, _) =>
            {
                if (!_openNotes.Remove(note)) _openNotes.Add(note);
                RenderNotes();
            };
            NotesList.Children.Add(tile);
        }
        if (NotesStore.Notes.Count == 0)
            NotesList.Children.Add(new TextBlock { Text = L.T("Пока пусто — напишите мысль выше"), Style = (Style)FindResource("Muted"), Margin = new Thickness(4, 4, 0, 4) });
        Remeasure();
    }

    // ================================================================ calendar

    private void RenderCalendar()
    {
        EventsList.Children.Clear();
        var events = _calendar.Upcoming(7);
        foreach (var e in events.Take(8))
        {
            var when = e.Start.Date == DateTime.Today ? L.T("Сегодня") : e.Start.Date == DateTime.Today.AddDays(1) ? L.T("Завтра") : e.Start.ToString("ddd d MMM");
            var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock { Text = e.AllDay ? when : $"{when} {e.Start:HH:mm}", Style = (Style)FindResource("Muted"), VerticalAlignment = VerticalAlignment.Center });
            var title = new TextBlock { Text = (e.IsReminder ? "🔔 " : "") + e.Title, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(title, 1);
            row.Children.Add(title);
            if (e.IsReminder)
            {
                var del = new Button { Style = (Style)FindResource("IconButton"), Content = "", Width = 26, Height = 26, FontSize = 11 };
                var ev = e;
                del.Click += (_, _) =>
                {
                    _settings.Reminders.RemoveAll(r => r.Title == ev.Title && r.When == ev.Start);
                    _settings.Save();
                    RenderCalendar();
                };
                Grid.SetColumn(del, 2);
                row.Children.Add(del);
            }
            EventsList.Children.Add(row);
        }
        if (events.Count == 0)
            EventsList.Children.Add(new TextBlock { Text = L.T("На неделю ничего не запланировано"), Style = (Style)FindResource("Muted") });
        IcsStatus.Text = _calendar.Error != null
            ? L.T("Не удалось загрузить календарь: ") + _calendar.Error
            : _settings.CalendarIcs.Length > 0 ? L.T("Календарь подключён, обновляется каждые 15 минут.")
            : L.T("Google Календарь → Настройки календаря → «Секретный адрес в формате iCal».");
        Remeasure();
    }

    private void ReminderAdd_Click(object sender, RoutedEventArgs e)
    {
        var title = ReminderTitleBox.Text.Trim();
        var when = CalendarService.ParseWhen(ReminderWhenBox.Text);
        if (title.Length == 0 || when == null)
        {
            ReminderHint.Text = title.Length == 0 ? L.T("Напишите, о чём напомнить") : L.T("Не понял время. Примеры: 18:30, завтра 9:00, через 20 мин, 15.11 14:00");
            ReminderHint.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
            return;
        }
        _settings.Reminders.Add(new Reminder { Title = title, When = when.Value });
        _settings.Save();
        ReminderTitleBox.Clear();
        ReminderWhenBox.Clear();
        ReminderHint.Text = L.T("Напомню ") + when.Value.ToString(L.T("dd.MM в HH:mm"));
        ReminderHint.SetResourceReference(TextBlock.ForegroundProperty, "Fg2");
        Keyboard.ClearFocus();
        RenderCalendar();
    }

    private void Reminder_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) ReminderAdd_Click(sender, e);
    }

    private async void IcsApply_Click(object sender, RoutedEventArgs e)
    {
        _settings.CalendarIcs = IcsBox.Text.Trim();
        _settings.Save();
        IcsStatus.Text = L.T("Загружаю…");
        await _calendar.RefreshAsync(force: true);
        RenderCalendar();
    }

    // ================================================================ drop files on the island

    private string[] _dropped = [];

    private void Island_DragEnter(object sender, DragEventArgs e)
    {
        if (_draggingOut || !e.Data.GetDataPresent(DataFormats.FileDrop) || _mode == Mode.Claude) { e.Effects = DragDropEffects.None; e.Handled = true; return; }
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
        if (TabShare.IsChecked == true || TabBookmark.IsChecked == true) return;   // drop directly into LAN Share or Bookmark without showing DropView options
        if (_mode == Mode.Expanded && HomeApps.IsVisible) { e.Effects = DragDropEffects.Link; return; }   // pin to the apps row
        if (_mode == Mode.Drop && DropActions.Visibility == Visibility.Visible) return;
        ShowDropTarget();
    }

    /// <summary>A file is being dragged over the island: "drop it here".</summary>
    private void ShowDropTarget()
    {
        _dropped = [];
        DropCoreView.Reset();
        DropCoreView.Glyph = "\uE898";   // an arrow up: "in here"
        DropCoreView.Near(true);
        DropTitle.Text = L.T("Отпустите файл на острове");
        DropSubtitle.Text = L.T("Поделиться, ZIP, конвертировать или сжать картинку");
        DropActions.Visibility = Visibility.Collapsed;
        if (_hidden) ShowIsland();
        SetMode(Mode.Drop);
        Kick(2);
    }

    private void Island_DragLeave(object sender, DragEventArgs e)
    {
        var p = e.GetPosition(Island);
        bool outside = p.X < 0 || p.Y < 0 || p.X > Island.ActualWidth || p.Y > Island.ActualHeight;
        if (outside) DropCoreView.Near(false);
        if (outside && _dropped.Length == 0 && _mode == Mode.Drop) SetMode(Mode.Compact);
    }

    private void Island_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0) return;
        e.Handled = true;
        if (TabShare.IsChecked == true)
        {
            OpenLanShareWithFiles(files);
            return;
        }
        if (TabBookmark.IsChecked == true)
        {
            AddBookmarkFiles(files);
            return;
        }
        if (_mode == Mode.Expanded && HomeApps.IsVisible)
        {
            if (OverApps(e)) { AddApps(files); return; }
            SetMode(Mode.Drop);   // dropped elsewhere on Home: the usual file actions
        }
        ShowDropped(files);
    }

    private void ShowDropped(string[] files)
    {
        _dropped = files;

        long size = files.Where(File.Exists).Sum(f => new FileInfo(f).Length);
        var exts = files.Where(File.Exists).Select(f => Path.GetExtension(f).ToLowerInvariant()).ToArray();
        bool hasFiles = exts.Length == files.Length && exts.Length > 0;
        bool images = hasFiles && files.All(FileDropActions.IsImage);
        bool allPdf = hasFiles && exts.All(x => x == ".pdf");
        bool allZip = hasFiles && exts.All(x => x == ".zip");
        bool allCsv = hasFiles && exts.All(x => x is ".csv" or ".tsv");
        bool allExcel = hasFiles && exts.All(x => x is ".xlsx" or ".xls" or ".csv" or ".tsv");
        bool allWordOrText = hasFiles && exts.All(x => x is ".docx" or ".doc" or ".txt" or ".md" or ".rtf");
        bool allOfficeToPdf = hasFiles && exts.All(x => x is ".docx" or ".doc" or ".pptx" or ".ppt" or ".xlsx" or ".xls" or ".rtf" or ".txt" or ".md");
        bool allAiDoc = hasFiles && exts.All(x => x is ".pdf" or ".pptx" or ".docx" or ".txt" or ".md");

        DropCoreView.Glyph = images ? "\uEB9F"
            : allPdf ? "\uEA90"
            : allZip ? "\uF012"
            : allExcel ? "\uE80A"
            : allOfficeToPdf ? "\uE8A5"
            : files.Any(Directory.Exists) ? "\uE8B7" : "\uE8A5";
        DropCoreView.Gulp();
        DropTitle.Text = files.Length == 1 ? Path.GetFileName(files[0].TrimEnd('\\')) : L.F("{0} файла(ов)", files.Length);
        DropSubtitle.Text = size > 0 ? DownloadWatcher.FormatBytes(size) : L.T("папка");

        DropActions.Children.Clear();

        // 1. Context-aware smart quick tools tailored to the dropped file type(s)
        if (allPdf)
        {
            if (files.Length >= 2)
                AddDropTool("\uEA37", L.T("Gộp PDF"), "#A855F7", () => RunDropHubTool("pdf-merge", files));
            AddDropTool("\uE740", L.T("Nén PDF"), "#14B8A6", () => RunDropHubTool("pdf-compress", files));
            AddDropTool("\uE8A5", L.T("PDF sang Word"), "#818CF8", () => RunDropHubTool("pdf-to-word", files));
            AddDropTool("\uE8B9", L.T("PDF sang ảnh"), "#34D399", () => RunDropHubTool("pdf-to-img", files));
            if (files.Length == 1)
                AddDropTool("\uE8C6", L.T("Tách PDF"), "#EC4899", () => RunDropHubTool("pdf-split", files));
            AddDropTool("\uE99A", L.T("AI đọc PDF / PPT / Word"), "#C084FC", () => RunDropHubTool("ai-doc", files));
        }
        else if (images)
        {
            AddDropTool("\uEB9F", L.T("Ảnh sang PDF"), "#38BDF8", () => RunDropHubTool("img-to-pdf", files));
            AddDropTool("\uE91B", L.T("В JPG"), "#F472B6", () => _ = WorkOnDrop(files, L.T("Перевожу в JPG"), L.T("Готово"), p => EachImage(files, p, f => FileDropActions.ConvertImage(f, "jpg"))));
            AddDropTool("\uE91B", L.T("В PNG"), "#60A5FA", () => _ = WorkOnDrop(files, L.T("Перевожу в PNG"), L.T("Готово"), p => EachImage(files, p, f => FileDropActions.ConvertImage(f, "png"))));
            AddDropTool("\uE73F", L.T("Сжать фото"), "#FBBF24", () => _ = WorkOnDrop(files, L.T("Сжимаю фото"), L.T("Фото сжато"), p => EachImage(files, p, f => FileDropActions.ConvertImage(f, "jpg", 72, 1920))));
        }
        else if (allZip)
        {
            AddDropTool("\uE8DE", L.T("Giải nén ZIP"), "#10B981", () => RunDropHubTool("zip-unpack", files));
        }
        else if (allCsv)
        {
            if (files.Length >= 2)
                AddDropTool("\uE80A", L.T("Gộp Excel / CSV"), "#22C55E", () => RunDropHubTool("excel-merge", files));
        }
        else if (allOfficeToPdf)
        {
            AddDropTool("\uEA90", L.T("Sang PDF"), "#60A5FA", () => RunDropHubTool("to-pdf", files));
            if (files.Length >= 2 && allExcel)
                AddDropTool("\uE80A", L.T("Gộp Excel / CSV"), "#22C55E", () => RunDropHubTool("excel-merge", files));
            if (files.Length >= 2 && allWordOrText)
                AddDropTool("\uE8A5", L.T("Gộp Word / Văn bản"), "#3B82F6", () => RunDropHubTool("word-merge", files));
            if (allAiDoc)
                AddDropTool("\uE99A", L.T("AI đọc PDF / PPT / Word"), "#C084FC", () => RunDropHubTool("ai-doc", files));
        }

        // 2. Universal file actions
        AddDropAction("\uE7B8", L.T("На полку"), () => { AddToShelf(files); Done(L.T("На полке"), L.F("{0} файл(ов) ждут во вкладке «Буфер → Полка»", _settings.Shelf.Count)); });
        AddDropAction("\uE72D", L.T("Share LAN (QR)"), () => OpenLanShareWithFiles(files), keepOpen: true);
        AddDropAction("\uE8C8", L.T("Копировать для вставки"), () => { FileDropActions.CopyFiles(files); Done(L.T("Файлы в буфере"), L.T("Вставьте в Telegram, чат или папку: Ctrl+V")); });
        if (!allZip)
            AddDropAction("\uF012", L.T("В ZIP"), () => _ = WorkOnDrop(files, L.T("Сжимаю в ZIP"), L.T("Архив готов"), p => FileDropActions.Zip(files, p)));
        AddDropAction("\uE71B", L.T("Копировать путь"), () => { Clipboard.SetText(string.Join(Environment.NewLine, files)); Done(L.T("Путь скопирован"), null); });
        AddDropAction("\uE711", L.T("Закрыть"), () => { _dropped = []; SetMode(Mode.Compact); }, keepOpen: true);

        DropActions.Visibility = Visibility.Visible;
        MorphTo(TargetSize(Mode.Drop));
        Kick(3);
    }

    private void RunDropHubTool(string toolId, string[] files)
    {
        _dropped = [];
        if (toolId != "ai-doc") SetMode(Mode.Compact);
        _ = RunToolFromHubAsync(toolId, this, files);
    }

    private void AddDropTool(string glyph, string label, string accentHex, Action run)
    {
        var accent = (Color)ColorConverter.ConvertFromString(accentHex);
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new TextBlock
        {
            Text = glyph,
            FontFamily = (FontFamily)FindResource("IconFont"),
            Foreground = new SolidColorBrush(accent),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 7, 0),
        });
        content.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold });

        var b = new Button
        {
            Style = (Style)FindResource("Pill"),
            Content = content,
            Background = new SolidColorBrush(Color.FromArgb(0x32, accent.R, accent.G, accent.B)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x78, accent.R, accent.G, accent.B)),
            Margin = new Thickness(0, 0, 6, 6),
        };
        b.Click += async (_, _) =>
        {
            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                await Dispatcher.InvokeAsync(run, System.Windows.Threading.DispatcherPriority.Background);
            }
            catch (Exception ex)
            {
                Log.Write("drop tool: " + ex);
                ShowToast("\uE783", L.T("Не получилось"), ex.Message);
            }
            finally { Mouse.OverrideCursor = null; }
        };
        DropActions.Children.Add(b);
    }

    private void AddDropAction(string glyph, string label, Action run, bool keepOpen = false)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new TextBlock { Text = glyph, FontFamily = (FontFamily)FindResource("IconFont"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) });
        content.Children.Add(new TextBlock { Text = label });
        var b = new Button { Style = (Style)FindResource("Pill"), Content = content, Margin = new Thickness(0, 0, 6, 6) };
        b.Click += async (_, _) =>
        {
            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                await Dispatcher.InvokeAsync(run, System.Windows.Threading.DispatcherPriority.Background);
            }
            catch (Exception ex)
            {
                Log.Write("drop action: " + ex);
                ShowToast("", L.T("Не получилось"), ex.Message);
            }
            finally { Mouse.OverrideCursor = null; }
        };
        DropActions.Children.Add(b);
    }

    /// <summary>The zone is at work (ZIP, converting): the island stays open until it is done.</summary>
    private bool _dropWorking;

    /// <summary>
    /// A slow action on the dropped files (File drop): on a background thread, its progress on the circle's ring
    /// and in the line under the name ("12 MB of 40 MB"); at the end the circle goes green and the lines roll over
    /// to the result, and a moment later the usual notice with the file to open.
    /// </summary>
    private async Task WorkOnDrop(string[] files, string working, string doneTitle, Func<IProgress<double>, string> work)
    {
        if (_dropWorking) return;
        _dropWorking = true;
        DropActions.Visibility = Visibility.Collapsed;
        MorphTo(TargetSize(Mode.Drop));
        long total = await Task.Run(() => FileDropActions.SizeOf(files));
        DropTitle.Text = working;
        DropSubtitle.Text = L.F("{0} из {1}", DownloadWatcher.FormatBytes(0), DownloadWatcher.FormatBytes(total));
        DropCoreView.Begin();
        var progress = new Progress<double>(p =>
        {
            DropCoreView.SetProgress(p);
            DropSubtitle.Text = L.F("{0} из {1}", DownloadWatcher.FormatBytes(p * total), DownloadWatcher.FormatBytes(total));
        });
        string result;
        try { result = await Task.Run(() => work(progress)); }
        catch (Exception ex)
        {
            Log.Write("drop action: " + ex);
            _dropWorking = false;
            DropCoreView.Reset();
            _dropped = [];
            ShowToast("\uE783", L.T("Не получилось"), ex.Message);
            return;
        }
        var full = new TaskCompletionSource();
        DropCoreView.Finish(() =>
        {
            DropTitle.Text = doneTitle;
            DropSubtitle.Text = Path.GetFileName(result) + " · " + DownloadWatcher.FormatBytes(File.Exists(result) ? new FileInfo(result).Length : 0);
            full.TrySetResult();
        });
        await full.Task;
        await Task.Delay(1400);   // the green and the check, then the notice with the file
        _dropWorking = false;
        Done(doneTitle, null, result);
    }

    /// <summary>Runs one job per image, reporting how many are done; the last result is the one to show.</summary>
    private static string EachImage(string[] files, IProgress<double> progress, Func<string, string> job)
    {
        string last = "";
        for (int i = 0; i < files.Length; i++) { last = job(files[i]); progress.Report((i + 1.0) / files.Length); }
        return last;
    }

    private void Done(string title, string? text, string? file = null)
    {
        _dropped = [];
        Action? open = file == null ? null
            : () => Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true });
        ShowToast("", title, text ?? (file != null ? Path.GetFileName(file) : null), open, (Brush)FindResource("Accent"), ms: 4000);
    }
}
