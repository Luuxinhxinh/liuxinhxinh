using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DynamicIsland.Views;

/// <summary>
/// Provides the transparent liuxinh brand mark and full logo (island castle + window bar + wordmark)
/// from embedded PNG resources without any opaque square background.
/// </summary>
public static class BrandArt
{
    public static readonly Color Ink = Color.FromRgb(0x06, 0x06, 0x09);
    public static readonly Color Accent = Color.FromRgb(0x38, 0xBD, 0xF8);
    public static readonly Color Orange = Color.FromRgb(0xFF, 0x8A, 0x5B);
    public static readonly Color Pink = Color.FromRgb(0xF0, 0x4E, 0x98);
    public static readonly Color Violet = Color.FromRgb(0x6D, 0x3B, 0xF5);
    public static readonly Color Deep = Color.FromRgb(0x17, 0x12, 0x3D);

    private static BitmapImage? _fullLogo;
    private static BitmapImage? _markLogo;

    public static BitmapImage Logo => _fullLogo ??= LoadResource("pack://application:,,,/Assets/logo.png");
    public static BitmapImage LogoMark => _markLogo ??= LoadResource("pack://application:,,,/Assets/logo_mark.png");

    private static BitmapImage LoadResource(string uri)
    {
        var bi = new BitmapImage();
        bi.BeginInit();
        bi.UriSource = new Uri(uri, UriKind.Absolute);
        bi.CacheOption = BitmapCacheOption.OnLoad;
        bi.EndInit();
        bi.Freeze();
        return bi;
    }

    public static void DrawIcon(DrawingContext dc, Rect r, double expand = 0, double blink = 0, double lookX = -0.6)
    {
        var bmp = r.Width < 40 ? LogoMark : Logo;
        dc.DrawImage(bmp, r);
    }
}
