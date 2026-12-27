using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AiUsageMonitor.Models;
using AiUsageMonitor.Native;
using AiUsageMonitor.Services;

namespace AiUsageMonitor.Views;

public partial class TaskbarWidgetWindow : Window
{
    private readonly SettingsService _settingsService;
    private readonly UsageCoordinator _coordinator;
    private readonly DispatcherTimer _dockTimer;
    private IntPtr _hwnd;
    private bool _isHiddenByFullscreen;
    private DateTime _lastDisplayUpdateUtc;
    private IntPtr _foregroundHook;
    private IntPtr _shellHook;
    private uint _shellHookPid;
    private Win32Interop.WinEventDelegate? _shellHookProc;
    private DispatcherTimer? _zOrderBurstTimer;
    private IntPtr _locationHook;
    private uint _locationHookPid;
    private Win32Interop.WinEventDelegate? _locationHookProc;
    private bool _dockCheckPending;
    private DateTime _zOrderBurstUntilUtc;

    private Win32Interop.WinEventDelegate? _foregroundHookProc; // keep a reference so the GC doesn't collect it


    public event Action? WidgetClicked;
    public event Action? SettingsRequested;
    public event Action? RefreshRequested;
    public event Action? ExitRequested;

    public TaskbarWidgetWindow(SettingsService settingsService, UsageCoordinator coordinator)
    {
        InitializeComponent();
        _settingsService = settingsService;
        _coordinator = coordinator;

        SourceInitialized += OnSourceInitialized;
        Loaded += (_, _) =>
        {
            UpdateUsageDisplay();
            PositionOnTaskbar();
        };
        SizeChanged += (_, _) => PositionOnTaskbar();

        _coordinator.StateChanged += () => Dispatcher.BeginInvoke(UpdateUsageDisplay);
        _settingsService.SettingsChanged += _ => Dispatcher.BeginInvoke(() =>
        {
            UpdateUsageDisplay();
            PositionOnTaskbar();
        });

        _dockTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        _dockTimer.Tick += (_, _) => MaintainTaskbarDock();
        _dockTimer.Start();

        Closed += (_, _) => UnhookForegroundEvents();
    }

    private void HookForegroundEvents()
    {
        if (_foregroundHook == IntPtr.Zero)
        {
            _foregroundHookProc = (_, _, _, _, _, _, _) =>
            {
                // Out-of-context hooks are delivered on this (UI) thread's message loop, so act synchronously:
                // when the taskbar / tray overflow is activated it is raised above us, and waiting for the
                // dispatcher or the poll timer is what made the widget visibly blink.
                ReassertAboveTaskbar();
                StartZOrderBurst();
                HookForegroundLocation();
                Dispatcher.BeginInvoke(MaintainTaskbarDock, DispatcherPriority.Background);
            };

            _foregroundHook = Win32Interop.SetWinEventHook(
                Win32Interop.EVENT_SYSTEM_FOREGROUND,
                Win32Interop.EVENT_SYSTEM_FOREGROUND,
                IntPtr.Zero,
                _foregroundHookProc,
                0,
                0,
                Win32Interop.WINEVENT_OUTOFCONTEXT | Win32Interop.WINEVENT_SKIPOWNPROCESS);
        }

        HookShellEvents();
        HookForegroundLocation();
    }

    // Show/hide/reorder events raised by explorer.exe (taskbar, tray overflow) fire as the taskbar is raised,
    // often before the foreground change, so we can put the widget back on top in the same frame.
    private void HookShellEvents()
    {
        var explorerPid = Win32Interop.GetTaskbarProcessId();
        if (explorerPid == 0) return;
        if (_shellHook != IntPtr.Zero && explorerPid == _shellHookPid) return;

        if (_shellHook != IntPtr.Zero)
        {
            Win32Interop.UnhookWinEvent(_shellHook); // explorer restarted
            _shellHook = IntPtr.Zero;
        }

        _shellHookProc ??= (_, _, _, idObject, _, _, _) =>
        {
            if (idObject != Win32Interop.OBJID_WINDOW) return;
            ReassertAboveTaskbar();
        };

        _shellHook = Win32Interop.SetWinEventHook(
            Win32Interop.EVENT_OBJECT_SHOW,
            Win32Interop.EVENT_OBJECT_REORDER,
            IntPtr.Zero,
            _shellHookProc,
            explorerPid,
            0,
            Win32Interop.WINEVENT_OUTOFCONTEXT);
        _shellHookPid = explorerPid;
    }

