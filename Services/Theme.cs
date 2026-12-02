using System.Windows;
using System.Windows.Media;

namespace DynamicIsland.Services;

/// <summary>
/// Swaps the app-wide brushes: dark / light theme, island colour and the "liquid glass" look
/// (see-through tint, light rim along the edge and a soft specular shine at the top).
/// </summary>
public static class Theme
{
    public static readonly string[] Palette =
    [
        "#000000", "#1C1C1E", "#1B2A4A", "#16324F", "#123B32",
        "#3A1F4D", "#4A1C2C", "#4A2E12", "#2E2E2E", "#0F3D3E",
    ];

    public static void Apply(bool dark, string islandHex, double glass = 1, string accentHex = "")
    {
        var island = Parse(islandHex) ?? Colors.Black;
        byte a = (byte)Math.Round(Math.Clamp(glass, 0.4, 1) * 255);
        var r = Application.Current.Resources;
        r["Accent"] = Solid(accentHex.Length > 0 && Parse(accentHex) is Color ac ? ac : Color.FromRgb(0x30, 0xD1, 0x58));

        var cardAlpha = (byte)Math.Round(Math.Clamp(Settings.Current.CardDim, 15, 85) / 100.0 * 255);
        var cardHover = (byte)Math.Min(242, cardAlpha + 36);
        var glassTop = (byte)Math.Min(235, cardAlpha + 22);
        var glassBot = (byte)Math.Min(245, cardAlpha + 42);

        // Always use crisp dark smoky cards + pure bright text/icons (no milky white haze)
        r["IslandBg"] = Solid(Color.FromArgb(a, island.R, island.G, island.B));
        r["GlassRim"] = Gradient(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF), 0.0, 0.8);
        r["GlassShine"] = Solid(Colors.Transparent);
        r["TileBg"] = Solid(Color.FromArgb(cardAlpha, 0x0A, 0x0D, 0x14));
        r["TileBgHover"] = Solid(Color.FromArgb(cardHover, 0x13, 0x18, 0x24));
        r["TileStroke"] = Gradient(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF));
        r["GlassCardBg"] = Gradient(Color.FromArgb(glassTop, 0x0E, 0x12, 0x1B), Color.FromArgb(glassBot, 0x07, 0x09, 0x0F));
        r["Fg"] = Solid(Colors.White);
        r["Fg2"] = Solid(Colors.White);
        r["Fg3"] = Solid(Color.FromRgb(0xEB, 0xF0, 0xFA));
        r["TrackBg"] = Solid(Color.FromArgb(0x48, 0xFF, 0xFF, 0xFF));
        r["ChipBg"] = Solid(Color.FromArgb((byte)Math.Min(230, cardAlpha + 28), 0x0E, 0x13, 0x1E));
        r["PlayBg"] = Solid(Colors.White);
        r["PlayFg"] = Solid(Colors.Black);
    }

    public static Color? Parse(string hex)
    {
        try { return (Color)ColorConverter.ConvertFromString(hex); }
        catch { return null; }
    }

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t),
        (byte)(a.G + (b.G - a.G) * t),
        (byte)(a.B + (b.B - a.B) * t));

    private static SolidColorBrush Solid(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static LinearGradientBrush Gradient(Color top, Color bottom, double from = 0, double to = 1)
    {
        var b = new LinearGradientBrush
        {
            StartPoint = new Point(0.5, from),
            EndPoint = new Point(0.5, to),
            GradientStops = { new GradientStop(top, 0), new GradientStop(bottom, 1) },
        };
        b.Freeze();
        return b;
    }
}
