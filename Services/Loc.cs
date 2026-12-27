using System;
using System.Globalization;
using AiUsageMonitor.Models;

namespace AiUsageMonitor.Services;

public static class Loc
{
    private static string _languageSetting = "auto";

    public static string LanguageSetting
    {
        get => _languageSetting;
        set => _languageSetting = value is "ja" or "en" or "auto" ? value : "auto";
    }

    public static bool IsJapanese => _languageSetting switch
    {
        "ja" => true,
        "en" => false,
        _ => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("ja", StringComparison.OrdinalIgnoreCase)
    };

    public static string T(string ja, string en) => IsJapanese ? ja : en;

    public static string AppTitle => T("AI 使用量モニター", "AI Usage Monitor");
    public static string HeaderSubtitle => T("5時間枠 / 7日間枠", "5-Hour / Weekly");
    public static string SettingsTitle => T("設定", "Settings");

    // Provider subtitles
    public static string GeminiGroupLabel => T("Gemini 群", "Gemini");
    public static string ClaudeGptGroupLabel => T("Claude / GPT 群", "Claude / GPT");

    public static string GetProviderPlanDisplay(ProviderKind kind, string? planLabel)
    {
        return kind switch
        {
            ProviderKind.AntigravityGemini => GeminiGroupLabel,
            ProviderKind.AntigravityClaudeGpt => ClaudeGptGroupLabel,
            _ => planLabel ?? string.Empty
        };
    }

    // Window labels
    private enum WindowKind { FiveHour, Weekly, Days, Hours }

    // Single source of truth for "which window is this?" used by both the long and short labels.
    private static (WindowKind Kind, int Value) ClassifyWindow(TimeSpan duration, bool isPrimary)
    {
        var hours = Math.Round(duration.TotalHours);
        if (hours == 5) return (WindowKind.FiveHour, 5);
        if (Math.Abs(duration.TotalDays - 7) < 0.2) return (WindowKind.Weekly, 7);
        if (duration.TotalDays >= 1) return (WindowKind.Days, (int)Math.Round(duration.TotalDays));
        if (hours >= 1) return (WindowKind.Hours, (int)hours);
        return isPrimary ? (WindowKind.FiveHour, 5) : (WindowKind.Weekly, 7);
    }

    public static string FormatWindowLabel(TimeSpan duration, bool isPrimary)
    {
        var (kind, value) = ClassifyWindow(duration, isPrimary);
        return kind switch
        {
            WindowKind.FiveHour => T("5時間枠", "5 hours"),
            WindowKind.Weekly => T("7日間（週次）", "Weekly"),
            WindowKind.Days => IsJapanese ? $"{value}日間枠" : $"{value} days",
            _ => IsJapanese ? $"{value}時間枠" : $"{value} hours"
        };
    }

    public static string FormatShortWindowTag(TimeSpan duration, bool isPrimary)
    {
        var (kind, value) = ClassifyWindow(duration, isPrimary);
        return kind is WindowKind.Weekly or WindowKind.Days ? $"{value}d" : $"{value}h";
    }

