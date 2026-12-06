using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Detached circular Pet Orb beside the compact island: floats 10 px to the right in Compact mode,
/// coalesces with the expanding island via a slow, visible metaball liquid neck ("two water drops merging")
/// and hands off into MenuBuddy in Expanded mode — and pinches cleanly back out on collapse.
/// Also supports PetFollowCursor: the pet hops out of the orb to chase the cursor on screen while the
/// empty orb melts back into the island, then re-emerges like a water droplet when the pet returns.
/// </summary>
public partial class MainWindow
{
    private const double PetOrbSize = 36;
    private const double PetOrbR = 18;
    private const double PetOrbGap = 10;
    private const double PetOrbAbsorbGap = -42;

    private enum WalkerState { Inside, Out, Returning }

    private readonly Spring _petOrbMerge = new(0) { Stiffness = 120, Damping = 19 };
    private bool _petOrbHopped;
    private bool _petOrbPinOutside;
    private double _lastOrbShapeM = -1;
    private bool _lastOrbActive;
    private long _nextOrbHopAt;
    private double _petOrbFloatPhase;

    private Views.PetWalkerWindow? _petWalker;
    private WalkerState _walkerState = WalkerState.Inside;
    private double _walkX, _walkY, _walkVx, _walkVy;
    private double _walkRunPhase;
    private double _walkScaleAnim = 1.0;
    private Views.CharacterMood _walkerMood = Views.CharacterMood.Idle;
    private bool _walkerMusicDance;
    private int _walkerTopmostCounter;
    private double _walkerMoveAcc, _walkerAnimAcc;
    private bool _walkerKeepMoving;

    private bool PetOn => _settings.PetEnabled && _settings.Character != "none";
    private bool UseDetachedOrb => PetOn && _settings.PetDetachedOrb && !_recording.IsRecording;

    /// <summary>True while the detached orb is shown in Compact OR animating a liquid merge/split.</summary>
    private bool OrbGeometryActive => UseDetachedOrb && ((_mode == Mode.Compact && _walkerState == WalkerState.Inside) || _petOrbMerge.Value < 0.992 || !_petOrbMerge.IsSettled);

    /// <summary>Horizontal room reserved beside the compact pill so Discord/CapsLock pills sit past the orb.</summary>
    private double PetOrbSideTaken => UseDetachedOrb && _mode == Mode.Compact && _walkerState == WalkerState.Inside
        ? (PetOrbGap + PetOrbSize * OrbSizeFactor) * UiScale : 0;

    private double PetSizeFactor => Math.Clamp(_settings.PetScale, 60, 360) / 100.0;
    private double OrbSizeFactor => Math.Clamp(1.0 + 0.30 * (PetSizeFactor - 1.0), 0.82, 1.42);
    private double OrbExtraWidth => Math.Ceiling(PetOrbGap + PetOrbR * (1.0 + OrbSizeFactor) + 8);

    private void InitPetOrb()
    {
        _petOrbMerge.Snap(_mode == Mode.Compact && UseDetachedOrb ? 0 : 1);
        PetOrbHost.MouseLeftButtonUp += (_, e) =>
        {
            if (PetOrbChar.Kind == "none" || !PetOrbHost.IsVisible) return;
            PetOrbChar.Emote();
            Kick(1.3);
            e.Handled = true;
        };
    }

