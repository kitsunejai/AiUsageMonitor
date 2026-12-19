using System.Text.Json.Serialization;

namespace AiUsageMonitor.Models;

public sealed class AppSettings
{
    public const int MinRefreshSeconds = 10;
    public const int MaxRefreshSeconds = 3600;

    /// <summary>Auto-refresh interval in seconds (10 - 3600). Default: 180 (3 minutes).</summary>
    public int RefreshIntervalSeconds { get; set; } = 180;

    /// <summary>Legacy field kept for seamless migration from older settings.json files.</summary>
    public int? RefreshIntervalMinutes { get; set; }

    public int TaskbarOffsetX { get; set; } = -36;
    public bool ShowClaude { get; set; } = true;
    public bool ShowAntigravityGemini { get; set; } = true;
    public bool ShowAntigravityClaudeGpt { get; set; } = true;
    public bool ShowCodex { get; set; } = true;
    public bool ShowTaskbarWidget { get; set; } = true;
    public bool ShowTaskbarWindowLabels { get; set; } = false;
    public bool SwapTaskbarWindowRows { get; set; } = false;
    public bool HideOnFullscreen { get; set; } = true;
    public bool LaunchAtStartup { get; set; } = false;
    public bool ShowBreakdown { get; set; } = true;
    public bool AutoCheckUpdates { get; set; } = true;

    /// <summary>"auto", "ja", or "en"</summary>
    public string Language { get; set; } = "auto";

    /// <summary>"used" or "remaining"</summary>
    public string UsageDisplayMode { get; set; } = "used";

    [JsonIgnore]
    public bool ShowRemaining => string.Equals(UsageDisplayMode, "remaining", System.StringComparison.OrdinalIgnoreCase);
}
