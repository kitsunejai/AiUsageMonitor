using System;
using System.Collections.Generic;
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

public sealed class ClaudeUsageService : IDisposable
{
    private const string UsageEndpoint = "https://api.anthropic.com/api/oauth/usage";

    private sealed record CredentialsSnapshot(
        string? AccessToken,
        string? RefreshToken,
        DateTimeOffset? ExpiresAt,
        DateTimeOffset? RefreshExpiresAt,
        string? PlanLabel,
        bool HasOAuthSection);

    private readonly HttpClient _httpClient;
    private DateTimeOffset _rateLimitedUntil = DateTimeOffset.MinValue;
    private ProviderUsage? _lastGoodUsage;

    public ClaudeUsageService()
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
            return BuildRateLimited(planLabel: null);
        }

        var credPath = GetCredentialsPath();
        if (!File.Exists(credPath))
        {
            return new ProviderUsage
            {
                Kind = ProviderKind.Claude,
                DisplayName = "Claude Code",
                Availability = ProviderAvailability.NotInstalled,
                StatusMessage = "Claude Code の認証情報が見つかりません",
                DetailHint = "Claude Code をインストールしてログインすると自動で連携されます。"
            };
        }

        CredentialsSnapshot creds;
        try
        {
            creds = await TryReadCredentialsAsync(credPath, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (_lastGoodUsage != null)
            {
                return BuildCachedUsage(_lastGoodUsage, "通信エラーのため前回値を表示中", isTokenExpired: false);
            }

            return new ProviderUsage
            {
                Kind = ProviderKind.Claude,
                DisplayName = "Claude Code",
                Availability = ProviderAvailability.Error,
                StatusMessage = "認証ファイルの読み込みに失敗しました",
                DetailHint = ex.Message
            };
        }

        if (!creds.HasOAuthSection || string.IsNullOrWhiteSpace(creds.AccessToken))
        {
            return new ProviderUsage
            {
                Kind = ProviderKind.Claude,
                DisplayName = "Claude Code",
                PlanLabel = creds.PlanLabel,
                Availability = ProviderAvailability.NotAuthenticated,
                StatusMessage = "Claude Code に未ログインです",
                DetailHint = "ターミナルで `claude` を起動してログインしてください。"
            };
        }

        var hasValidRefresh = HasValidRefreshToken(creds, now);
        var isAccessExpired = creds.ExpiresAt.HasValue && creds.ExpiresAt.Value <= now.AddSeconds(5);

        if (isAccessExpired)
        {
            return BuildTokenExpiredOrUnauth(creds.PlanLabel, hasValidRefresh);
        }

        try
        {
            using var res = await SendUsageRequestAsync(creds.AccessToken, ct);

            if (res.StatusCode == HttpStatusCode.Unauthorized || res.StatusCode == HttpStatusCode.Forbidden)
            {
                // Claude Code may have refreshed the token concurrently; re-read and retry once if changed.
                CredentialsSnapshot? refreshed = null;
                try
                {
                    if (File.Exists(credPath))
                    {
                        refreshed = await TryReadCredentialsAsync(credPath, ct);
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    // Fall back to existing snapshot on transient read failure
                }

                if (refreshed != null &&
                    !string.IsNullOrWhiteSpace(refreshed.AccessToken) &&
                    !string.Equals(refreshed.AccessToken, creds.AccessToken, StringComparison.Ordinal))
                {
                    using var retryRes = await SendUsageRequestAsync(refreshed.AccessToken, ct);
                    if (retryRes.StatusCode != HttpStatusCode.Unauthorized &&
                        retryRes.StatusCode != HttpStatusCode.Forbidden)
                    {
                        return await ProcessHttpResponseAsync(retryRes, refreshed.PlanLabel, ct);
                    }
                }

                var evalSnap = refreshed ?? creds;
                return BuildTokenExpiredOrUnauth(evalSnap.PlanLabel, HasValidRefreshToken(evalSnap, DateTimeOffset.UtcNow));
            }

            return await ProcessHttpResponseAsync(res, creds.PlanLabel, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (_lastGoodUsage != null)
            {
                return BuildCachedUsage(_lastGoodUsage, "通信エラーのため前回値を表示中", isTokenExpired: false);
            }

            return new ProviderUsage
            {
                Kind = ProviderKind.Claude,
                DisplayName = "Claude Code",
                PlanLabel = creds.PlanLabel,
                Availability = ProviderAvailability.Error,
                StatusMessage = "使用量の取得に失敗しました",
                DetailHint = ex.Message
            };
        }
    }

    public static string GetCredentialsPath()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".claude",
            ".credentials.json");
    }

    private async Task<HttpResponseMessage> SendUsageRequestAsync(string accessToken, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, UsageEndpoint);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        req.Headers.TryAddWithoutValidation("anthropic-beta", "oauth-2025-04-20");
        req.Headers.TryAddWithoutValidation("User-Agent", "claude-code/2.1.346");
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        return await _httpClient.SendAsync(req, ct);
    }

    private async Task<ProviderUsage> ProcessHttpResponseAsync(
        HttpResponseMessage res,
        string? planLabel,
        CancellationToken ct)
    {
        if (res.StatusCode == HttpStatusCode.TooManyRequests)
        {
            var retryAfter = res.Headers.RetryAfter?.Delta
                             ?? (res.Headers.RetryAfter?.Date - DateTimeOffset.UtcNow)
                             ?? TimeSpan.FromMinutes(5);
            if (retryAfter < TimeSpan.FromMinutes(1)) retryAfter = TimeSpan.FromMinutes(2);
            _rateLimitedUntil = DateTimeOffset.UtcNow + retryAfter;

            return BuildRateLimited(planLabel);
        }

        res.EnsureSuccessStatusCode();

        var body = await res.Content.ReadAsStringAsync(ct);
        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;

        var fiveHour = ParseWindow(root, "five_hour", "5時間枠", TimeSpan.FromHours(5));
        var sevenDay = ParseWindow(root, "seven_day", "7日間（週次）", TimeSpan.FromDays(7));

        // Fallback to `limits` array if top-level properties are absent
        if ((fiveHour == null || sevenDay == null) &&
            root.TryGetProperty("limits", out var limitsProp) &&
            limitsProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in limitsProp.EnumerateArray())
            {
                var group = item.TryGetProperty("group", out var g) ? g.GetString() : null;
                var pct = ReadDouble(item, "percent");
                var precise = ReadDouble(item, "percent_precise");
                var resetsAt = ReadDateTimeOffset(item, "resets_at");

                if (fiveHour == null && string.Equals(group, "session", StringComparison.OrdinalIgnoreCase) && pct.HasValue)
                {
                    fiveHour = new QuotaWindow
                    {
                        Label = "5時間枠",
                        WindowDuration = TimeSpan.FromHours(5),
                        UtilizationPercent = pct.Value,
                        PrecisePercent = precise,
                        ResetsAt = resetsAt
                    };
                }
                else if (sevenDay == null && string.Equals(group, "weekly", StringComparison.OrdinalIgnoreCase) && pct.HasValue)
                {
                    sevenDay = new QuotaWindow
                    {
                        Label = "7日間（週次）",
                        WindowDuration = TimeSpan.FromDays(7),
                        UtilizationPercent = pct.Value,
                        PrecisePercent = precise,
                        ResetsAt = resetsAt
                    };
                }
            }
        }

        var breakdown = ParseBreakdown(root);

        var usage = new ProviderUsage
        {
            Kind = ProviderKind.Claude,
            DisplayName = "Claude Code",
            PlanLabel = planLabel,
            Availability = ProviderAvailability.Available,
            FiveHour = fiveHour,
            SevenDay = sevenDay,
            WeeklyBreakdown = breakdown,
            LastUpdated = DateTimeOffset.UtcNow
        };

        _lastGoodUsage = usage;
        _rateLimitedUntil = DateTimeOffset.MinValue;
        return usage;
    }

    private ProviderUsage BuildTokenExpiredOrUnauth(string? planLabel, bool hasValidRefresh)
    {
        if (hasValidRefresh)
        {
            if (_lastGoodUsage != null)
            {
                return BuildCachedUsage(_lastGoodUsage, "token_expired_cached", isTokenExpired: true);
            }

            return new ProviderUsage
            {
                Kind = ProviderKind.Claude,
                DisplayName = "Claude Code",
                PlanLabel = planLabel,
                Availability = ProviderAvailability.TokenExpired,
                StatusMessage = "アクセストークンの有効期限が切れました",
                DetailHint = "ログインは有効です。Claude Code を起動すると自動復帰します。"
            };
        }

        return new ProviderUsage
        {
            Kind = ProviderKind.Claude,
            DisplayName = "Claude Code",
            PlanLabel = planLabel,
            Availability = ProviderAvailability.NotAuthenticated,
            StatusMessage = "セッションの有効期限が切れました",
            DetailHint = "Claude Code を開いてトークンを更新してください。"
        };
    }

    private ProviderUsage BuildRateLimited(string? planLabel)
    {
        if (_lastGoodUsage != null)
        {
            return BuildCachedUsage(_lastGoodUsage, "API取得制限中のためキャッシュを表示中", isTokenExpired: false);
        }

        return new ProviderUsage
        {
            Kind = ProviderKind.Claude,
            DisplayName = "Claude Code",
            PlanLabel = planLabel,
            Availability = ProviderAvailability.RateLimited,
            StatusMessage = "一時的にレート制限中です",
            DetailHint = "数分後に自動で再取得します。"
        };
    }

    private static ProviderUsage BuildCachedUsage(ProviderUsage cached, string statusMessage, bool isTokenExpired) =>
        cached.AsCached(statusMessage, isTokenExpired);

    private static bool HasValidRefreshToken(CredentialsSnapshot creds, DateTimeOffset now)
    {
        return !string.IsNullOrWhiteSpace(creds.RefreshToken) &&
               (!creds.RefreshExpiresAt.HasValue || creds.RefreshExpiresAt.Value > now);
    }

    private static async Task<CredentialsSnapshot> TryReadCredentialsAsync(string credPath, CancellationToken ct)
    {
        int[] retryDelaysMs = [150, 300];
        Exception? lastError = null;

        for (int attempt = 0; attempt <= retryDelaysMs.Length; attempt++)
        {
            try
            {
                await using var fs = new FileStream(
                    credPath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete,
                    4096,
                    useAsync: true);
                using var reader = new StreamReader(fs, Encoding.UTF8);
                var raw = await reader.ReadToEndAsync(ct);

                using var doc = JsonDocument.Parse(raw);
                if (!doc.RootElement.TryGetProperty("claudeAiOauth", out var oauth) ||
                    oauth.ValueKind != JsonValueKind.Object)
                {
                    return new CredentialsSnapshot(null, null, null, null, null, HasOAuthSection: false);
                }

                var accessToken = ReadString(oauth, "accessToken");
                var refreshToken = ReadString(oauth, "refreshToken");
                var subType = ReadString(oauth, "subscriptionType");
                var expiresAt = ReadUnixMillis(oauth, "expiresAt");
                var refreshExpiresAt = ReadUnixMillis(oauth, "refreshTokenExpiresAt");

                return new CredentialsSnapshot(
                    accessToken,
                    refreshToken,
                    expiresAt,
                    refreshExpiresAt,
                    FormatPlanLabel(subType),
                    HasOAuthSection: true);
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

        throw lastError ?? new IOException("Failed to read Claude credentials.");
    }

    private static QuotaWindow? ParseWindow(JsonElement root, string propName, string label, TimeSpan duration)
    {
        if (!root.TryGetProperty(propName, out var el) || el.ValueKind != JsonValueKind.Object)
            return null;

        var util = ReadDouble(el, "utilization");
        if (!util.HasValue) return null;

        var precise = ReadDouble(el, "utilization_precise");
        var resetsAt = ReadDateTimeOffset(el, "resets_at");

        return new QuotaWindow
        {
            Label = label,
            WindowDuration = duration,
            UtilizationPercent = util.Value,
            PrecisePercent = precise,
            ResetsAt = resetsAt
        };
    }

    private static List<BreakdownItem> ParseBreakdown(JsonElement root)
    {
        var list = new List<BreakdownItem>();
        if (!root.TryGetProperty("seven_day_breakdown", out var bd) || bd.ValueKind != JsonValueKind.Object)
            return list;

        if (!bd.TryGetProperty("rows", out var rows) || rows.ValueKind != JsonValueKind.Array)
            return list;

        foreach (var row in rows.EnumerateArray())
        {
            var key = row.TryGetProperty("key", out var k) ? k.GetString() ?? "" : "";
            var name = row.TryGetProperty("display_name", out var n) ? n.GetString() ?? key : key;
            var pctLimit = (int)Math.Round(ReadDouble(row, "percent_of_limit") ?? 0);
            var share = (int)Math.Round(ReadDouble(row, "percent") ?? 0);

            if (pctLimit <= 0 && share <= 0) continue;

            list.Add(new BreakdownItem
            {
                Key = key,
                DisplayName = LocalizeBreakdownName(key, name),
                PercentOfLimit = pctLimit,
                SharePercent = share
            });
        }

        list.Sort((a, b) => b.PercentOfLimit.CompareTo(a.PercentOfLimit));
        return list;
    }

    private static string LocalizeBreakdownName(string key, string fallback) => key switch
    {
        "claude_code" => "Code",
        "chat" => "Chat",
        "claude_duet" => "Duet",
        "cowork" => "Cowork",
        "other" => "その他",
        _ => fallback
    };

    private static string? FormatPlanLabel(string? subType)
    {
        if (string.IsNullOrWhiteSpace(subType)) return null;
        return subType.ToLowerInvariant() switch
        {
            "pro" => "Pro",
            "max" => "Max",
            "team" => "Team",
            "enterprise" => "Enterprise",
            _ => char.ToUpperInvariant(subType[0]) + subType[1..]
        };
    }

    private static string? ReadString(JsonElement el, string name)
    {
        return el.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;
    }

    private static double? ReadDouble(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var prop)) return null;
        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDouble(out var d)) return d;
        return null;
    }

    private static DateTimeOffset? ReadUnixMillis(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.Number) return null;
        if (!prop.TryGetInt64(out var ms) || ms <= 0) return null;
        try
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(ms);
        }
        catch
        {
            return null;
        }
    }

    private static DateTimeOffset? ReadDateTimeOffset(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.String) return null;
        var s = prop.GetString();
        if (DateTimeOffset.TryParse(s, out var dto)) return dto;
        return null;
    }

    public void Dispose()
    {
        _httpClient.Dispose();
    }
}