    private void OnPetOrbModeChanged(Mode oldMode, Mode newMode)
    {
        if (!UseDetachedOrb)
        {
            HidePetWalkerImmediate();
            _petOrbMerge.Snap(1);
            PetOrbHost.Visibility = Visibility.Collapsed;
            MenuBuddy.BeginAnimation(OpacityProperty, null);
            MenuBuddy.Opacity = 1;
            return;
        }

        _petOrbHopped = false;
        _petOrbPinOutside = false;

        if (newMode == Mode.Compact)
        {
            // Slow, clearly visible liquid pinch-out from the shrinking pill
            _petOrbMerge.Stiffness = 115;
            _petOrbMerge.Damping = 2 * (_settings.Bouncy ? 0.84 : 0.95) * Math.Sqrt(115);
            _petOrbMerge.Target = _walkerState == WalkerState.Out ? 1 : 0;
            MenuBuddy.BeginAnimation(OpacityProperty, null);
            MenuBuddy.Opacity = 0;
            PetOrbChar.Kind = _settings.Character;
            PetOrbChar.Visibility = _walkerState == WalkerState.Inside ? Visibility.Visible : Visibility.Collapsed;
            PetOrbHost.Visibility = Visibility.Visible;
        }
        else
        {
            HidePetWalkerImmediate();
            // Slow, clearly visible liquid droplet gulp into the expanding island
            _petOrbMerge.Stiffness = 140;
            _petOrbMerge.Damping = 2 * 0.94 * Math.Sqrt(140);
            _petOrbMerge.Target = 1;
            if (newMode == Mode.Expanded)
            {
                MenuBuddy.BeginAnimation(OpacityProperty, null);
                MenuBuddy.Opacity = 0;
            }
            if (oldMode == Mode.Compact && _walkerState == WalkerState.Inside)
            {
                PetOrbChar.Kind = _settings.Character;
                PetOrbChar.Visibility = Visibility.Visible;
                PetOrbHost.Visibility = Visibility.Visible;
            }
        }
    }

    private void RefreshPetOrbState()
    {
        if (!UseDetachedOrb || !_settings.PetFollowCursor || _mode != Mode.Compact)
            HidePetWalkerImmediate();

        if (!UseDetachedOrb)
        {
            _petOrbMerge.Snap(1);
            PetOrbHost.Visibility = Visibility.Collapsed;
            MenuBuddy.BeginAnimation(OpacityProperty, null);
            MenuBuddy.Opacity = 1;
        }
        else
        {
            double target = _mode == Mode.Compact && _walkerState == WalkerState.Inside ? 0 : 1;
            _petOrbMerge.Snap(target);
            PetOrbHost.Visibility = target < 0.5 ? Visibility.Visible : Visibility.Collapsed;
            PetOrbChar.Visibility = _walkerState == WalkerState.Inside ? Visibility.Visible : Visibility.Collapsed;
            PetOrbHost.Opacity = 1;
            MenuBuddy.BeginAnimation(OpacityProperty, null);
            MenuBuddy.Opacity = 1;
            PetOrbChar.Kind = _settings.Character;
        }
        UpdateShape(false);
        StepPetOrb(0.016);
        if (_walkerState != WalkerState.Inside)
        {
            _walkerMoveAcc = 0.02;
            _walkerAnimAcc = 0.03;
            StartRendering();
        }
    }

    private void HidePetWalkerImmediate()
    {
        _walkerState = WalkerState.Inside;
        _petOrbPinOutside = false;
        _walkVx = 0;
        _walkVy = 0;
        _walkerMoveAcc = 0;
        _walkerAnimAcc = 0;
        _walkerKeepMoving = false;
        _petWalker?.ResetMoveCache();
        if (_petWalker != null && _petWalker.IsVisible)
            _petWalker.Hide();
        if (PetOrbChar.Visibility != Visibility.Visible)
            PetOrbChar.Visibility = Visibility.Visible;
    }