    // Availability status messages (re-evaluated live when language changes)
    public static (string Title, string Hint) GetAvailabilityText(ProviderUsage usage)
    {
        switch (usage.Kind)
        {
            case ProviderKind.Claude:
                return usage.Availability switch
                {
                    ProviderAvailability.Loading => (T("データを取得しています...", "Loading usage..."), string.Empty),
                    ProviderAvailability.NotInstalled => (
                        T("Claude Code の認証情報が見つかりません", "Claude Code credentials not found"),
                        T("Claude Code をインストールしてログインすると自動で連携されます。", "Install and sign in to Claude Code to connect automatically.")),
                    ProviderAvailability.NotAuthenticated when usage.StatusReason == ProviderStatusReason.SessionExpired => (
                        T("セッションの有効期限が切れました", "Claude Code session expired"),
                        T("ターミナルで `claude` を開いてログイン／セッション更新してください。", "Open `claude` in your terminal to sign in or refresh your session.")),
                    ProviderAvailability.NotAuthenticated => (
                        T("Claude Code に未ログインです", "Not signed in to Claude Code"),
                        T("ターミナルで `claude` を起動してログインしてください。", "Run `claude` in your terminal to sign in.")),
                    ProviderAvailability.TokenExpired => (
                        T("アクセストークンの有効期限が切れました", "Access token expired"),
                        T("ログインは有効です。Claude Code を起動すると自動復帰します。", "Your login is still valid. Open Claude Code to auto-resume.")),
                    ProviderAvailability.RateLimited => (
                        T("一時的にレート制限中です", "Temporarily rate limited"),
                        T("数分後に自動で再取得します。", "Will retry automatically in a few minutes.")),
                    _ when usage.StatusReason == ProviderStatusReason.CredentialsReadFailed => (
                        T("認証ファイルの読み込みに失敗しました", "Failed to read credentials file"),
                        usage.DetailHint ?? string.Empty),
                    _ => (
                        T("使用量の取得に失敗しました", "Failed to fetch usage"),
                        usage.DetailHint ?? string.Empty)
                };

            case ProviderKind.AntigravityGemini:
            case ProviderKind.AntigravityClaudeGpt:
                return usage.Availability switch
                {
                    ProviderAvailability.Loading => (T("データを取得しています...", "Loading usage..."), string.Empty),
                    ProviderAvailability.NotInstalled => (
                        T("公式 CLI（agy）が未インストールです", "Official CLI (agy) not installed"),
                        T("公式 CLI をインストールしてログインすると 5時間枠・週間枠の使用量が自動表示されます。", "Install the official CLI and sign in to track 5-hour and weekly limits.")),
                    ProviderAvailability.NotAuthenticated => (
                        T("Antigravity CLI に未ログインです", "Not signed in to Antigravity CLI"),
                        T("ターミナルで `agy` を実行し、Google アカウントでログインしてください。", "Run `agy` in your terminal and sign in with your Google account.")),
                    _ when usage.StatusReason == ProviderStatusReason.ApiKeyUnsupported => (
                        T("API キー認証ではクォータ取得に対応していません", "Quota tracking is not supported with API key auth"),
                        T("Google AI Pro / Ultra 等のアカウントログインで利用できます。", "Sign in with a Google account (Google AI Pro / Ultra, etc.) via `agy`.")),
                    _ when usage.StatusReason == ProviderStatusReason.Timeout => (
                        T("クォータ情報の取得がタイムアウトしました", "Timed out while reading Antigravity quota"),
                        T("通信状態やターミナルでの `agy usage` の動作を確認してください。", "Check your connection or verify `agy usage` in your terminal.")),
                    _ when usage.StatusReason == ProviderStatusReason.ModelGroupMissing => (
                        usage.Kind == ProviderKind.AntigravityGemini
                            ? T("Gemini モデル群のデータが見つかりませんでした", "No quota data found for Gemini models")
                            : T("Claude / GPT モデル群のデータが見つかりませんでした", "No quota data found for Claude / GPT models"),
                        T("ご利用のプランにこのモデル群が含まれているか確認してください。", "Check whether your plan includes this model group.")),
                    _ => (
                        T("クォータ情報を読み取れませんでした", "Could not read Antigravity quota"),
                        !string.IsNullOrWhiteSpace(usage.DetailHint)
                            ? usage.DetailHint
                            : T("ターミナルで `agy usage` が動作するか確認してください。", "Check if `agy usage` works in your terminal."))
                };

            case ProviderKind.Codex:
                return usage.Availability switch
                {
                    ProviderAvailability.Loading => (T("データを取得しています...", "Loading usage..."), string.Empty),
                    ProviderAvailability.NotInstalled => (
                        T("Codex CLI の認証情報が見つかりません", "Codex CLI credentials not found"),
                        T("Codex CLI をインストールして `codex login` でログインすると自動連携されます。", "Install Codex CLI and run `codex login` to connect automatically.")),
                    ProviderAvailability.NotAuthenticated when usage.StatusReason == ProviderStatusReason.ApiKeyUnsupported => (
                        T("API キー接続では使用枠を取得できません", "Usage limits unavailable with API key auth"),
                        T("ターミナルで `codex login` を実行し、ChatGPT アカウントでログインしてください。", "Run `codex login` in your terminal and sign in with your ChatGPT account.")),
                    ProviderAvailability.NotAuthenticated when usage.StatusReason == ProviderStatusReason.SessionExpired => (
                        T("セッションの有効期限が切れました", "Codex session expired"),
                        T("ターミナルで `codex login` を実行してトークンを更新してください。", "Run `codex login` in your terminal to refresh your sign-in.")),
                    ProviderAvailability.NotAuthenticated => (
                        T("Codex CLI に未ログインです", "Codex CLI sign-in required"),
                        T("ターミナルで `codex login` を実行し、ChatGPT アカウントでログインしてください。", "Run `codex login` in your terminal with your ChatGPT account.")),
                    ProviderAvailability.RateLimited => (
                        T("一時的にレート制限中です", "Temporarily rate limited"),
                        T("数分後に自動で再取得します。", "Will retry automatically in a few minutes.")),
                    _ when usage.StatusReason == ProviderStatusReason.CredentialsReadFailed => (
                        T("Codex 認証ファイルの読み込みに失敗しました", "Failed to read Codex auth file"),
                        usage.DetailHint ?? string.Empty),
                    _ when usage.StatusReason == ProviderStatusReason.NoQuotaData => (
                        T("使用枠データが含まれていませんでした", "No quota window data in response"),
                        T("Codex のプラン設定やログイン状態を確認してください。", "Check your Codex plan or sign-in status.")),
                    _ => (
                        T("Codex の使用量取得に失敗しました", "Failed to fetch Codex usage"),
                        usage.DetailHint ?? string.Empty)
                };

            default:
                return (usage.StatusMessage ?? string.Empty, usage.DetailHint ?? string.Empty);
        }
    }

