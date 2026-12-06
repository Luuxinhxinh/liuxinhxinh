using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Themes: ready-made looks (island colour, accent, light / dark, glow), more from the online theme
/// gallery (a plain list of colours on GitHub, no code), and your own photo as the island's background.
/// </summary>
public partial class MainWindow
{
    public sealed record ThemePreset(string Id, string Name, bool Dark, string Island, string Accent, string Aura, string Scene = "");

    private static readonly ThemePreset[] BuiltInThemes =
    [
        // liquid glass: clear frosted glass that bends what's behind it at the edges (like iOS)
        new("liquid", "Жидкое стекло", true, "#0B0B14", "#B9A4FF", "none", "liquid"),
        // what is behind shows through as it is / through strongly frosted glass
        new("clear", "Полупрозрачная", true, "#0B0B14", "#7DD3FC", "none", "clear"),
        new("matte", "Матовая", true, "#0B0B14", "#D1D1D6", "none", "matte"),
        // the seasons: animated scenes inside the island
        new("spring", "Весна", true, "#1B2A22", "#FF7EB6", "none", "spring"),
        new("summer", "Лето", true, "#0D2638", "#FFC94D", "none", "summer"),
        new("autumn", "Осень", true, "#2A1A0F", "#FF8A3D", "none", "autumn"),
        new("winter", "Зима", true, "#0E1626", "#9FD3FF", "none", "winter"),
        new("midnight", "Полночь", true, "#000000", "#30D158", "none"),
        new("graphite", "Графит", true, "#1C1C1E", "#0A84FF", "mono"),
        new("ocean", "Океан", true, "#0F2A44", "#4CB8FF", "ocean"),
        new("forest", "Лес", true, "#10291F", "#34D399", "none"),
        new("sunset", "Закат", true, "#2B1408", "#FF9F0A", "sunset"),
        new("rose", "Роза", true, "#2E0F1C", "#FF5C8A", "sunset"),
        new("lavender", "Лаванда", true, "#1F1433", "#BF5AF2", "aurora"),
        new("neon", "Неон", true, "#07070F", "#00F0FF", "neon"),
        new("snow", "Снег", false, "#000000", "#0A84FF", "none"),
        new("sand", "Песок", false, "#8A6A3B", "#D97706", "none"),
        new("mint", "Мята", false, "#2F7D62", "#10B981", "none"),
        new("sky", "Небо", false, "#2B5C8A", "#3B82F6", "ocean"),
    ];

    private const string ThemeStoreUrl = "https://raw.githubusercontent.com/Luuxinhxinh/liuxinhxinh/main/themes/themes.json";
    private static string PhotoPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DynamicIsland", "island-photo.jpg");

    // ---------------------------------------------------------------- gallery

    private void BuildThemeGallery()
    {
        ThemeGallery.Children.Clear();
        foreach (var t in BuiltInThemes) ThemeGallery.Children.Add(ThemeCard(t, L.T(t.Name)));
        AddOwnThemeCards();
        PhotoRemoveButton.Visibility = _settings.IslandPhoto ? Visibility.Visible : Visibility.Collapsed;
    }

