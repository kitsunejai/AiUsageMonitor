using System;
using System.Threading;
using System.Windows;
using AiUsageMonitor.Services;
using AiUsageMonitor.Views;

namespace AiUsageMonitor;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private SettingsService? _settingsService;
    private UsageCoordinator? _coordinator;
    private UpdateService? _updateService;
    private TrayIconService? _trayIconService;
    private TaskbarWidgetWindow? _taskbarWidget;
    private UsagePopupWindow? _popupWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, @"Local\AiUsageMonitor_SingleInstance_v1", out var createdNew);
        if (!createdNew)
        {
            Shutdown();
            return;
        }

        _settingsService = new SettingsService();
        _coordinator = new UsageCoordinator(_settingsService);
        _updateService = new UpdateService(_settingsService);
        _trayIconService = new TrayIconService();

        _taskbarWidget = new TaskbarWidgetWindow(_settingsService, _coordinator);
        _popupWindow = new UsagePopupWindow(_settingsService, _coordinator, _updateService);

        // Wire taskbar widget events
        _taskbarWidget.WidgetClicked += () => TogglePopup(openSettings: false);
        _taskbarWidget.SettingsRequested += () => ShowPopup(openSettings: true);
        _taskbarWidget.RefreshRequested += async () => await _coordinator.RefreshAsync(force: true);
        _taskbarWidget.ExitRequested += ShutdownApp;

        // Wire popup events
        _popupWindow.ExitRequested += ShutdownApp;

        // Wire tray icon events
        _trayIconService.TogglePopupRequested += () => Dispatcher.Invoke(() => TogglePopup(openSettings: false));
        _trayIconService.OpenSettingsRequested += () => Dispatcher.Invoke(() => ShowPopup(openSettings: true));
        _trayIconService.RefreshRequested += () => Dispatcher.Invoke(async () => await _coordinator.RefreshAsync(force: true));
        _trayIconService.CheckUpdatesRequested += () => Dispatcher.Invoke(async () =>
        {
            ShowPopup(openSettings: true);
            await _updateService.CheckForUpdatesAsync(manual: true);
        });
        _trayIconService.ToggleWidgetRequested += () => Dispatcher.Invoke(() =>
        {
            _settingsService.Current.ShowTaskbarWidget = !_settingsService.Current.ShowTaskbarWidget;
            _settingsService.Save();
        });
        _trayIconService.ExitRequested += () => Dispatcher.Invoke(ShutdownApp);

        // Update tray tooltip & localized menu whenever usage/settings change
        _coordinator.StateChanged += () => Dispatcher.BeginInvoke(UpdateTrayTooltip);
        _settingsService.SettingsChanged += _ => Dispatcher.BeginInvoke(() =>
        {
            _trayIconService.ApplyLocalization();
            UpdateTrayTooltip();
        });

        // Support optional launch flags for preview/testing (--lang en/ja, --mode used/remaining, --show-popup, --show-settings)
        bool showPopupOnLaunch = false;
        bool openSettingsOnLaunch = false;
        for (int i = 0; i < e.Args.Length; i++)
        {
            if (e.Args[i].Equals("--lang", StringComparison.OrdinalIgnoreCase) && i + 1 < e.Args.Length)
            {
                Loc.LanguageSetting = e.Args[i + 1];
                _trayIconService.ApplyLocalization();
            }
            else if (e.Args[i].Equals("--mode", StringComparison.OrdinalIgnoreCase) && i + 1 < e.Args.Length)
            {
                var m = e.Args[i + 1].ToLowerInvariant();
                if (m is "used" or "remaining") _settingsService.Current.UsageDisplayMode = m;
            }
            else if (e.Args[i].Equals("--show-popup", StringComparison.OrdinalIgnoreCase))
            {
                showPopupOnLaunch = true;
            }
            else if (e.Args[i].Equals("--show-settings", StringComparison.OrdinalIgnoreCase))
            {
                showPopupOnLaunch = true;
                openSettingsOnLaunch = true;
            }
        }

        if (_settingsService.Current.ShowTaskbarWidget)
        {
            _taskbarWidget.Show();
        }

        _coordinator.Start();
        _updateService.Start();

        if (showPopupOnLaunch)
        {
            Dispatcher.BeginInvoke(new Action(() => ShowPopup(openSettings: openSettingsOnLaunch)),
                System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
    }

    private void TogglePopup(bool openSettings)
    {
        if (_popupWindow == null) return;

        if (_popupWindow.IsVisible || _popupWindow.WasJustDeactivated)
        {
            _popupWindow.Hide();
            return;
        }

        ShowPopup(openSettings);
    }

    private void ShowPopup(bool openSettings)
    {
        if (_popupWindow == null) return;

        Rect? anchor = (_taskbarWidget != null && _taskbarWidget.IsVisible)
            ? _taskbarWidget.GetScreenAnchorRectDip()
            : null;

        _popupWindow.ShowAnchoredAbove(anchor, openSettings);
    }

    private void UpdateTrayTooltip()
    {
        if (_trayIconService == null || _coordinator == null || _settingsService == null) return;

        var s = _settingsService.Current;
        var rem = s.ShowRemaining;
        var parts = new System.Collections.Generic.List<string>();

        var now = DateTimeOffset.UtcNow;
        string Fmt(Models.ProviderUsage u, Models.QuotaWindow? w)
        {
            if (u.CurrentWindow(w, now) is not { } current) return "--";
            var used = current.DisplayPercent;
            return (rem ? Math.Clamp(100 - used, 0, 100) : used).ToString();
        }

        if (s.ShowClaude)
        {
            var c = _coordinator.ClaudeUsage;
            parts.Add(c.HasData ? $"CL {Fmt(c, c.FiveHour)}/{Fmt(c, c.SevenDay)}%" : "CL --");
        }
        if (s.ShowAntigravityGemini)
        {
            var g = _coordinator.AntigravityGeminiUsage;
            parts.Add(g.HasData ? $"GM {Fmt(g, g.FiveHour)}/{Fmt(g, g.SevenDay)}%" : "GM --");
        }
        if (s.ShowAntigravityClaudeGpt)
        {
            var cg = _coordinator.AntigravityClaudeGptUsage;
            parts.Add(cg.HasData ? $"AG {Fmt(cg, cg.FiveHour)}/{Fmt(cg, cg.SevenDay)}%" : "AG --");
        }
        if (s.ShowCodex)
        {
            var cx = _coordinator.CodexUsage;
            parts.Add(cx.HasData ? $"CX {Fmt(cx, cx.FiveHour)}/{Fmt(cx, cx.SevenDay)}%" : "CX --");
        }

        _trayIconService.UpdateTooltip(parts.Count > 0 ? string.Join(" | ", parts) : Loc.AppTitle);
    }

    private void ShutdownApp()
    {
        _popupWindow?.Close();
        _taskbarWidget?.Close();
        _trayIconService?.Dispose();
        _updateService?.Dispose();
        _coordinator?.Dispose();
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        Shutdown();
    }
}