    private bool StepPetOrb(double dt)
    {
        if (!UseDetachedOrb)
        {
            if (PetOrbHost.Visibility == Visibility.Visible) PetOrbHost.Visibility = Visibility.Collapsed;
            return false;
        }

        _petOrbMerge.Step(dt);
        if (_petOrbMerge.Target <= 0.001 && Math.Abs(_petOrbMerge.Value) < 0.002 && _petOrbMerge.IsSettled)
        {
            _petOrbMerge.Snap(0);
            _petOrbPinOutside = false;
        }
        else if (_petOrbMerge.Target >= 0.999 && Math.Abs(_petOrbMerge.Value - 1) < 0.002 && _petOrbMerge.IsSettled)
            _petOrbMerge.Snap(1);

        double m = _petOrbMerge.Value;
        double w = Math.Max(20, double.IsNaN(Island.Width) ? _w.Value : Island.Width);
        double gap = PetOrbGap - m * (PetOrbGap - PetOrbAbsorbGap);
        double orbCx = w + PetOrbR + gap;
        double orbCy = PetOrbR;

        if ((_mode != Mode.Compact || _walkerState != WalkerState.Inside) && m >= 0.985 && _petOrbMerge.Target >= 0.99)
        {
            PetOrbHost.Visibility = Visibility.Collapsed;
            PetOrbHost.Opacity = 1;
            if (_mode == Mode.Expanded)
            {
                MenuBuddy.Opacity = 1;
                if (!_petOrbHopped)
                {
                    _petOrbHopped = true;
                    MenuBuddy.Hop(0.6);
                }
            }
            return !_petOrbMerge.IsSettled;
        }

        PetOrbHost.Visibility = Visibility.Visible;
        PetOrbChar.Kind = _settings.Character;

        double hostCx = orbCx;
        double hostCy = orbCy;
        double hostScale = OrbSizeFactor;
        double hostOpacity = 1.0;

        if (m > 0.25 && _mode == Mode.Expanded)
        {
            double u = SmoothStep01((m - 0.25) / 0.72);
            var target = GetMenuBuddyTargetInIsland(w);
            hostCx = orbCx + (target.X - orbCx) * u;
            hostCy = orbCy + (target.Y - orbCy) * u;
            hostScale = OrbSizeFactor * (1.0 + Math.Sin(u * Math.PI) * 0.14);
            if (u >= 0.96)
            {
                hostOpacity = 0;
                MenuBuddy.Opacity = 1;
                if (!_petOrbHopped)
                {
                    _petOrbHopped = true;
                    MenuBuddy.Hop(0.6);
                }
            }
            else
            {
                MenuBuddy.Opacity = 0;
            }
        }
        else if (m > 0.3 && _mode != Mode.Compact)
        {
            double fade = Math.Clamp((m - 0.3) / 0.5, 0, 1);
            hostOpacity = 1.0 - fade;
            hostScale = OrbSizeFactor * (1.0 - fade * 0.25);
        }
        else
        {
            double popStretch = Math.Clamp(-_petOrbMerge.Velocity * 0.02, -0.08, 0.14);
            double beatPulse = (_lastMedia?.IsPlaying == true && _settings.PetMusicDance)
                ? LiveBeat * 0.055 : 0;
            hostScale = Math.Max(0.70, OrbSizeFactor * (1.0 + popStretch + beatPulse));
            if (_petOrbPinOutside)
            {
                hostCx = w + PetOrbR + PetOrbGap;
                hostOpacity = 1.0;
            }
            else if (_mode == Mode.Compact && _petOrbMerge.Target < 0.1 && m > 0.52)
            {
                hostOpacity = SmoothStep01((0.92 - m) / 0.40);
            }
            if (_mode == Mode.Expanded) MenuBuddy.Opacity = 0;
        }

        Canvas.SetLeft(PetOrbHost, hostCx - PetOrbSize / 2);
        Canvas.SetTop(PetOrbHost, hostCy - PetOrbSize / 2);
        PetOrbHost.Opacity = hostOpacity;
        PetOrbScale.ScaleX = hostScale;
        PetOrbScale.ScaleY = hostScale;

        return !_petOrbMerge.IsSettled;
    }

    private Point GetMenuBuddyTargetInIsland(double islandW)
    {
        try
        {
            if (MenuBuddy.IsVisible && MenuBuddy.ActualWidth > 1)
            {
                var p = MenuBuddy.TranslatePoint(new Point(MenuBuddy.ActualWidth / 2, MenuBuddy.ActualHeight / 2), Island);
                if (!double.IsNaN(p.X) && p.X > 40) return p;
            }
        }
        catch { }
        return new Point(Math.Max(180, islandW - 208), 31);
    }

