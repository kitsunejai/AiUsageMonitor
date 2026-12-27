using System;
using System.Windows;
using System.Windows.Media;
using AiUsageMonitor.Models;

namespace AiUsageMonitor.Controls;

/// <summary>
/// Modern rounded pill progress bar with dynamic status gradient and a vertical white pace tick marker.
/// </summary>
public sealed class PaceProgressBar : FrameworkElement
{
    public static readonly DependencyProperty PercentProperty =
        DependencyProperty.Register(nameof(Percent), typeof(double), typeof(PaceProgressBar),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty PaceFractionProperty =
        DependencyProperty.Register(nameof(PaceFraction), typeof(double?), typeof(PaceProgressBar),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ProviderKindProperty =
        DependencyProperty.Register(nameof(ProviderKind), typeof(ProviderKind), typeof(PaceProgressBar),
            new FrameworkPropertyMetadata(ProviderKind.Claude, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty PaceLevelProperty =
        DependencyProperty.Register(nameof(PaceLevel), typeof(PaceLevel), typeof(PaceProgressBar),
            new FrameworkPropertyMetadata(PaceLevel.Normal, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty HasValueProperty =
        DependencyProperty.Register(nameof(HasValue), typeof(bool), typeof(PaceProgressBar),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ShowRemainingProperty =
        DependencyProperty.Register(nameof(ShowRemaining), typeof(bool), typeof(PaceProgressBar),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public bool HasValue
    {
        get => (bool)GetValue(HasValueProperty);
        set => SetValue(HasValueProperty, value);
    }

    public bool ShowRemaining
    {
        get => (bool)GetValue(ShowRemainingProperty);
        set => SetValue(ShowRemainingProperty, value);
    }

    public double Percent
    {
        get => (double)GetValue(PercentProperty);
        set => SetValue(PercentProperty, value);
    }

    public double? PaceFraction
    {
        get => (double?)GetValue(PaceFractionProperty);
        set => SetValue(PaceFractionProperty, value);
    }

    public ProviderKind ProviderKind
    {
        get => (ProviderKind)GetValue(ProviderKindProperty);
        set => SetValue(ProviderKindProperty, value);
    }

    public PaceLevel PaceLevel
    {
        get => (PaceLevel)GetValue(PaceLevelProperty);
        set => SetValue(PaceLevelProperty, value);
    }

    private static readonly SolidColorBrush TrackBrush = Freeze(Color.FromArgb(38, 255, 255, 255));
    private static readonly SolidColorBrush TickBrush = Freeze(Color.FromArgb(245, 255, 255, 255));
    private static readonly SolidColorBrush TickShadowBrush = Freeze(Color.FromArgb(120, 0, 0, 0));

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 4 || height <= 4) return;

        var barHeight = Math.Min(7.5, height * 0.56);
        var barTop = (height - barHeight) / 2.0;
        var radius = barHeight / 2.0;

        // Track
        dc.DrawRoundedRectangle(TrackBrush, null, new Rect(0, barTop, width, barHeight), radius, radius);

        if (!HasValue) return;

        // Fill (color reflects actual used severity; width reflects Used or Remaining mode)
        var usedPct = Math.Clamp(Percent, 0.0, 100.0);
        var drawPct = ShowRemaining ? Math.Clamp(100.0 - usedPct, 0.0, 100.0) : usedPct;
        if (drawPct > 0.1)
        {
            var fillWidth = Math.Max(barHeight, width * (drawPct / 100.0));
            fillWidth = Math.Min(width, fillWidth);
            var fillBrush = BuildFillBrush(ProviderKind, usedPct, PaceLevel);
            dc.DrawRoundedRectangle(fillBrush, null, new Rect(0, barTop, fillWidth, barHeight), radius, radius);
        }

        // White vertical pace tick (elapsed fraction in Used mode, remaining time fraction in Remaining mode)
        if (PaceFraction.HasValue && PaceFraction.Value > 0.005 && PaceFraction.Value < 0.995)
        {
            var tickFrac = ShowRemaining ? 1.0 - PaceFraction.Value : PaceFraction.Value;
            var tickX = Math.Clamp(width * tickFrac, 2.0, width - 2.0);
            var tickW = 2.2;
            var tickH = Math.Min(height, barHeight + 6.5);
            var tickTop = (height - tickH) / 2.0;

            dc.DrawRoundedRectangle(TickShadowBrush, null,
                new Rect(tickX - tickW / 2.0 - 0.6, tickTop - 0.4, tickW + 1.2, tickH + 0.8), 1.4, 1.4);
            dc.DrawRoundedRectangle(TickBrush, null,
                new Rect(tickX - tickW / 2.0, tickTop, tickW, tickH), 1.1, 1.1);
        }
    }

    private static Brush BuildFillBrush(ProviderKind kind, double percent, PaceLevel level)
    {
        Color c1, c2;
        if (percent >= 90 || level == PaceLevel.Critical)
        {
            c1 = Color.FromRgb(239, 88, 82);
            c2 = Color.FromRgb(244, 63, 94);
        }
        else if (percent >= 80 || level == PaceLevel.High)
        {
            c1 = Color.FromRgb(245, 130, 74);
            c2 = Color.FromRgb(239, 83, 80);
        }
        else if (level == PaceLevel.Elevated || percent >= 65)
        {
            c1 = Color.FromRgb(251, 191, 36);
            c2 = Color.FromRgb(245, 130, 56);
        }
        else if (kind == ProviderKind.Claude)
        {
            c1 = Color.FromRgb(242, 160, 114);
            c2 = Color.FromRgb(235, 119, 84);
        }
        else if (kind == ProviderKind.AntigravityClaudeGpt)
        {
            c1 = Color.FromRgb(168, 85, 247);
            c2 = Color.FromRgb(244, 114, 182);
        }
        else if (kind == ProviderKind.Codex)
        {
            c1 = Color.FromRgb(52, 211, 153);
            c2 = Color.FromRgb(20, 184, 166);
        }
        else
        {
            c1 = Color.FromRgb(56, 189, 248);
            c2 = Color.FromRgb(129, 140, 248);
        }

        var brush = new LinearGradientBrush(c1, c2, 0);
        brush.Freeze();
        return brush;
    }

    private static SolidColorBrush Freeze(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
