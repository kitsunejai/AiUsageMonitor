using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AiUsageMonitor.Models;

namespace AiUsageMonitor.Services;

public sealed record AntigravitySplitResult(
    ProviderUsage GeminiUsage,
    ProviderUsage ClaudeGptUsage);

public sealed class AntigravityUsageService
{
    public const string InstallCommand = "irm https://antigravity.google/cli/install.ps1 | iex";
    public const string DocsUrl = "https://antigravity.google/docs/getting-started";

    private AntigravitySplitResult? _lastGoodResult;

    public async Task<AntigravitySplitResult> FetchAllGroupsAsync(CancellationToken ct)
    {
        var cliPath = FindAgyCliPath();
        if (cliPath == null)
        {
            _lastGoodResult = null;
            return CreateUnavailableSplit(
                ProviderAvailability.NotInstalled,
                ProviderStatusReason.None,
                detailHint: null,
                includeInstallAction: true);
        }

        try
        {
            var (exitCode, stdout, stderr, timedOut) = await RunAgyCommandAsync(cliPath, "usage --json", ct);
            var combined = $"{stdout}\n{stderr}";

            if (IsAuthRequired(combined))
            {
                _lastGoodResult = null;
                return CreateUnavailableSplit(
                    ProviderAvailability.NotAuthenticated,
                    ProviderStatusReason.None,
                    detailHint: null,
                    includeInstallAction: false);
            }

            if (IsApiKeyUnsupported(combined))
            {
                return CreateUnavailableSplit(
                    ProviderAvailability.Error,
                    ProviderStatusReason.ApiKeyUnsupported,
                    detailHint: null,
                    includeInstallAction: false);
            }

            if (!string.IsNullOrWhiteSpace(stdout))
            {
                var groups = ParseGroupsFromOutput(stdout);
                if (groups.Count > 0)
                {
                    var split = BuildSplitResult(groups);
                    _lastGoodResult = split;
                    return split;
                }
            }

            bool fallbackTimedOut = false;
            if (!timedOut && (exitCode != 0 || string.IsNullOrWhiteSpace(stdout)))
            {
                var (_, textOut, textErr, textTimedOut) = await RunAgyCommandAsync(cliPath, "usage", ct);
                fallbackTimedOut = textTimedOut;
                var textCombined = $"{textOut}\n{textErr}";
                if (IsAuthRequired(textCombined))
                {
                    _lastGoodResult = null;
                    return CreateUnavailableSplit(
                        ProviderAvailability.NotAuthenticated,
                        ProviderStatusReason.None,
                        detailHint: null,
                        includeInstallAction: false);
                }

                var fallbackGroups = ParseGroupsFromPlainText(textOut);
                if (fallbackGroups.Count > 0)
                {
                    var split = BuildSplitResult(fallbackGroups);
                    _lastGoodResult = split;
                    return split;
                }
            }

            if (_lastGoodResult != null)
            {
                return BuildCachedSplit(_lastGoodResult);
            }

            if (timedOut || fallbackTimedOut)
            {
                return CreateUnavailableSplit(
                    ProviderAvailability.Error,
                    ProviderStatusReason.Timeout,
                    detailHint: null,
                    includeInstallAction: false);
            }

            return CreateUnavailableSplit(
                ProviderAvailability.Error,
                ProviderStatusReason.None,
                detailHint: string.IsNullOrWhiteSpace(stderr) ? null : stderr.Trim().Split('\n')[0],
                includeInstallAction: false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (_lastGoodResult != null)
                return BuildCachedSplit(_lastGoodResult);

            return CreateUnavailableSplit(
                ProviderAvailability.Error,
                ProviderStatusReason.None,
                detailHint: ex.Message,
                includeInstallAction: false);
        }
    }

    // Mark cached values so the UI doesn't present them as current. Groups without data are kept as they are.
    private static AntigravitySplitResult BuildCachedSplit(AntigravitySplitResult last)
    {
        static ProviderUsage Mark(ProviderUsage u) => u.HasData ? u.AsCached(ProviderUsage.CacheFetchFailed) : u;
        return new AntigravitySplitResult(Mark(last.GeminiUsage), Mark(last.ClaudeGptUsage));
    }

    private static AntigravitySplitResult BuildSplitResult(List<ModelGroupQuota> groups)
    {
        var now = DateTimeOffset.UtcNow;

        var geminiGroup = groups.FirstOrDefault(g =>
            g.GroupName.Contains("Gemini", StringComparison.OrdinalIgnoreCase));

        var claudeGptGroup = groups.FirstOrDefault(g =>
            g.GroupName.Contains("Claude", StringComparison.OrdinalIgnoreCase) ||
            g.GroupName.Contains("GPT", StringComparison.OrdinalIgnoreCase) ||
            g.GroupName.Contains("3p", StringComparison.OrdinalIgnoreCase));

        // If only one unnamed group existed, assign it to Gemini
        if (geminiGroup == null && claudeGptGroup == null && groups.Count > 0)
        {
            geminiGroup = groups[0];
        }

        var geminiUsage = geminiGroup != null
            ? new ProviderUsage
            {
                Kind = ProviderKind.AntigravityGemini,
                DisplayName = "Antigravity",
                PlanLabel = "Gemini 群",
                Availability = ProviderAvailability.Available,
                FiveHour = geminiGroup.FiveHour,
                SevenDay = geminiGroup.SevenDay,
                LastUpdated = now
            }
            : new ProviderUsage
            {
                Kind = ProviderKind.AntigravityGemini,
                DisplayName = "Antigravity",
                PlanLabel = "Gemini 群",
                Availability = ProviderAvailability.Error,
                StatusReason = ProviderStatusReason.ModelGroupMissing
            };

        var claudeGptUsage = claudeGptGroup != null
            ? new ProviderUsage
            {
                Kind = ProviderKind.AntigravityClaudeGpt,
                DisplayName = "Antigravity",
                PlanLabel = "Claude / GPT 群",
                Availability = ProviderAvailability.Available,
                FiveHour = claudeGptGroup.FiveHour,
                SevenDay = claudeGptGroup.SevenDay,
                LastUpdated = now
            }
            : new ProviderUsage
            {
                Kind = ProviderKind.AntigravityClaudeGpt,
                DisplayName = "Antigravity",
                PlanLabel = "Claude / GPT 群",
                Availability = ProviderAvailability.Error,
                StatusReason = ProviderStatusReason.ModelGroupMissing
            };

        return new AntigravitySplitResult(geminiUsage, claudeGptUsage);
    }

    private static AntigravitySplitResult CreateUnavailableSplit(
        ProviderAvailability availability,
        ProviderStatusReason statusReason,
        string? detailHint,
        bool includeInstallAction)
    {
        var installCmd = includeInstallAction ? InstallCommand : null;
        var docs = includeInstallAction ? DocsUrl : null;

        return new AntigravitySplitResult(
            new ProviderUsage
            {
                Kind = ProviderKind.AntigravityGemini,
                DisplayName = "Antigravity",
                PlanLabel = "Gemini 群",
                Availability = availability,
                StatusReason = statusReason,
                DetailHint = detailHint,
                InstallCommand = installCmd,
                DocsUrl = docs
            },
            new ProviderUsage
            {
                Kind = ProviderKind.AntigravityClaudeGpt,
                DisplayName = "Antigravity",
                PlanLabel = "Claude / GPT 群",
                Availability = availability,
                StatusReason = statusReason,
                DetailHint = detailHint,
                InstallCommand = installCmd,
                DocsUrl = docs
            });
    }

    public static string? FindAgyCliPath()
    {
        var candidates = new List<string>();
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        candidates.Add(Path.Combine(localAppData, "agy", "bin", "agy.exe"));
        candidates.Add(Path.Combine(localAppData, "Programs", "agy", "agy.exe"));
        candidates.Add(Path.Combine(userProfile, ".local", "bin", "agy.exe"));
        candidates.Add(Path.Combine(appData, "npm", "agy.cmd"));

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = dir.Trim().Trim('"');
            if (string.IsNullOrEmpty(trimmed)) continue;
            candidates.Add(Path.Combine(trimmed, "agy.exe"));
            candidates.Add(Path.Combine(trimmed, "agy.cmd"));
        }

        return candidates.FirstOrDefault(File.Exists);
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr, bool TimedOut)> RunAgyCommandAsync(
        string cliPath,
        string arguments,
        CancellationToken ct)
    {
        var isCmd = cliPath.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase);
        var psi = new ProcessStartInfo
        {
            FileName = isCmd ? Path.Combine(Environment.SystemDirectory, "cmd.exe") : cliPath,
            Arguments = isCmd ? $"/c \"\"{cliPath}\" {arguments}\"" : arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        // Suppress agy's 15-minute detached auto-updater child process, which otherwise flashes a console window.
        psi.Environment["AGY_CLI_DISABLE_AUTO_UPDATE"] = "true";

        using var proc = new Process { StartInfo = psi };
        proc.Start();
        try { proc.StandardInput.Close(); } catch { }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(25));

