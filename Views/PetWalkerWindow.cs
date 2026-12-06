using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland.Views;

/// <summary>
/// Transparent, click-through desktop companion window that lets the pet hop out of its orb
/// and chase/hang out beside the cursor across the screen.
/// </summary>
public sealed class PetWalkerWindow : Window
{
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() =>
        new NoSubtreeWindowAutomationPeer(this);

    public CharacterView Pet { get; }
    private readonly RotateTransform _tilt = new(0);
    private readonly TranslateTransform _hop = new(0, 0);
    private IntPtr _hwnd;
    private bool? _lastCaptureHidden;
    private int _lastPx = int.MinValue, _lastPy = int.MinValue;
    private double _lastScale = double.NaN, _lastTilt = double.NaN, _lastHopY = double.NaN;

    public double WindowDpi => VisualTreeHelper.GetDpi(this).DpiScaleX;

    public PetWalkerWindow()
    {
        Width = 260;
        Height = 260;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        IsHitTestVisible = false;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;

        Pet = new CharacterView
        {
            Width = 30,
            Height = 22,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Point(0.5, 0.5),
        };
        Pet.RenderTransform = new TransformGroup
        {
            Children = { _tilt, _hop },
        };

        var root = new Grid { Background = Brushes.Transparent, IsHitTestVisible = false };
        root.Children.Add(Pet);
        Content = root;

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            if (_hwnd != IntPtr.Zero)
            {
                const int WS_EX_TRANSPARENT = 0x20;
                const int WS_EX_NOACTIVATE = 0x08000000;
                int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
                Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, ex | Native.WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT);
            }
            ApplyCaptureExclusion(Settings.Current.CaptureHidden == true);
        };
    }

    public void ApplyCaptureExclusion(bool hidden)
    {
        if (_hwnd == IntPtr.Zero || _lastCaptureHidden == hidden) return;
        _lastCaptureHidden = hidden;
        try { Native.SetWindowDisplayAffinity(_hwnd, hidden ? Native.WDA_EXCLUDEFROMCAPTURE : 0); } catch { }
    }

    public void MovePhysical(int px, int py)
    {
        if (_hwnd == IntPtr.Zero || (_lastPx == px && _lastPy == py)) return;
        _lastPx = px;
        _lastPy = py;
        // SWP_NOSIZE (0x1) | SWP_NOZORDER (0x4) | SWP_NOREDRAW (0x8) | SWP_NOACTIVATE (0x10)
        Native.SetWindowPos(_hwnd, IntPtr.Zero, px, py, 0, 0, 0x0001 | 0x0004 | 0x0008 | 0x0010);
    }

    public void ResetMoveCache()
    {
        _lastPx = int.MinValue;
        _lastPy = int.MinValue;
    }

    public void SetVisualState(double scale, double tiltDeg, double hopY)
    {
        if (double.IsNaN(_lastScale) || Math.Abs(scale - _lastScale) > 0.002)
        {
            _lastScale = scale;
            Pet.ScaleFactor = scale;
            Pet.InvalidateVisual();
        }
        if (double.IsNaN(_lastTilt) || Math.Abs(tiltDeg - _lastTilt) > 0.1)
        {
            _lastTilt = tiltDeg;
            _tilt.Angle = tiltDeg;
        }
        if (double.IsNaN(_lastHopY) || Math.Abs(hopY - _lastHopY) > 0.1)
        {
            _lastHopY = hopY;
            _hop.Y = hopY;
        }
    }

    public void KeepTopmost()
    {
        if (_hwnd != IntPtr.Zero && IsVisible)
            Native.KeepTopmost(_hwnd);
    }
}