    public static string GetAvailabilityBadge(ProviderAvailability availability) => availability switch
    {
        ProviderAvailability.Loading => T("読込中", "Loading"),
        ProviderAvailability.NotInstalled => T("未導入", "Not installed"),
        ProviderAvailability.NotAuthenticated => T("未ログイン", "Sign in"),
        ProviderAvailability.TokenExpired => T("トークン期限切れ", "Token expired"),
        ProviderAvailability.RateLimited => T("制限中", "Rate limited"),
        _ => T("取得不可", "Unavailable")
    };

    public static string GetBreakdownDisplayName(string key, string fallback) => key switch
    {
        "claude_code" => "Code",
        "chat" => "Chat",
        "claude_duet" => "Duet",
        "cowork" => "Cowork",
        "other" => T("その他", "Other"),
        _ => fallback
    };

    public static string GetCacheNotice(string? rawStatus)
    {
        if (string.IsNullOrWhiteSpace(rawStatus)) return string.Empty;
        if (rawStatus.Equals(ProviderUsage.CacheTokenExpired, StringComparison.Ordinal))
            return T("※ トークン期限切れのため前回値を表示中（Claude Code 起動で自動復帰）", "* Token expired; showing cached data (open Claude Code to resume)");
        if (rawStatus.Equals(ProviderUsage.CacheFetchFailed, StringComparison.Ordinal))
            return T("※ 取得に失敗したため前回値を表示中", "* Fetch failed; showing cached data");
        if (rawStatus.Equals(ProviderUsage.CacheRateLimited, StringComparison.Ordinal) ||
            rawStatus.Contains("rate_limit", StringComparison.OrdinalIgnoreCase) || rawStatus.Contains("制限"))
            return T("※ API取得制限中のためキャッシュを表示中", "* Rate limited; showing cached data");
        if (rawStatus.Equals(ProviderUsage.CacheNetworkError, StringComparison.Ordinal) ||
            rawStatus.Contains("error", StringComparison.OrdinalIgnoreCase) || rawStatus.Contains("通信"))
            return T("※ 通信エラーのため前回値を表示中", "* Network error; showing last cached data");
        return $"※ {rawStatus}";
    }
}