    // Going fullscreen (F11, video fullscreen, games) usually resizes the *same* foreground window,
    // which doesn't raise a foreground event. Watch that window's moves/resizes so we hide/show at once
    // instead of waiting for the 500 ms poll.
    private void HookForegroundLocation()
    {
        var fg = Win32Interop.GetForegroundWindow();
        uint pid = 0;
        if (fg != IntPtr.Zero) Win32Interop.GetWindowThreadProcessId(fg, out pid);
        if (pid == 0 || pid == (uint)Environment.ProcessId) return;
        if (_locationHook != IntPtr.Zero && pid == _locationHookPid) return;

        if (_locationHook != IntPtr.Zero)
        {
            Win32Interop.UnhookWinEvent(_locationHook);
            _locationHook = IntPtr.Zero;
        }

        _locationHookProc ??= (_, _, hwnd, idObject, _, _, _) =>
        {
            if (idObject != Win32Interop.OBJID_WINDOW) return;
            if (hwnd != Win32Interop.GetForegroundWindow()) return;
            RequestDockCheck();
        };

        _locationHook = Win32Interop.SetWinEventHook(
            Win32Interop.EVENT_OBJECT_LOCATIONCHANGE,
            Win32Interop.EVENT_OBJECT_LOCATIONCHANGE,
            IntPtr.Zero,
            _locationHookProc,
            pid,
            0,
            Win32Interop.WINEVENT_OUTOFCONTEXT);
        _locationHookPid = pid;
    }

    // Coalesce bursts of move/resize events (e.g. window dragging) into a single check.
    private void RequestDockCheck()
    {
        if (_dockCheckPending) return;
        _dockCheckPending = true;
        Dispatcher.BeginInvoke(() =>
        {
            _dockCheckPending = false;
            MaintainTaskbarDock();
        }, DispatcherPriority.Input);
    }

    private void ReassertAboveTaskbar()
    {
        if (_hwnd == IntPtr.Zero || Visibility != Visibility.Visible) return;
        if (!Win32Interop.IsTaskbarAbove(_hwnd)) return;

        Win32Interop.EnsureTopMostNoActivate(_hwnd);
    }

    // Shell animations can raise the taskbar several times right after a click; keep checking briefly.
    private void StartZOrderBurst()
    {
        _zOrderBurstUntilUtc = DateTime.UtcNow.AddMilliseconds(500);
        if (_zOrderBurstTimer == null)
        {
            _zOrderBurstTimer = new DispatcherTimer(DispatcherPriority.Send, Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(15)
            };
            _zOrderBurstTimer.Tick += (_, _) =>
            {
                ReassertAboveTaskbar();
                if (DateTime.UtcNow >= _zOrderBurstUntilUtc)
                {
                    _zOrderBurstTimer!.Stop();
                }
            };
        }
        _zOrderBurstTimer.Start();
    }

    private void UnhookForegroundEvents()
    {
        if (_foregroundHook != IntPtr.Zero)
        {
            Win32Interop.UnhookWinEvent(_foregroundHook);
            _foregroundHook = IntPtr.Zero;
        }
        if (_shellHook != IntPtr.Zero)
        {
            Win32Interop.UnhookWinEvent(_shellHook);
            _shellHook = IntPtr.Zero;
        }
        if (_locationHook != IntPtr.Zero)
        {
            Win32Interop.UnhookWinEvent(_locationHook);
            _locationHook = IntPtr.Zero;
        }
        _zOrderBurstTimer?.Stop();
        _foregroundHookProc = null;
        _shellHookProc = null;
        _locationHookProc = null;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        Win32Interop.ApplyToolWindowNoActivate(_hwnd);
        PositionOnTaskbar();
        HookForegroundEvents();
    }

