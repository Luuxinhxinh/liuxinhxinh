using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DynamicIsland.Services;

namespace DynamicIsland.Views;

public partial class CustomPetStudioWindow : Window
{
    private readonly CustomPetModel? _editingOriginal;
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() =>
        new NoSubtreeWindowAutomationPeer(this);

    private readonly CustomPetModel _draft;
    private BitmapSource? _sourceBitmap;
    private BitmapSource? _processedBitmap;

    private bool _autoRemoveBg = true;
    private int _bgTolerance = 20;
    private string _cropShape = "cutout"; // "cutout", "circle", "rounded", "full"
    private double _zoom = 1.0;
    private double _panX;
    private double _panY;

    private bool _draggingStage;
    private Point _dragStart;
    private double _dragStartPanX, _dragStartPanY;

    private bool _testMusic;
    private bool _testSleep;
    private double _previewPhase;
    private DateTime _previewAt = DateTime.Now;
    private readonly DispatcherTimer _previewTimer;

    private TextBox? _nameBox;
    private CheckBox? _autoBgSwitch;
    private Action? _refreshCropChips;
    private Slider? _zoomSlider;
    private StackPanel? _splitRow;
    private StackPanel? _faceDetailPanel;

    public CustomPetModel? SavedModel { get; private set; }

    private bool IsLight => Settings.Current.SettingsLightTheme;
    private Brush InkBrush => IsLight ? RawBrush("#111827") : Brushes.White;

