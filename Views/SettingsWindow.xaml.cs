using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland.Services;

namespace DynamicIsland.Views;

public partial class SettingsWindow : Window
{
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() =>
        new NoSubtreeWindowAutomationPeer(this);

    private readonly MainWindow _main;
    private readonly Settings _s = Settings.Current;
    private string _currentSection = "general";
    private bool _isMaximized;
    private Native.RECT _restorePxRect;
    private sealed record FxPreviewItem(
        IslandEffectView Fx,
        Border Pill,
        Border Scrim,
        Border MiniArt);

    private System.Windows.Threading.DispatcherTimer? _fxPreviewTimer;
    private readonly List<FxPreviewItem> _fxPreviews = [];
    private readonly List<(System.Windows.Shapes.Ellipse A, System.Windows.Shapes.Ellipse B)> _fxDots = [];
    private readonly float[] _demoBands = new float[28];
    private double _fxPreviewClock;
    private DateTime _fxPreviewAt = DateTime.Now;
    private (BitmapSource? Photo, double Dim, Color BaseCol, bool UseAlbum, Color? AlbumCol, BitmapSource? Art) _lastFxBackdrop;
    private (Color C1, Color C2)? _lastFxDotColors;

    private bool IsLight => _s.SettingsLightTheme;
    private Brush InkBrush => IsLight ? RawBrush("#111827") : Brushes.White;

    public SettingsWindow(MainWindow main)
    {
        _main = main;
        InitializeComponent();
        Loc.TranslateTree(this);
        Closed += (_, _) => StopFxPreview();
        RenderBrandMarks();
        ApplyWindowTheme();
        RenderSection("general");
    }

    private void RenderBrandMarks()
    {
        TitleLogoImg.Source = BrandArt.LogoMark;
        SidebarLogoImg.Source = BrandArt.Logo;
        Icon = BrandArt.Logo;
    }

