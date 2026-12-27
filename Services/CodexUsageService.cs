using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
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
            _lastGoodUsage = null;
            return new ProviderUsage
            {
                Kind = ProviderKind.Codex,
                DisplayName = "Codex",
                Availability = ProviderAvailability.NotInstalled,
                InstallCommand = InstallCommand,
                DocsUrl = DocsUrl
            };
        }

        string? accessToken;
        string? accountId;
        bool hasApiKeyOnly;

        try
        {
            (accessToken, accountId, hasApiKeyOnly) = await TryReadAuthFileAsync(authPath, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (_lastGoodUsage != null)
            {
                return _lastGoodUsage.AsCached(ProviderUsage.CacheFetchFailed);
            }

            return new ProviderUsage
            {
                Kind = ProviderKind.Codex,
                DisplayName = "Codex",
                Availability = ProviderAvailability.Error,
                StatusReason = ProviderStatusReason.CredentialsReadFailed,
                DetailHint = ex.Message
            };
        }

        if (string.IsNullOrWhiteSpace(accessToken))
        {
            _lastGoodUsage = null;
            return new ProviderUsage
            {
                Kind = ProviderKind.Codex,
                DisplayName = "Codex",
                Availability = ProviderAvailability.NotAuthenticated,
                StatusReason = hasApiKeyOnly ? ProviderStatusReason.ApiKeyUnsupported : ProviderStatusReason.None,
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
                _lastGoodUsage = null;
                return new ProviderUsage
                {
                    Kind = ProviderKind.Codex,
                    DisplayName = "Codex",
                    Availability = ProviderAvailability.NotAuthenticated,
                    StatusReason = ProviderStatusReason.SessionExpired,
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
                    StatusReason = ProviderStatusReason.NoQuotaData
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
                return _lastGoodUsage.AsCached(ProviderUsage.CacheNetworkError);
            }

            return new ProviderUsage
            {
                Kind = ProviderKind.Codex,
                DisplayName = "Codex",
                Availability = ProviderAvailability.Error,
                DetailHint = ex.Message
            };
        }
    }

    private ProviderUsage BuildRateLimited()
    {
        if (_lastGoodUsage != null)
        {
            return _lastGoodUsage.AsCached(ProviderUsage.CacheRateLimited);
        }

        return new ProviderUsage
        {
            Kind = ProviderKind.Codex,
            DisplayName = "Codex",
            Availability = ProviderAvailability.RateLimited
        };
    }

    private static async Task<(string? AccessToken, string? AccountId, bool HasApiKeyOnly)> TryReadAuthFileAsync(
        string authPath,
        CancellationToken ct)
    {
        int[] retryDelaysMs = [150, 300];
        Exception? lastError = null;

        for (int attempt = 0; attempt <= retryDelaysMs.Length; attempt++)
        {
            try
            {
                await using var fs = new FileStream(
                    authPath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete,
                    4096,
                    useAsync: true);
                using var reader = new StreamReader(fs, Encoding.UTF8);
                var raw = await reader.ReadToEndAsync(ct);

                using var doc = JsonDocument.Parse(raw);
                var root = doc.RootElement;

                string? accessToken = null;
                string? accountId = null;

                if (root.TryGetProperty("tokens", out var tokens) && tokens.ValueKind == JsonValueKind.Object)
                {
                    accessToken = ReadString(tokens, "access_token");
                    accountId = ReadString(tokens, "account_id");
                }

                accessToken ??= ReadString(root, "access_token");
                accountId ??= ReadString(root, "account_id");

                var hasApiKeyOnly = string.IsNullOrWhiteSpace(accessToken) &&
                                    !string.IsNullOrWhiteSpace(ReadString(root, "OPENAI_API_KEY"));

                return (accessToken, accountId, hasApiKeyOnly);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
                lastError = ex;
                if (attempt < retryDelaysMs.Length)
                {
                    await Task.Delay(retryDelaysMs[attempt], ct);
                }
            }
        }

        throw lastError ?? new IOException("Failed to read Codex auth file.");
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