    public CustomPetStudioWindow(CustomPetModel? existing = null)
    {
        _editingOriginal = existing;
        _draft = existing != null
            ? new CustomPetModel
            {
                Id = existing.Id,
                Name = existing.Name,
                ImageFile = existing.ImageFile,
                RigMode = existing.RigMode,
                HeadSplitRatio = existing.HeadSplitRatio,
                EyeStyle = existing.EyeStyle,
                MouthReactive = existing.MouthReactive,
                EyeOffsetX = existing.EyeOffsetX,
                EyeOffsetY = existing.EyeOffsetY,
                EyeSpacing = existing.EyeSpacing,
                EyeScale = existing.EyeScale,
                MouthOffsetY = existing.MouthOffsetY,
                Accessory = existing.Accessory,
                AccessoryColor = existing.AccessoryColor,
                MotionStyle = existing.MotionStyle,
            }
            : new CustomPetModel
            {
                Id = "pet_" + Guid.NewGuid().ToString("N")[..8],
                Name = $"Pet #{Settings.Current.CustomPets.Count + 1}",
                RigMode = "whole",
                HeadSplitRatio = 0.54,
                EyeStyle = "none",
                MouthReactive = false,
                Accessory = "none",
                AccessoryColor = "#FBBF24",
                MotionStyle = "bouncy",
            };

        InitializeComponent();
        ApplyTheme();
        BuildCheckerboard();
        BuildControls();

        if (existing != null)
        {
            var bmp = CustomPetStore.GetBitmap(existing.ImageFile);
            if (bmp != null)
            {
                _sourceBitmap = bmp;
                _autoRemoveBg = false; // already processed when saved
                RebuildProcessedPreview();
            }
        }

        Drop += OnWindowDrop;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.V && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                TryPasteClipboardImage();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                DialogResult = false;
                Close();
            }
        };

        _previewTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(33),
        };
        _previewTimer.Tick += (_, _) => TickPreview();
        _previewTimer.Start();
        Closed += (_, _) => _previewTimer.Stop();
    }

    private void ApplyTheme()
    {
        void SetRes(string key, string hex) => Resources[key] = RawBrush(hex);
        if (IsLight)
        {
            SetRes("StWinBg", "#F3F6FB");
            SetRes("StWinBorder", "#CBD5E1");
            SetRes("StChromeBg", "#E8EEF7");
            SetRes("StChromeBorder", "#D5DFEE");
            SetRes("StHeading", "#0F172A");
            SetRes("StMuted", "#475569");
            SetRes("StCardBg", "#FFFFFF");
            SetRes("StCardBorder", "#DCE3F0");
            SetRes("StBtnBg", "#FFFFFF");
            SetRes("StBtnBorder", "#CBD5E1");
        }
    }

    private void BuildCheckerboard()
    {
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(RawBrush("#1D2230"), null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
        var g = new GeometryGroup();
        g.Children.Add(new RectangleGeometry(new Rect(0, 0, 8, 8)));
        g.Children.Add(new RectangleGeometry(new Rect(8, 8, 8, 8)));
        group.Children.Add(new GeometryDrawing(RawBrush("#272D3E"), null, g));
        var db = new DrawingBrush(group)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 16, 16),
            ViewportUnits = BrushMappingMode.Absolute,
        };
        db.Freeze();
        CheckerRect.Fill = db;
    }

    private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_processedBitmap == null)
        {
            MessageBox.Show(this, "Bạn hãy chọn, kéo-thả hoặc dán một ảnh trước khi lưu nhé!", "liuxinh Pet Studio",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string name = _nameBox?.Text.Trim() ?? "";
        _draft.Name = string.IsNullOrWhiteSpace(name) ? "Pet tùy chỉnh" : name;
        _draft.ImageFile = _draft.Id + ".png";

        CustomPetStore.SavePetBitmap(_draft.ImageFile, _processedBitmap);
        if (_editingOriginal != null)
        {
            int idx = Settings.Current.CustomPets.FindIndex(p => string.Equals(p.Id, _editingOriginal.Id, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) Settings.Current.CustomPets[idx] = _draft;
            else Settings.Current.CustomPets.Add(_draft);
        }
        else
        {
            Settings.Current.CustomPets.Add(_draft);
        }

        Settings.Current.Character = CustomPetStore.Prefix + _draft.Id;
        Settings.Current.PetEnabled = true;
        Settings.Current.Save();
        SavedModel = _draft;
        DialogResult = true;
        Close();
    }

    // ---------------------------------------------------------------- Image Input & Cutout

    private void PickImage_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Chọn ảnh tạo thú cưng (PNG, JPG, WebP, BMP)",
            Filter = "Ảnh|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif|Tất cả|*.*",
        };
        if (dlg.ShowDialog(this) == true) LoadFile(dlg.FileName);
    }

    private void PasteImage_Click(object sender, RoutedEventArgs e) => TryPasteClipboardImage();

    private void OnWindowDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            LoadFile(files[0]);
    }

    private void ApplyLoadedImage(BitmapSource bmp, string? suggestedName = null)
    {
        _sourceBitmap = bmp;
        (_autoRemoveBg, _cropShape) = CustomPetStore.SuggestCutoutDefaults(bmp);
        if (_autoBgSwitch != null) _autoBgSwitch.IsChecked = _autoRemoveBg;
        _refreshCropChips?.Invoke();
        _zoom = 1.0;
        _panX = 0;
        _panY = 0;
        if (_zoomSlider != null) _zoomSlider.Value = 100;
        if (_editingOriginal == null && _nameBox != null && !string.IsNullOrWhiteSpace(suggestedName))
            _nameBox.Text = suggestedName.Length > 18 ? suggestedName[..18] : suggestedName;
        RebuildProcessedPreview();
    }

    private void LoadFile(string path)
    {
        try
        {
            var bmp = CustomPetStore.LoadSourceFile(path);
            if (bmp == null) return;
            ApplyLoadedImage(bmp, Path.GetFileNameWithoutExtension(path));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Không đọc được ảnh này: " + ex.Message, "liuxinh Pet Studio",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void TryPasteClipboardImage()
    {
        try
        {
            if (Clipboard.ContainsImage())
            {
                var src = Clipboard.GetImage();
                if (src != null)
                {
                    if (src.CanFreeze) src.Freeze();
                    ApplyLoadedImage(src);
                }
            }
            else if (Clipboard.ContainsFileDropList())
            {
                var list = Clipboard.GetFileDropList();
                if (list.Count > 0 && list[0] is string f) LoadFile(f);
            }
        }
        catch { }
    }

    private void ResetPan_Click(object sender, RoutedEventArgs e)
    {
        _zoom = 1.0;
        _panX = 0;
        _panY = 0;
        if (_zoomSlider != null) _zoomSlider.Value = 100;
        RebuildProcessedPreview();
    }

    private void Stage_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_sourceBitmap == null) return;
        _draggingStage = true;
        _dragStart = e.GetPosition(CutoutStage);
        _dragStartPanX = _panX;
        _dragStartPanY = _panY;
        CutoutStage.CaptureMouse();
    }

    private void Stage_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_draggingStage || _sourceBitmap == null) return;
        var cur = e.GetPosition(CutoutStage);
        _panX = Math.Clamp(_dragStartPanX + (cur.X - _dragStart.X) / 196.0, -0.55, 0.55);
        _panY = Math.Clamp(_dragStartPanY + (cur.Y - _dragStart.Y) / 196.0, -0.55, 0.55);
        RebuildProcessedPreview();
    }

    private void Stage_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_draggingStage) return;
        _draggingStage = false;
        CutoutStage.ReleaseMouseCapture();
    }

    private void Stage_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_sourceBitmap == null) return;
        _zoom = Math.Clamp(_zoom + (e.Delta > 0 ? 0.1 : -0.1), 0.8, 2.6);
        if (_zoomSlider != null) _zoomSlider.Value = Math.Round(_zoom * 100);
        RebuildProcessedPreview();
    }

    private void RebuildProcessedPreview()
    {
        if (_sourceBitmap == null)
        {
            EmptyDropHint.Visibility = Visibility.Visible;
            CutoutImage.Source = null;
            _processedBitmap = null;
            LivePetPreview.PreviewCustomModel = null;
            LivePetPreview.PreviewCustomBitmap = null;
            UpdateSplitGuide();
            return;
        }

        EmptyDropHint.Visibility = Visibility.Collapsed;
        _processedBitmap = CustomPetStore.ProcessCutout(
            _sourceBitmap,
            _autoRemoveBg,
            _bgTolerance,
            _cropShape,
            _zoom,
            _panX,
            _panY);
        CutoutImage.Source = _processedBitmap;
        LivePetPreview.PreviewCustomModel = _draft;
        LivePetPreview.PreviewCustomBitmap = _processedBitmap;
        LivePetPreview.InvalidateVisual();
        UpdateSplitGuide();
    }

    private void UpdateSplitGuide()
    {
        bool show = _sourceBitmap != null && _draft.RigMode == "split";
        SplitLine.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show)
        {
            double y = 9.0 + 196.0 * Math.Clamp(_draft.HeadSplitRatio, 0.30, 0.75);
            SplitLine.Y1 = y;
            SplitLine.Y2 = y;
        }
    }

    // ---------------------------------------------------------------- Live Preview Tests

    private void TestEmote_Click(object sender, RoutedEventArgs e)
    {
        _testSleep = false;
        LivePetPreview.Emote();
        LivePetPreview.Cheer();
    }

    private void TestMusic_Click(object sender, RoutedEventArgs e)
    {
        _testSleep = false;
        _testMusic = !_testMusic;
        BtnTestMusic.Content = _testMusic ? "Dừng nhạc" : "Thử nhạc";
    }

    private void TestSleep_Click(object sender, RoutedEventArgs e)
    {
        _testSleep = !_testSleep;
        if (_testSleep) _testMusic = false;
        BtnTestMusic.Content = "Thử nhạc";
        BtnTestSleep.Content = _testSleep ? "Đánh thức" : "Buồn ngủ";
    }

    private void TickPreview()
    {
        if (!IsVisible) return;
        var now = DateTime.Now;
        double dt = Math.Clamp((now - _previewAt).TotalSeconds, 0.005, 0.1);
        _previewAt = now;
        _previewPhase += dt;

        try
        {
            if (Native.GetCursorPos(out var cur))
            {
                var pt = OrbPreviewHost.PointToScreen(new Point(OrbPreviewHost.ActualWidth / 2, OrbPreviewHost.ActualHeight / 2));
                LivePetPreview.LookX = Math.Clamp((cur.X - pt.X) / 180.0, -1, 1);
                LivePetPreview.LookY = Math.Clamp((cur.Y - pt.Y) / 180.0, -1, 1);
            }
        }
        catch { }

        double beat = _testMusic ? Math.Pow(Math.Max(0, Math.Sin(_previewPhase * 6.2)), 2) * 0.9 : 0;
        LivePetPreview.Beat = beat;
        LivePetPreview.Headphones = _testMusic;
        LivePetPreview.Mood = _testSleep ? CharacterMood.Sleep : _testMusic ? CharacterMood.Music : CharacterMood.Idle;
        LivePetPreview.ScaleFactor = Math.Clamp(Settings.Current.PetScale, 80, 135) / 100.0;
        LivePetPreview.BounceFactor = Settings.Current.PetMotion switch { "calm" => 0.55, "lively" => 1.45, _ => 1.0 };
        LivePetPreview.PreviewCustomModel = _processedBitmap != null ? _draft : null;
        LivePetPreview.PreviewCustomBitmap = _processedBitmap;
        LivePetPreview.Tick(dt);
    }

    // ---------------------------------------------------------------- Right-Hand Controls

    private void BuildControls()
    {
        ControlsPanel.Children.Clear();

        // Card 1: Name + Background Removal + Crop
        var card1 = MakeCard();
        var sp1 = new StackPanel();
        sp1.Children.Add(new TextBlock { Text = "Tên & Xử lý ảnh", FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = InkBrush, Margin = new Thickness(0, 0, 0, 8) });

        _nameBox = new TextBox
        {
            Text = _draft.Name,
            Height = 34,
            Background = BrushOf("#0F131D"),
            Foreground = InkBrush,
            BorderBrush = BrushOf("#2B3347"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 4, 10, 4),
            FontSize = 13,
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 12),
        };
        sp1.Children.Add(_nameBox);

        var autoBgRow = MakeToggleRow("Tự động tách nền góc ảnh", "Tự tắt với ảnh chân dung/phức tạp để tránh ăn vào mặt", _autoRemoveBg, v =>
        {
            _autoRemoveBg = v;
            RebuildProcessedPreview();
        }, out _autoBgSwitch);
        sp1.Children.Add(autoBgRow);

        sp1.Children.Add(MakeSliderRow("Độ nhạy tách nền", 0, 90, 2, _bgTolerance, v =>
        {
            _bgTolerance = (int)v;
            RebuildProcessedPreview();
        }, v => $"{(int)v}"));

        sp1.Children.Add(MakeChipRow("Kiểu cắt khung:",
            [("circle", "Bo tròn sticker"), ("cutout", "Tách dáng tự do"), ("rounded", "Bo góc mềm"), ("full", "Nguyên ảnh")],
            () => _cropShape,
            v => { _cropShape = v; RebuildProcessedPreview(); },
            out _refreshCropChips));

        _zoomSlider = MakeSliderControl("Thu phóng ảnh", 80, 240, 5, (int)Math.Round(_zoom * 100), v =>
        {
            _zoom = v / 100.0;
            RebuildProcessedPreview();
        }, v => $"{(int)v}%", out var zoomPanel);
        sp1.Children.Add(zoomPanel);
        card1.Child = sp1;
        ControlsPanel.Children.Add(card1);

        // Card 2: Rigging & Motion
        var card2 = MakeCard();
        var sp2 = new StackPanel();
        sp2.Children.Add(new TextBlock { Text = "Cắt ghép bộ phận & Chuyển động", FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = InkBrush, Margin = new Thickness(0, 0, 0, 8) });

        sp2.Children.Add(MakeChipRow("Cấu trúc Model:",
            [("whole", "Nguyên khối"), ("split", "Tách Đầu & Thân (lắc đầu riêng)")],
            () => _draft.RigMode,
            v =>
            {
                _draft.RigMode = v;
                if (_splitRow != null) _splitRow.Visibility = v == "split" ? Visibility.Visible : Visibility.Collapsed;
                UpdateSplitGuide();
                LivePetPreview.InvalidateVisual();
            }));

        _splitRow = MakeSliderRow("Vạch chia Đầu / Thân", 35, 72, 1, (int)Math.Round(_draft.HeadSplitRatio * 100), v =>
        {
            _draft.HeadSplitRatio = v / 100.0;
            UpdateSplitGuide();
            LivePetPreview.InvalidateVisual();
        }, v => $"{(int)v}%");
        _splitRow.Visibility = _draft.RigMode == "split" ? Visibility.Visible : Visibility.Collapsed;
        sp2.Children.Add(_splitRow);

        sp2.Children.Add(MakeChipRow("Kiểu chuyển động:",
            [("bouncy", "Nhún vui tươi"), ("float", "Lơ lửng êm"), ("bass", "Đập theo Bass")],
            () => _draft.MotionStyle,
            v => { _draft.MotionStyle = v; LivePetPreview.InvalidateVisual(); }));

        card2.Child = sp2;
        ControlsPanel.Children.Add(card2);

        // Card 3: Live Face Rigging (Optional)
        var card3 = MakeCard();
        var sp3 = new StackPanel();
        sp3.Children.Add(new TextBlock { Text = "Ghép Mắt & Miệng sống động (Tuỳ chọn)", FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = InkBrush, Margin = new Thickness(0, 0, 0, 8) });

        void RefreshFaceVisibility()
        {
            if (_faceDetailPanel != null)
                _faceDetailPanel.Visibility = _draft.EyeStyle != "none" || _draft.MouthReactive ? Visibility.Visible : Visibility.Collapsed;
        }

        sp3.Children.Add(MakeChipRow("Kiểu mắt liếc:",
            [("none", "Giữ mặt ảnh"), ("round", "Mắt tròn"), ("bean", "Mắt hạt đậu"), ("cat", "Mắt mèo")],
            () => _draft.EyeStyle,
            v =>
            {
                _draft.EyeStyle = v;
                RefreshFaceVisibility();
                LivePetPreview.InvalidateVisual();
            }));

        sp3.Children.Add(MakeToggleRow("Miệng nhún theo nhạc & cảm xúc", "Hiện miệng nhỏ mỉm cười hoặc hát theo nhịp", _draft.MouthReactive, v =>
        {
            _draft.MouthReactive = v;
            RefreshFaceVisibility();
            LivePetPreview.InvalidateVisual();
        }));

        _faceDetailPanel = new StackPanel();
        _faceDetailPanel.Children.Add(MakeSliderRow("Vị trí mắt dọc", -32, 28, 2, (int)Math.Round(_draft.EyeOffsetY * 100), v =>
        {
            _draft.EyeOffsetY = v / 100.0;
            _draft.MouthOffsetY = _draft.EyeOffsetY + 0.22;
            LivePetPreview.InvalidateVisual();
        }, v => $"{(int)v}%"));
        _faceDetailPanel.Children.Add(MakeSliderRow("Khoảng cách 2 mắt", 12, 42, 2, (int)Math.Round(_draft.EyeSpacing * 100), v =>
        {
            _draft.EyeSpacing = v / 100.0;
            LivePetPreview.InvalidateVisual();
        }, v => $"{(int)v}%"));
        _faceDetailPanel.Children.Add(MakeSliderRow("Kích thước mắt", 60, 150, 5, (int)Math.Round(_draft.EyeScale * 100), v =>
        {
            _draft.EyeScale = v / 100.0;
            LivePetPreview.InvalidateVisual();
        }, v => $"{(int)v}%"));
        RefreshFaceVisibility();
        sp3.Children.Add(_faceDetailPanel);

        card3.Child = sp3;
        ControlsPanel.Children.Add(card3);

        // Card 4: Accessories
        var card4 = MakeCard();
        var sp4 = new StackPanel();
        sp4.Children.Add(new TextBlock { Text = "Phụ kiện cắt ghép thêm", FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = InkBrush, Margin = new Thickness(0, 0, 0, 8) });

        sp4.Children.Add(MakeChipRow("Phụ kiện:",
            [("none", "Không"), ("crown", "Vương miện"), ("catears", "Tai mèo"), ("bunnyears", "Tai thỏ"), ("bow", "Nơ xinh"), ("halo", "Hào quang"), ("blush", "Má hồng")],
            () => _draft.Accessory,
            v => { _draft.Accessory = v; LivePetPreview.InvalidateVisual(); }));

        var colorRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        colorRow.Children.Add(new TextBlock { Text = "Màu phụ kiện:", FontSize = 12, Foreground = BrushOf("#9BA3B4"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
        string[] swatches = ["#FBBF24", "#F472B6", "#38BDF8", "#A855F7", "#FB7185", "#34D399", "#F8FAFC"];
        var swBorders = new List<(string Hex, Border B)>();
        void RefreshSwatches()
        {
            foreach (var (hex, b) in swBorders)
            {
                bool sel = string.Equals(hex, _draft.AccessoryColor, StringComparison.OrdinalIgnoreCase);
                b.BorderBrush = sel ? Brushes.White : BrushOf("#334155");
                b.BorderThickness = new Thickness(sel ? 2 : 1);
            }
        }
        foreach (var hex in swatches)
        {
            var cap = hex;
            var sw = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(11),
                Background = RawBrush(hex),
                Margin = new Thickness(0, 0, 6, 0),
                Cursor = Cursors.Hand,
            };
            sw.MouseLeftButtonUp += (_, _) =>
            {
                _draft.AccessoryColor = cap;
                RefreshSwatches();
                LivePetPreview.InvalidateVisual();
            };
            swBorders.Add((hex, sw));
            colorRow.Children.Add(sw);
        }
        RefreshSwatches();
        sp4.Children.Add(colorRow);

        card4.Child = sp4;
        ControlsPanel.Children.Add(card4);
    }

    // ---------------------------------------------------------------- UI Builders

    private Border MakeCard() => new()
    {
        Background = (Brush)Resources["StCardBg"],
        BorderBrush = (Brush)Resources["StCardBorder"],
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(14),
        Padding = new Thickness(14, 12, 14, 12),
        Margin = new Thickness(0, 0, 0, 10),
    };

    private DockPanel MakeToggleRow(string title, string sub, bool initial, Action<bool> onChange) =>
        MakeToggleRow(title, sub, initial, onChange, out _);

    private DockPanel MakeToggleRow(string title, string sub, bool initial, Action<bool> onChange, out CheckBox swOut)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var sw = new CheckBox { Style = (Style)Resources["StudioSwitch"], IsChecked = initial, VerticalAlignment = VerticalAlignment.Center };
        sw.Click += (_, _) => onChange(sw.IsChecked == true);
        DockPanel.SetDock(sw, Dock.Right);
        row.Children.Add(sw);
        swOut = sw;

        var sp = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        sp.Children.Add(new TextBlock { Text = title, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = InkBrush, TextWrapping = TextWrapping.Wrap });
        sp.Children.Add(new TextBlock { Text = sub, FontSize = 11, Foreground = BrushOf("#7E879A"), TextWrapping = TextWrapping.Wrap });
        row.Children.Add(sp);
        return row;
    }

    private StackPanel MakeSliderRow(string label, double min, double max, double step, double initial, Action<double> onChange, Func<double, string> fmt)
    {
        MakeSliderControl(label, min, max, step, initial, onChange, fmt, out var sp);
        return sp;
    }

    private Slider MakeSliderControl(string label, double min, double max, double step, double initial, Action<double> onChange, Func<double, string> fmt, out StackPanel sp)
    {
        sp = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 3) };
        var valTb = new TextBlock { Text = fmt(initial), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = BrushOf("#60A5FA") };
        DockPanel.SetDock(valTb, Dock.Right);
        top.Children.Add(valTb);
        top.Children.Add(new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeights.Medium, Foreground = InkBrush });
        sp.Children.Add(top);

        var slider = new Slider { Minimum = min, Maximum = max, TickFrequency = step, IsSnapToTickEnabled = true, Value = Math.Clamp(initial, min, max) };
        slider.ValueChanged += (_, e) =>
        {
            double v = Math.Round(e.NewValue);
            valTb.Text = fmt(v);
            onChange(v);
        };
        sp.Children.Add(slider);
        return slider;
    }

    private StackPanel MakeChipRow(string label, (string Id, string Text)[] options, Func<string> get, Action<string> set) =>
        MakeChipRow(label, options, get, set, out _);

    private StackPanel MakeChipRow(string label, (string Id, string Text)[] options, Func<string> get, Action<string> set, out Action refreshOut)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        sp.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = BrushOf("#9BA3B4"), Margin = new Thickness(0, 0, 0, 6) });
        var wrap = new WrapPanel();
        var items = new List<(string Id, Border B, TextBlock T)>();

        void Refresh()
        {
            string cur = get();
            foreach (var (id, b, t) in items)
            {
                bool sel = string.Equals(id, cur, StringComparison.OrdinalIgnoreCase);
                b.Background = BrushOf(sel ? "#23335A" : "#1B1F2B");
                b.BorderBrush = BrushOf(sel ? "#4C7BF4" : "#2D3342");
                t.Foreground = sel ? Brushes.White : BrushOf("#A8B0C2");
            }
        }
        refreshOut = Refresh;

        foreach (var (id, text) in options)
        {
            var tb = new TextBlock { Text = text, FontSize = 11.5, FontWeight = FontWeights.Medium };
            var b = new Border
            {
                CornerRadius = new CornerRadius(9),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 5, 10, 5),
                Margin = new Thickness(0, 0, 6, 6),
                Cursor = Cursors.Hand,
                Child = tb,
            };
            var cap = id;
            b.MouseLeftButtonUp += (_, _) => { set(cap); Refresh(); };
            items.Add((id, b, tb));
            wrap.Children.Add(b);
        }
        Refresh();
        sp.Children.Add(wrap);
        return sp;
    }

    private static SolidColorBrush RawBrush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));

    private SolidColorBrush BrushOf(string hex)
    {
        if (IsLight)
        {
            hex = hex.ToUpperInvariant() switch
            {
                "#0F131D" => "#F8FAFC",
                "#1B1F2B" => "#E9EEF8",
                "#23335A" => "#2563EB",
                "#2B3347" or "#2D3342" => "#CBD5E1",
                "#60A5FA" => "#2563EB",
                "#7E879A" or "#9BA3B4" => "#475569",
                "#A8B0C2" => "#334155",
                _ => hex,
            };
        }
        return RawBrush(hex);
    }
}