    private static double SmoothStep01(double x)
    {
        x = Math.Clamp(x, 0, 1);
        return x * x * (3 - 2 * x);
    }

    private Geometry BuildOrbCombinedShape(Geometry pillGeo, double w, double h, double r, Point pullLead = default, Vector pullVec = default, bool hasFlow = false)
    {
        if (!OrbGeometryActive) return pillGeo;

        double m = _petOrbMerge.Value;
        double gap = PetOrbGap - m * (PetOrbGap - PetOrbAbsorbGap);
        double orbR = PetOrbR * OrbSizeFactor;
        if (gap <= -orbR * 2 + 2) return pillGeo;

        // Smoothly taper oversized orb radius toward pill half-height as it absorbs into the pill
        double absorbT = SmoothStep01((-gap) / 20.0);
        double effOrbR = orbR + (Math.Min(orbR, h * 0.5) - orbR) * absorbT;

        double cx = w + PetOrbR + gap;
        double cy = h * 0.5;
        var orbGeo = new EllipseGeometry(new Point(cx, cy), effOrbR, effOrbR);

        if (gap >= 9.6)
            return new GeometryGroup { FillRule = FillRule.Nonzero, Children = { pillGeo, orbGeo } };

        // Two water droplets kissing and coalescing through a C1-smooth concave liquid waist
        double u = SmoothStep01((9.6 - gap) / 14.6);
        double xL = Math.Max(r, w - Math.Max(r, 20));
        Point pTopL = hasFlow ? FlowDeform(xL, 0, h, _settings.Docked, pullLead, pullVec) : new Point(xL, 0);
        Point pBotL = hasFlow ? FlowDeform(xL, h, h, _settings.Docked, pullLead, pullVec) : new Point(xL, h);
        // Tuck the closing spine slightly inside the pill body so no vertical seam ever protrudes if FlowDeform shifts
        double xBack = Math.Max(r * 0.5, Math.Min(pTopL.X, pBotL.X) - 6);
        double mx = (Math.Max(pTopL.X, pBotL.X) + cx) * 0.5;
        double yTopR = cy - effOrbR, yBotR = cy + effOrbR;
        double fullHalf = (effOrbR + h * 0.5) * 0.5;
        double waistHalf = Math.Max(2.2, fullHalf * (0.28 + 0.72 * Math.Pow(u, 0.72)));

        // Fast single-contour StreamGeometry (avoids expensive per-frame CombinedGeometry CSG across 5 visual layers)
        if (!hasFlow && !_settings.Docked && w > 2 * r + 2 && pillGeo is RectangleGeometry)
        {
            double ctrlLxTop = pTopL.X + (mx - pTopL.X) * 0.52;
            double ctrlLxBot = pBotL.X + (mx - pBotL.X) * 0.52;
            double ctrlR = cx - (cx - mx) * 0.52;
            var single = new StreamGeometry();
            using (var c = single.Open())
            {
                c.BeginFigure(new Point(r, 0), true, true);
                c.LineTo(new Point(pTopL.X, 0), true, true);
                c.BezierTo(new Point(ctrlLxTop, 0), new Point(mx - 6, cy - waistHalf), new Point(mx, cy - waistHalf), true, true);
                c.BezierTo(new Point(mx + 6, cy - waistHalf), new Point(ctrlR, yTopR), new Point(cx, yTopR), true, true);
                c.ArcTo(new Point(cx, yBotR), new Size(effOrbR, effOrbR), 0, false, SweepDirection.Clockwise, true, true);
                c.BezierTo(new Point(ctrlR, yBotR), new Point(mx + 6, cy + waistHalf), new Point(mx, cy + waistHalf), true, true);
                c.BezierTo(new Point(mx - 6, cy + waistHalf), new Point(ctrlLxBot, h), new Point(pBotL.X, h), true, true);
                c.LineTo(new Point(r, h), true, true);
                c.ArcTo(new Point(0, h - r), new Size(r, r), 0, false, SweepDirection.Clockwise, true, true);
                c.LineTo(new Point(0, r), true, true);
                c.ArcTo(new Point(r, 0), new Size(r, r), 0, false, SweepDirection.Clockwise, true, true);
            }
            return single;
        }

        var bridge = new StreamGeometry();
        using (var c = bridge.Open())
        {
            double ctrlLxTop = pTopL.X + (mx - pTopL.X) * 0.52;
            double ctrlLxBot = pBotL.X + (mx - pBotL.X) * 0.52;
            double ctrlR = cx - (cx - mx) * 0.52;
            c.BeginFigure(new Point(xBack, pTopL.Y), true, true);
            c.LineTo(pTopL, true, true);
            c.BezierTo(new Point(ctrlLxTop, pTopL.Y), new Point(mx - 6, cy - waistHalf), new Point(mx, cy - waistHalf), true, true);
            c.BezierTo(new Point(mx + 6, cy - waistHalf), new Point(ctrlR, yTopR), new Point(cx, yTopR), true, true);
            c.ArcTo(new Point(cx, yBotR), new Size(effOrbR, effOrbR), 0, false, SweepDirection.Clockwise, true, true);
            c.BezierTo(new Point(ctrlR, yBotR), new Point(mx + 6, cy + waistHalf), new Point(mx, cy + waistHalf), true, true);
            c.BezierTo(new Point(mx - 6, cy + waistHalf), new Point(ctrlLxBot, pBotL.Y), pBotL, true, true);
            c.LineTo(new Point(xBack, pBotL.Y), true, true);
        }

        var merged = Geometry.Combine(pillGeo, orbGeo, GeometryCombineMode.Union, null, 2.5, ToleranceType.Absolute);
        return Geometry.Combine(merged, bridge, GeometryCombineMode.Union, null, 2.5, ToleranceType.Absolute);
    }

