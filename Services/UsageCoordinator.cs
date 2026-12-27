using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using AiUsageMonitor.Models;

namespace AiUsageMonitor.Services;

public sealed class UsageCoordinator : IDisposable
{
    private readonly SettingsService _settingsService;
    private readonly ClaudeUsageService _claudeService;
    private readonly AntigravityUsageService _antigravityService;
    private readonly CodexUsageService _codexService;
    private readonly DispatcherTimer _pollTimer;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    private readonly CancellationTokenSource _cts = new();
    private FileSystemWatcher? _claudeCredWatcher;
    private System.Threading.Timer? _claudeCredDebounceTimer;
    private bool _disposed;

    public ProviderUsage ClaudeUsage { get; private set; } = new()
    {
        Kind = ProviderKind.Claude,
        DisplayName = "Claude Code",
        Availability = ProviderAvailability.Loading
    };

    public ProviderUsage AntigravityGeminiUsage { get; private set; } = new()
    {
        Kind = ProviderKind.AntigravityGemini,
        DisplayName = "Antigravity",
        PlanLabel = "Gemini 群",
        Availability = ProviderAvailability.Loading
    };

    public ProviderUsage AntigravityClaudeGptUsage { get; private set; } = new()
    {
        Kind = ProviderKind.AntigravityClaudeGpt,
        DisplayName = "Antigravity",
        PlanLabel = "Claude / GPT 群",
        Availability = ProviderAvailability.Loading
    };

    public ProviderUsage CodexUsage { get; private set; } = new()
    {
        Kind = ProviderKind.Codex,
        DisplayName = "Codex",
        Availability = ProviderAvailability.Loading
    };

    private long _lastUpdatedUnixMs;

    public DateTimeOffset? LastUpdated
    {
        get
        {
            var ms = Interlocked.Read(ref _lastUpdatedUnixMs);
            return ms > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : null;
        }
    }
    public bool IsRefreshing { get; private set; }

    public event Action? StateChanged;

    public UsageCoordinator(SettingsService settingsService)
    {
        _settingsService = settingsService;
        _claudeService = new ClaudeUsageService();
        _antigravityService = new AntigravityUsageService();
        _codexService = new CodexUsageService();

        _pollTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(Math.Clamp(_settingsService.Current.RefreshIntervalSeconds, AppSettings.MinRefreshSeconds, AppSettings.MaxRefreshSeconds))
        };
        _pollTimer.Tick += async (_, _) => await RefreshAsync(force: false);