    public Rect GetScreenAnchorRectDip()
    {
        return new Rect(Left, Top, ActualWidth, ActualHeight);
    }

    private bool HasAnyVisibleProvider()
    {
        var s = _settingsService.Current;
        return s.ShowClaude || s.ShowAntigravityGemini || s.ShowAntigravityClaudeGpt || s.ShowCodex;
    }

    public void UpdateUsageDisplay()
    {
        var now = DateTimeOffset.UtcNow;
        var s = _settingsService.Current;

        ApplyLocalization();

        ClaudePanel.Visibility = s.ShowClaude ? Visibility.Visible : Visibility.Collapsed;
        AgyGeminiPanel.Visibility = s.ShowAntigravityGemini ? Visibility.Visible : Visibility.Collapsed;
        AgyClaudeGptPanel.Visibility = s.ShowAntigravityClaudeGpt ? Visibility.Visible : Visibility.Collapsed;
        CodexPanel.Visibility = s.ShowCodex ? Visibility.Visible : Visibility.Collapsed;

        // Apply uniform 12px spacing between visible items only (no trailing margin)
        var visiblePanels = new[] { ClaudePanel, AgyGeminiPanel, AgyClaudeGptPanel, CodexPanel }
            .Where(p => p.Visibility == Visibility.Visible)
            .ToArray();

        for (int i = 0; i < visiblePanels.Length; i++)
        {
            visiblePanels[i].Margin = (i < visiblePanels.Length - 1)
                ? new Thickness(0, 0, 12, 0)
                : new Thickness(0);
        }

        var showRemaining = s.ShowRemaining;
        var showLabels = s.ShowTaskbarWindowLabels;
        var swapRows = s.SwapTaskbarWindowRows;
        ApplyProviderToRing(_coordinator.ClaudeUsage, showRemaining, showLabels, swapRows, now, ClaudeRing, ClaudeFiveTag, ClaudeFiveText, ClaudeSevenTag, ClaudeSevenText);
        ApplyProviderToRing(_coordinator.AntigravityGeminiUsage, showRemaining, showLabels, swapRows, now, AgyGeminiRing, AgyGeminiFiveTag, AgyGeminiFiveText, AgyGeminiSevenTag, AgyGeminiSevenText);
        ApplyProviderToRing(_coordinator.AntigravityClaudeGptUsage, showRemaining, showLabels, swapRows, now, AgyClaudeGptRing, AgyClaudeGptFiveTag, AgyClaudeGptFiveText, AgyClaudeGptSevenTag, AgyClaudeGptSevenText);
        ApplyProviderToRing(_coordinator.CodexUsage, showRemaining, showLabels, swapRows, now, CodexRing, CodexFiveTag, CodexFiveText, CodexSevenTag, CodexSevenText);

        // Dim providers whose latest fetch failed, so a cached value isn't mistaken for a current one.
        ClaudePanel.Opacity = GetPanelOpacity(_coordinator.ClaudeUsage);
        AgyGeminiPanel.Opacity = GetPanelOpacity(_coordinator.AntigravityGeminiUsage);
        AgyClaudeGptPanel.Opacity = GetPanelOpacity(_coordinator.AntigravityClaudeGptUsage);
        CodexPanel.Opacity = GetPanelOpacity(_coordinator.CodexUsage);

        _lastDisplayUpdateUtc = DateTime.UtcNow;
        UpdateVisibilityAndLayout();
    }

    private static double GetPanelOpacity(ProviderUsage usage) => usage.IsStale ? 0.55 : 1.0;

    private static string StaleHint(ProviderUsage usage) =>
        usage.IsStale ? "\n" + Loc.GetCacheNotice(usage.StatusMessage) : string.Empty;

