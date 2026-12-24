using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AiUsageMonitor.Models;

namespace AiUsageMonitor.Services;

public sealed class CodexUsageService : IDisposable
{
    public const string InstallCommand = "npm i -g @openai/codex && codex login";
    public const string DocsUrl = "https://developers.openai.com/codex/cli/";
    private const string UsageEndpoint = "https://chatgpt.com/backend-api/wham/usage";

    private readonly HttpClient _httpClient;
    private DateTimeOffset _rateLimitedUntil = DateTimeOffset.MinValue;
    private ProviderUsage? _lastGoodUsage;

    public CodexUsageService()
    {
        _httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(15)
        };
    }

    public async Task<ProviderUsage> FetchAsync(bool force, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;

        if (!force && now < _rateLimitedUntil)
        {
            return BuildRateLimited();
        }

        var authPath = GetAuthFilePath();
        if (!File.Exists(authPath))
        {
            return new ProviderUsage
            {
                Kind = ProviderKind.Codex,
                DisplayName = "Codex",
                Availability = ProviderAvailability.NotInstalled,
                StatusMessage = "Codex CLI の認証情報が見つかりません",
                DetailHint = "Codex CLI をインストールして `codex login` でログインすると自動連携されます。",
                InstallCommand = InstallCommand,
                DocsUrl = DocsUrl
            };
        }

        string? accessToken = null;
        string? accountId = null;
        bool hasApiKeyOnly = false;

        try
        {
            var raw = await File.ReadAllTextAsync(authPath, ct);
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;

            if (root.TryGetProperty("tokens", out var tokens) && tokens.ValueKind == JsonValueKind.Object)
            {
                accessToken = ReadString(tokens, "access_token");
                accountId = ReadString(tokens, "account_id");
            }

            accessToken ??= ReadString(root, "access_token");
            accountId ??= ReadString(root, "account_id");

            if (string.IsNullOrWhiteSpace(accessToken))
            {
                var apiKey = ReadString(root, "OPENAI_API_KEY");
                hasApiKeyOnly = !string.IsNullOrWhiteSpace(apiKey);
            }
        }
        catch (Exception ex)
        {
            return new ProviderUsage
            {
                Kind = ProviderKind.Codex,
                DisplayName = "Codex",
                Availability = ProviderAvailability.Error,
                StatusMessage = "Codex 認証ファイルの読み込みに失敗しました",
                DetailHint = ex.Message
            };
        }

        if (string.IsNullOrWhiteSpace(accessToken))
        {
            return new ProviderUsage
            {
                Kind = ProviderKind.Codex,
                DisplayName = "Codex",
                Availability = ProviderAvailability.NotAuthenticated,
                StatusMessage = hasApiKeyOnly
                    ? "API キー接続では使用枠を取得できません"
                    : "Codex CLI に未ログインです",
                DetailHint = "ターミナルで `codex login` を実行し、ChatGPT アカウントでログインしてください。",
                InstallCommand = "codex login",
                DocsUrl = DocsUrl
            };
        }

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, UsageEndpoint);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            req.Headers.TryAddWithoutValidation("User-Agent", "codex-cli");
            if (!string.IsNullOrWhiteSpace(accountId))
            {
                req.Headers.TryAddWithoutValidation("ChatGPT-Account-Id", accountId);
            }

            using var res = await _httpClient.SendAsync(req, ct);

            if (res.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var retryAfter = res.Headers.RetryAfter?.Delta
                                 ?? (res.Headers.RetryAfter?.Date - DateTimeOffset.UtcNow)
                                 ?? TimeSpan.FromMinutes(5);
                if (retryAfter < TimeSpan.FromMinutes(1)) retryAfter = TimeSpan.FromMinutes(2);
                _rateLimitedUntil = DateTimeOffset.UtcNow + retryAfter;

                return BuildRateLimited();
            }

            if (res.StatusCode == HttpStatusCode.Unauthorized || res.StatusCode == HttpStatusCode.Forbidden)
            {
                return new ProviderUsage
                {
                    Kind = ProviderKind.Codex,
                    DisplayName = "Codex",
                    Availability = ProviderAvailability.NotAuthenticated,
                    StatusMessage = "セッションの有効期限が切れました",
                    DetailHint = "ターミナルで `codex login` を実行してトークンを更新してください。",
                    InstallCommand = "codex login",
                    DocsUrl = DocsUrl
                };
            }

            res.EnsureSuccessStatusCode();

            var body = await res.Content.ReadAsStringAsync(ct);
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;

            var planLabel = FormatPlanLabel(ReadString(root, "plan_type"));

            QuotaWindow? fiveHour = null;
            QuotaWindow? sevenDay = null;

            if (root.TryGetProperty("rate_limit", out var rl) && rl.ValueKind == JsonValueKind.Object)
            {
                fiveHour = ParseWindow(rl, "primary_window", "5時間枠", TimeSpan.FromHours(5));
                sevenDay = ParseWindow(rl, "secondary_window", "7日間（週次）", TimeSpan.FromDays(7));
            }

            if (fiveHour == null && sevenDay == null)
            {
                return new ProviderUsage
                {
                    Kind = ProviderKind.Codex,
                    DisplayName = "Codex",
                    PlanLabel = planLabel,
                    Availability = ProviderAvailability.Error,
                    StatusMessage = "使用枠データが含まれていませんでした",
                    DetailHint = "Codex のプラン設定やログイン状態を確認してください。"
                };
            }

            var usage = new ProviderUsage
            {
                Kind = ProviderKind.Codex,
                DisplayName = "Codex",
                PlanLabel = planLabel,
                Availability = ProviderAvailability.Available,
                FiveHour = fiveHour,
                SevenDay = sevenDay,
                LastUpdated = DateTimeOffset.UtcNow
            };

            _lastGoodUsage = usage;
            _rateLimitedUntil = DateTimeOffset.MinValue;
            return usage;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (_lastGoodUsage != null)
            {
                return _lastGoodUsage.AsCached("通信エラーのため前回値を表示中");
            }

            return new ProviderUsage
            {
                Kind = ProviderKind.Codex,
                DisplayName = "Codex",
                Availability = ProviderAvailability.Error,
                StatusMessage = "Codex の使用量取得に失敗しました",
                DetailHint = ex.Message
            };
        }
    }

    private ProviderUsage BuildRateLimited()
    {
        if (_lastGoodUsage != null)
        {
            return _lastGoodUsage.AsCached("API取得制限中のためキャッシュを表示中");
        }

        return new ProviderUsage
        {
            Kind = ProviderKind.Codex,
            DisplayName = "Codex",
            Availability = ProviderAvailability.RateLimited,
            StatusMessage = "一時的にレート制限中です",
            DetailHint = "数分後に自動で再取得します。"
        };
    }

    private static string GetAuthFilePath()
    {
        var codexHome = Environment.GetEnvironmentVariable("CODEX_HOME");
        if (!string.IsNullOrWhiteSpace(codexHome))
        {
            return Path.Combine(codexHome.Trim(), "auth.json");
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".codex",
            "auth.json");
    }

    private static QuotaWindow? ParseWindow(JsonElement rl, string propName, string defaultLabel, TimeSpan defaultDuration)
    {
        if (!rl.TryGetProperty(propName, out var el) || el.ValueKind != JsonValueKind.Object)
            return null;

        var usedPct = ReadDouble(el, "used_percent");
        if (!usedPct.HasValue) return null;

        var windowSecs = ReadDouble(el, "limit_window_seconds");
        var duration = windowSecs.HasValue && windowSecs.Value > 0
            ? TimeSpan.FromSeconds(windowSecs.Value)
            : defaultDuration;

        var label = FormatWindowLabel(duration, defaultLabel);

        DateTimeOffset? resetsAt = null;
        var resetAtUnix = ReadLong(el, "reset_at");
        if (resetAtUnix.HasValue && resetAtUnix.Value > 0)
        {
            resetsAt = DateTimeOffset.FromUnixTimeSeconds(resetAtUnix.Value);
        }
        else
        {
            var resetAfter = ReadDouble(el, "reset_after_seconds");
            if (resetAfter.HasValue && resetAfter.Value >= 0)
            {
                resetsAt = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(resetAfter.Value);
            }
        }

        return new QuotaWindow
        {
            Label = label,
            WindowDuration = duration,
            UtilizationPercent = Math.Clamp(usedPct.Value, 0, 100),
            PrecisePercent = Math.Clamp(usedPct.Value, 0, 100),
            ResetsAt = resetsAt
        };
    }

    private static string FormatWindowLabel(TimeSpan duration, string fallback)
    {
        var hours = Math.Round(duration.TotalHours);
        if (hours == 5) return "5時間枠";
        if (Math.Abs(duration.TotalDays - 7) < 0.2) return "7日間（週次）";
        if (duration.TotalDays >= 1) return $"{(int)Math.Round(duration.TotalDays)}日間枠";
        if (hours >= 1) return $"{(int)hours}時間枠";
        return fallback;
    }

    private static string? FormatPlanLabel(string? planType)
    {
        if (string.IsNullOrWhiteSpace(planType)) return null;
        return planType.ToLowerInvariant() switch
        {
            "free" => "Free",
            "plus" => "Plus",
            "pro" => "Pro",
            "team" => "Team",
            "business" => "Business",
            "enterprise" => "Enterprise",
            "edu" => "Edu",
            _ => char.ToUpperInvariant(planType[0]) + planType[1..]
        };
    }

    private static string? ReadString(JsonElement el, string name) =>
        el.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    private static double? ReadDouble(JsonElement el, string name) =>
        el.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetDouble(out var d) ? d : null;

    private static long? ReadLong(JsonElement el, string name) =>
        el.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out var l) ? l : null;

    public void Dispose()
    {
        _httpClient.Dispose();
    }
}
