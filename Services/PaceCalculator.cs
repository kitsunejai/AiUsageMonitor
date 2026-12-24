using System;
using AiUsageMonitor.Models;

namespace AiUsageMonitor.Services;

public static class PaceCalculator
{
    private static readonly string[] JapaneseDays = ["日", "月", "火", "水", "木", "金", "土"];
    private static readonly string[] EnglishDays = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];

    public static PaceMetrics Calculate(QuotaWindow window, DateTimeOffset now)
    {
        var used = window.EffectivePercent;
        var duration = window.WindowDuration;

        TimeSpan? remaining = null;
        double elapsedFraction = 0;

        if (window.ResetsAt.HasValue)
        {
            var rem = window.ResetsAt.Value - now;
            if (rem < TimeSpan.Zero) rem = TimeSpan.Zero;
            remaining = rem;

            if (duration.TotalSeconds > 0)
            {
                var elapsed = duration - rem;
                elapsedFraction = Math.Clamp(elapsed.TotalSeconds / duration.TotalSeconds, 0.0, 1.0);
            }
        }

        var expectedPercent = elapsedFraction * 100.0;
        var deltaPts = used - expectedPercent;

        TimeSpan? timeToExhaust = null;
        if (window.ResetsAt.HasValue && used > 0.5 && used < 100.0 && elapsedFraction > 0.01)
        {
            var elapsedHours = duration.TotalHours * elapsedFraction;
            if (elapsedHours >= 0.05)
            {
                var burnRatePerHour = used / elapsedHours;
                if (burnRatePerHour > 0.0001)
                {
                    var remainingQuota = 100.0 - used;
                    var hoursLeft = remainingQuota / burnRatePerHour;
                    if (hoursLeft > 0 && hoursLeft < 24 * 30)
                    {
                        timeToExhaust = TimeSpan.FromHours(hoursLeft);
                    }
                }
            }
        }

        var level = ClassifyWindowLevel(used, deltaPts, remaining, timeToExhaust);
        var resetText = FormatResetText(window.ResetsAt, remaining);
        var summaryText = FormatPaceSummary(used, deltaPts, remaining, timeToExhaust, window.ResetsAt.HasValue);

        return new PaceMetrics
        {
            ElapsedFraction = elapsedFraction,
            ExpectedPercent = expectedPercent,
            DeltaPoints = deltaPts,
            TimeUntilReset = remaining,
            EstimatedTimeToExhaustion = timeToExhaust,
            Level = level,
            ResetText = resetText,
            PaceSummaryText = summaryText
        };
    }

    public static PaceLevel CalculateOverallLevel(ProviderUsage usage, DateTimeOffset now)
    {
        if (!usage.HasData) return PaceLevel.Unknown;

        var five = usage.CurrentWindow(usage.FiveHour, now);
        var seven = usage.CurrentWindow(usage.SevenDay, now);
        var fiveLevel = five != null ? Calculate(five, now).Level : PaceLevel.Unknown;
        var sevenLevel = seven != null ? Calculate(seven, now).Level : PaceLevel.Unknown;

        return (PaceLevel)Math.Max((int)fiveLevel, (int)sevenLevel);
    }

    public static string GetBadgeText(PaceLevel level) => level switch
    {
        PaceLevel.Relaxed => Loc.T("余裕あり", "Relaxed"),
        PaceLevel.Normal => Loc.T("ペース良好", "On pace"),
        PaceLevel.Elevated => Loc.T("やや高め", "Elevated"),
        PaceLevel.High => Loc.T("ハイペース", "High pace"),
        PaceLevel.Critical => Loc.T("上限間近", "Near limit"),
        _ => Loc.T("取得待機", "Waiting")
    };

    public static string FormatRelativeUpdated(DateTimeOffset? lastUpdated, DateTimeOffset now)
    {
        if (!lastUpdated.HasValue) return Loc.T("未取得", "Not updated yet");
        var diff = now - lastUpdated.Value;
        if (diff.TotalSeconds < 10) return Loc.T("たった今更新", "Updated just now");
        if (diff.TotalSeconds < 60)
        {
            var s = (int)diff.TotalSeconds;
            return Loc.IsJapanese ? $"{s}秒前に更新" : $"Updated {s}s ago";
        }
        if (diff.TotalMinutes < 60)
        {
            var m = (int)diff.TotalMinutes;
            return Loc.IsJapanese ? $"{m}分前に更新" : $"Updated {m} min ago";
        }
        if (diff.TotalHours < 24)
        {
            var h = (int)diff.TotalHours;
            return Loc.IsJapanese ? $"{h}時間前に更新" : $"Updated {h} h ago";
        }
        return Loc.IsJapanese
            ? $"{lastUpdated.Value.ToLocalTime():M/d HH:mm} 更新"
            : $"Updated {lastUpdated.Value.ToLocalTime():MMM d HH:mm}";
    }

    private static PaceLevel ClassifyWindowLevel(
        double used,
        double deltaPts,
        TimeSpan? remaining,
        TimeSpan? timeToExhaust)
    {
        if (used >= 95.0) return PaceLevel.Critical;
        if (used >= 85.0 || deltaPts >= 18.0) return PaceLevel.High;
        if (timeToExhaust.HasValue && remaining.HasValue && timeToExhaust.Value < remaining.Value && deltaPts >= 8.0)
            return PaceLevel.High;
        if (deltaPts >= 5.0 || used >= 70.0) return PaceLevel.Elevated;
        if (deltaPts <= -5.0 && used < 60.0) return PaceLevel.Relaxed;
        return PaceLevel.Normal;
    }

    private static string FormatResetText(DateTimeOffset? resetsAt, TimeSpan? remaining)
    {
        if (!resetsAt.HasValue || !remaining.HasValue)
            return Loc.T("リセット時刻不明", "Reset time unknown");

        if (remaining.Value.TotalSeconds <= 30)
            return Loc.T("まもなくリセット", "Resets shortly");

        var local = resetsAt.Value.ToLocalTime();
        var durPart = FormatDuration(remaining.Value);

        if (Loc.IsJapanese)
        {
            var dow = JapaneseDays[(int)local.DayOfWeek];
            return $"あと {durPart}（{dow} {local:HH:mm}）";
        }
        else
        {
            var dow = EnglishDays[(int)local.DayOfWeek];
            return $"Resets in {durPart} ({dow} {local:HH:mm})";
        }
    }

    private static string FormatPaceSummary(
        double used,
        double deltaPts,
        TimeSpan? remaining,
        TimeSpan? timeToExhaust,
        bool hasResetTime)
    {
        if (used >= 100.0)
            return Loc.T("上限に到達", "Limit reached");

        if (!hasResetTime)
        {
            var left = Math.Max(0, (int)Math.Round(100 - used));
            return Loc.IsJapanese ? $"残り {left}%" : $"{left}% remaining";
        }

        var roundedDelta = (int)Math.Round(Math.Abs(deltaPts));

        if (deltaPts <= -2.0)
            return Loc.IsJapanese ? $"余裕 +{roundedDelta}pt" : $"{roundedDelta} pts to spare";

        if (deltaPts < 5.0)
            return Loc.T("標準ペース", "On pace");

        if (timeToExhaust.HasValue && remaining.HasValue && timeToExhaust.Value < remaining.Value)
        {
            var dur = FormatDuration(timeToExhaust.Value);
            return Loc.IsJapanese
                ? $"超過 +{roundedDelta}pt・あと {dur} で上限予測"
                : $"{roundedDelta} pts above · runs out in {dur}";
        }

        return Loc.IsJapanese ? $"ペース超過 +{roundedDelta}pt" : $"{roundedDelta} pts above pace";
    }

    public static string FormatDuration(TimeSpan span)
    {
        if (span.TotalMinutes < 1)
            return Loc.T("1分未満", "< 1 min");

        var totalMinutes = (int)Math.Ceiling(span.TotalMinutes);
        var days = totalMinutes / (24 * 60);
        var hours = (totalMinutes % (24 * 60)) / 60;
        var minutes = totalMinutes % 60;

        if (Loc.IsJapanese)
        {
            if (days > 0) return hours > 0 ? $"{days}日{hours}時間" : $"{days}日";
            if (hours > 0) return minutes > 0 ? $"{hours}時間{minutes}分" : $"{hours}時間";
            return $"{minutes}分";
        }
        else
        {
            if (days > 0) return hours > 0 ? $"{days} d {hours} h" : $"{days} d";
            if (hours > 0) return minutes > 0 ? $"{hours} h {minutes} min" : $"{hours} h";
            return $"{minutes} min";
        }
    }
}