    private Point GetOrbScreenCenterDip()
    {
        try
        {
            if (PetOrbHost.IsVisible && PetOrbHost.ActualWidth > 1)
            {
                var px = PetOrbHost.PointToScreen(new Point(PetOrbHost.ActualWidth / 2, PetOrbHost.ActualHeight / 2));
                return new Point(px.X / Dpi, px.Y / Dpi);
            }
        }
        catch { }
        double w = double.IsNaN(Island.Width) ? _w.Value : Island.Width;
        return new Point(Left + Width / 2 + (w / 2 + PetOrbGap + PetOrbR) * UiScale, Top + IslandTopMargin + PetOrbR * UiScale);
    }

    private bool CanPetWalk => _settings.PetFollowCursor && PetOn && _mode == Mode.Compact && !_hidden && !_fullscreenHidden && !_gameFront && !_dragging;

    private (double X, double Y) GetWalkerCursorTarget(double curDipX, double curDipY)
    {
        double halfGap = 22 + 16 * UiScale * PetSizeFactor;
        double side = _walkX < curDipX - 6 ? -halfGap : (_walkX > curDipX + 6 ? halfGap : (_walkVx >= 0 ? -halfGap : halfGap));
        return (curDipX + side, curDipY + 12 + 4 * UiScale * PetSizeFactor);
    }