    private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }
        if (_isMaximized)
        {
            var pt = e.GetPosition(this);
            double fracX = ActualWidth > 1 ? Math.Clamp(pt.X / ActualWidth, 0.15, 0.85) : 0.5;
            ToggleMaximize();
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero && Native.GetCursorPos(out var cur) && Native.GetWindowRect(hwnd, out var wr))
            {
                int w = Math.Max(400, wr.Right - wr.Left);
                Native.MoveTo(hwnd, (int)Math.Round(cur.X - w * fracX), Math.Max(0, cur.Y - 18));
            }
        }
        DragMove();
    }

    private void Min_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Max_Click(object sender, RoutedEventArgs e) => ToggleMaximize();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void ExitApp_Click(object sender, RoutedEventArgs e)
    {
        Close();
        _main.Close();
    }

    private void ToggleMaximize()
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        if (_isMaximized)
        {
            _isMaximized = false;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            RootBorder.CornerRadius = new CornerRadius(16);
            TitleBarBorder.CornerRadius = new CornerRadius(16, 16, 0, 0);
            SidebarBorder.CornerRadius = new CornerRadius(0, 0, 0, 16);
            int rw = _restorePxRect.Right - _restorePxRect.Left;
            int rh = _restorePxRect.Bottom - _restorePxRect.Top;
            if (rw >= 400 && rh >= 300)
                Native.SetWindowPos(hwnd, IntPtr.Zero, _restorePxRect.Left, _restorePxRect.Top, rw, rh, 0x0004 | 0x0010 | 0x0200);
            MaxBtn.Content = "\uE922";
            MaxBtn.ToolTip = L.T("Phóng to toàn màn hình");
            return;
        }

        Native.GetWindowRect(hwnd, out _restorePxRect);
        var mon = Native.MonitorFromWindow(hwnd, 2);
        var mi = new Native.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.MONITORINFO>() };
        if (!Native.GetMonitorInfo(mon, ref mi)) return;

        _isMaximized = true;
        ResizeMode = ResizeMode.NoResize;
        RootBorder.CornerRadius = new CornerRadius(0);
        TitleBarBorder.CornerRadius = new CornerRadius(0);
        SidebarBorder.CornerRadius = new CornerRadius(0);
        Native.SetWindowPos(
            hwnd,
            IntPtr.Zero,
            mi.rcWork.Left,
            mi.rcWork.Top,
            Math.Max(780, mi.rcWork.Right - mi.rcWork.Left),
            Math.Max(500, mi.rcWork.Bottom - mi.rcWork.Top),
            0x0004 | 0x0010 | 0x0200);
        MaxBtn.Content = "\uE923";
        MaxBtn.ToolTip = L.T("Thu về kích thước cửa sổ");
    }

    private void ThemeMode_Click(object sender, RoutedEventArgs e)
    {
        _s.SettingsLightTheme = !_s.SettingsLightTheme;
        _s.Save();
        ApplyWindowTheme();
        RenderSection(_currentSection);
    }

    private void ApplyWindowTheme()
    {
        void SetRes(string key, string hex) => Resources[key] = RawBrush(hex);

        if (IsLight)
        {
            SetRes("SetWindowBg", "#F3F6FB");
            SetRes("SetWindowBorder", "#CBD5E1");
            SetRes("SetChromeBg", "#E8EEF7");
            SetRes("SetChromeBorder", "#D5DFEE");
            SetRes("SetTitleText", "#1E293B");
            SetRes("SetHeadingText", "#0F172A");
            SetRes("SetMutedText", "#475569");
            SetRes("SetDimText", "#64748B");
            SetRes("SetNavHoverBg", "#DCE5F4");
            SetRes("SetNavActiveBg", "#DBEAFE");
            SetRes("SetNavActiveBorder", "#3B82F6");
            SetRes("SetCardBg", "#FFFFFF");
            SetRes("SetCardBorder", "#DCE3F0");
            SetRes("SetSwitchTrack", "#CBD5E1");
            SetRes("SetBtnBg", "#FFFFFF");
            SetRes("SetBtnBorder", "#CBD5E1");
            SetRes("SetBtnText", "#1E293B");
            SetRes("Fg3", "#334155");
            ThemeModeIco.Text = "\uE708";
            ThemeModeLabel.Text = L.T("Tối");
        }
        else
        {
            SetRes("SetWindowBg", "#0F1117");
            SetRes("SetWindowBorder", "#242938");
            SetRes("SetChromeBg", "#0B0D12");
            SetRes("SetChromeBorder", "#1A1E2A");
            SetRes("SetTitleText", "#C8CFDE");
            SetRes("SetHeadingText", "#F2F4F8");
            SetRes("SetMutedText", "#9BA3B4");
            SetRes("SetDimText", "#5E6678");
            SetRes("SetNavHoverBg", "#151923");
            SetRes("SetNavActiveBg", "#1B2234");
            SetRes("SetNavActiveBorder", "#3858A8");
            SetRes("SetCardBg", "#151821");
            SetRes("SetCardBorder", "#222736");
            SetRes("SetSwitchTrack", "#2B3142");
            SetRes("SetBtnBg", "#1A1E2B");
            SetRes("SetBtnBorder", "#282E40");
            SetRes("SetBtnText", "#E8ECF4");
            SetRes("Fg3", "#9BA3B4");
            ThemeModeIco.Text = "\uE706";
            ThemeModeLabel.Text = L.T("Sáng");
        }
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (ContentHost == null) return;
        if (sender == NavTools) RenderSection("tools");
        else if (sender == NavGeneral) RenderSection("general");
        else if (sender == NavIsland) RenderSection("island");
        else if (sender == NavPets) RenderSection("pets");
        else if (sender == NavWater) RenderSection("water");
        else if (sender == NavFriends) RenderSection("friends");
        else if (sender == NavCapture) RenderSection("capture");
        else if (sender == NavFolders) RenderSection("folders");
        else if (sender == NavAi) RenderSection("ai");
    }

    public void SelectSection(string id)
    {
        switch (id)
        {
            case "tools": NavTools.IsChecked = true; break;
            case "island": NavIsland.IsChecked = true; break;
            case "pets": NavPets.IsChecked = true; break;
            case "water": NavWater.IsChecked = true; break;
            case "friends": NavFriends.IsChecked = true; break;
            case "capture": NavCapture.IsChecked = true; break;
            case "folders": NavFolders.IsChecked = true; break;
            case "ai": NavAi.IsChecked = true; break;
            default: NavGeneral.IsChecked = true; break;
        }
        RenderSection(id);
    }

    public void OpenPetsSection() => SelectSection("pets");

    private void RenderSection(string id)
    {
        StopFxPreview();
        _currentSection = id;
        ContentHost.Children.Clear();
        switch (id)
        {
            case "tools": BuildTools(); break;
            case "general": BuildGeneral(); break;
            case "island": BuildIsland(); break;
            case "pets": BuildPets(); break;
            case "water": BuildWater(); break;
            case "friends": BuildFriends(); break;
            case "capture": BuildCapture(); break;
            case "folders": BuildFolders(); break;
            case "ai": BuildAi(); break;
        }
    }

    // ================================================================ 0. CÔNG CỤ (Wide 3-column Grid Hub matching Images 6-7)

    private void BuildTools()
    {
        var hdrRow = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        var safeBadge = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12, 0, 0, 4) };
        safeBadge.Children.Add(new TextBlock { Text = "\uEA18", FontFamily = (FontFamily)Application.Current.FindResource("IconFont"), FontSize = 12, Foreground = BrushOf("#34D399"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        safeBadge.Children.Add(new TextBlock { Text = L.T("Xử lý ngay trên máy, không tải lên mạng."), FontSize = 12, FontWeight = FontWeights.Medium, Foreground = BrushOf("#34D399"), VerticalAlignment = VerticalAlignment.Center });
        DockPanel.SetDock(safeBadge, Dock.Right);
        hdrRow.Children.Add(safeBadge);

        var leftHdr = new StackPanel();
        leftHdr.Children.Add(new TextBlock { Text = L.T("Công cụ"), FontSize = 24, FontWeight = FontWeights.Bold, Foreground = InkBrush, TextWrapping = TextWrapping.Wrap });
        leftHdr.Children.Add(new TextBlock { Text = L.T("Chuyển, gộp, nén và đọc AI nhanh file văn phòng, PDF, PPT & ảnh."), FontSize = 13, Foreground = BrushOf("#8992A6"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        hdrRow.Children.Add(leftHdr);
        ContentHost.Children.Add(hdrRow);

        // Dashed Dropzone card (matching Image 6)
        var dropZone = new Border
        {
            Background = BrushOf("#131722"),
            BorderBrush = BrushOf("#313B54"),
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(18, 16, 18, 16),
            Margin = new Thickness(0, 0, 0, 16),
            AllowDrop = true,
            Cursor = Cursors.Hand,
        };
        var dzDock = new DockPanel();
        var pickBtn = MakeBlueButton("Chọn file", () =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Chọn file cần xử lý (PDF, Word, Excel, PowerPoint, ảnh, ZIP)",
                Filter = "Tài liệu & Ảnh|*.pdf;*.docx;*.doc;*.pptx;*.ppt;*.xlsx;*.xls;*.csv;*.jpg;*.jpeg;*.png;*.webp;*.zip;*.txt|Tất cả|*.*",
                Multiselect = true,
            };
            if (dlg.ShowDialog(this) == true && dlg.FileNames.Length > 0)
                HandleSmartDroppedFiles(dlg.FileNames);
        });
        DockPanel.SetDock(pickBtn, Dock.Right);
        dzDock.Children.Add(pickBtn);

        var dzIcon = new Border
        {
            Width = 42,
            Height = 42,
            CornerRadius = new CornerRadius(11),
            Background = BrushOf("#1C253B"),
            Margin = new Thickness(0, 0, 14, 0),
            Child = new TextBlock
            {
                Text = "\uE898",
                FontFamily = (FontFamily)Application.Current.FindResource("IconFont"),
                FontSize = 16,
                Foreground = BrushOf("#60A5FA"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        DockPanel.SetDock(dzIcon, Dock.Left);
        dzDock.Children.Add(dzIcon);

        var dzText = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        dzText.Children.Add(new TextBlock { Text = L.T("Thả file vào đây hoặc bấm Chọn file"), FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = InkBrush, TextWrapping = TextWrapping.Wrap });
        dzText.Children.Add(new TextBlock { Text = L.T("PDF, Word, Excel, PowerPoint, ảnh, ZIP — tự nhận diện công cụ phù hợp"), FontSize = 11.5, Foreground = BrushOf("#7E879A"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        dzDock.Children.Add(dzText);
        dropZone.Child = dzDock;

        dropZone.Drop += (_, e) =>
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
                HandleSmartDroppedFiles(files);
        };
        ContentHost.Children.Add(dropZone);

        var outCard = MakeCard();
        outCard.Margin = new Thickness(0, 0, 0, 12);
        var outSp = new StackPanel();
        outSp.Children.Add(new TextBlock { Text = L.T("Nơi lưu file sau xử lý"), FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = InkBrush });
        outSp.Children.Add(new TextBlock { Text = L.T("Chọn nơi lưu kết quả khi chuyển đổi, gộp, tách hoặc nén file"), FontSize = 11.5, Foreground = BrushOf("#7E879A"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 10) });

        var outModeWrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        var outPathTb = new TextBlock { FontSize = 11.5, Foreground = BrushOf("#8992A6"), Margin = new Thickness(0, 0, 0, 10), TextWrapping = TextWrapping.Wrap };
        var outActions = new WrapPanel();

        bool isCustomOut = !string.IsNullOrWhiteSpace(_s.ToolsOutputFolder);
        void PickToolsFolder()
        {
            var initial = !string.IsNullOrWhiteSpace(_s.ToolsOutputFolder) && Directory.Exists(_s.ToolsOutputFolder)
                ? _s.ToolsOutputFolder
                : Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = L.T("Chọn thư mục lưu file sau xử lý"), InitialDirectory = initial };
            if (dlg.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dlg.FolderName))
            {
                _s.ToolsOutputFolder = dlg.FolderName;
                _s.Save();
                RenderSection("tools");
            }
        }

        Border MakeOutChoice(string label, bool active, Action onClick)
        {
            var b = new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 7, 12, 7),
                Margin = new Thickness(0, 0, 8, 6),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                Background = BrushOf(active ? "#23335A" : "#1B1F2B"),
                BorderBrush = BrushOf(active ? "#4C7BF4" : "#272D3E"),
                Child = new TextBlock { Text = L.T(label), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = active ? Brushes.White : BrushOf("#A8B0C2") },
            };
            b.MouseLeftButtonUp += (_, _) => onClick();
            return b;
        }

        outModeWrap.Children.Add(MakeOutChoice("Cùng thư mục file gốc", !isCustomOut, () =>
        {
            if (string.IsNullOrWhiteSpace(_s.ToolsOutputFolder)) return;
            _s.ToolsOutputFolder = "";
            _s.Save();
            RenderSection("tools");
        }));
        outModeWrap.Children.Add(MakeOutChoice("Thư mục riêng", isCustomOut, () =>
        {
            if (!isCustomOut) PickToolsFolder();
        }));
        outSp.Children.Add(outModeWrap);

        if (isCustomOut)
        {
            outPathTb.Text = _s.ToolsOutputFolder;
            outSp.Children.Add(outPathTb);
            var chgOut = MakeActionButton("Đổi thư mục…", PickToolsFolder);
            chgOut.Margin = new Thickness(0, 0, 8, 4);
            var openOut = MakeActionButton("Mở thư mục", () =>
            {
                try
                {
                    Directory.CreateDirectory(_s.ToolsOutputFolder);
                    Process.Start(new ProcessStartInfo("explorer.exe", _s.ToolsOutputFolder) { UseShellExecute = true });
                }
                catch { }
            });
            openOut.Margin = new Thickness(0, 0, 0, 4);
            outActions.Children.Add(chgOut);
            outActions.Children.Add(openOut);
            outSp.Children.Add(outActions);
        }

        outCard.Child = outSp;
        ContentHost.Children.Add(outCard);

        void AddCategoryGrid(string catTitle, string catKey, int cols = 3)
        {
            ContentHost.Children.Add(new TextBlock
            {
                Text = L.T(catTitle),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushOf("#9AA3B8"),
                Margin = new Thickness(2, 4, 0, 8),
            });

            var items = OfficeToolsService.Catalog.Where(t => t.Category == catKey).ToArray();
            var grid = new UniformGrid { Columns = cols, Margin = new Thickness(0, 0, 0, 10) };
            foreach (var tool in items)
            {
                var card = new Border
                {
                    Background = BrushOf("#151924"),
                    BorderBrush = BrushOf("#23293A"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(13),
                    Padding = new Thickness(13, 12, 13, 12),
                    Margin = new Thickness(0, 0, 8, 8),
                    Cursor = Cursors.Hand,
                };
                var row = new DockPanel();
                var iconBadge = new Border
                {
                    Width = 36,
                    Height = 36,
                    CornerRadius = new CornerRadius(10),
                    Background = BrushOf("#1E2538"),
                    Margin = new Thickness(0, 0, 11, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = tool.Icon,
                        FontFamily = (FontFamily)Application.Current.FindResource("IconFont"),
                        FontSize = 15,
                        Foreground = BrushOf(tool.AccentHex),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                    },
                };
                DockPanel.SetDock(iconBadge, Dock.Left);
                row.Children.Add(iconBadge);

                var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(new TextBlock { Text = L.T(tool.Title), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = InkBrush, TextWrapping = TextWrapping.Wrap });
                sp.Children.Add(new TextBlock { Text = L.T(tool.Subtitle), FontSize = 11, Foreground = BrushOf("#7E879A"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
                row.Children.Add(sp);
                card.Child = row;

                card.MouseEnter += (_, _) => { card.Background = BrushOf("#1B2130"); card.BorderBrush = BrushOf("#3A4664"); };
                card.MouseLeave += (_, _) => { card.Background = BrushOf("#151924"); card.BorderBrush = BrushOf("#23293A"); };

                var capturedId = tool.Id;
                card.MouseLeftButtonUp += async (_, _) =>
                {
                    if (tool.Category == "screen") WindowState = WindowState.Minimized;
                    await _main.RunToolFromHubAsync(capturedId, this, null, () => Dispatcher.BeginInvoke(() => RenderSection("tools")));
                };
                grid.Children.Add(card);
            }
            ContentHost.Children.Add(grid);
        }

        AddCategoryGrid("Chuyển đổi", "convert", 3);
        AddCategoryGrid("PDF & Nén file", "pdf", 3);
        AddCategoryGrid("Excel · Word · AI Tài liệu (PDF / PPT)", "office", 3);
        AddCategoryGrid("Tiện ích màn hình", "screen", 2);

        // Recent processed files section (matching Image 7 "Gần đây")
        ContentHost.Children.Add(new TextBlock
        {
            Text = L.T("Gần đây"),
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = BrushOf("#9AA3B8"),
            Margin = new Thickness(2, 4, 0, 8),
        });
        var recentCard = MakeCard();
        var recSp = new StackPanel();
        var validRecent = _s.RecentToolFiles.Where(p => File.Exists(p) || Directory.Exists(p)).Take(6).ToList();
        if (validRecent.Count == 0)
        {
            recSp.Children.Add(new TextBlock { Text = L.T("File bạn chuyển, gộp hay nén sẽ hiện ở đây."), FontSize = 12.5, Foreground = BrushOf("#7E879A") });
        }
        else
        {
            foreach (var path in validRecent)
            {
                var p = path;
                var rRow = new DockPanel { Margin = new Thickness(0, 3, 0, 3), Cursor = Cursors.Hand };
                var openBtn = MakeActionButton("Mở vị trí", () =>
                {
                    try
                    {
                        if (Directory.Exists(p)) Process.Start("explorer.exe", $"\"{p}\"");
                        else Process.Start("explorer.exe", $"/select,\"{p}\"");
                    }
                    catch { }
                });
                openBtn.MinHeight = 28;
                openBtn.Padding = new Thickness(12, 4, 12, 4);
                openBtn.Margin = new Thickness(8, 0, 0, 0);
                DockPanel.SetDock(openBtn, Dock.Right);
                rRow.Children.Add(openBtn);
                rRow.Children.Add(new TextBlock { Text = Path.GetFileName(p), FontSize = 12.5, FontWeight = FontWeights.Medium, Foreground = InkBrush, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                recSp.Children.Add(rRow);
            }
        }
        recentCard.Child = recSp;
        ContentHost.Children.Add(recentCard);
    }

    private async void HandleSmartDroppedFiles(string[] files)
    {
        var ext = Path.GetExtension(files[0]).ToLowerInvariant();
        string toolId = ext switch
        {
            ".jpg" or ".jpeg" or ".png" or ".webp" or ".bmp" => "img-to-pdf",
            ".pdf" => files.Length > 1 ? "pdf-merge" : "pdf-to-img",
            ".pptx" or ".ppt" => "ai-doc",
            ".docx" or ".doc" => "to-pdf",
            ".xlsx" or ".xls" or ".csv" => files.Length > 1 ? "excel-merge" : "to-pdf",
            ".zip" => "zip-unpack",
            _ => "zip-pack"
        };
        await _main.RunToolFromHubAsync(toolId, this, files, () => Dispatcher.BeginInvoke(() => RenderSection("tools")));
    }

    // ================================================================ 1. CHUNG (matching Images 4-5)

    private void BuildGeneral()
    {
        AddHeader("Chung", "Giao diện, ngôn ngữ, kết nối điện thoại và cách liuxinh khởi động.");

        // Phone QR banner card (matching Image 4)
        var phoneCard = new Border
        {
            Background = IsLight
                ? new LinearGradientBrush((Color)ColorConverter.ConvertFromString("#EFF6FF"), (Color)ColorConverter.ConvertFromString("#E2ECFF"), 0)
                : new LinearGradientBrush((Color)ColorConverter.ConvertFromString("#17223B"), (Color)ColorConverter.ConvertFromString("#131826"), 0),
            BorderBrush = BrushOf("#2D406E"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(18, 14, 18, 14),
            Margin = new Thickness(0, 0, 0, 14),
        };
        var phDock = new DockPanel();
        var qrBtn = MakeBlueButton("Hiện mã QR", () =>
        {
            Close();
            _main.OpenShareTabFromSettings();
        });
        DockPanel.SetDock(qrBtn, Dock.Right);
        phDock.Children.Add(qrBtn);

        var phIcon = new Border
        {
            Width = 44,
            Height = 44,
            CornerRadius = new CornerRadius(12),
            Background = BrushOf("#3B6AF6"),
            Margin = new Thickness(0, 0, 14, 0),
            Child = new TextBlock
            {
                Text = "\uE8EA",
                FontFamily = (FontFamily)Application.Current.FindResource("IconFont"),
                FontSize = 18,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        DockPanel.SetDock(phIcon, Dock.Left);
        phDock.Children.Add(phIcon);

        var phSp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        var phTitleRow = new StackPanel { Orientation = Orientation.Horizontal };
        phTitleRow.Children.Add(new TextBlock { Text = L.T("liuxinh trên điện thoại"), FontSize = 14, FontWeight = FontWeights.Bold, Foreground = InkBrush });
        phTitleRow.Children.Add(new Border
        {
            Background = BrushOf("#24427A"),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(6, 2, 6, 2),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = L.T("LAN 2 chiều"), FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = BrushOf("#93C5FD") },
        });
        phSp.Children.Add(phTitleRow);
        phSp.Children.Add(new TextBlock
        {
            Text = L.T("Quét mã QR cùng Wi-Fi để gửi file, ảnh và video tốc độ cao qua lại giữa điện thoại và PC không cần cáp."),
            FontSize = 11.5,
            Foreground = BrushOf("#9BA6BC"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 0, 0),
        });
        phDock.Children.Add(phSp);
        phoneCard.Child = phDock;
        ContentHost.Children.Add(phoneCard);

        var winThemes = new (string Val, string Label)[]
        {
            ("dark", "Giao diện tối"),
            ("light", "Giao diện sáng"),
        };
        AddChoiceCard("Giao diện cửa sổ Cài đặt & Công cụ", "Chuyển nhanh giữa nền tối (Dark) và nền sáng (Light)", winThemes, () => _s.SettingsLightTheme ? "light" : "dark", v =>
        {
            _s.SettingsLightTheme = v == "light";
            _s.Save();
            ApplyWindowTheme();
            RenderSection("general");
        });

        var autoLangCode = Loc.Resolve("");
        var autoLangName = Loc.Languages.FirstOrDefault(l => l.Code == autoLangCode).Name ?? "English";
        var langChoices = new List<(string Val, string Label)> { ("", L.F("Theo Windows ({0})", autoLangName)) };
        foreach (var l in Loc.Languages) langChoices.Add((l.Code, l.Name));
        AddChoiceCard("Ngôn ngữ thanh Island", "Đổi ngôn ngữ hiển thị trên thanh island (ứng dụng sẽ tự khởi động lại nhanh để áp dụng)", langChoices.ToArray(), () => _s.Language ?? "", v =>
        {
            bool needsRelaunch = Loc.Resolve(v) != Loc.Lang;
            if (needsRelaunch) Close();
            _main.SwitchLanguageFromSettings(v);
        });

        var fonts = new (string Val, string Label)[]
        {
            ("", "Hệ thống"),
            ("Noto Sans, Noto Sans SC, Noto Sans JP", "Noto Sans"),
            ("Noto Serif, Noto Serif SC, Noto Serif JP", "Noto Serif"),
            ("Bahnschrift", "Bahnschrift"),
            ("Georgia", "Georgia"),
            ("Cascadia Code", "Cascadia"),
        };
        AddChoiceCard("Phông chữ hiển thị", "Áp dụng cho toàn bộ thanh island", fonts, () => _s.Font, v =>
        {
            _s.Font = v;
            _s.Save();
            _main.ApplyFromSettingsWindow();
        });

        var scenes = new (string Val, string Label, string TopHex, string BotHex, string AccentHex)[]
        {
            ("", "Tối giản", "#181C26", "#10131B", "#6D9BFF"),
            ("spring", "Xuân", "#2B1E2A", "#1C241E", "#FF9EC4"),
            ("summer", "Hạ", "#162A3E", "#1A3D52", "#38BDF8"),
            ("autumn", "Thu", "#332018", "#1F1512", "#F59E0B"),
            ("winter", "Đông", "#192334", "#101622", "#BAE6FD"),
        };
        AddVisualThemeCard("Hiệu ứng hạt theo mùa", "Hạt hoa anh đào, sóng biển, lá thu hoặc tuyết rơi nhẹ trên đảo", scenes, () => _s.Scene ?? "", v =>
        {
            _s.Scene = v;
            _s.Save();
            _main.ApplyFromSettingsWindow(sceneChanged: true);
        }, seasonPreview: true);

        AddToggleGroup(
            ("Tự động kiểm tra cập nhật", "Tự kiểm tra phiên bản mới trên GitHub và thông báo khi có bản cập nhật.", () => _s.AutoUpdateCheck, v =>
            {
                _s.AutoUpdateCheck = v;
                _s.Save();
            }));

        // Feature overview list (matching Images 4-5 "Tính năng chính")
        ContentHost.Children.Add(new TextBlock { Text = L.T("Tính năng chính"), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = BrushOf("#7E879A"), Margin = new Thickness(2, 4, 0, 8) });
        var featCard = MakeCard();
        var featSp = new StackPanel();
        var feats = new (string Icon, string Name, string Desc)[]
        {
            ("\uE7F4", "Dynamic Island", "Nhạc, lời bài hát, thông báo, Task Manager và công cụ nhanh ở mép trên màn hình."),
            ("\uE8C8", "Lịch sử Clipboard & Dán nhanh", "Lưu chữ, ảnh (có xem trước phóng to), kéo thả ra ngoài và phân loại thư mục."),
            ("\uE72D", "Gửi & nhận file LAN", "Truyền file, ảnh, video 2 chiều trực tiếp giữa PC và điện thoại qua QR."),
            ("\uE821", "Công cụ văn phòng & AI tài liệu", "Chuyển, gộp, tách PDF, nén ảnh và đọc nội dung PDF/PPT gửi sang Agent AI."),
            ("\uE722", "Chụp & quay màn hình", "Chụp vùng chuẩn đa màn hình, OCR lấy chữ, quay MP4 chọn thiết bị âm thanh."),
            ("\uE716", "Bạn bè & Thú cưng", "Kết bạn bằng mã, gửi sticker biểu cảm và nuôi thú cưng ngay cạnh đảo."),
        };
        for (int i = 0; i < feats.Length; i++)
        {
            if (i > 0) featSp.Children.Add(new Border { Height = 1, Background = BrushOf("#202534"), Margin = new Thickness(0, 9, 0, 9) });
            var fRow = new DockPanel();
            var fIco = new Border
            {
                Width = 34,
                Height = 34,
                CornerRadius = new CornerRadius(9),
                Background = BrushOf("#1C2130"),
                Margin = new Thickness(0, 0, 12, 0),
                Child = new TextBlock { Text = feats[i].Icon, FontFamily = (FontFamily)Application.Current.FindResource("IconFont"), FontSize = 14, Foreground = BrushOf("#89B4FA"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            DockPanel.SetDock(fIco, Dock.Left);
            fRow.Children.Add(fIco);
            var fTxt = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            fTxt.Children.Add(new TextBlock { Text = L.T(feats[i].Name), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = InkBrush, TextWrapping = TextWrapping.Wrap });
            fTxt.Children.Add(new TextBlock { Text = L.T(feats[i].Desc), FontSize = 11.5, Foreground = BrushOf("#7E879A"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) });
            fRow.Children.Add(fTxt);
            featSp.Children.Add(fRow);
        }
        featCard.Child = featSp;
        ContentHost.Children.Add(featCard);

        ContentHost.Children.Add(new TextBlock { Text = L.T("Khởi động & Hệ thống"), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = BrushOf("#7E879A"), Margin = new Thickness(2, 4, 0, 8) });
        AddToggleGroup(
            ("Khởi động cùng Windows", "Chạy liuxinh ở nền khi bạn đăng nhập máy tính.", () => Autostart.IsEnabled, v =>
            {
                try { Autostart.Set(v); } catch { }
            }),
            ("Thông báo trên đảo", "Gom thông báo ứng dụng mới vào thẻ Notifications trên đảo.", () => _s.MirrorNotifications, v =>
            {
                _s.MirrorNotifications = v;
                _s.Save();
            }),
            ("Ẩn island khi chụp / chia sẻ màn hình", "Giữ thanh liuxinh không xuất hiện trong ảnh chụp, OBS, Zoom, Discord.", () => _s.CaptureHidden == true, v =>
            {
                _s.CaptureHidden = v;
                _s.Save();
                _main.ApplyFromSettingsWindow(captureChanged: true);
            }),
            ("Tự nhảy theo chuột giữa nhiều màn hình", "Di chuột sang màn hình nào, thanh island tự chuyển sang cạnh trên màn hình đó.", () => _s.FollowMonitor, v =>
            {
                _s.FollowMonitor = v;
                _s.Save();
            }));
    }

    // ================================================================ 2. DYNAMIC ISLAND (12 Real Effects + 18 Preset Skins + Custom)

    private void BuildIsland()
    {
        AddHeader("Dynamic Island", "Tùy chỉnh các khối tính năng, thanh thu gọn, kho Skin nền mẫu và 12 hiệu ứng viền sống động.");

        var allTabs = new (string Id, string Label)[]
        {
            ("TabHome", "Hiện tại"),
            ("TabMusic", "Nhạc"),
            ("TabAgent", "Agent"),
            ("TabShare", "Share LAN"),
            ("TabClip", "Clipboard"),
            ("TabNotes", "Ghi chú"),
            ("TabBookmark", "Bookmark"),
            ("TabFriends", "Bạn bè"),
            ("TabWeather", "Thời tiết"),
            ("TabTimer", "Hẹn giờ"),
            ("TabCalendar", "Lịch"),
            ("TabSystem", "Hệ thống"),
            ("TabWidgets", "Widget"),
            ("TabChat", "Web AI"),
        };

        var card = MakeCard();
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = L.T("Các khối hiển thị trên thanh island"), FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = InkBrush, TextWrapping = TextWrapping.Wrap });
        sp.Children.Add(new TextBlock { Text = L.T("Bấm để bật/tắt các khối bạn dùng thường xuyên."), FontSize = 12, Foreground = BrushOf("#7E879A"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 12) });

        var wrap = new WrapPanel();
        foreach (var (tabId, label) in allTabs)
        {
            bool locked = tabId == "TabHome";
            bool on = locked || !_s.HiddenTabs.Contains(tabId);
            var chip = MakePillToggle(label, on, locked, active =>
            {
                if (active) _s.HiddenTabs.Remove(tabId);
                else if (!_s.HiddenTabs.Contains(tabId)) _s.HiddenTabs.Add(tabId);
                _s.Save();
                _main.ApplyFromSettingsWindow(tabsChanged: true);
            });
            wrap.Children.Add(chip);
        }
        sp.Children.Add(wrap);
        card.Child = sp;
        ContentHost.Children.Add(card);

        // Compact pill display customization
        var pillCard = MakeCard();
        var pillSp = new StackPanel();
        pillSp.Children.Add(new TextBlock { Text = L.T("Hiển thị trên thanh thu gọn (Compact Pill)"), FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = InkBrush, TextWrapping = TextWrapping.Wrap });
        pillSp.Children.Add(new TextBlock { Text = L.T("Chọn thông tin hiện ở giữa và bên phải thanh đảo nhỏ khi đóng."), FontSize = 12, Foreground = BrushOf("#7E879A"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 12) });

        void AddChoiceRow(string title, (string Id, string Label)[] options, Func<string> get, Action<string> set)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var lbl = new TextBlock { Text = L.T(title), FontSize = 12.5, Foreground = BrushOf("#B8C0D2"), VerticalAlignment = VerticalAlignment.Center, Width = 116 };
            DockPanel.SetDock(lbl, Dock.Left);
            row.Children.Add(lbl);

            var pills = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            var btns = new List<(string Id, Border B, TextBlock T)>();
            void Refresh()
            {
                var cur = get();
                foreach (var (id, b, t) in btns)
                {
                    bool sel = string.Equals(id, cur, StringComparison.OrdinalIgnoreCase);
                    b.Background = BrushOf(sel ? "#23335A" : "#1B1F2B");
                    b.BorderBrush = BrushOf(sel ? "#4C7BF4" : "#272D3E");
                    t.Foreground = sel ? Brushes.White : BrushOf("#A8B0C2");
                }
            }
            foreach (var (id, label) in options)
            {
                var tb = new TextBlock { Text = L.T(label), FontSize = 12, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center };
                var b = new Border
                {
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(12, 5, 12, 5),
                    Margin = new Thickness(0, 0, 6, 4),
                    MinHeight = 30,
                    BorderThickness = new Thickness(1),
                    Cursor = Cursors.Hand,
                    Child = tb,
                };
                var capId = id;
                b.MouseLeftButtonUp += (_, _) =>
                {
                    set(capId);
                    _s.Save();
                    _main.ApplyFromSettingsWindow(pillChanged: true);
                    Refresh();
                };
                btns.Add((id, b, tb));
                pills.Children.Add(b);
            }
            Refresh();
            row.Children.Add(pills);
            pillSp.Children.Add(row);
        }

        AddChoiceRow("Ở giữa thanh:",
            [("time", "Giờ"), ("timedate", "Giờ & Ngày"), ("date", "Chỉ ngày"), ("none", "Ẩn")],
            () => _s.PillClock, v => _s.PillClock = v);

        AddChoiceRow("Bên phải thanh:",
            [("weather", "Thời tiết"), ("battery", "Pin (%)"), ("none", "Ẩn")],
            () => _s.PillRight, v => _s.PillRight = v);

        var clockRow = new DockPanel { Margin = new Thickness(0, 0, 0, 0) };
        var clockLbl = new TextBlock { Text = L.T("Đồng hồ:"), FontSize = 12.5, Foreground = BrushOf("#B8C0D2"), VerticalAlignment = VerticalAlignment.Center, Width = 116 };
        DockPanel.SetDock(clockLbl, Dock.Left);
        clockRow.Children.Add(clockLbl);
        var clockOpts = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        var p12 = MakePillToggle("Định dạng 12 giờ (AM/PM)", _s.Clock12, false, on =>
        {
            _s.Clock12 = on;
            _s.Save();
            _main.ApplyFromSettingsWindow(pillChanged: true);
        });
        p12.Margin = new Thickness(0, 0, 6, 4);
        p12.Padding = new Thickness(12, 5, 12, 5);
        p12.MinHeight = 30;
        var pSec = MakePillToggle("Hiện giây", _s.ClockSeconds, false, on =>
        {
            _s.ClockSeconds = on;
            _s.Save();
            _main.ApplyFromSettingsWindow(pillChanged: true);
        });
        pSec.Margin = new Thickness(0, 0, 6, 4);
        pSec.Padding = new Thickness(12, 5, 12, 5);
        pSec.MinHeight = 30;
        clockOpts.Children.Add(p12);
        clockOpts.Children.Add(pSec);
        clockRow.Children.Add(clockOpts);
        pillSp.Children.Add(clockRow);
        pillCard.Child = pillSp;
        ContentHost.Children.Add(pillCard);

        // ---- 12 REAL ANIMATED EFFECTS (matching Image 1) ----
        BuildEffectsCard();

        // ---- PRESET SKINS GALLERY + CUSTOM PHOTO (matching Image 2) ----
        BuildSkinsCard();

        AddChoiceCard("Chế độ hiển thị ảnh nền", "Chọn «Trọn ảnh» để hiển thị toàn bộ bức ảnh không bị cắt mất chi tiết",
            [("fill", "Trọn ảnh (Vừa khít khung)"), ("contain", "Trọn ảnh (Giữ tỉ lệ gốc)"), ("cover", "Lấp đầy (Cắt rìa)")],
            () => _s.PhotoFit ?? "fill",
            v =>
            {
                _s.PhotoFit = v;
                _s.Save();
                _main.RefreshPhotoOverlayFromSettings();
            });

        AddSliderCard("Vị trí khung nhìn ảnh (khi chọn Lấp đầy)", "Kéo để lấy phần Trên (0%), Giữa (50%) hoặc Dưới (100%) của bức ảnh", 0, 100, 5, () => _s.PhotoOffsetY, v =>
        {
            _s.PhotoOffsetY = v;
            _s.SaveSoon();
            _main.RefreshPhotoOverlayFromSettings();
        }, v => $"{v}%");

        AddSliderCard("Độ mờ ảnh nền", "Làm mờ (blur) ảnh nền/skin phía sau đảo để chữ nổi bật hơn (0 – 24 px)", 0, 24, 1, () => _s.PhotoBlur, v =>
        {
            _s.PhotoBlur = v;
            _s.SaveSoon();
            _main.RefreshPhotoBlurFromSettings();
        }, v => $"{v} px");

        AddSliderCard("Độ tối nền đảo", "Chỉnh độ tối lớp phủ nền phía sau chữ (10% – 85%)", 10, 85, 5, () => _s.PhotoDim, v =>
        {
            _s.PhotoDim = v;
            _s.SaveSoon();
            _main.RefreshPhotoOverlayFromSettings();
        }, v => $"{v}%");

        AddSliderCard("Độ đậm / mờ các khối", "Chỉnh độ đậm trong suốt của từng khối thẻ trên đảo (15% – 85%)", 15, 85, 5, () => _s.CardDim, v =>
        {
            _s.CardDim = v;
            _s.SaveSoon();
            _main.RefreshPhotoOverlayFromSettings();
        }, v => $"{v}%");

        AddSliderCard("Độ rộng thanh thu gọn", "Kéo dài hoặc thu ngắn chiều ngang của thanh đảo nhỏ (-40 px → +120 px)", -40, 120, 5, () => _s.PillExtra, v =>
        {
            _s.PillExtra = v;
            _s.SaveSoon();
            _main.ApplyFromSettingsWindow(pillChanged: true);
        }, v => v >= 0 ? $"+{v} px" : $"{v} px");

        AddSliderCard("Tỉ lệ kích thước island", "Phóng to hoặc thu gọn toàn bộ thanh (80% – 130%)", 80, 130, 5, () => _s.IslandScale, v =>
        {
            _s.IslandScale = v;
            _s.SaveSoon();
            _main.ApplyFromSettingsWindow(scaleChanged: true);
        }, v => $"{v}%");

        AddSliderCard("Độ bo góc", "Từ vuông nhẹ (0%) đến viên thuốc tròn (100%)", 0, 100, 5, () => _s.Roundness, v =>
        {
            _s.Roundness = v;
            _s.SaveSoon();
            _main.ApplyFromSettingsWindow();
        }, v => $"{v}%");

        AddToggleGroup(
            ("Ghim sát mép trên (Notch)", "Gắn liền island vào cạnh trên màn hình thay vì nổi lơ lửng.", () => _s.Docked, v =>
            {
                _s.Docked = v;
                _s.Save();
                _main.ApplyFromSettingsWindow(dockChanged: true);
            }),
            ("Khóa vị trí island", "Không cho kéo di chuyển thanh island bằng chuột.", () => _s.LockPosition, v =>
            {
                _s.LockPosition = v;
                _s.Save();
            }),
            ("Tự mở rộng khi rê chuột vào", "Tắt nếu bạn muốn chỉ bấm chuột trái mới mở island.", () => _s.ExpandOnHover, v =>
            {
                _s.ExpandOnHover = v;
                _s.Save();
            }));

        // Monitor picker
        var screens = System.Windows.Forms.Screen.AllScreens;
        if (screens.Length > 0)
        {
            var mCard = MakeCard();
            var mSp = new StackPanel();
            var mHead = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var alignBtn = MakeActionButton("Căn giữa lại đảo", () => _main.AlignIslandFromSettings());
            alignBtn.MinHeight = 32;
            alignBtn.Padding = new Thickness(14, 6, 14, 6);
            alignBtn.Margin = new Thickness(0);
            DockPanel.SetDock(alignBtn, Dock.Right);
            mHead.Children.Add(alignBtn);
            var mTitleSp = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
            mTitleSp.Children.Add(new TextBlock { Text = L.T("Màn hình hiển thị đảo"), FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = InkBrush, TextWrapping = TextWrapping.Wrap });
            mTitleSp.Children.Add(new TextBlock { Text = L.T("Bấm vào màn hình muốn đặt thanh island (tự căn giữa cạnh trên)."), FontSize = 11.5, Foreground = BrushOf("#7E879A"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            mHead.Children.Add(mTitleSp);
            mSp.Children.Add(mHead);

            var mWrap = new WrapPanel();
            var mBoxes = new List<(System.Windows.Forms.Screen Scr, Border Box)>();
            for (int i = 0; i < screens.Length; i++)
            {
                var scr = screens[i];
                var idx = i + 1;
                var inner = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                inner.Children.Add(new TextBlock { Text = $"{idx}", FontSize = 16, FontWeight = FontWeights.Bold, Foreground = InkBrush, HorizontalAlignment = HorizontalAlignment.Center });
                inner.Children.Add(new TextBlock
                {
                    Text = $"{scr.Bounds.Width}×{scr.Bounds.Height}" + (scr.Primary ? L.T(" (chính)") : ""),
                    FontSize = 10.5,
                    Foreground = BrushOf("#8992A6"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 2, 0, 0),
                });
                var mBox = new Border
                {
                    Width = 136,
                    Height = 62,
                    CornerRadius = new CornerRadius(10),
                    Background = BrushOf("#1B1F2B"),
                    BorderBrush = BrushOf(scr.Primary ? "#4C7BF4" : "#272D3E"),
                    BorderThickness = new Thickness(scr.Primary ? 1.5 : 1),
                    Margin = new Thickness(0, 0, 10, 4),
                    Cursor = Cursors.Hand,
                    Child = inner,
                };
                mBoxes.Add((scr, mBox));
                mBox.MouseLeftButtonUp += (_, _) =>
                {
                    _main.MoveIslandToScreen(scr);
                    foreach (var (sItem, bItem) in mBoxes)
                    {
                        bool sel = sItem.DeviceName == scr.DeviceName;
                        bItem.BorderBrush = BrushOf(sel ? "#4C7BF4" : "#272D3E");
                        bItem.BorderThickness = new Thickness(sel ? 2 : 1);
                        bItem.Background = BrushOf(sel ? "#1A2238" : "#1B1F2B");
                    }
                };
                mWrap.Children.Add(mBox);
            }
            mSp.Children.Add(mWrap);
            mCard.Child = mSp;
            ContentHost.Children.Add(mCard);
        }
    }

    private void BuildEffectsCard()
    {
        var fxCard = MakeCard();
        var fxSp = new StackPanel();

        // Top row: Màu theme + Theo skin | Theo ảnh bìa toggle (matching Image 1)
        var topDock = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var modePillWrap = new Border
        {
            Background = BrushOf("#10131C"),
            BorderBrush = BrushOf("#252C3E"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(3),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var modeRow = new StackPanel { Orientation = Orientation.Horizontal };
        var btnSkin = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 5, 12, 5), Cursor = Cursors.Hand };
        var txtSkin = new TextBlock { Text = L.T("● Theo skin"), FontSize = 11.5, FontWeight = FontWeights.SemiBold };
        btnSkin.Child = txtSkin;
        var btnAlbum = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 5, 12, 5), Cursor = Cursors.Hand };
        var txtAlbum = new TextBlock { Text = L.T("♫ Theo ảnh bìa"), FontSize = 11.5, FontWeight = FontWeights.SemiBold };
        btnAlbum.Child = txtAlbum;

        void PaintColorMode()
        {
            bool album = _s.EffectUseAlbumColor;
            btnSkin.Background = BrushOf(!album ? "#3366EE" : "#00000000");
            txtSkin.Foreground = !album ? Brushes.White : BrushOf("#9AA3B8");
            btnAlbum.Background = BrushOf(album ? "#3366EE" : "#00000000");
            txtAlbum.Foreground = album ? Brushes.White : BrushOf("#9AA3B8");
        }
        btnSkin.MouseLeftButtonUp += (_, _) => { _s.EffectUseAlbumColor = false; _s.Save(); PaintColorMode(); _main.ApplyFromSettingsWindow(fxChanged: true); };
        btnAlbum.MouseLeftButtonUp += (_, _) => { _s.EffectUseAlbumColor = true; _s.Save(); PaintColorMode(); _main.ApplyFromSettingsWindow(fxChanged: true); };
        PaintColorMode();
        modeRow.Children.Add(btnSkin);
        modeRow.Children.Add(btnAlbum);
        modePillWrap.Child = modeRow;
        DockPanel.SetDock(modePillWrap, Dock.Right);
        topDock.Children.Add(modePillWrap);

        var mTitle = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        mTitle.Children.Add(new TextBlock { Text = L.T("Màu & Hiệu ứng viền đảo (12 hiệu ứng chạy thật)"), FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = InkBrush, TextWrapping = TextWrapping.Wrap });
        mTitle.Children.Add(new TextBlock { Text = L.T("Chạy sống động quanh viền cả lúc thu gọn lẫn khi mở rộng đảo."), FontSize = 11.5, Foreground = BrushOf("#7E879A"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        topDock.Children.Add(mTitle);
        fxSp.Children.Add(topDock);

        var grid = new UniformGrid { Columns = 4 };
        var fxBoxes = new List<(string Id, Border Box, TextBlock NameTb)>();
        _fxPreviews.Clear();
        _fxDots.Clear();

        void RefreshFx()
        {
            string cur = _s.IslandEffect ?? "neon";
            foreach (var (id, b, tb) in fxBoxes)
            {
                bool sel = string.Equals(id, cur, StringComparison.OrdinalIgnoreCase);
                b.BorderBrush = BrushOf(sel ? "#4C7BF4" : "#252B3D");
                b.BorderThickness = new Thickness(sel ? 2 : 1);
                b.Background = BrushOf(sel ? "#1B2338" : "#181C27");
                tb.Foreground = sel ? (IsLight ? RawBrush("#1D4ED8") : Brushes.White) : BrushOf("#D2D8E6");
            }
        }

        foreach (var (id, name, sub, dual) in IslandEffectView.AllEffects)
        {
            var pillMock = BuildMiniEffectMockup(id, out var previewItem);
            _fxPreviews.Add(previewItem);
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 8, 0, 1) };
            var nameTb = new TextBlock { Text = name, FontSize = 12, FontWeight = FontWeights.SemiBold };
            titleRow.Children.Add(nameTb);
            if (dual)
            {
                var d1 = new System.Windows.Shapes.Ellipse { Width = 6, Height = 6, Fill = BrushOf("#38BDF8"), Margin = new Thickness(5, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center };
                var d2 = new System.Windows.Shapes.Ellipse { Width = 6, Height = 6, Fill = BrushOf("#A855F7"), VerticalAlignment = VerticalAlignment.Center };
                titleRow.Children.Add(d1);
                titleRow.Children.Add(d2);
                _fxDots.Add((d1, d2));
            }

            var subTb = new TextBlock { Text = sub, FontSize = 10.5, Foreground = BrushOf("#7E879A"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 0, 0) };
            var inner = new StackPanel();
            inner.Children.Add(pillMock);
            inner.Children.Add(titleRow);
            inner.Children.Add(subTb);

            var box = new Border
            {
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(9, 9, 9, 8),
                Margin = new Thickness(0, 0, 7, 7),
                Cursor = Cursors.Hand,
                Child = inner,
            };
            var capId = id;
            box.MouseLeftButtonUp += (_, _) =>
            {
                _s.IslandEffect = capId;
                _s.Save();
                RefreshFx();
                _main.ApplyFromSettingsWindow(fxChanged: true);
            };
            fxBoxes.Add((id, box, nameTb));
            grid.Children.Add(box);
        }
        RefreshFx();
        fxSp.Children.Add(grid);
        fxCard.Child = fxSp;
        ContentHost.Children.Add(fxCard);
        StartFxPreview();
    }

    private void StartFxPreview()
    {
        StopFxPreviewTimer();
        _lastFxBackdrop = default;
        _fxPreviewAt = DateTime.Now;
        if (_fxPreviews.Count > 0)
        {
            UpdateFxPreviewBackdrop();
            StepFxPreviews();
        }
        _fxPreviewTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(50),
        };
        _fxPreviewTimer.Tick += (_, _) => StepFxPreviews();
        _fxPreviewTimer.Start();
    }

    private void StopFxPreviewTimer()
    {
        if (_fxPreviewTimer != null)
        {
            _fxPreviewTimer.Stop();
            _fxPreviewTimer = null;
        }
    }

    private readonly List<SeasonView> _seasonPreviews = [];
    private System.Windows.Threading.DispatcherTimer? _seasonPreviewTimer;

    private void StopSeasonPreview()
    {
        if (_seasonPreviewTimer != null)
        {
            _seasonPreviewTimer.Stop();
            _seasonPreviewTimer = null;
        }
        _seasonPreviews.Clear();
    }

    private void StopFxPreview()
    {
        StopFxPreviewTimer();
        StopSeasonPreview();
        _fxPreviews.Clear();
        _fxDots.Clear();
        _lastFxBackdrop = default;
    }

    private void UpdateFxPreviewBackdrop()
    {
        var (photo, dim, baseCol, albumCol, albumArt) = _main.GetIslandBackdropForPreview();
        bool useAlbum = _s.EffectUseAlbumColor;
        var key = (photo, dim, baseCol, useAlbum, albumCol, albumArt);
        if (Equals(key, _lastFxBackdrop)) return;
        _lastFxBackdrop = key;

        Brush pillBg;
        Brush scrimBg;
        if (photo != null)
        {
            var imgBrush = new ImageBrush(photo) { Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Center };
            if (imgBrush.CanFreeze) imgBrush.Freeze();
            pillBg = imgBrush;

            byte dimA = (byte)Math.Round(Math.Clamp(dim, 0.1, 0.85) * 255);
            if (useAlbum && albumCol is Color ac)
            {
                var topCol = Color.FromArgb(dimA, 0x06, 0x08, 0x0E);
                var botCol = Color.FromArgb((byte)Math.Min(255, dimA + 18), (byte)(ac.R / 4), (byte)(ac.G / 4), (byte)(ac.B / 4));
                var g = new LinearGradientBrush(topCol, botCol, 90);
                g.Freeze();
                scrimBg = g;
            }
            else
            {
                var sb = new SolidColorBrush(Color.FromArgb(dimA, 0x06, 0x08, 0x0E));
                sb.Freeze();
                scrimBg = sb;
            }
        }
        else
        {
            if (useAlbum && albumCol is Color ac)
            {
                // Blend album tint subtly at bottom like the real Island aura over its base theme colour
                Color blend = Color.FromRgb(
                    (byte)Math.Clamp(baseCol.R * 0.65 + ac.R * 0.35, 0, 255),
                    (byte)Math.Clamp(baseCol.G * 0.65 + ac.G * 0.35, 0, 255),
                    (byte)Math.Clamp(baseCol.B * 0.65 + ac.B * 0.35, 0, 255));
                var g = new LinearGradientBrush(baseCol, blend, 90);
                g.Freeze();
                pillBg = g;
            }
            else
            {
                var sb = new SolidColorBrush(baseCol);
                sb.Freeze();
                pillBg = sb;
            }
            scrimBg = Brushes.Transparent;
        }

        Brush artBg;
        if (albumArt != null)
        {
            var ab = new ImageBrush(albumArt) { Stretch = Stretch.UniformToFill };
            if (ab.CanFreeze) ab.Freeze();
            artBg = ab;
        }
        else
        {
            var (c1, c2) = _main.GetEffectColors();
            var ab = new LinearGradientBrush(c1, c2, 45);
            ab.Freeze();
            artBg = ab;
        }

        foreach (var item in _fxPreviews)
        {
            item.Pill.Background = pillBg;
            item.Scrim.Background = scrimBg;
            item.MiniArt.Background = artBg;
        }
    }

    private void StepFxPreviews()
    {
        if (_fxPreviews.Count == 0 || !IsVisible || WindowState == WindowState.Minimized) return;
        var now = DateTime.Now;
        double dt = Math.Clamp((now - _fxPreviewAt).TotalSeconds, 0.01, 0.1);
        _fxPreviewAt = now;
        _fxPreviewClock += dt;

        UpdateFxPreviewBackdrop();

        var (c1, c2) = _main.GetEffectColors();
        if (_lastFxDotColors != (c1, c2))
        {
            _lastFxDotColors = (c1, c2);
            var dotB1 = new SolidColorBrush(c1);
            var dotB2 = new SolidColorBrush(c2);
            dotB1.Freeze();
            dotB2.Freeze();
            foreach (var (d1, d2) in _fxDots)
            {
                d1.Fill = dotB1;
                d2.Fill = dotB2;
            }
        }

        var (livePeak, liveBands, hasAudio) = _main.GetLiveAudioForPreview();
        double peak;
        float[] bands;
        if (hasAudio)
        {
            peak = livePeak;
            if (liveBands != null && liveBands.Length >= 24)
            {
                bands = liveBands;
            }
            else
            {
                for (int i = 0; i < _demoBands.Length; i++)
                {
                    double env = 0.45 + 0.55 * Math.Abs(Math.Sin(_fxPreviewClock * (5.0 + i * 0.35) + i * 0.6));
                    _demoBands[i] = (float)Math.Clamp(peak * 1.35 * env, 0, 1);
                }
                bands = _demoBands;
            }
        }
        else
        {
            // Simulated ~118 BPM rhythmic groove when silent so previews always demonstrate beat motion
            double beatCycle = (_fxPreviewClock * 1.96) % 1.0;
            double kick = Math.Pow(Math.Max(0, 1.0 - beatCycle * 3.1), 2.2);
            double offbeat = Math.Pow(Math.Max(0, 1.0 - Math.Abs(beatCycle - 0.5) * 4.5), 2.0);
            peak = Math.Clamp(0.18 + kick * 0.65 + offbeat * 0.28, 0, 1);
            for (int i = 0; i < _demoBands.Length; i++)
            {
                double norm = i / (double)(_demoBands.Length - 1);
                double bassWeight = Math.Exp(-norm * 3.2) * kick;
                double midWeight = Math.Exp(-Math.Pow((norm - 0.45) * 3.2, 2)) * (0.25 + 0.55 * offbeat);
                double highWeight = norm * (0.2 + 0.45 * Math.Abs(Math.Sin(_fxPreviewClock * 7.8 + i * 0.9)));
                _demoBands[i] = (float)Math.Clamp(0.10 + bassWeight * 0.85 + midWeight * 0.65 + highWeight * 0.55, 0, 1);
            }
            bands = _demoBands;
        }

        foreach (var item in _fxPreviews)
        {
            if (item.Fx.Kind == "none") continue;
            item.Fx.SetColors(c1, c2);
            item.Fx.Step(dt, peak, 15, bands);
        }
    }

    private static Border BuildMiniEffectMockup(string id, out FxPreviewItem previewItem)
    {
        var pill = new Border
        {
            Height = 30,
            CornerRadius = new CornerRadius(15),
            Background = RawBrush("#0A0D14"),
            BorderBrush = RawBrush(id == "none" ? "#262C3C" : "#1F2637"),
            BorderThickness = new Thickness(1),
            ClipToBounds = true,
        };

        var host = new Grid();
        var scrim = new Border { Background = Brushes.Transparent, CornerRadius = new CornerRadius(14) };
        host.Children.Add(scrim);

        var miniArt = new Border
        {
            Width = 14,
            Height = 14,
            CornerRadius = new CornerRadius(5),
            Background = new LinearGradientBrush((Color)ColorConverter.ConvertFromString("#FB923C"), (Color)ColorConverter.ConvertFromString("#EC4899"), 45),
            VerticalAlignment = VerticalAlignment.Center,
        };

        var dp = new DockPanel { Margin = new Thickness(7, 0, 8, 0), Opacity = id is "eq" or "vu" or "wave" or "heartbeat" ? 0.68 : 0.92 };
        dp.Children.Add(miniArt);
        var rightDot = new Border
        {
            Width = 10,
            Height = 4.5,
            CornerRadius = new CornerRadius(2.25),
            Background = RawBrush("#64748B"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        DockPanel.SetDock(rightDot, Dock.Right);
        dp.Children.Add(rightDot);
        dp.Children.Add(new Border
        {
            Width = 34,
            Height = 3.5,
            CornerRadius = new CornerRadius(2),
            Background = RawBrush("#88FFFFFF"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        });
        host.Children.Add(dp);

        var fxView = new IslandEffectView
        {
            Kind = id,
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        host.Children.Add(fxView);

        pill.Child = host;
        previewItem = new FxPreviewItem(fxView, pill, scrim, miniArt);
        return pill;
    }

    private void BuildSkinsCard()
    {
        var skinCard = MakeCard();
        var skinSp = new StackPanel();

        var topDock = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var pickBtn = MakeActionButton("Chọn ảnh riêng…", () =>
        {
            _main.PickIslandPhotoFromSettings(this);
            RenderSection("island");
        });
        pickBtn.MinHeight = 32;
        pickBtn.Padding = new Thickness(14, 6, 14, 6);
        pickBtn.Margin = new Thickness(0, 0, 6, 0);
        var rmBtn = MakeActionButton("Xóa ảnh", () =>
        {
            _main.RemoveIslandPhotoFromSettings();
            _main.ApplySkinPresetFromSettings("");
            RenderSection("island");
        });
        rmBtn.MinHeight = 32;
        rmBtn.Padding = new Thickness(14, 6, 14, 6);
        rmBtn.Margin = new Thickness(0);
        btnRow.Children.Add(pickBtn);
        btnRow.Children.Add(rmBtn);
        DockPanel.SetDock(btnRow, Dock.Right);
        topDock.Children.Add(btnRow);

        var tSp = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        tSp.Children.Add(new TextBlock { Text = L.T("Kho Skin & Hình nền cho đảo"), FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = InkBrush, TextWrapping = TextWrapping.Wrap });
        string StatusText() => !string.IsNullOrEmpty(_s.SkinPreset)
            ? L.F("Đang dùng chủ đề: {0} (tự phối màu đảo & viền)", SkinPresets.Find(_s.SkinPreset)?.Name)
            : _s.IslandPhoto ? L.T("Đang dùng ảnh nền riêng từ máy của bạn")
            : L.T("Đang dùng nền màu trơn");
        var statusTb = new TextBlock { Text = StatusText(), FontSize = 11.5, Foreground = BrushOf("#60A5FA"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        tSp.Children.Add(statusTb);
        topDock.Children.Add(tSp);
        skinSp.Children.Add(topDock);

        var allBoxes = new List<(string Id, Border Box)>();
        void RefreshSkinSel()
        {
            string cur = _s.SkinPreset ?? "";
            statusTb.Text = StatusText();
            foreach (var (id, b) in allBoxes)
            {
                bool sel = string.IsNullOrEmpty(id)
                    ? (string.IsNullOrEmpty(cur) && !_s.IslandPhoto)
                    : string.Equals(id, cur, StringComparison.OrdinalIgnoreCase);
                b.BorderBrush = BrushOf(sel ? "#4C7BF4" : "#252B3D");
                b.BorderThickness = new Thickness(sel ? 2 : 1);
                b.Background = BrushOf(sel ? "#1B2338" : "#181C27");
            }
        }

        Border MakeSkinTile(string id, string label, string sub, Brush fillBrush, string dotA, string dotB)
        {
            var pill = new Border
            {
                Height = 56,
                CornerRadius = new CornerRadius(9),
                Background = fillBrush,
                ClipToBounds = true,
                Padding = new Thickness(7, 6, 7, 6),
            };
            var miniPill = new Border
            {
                Height = 14,
                CornerRadius = new CornerRadius(7),
                Background = RawBrush("#AA0B0E16"),
                BorderBrush = RawBrush(dotA),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Padding = new Thickness(6, 0, 6, 0),
                Child = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new System.Windows.Shapes.Ellipse { Width = 5, Height = 5, Fill = RawBrush(dotA), Margin = new Thickness(0, 0, 5, 0) },
                        new Border { Width = 22, Height = 3, CornerRadius = new CornerRadius(1.5), Background = RawBrush("#DDFFFFFF") },
                    },
                },
            };
            pill.Child = miniPill;

            var inner = new StackPanel();
            inner.Children.Add(pill);
            inner.Children.Add(new TextBlock { Text = label, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = InkBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 7, 0, 2) });
            var subRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 0, 0, 0) };
            subRow.Children.Add(new System.Windows.Shapes.Ellipse { Width = 6, Height = 6, Fill = BrushOf(dotA), Margin = new Thickness(0, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center });
            subRow.Children.Add(new System.Windows.Shapes.Ellipse { Width = 6, Height = 6, Fill = BrushOf(dotB), Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center });
            subRow.Children.Add(new TextBlock { Text = sub, FontSize = 10, Foreground = BrushOf("#8992A6"), TextWrapping = TextWrapping.Wrap });
            inner.Children.Add(subRow);

            var box = new Border
            {
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(8, 8, 8, 7),
                Margin = new Thickness(0, 0, 7, 7),
                Cursor = Cursors.Hand,
                Child = inner,
            };
            var cap = id;
            box.MouseLeftButtonUp += (_, _) =>
            {
                if (string.IsNullOrEmpty(cap)) _main.RemoveIslandPhotoFromSettings();
                _main.ApplySkinPresetFromSettings(cap);
                RefreshSkinSel();
            };
            allBoxes.Add((id, box));
            return box;
        }

        void AddSkinGroup(string groupTitle, SkinPresets.Preset[] items, bool includePlain = false)
        {
            skinSp.Children.Add(new TextBlock { Text = L.T(groupTitle), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = BrushOf("#9AA3B8"), Margin = new Thickness(2, 8, 0, 6) });
            var ug = new UniformGrid { Columns = 4 };
            if (includePlain)
                ug.Children.Add(MakeSkinTile("", L.T("Không dùng"), L.T("Đảo màu trơn"), BrushOf("#0C0E14"), "#475569", "#94A3B8"));
            foreach (var p in items)
            {
                var bgBrush = new ImageBrush(SkinPresets.Render(p, decodeWidth: 220)) { Stretch = Stretch.UniformToFill };
                bgBrush.Freeze();
                ug.Children.Add(MakeSkinTile(p.Id, p.Name, L.T("Wallpaper · Phối màu"), bgBrush, p.AccentA, p.AccentB));
            }
            skinSp.Children.Add(ug);
        }

        AddSkinGroup("Phong cảnh", SkinPresets.All.Where(x => x.Category == "landscape").ToArray(), includePlain: true);
        AddSkinGroup("Mộng mơ & Hoàng hôn", SkinPresets.All.Where(x => x.Category == "dream").ToArray());
        AddSkinGroup("Nền tối (Dark Art)", SkinPresets.All.Where(x => x.Category == "dark").ToArray());

        RefreshSkinSel();
        skinCard.Child = skinSp;
        ContentHost.Children.Add(skinCard);
    }

    // ================================================================ 3. THÚ CƯNG

    private void BuildPets()
    {
        AddHeader("Thú cưng", "Vòng tròn thú cưng tách cạnh thanh đảo, tự hòa giọt khi mở rộng và đồng hành theo nhạc/tác vụ.");

        void OpenStudio(CustomPetModel? existing = null)
        {
            var dlg = new CustomPetStudioWindow(existing) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                _main.ApplyFromSettingsWindow(petChanged: true);
                RenderSection("pets");
            }
        }

        // Custom Pet Studio Banner Card
        var studioCard = new Border
        {
            Background = IsLight
                ? new LinearGradientBrush((Color)ColorConverter.ConvertFromString("#EFF6FF"), (Color)ColorConverter.ConvertFromString("#F3E8FF"), 0)
                : new LinearGradientBrush((Color)ColorConverter.ConvertFromString("#18213A"), (Color)ColorConverter.ConvertFromString("#1C1630"), 0),
            BorderBrush = BrushOf("#334477"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(18, 14, 18, 14),
            Margin = new Thickness(0, 0, 0, 14),
        };
        var stDock = new DockPanel();
        var createBtn = MakeBlueButton("+ Tạo / Cắt ghép Pet từ ảnh", () => OpenStudio(null));
        createBtn.Margin = new Thickness(12, 0, 0, 0);
        DockPanel.SetDock(createBtn, Dock.Right);
        stDock.Children.Add(createBtn);

        var stIcon = new Border
        {
            Width = 42,
            Height = 42,
            CornerRadius = new CornerRadius(12),
            Background = BrushOf("#2D406E"),
            Margin = new Thickness(0, 0, 14, 0),
            Child = new TextBlock
            {
                Text = "\uEB9F",
                FontFamily = (FontFamily)Application.Current.FindResource("IconFont"),
                FontSize = 18,
                Foreground = BrushOf("#93C5FD"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        DockPanel.SetDock(stIcon, Dock.Left);
        stDock.Children.Add(stIcon);

        var stTxt = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var stTitleRow = new StackPanel { Orientation = Orientation.Horizontal };
        stTitleRow.Children.Add(new TextBlock { Text = L.T("Pet Studio · Tự cắt ghép nhân vật"), FontSize = 14, FontWeight = FontWeights.Bold, Foreground = InkBrush });
        stTitleRow.Children.Add(new Border
        {
            Background = BrushOf("#24427A"),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(6, 2, 6, 2),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = L.T("Mới"), FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = BrushOf("#93C5FD") },
        });
        stTxt.Children.Add(stTitleRow);
        stTxt.Children.Add(new TextBlock
        {
            Text = L.T("Import ảnh bất kỳ (PNG/JPG/WebP hoặc Ctrl+V), tự tách nền, cắt Đầu/Thân lắc lư riêng và gắn mắt/phụ kiện sống động."),
            FontSize = 11.5,
            Foreground = BrushOf("#9BA6BC"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 0, 0),
        });
        stDock.Children.Add(stTxt);
        studioCard.Child = stDock;
        ContentHost.Children.Add(studioCard);

        var cards = new List<(string Id, Border Box, CharacterView View)>();
        Action? refreshCustomMotion = null;

        void RefreshSelection()
        {
            foreach (var (pid, box, _) in cards)
            {
                bool sel = string.Equals(_s.Character, pid, StringComparison.OrdinalIgnoreCase);
                box.SetResourceReference(Border.BorderBrushProperty, sel ? "SetNavActiveBorder" : "SetCardBorder");
                box.BorderThickness = new Thickness(sel ? 2 : 1);
                box.SetResourceReference(Border.BackgroundProperty, sel ? "SetNavActiveBg" : "SetBtnBg");
            }
            refreshCustomMotion?.Invoke();
        }

        // Custom Pets section (when created)
        if (_s.CustomPets.Count > 0)
        {
            var customCard = MakeCard();
            var customSp = new StackPanel();
            var cHdr = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            cHdr.Children.Add(new TextBlock { Text = L.F("Thú cưng tự tạo ({0} model)", _s.CustomPets.Count), FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = InkBrush, TextWrapping = TextWrapping.Wrap });
            customSp.Children.Add(cHdr);

            var cGrid = new WrapPanel();
            foreach (var cp in _s.CustomPets.ToList())
            {
                var model = cp;
                string pid = CustomPetStore.Prefix + model.Id;
                var box = new Border { Width = 118, MinHeight = 106, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 8, 8), Cursor = Cursors.Hand, Padding = new Thickness(8, 8, 8, 8) };
                var inner = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                var chView = new CharacterView { Placeholder = true, Kind = pid, Width = 42, Height = 34, HorizontalAlignment = HorizontalAlignment.Center };
                inner.Children.Add(chView);
                var lbl = new TextBlock { Text = model.Name, FontSize = 11.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 5, 0, 4), TextWrapping = TextWrapping.Wrap, MaxWidth = 100 };
                lbl.SetResourceReference(TextBlock.ForegroundProperty, "SetHeadingText");
                inner.Children.Add(lbl);

                var actRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
                var editChip = new Border { CornerRadius = new CornerRadius(6), Background = BrushOf("#20283C"), Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(0, 0, 4, 0), Cursor = Cursors.Hand };
                editChip.Child = new TextBlock { Text = L.T("Sửa"), FontSize = 10.5, FontWeight = FontWeights.Medium, Foreground = BrushOf("#93C5FD") };
                editChip.MouseLeftButtonUp += (_, e) => { e.Handled = true; OpenStudio(model); };

                var delChip = new Border { CornerRadius = new CornerRadius(6), Background = BrushOf("#2A1D26"), Padding = new Thickness(7, 2, 7, 2), Cursor = Cursors.Hand };
                delChip.Child = new TextBlock { Text = L.T("Xóa"), FontSize = 10.5, FontWeight = FontWeights.Medium, Foreground = BrushOf("#FCA5A5") };
                delChip.MouseLeftButtonUp += (_, e) =>
                {
                    e.Handled = true;
                    CustomPetStore.DeletePet(model);
                    _main.ApplyFromSettingsWindow(petChanged: true);
                    RenderSection("pets");
                };
                actRow.Children.Add(editChip);
                actRow.Children.Add(delChip);
                inner.Children.Add(actRow);
                box.Child = inner;

                box.MouseLeftButtonUp += (_, _) =>
                {
                    _s.Character = pid;
                    _s.PetEnabled = true;
                    _s.Save();
                    RefreshSelection();
                    _main.ApplyFromSettingsWindow(petChanged: true);
                };
                cards.Add((pid, box, chView));
                cGrid.Children.Add(box);
            }
            customSp.Children.Add(cGrid);

            var customMotionPanel = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            customMotionPanel.Children.Add(new TextBlock
            {
                Text = L.T("Kiểu chuyển động riêng (cho model tự tạo đang chọn)"),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = InkBrush,
                Margin = new Thickness(0, 0, 0, 6),
            });
            var customMotionRow = new WrapPanel();
            var customMotionChips = new List<(string Id, Border Chip, TextBlock Label)>();

            void RefreshCustomMotion()
            {
                var activeModel = CustomPetStore.Find(_s.Character);
                customMotionPanel.Visibility = activeModel != null ? Visibility.Visible : Visibility.Collapsed;
                string curStyle = activeModel?.MotionStyle ?? "bouncy";
                foreach (var (mid, mchip, mlbl) in customMotionChips)
                {
                    bool sel = string.Equals(mid, curStyle, StringComparison.OrdinalIgnoreCase);
                    mchip.SetResourceReference(Border.BorderBrushProperty, sel ? "SetNavActiveBorder" : "SetCardBorder");
                    mchip.SetResourceReference(Border.BackgroundProperty, sel ? "SetNavActiveBg" : "SetBtnBg");
                    mlbl.Foreground = sel ? (IsLight ? RawBrush("#1D4ED8") : Brushes.White) : BrushOf("#9CA3AF");
                }
            }

            foreach (var (mid, mlabel) in new[] { ("bouncy", "Nhún vui tươi"), ("float", "Lơ lửng êm"), ("bass", "Đập theo Bass") })
            {
                var lbl = new TextBlock { Text = L.T(mlabel), FontSize = 12, FontWeight = FontWeights.SemiBold };
                var chip = new Border
                {
                    CornerRadius = new CornerRadius(10),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(12, 6, 12, 6),
                    Margin = new Thickness(0, 0, 8, 6),
                    Cursor = Cursors.Hand,
                    Child = lbl,
                };
                var capId = mid;
                chip.MouseLeftButtonUp += (_, _) =>
                {
                    var activeModel = CustomPetStore.Find(_s.Character);
                    if (activeModel == null) return;
                    activeModel.MotionStyle = capId;
                    _s.Save();
                    RefreshCustomMotion();
                    _main.ApplyFromSettingsWindow(petChanged: true);
                    foreach (var (cid, _, cv) in cards)
                        if (string.Equals(cid, _s.Character, StringComparison.OrdinalIgnoreCase)) cv.InvalidateVisual();
                };
                customMotionChips.Add((mid, chip, lbl));
                customMotionRow.Children.Add(chip);
            }
            customMotionPanel.Children.Add(customMotionRow);
            refreshCustomMotion = RefreshCustomMotion;
            RefreshCustomMotion();
            customSp.Children.Add(customMotionPanel);

            customCard.Child = customSp;
            ContentHost.Children.Add(customCard);
        }

        var card = MakeCard();
        var sp = new StackPanel();
        var hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        var hint = new TextBlock { Text = L.T("Miễn phí toàn bộ trên liuxinh"), FontSize = 11.5, Foreground = BrushOf("#7E879A"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        DockPanel.SetDock(hint, Dock.Right);
        hdr.Children.Add(hint);
        hdr.Children.Add(new TextBlock { Text = L.F("Chọn thú cưng có sẵn ({0} nhân vật)", CharacterView.All.Length - 1), FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = InkBrush, TextWrapping = TextWrapping.Wrap });
        sp.Children.Add(hdr);

        var grid = new WrapPanel();

        foreach (var (pid, label) in CharacterView.All)
        {
            var box = new Border { Width = 96, MinHeight = 86, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 8, 8), Cursor = Cursors.Hand, Padding = new Thickness(6, 8, 6, 8) };
            var inner = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            var chView = new CharacterView { Placeholder = true, Kind = pid, Width = 38, Height = 32, HorizontalAlignment = HorizontalAlignment.Center };
            inner.Children.Add(chView);
            var lbl = new TextBlock { Text = label, FontSize = 11.5, FontWeight = FontWeights.Medium, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap, MaxWidth = 84 };
            lbl.SetResourceReference(TextBlock.ForegroundProperty, "SetHeadingText");
            inner.Children.Add(lbl);
            box.Child = inner;

            var capturedId = pid;
            box.MouseLeftButtonUp += (_, _) =>
            {
                _s.Character = capturedId;
                _s.PetEnabled = capturedId != "none";
                _s.Save();
                RefreshSelection();
                _main.ApplyFromSettingsWindow(petChanged: true);
            };
            cards.Add((pid, box, chView));
            grid.Children.Add(box);
        }

        RefreshSelection();
        sp.Children.Add(grid);
        card.Child = sp;
        ContentHost.Children.Add(card);

        AddSliderCard("Kích thước thú cưng", "Chỉnh kích cỡ nhân vật & vòng tròn (60% – 360%)", 60, 360, 10,
            () => Math.Clamp(_s.PetScale, 60, 360), v =>
        {
            _s.PetScale = v;
            _s.SaveSoon();
            _main.ApplyFromSettingsWindow(petChanged: true);
        }, v => $"{v}%");

        AddSliderCard("Tốc độ đuổi chuột", "Chỉnh tốc độ thú cưng chạy theo con trỏ chuột trên màn hình (40% – 200%)", 40, 200, 10,
            () => _s.PetChaseSpeed <= 0 ? 100 : Math.Clamp(_s.PetChaseSpeed, 40, 200),
            v =>
            {
                _s.PetChaseSpeed = v;
                _s.SaveSoon();
            }, v => $"{v}%");

        AddChoiceCard("Độ nảy & nhịp điệu thú cưng", "Chỉnh độ linh hoạt khi thú cưng nhảy theo nhạc và thở",
            [("calm", "Nhẹ nhàng"), ("normal", "Cân bằng"), ("lively", "Sôi động")],
            () => _s.PetMotion ?? "normal",
            v => { _s.PetMotion = v; _s.Save(); _main.ApplyFromSettingsWindow(petChanged: true); });

        AddChoiceCard("Màu tai nghe & phụ kiện thú cưng", "Màu tai nghe khi nghe nhạc và điểm nhấn trên nhân vật",
            [("", "Theo nhạc / skin"), ("#38BDF8", "Xanh dương"), ("#F472B6", "Hồng"), ("#FBBF24", "Vàng"), ("#A855F7", "Tím"), ("#34D399", "Xanh ngọc"), ("#F8FAFC", "Trắng")],
            () => _s.PetAccent ?? "",
            v => { _s.PetAccent = v; _s.Save(); _main.ApplyFromSettingsWindow(petChanged: true); });

        AddToggleGroup(
            ("Thú cưng ảo", "Hiện thú cưng, cho phép chạm trêu biểu cảm và ăn mừng khi Agent/tác vụ xong.", () => _s.PetEnabled, v =>
            {
                _s.PetEnabled = v;
                if (v && _s.Character == "none") _s.Character = "owl";
                _s.Save();
                _main.ApplyFromSettingsWindow(petChanged: true);
                RefreshSelection();
            }),
            ("Tách thành giọt tròn bên cạnh", "Tách thú cưng ra vòng tròn riêng cạnh thanh island và hòa giọt mượt mà khi mở rộng.", () => _s.PetDetachedOrb, v =>
            {
                _s.PetDetachedOrb = v;
                _s.Save();
                _main.ApplyFromSettingsWindow(petChanged: true);
            }),
            ("Thú cưng đi dạo", "Khi đảo rảnh, thú cưng tự nhún nhảy, dạo chơi và liếc mắt theo con trỏ chuột.", () => _s.PetRoam, v =>
            {
                _s.PetRoam = v;
                _s.Save();
                _main.ApplyFromSettingsWindow(petChanged: true);
            }),
            ("Chạy theo chuột trên màn hình", "Khi rê chuột ra xa đảo, thú cưng nhảy ra khỏi vòng tròn chạy theo con trỏ và hòa giọt quay về khi lại gần.", () => _s.PetFollowCursor, v =>
            {
                _s.PetFollowCursor = v;
                _s.Save();
                _main.ApplyFromSettingsWindow(petChanged: true);
            }),
            ("Thú cưng ra ngoài khi có nhạc", "Đeo tai nghe, nhún nhảy theo nhịp nhạc ở vòng tròn và thẻ Nhạc khi đang phát.", () => _s.PetMusicDance, v =>
            {
                _s.PetMusicDance = v;
                _s.Save();
                _main.ApplyFromSettingsWindow(petChanged: true);
            }),
            ("Nét vẽ tay từng khung (Sketch)", "Phong cách vẽ tay nghệ thuật 12 fps với đường nét phác thảo.", () => _s.HandDrawn, v =>
            {
                _s.HandDrawn = v;
                _s.Save();
                _main.ApplyFromSettingsWindow(petChanged: true);
            }),
            ("Hào quang cam Claude", "Tỏa viền ánh sáng cam đặc trưng khi sử dụng nhân vật Claude / Claude Code.", () => _s.ClaudeGlow, v =>
            {
                _s.ClaudeGlow = v;
                _s.Save();
                _main.ApplyFromSettingsWindow(petChanged: true);
            }));
    }

    // ================================================================ 4. UỐNG NƯỚC

    private void BuildWater()
    {
        if (_s.WaterLastDate.Date != DateTime.Today) { _s.WaterTodayCups = 0; _s.WaterLastDate = DateTime.Today; }
        AddHeader("Uống nước", "Nhắc nhở uống nước nhẹ nhàng ngay trên thanh island để giữ sức khỏe.");

        AddToggleGroup(("Bật nhắc uống nước", "Hiển thị thông báo nhẹ trên đảo mỗi khi đến giờ uống nước.", () => _s.WaterEnabled, v =>
        {
            _s.WaterEnabled = v;
            _s.Save();
            _main.UpdateWaterReminderTimer();
        }));

        AddChoiceCard("Chu kỳ nhắc nhở", "Khoảng thời gian giữa mỗi lần nhắc uống nước",
            [("30", "30 phút"), ("45", "45 phút"), ("60", "60 phút"), ("90", "90 phút")],
            () => _s.WaterIntervalMin.ToString(),
            v => { if (int.TryParse(v, out int m)) { _s.WaterIntervalMin = m; _s.Save(); _main.UpdateWaterReminderTimer(); } });

        AddChoiceCard("Mục tiêu mỗi ngày", "Số ly nước muốn uống trong ngày",
            [("6", "6 ly"), ("8", "8 ly"), ("10", "10 ly"), ("12", "12 ly")],
            () => _s.WaterGoalCups.ToString(),
            v => { if (int.TryParse(v, out int g)) { _s.WaterGoalCups = g; _s.Save(); RenderSection("water"); } });

        var progCard = MakeCard();
        var progSp = new StackPanel();
        progSp.Children.Add(new TextBlock { Text = L.F("Hôm nay: {0} / {1} ly", _s.WaterTodayCups, _s.WaterGoalCups), FontSize = 16, FontWeight = FontWeights.Bold, Foreground = InkBrush });
        progSp.Children.Add(new TextBlock { Text = L.T("Bấm nút bên dưới mỗi khi bạn vừa uống một ly nước."), FontSize = 11.5, Foreground = BrushOf("#7E879A"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 12) });
        var wRow = new StackPanel { Orientation = Orientation.Horizontal };
        var addCup = MakeActionButton("+1 ly nước", () => { _s.WaterTodayCups++; _s.WaterLastDate = DateTime.Today; _s.Save(); RenderSection("water"); });
        addCup.Margin = new Thickness(0, 0, 8, 0);
        var resetCup = MakeActionButton("Đặt lại hôm nay", () => { _s.WaterTodayCups = 0; _s.WaterLastDate = DateTime.Today; _s.Save(); RenderSection("water"); });
        wRow.Children.Add(addCup);
        wRow.Children.Add(resetCup);
        progSp.Children.Add(wRow);
        progCard.Child = progSp;
        ContentHost.Children.Add(progCard);
    }

    // ================================================================ 5. BẠN BÈ (matching Image 3)

    private void BuildFriends()
    {
        if (string.IsNullOrWhiteSpace(_s.FriendCode))
        {
            const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            var rnd = new Random();
            _s.FriendCode = $"{new string(Enumerable.Range(0, 4).Select(_ => chars[rnd.Next(chars.Length)]).ToArray())}-{new string(Enumerable.Range(0, 4).Select(_ => chars[rnd.Next(chars.Length)]).ToArray())}";
            _s.Save();
        }

        AddHeader("Bạn bè", "Kết bạn bằng mã, gửi sticker pet và chia sẻ nhanh file qua mạng nội bộ.");

        // Top 2-column row: Mã kết bạn của bạn | Nhập mã kết bạn
        var topGrid = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 4) };

        var myCard = MakeCard();
        myCard.Margin = new Thickness(0, 0, 6, 12);
        var mySp = new StackPanel();
        mySp.Children.Add(new TextBlock { Text = L.T("Mã kết bạn của bạn"), FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = InkBrush });
        var codeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 8) };
        codeRow.Children.Add(new TextBlock { Text = _s.FriendCode, FontSize = 22, FontWeight = FontWeights.Bold, Foreground = InkBrush, VerticalAlignment = VerticalAlignment.Center });
        var copyCodeBtn = new Border
        {
            Width = 30,
            Height = 30,
            CornerRadius = new CornerRadius(8),
            Background = BrushOf("#202738"),
            Margin = new Thickness(10, 0, 0, 0),
            Cursor = Cursors.Hand,
            ToolTip = L.T("Sao chép mã"),
            Child = new TextBlock { Text = "\uE8C8", FontFamily = (FontFamily)Application.Current.FindResource("IconFont"), FontSize = 13, Foreground = BrushOf("#B8C2D8"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        copyCodeBtn.MouseLeftButtonUp += (_, _) =>
        {
            try { Clipboard.SetText(_s.FriendCode); _main.ShowToast("\uE8C8", L.T("Đã sao chép mã kết bạn"), _s.FriendCode); } catch { }
        };
        codeRow.Children.Add(copyCodeBtn);
        mySp.Children.Add(codeRow);
        mySp.Children.Add(new TextBlock { Text = L.T("Ai có mã này đều kết bạn được với bạn. Mã giữ nguyên cho tới khi bạn đổi."), FontSize = 11.5, Foreground = BrushOf("#7E879A"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        var regenBtn = MakeActionButton("Đổi mã", () =>
        {
            _s.FriendCode = "";
            RenderSection("friends");
        });
        regenBtn.MinHeight = 32;
        regenBtn.Padding = new Thickness(14, 6, 14, 6);
        regenBtn.Margin = new Thickness(0);
        mySp.Children.Add(regenBtn);
        myCard.Child = mySp;
        topGrid.Children.Add(myCard);

        var addCard = MakeCard();
        addCard.Margin = new Thickness(6, 0, 0, 12);
        var addSp = new StackPanel();
        addSp.Children.Add(new TextBlock { Text = L.T("Nhập mã kết bạn"), FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = InkBrush });
        var inDock = new DockPanel { Margin = new Thickness(0, 12, 0, 8) };
        var codeInput = new TextBox
        {
            Height = 36,
            Background = BrushOf("#0F131D"),
            Foreground = InkBrush,
            BorderBrush = BrushOf("#2B3347"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 5, 10, 5),
            FontSize = 13,
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        };
        var addFriendBtn = MakeBlueButton("Thêm", () =>
        {
            var raw = codeInput.Text.Trim();
            if (raw.Length == 0) return;
            bool isUrl = raw.StartsWith("http", StringComparison.OrdinalIgnoreCase) || raw.Contains(':');
            string codeKey = isUrl ? "LAN" : raw.ToUpperInvariant();
            if (!_s.Friends.Any(f => string.Equals(f.Code, codeKey, StringComparison.OrdinalIgnoreCase)))
            {
                _s.Friends.Add(new FriendEntry
                {
                    Code = codeKey,
                    Name = isUrl ? $"Máy {raw}" : $"Bạn {codeKey}",
                    LanUrl = isUrl ? (raw.StartsWith("http") ? raw : "http://" + raw) : "",
                });
                _s.Save();
            }
            _main.RequestFriendPairFromSettings(raw);
            RenderSection("friends");
        });
        DockPanel.SetDock(addFriendBtn, Dock.Right);
        inDock.Children.Add(addFriendBtn);
        inDock.Children.Add(codeInput);
        addSp.Children.Add(inDock);
        addSp.Children.Add(new TextBlock { Text = L.T("8 chữ và số (VD: 8RSK-T6DY) hoặc địa chỉ IP:Port mạng LAN."), FontSize = 11.5, Foreground = BrushOf("#7E879A"), TextWrapping = TextWrapping.Wrap });
        addCard.Child = addSp;
        topGrid.Children.Add(addCard);
        ContentHost.Children.Add(topGrid);

        // Invite card with 9 pet stickers (matching Image 3)
        var invCard = MakeCard();
        var invSp = new StackPanel();
        var invTop = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        void CopyInviteLink()
        {
            var link = $"liuxinh://invite/{_s.FriendCode}?sticker={_s.InviteSticker}";
            try { Clipboard.SetText($"Kết bạn trên liuxinh nhé! Mã của mình: {_s.FriendCode} ({link})"); _main.ShowToast("\uE8C8", L.T("Đã sao chép lời mời kết bạn"), L.F("Mã: {0}", _s.FriendCode)); } catch { }
        }
        var copyLinkBtn = MakeBlueButton("Sao chép link mời", CopyInviteLink);
        DockPanel.SetDock(copyLinkBtn, Dock.Right);
        invTop.Children.Add(copyLinkBtn);
        var invTitleSp = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        invTitleSp.Children.Add(new TextBlock { Text = L.T("Mời bạn"), FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = InkBrush, TextWrapping = TextWrapping.Wrap });
        invTitleSp.Children.Add(new TextBlock { Text = L.T("Chọn một sticker nếu muốn. Thú cưng sẽ biểu cảm ngay trên đảo khi kết bạn."), FontSize = 11.5, Foreground = BrushOf("#7E879A"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        invTop.Children.Add(invTitleSp);
        invSp.Children.Add(invTop);

        var stickers = new (string Id, string Label)[]
        {
            ("none", "Không"), ("love", "😍 Thương"), ("smile", "😊 Cười"), ("cry", "🥹 Khóc"), ("pout", "😤 Dỗi"),
            ("wow", "😮 Ngạc nhiên"), ("sparkle", "✨ Lấp lánh"), ("cheer", "🥳 Hoan hô"), ("sleepy", "😴 Buồn ngủ"),
        };
        var stWrap = new WrapPanel();
        var stBoxes = new List<(string Id, Border B, TextBlock T)>();
        void RefreshStickers()
        {
            foreach (var (id, b, t) in stBoxes)
            {
                bool sel = string.Equals(id, _s.InviteSticker, StringComparison.OrdinalIgnoreCase);
                b.Background = BrushOf(sel ? "#233663" : "#1B202E");
                b.BorderBrush = BrushOf(sel ? "#4C7BF4" : "#283044");
                t.Foreground = sel ? Brushes.White : BrushOf("#B8C2D8");
            }
        }
        foreach (var (id, label) in stickers)
        {
            var tb = new TextBlock { Text = L.T(label), FontSize = 12, FontWeight = FontWeights.Medium };
            var b = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 8), BorderThickness = new Thickness(1), Cursor = Cursors.Hand, Child = tb };
            var cap = id;
            b.MouseLeftButtonUp += (_, _) => { _s.InviteSticker = cap; _s.Save(); RefreshStickers(); };
            stBoxes.Add((id, b, tb));
            stWrap.Children.Add(b);
        }
        RefreshStickers();
        invSp.Children.Add(stWrap);
        invCard.Child = invSp;
        ContentHost.Children.Add(invCard);

        // Friends list card (matching Image 3 bottom card)
        var listCard = MakeCard();
        var listSp = new StackPanel();
        var listHdr = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var cntTb = new TextBlock { Text = L.F("{0} / 20 bạn", _s.Friends.Count), FontSize = 12, Foreground = BrushOf("#7E879A") };
        DockPanel.SetDock(cntTb, Dock.Right);
        listHdr.Children.Add(cntTb);
        listHdr.Children.Add(new TextBlock { Text = L.T("Bạn bè"), FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = InkBrush });
        listSp.Children.Add(listHdr);

        if (_s.Friends.Count == 0)
        {
            var emptySp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 8) };
            emptySp.Children.Add(new CharacterView { Placeholder = true, Kind = _s.Character == "none" ? "owl" : _s.Character, Width = 58, Height = 52, HorizontalAlignment = HorizontalAlignment.Center });
            emptySp.Children.Add(new TextBlock { Text = L.T("Chưa có bạn nào"), FontSize = 14, FontWeight = FontWeights.Bold, Foreground = InkBrush, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 4) });
            emptySp.Children.Add(new TextBlock { Text = L.T("Sao chép link mời rồi gửi qua Zalo hoặc Messenger. Khi họ nhập mã của bạn, họ sẽ hiện ở đây."), FontSize = 12, Foreground = BrushOf("#7E879A"), TextAlignment = TextAlignment.Center, MaxWidth = 380, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
            var btn2 = MakeBlueButton("Sao chép link mời", CopyInviteLink);
            btn2.HorizontalAlignment = HorizontalAlignment.Center;
            emptySp.Children.Add(btn2);
            listSp.Children.Add(emptySp);
        }
        else
        {
            foreach (var f in _s.Friends.ToList())
            {
                var friend = f;
                var fRow = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
                var del = MakeActionButton("Xóa", () => { _s.Friends.Remove(friend); _s.Save(); RenderSection("friends"); });
                del.MinHeight = 28; del.Padding = new Thickness(12, 4, 12, 4); del.Margin = new Thickness(0);
                DockPanel.SetDock(del, Dock.Right);
                fRow.Children.Add(del);
                if (!string.IsNullOrEmpty(friend.LanUrl))
                {
                    var openLan = MakeActionButton("Gửi file LAN", () =>
                    {
                        try { Process.Start(new ProcessStartInfo(friend.LanUrl) { UseShellExecute = true }); } catch { }
                    });
                    openLan.MinHeight = 28; openLan.Padding = new Thickness(12, 4, 12, 4); openLan.Margin = new Thickness(0, 0, 6, 0);
                    DockPanel.SetDock(openLan, Dock.Right);
                    fRow.Children.Add(openLan);
                }
                fRow.Children.Add(new TextBlock { Text = $"{friend.Name} · {friend.Code}", FontSize = 13, FontWeight = FontWeights.Medium, Foreground = InkBrush, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
                listSp.Children.Add(fRow);
            }
        }
        listCard.Child = listSp;
        ContentHost.Children.Add(listCard);
    }

    // ================================================================ 6. CHỤP & QUAY

    private void BuildCapture()
    {
        AddHeader("Chụp & Quay màn hình", "Tùy chỉnh chụp ảnh vùng, quay màn hình MP4, FPS, con trỏ chuột và âm thanh.");

        AddToggleGroup(
            ("Chụp nhanh vào Clipboard", "Lưu thẳng ảnh chụp vào clipboard thay vì mở trình chỉnh sửa.", () => _s.ScreenshotQuick, v => { _s.ScreenshotQuick = v; _s.Save(); }),
            ("Hiện con trỏ chuột khi quay", "Ghi cả con trỏ chuột vào video quay màn hình.", () => _s.RecordShowCursor, v => { _s.RecordShowCursor = v; _s.Save(); }),
            ("Làm nổi bật con trỏ khi click", "Vòng vàng/xanh nhấp nháy mỗi lần bấm chuột trong video.", () => _s.RecordHighlightClicks, v => { _s.RecordHighlightClicks = v; _s.Save(); }),
            ("Âm thanh hệ thống", "Ghi lại tiếng phát ra từ máy tính (video, nhạc, cuộc gọi).", () => _s.RecordSystemAudio, v => { _s.RecordSystemAudio = v; _s.Save(); }),
            ("Micro", "Ghi thêm giọng nói của bạn từ micro.", () => _s.RecordMicrophone, v => { _s.RecordMicrophone = v; _s.Save(); }));

        AddChoiceCard("Vùng quay mặc định", "Có thể đổi nhanh ngay trên bảng chuẩn bị quay của đảo",
            [("full", "Toàn màn hình"), ("region", "Chọn vùng")],
            () => _s.RecordRegion ? "region" : "full",
            v => { _s.RecordRegion = v == "region"; _s.Save(); });

        AddChoiceCard("Tốc độ khung hình (FPS)", "30 FPS cân bằng nhẹ mượt; 60 FPS siêu mượt cho game/demo",
            [("24", "24 FPS"), ("30", "30 FPS"), ("60", "60 FPS")],
            () => _s.RecordFps.ToString(),
            v => { if (int.TryParse(v, out int fps)) { _s.RecordFps = fps; _s.Save(); } });

        var dirCard = MakeCard();
        var dirSp = new StackPanel();
        dirSp.Children.Add(new TextBlock { Text = L.T("Lưu video vào"), FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = InkBrush });
        var dirText = new TextBlock { Text = ScreenRecording.VideosFolder, FontSize = 11.5, Foreground = BrushOf("#8992A6"), Margin = new Thickness(0, 3, 0, 12), TextWrapping = TextWrapping.Wrap };
        dirSp.Children.Add(dirText);
        var recRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        var changeDir = MakeActionButton("Đổi thư mục…", () =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = L.T("Chọn thư mục lưu video quay màn hình"), InitialDirectory = ScreenRecording.VideosFolder };
            if (dlg.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dlg.FolderName))
            {
                _s.RecordFolder = dlg.FolderName;
                _s.Save();
                dirText.Text = ScreenRecording.VideosFolder;
            }
        });
        changeDir.Margin = new Thickness(0, 0, 8, 4);
        var openVid = MakeActionButton("Mở thư mục", () =>
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", ScreenRecording.VideosFolder) { UseShellExecute = true }); } catch { }
        });
        openVid.Margin = new Thickness(0, 0, 8, 4);
        var startRec = MakeStyledButton("", "#1D2333", "#2D354C", 10, InkBrush, () =>
        {
            WindowState = WindowState.Minimized;
            _main.StartRecordingFromSettings();
        });
        var recBtnContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        recBtnContent.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 8,
            Height = 8,
            Fill = RawBrush("#EF4444"),
            Margin = new Thickness(0, 0, 7, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
        recBtnContent.Children.Add(new TextBlock { Text = L.T("Bắt đầu quay"), VerticalAlignment = VerticalAlignment.Center });
        startRec.Content = recBtnContent;
        startRec.Margin = new Thickness(0, 0, 0, 4);
        recRow.Children.Add(changeDir);
        recRow.Children.Add(openVid);
        recRow.Children.Add(startRec);
        dirSp.Children.Add(recRow);
        dirCard.Child = dirSp;
        ContentHost.Children.Add(dirCard);
    }

    // ================================================================ 7. THƯ MỤC

    private void BuildFolders()
    {
        AddHeader("Thư mục", "Tạo thư mục để phân loại nhanh các mục trong tab Clipboard (chuột phải vào thẻ clipboard để xếp vào thư mục).");

        var addCard = MakeCard();
        var addRow = new DockPanel();
        var nameBox = new TextBox
        {
            Height = 36,
            Background = BrushOf("#11141E"),
            Foreground = InkBrush,
            BorderBrush = BrushOf("#2A3144"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 7, 10, 7),
            FontSize = 13,
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0),
        };
        var addBtn = MakeActionButton("Thêm thư mục", () =>
        {
            var n = nameBox.Text.Trim();
            if (n.Length == 0 || _s.ClipFolders.Any(f => string.Equals(f, n, StringComparison.OrdinalIgnoreCase))) return;
            _s.ClipFolders.Add(n);
            _s.Save();
            _main.RefreshClipboardFromSettings();
            RenderSection("folders");
        });
        addBtn.Margin = new Thickness(0);
        DockPanel.SetDock(addBtn, Dock.Right);
        addRow.Children.Add(addBtn);
        addRow.Children.Add(nameBox);
        addCard.Child = addRow;
        ContentHost.Children.Add(addCard);

        var listCard = MakeCard();
        var sp = new StackPanel();
        if (_s.ClipFolders.Count == 0)
        {
            sp.Children.Add(new TextBlock { Text = L.T("Chưa có thư mục nào. Nhập tên ở trên để tạo thư mục mới."), FontSize = 12.5, Foreground = BrushOf("#7E879A"), TextWrapping = TextWrapping.Wrap });
        }
        else
        {
            foreach (var f in _s.ClipFolders.ToList())
            {
                var fname = f;
                var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
                var del = MakeActionButton("Xóa", () =>
                {
                    _s.ClipFolders.Remove(fname);
                    _s.Save();
                    _main.RefreshClipboardFromSettings();
                    RenderSection("folders");
                });
                del.MinHeight = 28;
                del.Padding = new Thickness(12, 4, 12, 4);
                del.Margin = new Thickness(0);
                DockPanel.SetDock(del, Dock.Right);
                row.Children.Add(del);
                var fRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                fRow.Children.Add(new TextBlock { Text = "\uE8B7", FontFamily = (FontFamily)Application.Current.FindResource("IconFont"), FontSize = 14, Foreground = BrushOf("#6D9BFF"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
                fRow.Children.Add(new TextBlock { Text = fname, FontSize = 13.5, FontWeight = FontWeights.Medium, Foreground = InkBrush, VerticalAlignment = VerticalAlignment.Center });
                row.Children.Add(fRow);
                sp.Children.Add(row);
            }
        }
        listCard.Child = sp;
        ContentHost.Children.Add(listCard);
    }

    // ================================================================ 8. TRỢ LÝ AI

    private void BuildAi()
    {
        AddHeader("Trợ lý AI", "Cấu hình mặc định cho tab Agent và tính năng AI đọc tài liệu PDF / PowerPoint / Word.");

        var clis = new (string Val, string Label)[]
        {
            ("antigravity", "Antigravity Live"),
            ("claude", "Claude Code"),
            ("gemini", "Gemini CLI"),
            ("codex", "Codex CLI"),
        };
        AddChoiceCard("Agent mặc định khi mở tab Agent", "Dùng khi chat trực tiếp hoặc khi gửi tài liệu PDF / PPT từ mục Công cụ sang AI", clis, () => _s.AgentCli, v =>
        {
            _s.AgentCli = v;
            _s.Save();
        });
    }

    // ================================================================ UI Builders

    private void AddHeader(string title, string subtitle)
    {
        ContentHost.Children.Add(new TextBlock { Text = L.T(title), FontSize = 24, FontWeight = FontWeights.Bold, Foreground = InkBrush, TextWrapping = TextWrapping.Wrap });
        ContentHost.Children.Add(new TextBlock { Text = L.T(subtitle), FontSize = 13, Foreground = BrushOf("#8992A6"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 18) });
    }

    private Border MakeCard() => new() { Style = (Style)Resources["CardBox"] };

    private void AddToggleGroup(params (string Title, string Sub, Func<bool> Get, Action<bool> Set)[] items)
    {
        var card = MakeCard();
        var sp = new StackPanel();
        for (int i = 0; i < items.Length; i++)
        {
            var item = items[i];
            if (i > 0) sp.Children.Add(new Border { Height = 1, Background = BrushOf("#222736"), Margin = new Thickness(0, 12, 0, 12) });

            var row = new DockPanel();
            var sw = new CheckBox { Style = (Style)Resources["BlueSwitch"], IsChecked = item.Get(), VerticalAlignment = VerticalAlignment.Center };
            sw.Click += (_, _) => item.Set(sw.IsChecked == true);
            DockPanel.SetDock(sw, Dock.Right);
            row.Children.Add(sw);

            var text = new StackPanel { Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = L.T(item.Title), FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = InkBrush, TextWrapping = TextWrapping.Wrap });
            text.Children.Add(new TextBlock { Text = L.T(item.Sub), FontSize = 11.5, Foreground = BrushOf("#7E879A"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            row.Children.Add(text);
            sp.Children.Add(row);
        }
        card.Child = sp;
        ContentHost.Children.Add(card);
    }

    private void AddChoiceCard(string title, string sub, (string Val, string Label)[] options, Func<string> get, Action<string> set)
    {
        var card = MakeCard();
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = L.T(title), FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = InkBrush, TextWrapping = TextWrapping.Wrap });
        sp.Children.Add(new TextBlock { Text = L.T(sub), FontSize = 11.5, Foreground = BrushOf("#7E879A"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 12) });

        var wrap = new WrapPanel();
        var pills = new List<(string Val, Border Box, TextBlock Txt)>();
        string current = get();

        void Refresh()
        {
            foreach (var (val, box, txt) in pills)
            {
                bool sel = string.Equals(val, current, StringComparison.OrdinalIgnoreCase);
                box.Background = BrushOf(sel ? "#23335A" : "#1B1F2B");
                box.BorderBrush = BrushOf(sel ? "#4C7BF4" : "#272D3E");
                txt.Foreground = sel ? Brushes.White : BrushOf("#A8B0C2");
            }
        }

        foreach (var (val, label) in options)
        {
            var txt = new TextBlock { Text = L.T(label), FontSize = 12.5, FontWeight = FontWeights.Medium };
            var box = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 8, 8), Cursor = Cursors.Hand, Child = txt };
            var captured = val;
            box.MouseLeftButtonUp += (_, _) => { current = captured; set(captured); Refresh(); };
            pills.Add((val, box, txt));
            wrap.Children.Add(box);
        }
        Refresh();

        sp.Children.Add(wrap);
        card.Child = sp;
        ContentHost.Children.Add(card);
    }

    private void AddSliderCard(string title, string sub, int min, int max, int step, Func<int> get, Action<int> set, Func<int, string> fmt)
    {
        var card = MakeCard();
        var sp = new StackPanel();
        var top = new DockPanel();
        var valText = new TextBlock { Text = fmt(get()), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = BrushOf("#4C7BF4"), Margin = new Thickness(10, 0, 0, 0) };
        DockPanel.SetDock(valText, Dock.Right);
        top.Children.Add(valText);
        top.Children.Add(new TextBlock { Text = L.T(title), FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = InkBrush, TextWrapping = TextWrapping.Wrap });
        sp.Children.Add(top);
        sp.Children.Add(new TextBlock { Text = L.T(sub), FontSize = 11.5, Foreground = BrushOf("#7E879A"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 10) });

        var slider = new Slider { Minimum = min, Maximum = max, TickFrequency = step, IsSnapToTickEnabled = true, Value = Math.Clamp(get(), min, max) };
        slider.ValueChanged += (_, e) =>
        {
            int v = (int)Math.Round(e.NewValue);
            valText.Text = fmt(v);
            set(v);
        };
        sp.Children.Add(slider);
        card.Child = sp;
        ContentHost.Children.Add(card);
    }

    private Border MakePillToggle(string label, bool initialOn, bool locked, Action<bool> onChanged)
    {
        bool on = initialOn;
        string display = L.T(label);
        var txt = new TextBlock { Text = (on ? "✓ " : "") + display, FontSize = 12.5, FontWeight = FontWeights.Medium };
        var box = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 8), Cursor = locked ? Cursors.Arrow : Cursors.Hand, Child = txt };

        void Paint()
        {
            txt.Text = (on ? "✓ " : "") + display;
            box.Background = BrushOf(on ? "#23335A" : "#1B1F2B");
            box.BorderBrush = BrushOf(on ? "#4C7BF4" : "#272D3E");
            txt.Foreground = on ? Brushes.White : BrushOf("#A8B0C2");
        }
        Paint();

        if (!locked)
        {
            box.MouseLeftButtonUp += (_, _) => { on = !on; Paint(); onChanged(on); };
        }
        return box;
    }

    private void AddVisualThemeCard(
        string title,
        string sub,
        (string Val, string Label, string TopHex, string BotHex, string AccentHex)[] options,
        Func<string> get,
        Action<string> set,
        bool seasonPreview = false)
    {
        var card = MakeCard();
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = L.T(title), FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = InkBrush, TextWrapping = TextWrapping.Wrap });
        sp.Children.Add(new TextBlock { Text = L.T(sub), FontSize = 11.5, Foreground = BrushOf("#7E879A"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 12) });

        var wrap = new WrapPanel();
        var boxes = new List<(string Val, Border Box, TextBlock Txt)>();
        string current = get();

        void Refresh()
        {
            foreach (var (val, box, txt) in boxes)
            {
                bool sel = string.Equals(val, current, StringComparison.OrdinalIgnoreCase);
                box.BorderBrush = BrushOf(sel ? "#4C7BF4" : "#272D3E");
                box.BorderThickness = new Thickness(sel ? 2 : 1);
                txt.Foreground = sel ? InkBrush : BrushOf("#B8C0D0");
            }
        }

        Brush? islandBg = null;
        Brush? islandScrim = null;
        if (seasonPreview)
        {
            var (photo, dim, baseCol, _, _) = _main.GetIslandBackdropForPreview();
            if (photo != null)
            {
                var ib = new ImageBrush(photo) { Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Center };
                if (ib.CanFreeze) ib.Freeze();
                islandBg = ib;
                var sc = new SolidColorBrush(Color.FromArgb((byte)Math.Round(Math.Clamp(dim, 0.1, 0.85) * 255), 0x06, 0x08, 0x0E));
                sc.Freeze();
                islandScrim = sc;
            }
            else
            {
                var sb = new SolidColorBrush(baseCol);
                if (sb.CanFreeze) sb.Freeze();
                islandBg = sb;
            }
        }

        foreach (var (val, label, topHex, botHex, accHex) in options)
        {
            var preview = new Border
            {
                Height = 36,
                CornerRadius = new CornerRadius(10),
                Background = islandBg ?? new LinearGradientBrush((Color)ColorConverter.ConvertFromString(topHex), (Color)ColorConverter.ConvertFromString(botHex), 90),
                BorderBrush = BrushOf(accHex),
                BorderThickness = new Thickness(0, 0, 0, 2.5),
                Padding = seasonPreview ? new Thickness(0) : new Thickness(8, 0, 8, 0),
                ClipToBounds = true,
            };
            var miniPill = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = seasonPreview ? new Thickness(8, 0, 8, 0) : new Thickness(0),
            };
            miniPill.Children.Add(new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = BrushOf(accHex), Margin = new Thickness(0, 0, 6, 0) });
            miniPill.Children.Add(new Border { Width = 38, Height = 4, CornerRadius = new CornerRadius(2), Background = BrushOf("#CCFFFFFF"), VerticalAlignment = VerticalAlignment.Center });

            if (seasonPreview)
            {
                var layer = new Grid { ClipToBounds = true };
                layer.SizeChanged += (_, _) =>
                {
                    if (layer.ActualWidth > 1 && layer.ActualHeight > 1)
                    {
                        var clip = new RectangleGeometry(new Rect(0, 0, layer.ActualWidth, layer.ActualHeight), 9, 9);
                        clip.Freeze();
                        layer.Clip = clip;
                    }
                };
                if (islandScrim != null)
                    layer.Children.Add(new Border { Background = islandScrim, IsHitTestVisible = false });
                if (!string.IsNullOrEmpty(val))
                {
                    var sv = new SeasonView { Kind = val, Compact = true, IsHitTestVisible = false };
                    sv.Step(0.6);
                    _seasonPreviews.Add(sv);
                    layer.Children.Add(sv);
                }
                layer.Children.Add(miniPill);
                preview.Child = layer;
            }
            else
            {
                preview.Child = miniPill;
            }

            var txt = new TextBlock { Text = L.T(label), FontSize = 11.5, FontWeight = FontWeights.Medium, Margin = new Thickness(2, 6, 0, 0) };
            var inner = new StackPanel();
            inner.Children.Add(preview);
            inner.Children.Add(txt);

            var box = new Border { Width = 118, CornerRadius = new CornerRadius(12), Background = BrushOf("#171B26"), Padding = new Thickness(7, 7, 7, 8), Margin = new Thickness(0, 0, 8, 8), Cursor = Cursors.Hand, Child = inner };
            var captured = val;
            box.MouseLeftButtonUp += (_, _) => { current = captured; set(captured); Refresh(); };
            boxes.Add((val, box, txt));
            wrap.Children.Add(box);
        }
        Refresh();
        if (seasonPreview && _seasonPreviews.Count > 0 && _seasonPreviewTimer == null)
        {
            _seasonPreviewTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(85) };
            _seasonPreviewTimer.Tick += (_, _) =>
            {
                if (!IsVisible) return;
                foreach (var sv in _seasonPreviews)
                    sv.Step(0.085);
            };
            _seasonPreviewTimer.Start();
        }

        sp.Children.Add(wrap);
        card.Child = sp;
        ContentHost.Children.Add(card);
    }

    private Button MakeActionButton(string label, Action onClick) => MakeStyledButton(label, "#1D2333", "#2D354C", 10, InkBrush, onClick);

    private Button MakeBlueButton(string label, Action onClick) => MakeStyledButton(label, "#2563EB", "#3B82F6", 18, Brushes.White, onClick);

    private Button MakeStyledButton(string label, string bgHex, string borderHex, double radius, Brush fg, Action onClick)
    {
        var btn = new Button
        {
            Content = L.T(label),
            MinHeight = 36,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = Cursors.Hand,
            Foreground = fg,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Padding = new Thickness(16, 7, 16, 7),
            Margin = new Thickness(0),
        };
        btn.Click += (_, _) => onClick();
        var b = new FrameworkElementFactory(typeof(Border));
        b.SetValue(Border.BackgroundProperty, BrushOf(bgHex));
        b.SetValue(Border.BorderBrushProperty, BrushOf(borderHex));
        b.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        b.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        b.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        b.AppendChild(cp);
        btn.Template = new ControlTemplate(typeof(Button)) { VisualTree = b };
        return btn;
    }

    private static SolidColorBrush RawBrush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));

    private SolidColorBrush BrushOf(string hex)
    {
        if (IsLight)
        {
            hex = hex.ToUpperInvariant() switch
            {
                "#0C0E14" => "#EEF2FA",
                "#0F131D" => "#F8FAFC",
                "#10131C" => "#EFF3FA",
                "#11141E" => "#F8FAFC",
                "#131722" => "#F4F7FC",
                "#151821" or "#151924" => "#FFFFFF",
                "#171B26" => "#F8FAFE",
                "#181C27" => "#F1F5FB",
                "#1B1F2B" or "#1B202E" or "#1B2130" or "#1C2029" => "#E9EEF8",
                "#1B2338" or "#1A2238" => "#EFF6FF",
                "#1C2130" or "#1C253B" or "#1D2333" or "#1E2538" => "#E6EDF9",
                "#202534" or "#202738" or "#222736" or "#23293A" => "#E2E8F0",
                "#20283C" => "#E0E7FF",
                "#2A1D26" => "#FEE2E2",
                "#FCA5A5" => "#DC2626",
                "#252B3D" or "#252C3E" or "#272D3E" or "#283044" or "#2A3144" or "#2B3347" or "#2D3342" or "#2D354C" or "#313B54" => "#CBD5E1",
                "#2D406E" => "#BFDBFE",
                "#334477" => "#93C5FD",
                "#24427A" => "#DBEAFE",
                "#23335A" or "#233663" or "#3366EE" or "#224F80FF" => "#2563EB",
                "#4F80FF" => "#2563EB",
                "#34D399" => "#059669",
                "#60A5FA" or "#89B4FA" or "#6D9BFF" => "#2563EB",
                "#93C5FD" => "#1D4ED8",
                "#7E879A" or "#8992A6" or "#9AA3B5" or "#9AA3B8" or "#9BA6BC" or "#9CA3AF" => "#475569",
                "#A8B0C2" or "#B8C0D0" or "#B8C0D2" or "#B8C2D8" => "#334155",
                "#D2D8E6" or "#E2E7F2" => "#1E293B",
                _ => hex,
            };
        }
        return RawBrush(hex);
    }
}
