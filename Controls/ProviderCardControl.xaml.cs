using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AiUsageMonitor.Models;
using AiUsageMonitor.Services;

namespace AiUsageMonitor.Controls;

public partial class ProviderCardControl : UserControl
{
    private string? _installCommand;
    private string? _docsUrl;
    private bool _showingCopiedState;

    public ProviderCardControl()
    {
        InitializeComponent();
    }

    public void Update(ProviderUsage usage, DateTimeOffset now, bool showBreakdown, bool showRemaining)
    {
        TitleText.Text = usage.DisplayName;

        // Toggle matching brand emblem
        ClaudeIcon.Visibility = usage.Kind == ProviderKind.Claude ? Visibility.Visible : Visibility.Collapsed;
        AgyGeminiIcon.Visibility = usage.Kind == ProviderKind.AntigravityGemini ? Visibility.Visible : Visibility.Collapsed;
        AgyClaudeGptIcon.Visibility = usage.Kind == ProviderKind.AntigravityClaudeGpt ? Visibility.Visible : Visibility.Collapsed;
        CodexIcon.Visibility = usage.Kind == ProviderKind.Codex ? Visibility.Visible : Visibility.Collapsed;

        FiveBar.ProviderKind = usage.Kind;
        SevenBar.ProviderKind = usage.Kind;
        FiveBar.ShowRemaining = showRemaining;
        SevenBar.ShowRemaining = showRemaining;

        var planDisplay = Loc.GetProviderPlanDisplay(usage.Kind, usage.PlanLabel);
        if (!string.IsNullOrWhiteSpace(planDisplay))
        {
            PlanBadge.Visibility = Visibility.Visible;
            PlanText.Text = planDisplay;
            ApplyPlanPillTint(usage.Kind);
        }
        else
        {
            PlanBadge.Visibility = Visibility.Collapsed;
        }

        _installCommand = usage.InstallCommand;
        _docsUrl = usage.DocsUrl;

        if (usage.HasData)
        {
            DataPanel.Visibility = Visibility.Visible;
            StatusPanel.Visibility = Visibility.Collapsed;

            if (usage.IsStaleTokenExpired)
            {
                ApplyBadgeStyle(Loc.GetAvailabilityBadge(ProviderAvailability.TokenExpired), PaceLevel.Elevated);
            }
            else
            {
                var overall = PaceCalculator.CalculateOverallLevel(usage, now);
                ApplyBadgeStyle(PaceCalculator.GetBadgeText(overall), overall);
            }

            RenderWindowRow(usage, usage.FiveHour, isPrimary: true, showRemaining, now, FiveLabelText, FiveResetText, FiveBar, FiveUsedText, FivePaceText);
            RenderWindowRow(usage, usage.SevenDay, isPrimary: false, showRemaining, now, SevenLabelText, SevenResetText, SevenBar, SevenUsedText, SevenPaceText);

            if (showBreakdown && usage.WeeklyBreakdown.Count > 0 && !usage.IsWindowExpired(usage.SevenDay, now))
            {
                var summary = string.Join("  ·  ", usage.WeeklyBreakdown.Take(4)
                    .Select(b => $"{Loc.GetBreakdownDisplayName(b.Key, b.DisplayName)} {b.PercentOfLimit}%"));
                var prefix = Loc.T("週間内訳:", "Weekly breakdown:");
                BreakdownText.Text = $"{prefix}  {summary}";
                BreakdownContainer.Visibility = Visibility.Visible;
            }
            else
            {
                BreakdownContainer.Visibility = Visibility.Collapsed;
            }

            if (!string.IsNullOrWhiteSpace(usage.StatusMessage))
            {
                CacheNoticeText.Text = Loc.GetCacheNotice(usage.StatusMessage);
                CacheNoticeText.Visibility = Visibility.Visible;
            }
            else
            {
                CacheNoticeText.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            DataPanel.Visibility = Visibility.Collapsed;
            StatusPanel.Visibility = Visibility.Visible;

            if (usage.Availability == ProviderAvailability.TokenExpired)
            {
                ApplyBadgeStyle(Loc.GetAvailabilityBadge(usage.Availability), PaceLevel.Elevated);
            }
            else
            {
                ApplyNeutralBadge(Loc.GetAvailabilityBadge(usage.Availability));
            }

            var (title, hint) = Loc.GetAvailabilityText(usage);
            StatusTitle.Text = title;
            StatusHint.Text = hint;
            StatusHint.Visibility = string.IsNullOrWhiteSpace(hint) ? Visibility.Collapsed : Visibility.Visible;

            var hasActions = !string.IsNullOrWhiteSpace(_installCommand) || !string.IsNullOrWhiteSpace(_docsUrl);
            ActionPanel.Visibility = hasActions ? Visibility.Visible : Visibility.Collapsed;
            CopyCommandBtn.Visibility = !string.IsNullOrWhiteSpace(_installCommand) ? Visibility.Visible : Visibility.Collapsed;
            OpenDocsBtn.Visibility = !string.IsNullOrWhiteSpace(_docsUrl) ? Visibility.Visible : Visibility.Collapsed;

            if (!_showingCopiedState)
            {
                CopyCommandBtn.Content = Loc.T("導入コマンドをコピー", "Copy install command");
            }
            OpenDocsBtn.Content = Loc.T("公式ガイドを開く", "How to install");
        }
    }

    private void ApplyPlanPillTint(ProviderKind kind)
    {
        switch (kind)
        {
            case ProviderKind.AntigravityGemini:
                PlanBadge.Background = new SolidColorBrush(Color.FromArgb(30, 56, 189, 248));
                PlanBadge.BorderBrush = new SolidColorBrush(Color.FromArgb(80, 56, 189, 248));
                PlanText.Foreground = new SolidColorBrush(Color.FromRgb(186, 230, 253));
                break;
            case ProviderKind.AntigravityClaudeGpt:
                PlanBadge.Background = new SolidColorBrush(Color.FromArgb(34, 192, 132, 252));
                PlanBadge.BorderBrush = new SolidColorBrush(Color.FromArgb(90, 192, 132, 252));
                PlanText.Foreground = new SolidColorBrush(Color.FromRgb(233, 213, 255));
                break;
            case ProviderKind.Codex:
                PlanBadge.Background = new SolidColorBrush(Color.FromArgb(30, 52, 211, 153));
                PlanBadge.BorderBrush = new SolidColorBrush(Color.FromArgb(80, 52, 211, 153));
                PlanText.Foreground = new SolidColorBrush(Color.FromRgb(167, 243, 208));
                break;
            default:
                PlanBadge.Background = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255));
                PlanBadge.BorderBrush = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255));
                PlanText.Foreground = new SolidColorBrush(Color.FromRgb(200, 208, 223));
                break;
        }
    }

    private static void RenderWindowRow(
        ProviderUsage usage,
        QuotaWindow? window,
        bool isPrimary,
        bool showRemaining,
        DateTimeOffset now,
        TextBlock labelText,
        TextBlock resetText,
        PaceProgressBar bar,
        TextBlock usedText,
        TextBlock paceText)
    {
        labelText.Text = window != null
            ? Loc.FormatWindowLabel(window.WindowDuration, isPrimary)
            : (isPrimary ? Loc.T("5時間枠", "5 hours") : Loc.T("7日間（週次）", "Weekly"));

        var expired = usage.IsWindowExpired(window, now);
        if (window == null || expired)
        {
            resetText.Text = expired
                ? Loc.T("リセット済み・更新待ち", "Reset; waiting for update")
                : Loc.T("データなし", "No data");
            bar.HasValue = false;
            bar.Percent = 0;
            bar.PaceFraction = null;
            bar.PaceLevel = PaceLevel.Unknown;
            usedText.Text = showRemaining
                ? Loc.T("残り --%", "--% left")
                : Loc.T("--% 使用済み", "--% used");
            paceText.Text = string.Empty;
            return;
        }

        var metrics = PaceCalculator.Calculate(window, now);
        resetText.Text = metrics.ResetText;
        bar.HasValue = true;
        bar.Percent = window.EffectivePercent;
        bar.PaceFraction = window.ResetsAt.HasValue ? metrics.ElapsedFraction : null;
        bar.PaceLevel = metrics.Level;

        if (showRemaining)
        {
            var remPct = Math.Clamp(100 - window.DisplayPercent, 0, 100);
            usedText.Text = Loc.IsJapanese ? $"残り {remPct}%" : $"{remPct}% left";
        }
        else
        {
            usedText.Text = Loc.IsJapanese ? $"{window.DisplayPercent}% 使用済み" : $"{window.DisplayPercent}% used";
        }

        paceText.Text = metrics.PaceSummaryText;
        paceText.Foreground = GetPaceTextBrush(metrics);
    }

    private static Brush GetPaceTextBrush(PaceMetrics m)
    {
        if (m.DeltaPoints <= -2.0)
            return new SolidColorBrush(Color.FromRgb(74, 222, 128));
        if (m.DeltaPoints < 5.0)
            return new SolidColorBrush(Color.FromRgb(125, 211, 252));
        if (m.Level == PaceLevel.Critical)
            return new SolidColorBrush(Color.FromRgb(251, 113, 133));
        return new SolidColorBrush(Color.FromRgb(251, 191, 36));
    }

    private void ApplyBadgeStyle(string label, PaceLevel level)
    {
        PaceBadgeText.Text = label;
        Color bg, border, fg;
        switch (level)
        {
            case PaceLevel.Relaxed:
                bg = Color.FromArgb(34, 52, 211, 153);
                border = Color.FromArgb(115, 52, 211, 153);
                fg = Color.FromRgb(110, 231, 183);
                break;
            case PaceLevel.Normal:
                bg = Color.FromArgb(34, 56, 189, 248);
                border = Color.FromArgb(115, 56, 189, 248);
                fg = Color.FromRgb(125, 211, 252);
                break;
            case PaceLevel.Elevated:
                bg = Color.FromArgb(36, 251, 191, 36);
                border = Color.FromArgb(120, 251, 191, 36);
                fg = Color.FromRgb(253, 224, 71);
                break;
            case PaceLevel.High:
                bg = Color.FromArgb(40, 249, 115, 22);
                border = Color.FromArgb(135, 251, 146, 60);
                fg = Color.FromRgb(253, 186, 116);
                break;
            case PaceLevel.Critical:
                bg = Color.FromArgb(44, 244, 63, 94);
                border = Color.FromArgb(150, 251, 113, 133);
                fg = Color.FromRgb(253, 164, 175);
                break;
            default:
                ApplyNeutralBadge(label);
                return;
        }

        PaceBadge.Background = new SolidColorBrush(bg);
        PaceBadge.BorderBrush = new SolidColorBrush(border);
        PaceBadgeText.Foreground = new SolidColorBrush(fg);
    }

    private void ApplyNeutralBadge(string label)
    {
        PaceBadgeText.Text = label;
        PaceBadge.Background = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255));
        PaceBadge.BorderBrush = new SolidColorBrush(Color.FromArgb(42, 255, 255, 255));
        PaceBadgeText.Foreground = new SolidColorBrush(Color.FromRgb(180, 188, 204));
    }

    private async void CopyCommandBtn_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_installCommand)) return;
        try
        {
            System.Windows.Clipboard.SetText(_installCommand);
            _showingCopiedState = true;
            CopyCommandBtn.Content = Loc.T("コピーしました ✓", "Copied ✓");
            await Task.Delay(2000);
            _showingCopiedState = false;
            CopyCommandBtn.Content = Loc.T("導入コマンドをコピー", "Copy install command");
        }
        catch
        {
            _showingCopiedState = false;
        }
    }

    private void OpenDocsBtn_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_docsUrl)) return;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _docsUrl,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore shell launch error
        }
    }
}
