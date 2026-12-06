using System.Windows;
using System.Windows.Media;

namespace DynamicIsland.Views;

/// <summary>
/// Lightweight, zero-shader vector renderer for all 12 real animated island border & music effects.
/// Features HSL color smoothing, incremental flow-phase accumulation (no backward jumps),
/// real-time beat-transient detection, FFT spectrum support, diffused multi-layer blooms,
/// and guaranteed-inward Outline/PetOrb contour tracking.
/// </summary>
public sealed class IslandEffectView : FrameworkElement
{
    public static readonly (string Id, string Name, string Sub, bool UsesDualColor)[] AllEffects =
    [
        ("none", "Không hiệu ứng", "Tắt hiệu ứng", false),
        ("eq", "Thanh EQ", "Sóng nhạc theo tần số", true),
        ("breathe", "Hít thở", "Nhịp sáng êm theo beat", true),
        ("vu", "VU cổ điển", "Đèn LED & đỉnh nhịp", false),
        ("bass", "Bass Drop", "Sóng xung kích nhịp trầm", true),
        ("neon", "Neon", "Tia sáng quỹ đạo mượt", true),
        ("aurora", "Cực quang", "Dải màu chuyển động", true),
        ("lightning", "Tia sét", "Tia điện nhịp cao", true),
        ("wave", "Sóng nước", "Sóng kép dâng theo nhạc", true),
        ("marquee", "Đèn chạy", "Hạt LED lượn theo nhịp", true),
        ("sparkle", "Lấp lánh", "Sao băng nhịp treble", true),
        ("heartbeat", "Nhịp tim", "Mạch ECG theo nhịp bass", true),
    ];

    private sealed class ContourData
    {
        public required Point[] Pts;
        public required double[] CumLen;
        public required double TotalLen;
        public required Rect Bounds;
    }

    private string _kind = "none";
    private double _phase;
    private double _flowPhase;
    private double _renderAccum;
    private double _lastRenderW;
    private double _lastRenderH;
    private string _lastRenderKind = "";
    private bool _idleSettled;
    private double _energy;
    private double _bass;
    private double _mid;
    private double _treble;
    private double _bassAvg;
    private double _beat;
    private double _bassWavePos = 1.0;
    private double _vuPeakHold;
    private double _cornerRadius = 18;
    private readonly double[] _smoothBands = new double[28];

    private bool _colorsInit;
    private Color _curPrimary = Color.FromRgb(0x38, 0xBD, 0xF8);
    private Color _curSecondary = Color.FromRgb(0xA8, 0x55, 0xF7);
    private Color _curTertiary = Color.FromRgb(0x63, 0x66, 0xF1);
    private Color _targetPrimary = Color.FromRgb(0x38, 0xBD, 0xF8);
    private Color _targetSecondary = Color.FromRgb(0xA8, 0x55, 0xF7);

    private Geometry? _outline;
    private Geometry? _cachedOutline;
    private double _cachedW = -1, _cachedH = -1, _cachedR = -1;
    private List<ContourData> _contours = [];

    /// <summary>Optional custom outline (e.g. pill + detached Pet Orb / liquid merge bridge).</summary>
    public Geometry? Outline
    {
        get => _outline;
        set
        {
            if (ReferenceEquals(_outline, value)) return;
            _outline = value;
            _cachedOutline = null;
        }
    }

    /// <summary>Width of the main pill excluding detached PetOrb (used by inner effects like EQ/VU/Wave).</summary>
    public double PillWidth { get; set; }

    public string Kind
    {
        get => _kind;
        set
        {
            var next = value ?? "none";
            if (_kind == next) return;
            _kind = next;
            _idleSettled = false;
            InvalidateVisual();
        }
    }

    public void SetColors(Color primary, Color secondary)
    {
        _targetPrimary = primary;
        _targetSecondary = secondary;
        if (!_colorsInit)
        {
            _colorsInit = true;
            _curPrimary = primary;
            _curSecondary = secondary;
            _curTertiary = ComputeHarmonicMid(primary, secondary);
        }
    }

    public static Color HarmonicSecondary(Color c)
    {
        RgbToHsl(c, out double h, out double s, out double l);
        // Gentle 38-degree analogous shift so dual-color effects blend smoothly instead of clashing
        double h2 = (h + 38.0) % 360.0;
        double s2 = Math.Clamp(Math.Max(s, 0.60), 0.52, 0.92);
        double l2 = Math.Clamp(l < 0.45 ? 0.58 : l > 0.75 ? 0.65 : l, 0.48, 0.72);
        return HslToRgb(h2, s2, l2);
    }