        var stdoutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
        var stderrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);

        try
        {
            await proc.WaitForExitAsync(timeoutCts.Token);
            var stdout = await stdoutTask;
            var stderr = await stderrTask;
            return (proc.ExitCode, stdout, stderr, TimedOut: false);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            try { await Task.WhenAll(stdoutTask, stderrTask).WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
            if (ct.IsCancellationRequested) throw;
            return (-1, string.Empty, string.Empty, TimedOut: true);
        }
    }

    private static bool IsAuthRequired(string text)
    {
        var lower = text.ToLowerInvariant();
        return lower.Contains("not logged in") ||
               lower.Contains("not authenticated") ||
               lower.Contains("please sign in") ||
               lower.Contains("agy login") ||
               lower.Contains("unauthenticated");
    }

    private static bool IsApiKeyUnsupported(string text)
    {
        var lower = text.ToLowerInvariant();
        return lower.Contains("api key") && (lower.Contains("not supported") || lower.Contains("unavailable"));
    }

    private static List<ModelGroupQuota> ParseGroupsFromOutput(string stdout)
    {
        var trimmed = stdout.Trim();
        var jsonStart = trimmed.IndexOf('{');
        var arrayStart = trimmed.IndexOf('[');
        int start = (jsonStart >= 0 && arrayStart >= 0) ? Math.Min(jsonStart, arrayStart) : Math.Max(jsonStart, arrayStart);

        if (start >= 0)
        {
            var jsonText = trimmed[start..];
            try
            {
                using var doc = JsonDocument.Parse(jsonText);
                var fromJson = ParseJsonRoot(doc.RootElement);
                if (fromJson.Count > 0) return fromJson;

                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty("response", out var respEl) &&
                    respEl.ValueKind == JsonValueKind.String)
                {
                    var fromResp = ParseGroupsFromPlainText(respEl.GetString() ?? string.Empty);
                    if (fromResp.Count > 0) return fromResp;
                }
            }
            catch
            {
                // Fall through to plain text parser
            }
        }

        return ParseGroupsFromPlainText(trimmed);
    }

    private static List<ModelGroupQuota> ParseJsonRoot(JsonElement root)
    {
        var target = root;
        if (target.ValueKind == JsonValueKind.Object)
        {
            if (target.TryGetProperty("command", out var cmd) && cmd.ValueKind == JsonValueKind.Object &&
                cmd.TryGetProperty("data", out var cmdData))
            {
                target = cmdData;
            }
            else if (target.TryGetProperty("data", out var data))
            {
                target = data;
            }
        }

        var groups = new List<ModelGroupQuota>();

        if (target.ValueKind == JsonValueKind.Object)
        {
            foreach (var arrKey in new[] { "groups", "model_groups", "quota_groups", "modelGroups" })
            {
                if (target.TryGetProperty(arrKey, out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var g in arr.EnumerateArray())
                    {
                        var parsedGroup = ParseModelGroup(g);
                        if (parsedGroup != null) groups.Add(parsedGroup);
                    }
                }
            }

            if (groups.Count == 0)
            {
                foreach (var arrKey in new[] { "buckets", "limits", "quotas" })
                {
                    if (target.TryGetProperty(arrKey, out var arr) && arr.ValueKind == JsonValueKind.Array)
                    {
                        var (five, seven) = ParseBucketArray(arr);
                        if (five != null || seven != null)
                        {
                            groups.Add(new ModelGroupQuota
                            {
                                GroupName = "Gemini Models",
                                FiveHour = five,
                                SevenDay = seven
                            });
                        }
                    }
                }
            }
        }
        else if (target.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in target.EnumerateArray())
            {
                var parsedGroup = ParseModelGroup(item);
                if (parsedGroup != null) groups.Add(parsedGroup);
            }
        }

        return groups;
    }

    private static ModelGroupQuota? ParseModelGroup(JsonElement el)
    {
        if (el.ValueKind != JsonValueKind.Object) return null;

        var name = ReadString(el, "group_name")
                ?? ReadString(el, "model_group")
                ?? ReadString(el, "display_name")
                ?? ReadString(el, "name")
                ?? "Gemini Models";

        QuotaWindow? five = null;
        QuotaWindow? seven = null;

        foreach (var arrKey in new[] { "buckets", "limits", "windows", "quotas" })
        {
            if (el.TryGetProperty(arrKey, out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                (five, seven) = ParseBucketArray(arr);
                break;
            }
        }

        if (five == null && seven == null) return null;

        return new ModelGroupQuota
        {
            GroupName = name,
            FiveHour = five,
            SevenDay = seven
        };
    }

    private static (QuotaWindow? FiveHour, QuotaWindow? SevenDay) ParseBucketArray(JsonElement arr)
    {
        QuotaWindow? five = null;
        QuotaWindow? seven = null;

        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;

            var windowType = (ReadString(item, "window")
                           ?? ReadString(item, "period")
                           ?? ReadString(item, "kind")
                           ?? ReadString(item, "type")
                           ?? ReadString(item, "name")
                           ?? string.Empty).ToLowerInvariant();

            var usedPct = ExtractUsedPercent(item);
            if (!usedPct.HasValue) continue;

            var resetsAt = ExtractResetTime(item);

            if (windowType.Contains("5h") || windowType.Contains("five") || windowType.Contains("hour") || windowType.Contains("session"))
            {
                five ??= new QuotaWindow
                {
                    Label = "5時間枠",
                    WindowDuration = TimeSpan.FromHours(5),
                    UtilizationPercent = usedPct.Value,
                    PrecisePercent = usedPct.Value,
                    ResetsAt = resetsAt
                };
            }
            else if (windowType.Contains("week") || windowType.Contains("7d") || windowType.Contains("seven"))
            {
                seven ??= new QuotaWindow
                {
                    Label = "7日間（週次）",
                    WindowDuration = TimeSpan.FromDays(7),
                    UtilizationPercent = usedPct.Value,
                    PrecisePercent = usedPct.Value,
                    ResetsAt = resetsAt
                };
            }
        }

        return (five, seven);
    }

    private static double? ExtractUsedPercent(JsonElement el)
    {
        foreach (var key in new[] { "utilization", "used_percent", "usedPercent", "percent_used", "percent" })
        {
            var v = ReadDouble(el, key);
            if (v.HasValue) return Math.Clamp(v.Value, 0, 100);
        }

        foreach (var key in new[] { "used_fraction", "usedFraction" })
        {
            var v = ReadDouble(el, key);
            if (v.HasValue) return Math.Clamp(v.Value <= 1.0 ? v.Value * 100.0 : v.Value, 0, 100);
        }

        foreach (var key in new[] { "remaining_fraction", "remainingFraction" })
        {
            var v = ReadDouble(el, key);
            if (v.HasValue)
            {
                var remPct = v.Value <= 1.0 ? v.Value * 100.0 : v.Value;
                return Math.Clamp(100.0 - remPct, 0, 100);
            }
        }

        foreach (var key in new[] { "remaining_percent", "remainingPercent", "percent_remaining" })
        {
            var v = ReadDouble(el, key);
            if (v.HasValue) return Math.Clamp(100.0 - v.Value, 0, 100);
        }

        return null;
    }

    private static DateTimeOffset? ExtractResetTime(JsonElement el)
    {
        foreach (var key in new[] { "reset_time", "resetTime", "resets_at", "resetsAt" })
        {
            var s = ReadString(el, key);
            if (string.IsNullOrWhiteSpace(s)) continue;
            if (DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto))
                return dto;

            var parsedSpan = TryParseRelativeDuration(s);
            if (parsedSpan.HasValue) return DateTimeOffset.UtcNow + parsedSpan.Value;
        }

        return null;
    }

    private static List<ModelGroupQuota> ParseGroupsFromPlainText(string text)
    {
        var result = new List<ModelGroupQuota>();
        if (string.IsNullOrWhiteSpace(text)) return result;

        var clean = Regex.Replace(text, @"\x1B\[[0-9;]*[mK]", string.Empty);
        var byGroup = new Dictionary<string, (QuotaWindow? Five, QuotaWindow? Seven)>(StringComparer.OrdinalIgnoreCase);

        foreach (var line in clean.Split('\n'))
        {
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed)) continue;

            var lower = trimmed.ToLowerInvariant();
            var pctMatch = Regex.Match(trimmed, @"(\d{1,3}(?:\.\d+)?)\s*%");
            if (!pctMatch.Success) continue;

            if (!double.TryParse(pctMatch.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var val))
                continue;

            var groupKey = lower.Contains("claude") || lower.Contains("gpt")
                ? "Claude and GPT models"
                : "Gemini Models";

            var isRemaining = lower.Contains("remain") || lower.Contains("left") || lower.Contains("残り");
            var used = isRemaining ? Math.Clamp(100.0 - val, 0, 100) : Math.Clamp(val, 0, 100);

            DateTimeOffset? resetsAt = null;
            var isoMatch = Regex.Match(trimmed, @"\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}[^\s]*");
            if (isoMatch.Success && DateTimeOffset.TryParse(isoMatch.Value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto))
            {
                resetsAt = dto;
            }
            else
            {
                var span = TryParseRelativeDuration(trimmed);
                if (span.HasValue) resetsAt = DateTimeOffset.UtcNow + span.Value;
            }

            byGroup.TryGetValue(groupKey, out var entry);
            if (lower.Contains("5h") || lower.Contains("five hour") || lower.Contains("5 hour") || lower.Contains("5時間"))
            {
                entry.Five ??= new QuotaWindow
                {
                    Label = "5時間枠",
                    WindowDuration = TimeSpan.FromHours(5),
                    UtilizationPercent = used,
                    PrecisePercent = used,
                    ResetsAt = resetsAt
                };
            }
            else if (lower.Contains("week") || lower.Contains("7d") || lower.Contains("7 day") || lower.Contains("週間") || lower.Contains("7日"))
            {
                entry.Seven ??= new QuotaWindow
                {
                    Label = "7日間（週次）",
                    WindowDuration = TimeSpan.FromDays(7),
                    UtilizationPercent = used,
                    PrecisePercent = used,
                    ResetsAt = resetsAt
                };
            }

            byGroup[groupKey] = entry;
        }

        foreach (var kv in byGroup)
        {
            if (kv.Value.Five != null || kv.Value.Seven != null)
            {
                result.Add(new ModelGroupQuota
                {
                    GroupName = kv.Key,
                    FiveHour = kv.Value.Five,
                    SevenDay = kv.Value.Seven
                });
            }
        }

        return result;
    }

    private static TimeSpan? TryParseRelativeDuration(string text)
    {
        var dMatch = Regex.Match(text, @"(\d+)\s*d(?:ays?)?\b", RegexOptions.IgnoreCase);
        var hMatch = Regex.Match(text, @"(\d+)\s*h(?:ours?|rs?)?\b", RegexOptions.IgnoreCase);
        var mMatch = Regex.Match(text, @"(\d+)\s*m(?:ins?|inutes?)?\b", RegexOptions.IgnoreCase);

        if (!dMatch.Success && !hMatch.Success && !mMatch.Success) return null;

        var days = dMatch.Success ? int.Parse(dMatch.Groups[1].Value) : 0;
        var hours = hMatch.Success ? int.Parse(hMatch.Groups[1].Value) : 0;
        var mins = mMatch.Success ? int.Parse(mMatch.Groups[1].Value) : 0;
        return new TimeSpan(days, hours, mins, 0);
    }

    private static string? ReadString(JsonElement el, string name) =>
        el.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    private static double? ReadDouble(JsonElement el, string name) =>
        el.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetDouble(out var d) ? d : null;
}