    private static void ApplyProviderToRing(
        ProviderUsage usage,
        bool showRemaining,
        bool showLabels,
        bool swapRows,
        DateTimeOffset now,
        Controls.DualRingControl ring,
        TextBlock fiveTag,
        TextBlock fiveText,
        TextBlock sevenTag,
        TextBlock sevenText)
    {
        ring.HasData = usage.HasData;
        ring.ShowRemaining = showRemaining;

        int fiveRow = swapRows ? 1 : 0;
        int sevenRow = swapRows ? 0 : 1;
        Grid.SetRow(fiveTag, fiveRow);
        Grid.SetRow(fiveText, fiveRow);
        Grid.SetRow(sevenTag, sevenRow);
        Grid.SetRow(sevenText, sevenRow);

        var tagVisibility = showLabels ? Visibility.Visible : Visibility.Collapsed;
        fiveTag.Visibility = tagVisibility;
        sevenTag.Visibility = tagVisibility;
        fiveTag.Text = usage.FiveHour != null
            ? Loc.FormatShortWindowTag(usage.FiveHour.WindowDuration, isPrimary: true)
            : "5h";
        sevenTag.Text = usage.SevenDay != null
            ? Loc.FormatShortWindowTag(usage.SevenDay.WindowDuration, isPrimary: false)
            : "7d";

        // Values from before a window reset no longer apply, so they are shown as "--%".
        var five = usage.CurrentWindow(usage.FiveHour, now);
        var seven = usage.CurrentWindow(usage.SevenDay, now);
        ring.HasOuterValue = usage.HasData && five != null;
        ring.HasInnerValue = usage.HasData && seven != null;

        if (usage.HasData)
        {
            if (five != null)
            {
                var m5 = PaceCalculator.Calculate(five, now);
                ring.OuterPercent = five.EffectivePercent;
                ring.OuterPaceFraction = five.ResetsAt.HasValue ? m5.ElapsedFraction : null;
                ring.OuterLevel = m5.Level;
                var displayPct = showRemaining ? Math.Clamp(100 - five.DisplayPercent, 0, 100) : five.DisplayPercent;
                fiveText.Text = $"{displayPct}%";
                fiveText.Foreground = GetPercentTextBrush(five.EffectivePercent, m5.Level, isPrimary: true);
            }
            else
            {
                ring.OuterPercent = 0;
                ring.OuterPaceFraction = null;
                ring.OuterLevel = PaceLevel.Unknown;
                fiveText.Text = "--%";
                fiveText.Foreground = new SolidColorBrush(Color.FromRgb(159, 168, 186));
            }

            if (seven != null)
            {
                var m7 = PaceCalculator.Calculate(seven, now);
                ring.InnerPercent = seven.EffectivePercent;
                ring.InnerPaceFraction = seven.ResetsAt.HasValue ? m7.ElapsedFraction : null;
                ring.InnerLevel = m7.Level;
                var displayPct = showRemaining ? Math.Clamp(100 - seven.DisplayPercent, 0, 100) : seven.DisplayPercent;
                sevenText.Text = $"{displayPct}%";
                sevenText.Foreground = GetPercentTextBrush(seven.EffectivePercent, m7.Level, isPrimary: false);
            }
            else
            {
                ring.InnerPercent = 0;
                ring.InnerPaceFraction = null;
                ring.InnerLevel = PaceLevel.Unknown;
                sevenText.Text = "--%";
                sevenText.Foreground = new SolidColorBrush(Color.FromRgb(133, 144, 163));
            }
        }
        else
        {
            ring.OuterPercent = 0;
            ring.InnerPercent = 0;
            ring.OuterPaceFraction = null;
            ring.InnerPaceFraction = null;
            ring.OuterLevel = PaceLevel.Unknown;
            ring.InnerLevel = PaceLevel.Unknown;
            fiveText.Text = "--%";
            sevenText.Text = "--%";
            fiveText.Foreground = new SolidColorBrush(Color.FromRgb(155, 163, 180));
            sevenText.Foreground = new SolidColorBrush(Color.FromRgb(135, 143, 160));
        }
    }