    public void Step(double dt, double audioPeak, double cornerRadius, float[]? bands = null, double? bassBeat = null)
    {
        dt = Math.Clamp(dt, 0.001, 0.1);
        _phase += dt;
        _cornerRadius = Math.Max(4, cornerRadius);

        // Smooth HSL color transitions (~0.55s crossfade, never snaps or turns muddy gray)
        bool colorsMoving = Math.Abs(_curPrimary.R - _targetPrimary.R) + Math.Abs(_curPrimary.G - _targetPrimary.G) + Math.Abs(_curPrimary.B - _targetPrimary.B)
                          + Math.Abs(_curSecondary.R - _targetSecondary.R) + Math.Abs(_curSecondary.G - _targetSecondary.G) + Math.Abs(_curSecondary.B - _targetSecondary.B) > 2;
        double colorAlpha = 1.0 - Math.Exp(-dt * 4.2);
        _curPrimary = LerpHsl(_curPrimary, _targetPrimary, colorAlpha);
        _curSecondary = LerpHsl(_curSecondary, _targetSecondary, colorAlpha);
        _curTertiary = ComputeHarmonicMid(_curPrimary, _curSecondary);

        // Extract Bass / Mid / Treble + 28 spectrum bars
        double rawPeak = Math.Clamp(audioPeak, 0, 1);
        double rawBass, rawMid, rawTreble;
        if (bands != null && bands.Length >= 24)
        {
            double bSum = 0, mSum = 0, tSum = 0;
            int n = bands.Length;
            int bEnd = Math.Max(1, n / 7);
            int mEnd = Math.Max(bEnd + 1, n / 2);
            for (int i = 0; i < n; i++)
            {
                double v = Math.Clamp(bands[i], 0, 1);
                if (i < bEnd) bSum += v;
                else if (i < mEnd) mSum += v;
                else tSum += v;
            }
            rawBass = Math.Clamp(bSum / bEnd * 1.15, 0, 1);
            rawMid = Math.Clamp(mSum / Math.Max(1, mEnd - bEnd) * 1.25, 0, 1);
            rawTreble = Math.Clamp(tSum / Math.Max(1, n - mEnd) * 1.45, 0, 1);
            rawPeak = Math.Max(rawPeak, rawBass * 0.7 + rawMid * 0.3);

            for (int i = 0; i < _smoothBands.Length; i++)
            {
                int idx = Math.Clamp(i * n / _smoothBands.Length, 0, n - 1);
                double target = Math.Clamp(bands[idx] * 1.25, 0, 1);
                double rate = target > _smoothBands[i] ? 26.0 : 8.5;
                _smoothBands[i] += (target - _smoothBands[i]) * Math.Min(1, dt * rate);
            }
        }
        else
        {
            rawBass = rawPeak;
            rawMid = rawPeak * 0.85;
            rawTreble = rawPeak * 0.72;
            for (int i = 0; i < _smoothBands.Length; i++)
            {
                double wave = 0.28 + 0.72 * Math.Abs(Math.Sin(_phase * (3.8 + (i % 5) * 0.65) + i * 0.42));
                double target = rawPeak > 0.01 ? Math.Clamp(rawPeak * 1.25 * wave, 0, 1) : 0.06 * wave;
                double rate = target > _smoothBands[i] ? 22.0 : 7.5;
                _smoothBands[i] += (target - _smoothBands[i]) * Math.Min(1, dt * rate);
            }
        }

        // Musical envelope smoothing (fast attack, natural decay)
        _energy += (rawPeak - _energy) * Math.Min(1, dt * (rawPeak > _energy ? 24.0 : 6.5));
        _bass += (rawBass - _bass) * Math.Min(1, dt * (rawBass > _bass ? 28.0 : 7.5));
        _mid += (rawMid - _mid) * Math.Min(1, dt * (rawMid > _mid ? 22.0 : 7.0));
        _treble += (rawTreble - _treble) * Math.Min(1, dt * (rawTreble > _treble ? 26.0 : 8.5));

        // Beat / kick transient detector (prefer 4-step FFT bassBeat when available)
        if (bassBeat is double bb)
        {
            double clamped = Math.Clamp(bb, 0, 1);
            if (clamped > 0.35 && _beat < 0.25 && _bassWavePos > 0.55) _bassWavePos = 0;
            _beat = clamped > _beat ? clamped : _beat + (clamped - _beat) * Math.Min(1, dt * 10.0);
        }
        else
        {
            _bassAvg += (_bass - _bassAvg) * Math.Min(1, dt * 3.2);
            double diff = _bass - _bassAvg;
            if (diff > 0.045 || (_bass > 0.55 && _beat < 0.25))
            {
                double hit = Math.Clamp(diff * 5.8 + _bass * 0.35, 0, 1);
                if (hit > _beat)
                {
                    _beat = hit;
                    if (_bassWavePos > 0.55) _bassWavePos = 0;
                }
            }
            _beat *= Math.Exp(-dt * 8.0);
        }
        _bassWavePos = Math.Min(1.2, _bassWavePos + dt * (1.4 + _bass * 1.3));

        // Peak-hold for VU meter
        double vuLevel = Math.Clamp(_energy * 0.92 + _beat * 0.22, 0, 1);
        if (vuLevel >= _vuPeakHold) _vuPeakHold = vuLevel;
        else _vuPeakHold = Math.Max(0, _vuPeakHold - dt * 0.55);

        // Incremental flow phase (never jumps backward when audio drops!)
        double flowSpeed = 0.26 + _energy * 0.56 + _beat * 0.62;
        _flowPhase += dt * flowSpeed;

        if (_kind == "none" || string.IsNullOrEmpty(_kind)) return;

        bool layoutChanged = _lastRenderKind != _kind
            || Math.Abs(ActualWidth - _lastRenderW) > 1.5
            || Math.Abs(ActualHeight - _lastRenderH) > 1.5;

        bool audioOnly = _kind is "bass" or "vu" or "eq";
        bool silentRest = audioOnly && !layoutChanged && !colorsMoving
            && rawPeak < 0.005 && _energy < 0.004 && _bass < 0.004 && _beat < 0.004
            && _vuPeakHold < 0.004 && _bassWavePos >= 1.0;
        if (silentRest)
        {
            if (_idleSettled) return;
            _idleSettled = true;
            _renderAccum = 0;
            _lastRenderKind = _kind;
            _lastRenderW = ActualWidth;
            _lastRenderH = ActualHeight;
            InvalidateVisual();
            return;
        }
        _idleSettled = false;

        // Pace layered-window redraws (~24fps when expanded in software mode, ~36fps when compact) to keep UI fluid
        _renderAccum += dt;
        bool sw = RenderOptions.ProcessRenderMode == System.Windows.Interop.RenderMode.SoftwareOnly;
        double minInterval = ActualHeight > 60 ? (sw ? 1.0 / 24.0 : 1.0 / 32.0) : (sw ? 1.0 / 32.0 : 1.0 / 48.0);
        if (!layoutChanged && _renderAccum < minInterval) return;

        _renderAccum = 0;
        _lastRenderKind = _kind;
        _lastRenderW = ActualWidth;
        _lastRenderH = ActualHeight;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 10 || h < 10 || string.IsNullOrEmpty(_kind) || _kind == "none") return;

        double r = Math.Min(_cornerRadius, Math.Min(w, h) * 0.5);
        bool needsContours = _kind is "neon" or "lightning" or "marquee" or "sparkle";
        if (needsContours)
        {
            EnsureContours(w, h, r);
            if (_contours.Count == 0) return;
        }