        _settingsService.SettingsChanged += OnSettingsChanged;
    }

    public void Start()
    {
        StartClaudeCredentialsWatcher();
        _pollTimer.Start();
        _ = RefreshAsync(force: true);
    }

    private void OnSettingsChanged(AppSettings settings)
    {
        _pollTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(settings.RefreshIntervalSeconds, AppSettings.MinRefreshSeconds, AppSettings.MaxRefreshSeconds));
        if (settings.ShowClaude)
        {
            StartClaudeCredentialsWatcher();
        }
        StateChanged?.Invoke();

        // If a newly enabled provider has never been fetched yet, fetch right away
        var needsFetch =
            (settings.ShowClaude && ClaudeUsage.Availability == ProviderAvailability.Loading) ||
            ((settings.ShowAntigravityGemini || settings.ShowAntigravityClaudeGpt) &&
             AntigravityGeminiUsage.Availability == ProviderAvailability.Loading) ||
            (settings.ShowCodex && CodexUsage.Availability == ProviderAvailability.Loading);

        if (needsFetch)
        {
            _ = RefreshAsync(force: false);
        }
    }

    public async Task RefreshAsync(bool force)
    {
        if (!await _refreshLock.WaitAsync(0))
            return;

        try
        {
            IsRefreshing = true;
            StateChanged?.Invoke();

            var ct = _cts.Token;
            var s = _settingsService.Current;
            var tasks = new List<Task>();

            // If Claude Code was installed after this app started, ~/.claude didn't exist yet;
            // retry the watcher setup (no-op once it is running).
            StartClaudeCredentialsWatcher();

            if (s.ShowClaude)
            {
                tasks.Add(Task.Run(async () =>
                {
                    var res = await _claudeService.FetchAsync(force, ct);
                    ClaudeUsage = res;
                    MarkUpdatedIfFresh(res);
                    StateChanged?.Invoke();
                }, ct));
            }

            if (s.ShowAntigravityGemini || s.ShowAntigravityClaudeGpt)
            {
                tasks.Add(Task.Run(async () =>
                {
                    var split = await _antigravityService.FetchAllGroupsAsync(ct);
                    AntigravityGeminiUsage = split.GeminiUsage;
                    AntigravityClaudeGptUsage = split.ClaudeGptUsage;
                    MarkUpdatedIfFresh(split.GeminiUsage, split.ClaudeGptUsage);
                    StateChanged?.Invoke();
                }, ct));
            }

            if (s.ShowCodex)
            {
                tasks.Add(Task.Run(async () =>
                {
                    var res = await _codexService.FetchAsync(force, ct);
                    CodexUsage = res;
                    MarkUpdatedIfFresh(res);
                    StateChanged?.Invoke();
                }, ct));
            }

            if (tasks.Count > 0)
            {
                await Task.WhenAll(tasks);
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"UsageCoordinator error: {ex}");
        }
        finally
        {
            IsRefreshing = false;
            ReleaseRefreshLock();
            if (!_disposed) StateChanged?.Invoke();
        }
    }

    private void StartClaudeCredentialsWatcher()
    {
        if (_disposed || _claudeCredWatcher != null || !_settingsService.Current.ShowClaude)
            return;

        try
        {
            var credDir = Path.GetDirectoryName(ClaudeUsageService.GetCredentialsPath());
            if (string.IsNullOrWhiteSpace(credDir) || !Directory.Exists(credDir))
                return;

            _claudeCredDebounceTimer ??= new System.Threading.Timer(
                _ => _ = RefreshClaudeOnlyAsync(),
                null,
                Timeout.Infinite,
                Timeout.Infinite);

            var watcher = new FileSystemWatcher(credDir, ".credentials.json")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.CreationTime | NotifyFilters.FileName | NotifyFilters.Size
            };

            watcher.Changed += (_, _) => ScheduleClaudeCredentialRefresh();
            watcher.Created += (_, _) => ScheduleClaudeCredentialRefresh();
            watcher.Renamed += (_, e) =>
            {
                if (string.Equals(e.Name, ".credentials.json", StringComparison.OrdinalIgnoreCase))
                {
                    ScheduleClaudeCredentialRefresh();
                }
            };
            watcher.Error += (_, _) =>
            {
                // Ignore transient watcher buffer overflows; periodic polling still runs
            };

            watcher.EnableRaisingEvents = true;
            _claudeCredWatcher = watcher;
        }
        catch
        {
            // Ignore filesystem watcher setup issues
        }
    }

    private void ScheduleClaudeCredentialRefresh()
    {
        if (_disposed || !_settingsService.Current.ShowClaude)
            return;

        try
        {
            _claudeCredDebounceTimer?.Change(1500, Timeout.Infinite);
        }
        catch (ObjectDisposedException)
        {
            // Shutting down
        }
    }

    private async Task RefreshClaudeOnlyAsync()
    {
        if (_disposed || !_settingsService.Current.ShowClaude)
            return;

        var lockAcquired = false;
        try
        {
            var ct = _cts.Token;
            lockAcquired = await _refreshLock.WaitAsync(TimeSpan.FromSeconds(5), ct);
            if (!lockAcquired) return;

            var res = await _claudeService.FetchAsync(force: true, ct);
            ClaudeUsage = res;
            MarkUpdatedIfFresh(res);
            StateChanged?.Invoke();
        }
        catch (OperationCanceledException)
        {
            // Shutting down
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Claude credentials watcher refresh error: {ex}");
        }
        finally
        {
            if (lockAcquired)
            {
                ReleaseRefreshLock();
            }
        }
    }

    // "Last updated" only advances on a real fetch, not when cached or error results are shown.
    private void MarkUpdatedIfFresh(params ProviderUsage[] results)
    {
        foreach (var r in results)
        {
            if (r.HasData && !r.IsStale)
            {
                Interlocked.Exchange(ref _lastUpdatedUnixMs, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                return;
            }
        }
    }

    // The lock may already be disposed when the app exits during a refresh.
    private void ReleaseRefreshLock()
    {
        try { _refreshLock.Release(); } catch (ObjectDisposedException) { }
    }

    public void Dispose()
    {
        _disposed = true;
        try { _claudeCredDebounceTimer?.Dispose(); } catch { }
        try { _claudeCredWatcher?.Dispose(); } catch { }
        _pollTimer.Stop();
        _settingsService.SettingsChanged -= OnSettingsChanged;
        _cts.Cancel();
        _cts.Dispose();
        _claudeService.Dispose();
        _codexService.Dispose();
        _refreshLock.Dispose();
    }
}
