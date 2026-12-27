using System;
using System.Collections.Generic;

namespace AiUsageMonitor.Models;

public enum ProviderKind
{
    Claude,
    AntigravityGemini,
    AntigravityClaudeGpt,
    Codex
}

public enum ProviderAvailability
{
    Loading,
    Available,
    NotInstalled,
    NotAuthenticated,
    TokenExpired,
    RateLimited,
    Error
}

public enum ProviderStatusReason
{
    None,
    SessionExpired,
    ApiKeyUnsupported,
    CredentialsReadFailed,
    Timeout,
    ModelGroupMissing,
    NoQuotaData
}

public enum PaceLevel
{
    Unknown,
    Relaxed,
    Normal,
    Elevated,
    High,
    Critical
}

public sealed class QuotaWindow
{
    public string Label { get; init; } = string.Empty;
    public TimeSpan WindowDuration { get; init; }
    public double UtilizationPercent { get; init; }
    public double? PrecisePercent { get; init; }
    public DateTimeOffset? ResetsAt { get; init; }

    public double EffectivePercent => Math.Clamp(PrecisePercent ?? UtilizationPercent, 0, 100);
    public int DisplayPercent => (int)Math.Round(Math.Clamp(UtilizationPercent, 0, 100));
}

public sealed class BreakdownItem
{
    public string Key { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public int PercentOfLimit { get; init; }
    public int SharePercent { get; init; }
}

public sealed class ModelGroupQuota
{
    public string GroupName { get; init; } = string.Empty;
    public QuotaWindow? FiveHour { get; init; }
    public QuotaWindow? SevenDay { get; init; }
}

public sealed class ProviderUsage
{
    public const string CacheTokenExpired = "token_expired_cached";
    public const string CacheFetchFailed = "fetch_failed_cached";
    public const string CacheRateLimited = "rate_limited_cached";
    public const string CacheNetworkError = "network_error_cached";

    public ProviderKind Kind { get; init; }
    public string DisplayName { get; init; } = string.Empty;
    public string? PlanLabel { get; init; }
    public ProviderAvailability Availability { get; init; } = ProviderAvailability.Loading;
    public ProviderStatusReason StatusReason { get; init; } = ProviderStatusReason.None;
    public string? StatusMessage { get; init; }
    public string? DetailHint { get; init; }
    public string? InstallCommand { get; init; }
    public string? DocsUrl { get; init; }
    public QuotaWindow? FiveHour { get; init; }
    public QuotaWindow? SevenDay { get; init; }
    public List<ModelGroupQuota> ModelGroups { get; init; } = new();
    public List<BreakdownItem> WeeklyBreakdown { get; init; } = new();
    public DateTimeOffset? LastUpdated { get; init; }
    public bool IsStaleTokenExpired { get; init; }

    public bool HasData => Availability == ProviderAvailability.Available && (FiveHour != null || SevenDay != null);

    /// <summary>True when this is a previously fetched value shown because the latest fetch didn't succeed.</summary>
    public bool IsStale => HasData && !string.IsNullOrWhiteSpace(StatusMessage);

    /// <summary>
    /// True when the window was reset after this data was fetched, so its percentage no longer applies.
    /// Data fetched after the reset time is trusted even if the API still reports an old reset time.
    /// </summary>
    public bool IsWindowExpired(QuotaWindow? window, DateTimeOffset now) =>
        window?.ResetsAt is { } resetsAt && resetsAt <= now &&
        LastUpdated is { } fetchedAt && fetchedAt < resetsAt;

    /// <summary>The window if its value still applies, otherwise null.</summary>
    public QuotaWindow? CurrentWindow(QuotaWindow? window, DateTimeOffset now) =>
        IsWindowExpired(window, now) ? null : window;

    /// <summary>Copy of this usage marked as a cached (stale) value. LastUpdated keeps the original fetch time.</summary>
    public ProviderUsage AsCached(string statusMessage, bool isTokenExpired = false) => new()
    {
        Kind = Kind,
        DisplayName = DisplayName,
        PlanLabel = PlanLabel,
        Availability = Availability,
        StatusMessage = statusMessage,
        FiveHour = FiveHour,
        SevenDay = SevenDay,
        ModelGroups = ModelGroups,
        WeeklyBreakdown = WeeklyBreakdown,
        LastUpdated = LastUpdated,
        IsStaleTokenExpired = isTokenExpired
    };
}

public sealed class PaceMetrics
{
    public double ElapsedFraction { get; init; }
    public double ExpectedPercent { get; init; }
    public double DeltaPoints { get; init; }
    public TimeSpan? TimeUntilReset { get; init; }
    public TimeSpan? EstimatedTimeToExhaustion { get; init; }
    public PaceLevel Level { get; init; }
    public string ResetText { get; init; } = string.Empty;
    public string PaceSummaryText { get; init; } = string.Empty;
}