        switch (_kind)
        {
            case "neon": DrawNeon(dc, w, h, r); break;
            case "aurora": DrawAurora(dc, w, h, r); break;
            case "eq": DrawEqualizer(dc, w, h, r); break;
            case "breathe": DrawBreathe(dc, w, h, r); break;
            case "vu": DrawVuMeter(dc, w, h, r); break;
            case "bass": DrawBassDrop(dc, w, h, r); break;
            case "lightning": DrawLightning(dc, w, h, r); break;
            case "wave": DrawWaterWave(dc, w, h, r); break;
            case "marquee": DrawMarquee(dc, w, h, r); break;
            case "sparkle": DrawSparkles(dc, w, h, r); break;
            case "heartbeat": DrawHeartbeat(dc, w, h, r); break;
        }
    }

    private void EnsureContours(double w, double h, double r)
    {
        if (ReferenceEquals(_cachedOutline, _outline)
            && Math.Abs(_cachedW - w) < 0.5
            && Math.Abs(_cachedH - h) < 0.5
            && Math.Abs(_cachedR - r) < 0.5
            && _contours.Count > 0)
            return;

        _cachedOutline = _outline;
        _cachedW = w;
        _cachedH = h;
        _cachedR = r;
        _contours = [];

        Geometry src = _outline ?? new RectangleGeometry(new Rect(1.5, 1.5, Math.Max(4, w - 3), Math.Max(4, h - 3)), Math.Max(2, r - 1), Math.Max(2, r - 1));
        var path = src.GetFlattenedPathGeometry(2.2, ToleranceType.Absolute);
        foreach (var fig in path.Figures)
        {
            var rawPts = new List<Point> { fig.StartPoint };
            foreach (var seg in fig.Segments)
            {
                if (seg is PolyLineSegment pls) rawPts.AddRange(pls.Points);
                else if (seg is LineSegment ls) rawPts.Add(ls.Point);
            }
            if (fig.IsClosed && rawPts.Count > 1 && (rawPts[0] - rawPts[^1]).Length > 0.5)
                rawPts.Add(rawPts[0]);
            if (rawPts.Count < 3) continue;

            // Normalize winding to Clockwise in screen coords (+X right, +Y down) so (-dir.Y, dir.X) ALWAYS points INWARD!
            double signedArea2 = 0;
            for (int i = 0; i < rawPts.Count - 1; i++)
                signedArea2 += rawPts[i].X * rawPts[i + 1].Y - rawPts[i + 1].X * rawPts[i].Y;
            if (signedArea2 < 0)
                rawPts.Reverse();

            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            var pts = rawPts.ToArray();
            if (_outline != null)
            {
                // Inset along guaranteed inward normal so rim strokes and bolts never get clipped by Clip = Outline
                var insetPts = new Point[pts.Length];
                for (int i = 0; i < pts.Length; i++)
                {
                    Point prev = pts[i == 0 ? pts.Length - 2 : i - 1];
                    Point next = pts[i == pts.Length - 1 ? 1 : i + 1];
                    Vector d = next - prev;
                    if (d.LengthSquared > 0.0001) d.Normalize();
                    Vector inward = new(-d.Y, d.X);
                    insetPts[i] = new Point(pts[i].X + inward.X * 1.8, pts[i].Y + inward.Y * 1.8);
                }
                pts = insetPts;
            }

            var cum = new double[pts.Length];
            double total = 0;
            for (int i = 0; i < pts.Length; i++)
            {
                if (pts[i].X < minX) minX = pts[i].X;
                if (pts[i].Y < minY) minY = pts[i].Y;
                if (pts[i].X > maxX) maxX = pts[i].X;
                if (pts[i].Y > maxY) maxY = pts[i].Y;
                if (i > 0) total += (pts[i] - pts[i - 1]).Length;
                cum[i] = total;
            }
            if (total < 4) continue;
            _contours.Add(new ContourData
            {
                Pts = pts,
                CumLen = cum,
                TotalLen = total,
                Bounds = new Rect(minX, minY, Math.Max(4, maxX - minX), Math.Max(4, maxY - minY)),
            });
        }
    }

    private static (Point Pos, Vector Inward) SampleContour(ContourData c, double t)
    {
        t = ((t % 1.0) + 1.0) % 1.0;
        double target = t * c.TotalLen;
        int lo = 0, hi = c.CumLen.Length - 2;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) >> 1;
            if (c.CumLen[mid] <= target) lo = mid;
            else hi = mid - 1;
        }
        double segStart = c.CumLen[lo];
        double segLen = Math.Max(0.0001, c.CumLen[lo + 1] - segStart);
        double frac = Math.Clamp((target - segStart) / segLen, 0, 1);
        Point a = c.Pts[lo], b = c.Pts[lo + 1];
        Point pos = new(a.X + (b.X - a.X) * frac, a.Y + (b.Y - a.Y) * frac);
        Vector dir = b - a;
        if (dir.LengthSquared > 0.0001) dir.Normalize();
        return (pos, new Vector(-dir.Y, dir.X));
    }

    private static StreamGeometry BuildContourSegment(ContourData c, double tStart, double fracLen, double inset = 0)
    {
        int steps = Math.Clamp((int)(c.TotalLen * fracLen / 3.5), 10, 48);
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            for (int i = 0; i <= steps; i++)
            {
                var (pt, n) = SampleContour(c, tStart + fracLen * i / steps);
                if (Math.Abs(inset) > 0.01) pt.Offset(n.X * inset, n.Y * inset);
                if (i == 0) ctx.BeginFigure(pt, false, false);
                else ctx.LineTo(pt, true, true);
            }
        }
        g.Freeze();
        return g;
    }

    /// <summary>Draws a smoothly diffused, multi-slice gradient arc with feathered ends (no hard steps or abrupt color breaks).</summary>
    private static void DrawDiffusedTrail(
        DrawingContext dc,
        ContourData c,
        double tStart,
        double totalArc,
        Color tailCol,
        Color midCol,
        Color headCol,
        double maxCoreWidth,
        double intensity,
        bool featherBothEnds = false)
    {
        const int slices = 8;
        double sliceLen = totalArc / slices;
        // Slight overlap between slices avoids hairline seams
        double overlap = sliceLen * 0.22;

        for (int i = 0; i < slices; i++)
        {
            double u = (i + 0.5) / slices;
            double envelope = featherBothEnds
                ? Math.Sin(u * Math.PI)
                : Math.Pow(u, 1.45); // smooth fade from tail (0) -> bright head (1)

            Color col = u < 0.5
                ? LerpHsl(tailCol, midCol, u * 2.0)
                : LerpHsl(midCol, headCol, (u - 0.5) * 2.0);

            var seg = BuildContourSegment(c, tStart + i * sliceLen, sliceLen + overlap);
            double wOuter = maxCoreWidth * (2.2 + envelope * 2.0);
            double wCore = maxCoreWidth * (0.45 + envelope * 0.75);

            byte aOuter = (byte)Math.Clamp(envelope * intensity * 58.0, 0, 95);
            byte aCore = (byte)Math.Clamp(envelope * intensity * 220.0, 0, 245);

            if (aOuter > 3)
                dc.DrawGeometry(null, FrozePen(FrozeBrush(Color.FromArgb(aOuter, col.R, col.G, col.B)), wOuter), seg);
            if (aCore > 6)
                dc.DrawGeometry(null, FrozePen(FrozeBrush(Color.FromArgb(aCore, col.R, col.G, col.B)), wCore), seg);
        }
    }

    private Rect PrimaryPillRect(double w, double h)
    {
        double pw = PillWidth > 10 ? Math.Min(w, PillWidth) : w;
        return new Rect(0, 0, pw, h);
    }

    private static SolidColorBrush FrozeBrush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static Pen FrozePen(Brush b, double width, bool round = true)
    {
        var p = new Pen(b, width);
        if (round) { p.StartLineCap = PenLineCap.Round; p.EndLineCap = PenLineCap.Round; p.LineJoin = PenLineJoin.Round; }
        p.Freeze();
        return p;
    }

    private static void GlowStroke(DrawingContext dc, Geometry geom, Color col, double coreWidth = 1.6, byte glowAlpha = 65)
    {
        var outer = FrozePen(FrozeBrush(Color.FromArgb(glowAlpha, col.R, col.G, col.B)), coreWidth * 3.2);
        var mid = FrozePen(FrozeBrush(Color.FromArgb((byte)Math.Min(255, glowAlpha * 2.0), col.R, col.G, col.B)), coreWidth * 1.8);
        var core = FrozePen(FrozeBrush(Color.FromArgb(240,
            (byte)Math.Min(255, col.R + 55), (byte)Math.Min(255, col.G + 55), (byte)Math.Min(255, col.B + 55))), coreWidth);
        dc.DrawGeometry(null, outer, geom);
        dc.DrawGeometry(null, mid, geom);
        dc.DrawGeometry(null, core, geom);
    }

    // 1. NEON: Smooth diffused dual-comet orbital light trails (no stepped joints or hard color breaks)
    private void DrawNeon(DrawingContext dc, double w, double h, double r)
    {
        double t = _flowPhase * 0.40;
        double arcLen = 0.28 + _beat * 0.06;
        double cw = (h < 50 ? 1.35 : 1.75) + _beat * 0.65;
        double intensity = 0.85 + _energy * 0.25 + _beat * 0.25;

        foreach (var c in _contours)
        {
            for (int arm = 0; arm < 2; arm++)
            {
                double baseT = t + arm * 0.5;
                Color cStart = arm == 0 ? _curSecondary : _curPrimary;
                Color cMid = _curTertiary;
                Color cEnd = arm == 0 ? _curPrimary : _curSecondary;
                Color headGlow = LerpHsl(cEnd, Colors.White, 0.35 + _beat * 0.2);

                DrawDiffusedTrail(dc, c, baseT, arcLen, cStart, cMid, headGlow, cw, intensity, featherBothEnds: false);
            }
        }
    }

    // 2. AURORA: Velvety cyclic diffused perimeter aura (bleeds softly inward, zero harsh seams)
    private void DrawAurora(DrawingContext dc, double w, double h, double r)
    {
        double angle = (_flowPhase * 80.0) % 360.0;
        double rad = angle * Math.PI / 180.0;
        Point start = new(0.5 - 0.5 * Math.Cos(rad), 0.5 - 0.5 * Math.Sin(rad));
        Point end = new(0.5 + 0.5 * Math.Cos(rad), 0.5 + 0.5 * Math.Sin(rad));

        Color c1 = _curPrimary;
        Color c2 = _curTertiary;
        Color c3 = _curSecondary;
        Color cSoftMid = LerpHsl(c1, c3, 0.5);

        // Cyclic seamless stops (start == end) so gradient wraps without any sharp break
        LinearGradientBrush MakeCyclicBrush(byte alpha)
        {
            Color A(Color col) => Color.FromArgb(alpha, col.R, col.G, col.B);
            var g = new LinearGradientBrush { StartPoint = start, EndPoint = end };
            g.GradientStops.Add(new GradientStop(A(c1), 0.00));
            g.GradientStops.Add(new GradientStop(A(c2), 0.25));
            g.GradientStops.Add(new GradientStop(A(c3), 0.50));
            g.GradientStops.Add(new GradientStop(A(cSoftMid), 0.75));
            g.GradientStops.Add(new GradientStop(A(c1), 1.00));
            g.Freeze();
            return g;
        }

        double pulse = 0.5 + 0.5 * Math.Sin(_phase * 2.0);
        double boost = Math.Clamp(0.65 + pulse * 0.2 + _energy * 0.35 + _beat * 0.35, 0.5, 1.35);

        var bloomBrush = MakeCyclicBrush((byte)Math.Clamp(38 * boost, 22, 85));
        var midBrush = MakeCyclicBrush((byte)Math.Clamp(92 * boost, 45, 165));
        var coreBrush = MakeCyclicBrush((byte)Math.Clamp(185 * boost, 110, 235));

        double baseW = (h < 50 ? 1.5 : 2.0) + _beat * 0.85;
        var pBloom = FrozePen(bloomBrush, baseW * 5.2, false);
        var pMid = FrozePen(midBrush, baseW * 2.6, false);
        var pCore = FrozePen(coreBrush, baseW * 0.95, false);

        if (_outline != null)
        {
            dc.DrawGeometry(null, pBloom, _outline);
            dc.DrawGeometry(null, pMid, _outline);
            dc.DrawGeometry(null, pCore, _outline);
            return;
        }
        var rect = new Rect(1.5, 1.5, Math.Max(2, w - 3), Math.Max(2, h - 3));
        double rr = Math.Max(2, r - 1);
        dc.DrawRoundedRectangle(null, pBloom, rect, rr, rr);
        dc.DrawRoundedRectangle(null, pMid, rect, rr, rr);
        dc.DrawRoundedRectangle(null, pCore, rect, rr, rr);
    }

    // 3. BREATHE: Deep rhythmic inhale/exhale halo + soft inward chest-breath wash (distinct from Aurora)
    private void DrawBreathe(DrawingContext dc, double w, double h, double r)
    {
        // Asymmetric inhale (fast rise) / exhale (slow release) breath curve
        double rawSin = Math.Sin(_phase * 1.45);
        double breath = Math.Pow(0.5 + 0.5 * rawSin, 1.6);
        double level = Math.Clamp(breath * 0.62 + _beat * 0.45 + _energy * 0.25, 0.06, 1.0);

        Color col = LerpHsl(_curPrimary, _curSecondary, breath * 0.35);
        byte coreA = (byte)Math.Clamp(28 + level * 205, 25, 235);

        // Soft interior breathing wash on compact pill (skip full-area wash when expanded for high FPS)
        if (h <= 60)
        {
            Geometry clip = _outline ?? new RectangleGeometry(new Rect(1, 1, Math.Max(2, w - 2), Math.Max(2, h - 2)), r, r);
            if (_outline == null) clip.Freeze();
            dc.PushClip(clip);
            var innerWash = new RadialGradientBrush(
                Color.FromArgb((byte)(10 + level * 42), col.R, col.G, col.B),
                Color.FromArgb((byte)(22 + level * 68), col.R, col.G, col.B))
            {
                Center = new Point(0.5, 0.5),
                GradientOrigin = new Point(0.5, 0.5),
                RadiusX = 0.55 + level * 0.35,
                RadiusY = 0.55 + level * 0.35,
            };
            innerWash.Freeze();
            dc.DrawRectangle(innerWash, null, new Rect(0, 0, w, h));
            dc.Pop();
        }

        // Breathing rim thickness swells noticeably on inhale and thins out on exhale
        double baseW = (h < 50 ? 0.9 : 1.2) + level * (h < 50 ? 2.4 : 3.2);
        var pBloom = FrozePen(FrozeBrush(Color.FromArgb((byte)(coreA * 0.24), col.R, col.G, col.B)), baseW * 3.8, false);
        var pMid = FrozePen(FrozeBrush(Color.FromArgb((byte)(coreA * 0.52), col.R, col.G, col.B)), baseW * 1.9, false);
        var pCore = FrozePen(FrozeBrush(Color.FromArgb(coreA, col.R, col.G, col.B)), baseW * 0.85, false);

        if (_outline != null)
        {
            dc.DrawGeometry(null, pBloom, _outline);
            dc.DrawGeometry(null, pMid, _outline);
            dc.DrawGeometry(null, pCore, _outline);
            return;
        }
        var rect = new Rect(1.5, 1.5, Math.Max(2, w - 3), Math.Max(2, h - 3));
        double rr = Math.Max(2, r - 1);
        dc.DrawRoundedRectangle(null, pBloom, rect, rr, rr);
        dc.DrawRoundedRectangle(null, pMid, rect, rr, rr);
        dc.DrawRoundedRectangle(null, pCore, rect, rr, rr);
    }

    // 4. EQUALIZER: Center-mirrored rounded spectrum capsules with smooth gradient
    private void DrawEqualizer(DrawingContext dc, double w, double h, double r)
    {
        Rect pill = PrimaryPillRect(w, h);
        double pw = pill.Width, ph = pill.Height;
        int bars = ph < 50 ? 14 : 26;
        double usableW = Math.Max(24, pw - Math.Min(pw * 0.35, r * 1.4));
        double x0 = pill.Left + (pw - usableW) / 2;
        double step = usableW / bars;
        double barW = Math.Max(2.0, step - (ph < 50 ? 1.8 : 2.6));
        double maxH = ph < 50 ? ph * 0.42 : Math.Min(22, ph * 0.30);

        for (int i = 0; i < bars; i++)
        {
            int distFromCenter = Math.Abs(i - (bars - 1) / 2);
            int bandIdx = Math.Clamp(distFromCenter * _smoothBands.Length / Math.Max(1, bars / 2), 0, _smoothBands.Length - 1);
            double bandVal = _smoothBands[bandIdx];
            double amp = Math.Clamp(0.12 + bandVal * 0.88 + _beat * 0.16 * Math.Exp(-distFromCenter * 0.25), 0.08, 1.0);
            double bh = Math.Max(2.2, maxH * amp);

            double colorFrac = (double)i / Math.Max(1, bars - 1);
            Color col = colorFrac < 0.5
                ? LerpHsl(_curPrimary, _curTertiary, colorFrac * 2)
                : LerpHsl(_curTertiary, _curSecondary, (colorFrac - 0.5) * 2);

            double bx = x0 + i * step + (step - barW) / 2;
            double by = pill.Bottom - bh - 2.0;
            dc.DrawRoundedRectangle(FrozeBrush(Color.FromArgb(215, col.R, col.G, col.B)), null, new Rect(bx, by, barW, bh), barW * 0.48, barW * 0.48);
        }
    }

    // 5. VU METER: Segmented stereo-style LED strip with smooth gravity peak-hold
    private void DrawVuMeter(DrawingContext dc, double w, double h, double r)
    {
        Rect pill = PrimaryPillRect(w, h);
        int cells = pill.Width < 180 ? 12 : 18;
        double totalW = Math.Min(pill.Width - Math.Max(16, r * 1.1), pill.Width < 180 ? 105 : 190);
        double x0 = pill.Left + (pill.Width - totalW) / 2;
        double cw = totalW / cells;
        double ledH = pill.Height < 50 ? 3.2 : 4.2;
        double y = pill.Bottom - ledH - 2.4;

        double active = Math.Clamp(_energy * 0.88 + _beat * 0.22, 0.05, 1.0) * cells;
        int holdIdx = Math.Clamp((int)Math.Round(_vuPeakHold * (cells - 1)), 0, cells - 1);

        for (int i = 0; i < cells; i++)
        {
            double frac = (double)i / Math.Max(1, cells - 1);
            Color col = frac < 0.58 ? Color.FromRgb(0x22, 0xC5, 0x5E)
                      : frac < 0.82 ? Color.FromRgb(0xFA, 0xCC, 0x15)
                      : Color.FromRgb(0xFB, 0x71, 0x85);
            bool isPeak = i == holdIdx && _vuPeakHold > 0.08;
            byte a = i < active || isPeak ? (byte)235 : (byte)42;
            double rx = x0 + i * cw + 1;
            double rw = Math.Max(2.0, cw - 2.0);
            if (isPeak)
            {
                dc.DrawRoundedRectangle(FrozeBrush(Color.FromArgb(85, col.R, col.G, col.B)), null,
                    new Rect(rx - 1, y - 1, rw + 2, ledH + 2), 1.6, 1.6);
            }
            dc.DrawRoundedRectangle(FrozeBrush(Color.FromArgb(a, col.R, col.G, col.B)), null,
                new Rect(rx, y, rw, ledH), 1.2, 1.2);
        }
    }

    // 6. BASS DROP: Symmetric side-cap kick bloom + expanding center shockwave + punchy rim flash
    private void DrawBassDrop(DrawingContext dc, double w, double h, double r)
    {
        double wave = Math.Clamp(_bassWavePos, 0, 1.0);
        double fade = Math.Clamp(1.0 - wave, 0.0, 1.0);
        double kick = Math.Clamp(_bass * 0.65 + _beat * 0.65, 0.08, 1.0);

        Rect pill = PrimaryPillRect(w, h);
        Geometry clip = _outline ?? new RectangleGeometry(new Rect(1, 1, Math.Max(2, w - 2), Math.Max(2, h - 2)), r, r);
        if (_outline == null) clip.Freeze();
        dc.PushClip(clip);

        // 1. Symmetric left & right cap radial blooms that punch inward on kick
        byte sideGlowA = (byte)Math.Clamp(35 + kick * 145, 25, 195);
        var leftBloom = new RadialGradientBrush(Color.FromArgb(sideGlowA, _curPrimary.R, _curPrimary.G, _curPrimary.B), Colors.Transparent)
        {
            Center = new Point(0.0, 0.5),
            GradientOrigin = new Point(0.0, 0.5),
            RadiusX = 0.28 + kick * 0.24,
            RadiusY = 0.95,
        };
        leftBloom.Freeze();
        var rightBloom = new RadialGradientBrush(Color.FromArgb(sideGlowA, _curSecondary.R, _curSecondary.G, _curSecondary.B), Colors.Transparent)
        {
            Center = new Point(1.0, 0.5),
            GradientOrigin = new Point(1.0, 0.5),
            RadiusX = 0.28 + kick * 0.24,
            RadiusY = 0.95,
        };
        rightBloom.Freeze();
        dc.DrawRectangle(leftBloom, null, pill);
        dc.DrawRectangle(rightBloom, null, pill);

        // 2. Smooth symmetric shockwave bands expanding from center outward to both ends
        if (fade > 0.03)
        {
            double cx = pill.Left + pill.Width * 0.5;
            double halfSpan = pill.Width * 0.5;
            double offset = wave * halfSpan;
            double bandW = Math.Max(14, pill.Width * (0.10 + fade * 0.08));
            Color waveCol = LerpHsl(_curPrimary, _curSecondary, wave);
            byte bandA = (byte)Math.Clamp(fade * (95 + kick * 135), 0, 210);

            void DrawShockBand(double centerX)
            {
                var bandRect = new Rect(centerX - bandW * 0.5, pill.Top, bandW, pill.Height);
                var gb = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0.5),
                    EndPoint = new Point(1, 0.5),
                };
                gb.GradientStops.Add(new GradientStop(Colors.Transparent, 0.0));
                gb.GradientStops.Add(new GradientStop(Color.FromArgb(bandA, waveCol.R, waveCol.G, waveCol.B), 0.5));
                gb.GradientStops.Add(new GradientStop(Colors.Transparent, 1.0));
                gb.Freeze();
                dc.DrawRectangle(gb, null, bandRect);
            }

            DrawShockBand(cx - offset);
            DrawShockBand(cx + offset);
        }
        dc.Pop();

        // 3. Crisp rim kick flash around the perimeter
        byte rimA = (byte)Math.Clamp(40 + kick * 175, 30, 225);
        double rimW = (h < 50 ? 1.4 : 1.9) + kick * 1.4;
        var rimBrush = new LinearGradientBrush(_curPrimary, _curSecondary, 0);
        rimBrush.Opacity = rimA / 255.0;
        rimBrush.Freeze();
        var rimPen = FrozePen(rimBrush, rimW, false);
        var glowPen = FrozePen(FrozeBrush(Color.FromArgb((byte)(rimA * 0.32), _curTertiary.R, _curTertiary.G, _curTertiary.B)), rimW * 3.0, false);

        if (_outline != null)
        {
            dc.DrawGeometry(null, glowPen, _outline);
            dc.DrawGeometry(null, rimPen, _outline);
            return;
        }
        var rect = new Rect(1.5, 1.5, Math.Max(2, w - 3), Math.Max(2, h - 3));
        double rr = Math.Max(2, r - 1);
        dc.DrawRoundedRectangle(null, glowPen, rect, rr, rr);
        dc.DrawRoundedRectangle(null, rimPen, rect, rr, rr);
    }

    // 7. LIGHTNING: Guaranteed-inward electric arcs + subtle branch, never clipped outside rim
    private void DrawLightning(DrawingContext dc, double w, double h, double r)
    {
        double t0 = _flowPhase * 0.48;
        double maxAmp = h < 50 ? 4.5 : 8.5;
        double amp = maxAmp * (0.45 + _treble * 0.55 + _beat * 0.55);

        foreach (var c in _contours)
        {
            int segs = h < 50 ? 14 : 20;
            var mainBolt = new StreamGeometry();
            var branchBolt = new StreamGeometry();
            bool hasBranch = false;
            Point branchRoot = default;

            using (var ctx = mainBolt.Open())
            {
                for (int i = 0; i <= segs; i++)
                {
                    double frac = (double)i / segs;
                    var (pt, inward) = SampleContour(c, t0 + frac * 0.24);
                    // Taper cleanly to 2.5px inside rim at endpoints, jitter strictly inward (positive inward normal)
                    double env = Math.Sin(frac * Math.PI);
                    double zigzag = Math.Abs(Math.Sin(frac * 29.0 + _phase * 18.0) * 0.65 + Math.Cos(frac * 47.0 - _phase * 27.0) * 0.35);
                    double inset = 2.6 + zigzag * amp * env;
                    pt.Offset(inward.X * inset, inward.Y * inset);
                    // Clamp strictly inside visual bounds so bolt is never clipped off-screen
                    pt = new Point(
                        Math.Clamp(pt.X, c.Bounds.Left + 2.0, c.Bounds.Right - 2.0),
                        Math.Clamp(pt.Y, c.Bounds.Top + 2.0, c.Bounds.Bottom - 2.0));
                    if (i == 0) ctx.BeginFigure(pt, false, false);
                    else ctx.LineTo(pt, true, true);
                    if (i == segs / 2) { branchRoot = pt; hasBranch = true; }
                }
            }
            mainBolt.Freeze();

            Color boltCol = LerpHsl(_curPrimary, Color.FromRgb(0x7D, 0xD3, 0xFC), 0.42);
            GlowStroke(dc, mainBolt, boltCol, (h < 50 ? 1.2 : 1.5) + _beat * 0.45, (byte)(65 + _beat * 70));

            if (hasBranch)
            {
                using (var bctx = branchBolt.Open())
                {
                    bctx.BeginFigure(branchRoot, false, false);
                    for (int j = 1; j <= 4; j++)
                    {
                        double bf = j / 4.0;
                        var (_, inward) = SampleContour(c, t0 + 0.12 + bf * 0.05);
                        double stepOff = bf * (h < 50 ? 5.0 : 9.0);
                        double perp = Math.Sin(j * 3.1 + _phase * 22.0) * (h < 50 ? 2.5 : 4.5);
                        Point bp = new(
                            Math.Clamp(branchRoot.X + inward.X * stepOff - inward.Y * perp, c.Bounds.Left + 2.5, c.Bounds.Right - 2.5),
                            Math.Clamp(branchRoot.Y + inward.Y * stepOff + inward.X * perp, c.Bounds.Top + 2.5, c.Bounds.Bottom - 2.5));
                        bctx.LineTo(bp, true, true);
                    }
                }
                branchBolt.Freeze();
                GlowStroke(dc, branchBolt, _curSecondary, h < 50 ? 0.85 : 1.1, (byte)(40 + _beat * 55));
            }
        }
    }

    // 8. WATER WAVE: Multi-layer rhythmic liquid tide with luminous crest highlight
    private void DrawWaterWave(DrawingContext dc, double w, double h, double r)
    {
        bool pushedClip = Clip == null;
        if (pushedClip)
        {
            Geometry clip = _outline ?? new RectangleGeometry(new Rect(1, 1, Math.Max(2, w - 2), Math.Max(2, h - 2)), r, r);
            if (_outline == null) clip.Freeze();
            dc.PushClip(clip);
        }

        Rect pill = PrimaryPillRect(w, h);
        bool compact = pill.Height < 50;
        for (int layer = 0; layer < 2; layer++)
        {
            double baseH = (compact ? 5.5 : 11.0) + layer * (compact ? 1.8 : 3.5)
                         + _bass * (compact ? 4.2 : 8.5)
                         + _beat * (compact ? 3.0 : 6.0);
            double amp = (compact ? 2.0 : 3.8) + _energy * (compact ? 3.2 : 5.8) + _beat * (compact ? 3.2 : 6.0);

            int steps = 56;
            var pts = new Point[steps + 1];
            for (int i = 0; i <= steps; i++)
            {
                double frac = (double)i / steps;
                double x = pill.Left + pill.Width * frac;
                double primary = Math.Sin(_flowPhase * (4.6 + layer * 1.3) + frac * (11.5 + layer * 2.2) + layer * 1.8) * amp;
                double chop = Math.Cos(_phase * 3.8 - frac * 17.5) * (amp * (0.16 + _beat * 0.18));
                double y = Math.Clamp(pill.Bottom - baseH + primary + chop, pill.Top + 4.0, pill.Bottom + 1.0);
                pts[i] = new Point(x, y);
            }

            var fillG = new StreamGeometry();
            var crestG = new StreamGeometry();
            using (var fc = fillG.Open())
            using (var cc = crestG.Open())
            {
                fc.BeginFigure(new Point(pill.Left, pill.Bottom + 2), true, true);
                fc.LineTo(pts[0], true, true);
                cc.BeginFigure(pts[0], false, false);

                for (int i = 1; i < pts.Length - 1; i++)
                {
                    var mid = new Point((pts[i].X + pts[i + 1].X) * 0.5, (pts[i].Y + pts[i + 1].Y) * 0.5);
                    fc.QuadraticBezierTo(pts[i], mid, true, true);
                    cc.QuadraticBezierTo(pts[i], mid, true, true);
                }
                fc.LineTo(pts[^1], true, true);
                cc.LineTo(pts[^1], true, true);
                fc.LineTo(new Point(pill.Right, pill.Bottom + 2), true, true);
            }
            fillG.Freeze();
            crestG.Freeze();

            Color layerCol = layer == 0 ? _curSecondary : _curPrimary;
            byte fillA = (byte)(layer == 0 ? 72 + _energy * 45 : 100 + _energy * 58);
            dc.DrawGeometry(FrozeBrush(Color.FromArgb(fillA, layerCol.R, layerCol.G, layerCol.B)), null, fillG);
            if (layer == 1)
            {
                Color crest = LerpHsl(layerCol, Colors.White, 0.42);
                dc.DrawGeometry(null, FrozePen(FrozeBrush(Color.FromArgb((byte)(135 + _beat * 85), crest.R, crest.G, crest.B)), 1.15), crestG);
            }
        }
        if (pushedClip) dc.Pop();
    }

    // 9. MARQUEE: Soft-halo gliding LED beads with smooth HSL cycle
    private void DrawMarquee(DrawingContext dc, double w, double h, double r)
    {
        double shift = _flowPhase * 0.24;
        foreach (var c in _contours)
        {
            int dots = Math.Clamp((int)(c.TotalLen / (h < 50 ? 11.0 : 20.0)), 14, 32);
            for (int i = 0; i < dots; i++)
            {
                double frac = (double)i / dots;
                double t = frac + shift;
                var (pt, _) = SampleContour(c, t);
                double wave = 0.5 + 0.5 * Math.Sin(_flowPhase * 7.5 - i * 0.55);
                double beatWave = wave * (0.65 + _energy * 0.35) + _beat * 0.35 * wave;
                double hueT = (frac + _flowPhase * 0.18) % 1.0;
                Color col = hueT < 0.5
                    ? LerpHsl(_curPrimary, _curSecondary, hueT * 2)
                    : LerpHsl(_curSecondary, _curPrimary, (hueT - 0.5) * 2);

                byte a = (byte)Math.Clamp(60 + beatWave * 190, 50, 245);
                double radius = (h < 50 ? 1.15 : 1.45) + beatWave * (h < 50 ? 0.55 : 0.9);
                if (beatWave > 0.25)
                    dc.DrawEllipse(FrozeBrush(Color.FromArgb((byte)(a * 0.3), col.R, col.G, col.B)), null, pt, radius * 2.1, radius * 2.1);
                dc.DrawEllipse(FrozeBrush(Color.FromArgb(a, col.R, col.G, col.B)), null, pt, radius, radius);
            }
        }
    }

    // 10. SPARKLES: Inset twinkling 4-point stars + soft bokeh glints reactive to treble & beat
    private void DrawSparkles(DrawingContext dc, double w, double h, double r)
    {
        double drift = _flowPhase * 0.05;
        foreach (var c in _contours)
        {
            int count = Math.Clamp((int)(c.TotalLen / (h < 50 ? 20.0 : 42.0)), 6, 14);
            for (int i = 0; i < count; i++)
            {
                double t = ((i * 0.6180339887) + drift) % 1.0;
                var (pt, n) = SampleContour(c, t);
                double inset = (h < 50 ? 3.2 : 4.6) + (i % 3) * 1.4;
                pt.Offset(n.X * inset, n.Y * inset);

                double tw = Math.Max(0, Math.Sin(_phase * (2.6 + (i % 4) * 0.55) + i * 1.9));
                double flare = Math.Clamp(tw * (0.75 + _treble * 0.6 + _beat * 0.55), 0, 1.35);
                if (flare < 0.16) continue;

                double sr = (h < 50 ? 2.1 : 2.9) * flare;
                Color baseCol = i % 3 == 0 ? _curPrimary : i % 3 == 1 ? _curSecondary : _curTertiary;
                Color starCol = LerpHsl(baseCol, Colors.White, 0.45);
                byte a = (byte)Math.Clamp(90 + flare * 130, 60, 250);

                var star = new StreamGeometry();
                using (var ctx = star.Open())
                {
                    ctx.BeginFigure(new Point(pt.X, pt.Y - sr), true, true);
                    ctx.LineTo(new Point(pt.X + sr * 0.26, pt.Y - sr * 0.26), true, true);
                    ctx.LineTo(new Point(pt.X + sr, pt.Y), true, true);
                    ctx.LineTo(new Point(pt.X + sr * 0.26, pt.Y + sr * 0.26), true, true);
                    ctx.LineTo(new Point(pt.X, pt.Y + sr), true, true);
                    ctx.LineTo(new Point(pt.X - sr * 0.26, pt.Y + sr * 0.26), true, true);
                    ctx.LineTo(new Point(pt.X - sr, pt.Y), true, true);
                    ctx.LineTo(new Point(pt.X - sr * 0.26, pt.Y - sr * 0.26), true, true);
                }
                star.Freeze();
                dc.DrawEllipse(FrozeBrush(Color.FromArgb((byte)(a * 0.25), baseCol.R, baseCol.G, baseCol.B)), null, pt, sr * 1.3, sr * 1.3);
                dc.DrawGeometry(FrozeBrush(Color.FromArgb(a, starCol.R, starCol.G, starCol.B)), null, star);
            }
        }
    }

    // 11. HEARTBEAT: Luminous traveling P-QRS-T ECG pulse inside lower pill band
    private void DrawHeartbeat(DrawingContext dc, double w, double h, double r)
    {
        Rect pill = PrimaryPillRect(w, h);
        double padX = Math.Min(pill.Width * 0.24, Math.Max(10, r * 0.85));
        double x0 = pill.Left + padX;
        double x1 = Math.Max(x0 + 16, pill.Right - padX);
        double span = x1 - x0;
        double sweep = (_flowPhase * 0.95) % 1.0;
        double beatX = sweep * span;
        double baseY = pill.Bottom - (pill.Height < 50 ? 6.0 : 8.5);
        double spikeAmp = (pill.Height < 50 ? 6.5 : 11.5) * (0.6 + _bass * 0.55 + _beat * 0.7);

        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            int steps = 60;
            for (int i = 0; i <= steps; i++)
            {
                double dx = span * i / steps;
                double dist = (dx - beatX) / Math.Max(14, span * 0.085);
                double ecg = 0;
                if (dist > -1.1 && dist < 1.1)
                {
                    if (dist is > -0.9 and < -0.4) ecg = -spikeAmp * 0.22 * Math.Sin((dist + 0.9) / 0.5 * Math.PI);
                    else if (dist is >= -0.24 and < 0.0) ecg = spikeAmp * 0.26;
                    else if (dist is >= 0.0 and < 0.28) ecg = -spikeAmp * Math.Sin(dist / 0.28 * Math.PI);
                    else if (dist is >= 0.28 and < 0.55) ecg = spikeAmp * 0.34 * Math.Sin((dist - 0.28) / 0.27 * Math.PI);
                }
                var pt = new Point(x0 + dx, Math.Clamp(baseY + ecg, pill.Top + 2, pill.Bottom - 2));
                if (i == 0) ctx.BeginFigure(pt, false, false);
                else ctx.LineTo(pt, true, true);
            }
        }
        g.Freeze();

        Color ecgCol = LerpHsl(_curPrimary, Color.FromRgb(0xFB, 0x71, 0x85), 0.38);
        GlowStroke(dc, g, ecgCol, pill.Height < 50 ? 1.25 : 1.55, (byte)(65 + _beat * 70));

        var headPt = new Point(x0 + beatX, baseY);
        Color dotCol = LerpHsl(ecgCol, Colors.White, 0.55);
        dc.DrawEllipse(FrozeBrush(Color.FromArgb(100, ecgCol.R, ecgCol.G, ecgCol.B)), null, headPt, 4.2, 4.2);
        dc.DrawEllipse(FrozeBrush(Color.FromArgb(245, dotCol.R, dotCol.G, dotCol.B)), null, headPt, 1.9, 1.9);
    }

    private static Color ComputeHarmonicMid(Color a, Color b) => LerpHsl(a, b, 0.5);

    private static Color LerpHsl(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        RgbToHsl(a, out double h1, out double s1, out double l1);
        RgbToHsl(b, out double h2, out double s2, out double l2);

        if (s1 < 0.02) h1 = h2;
        if (s2 < 0.02) h2 = h1;

        double dh = ((h2 - h1 + 540.0) % 360.0) - 180.0;
        double h = (h1 + dh * t + 360.0) % 360.0;
        double s = s1 + (s2 - s1) * t;
        double l = l1 + (l2 - l1) * t;
        byte alpha = (byte)Math.Round(a.A + (b.A - a.A) * t);
        Color rgb = HslToRgb(h, s, l);
        return Color.FromArgb(alpha, rgb.R, rgb.G, rgb.B);
    }

    private static void RgbToHsl(Color c, out double h, out double s, out double l)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        l = (max + min) * 0.5;
        double d = max - min;
        if (d < 0.0001) { h = 0; s = 0; return; }
        s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);
        if (max == r) h = (g - b) / d + (g < b ? 6.0 : 0.0);
        else if (max == g) h = (b - r) / d + 2.0;
        else h = (r - g) / d + 4.0;
        h *= 60.0;
    }

    private static Color HslToRgb(double h, double s, double l)
    {
        if (s <= 0.0001)
        {
            byte v = (byte)Math.Clamp(Math.Round(l * 255.0), 0, 255);
            return Color.FromRgb(v, v, v);
        }
        double q = l < 0.5 ? l * (1.0 + s) : l + s - l * s;
        double p = 2.0 * l - q;
        double hk = h / 360.0;
        double Hue2Rgb(double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            if (t < 1.0 / 6.0) return p + (q - p) * 6.0 * t;
            if (t < 0.5) return q;
            if (t < 2.0 / 3.0) return p + (q - p) * (2.0 / 3.0 - t) * 6.0;
            return p;
        }
        return Color.FromRgb(
            (byte)Math.Clamp(Math.Round(Hue2Rgb(hk + 1.0 / 3.0) * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round(Hue2Rgb(hk) * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round(Hue2Rgb(hk - 1.0 / 3.0) * 255.0), 0, 255));
    }
}
