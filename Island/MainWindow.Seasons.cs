using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>The animated season themes: runs the scene inside the island while it can be seen.</summary>
public partial class MainWindow
{
    private readonly DispatcherTimer _seasonTimer = new(DispatcherPriority.Background);
    private DateTime _seasonLast;

    /// <summary>Show the scene of the current theme (or none), and start / stop its animation.</summary>
    private void ApplyScene()
    {
        var kind = _settings.Scene ?? "";
        if (Array.IndexOf(Views.SeasonView.Kinds, kind) < 0) kind = "";
        Season.Kind = kind;
        Season.Visibility = kind.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        // liquid glass: the tiles become clear glass with a bright upper rim, so the colours show through them
        Theme.Apply(_settings.DarkTheme, _settings.IslandColor, _settings.GlassOpacity, _settings.AccentColor);
        ApplyLiquidBrushes();
        if (IsLoaded) RefreshLookControls();
        if (_seasonTimer.Interval == TimeSpan.Zero)
        {
            _seasonTimer.Interval = TimeSpan.FromMilliseconds(33);
            _seasonTimer.Tick += (_, _) => Measure("season scene", SeasonTick);
        }
        _seasonLast = DateTime.UtcNow;
        if (kind.Length > 0) _seasonTimer.Start(); else _seasonTimer.Stop();
        SeasonTick();
    }

    private readonly BitmapCache _seasonCache = new() { EnableClearType = false, SnapsToDevicePixels = false };

    private void SeasonTick()
    {
        if (Season.Kind.Length == 0) { _seasonTimer.Stop(); return; }
        var now = DateTime.UtcNow;
        double dt = (now - _seasonLast).TotalSeconds;
        _seasonLast = now;
        bool folded = _mode is Mode.Compact or Mode.Toast or Mode.Claude;
        Season.Compact = folded;
        // nobody sees it or a transition/drag/dock-hover is currently running — cache static bitmap and don't steal CPU frames
        if (_hidden || _fullscreenHidden || _gameMode || !IsVisible || _rendering || _dragging || _tabDockAnimating || _musicDockAnimating)
        {
            if ((_tabDockAnimating || _musicDockAnimating) && Season.Kind != "liquid" && Season.CacheMode == null)
                Season.CacheMode = _seasonCache;
            return;
        }
        if (Season.CacheMode != null) Season.CacheMode = null;
        // the folded pill is tiny: half the frame rate is plenty there
        // liquid glass doesn't move by itself (the glass work is on the backdrop): a few checks a second do
        _seasonTimer.Interval = TimeSpan.FromMilliseconds(Season.Kind == "liquid" ? 250 : folded ? 100 : 75);
        Season.Step(dt);
    }

    private static LinearGradientBrush Glass(byte top, byte bottom)
    {
        var b = new LinearGradientBrush(Color.FromArgb(top, 0xFF, 0xFF, 0xFF), Color.FromArgb(bottom, 0xFF, 0xFF, 0xFF), 90);
        b.Freeze();
        return b;
    }
}