    private void CheckPetWalkerState(
        double gazeDt,
        Native.POINT cursor,
        Views.CharacterMood mood,
        bool musicDance)
    {
        _walkerMood = mood;
        _walkerMusicDance = musicDance;

        if (!CanPetWalk)
        {
            if (_walkerState != WalkerState.Inside)
            {
                HidePetWalkerImmediate();
                if (UseDetachedOrb && _mode == Mode.Compact)
                {
                    _petOrbMerge.Stiffness = 115;
                    _petOrbMerge.Damping = 2 * 0.86 * Math.Sqrt(115);
                    _petOrbMerge.Target = 0;
                    StartRendering();
                }
            }
            return;
        }

        double curDipX = cursor.X / Dpi;
        double curDipY = cursor.Y / Dpi;
        var orbPt = GetOrbScreenCenterDip();
        double distCursorToOrb = Math.Sqrt((curDipX - orbPt.X) * (curDipX - orbPt.X) + (curDipY - orbPt.Y) * (curDipY - orbPt.Y));

        if (_walkerState == WalkerState.Inside)
        {
            // Jump out of the orb when cursor moves away from the island
            if (distCursorToOrb > 145 && Native.IdleSeconds() < 15)
            {
                _walkerState = WalkerState.Out;
                _walkX = orbPt.X;
                _walkY = orbPt.Y;
                _walkVx = 0;
                _walkVy = 0;
                _walkerMoveAcc = 0.02;
                _walkerAnimAcc = 0.03;
                _walkerKeepMoving = true;
                _walkScaleAnim = 0.55;
                _petWalker ??= new Views.PetWalkerWindow();
                _petWalker.ResetMoveCache();
                _petWalker.Pet.Kind = _settings.Character;
                _petWalker.SetVisualState(Math.Clamp(UiScale * PetSizeFactor * _walkScaleAnim, 0.55, 5.5), 0, 0);
                ApplyWalkerPetState(curDipX, curDipY, 0.016);
                _petWalker.ApplyCaptureExclusion(HideFromCapture);
                _petWalker.Left = _walkX - _petWalker.Width / 2;
                _petWalker.Top = _walkY - _petWalker.Height / 2;
                _petWalker.Show();
                _petWalker.Pet.Hop(1.0);

                // Hide pet inside orb and slowly melt empty orb back into the island like a water droplet
                PetOrbChar.Visibility = Visibility.Collapsed;
                if (UseDetachedOrb)
                {
                    _petOrbMerge.Stiffness = 105;
                    _petOrbMerge.Damping = 2 * 0.88 * Math.Sqrt(105);
                    _petOrbMerge.Target = 1;
                }
                StartRendering();
            }
            return;
        }

        if (_petWalker == null) { _walkerState = WalkerState.Inside; return; }

        if (_walkerState == WalkerState.Out && distCursorToOrb < 95)
        {
            // Cursor returned close to the island -> run straight back to the island first; orb emerges on arrival!
            _walkerState = WalkerState.Returning;
            StartRendering();
        }
        else if (_walkerState == WalkerState.Returning && distCursorToOrb > 155)
        {
            _walkerState = WalkerState.Out;
            StartRendering();
        }

        if (!_rendering)
        {
            var (tx, ty) = GetWalkerCursorTarget(curDipX, curDipY);
            double dx = tx - _walkX;
            double dy = ty - _walkY;
            if (_walkerState == WalkerState.Returning || dx * dx + dy * dy > 6.25 || !_petWalker.IsVisible)
                StartRendering();
            else
            {
                _petWalker.SetVisualState(Math.Clamp(UiScale * PetSizeFactor * _walkScaleAnim, 0.55, 5.5), 0, 0);
                ApplyWalkerPetState(curDipX, curDipY, gazeDt);
            }
        }
    }