    private static Brush GetPercentTextBrush(double percent, PaceLevel level, bool isPrimary)
    {
        if (percent >= 92 || level == PaceLevel.Critical)
            return new SolidColorBrush(Color.FromRgb(255, 168, 164));
        if (percent >= 82 || level == PaceLevel.High)
            return new SolidColorBrush(Color.FromRgb(255, 212, 168));
        return isPrimary
            ? new SolidColorBrush(Color.FromRgb(246, 248, 252))
            : new SolidColorBrush(Color.FromRgb(220, 226, 236));
    }

    private void UpdateVisibilityAndLayout()
    {
        var s = _settingsService.Current;
        var shouldShow = s.ShowTaskbarWidget && HasAnyVisibleProvider() && !_isHiddenByFullscreen;

        if (shouldShow)
        {
            if (Visibility != Visibility.Visible)
            {
                Show();
                PositionOnTaskbar();
            }
        }
        else
        {
            if (Visibility == Visibility.Visible)
            {
                Hide();
            }
        }
    }

    private void MaintainTaskbarDock()
    {
        var settings = _settingsService.Current;
        if (!settings.ShowTaskbarWidget || !HasAnyVisibleProvider())
        {
            if (Visibility == Visibility.Visible) Hide();
            return;
        }

        if (!Win32Interop.TryGetTaskbarMetrics(out _, out _, out var taskbarVisible))
            return;

        HookShellEvents(); // no-op unless explorer.exe was restarted

        var hideForFullscreen = settings.HideOnFullscreen && Win32Interop.IsFullscreenAppActiveOnPrimaryMonitor();

        _isHiddenByFullscreen = !taskbarVisible || hideForFullscreen;

        if (_isHiddenByFullscreen)
        {
            if (Visibility == Visibility.Visible) Hide();
            return;
        }

        if (Visibility != Visibility.Visible)
        {
            Show();
        }

        PositionOnTaskbar();

        if (_hwnd != IntPtr.Zero)
        {
            Win32Interop.EnsureTopMostNoActivate(_hwnd);
        }

        // Keep the pace marks and window resets current between fetches.
        if (DateTime.UtcNow - _lastDisplayUpdateUtc >= TimeSpan.FromSeconds(30))
        {
            UpdateUsageDisplay();
        }
    }

    public void PositionOnTaskbar()
    {
        if (!Win32Interop.TryGetTaskbarMetrics(out var tbRect, out var notifyRect, out var isVisible) || !isVisible)
            return;

        var dpi = VisualTreeHelper.GetDpi(this);
        var scaleX = dpi.DpiScaleX <= 0 ? 1.0 : dpi.DpiScaleX;
        var scaleY = dpi.DpiScaleY <= 0 ? 1.0 : dpi.DpiScaleY;

        var tbTopDip = tbRect.Top / scaleY;
        var tbHeightDip = tbRect.Height / scaleY;
        var notifyLeftDip = notifyRect.Left / scaleX;

        var widgetHeight = Math.Max(36, Math.Min(44, tbHeightDip - 4));
        if (Math.Abs(Height - widgetHeight) > 0.5)
            Height = widgetHeight;

        var widthDip = ActualWidth > 10 ? ActualWidth : 240;
        var targetLeft = notifyLeftDip - widthDip + _settingsService.Current.TaskbarOffsetX;
        var targetTop = tbTopDip + (tbHeightDip - Height) / 2.0;

        var minLeft = tbRect.Left / scaleX + 8;
        var maxLeft = tbRect.Right / scaleX - widthDip - 8;
        targetLeft = Math.Clamp(targetLeft, minLeft, Math.Max(minLeft, maxLeft));

        if (Math.Abs(Left - targetLeft) > 0.5) Left = targetLeft;
        if (Math.Abs(Top - targetTop) > 0.5) Top = targetTop;
    }