    private FrameworkElement ThemeCard(ThemePreset t, string name)
    {
        var island = Theme.Parse(t.Island) ?? Colors.Black;
        var accent = Theme.Parse(t.Accent) ?? Colors.LimeGreen;
        var bg = t.Dark ? island : Blend(island, Colors.White, island == Colors.Black ? 0.95 : 0.8);
        if (t.Scene is "clear" or "matte") bg = Color.FromArgb((byte)(t.Scene == "clear" ? 0x60 : 0xB0), 0x8E, 0x8E, 0x96);
        var pill = new Border
        {
            Width = 46, Height = 14, CornerRadius = new CornerRadius(7), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 0, 0),
            Background = new SolidColorBrush(t.Dark ? Color.FromRgb(0, 0, 0) : Blend(island, Colors.White, 0.86)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(t.Dark ? 0.6 : 0),
            Child = new Border { Width = 5, Height = 5, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(accent), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(7, 0, 0, 0) },
        };
        bool current = _settings.ThemeId == t.Id;
        FrameworkElement inside = pill;
        if (Array.IndexOf(Views.SeasonView.Kinds, t.Scene) >= 0)
        {
            var scene = new Views.SeasonView { Kind = t.Scene, Width = 92, Height = 54, IsHitTestVisible = false };
            for (int i = 0; i < 40; i++) scene.Step(0.05);   // a moment into the scene, not its empty first frame
            var grid = new Grid { ClipToBounds = true };
            grid.Children.Add(scene);
            grid.Children.Add(pill);
            grid.Clip = new RectangleGeometry(new Rect(0, 0, 92, 54), 12, 12);
            inside = grid;
        }
        var card = new Border
        {
            Width = 96, Height = 58, CornerRadius = new CornerRadius(14), Background = new SolidColorBrush(bg), Child = inside,
            BorderThickness = new Thickness(2), BorderBrush = current ? new SolidColorBrush(accent) : new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80)),
            Cursor = System.Windows.Input.Cursors.Hand, ToolTip = name,
        };
        var stack = new StackPanel { Margin = new Thickness(0, 0, 8, 10) };
        stack.Children.Add(card);
        var label = new TextBlock { Text = name, FontSize = 11.5, Margin = new Thickness(2, 5, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 96 };
        stack.Children.Add(label);
        card.MouseLeftButtonUp += (_, _) => ApplyThemePreset(t);
        return stack;
    }

    private static Color Blend(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    private void ApplyThemePreset(ThemePreset t)
    {
        _settings.ThemeId = t.Id;
        _settings.DarkTheme = t.Dark;
        _settings.IslandColor = t.Island;
        _settings.AccentColor = t.Accent;
        _settings.Aura = t.Aura;
        _settings.Scene = t.Scene;
        if (IsGlassScene(t.Scene)) _settings.Glass = true;   // a glass theme is glass
        _settings.Save();
        ApplyScene();
        ApplyTheme();
        ApplyThemeLocal();
        ApplyGlass();
        SetupAura();
        DarkSwitch.IsChecked = _settings.DarkTheme;
        ColorBox.Text = _settings.IslandColor;
        BuildThemeGallery();
        if (ThemeStore.Children.Count > 0) _ = LoadThemeStoreAsync();
        Kick(4);
        PulseGlow(Theme.Parse(t.Accent) ?? Colors.White);
    }

    // ---------------------------------------------------------------- online gallery

    private static readonly HttpClient ThemeHttp = new() { Timeout = TimeSpan.FromSeconds(10) };

    private async void ThemeStore_Click(object sender, RoutedEventArgs e) => await LoadThemeStoreAsync();

    /// <summary>
    /// The theme gallery is a list of colours kept in the project's GitHub repository. Only names and
    /// colours are read (nothing runs), every value is checked, at most 60 themes.
    /// </summary>
    private async Task LoadThemeStoreAsync()
    {
        ThemeStoreStatus.Text = L.T("Загружаю…");
        try
        {
            using var doc = JsonDocument.Parse(await ThemeHttp.GetStringAsync(ThemeStoreUrl));
            ThemeStore.Children.Clear();
            int n = 0;
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (n >= 60) break;
                string Str(string k) => el.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                var id = Str("id"); var name = Str("name"); var island = Str("island"); var accent = Str("accent"); var aura = Str("aura");
                bool dark = !el.TryGetProperty("dark", out var dv) || dv.ValueKind != JsonValueKind.False;
                if (id.Length is 0 or > 40 || name.Length is 0 or > 30) continue;
                if (!IsHex(island) || !IsHex(accent)) continue;
                if (Auras.All(a => a.Id != aura)) aura = "none";
                var author = Str("author");
                var t = new ThemePreset("store:" + id, name, dark, island, accent, aura);
                var card = ThemeCard(t, author.Length is > 0 and <= 30 ? $"{name} · {author}" : name);
                ThemeStore.Children.Add(card);
                n++;
            }
            ThemeStoreStatus.Text = n > 0 ? L.F("Тем в галерее: {0}. Хотите свою? Пришлите её в Telegram-канал.", n) : L.T("Галерея пока пуста");
        }
        catch
        {
            ThemeStoreStatus.Text = L.T("Не удалось загрузить галерею — проверьте интернет");
        }
        Remeasure();
    }

    private static bool IsHex(string s) =>
        System.Text.RegularExpressions.Regex.IsMatch(s, "^#[0-9A-Fa-f]{6}$");

    // ---------------------------------------------------------------- your own photo

    private void Photo_Click(object sender, RoutedEventArgs e) => PickPhoto(this);

    internal void PickPhoto(Window? owner)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.T("Фото для острова"),
            Filter = L.T("Изображения") + "|*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.gif",
        };
        if (!ShowModalDialog(() => dlg.ShowDialog(owner ?? this) == true)) return;
        try
        {
            // keep our own small copy: the original can move or be deleted
            var src = new BitmapImage();
            src.BeginInit();
            src.CacheOption = BitmapCacheOption.OnLoad;
            src.UriSource = new Uri(dlg.FileName);
            src.DecodePixelWidth = 1400;
            src.EndInit();
            src.Freeze();
            Directory.CreateDirectory(Path.GetDirectoryName(PhotoPath)!);
            var enc = new JpegBitmapEncoder { QualityLevel = 90 };
            enc.Frames.Add(BitmapFrame.Create(src));
            using (var fs = File.Create(PhotoPath)) enc.Save(fs);
            _settings.IslandPhoto = true;
            _settings.SkinPreset = "";
            _settings.Save();
            ApplyPhoto();
            BuildThemeGallery();
            Kick(4);
        }
        catch (Exception ex)
        {
            ShowToast("", L.T("Не получилось открыть фото"), ex.Message);
        }
    }

    private void PhotoRemove_Click(object sender, RoutedEventArgs e)
    {
        _settings.IslandPhoto = false;
        _settings.SkinPreset = "";
        _settings.Save();
        try { File.Delete(PhotoPath); } catch { /* no photo file */ }
        ApplyPhoto();
        BuildThemeGallery();
    }

    private BitmapSource? _rawPhotoSource;
    private bool _photoPrebaked;
    private ImageBrush? _photoBrush;

    /// <summary>Shows (or hides) the photo inside the island, under a tint that keeps the text readable.</summary>
    private void ApplyPhoto()
    {
        BitmapSource? img = null;
        if (!string.IsNullOrEmpty(_settings.SkinPreset) && SkinPresets.Find(_settings.SkinPreset) is { } preset)
        {
            try { img = SkinPresets.Render(preset); } catch { img = null; }
        }
        else if (_settings.IslandPhoto)
        {
            try
            {
                if (File.Exists(PhotoPath))
                {
                    // Load from memory stream so WPF never serves a stale cached bitmap for the same PhotoPath URI
                    var bytes = File.ReadAllBytes(PhotoPath);
                    using var ms = new MemoryStream(bytes);
                    var bi = new BitmapImage();
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.DecodePixelWidth = 640;
                    bi.StreamSource = ms;
                    bi.EndInit();
                    bi.Freeze();
                    img = bi;
                }
                else
                {
                    var bi = new BitmapImage();
                    bi.BeginInit();
                    bi.UriSource = new Uri("pack://application:,,,/Assets/default-island-photo.jpg", UriKind.Absolute);
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.DecodePixelWidth = 640;
                    bi.EndInit();
                    bi.Freeze();
                    img = bi;
                }
            }
            catch { img = null; }
        }
        _rawPhotoSource = img;
        ApplyPhotoEffectAndDisplay();
        ApplyGlass();
    }

    internal void ApplyPhotoBlur()
    {
        if (_rawPhotoSource == null) ApplyPhoto();
        else ApplyPhotoEffectAndDisplay();
    }

    private void ApplyPhotoEffectAndDisplay()
    {
        BitmapSource? shown = _rawPhotoSource;
        int blurRadius = Math.Clamp(_settings.PhotoBlur, 0, 24);
        double dim = Math.Clamp(_settings.PhotoDim, 10, 85) / 100.0;
        if (shown != null)
        {
            shown = ProcessPhotoForDisplay(shown, blurRadius, dim);
            _photoPrebaked = true;
            var ib = new ImageBrush(shown) { Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(ib, BitmapScalingMode.LowQuality);
            ib.Freeze();
            _photoBrush = ib;
        }
        else
        {
            _photoPrebaked = false;
            _photoBrush = null;
        }

        PhotoImage.Source = shown;
        PhotoBackdrop.Source = shown;
        bool useBrushOnly = shown != null && (_settings.PhotoFit ?? "fill") == "fill";
        PhotoHost.Visibility = shown != null && !useBrushOnly ? Visibility.Visible : Visibility.Collapsed;
        LayoutPhoto(Math.Max(1, Island.ActualWidth), Math.Max(1, Island.ActualHeight), force: true);
    }

    /// <summary>
    /// Fast two-pass separable box blur + pre-baked PhotoDim tint into Pbgra32 (opaque 1:1 software compositing).
    /// </summary>
    private static BitmapSource ProcessPhotoForDisplay(BitmapSource src, int radiusPx, double dim)
    {
        double targetW = radiusPx > 0 ? 480.0 : 760.0;
        double scale = Math.Min(1.0, targetW / Math.Max(1, src.PixelWidth));
        BitmapSource work = scale < 0.98
            ? new TransformedBitmap(src, new ScaleTransform(scale, scale))
            : src;
        if (work.Format != PixelFormats.Pbgra32)
            work = new FormatConvertedBitmap(work, PixelFormats.Pbgra32, null, 0);

        int w = work.PixelWidth, h = work.PixelHeight;
        int stride = w * 4;
        var pixels = new byte[h * stride];
        work.CopyPixels(pixels, stride, 0);

        if (radiusPx > 0)
        {
            var temp = new byte[h * stride];
            int r = Math.Clamp((int)Math.Round(radiusPx * scale), 1, 20);
            void BoxPass()
            {
                for (int y = 0; y < h; y++)
                {
                    int rowOff = y * stride;
                    for (int x = 0; x < w; x++)
                    {
                        int sr = 0, sg = 0, sb = 0, cnt = 0;
                        int x0 = Math.Max(0, x - r), x1 = Math.Min(w - 1, x + r);
                        for (int kx = x0; kx <= x1; kx++)
                        {
                            int p = rowOff + kx * 4;
                            sb += pixels[p]; sg += pixels[p + 1]; sr += pixels[p + 2];
                            cnt++;
                        }
                        int dst = rowOff + x * 4;
                        temp[dst] = (byte)(sb / cnt);
                        temp[dst + 1] = (byte)(sg / cnt);
                        temp[dst + 2] = (byte)(sr / cnt);
                        temp[dst + 3] = 255;
                    }
                }
                for (int x = 0; x < w; x++)
                {
                    for (int y = 0; y < h; y++)
                    {
                        int sr = 0, sg = 0, sb = 0, cnt = 0;
                        int y0 = Math.Max(0, y - r), y1 = Math.Min(h - 1, y + r);
                        for (int ky = y0; ky <= y1; ky++)
                        {
                            int p = ky * stride + x * 4;
                            sb += temp[p]; sg += temp[p + 1]; sr += temp[p + 2];
                            cnt++;
                        }
                        int dst = y * stride + x * 4;
                        pixels[dst] = (byte)(sb / cnt);
                        pixels[dst + 1] = (byte)(sg / cnt);
                        pixels[dst + 2] = (byte)(sr / cnt);
                        pixels[dst + 3] = 255;
                    }
                }
            }
            BoxPass();
            if (radiusPx >= 8) BoxPass();
        }

        // Pre-bake the dark tint (#06080E at PhotoDim) so IslandShape doesn't alpha-blend the whole window every frame
        double keep = 1.0 - Math.Clamp(dim, 0.0, 0.90);
        double addB = 0x0E * dim, addG = 0x08 * dim, addR = 0x06 * dim;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i]     = (byte)Math.Min(255, pixels[i] * keep + addB);
            pixels[i + 1] = (byte)Math.Min(255, pixels[i + 1] * keep + addG);
            pixels[i + 2] = (byte)Math.Min(255, pixels[i + 2] * keep + addR);
            pixels[i + 3] = 255;
        }

        var wb = new WriteableBitmap(w, h, 96, 96, PixelFormats.Pbgra32, null);
        wb.WritePixels(new Int32Rect(0, 0, w, h), pixels, stride, 0);
        wb.Freeze();
        return wb;
    }

    private bool HasPhoto => _photoBrush != null || PhotoHost.Visibility == Visibility.Visible;
}