    private bool StepPetWalkerFrame(double dt)
    {
        if (_walkerState == WalkerState.Inside) return false;
        if (_petWalker == null) { _walkerState = WalkerState.Inside; return false; }
        if (!CanPetWalk)
        {
            HidePetWalkerImmediate();
            return false;
        }

        _walkerMoveAcc += dt;
        _walkerAnimAcc += dt;
        if (_walkerMoveAcc < 0.014)
            return _walkerKeepMoving;

        double stepDt = Math.Min(0.05, _walkerMoveAcc);
        _walkerMoveAcc = 0;

        Native.GetCursorPos(out var cursor);
        double curDipX = cursor.X / Dpi;
        double curDipY = cursor.Y / Dpi;

        double targetX, targetY;
        if (_walkerState == WalkerState.Returning)
        {
            // Run back straight to the outside orb resting position beside the island
            var orbPt = GetOrbScreenCenterDip();
            targetX = orbPt.X;
            targetY = orbPt.Y;
        }
        else
        {
            // Sit cleanly behind/beside cursor so clicks are never obscured
            (targetX, targetY) = GetWalkerCursorTarget(curDipX, curDipY);
        }

        double dx = targetX - _walkX;
        double dy = targetY - _walkY;
        double dist = Math.Sqrt(dx * dx + dy * dy);

        if (_walkerState == WalkerState.Returning && dist < 24)
        {
            // Pet arrived at the outside spot! Keep pet right outside and pinch the water-droplet circle out around it
            _petWalker.Hide();
            _petWalker.ResetMoveCache();
            _walkerState = WalkerState.Inside;
            _walkVx = 0;
            _walkVy = 0;
            _walkerKeepMoving = false;
            PetOrbChar.Visibility = Visibility.Visible;
            PetOrbChar.Hop(0.75);
            if (UseDetachedOrb)
            {
                _petOrbPinOutside = true;
                _petOrbMerge.Stiffness = 105;
                _petOrbMerge.Damping = 2 * 0.84 * Math.Sqrt(105);
                _petOrbMerge.Target = 0;
                PetOrbHost.Opacity = 1;
                PetOrbHost.Visibility = Visibility.Visible;
                StepPetOrb(0.001);
                StartRendering();
            }
            return true;
        }

        double chaseMul = Math.Clamp(_settings.PetChaseSpeed <= 0 ? 100 : _settings.PetChaseSpeed, 40, 200) / 100.0;
        double desiredVx = 0, desiredVy = 0;
        if (dist > 1.5)
        {
            // Adjustable chasing speed centered on gentle default pace (100% = 330 px/s max)
            double targetSpeed = Math.Min(330.0 * chaseMul, (dist * 2.6 + (dist > 14 ? 42.0 : 0.0)) * chaseMul);
            desiredVx = dx / dist * targetSpeed;
            desiredVy = dy / dist * targetSpeed;
        }

        double velBlend = 1.0 - Math.Exp(-stepDt * (9.5 + 2.5 * chaseMul));
        _walkVx += (desiredVx - _walkVx) * velBlend;
        _walkVy += (desiredVy - _walkVy) * velBlend;
        double speed = Math.Sqrt(_walkVx * _walkVx + _walkVy * _walkVy);

        if (speed > 2.0)
        {
            double step = speed * stepDt;
            if (dist > 0.5 && dist < 24 && step > dist)
            {
                _walkX = targetX;
                _walkY = targetY;
                _walkVx *= 0.5;
                _walkVy *= 0.5;
            }
            else
            {
                _walkX += _walkVx * stepDt;
                _walkY += _walkVy * stepDt;
            }
            _walkRunPhase += stepDt * (7.5 + Math.Min(6.5, speed * 0.022));
        }
        else
        {
            _walkVx = 0;
            _walkVy = 0;
        }

        double speedNorm = Math.Clamp((speed - 12.0) / 80.0, 0.0, 1.0);
        double hopY = -(0.5 - 0.5 * Math.Cos(_walkRunPhase * 2.0)) * (3.5 + 2.5 * Math.Min(2.2, PetSizeFactor)) * speedNorm;
        double tiltDeg = Math.Clamp(_walkVx * 0.045, -12.0, 12.0) * speedNorm;
        _walkScaleAnim += (1.0 - _walkScaleAnim) * (1.0 - Math.Exp(-stepDt * 10.0));

        // Exact 1:1 visual screen size with PetOrbChar (both scale 30x22 via CharacterView.ScaleFactor to UiScale * PetSizeFactor)
        double visualScale = Math.Clamp(UiScale * PetSizeFactor * _walkScaleAnim, 0.55, 5.5);
        _petWalker.Pet.Kind = _settings.Character;
        _petWalker.SetVisualState(visualScale, tiltDeg, hopY);

        double wDpi = _petWalker.WindowDpi;
        int px = (int)Math.Round(_walkX * Dpi - _petWalker.Width * 0.5 * wDpi);
        int py = (int)Math.Round(_walkY * Dpi - _petWalker.Height * 0.5 * wDpi);
        if (!_petWalker.IsVisible)
        {
            _petWalker.Left = px / wDpi;
            _petWalker.Top = py / wDpi;
            _petWalker.Show();
        }
        else
        {
            _petWalker.MovePhysical(px, py);
        }
        if (++_walkerTopmostCounter % 60 == 0) _petWalker.KeepTopmost();

        if (_walkerAnimAcc >= 0.015)
        {
            ApplyWalkerPetState(curDipX, curDipY, Math.Min(0.08, _walkerAnimAcc));
            _walkerAnimAcc = 0;
        }
        _walkerKeepMoving = _walkerState == WalkerState.Returning || dist > 2.0 || speed > 4.0 || Math.Abs(1.0 - _walkScaleAnim) > 0.01;
        return _walkerKeepMoving;
    }