    private void RootPill_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        AnimateBackground(Color.FromArgb(30, 255, 255, 255));
    }

    private void RootPill_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        AnimateBackground(Color.FromArgb(1, 0, 0, 0));
    }

    private void AnimateBackground(Color toColor)
    {
        var current = (RootPill.Background as SolidColorBrush)?.Color ?? Color.FromArgb(1, 0, 0, 0);
        var brush = new SolidColorBrush(current);
        RootPill.Background = brush;
        brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(toColor, TimeSpan.FromMilliseconds(140)));
    }

    private void RootPill_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        WidgetClicked?.Invoke();
    }

    private void RootPill_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (RootPill.ContextMenu != null)
        {
            RootPill.ContextMenu.PlacementTarget = RootPill;
            RootPill.ContextMenu.IsOpen = true;
        }
    }

    private void ApplyLocalization()
    {
        MenuOpenPopup.Header = Loc.T("詳細パネルを開く", "Open Details");
        MenuRefresh.Header = Loc.T("今すぐ更新", "Refresh Now");
        MenuSettings.Header = Loc.T("設定", "Settings");
        MenuToggleWindowLabels.Header = Loc.T("枠ラベル (5h / 7d) を表示", "Show 5h / 7d labels");
        MenuToggleWindowLabels.IsChecked = _settingsService.Current.ShowTaskbarWindowLabels;
        MenuSwapWindowRows.Header = Loc.T("上下の段を入替 (7dを上 / 5hを下)", "Swap rows (7d top / 5h bottom)");
        MenuSwapWindowRows.IsChecked = _settingsService.Current.SwapTaskbarWindowRows;
        MenuHideWidget.Header = Loc.T("タスクバー表示を隠す", "Hide Taskbar Widget");
        MenuExit.Header = Loc.T("終了", "Exit");

        var s = _settingsService.Current;
        var rowHint = s.SwapTaskbarWindowRows
            ? Loc.T("上段: 7日間 / 下段: 5時間", "Top: Weekly / Bottom: 5h")
            : Loc.T("上段: 5時間 / 下段: 7日間", "Top: 5h / Bottom: Weekly");
        var modeHint = s.ShowRemaining
            ? Loc.T($"残り表示・外周: 5時間 / 内周: 7日間（{rowHint}）", $"Remaining · Outer: 5h / Inner: Weekly ({rowHint})")
            : Loc.T($"使用済み表示・外周: 5時間 / 内周: 7日間（{rowHint}）", $"Used · Outer: 5h / Inner: Weekly ({rowHint})");

        ClaudePanel.ToolTip = $"Claude Code ({modeHint})" + StaleHint(_coordinator.ClaudeUsage);
        AgyGeminiPanel.ToolTip = $"{Loc.T("Antigravity Gemini 群", "Antigravity Gemini")} ({modeHint})" + StaleHint(_coordinator.AntigravityGeminiUsage);
        AgyClaudeGptPanel.ToolTip = $"{Loc.T("Antigravity Claude / GPT 群", "Antigravity Claude / GPT")} ({modeHint})" + StaleHint(_coordinator.AntigravityClaudeGptUsage);
        CodexPanel.ToolTip = $"Codex ({modeHint})" + StaleHint(_coordinator.CodexUsage);
    }

    private void MenuOpenPopup_Click(object sender, RoutedEventArgs e) => WidgetClicked?.Invoke();
    private void MenuRefresh_Click(object sender, RoutedEventArgs e) => RefreshRequested?.Invoke();
    private void MenuSettings_Click(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke();
    private void MenuToggleWindowLabels_Click(object sender, RoutedEventArgs e)
    {
        _settingsService.Current.ShowTaskbarWindowLabels = MenuToggleWindowLabels.IsChecked;
        _settingsService.Save();
    }
    private void MenuSwapWindowRows_Click(object sender, RoutedEventArgs e)
    {
        _settingsService.Current.SwapTaskbarWindowRows = MenuSwapWindowRows.IsChecked;
        _settingsService.Save();
    }
    private void MenuHideWidget_Click(object sender, RoutedEventArgs e)
    {
        _settingsService.Current.ShowTaskbarWidget = false;
        _settingsService.Save();
    }
    private void MenuExit_Click(object sender, RoutedEventArgs e) => ExitRequested?.Invoke();

    protected override void OnClosed(EventArgs e)
    {
        _dockTimer.Stop();
        base.OnClosed(e);
    }
}
