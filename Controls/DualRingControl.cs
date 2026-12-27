using System;
using System.Windows;
using System.Windows.Media;
using AiUsageMonitor.Models;

namespace AiUsageMonitor.Controls;

/// <summary>
/// High-DPI vector dual concentric ring control:
/// - Outer ring: 5-hour quota utilization + white elapsed-time pace tick
/// - Inner ring: 7-day (weekly) quota utilization + white elapsed-time pace tick
/// - Center: Crisp vector brand emblem (Claude starburst or Antigravity aurora arch)
/// </summary>
public sealed class DualRingControl : FrameworkElement
{
    public static readonly DependencyProperty ProviderKindProperty =
        DependencyProperty.Register(nameof(ProviderKind), typeof(ProviderKind), typeof(DualRingControl),
            new FrameworkPropertyMetadata(ProviderKind.Claude, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty HasDataProperty =
        DependencyProperty.Register(nameof(HasData), typeof(bool), typeof(DualRingControl),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty HasOuterValueProperty =
        DependencyProperty.Register(nameof(HasOuterValue), typeof(bool), typeof(DualRingControl),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty HasInnerValueProperty =
        DependencyProperty.Register(nameof(HasInnerValue), typeof(bool), typeof(DualRingControl),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty OuterPercentProperty =
        DependencyProperty.Register(nameof(OuterPercent), typeof(double), typeof(DualRingControl),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty InnerPercentProperty =
        DependencyProperty.Register(nameof(InnerPercent), typeof(double), typeof(DualRingControl),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty OuterPaceFractionProperty =
        DependencyProperty.Register(nameof(OuterPaceFraction), typeof(double?), typeof(DualRingControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty InnerPaceFractionProperty =
        DependencyProperty.Register(nameof(InnerPaceFraction), typeof(double?), typeof(DualRingControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty OuterLevelProperty =
        DependencyProperty.Register(nameof(OuterLevel), typeof(PaceLevel), typeof(DualRingControl),
            new FrameworkPropertyMetadata(PaceLevel.Unknown, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty InnerLevelProperty =
        DependencyProperty.Register(nameof(InnerLevel), typeof(PaceLevel), typeof(DualRingControl),
            new FrameworkPropertyMetadata(PaceLevel.Unknown, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ShowRemainingProperty =
        DependencyProperty.Register(nameof(ShowRemaining), typeof(bool), typeof(DualRingControl),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public bool ShowRemaining
    {
        get => (bool)GetValue(ShowRemainingProperty);
        set => SetValue(ShowRemainingProperty, value);
    }

    public ProviderKind ProviderKind
    {
        get => (ProviderKind)GetValue(ProviderKindProperty);
        set => SetValue(ProviderKindProperty, value);
    }

    public bool HasData
    {
        get => (bool)GetValue(HasDataProperty);
        set => SetValue(HasDataProperty, value);
    }

    public bool HasOuterValue
    {
        get => (bool)GetValue(HasOuterValueProperty);
        set => SetValue(HasOuterValueProperty, value);
    }

    public bool HasInnerValue
    {
        get => (bool)GetValue(HasInnerValueProperty);
        set => SetValue(HasInnerValueProperty, value);
    }

    public double OuterPercent
    {
        get => (double)GetValue(OuterPercentProperty);
        set => SetValue(OuterPercentProperty, value);
    }

    public double InnerPercent
    {
        get => (double)GetValue(InnerPercentProperty);
        set => SetValue(InnerPercentProperty, value);
    }

    public double? OuterPaceFraction
    {
        get => (double?)GetValue(OuterPaceFractionProperty);
        set => SetValue(OuterPaceFractionProperty, value);
    }

    public double? InnerPaceFraction
    {
        get => (double?)GetValue(InnerPaceFractionProperty);
        set => SetValue(InnerPaceFractionProperty, value);
    }

    public PaceLevel OuterLevel
    {
        get => (PaceLevel)GetValue(OuterLevelProperty);
        set => SetValue(OuterLevelProperty, value);
    }

    public PaceLevel InnerLevel
    {
        get => (PaceLevel)GetValue(InnerLevelProperty);
        set => SetValue(InnerLevelProperty, value);
    }

    private static readonly SolidColorBrush TrackOuterBrush = FreezeBrush(Color.FromArgb(62, 255, 255, 255));
    private static readonly SolidColorBrush TrackInnerBrush = FreezeBrush(Color.FromArgb(46, 255, 255, 255));
    private static readonly SolidColorBrush DimTrackOuterBrush = FreezeBrush(Color.FromArgb(40, 255, 255, 255));
    private static readonly SolidColorBrush DimTrackInnerBrush = FreezeBrush(Color.FromArgb(30, 255, 255, 255));
    private static readonly Pen PaceTickPen = FreezePen(new SolidColorBrush(Color.FromArgb(245, 255, 255, 255)), 1.65);

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 4) return;

        var center = new Point(ActualWidth / 2.0, ActualHeight / 2.0);
        var outerThickness = Math.Max(2.2, size * 0.082);
        var innerThickness = Math.Max(2.0, size * 0.075);
        var gap = Math.Max(1.6, size * 0.048);

        var outerRadius = (size / 2.0) - (outerThickness / 2.0) - 1.2;
        var innerRadius = outerRadius - (outerThickness / 2.0) - gap - (innerThickness / 2.0);

        var hasOuter = HasData && HasOuterValue;
        var hasInner = HasData && HasInnerValue;

        // Background tracks
        dc.DrawEllipse(null, new Pen(hasOuter ? TrackOuterBrush : DimTrackOuterBrush, outerThickness), center, outerRadius, outerRadius);
        dc.DrawEllipse(null, new Pen(hasInner ? TrackInnerBrush : DimTrackInnerBrush, innerThickness), center, innerRadius, innerRadius);

        // Outer arc & pace tick (5h)
        if (hasOuter)
        {
            var outerDrawPct = ShowRemaining ? Math.Clamp(100.0 - OuterPercent, 0.0, 100.0) : OuterPercent;
            DrawArc(dc, center, outerRadius, outerThickness, outerDrawPct, GetRingBrush(ProviderKind, OuterPercent, OuterLevel));

            if (OuterPaceFraction.HasValue && OuterPaceFraction.Value > 0.005 && OuterPaceFraction.Value < 0.995)
            {
                var tickFrac = ShowRemaining ? 1.0 - OuterPaceFraction.Value : OuterPaceFraction.Value;
                DrawPaceTick(dc, center, outerRadius, outerThickness, tickFrac);
            }
        }

        // Inner arc & pace tick (7d)
        if (hasInner)
        {
            var innerDrawPct = ShowRemaining ? Math.Clamp(100.0 - InnerPercent, 0.0, 100.0) : InnerPercent;
            DrawArc(dc, center, innerRadius, innerThickness, innerDrawPct, GetRingBrush(ProviderKind, InnerPercent, InnerLevel));

            if (InnerPaceFraction.HasValue && InnerPaceFraction.Value > 0.005 && InnerPaceFraction.Value < 0.995)
            {
                var tickFrac = ShowRemaining ? 1.0 - InnerPaceFraction.Value : InnerPaceFraction.Value;
                DrawPaceTick(dc, center, innerRadius, innerThickness, tickFrac);
            }
        }

        // Center brand logo
        var iconRadius = Math.Max(4.0, innerRadius - (innerThickness / 2.0) - 2.3);
        switch (ProviderKind)
        {
            case ProviderKind.Claude:
                DrawClaudeStarburst(dc, center, iconRadius, HasData ? 1.0 : 0.55);
                break;
            case ProviderKind.AntigravityGemini:
                DrawAntigravityLogo(dc, center, iconRadius, isClaudeGptGroup: false, HasData ? 1.0 : 0.72);
                break;
            case ProviderKind.AntigravityClaudeGpt:
                DrawAntigravityLogo(dc, center, iconRadius, isClaudeGptGroup: true, HasData ? 1.0 : 0.72);
                break;
            case ProviderKind.Codex:
                DrawCodexEmblem(dc, center, iconRadius, HasData ? 1.0 : 0.60);
                break;
        }
    }

    private static void DrawArc(DrawingContext dc, Point center, double radius, double thickness, double percent, Brush brush)
    {
        var clamped = Math.Clamp(percent, 0.0, 100.0);
        if (clamped <= 0.1) return;

        var pen = new Pen(brush, thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };

        if (clamped >= 99.6)
        {
            dc.DrawEllipse(null, pen, center, radius, radius);
            return;
        }

        // Minimum visible dot when > 0%
        var sweepDegrees = Math.Max(4.0, clamped / 100.0 * 360.0);
        var startRad = -Math.PI / 2.0;
        var endRad = startRad + sweepDegrees * Math.PI / 180.0;

        var startPt = new Point(center.X + radius * Math.Cos(startRad), center.Y + radius * Math.Sin(startRad));
        var endPt = new Point(center.X + radius * Math.Cos(endRad), center.Y + radius * Math.Sin(endRad));

        var geom = new StreamGeometry();
        using (var ctx = geom.Open())
        {
            ctx.BeginFigure(startPt, isFilled: false, isClosed: false);
            ctx.ArcTo(
                endPt,
                new Size(radius, radius),
                rotationAngle: 0,
                isLargeArc: sweepDegrees > 180.0,
                sweepDirection: SweepDirection.Clockwise,
                isStroked: true,
                isSmoothJoin: true);
        }
        geom.Freeze();
        dc.DrawGeometry(null, pen, geom);
    }

    private static void DrawPaceTick(DrawingContext dc, Point center, double radius, double thickness, double fraction)
    {
        var angleRad = (-90.0 + fraction * 360.0) * Math.PI / 180.0;
        var r1 = radius - thickness * 0.62;
        var r2 = radius + thickness * 0.62;

        var p1 = new Point(center.X + r1 * Math.Cos(angleRad), center.Y + r1 * Math.Sin(angleRad));
        var p2 = new Point(center.X + r2 * Math.Cos(angleRad), center.Y + r2 * Math.Sin(angleRad));
        dc.DrawLine(PaceTickPen, p1, p2);
    }

    private static void DrawClaudeStarburst(DrawingContext dc, Point center, double radius, double opacity)
    {
        var color = Color.FromArgb((byte)(255 * opacity), 228, 126, 94);
        var pen = new Pen(new SolidColorBrush(color), Math.Max(1.25, radius * 0.24))
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };

        const int rays = 10;
        for (int i = 0; i < rays; i++)
        {
            var angle = (i * 360.0 / rays - 90.0) * Math.PI / 180.0;
            var rOuter = (i % 2 == 0) ? radius * 0.96 : radius * 0.78;
            var p1 = new Point(center.X + radius * 0.16 * Math.Cos(angle), center.Y + radius * 0.16 * Math.Sin(angle));
            var p2 = new Point(center.X + rOuter * Math.Cos(angle), center.Y + rOuter * Math.Sin(angle));
            dc.DrawLine(pen, p1, p2);
        }

        dc.DrawEllipse(new SolidColorBrush(color), null, center, radius * 0.22, radius * 0.22);
    }

    private static void DrawAntigravityLogo(DrawingContext dc, Point center, double radius, bool isClaudeGptGroup, double opacity)
    {
        var grad = new LinearGradientBrush
        {
            StartPoint = new Point(0.5, 0.0),
            EndPoint = new Point(0.5, 1.0),
            Opacity = opacity
        };

        if (isClaudeGptGroup)
        {
            // Distinct Violet -> Rose -> Warm Coral arch for Antigravity Claude/GPT group
            grad.GradientStops.Add(new GradientStop(Color.FromRgb(192, 132, 252), 0.00));
            grad.GradientStops.Add(new GradientStop(Color.FromRgb(244, 114, 182), 0.45));
            grad.GradientStops.Add(new GradientStop(Color.FromRgb(251, 146, 60), 1.00));
        }
        else
        {
            // Classic Antigravity Gemini rainbow-blue arch
            grad.GradientStops.Add(new GradientStop(Color.FromRgb(245, 194, 66), 0.00));
            grad.GradientStops.Add(new GradientStop(Color.FromRgb(239, 98, 86), 0.25));
            grad.GradientStops.Add(new GradientStop(Color.FromRgb(56, 189, 148), 0.50));
            grad.GradientStops.Add(new GradientStop(Color.FromRgb(59, 130, 246), 1.00));
        }
        grad.Freeze();

        var w = radius * 1.48;
        var h = radius * 1.56;
        var left = center.X - w / 2.0;
        var top = center.Y - h / 2.0;

        var geom = new StreamGeometry();
        using (var ctx = geom.Open())
        {
            ctx.BeginFigure(new Point(left + w * 0.12, top + h * 0.94), isFilled: true, isClosed: true);
            ctx.BezierTo(
                new Point(left + w * 0.28, top + h * 0.56),
                new Point(left + w * 0.36, top + h * 0.06),
                new Point(left + w * 0.50, top + h * 0.06),
                isStroked: false, isSmoothJoin: true);
            ctx.BezierTo(
                new Point(left + w * 0.64, top + h * 0.06),
                new Point(left + w * 0.72, top + h * 0.56),
                new Point(left + w * 0.88, top + h * 0.94),
                isStroked: false, isSmoothJoin: true);
            ctx.LineTo(new Point(left + w * 0.72, top + h * 0.94), isStroked: false, isSmoothJoin: true);
            ctx.BezierTo(
                new Point(left + w * 0.63, top + h * 0.68),
                new Point(left + w * 0.57, top + h * 0.48),
                new Point(left + w * 0.50, top + h * 0.48),
                isStroked: false, isSmoothJoin: true);
            ctx.BezierTo(
                new Point(left + w * 0.43, top + h * 0.48),
                new Point(left + w * 0.37, top + h * 0.68),
                new Point(left + w * 0.28, top + h * 0.94),
                isStroked: false, isSmoothJoin: true);
        }
        geom.Freeze();
        dc.DrawGeometry(grad, null, geom);
    }

    private static void DrawCodexEmblem(DrawingContext dc, Point center, double radius, double opacity)
    {
        // Geometric hexagonal knot inspired by OpenAI / Codex in crisp emerald-teal
        var color = Color.FromArgb((byte)(255 * opacity), 52, 211, 153);
        var pen = new Pen(new SolidColorBrush(color), Math.Max(1.15, radius * 0.22))
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };

        var loopOffset = radius * 0.34;
        var loopRadius = radius * 0.42;

        for (int i = 0; i < 6; i++)
        {
            var angle = (i * 60.0 - 90.0) * Math.PI / 180.0;
            var cx = center.X + loopOffset * Math.Cos(angle);
            var cy = center.Y + loopOffset * Math.Sin(angle);
            dc.DrawEllipse(null, pen, new Point(cx, cy), loopRadius, loopRadius);
        }
    }

    private static Brush GetRingBrush(ProviderKind kind, double percent, PaceLevel level)
    {
        if (percent >= 90 || level == PaceLevel.Critical)
            return FreezeBrush(Color.FromRgb(242, 92, 84)); // Vibrant Coral-Red

        if (percent >= 80 || level == PaceLevel.High)
            return FreezeBrush(Color.FromRgb(245, 114, 92)); // Warm Danger Coral

        if (level == PaceLevel.Elevated || percent >= 65)
            return FreezeBrush(Color.FromRgb(245, 166, 62)); // Amber

        return kind switch
        {
            ProviderKind.Claude => FreezeBrush(Color.FromRgb(242, 149, 107)),              // Claude Terracotta-Peach
            ProviderKind.AntigravityGemini => FreezeBrush(Color.FromRgb(96, 165, 250)),    // Gemini Sky Blue
            ProviderKind.AntigravityClaudeGpt => FreezeBrush(Color.FromRgb(192, 132, 252)),// Claude/GPT Violet
            ProviderKind.Codex => FreezeBrush(Color.FromRgb(52, 211, 153)),                // Codex Emerald
            _ => FreezeBrush(Color.FromRgb(96, 165, 250))
        };
    }

    private static SolidColorBrush FreezeBrush(Color color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        return b;
    }

    private static Pen FreezePen(Brush brush, double thickness)
    {
        var p = new Pen(brush, thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        p.Freeze();
        return p;
    }
}