    private void ApplyWalkerPetState(double curDipX, double curDipY, double dt)
    {
        if (_petWalker == null) return;
        // Drive eyes/music/mood on the roaming pet (use raw ScaleFactor=1 since SetVisualState handles full PetSizeFactor)
        _petWalker.Pet.LookX = _settings.PetRoam ? Math.Clamp((curDipX - _walkX) / 140.0, -1, 1) : 0;
        _petWalker.Pet.LookY = _settings.PetRoam ? Math.Clamp((curDipY - _walkY) / 140.0, -1, 1) : 0;
        _petWalker.Pet.Beat = _walkerMusicDance ? LiveBeat : 0;
        _petWalker.Pet.Headphones = _walkerMusicDance;
        _petWalker.Pet.Mood = _walkerMusicDance ? Views.CharacterMood.Music : _walkerMood;
        _petWalker.Pet.Tint = !string.IsNullOrEmpty(_settings.PetAccent)
            ? (Services.Theme.Parse(_settings.PetAccent) ?? _albumColor)
            : _albumColor;
        _petWalker.Pet.BounceFactor = _settings.PetMotion switch { "calm" => 0.55, "lively" => 1.45, _ => 1.0 };
        _petWalker.Pet.Sketch = _settings.HandDrawn;
        _petWalker.Pet.Tick(dt);
    }

    private void DriveDetachedPetGaze(Action<Views.CharacterView, Views.CharacterMood?, bool?> drive, double dt, Views.CharacterMood mood, bool musicDance)
    {
        if (!UseDetachedOrb || _walkerState != WalkerState.Inside)
        {
            PetOrbShift.X = 0;
            PetOrbShift.Y = 0;
            return;
        }

        if (_mode == Mode.Compact && _settings.PetRoam && mood != Views.CharacterMood.Sleep)
        {
            _petOrbFloatPhase += dt * 1.65;
            PetOrbShift.Y = Math.Sin(_petOrbFloatPhase) * 1.4;
            PetOrbShift.X = Math.Cos(_petOrbFloatPhase * 0.65) * 0.7;
            long nowMs = Environment.TickCount64;
            if (!musicDance && _nextOrbHopAt == 0) _nextOrbHopAt = nowMs + 8500;
            if (!musicDance && nowMs >= _nextOrbHopAt)
            {
                _nextOrbHopAt = nowMs + 10500;
                PetOrbChar.Hop(0.42);
            }
        }
        else
        {
            PetOrbShift.X = 0;
            PetOrbShift.Y = 0;
        }

        if (PetOrbHost.IsVisible && PetOrbChar.Visibility == Visibility.Visible)
            drive(PetOrbChar, musicDance ? Views.CharacterMood.Music : mood, musicDance);
    }
}
