using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DynamicIsland.Services;

/// <summary>
/// Wallpaper-backed theme presets across 3 categories (Phong cảnh, Mộng mơ, Nền tối).
/// Each preset embeds a real 16:9 wallpaper resource and coordinates IslandColor, AccentA, AccentB,
/// and sky tones directly from the image palette.
/// </summary>
public static class SkinPresets
{
    public sealed record Preset(
        string Id,
        string Name,
        string Category, // "landscape", "dream", "dark"
        string SkyTop,
        string SkyBottom,
        string IslandBg,
        string AccentA,
        string AccentB);

    public static readonly Preset[] All =
    [
        // Phong cảnh (4)
        new("terraces", "Ruộng bậc thang", "landscape", "#B8B49B", "#646B2A", "#2D380B", "#AEC722", "#66BAC7"),
        new("forest-lake", "Hồ trong rừng", "landscape", "#8D9491", "#4A5840", "#283814", "#B0C730", "#68C7A2"),
        new("desert-oasis", "Ốc đảo sa mạc", "landscape", "#7A5148", "#664F36", "#38220E", "#C76B30", "#45BBC7"),
        new("crystal-city", "Thành pha lê", "landscape", "#294F76", "#4A678A", "#0A1F38", "#447AC7", "#30C7BD"),

        // Mộng mơ & Hoàng hôn (4)
        new("moon-castle", "Lâu đài trăng", "dream", "#39477E", "#36577D", "#0B1738", "#3E70C7", "#C7996D"),
        new("cloud-citadel", "Thành trên mây", "dream", "#7A98B5", "#767B7C", "#37382C", "#3377C7", "#C7A36D"),
        new("sunset-tower", "Tháp hoàng hôn", "dream", "#634559", "#141416", "#312938", "#EF8F59", "#C76685"),
        new("fairy-woods", "Rừng tiên", "dream", "#2E453C", "#234833", "#0C2B24", "#2EC7B4", "#82C752"),

        // Nền tối (10)
        new("race-paint", "Sơn đua", "dark", "#20263F", "#48143D", "#2B1238", "#C71586", "#922EC7"),
        new("neon-bros", "Huynh đệ neon", "dark", "#222E37", "#242131", "#131A22", "#6D9FC7", "#815AC7"),
        new("crimson-mask", "Mặt nạ đỏ thẫm", "dark", "#1A2C42", "#121F30", "#080F1C", "#3F92C7", "#C71F56"),
        new("iron-knight", "Hiệp sĩ sắt", "dark", "#3C4E5F", "#2F3B41", "#202C38", "#6D9DC7", "#A890E0"),
        new("candy-orbit", "Quỹ đạo kẹo", "dark", "#412A3C", "#2E1D2D", "#100A1D", "#C76D78", "#9057C7"),
        new("red-sentinel", "Lính gác đỏ", "dark", "#2C3238", "#232123", "#2C2D31", "#6DA8C7", "#C76D57"),
        new("demon-hand", "Tay quỷ", "dark", "#121722", "#181416", "#1B1A28", "#3E72C7", "#C73428"),
        new("thunder-sword", "Kiếm sấm", "dark", "#2D3049", "#040409", "#121624", "#6D73C7", "#CE90E0"),
        new("obsidian-guard", "Hộ vệ hắc thạch", "dark", "#7A7D81", "#916C51", "#382A24", "#CE5F44", "#C7B562"),
        new("shadow-ronin", "Bóng lãng khách", "dark", "#1D3335", "#121D1E", "#0D191B", "#6DC3C7", "#9099E0"),
    ];

    public static Preset? Find(string? id) =>
        string.IsNullOrEmpty(id) ? null : All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    public static BitmapSource Render(Preset p, int decodeWidth = 640)
    {
        var bi = new BitmapImage();
        bi.BeginInit();
        bi.UriSource = new Uri($"pack://application:,,,/Assets/Skins/{p.Id}.jpg", UriKind.Absolute);
        bi.CacheOption = BitmapCacheOption.OnLoad;
        if (decodeWidth > 0) bi.DecodePixelWidth = decodeWidth;
        bi.EndInit();
        bi.Freeze();
        return bi;
    }

    public static Color Parse(string hex)
    {
        try { return (Color)ColorConverter.ConvertFromString(hex); }
        catch { return Color.FromRgb(0x38, 0xBD, 0xF8); }
    }
}
