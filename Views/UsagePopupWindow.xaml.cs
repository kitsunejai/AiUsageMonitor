using System;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AiUsageMonitor.Models;
using AiUsageMonitor.Native;
using AiUsageMonitor.Services;

namespace AiUsageMonitor.Views;

public partial class UsagePopupWindow : Window
{
    private readonly SettingsService _settingsService;
    private readonly UsageCoordinator _coordinator;
    private readonly UpdateService _updateService;
    private readonly DispatcherTimer _clockTimer;
    private bool _isLoadingSettingsUi;
    private bool _inSettingsMode;
    private DateTimeOffset _lastDeactivatedAt = DateTimeOffset.MinValue;
    private DoubleAnimation? _spinAnimation;
    private Rect? _lastAnchorDip;

    public event Action? ExitRequested;

    public UsagePopupWindow(SettingsService settingsService, UsageCoordinator coordinator, UpdateService updateService)
    {
        InitializeComponent();
        _settingsService = settingsService;
        _coordinator = coordinator;
        _updateService = updateService;

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            Win32Interop.ApplyToolWindow(hwnd);
            DwmHelper.ApplyWin11DarkGlass(hwnd);
        };

        SizeChanged += (_, _) =>
        {
            if (IsVisible)
            {
                PositionAboveAnchor(_lastAnchorDip);
            }
        };

        Deactivated += (_, _) =>
        {
            _lastDeactivatedAt = DateTimeOffset.UtcNow;
            if (IsVisible)
            {
                Hide();
            }
        };

        _coordinator.StateChanged += () => Dispatcher.BeginInvoke(RefreshUi);
        _settingsService.SettingsChanged += _ => Dispatcher.BeginInvoke(RefreshUi);
        _updateService.StateChanged += () => Dispatcher.BeginInvoke(RefreshUpdateUi);

        _clockTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(5)
        };
        _clockTimer.Tick += (_, _) =>
        {
            if (IsVisible) RefreshUi();
        };
        _clockTimer.Start();

        LoadSettingsControls();
        RefreshUi();
    }

    public bool WasJustDeactivated => (DateTimeOffset.UtcNow - _lastDeactivatedAt).TotalMilliseconds < 240;

    public void ShowAnchoredAbove(Rect? anchorDip, bool openSettings = false)
    {
        _lastAnchorDip = anchorDip;
        SetSettingsMode(openSettings);
        RefreshUi();

        var maxScrollH = Math.Max(320, SystemParameters.WorkArea.Height - 135);
        OverviewScrollViewer.MaxHeight = maxScrollH;
        SettingsScrollViewer.MaxHeight = maxScrollH;

        Opacity = 0;
        Show();
        UpdateLayout();

        PositionAboveAnchor(anchorDip);

        Activate();
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
    }

    private void PositionAboveAnchor(Rect? anchorDip)
    {
        var workArea = SystemParameters.WorkArea;
        var popupW = ActualWidth > 10 ? ActualWidth : Width;
        var popupH = ActualHeight > 10 ? ActualHeight : 420;

        double left;
        double top;

        if (anchorDip.HasValue && anchorDip.Value.Width > 0)
        {
            var a = anchorDip.Value;
            left = a.Right - popupW + 12;
            top = a.Top - popupH - 12;
        }
        else
        {
            left = workArea.Right - popupW - 14;
            top = workArea.Bottom - popupH - 12;
        }

        left = Math.Clamp(left, workArea.Left + 10, Math.Max(workArea.Left + 10, workArea.Right - popupW - 10));
        top = Math.Clamp(top, workArea.Top + 10, Math.Max(workArea.Top + 10, workArea.Bottom - popupH - 10));

        Left = left;
        Top = top;
    }

    public void RefreshUi()
    {
        var now = DateTimeOffset.UtcNow;
        var s = _settingsService.Current;

        ApplyLocalization();

        UpdateRefreshSpinner(_coordinator.IsRefreshing);
        FooterUpdatedText.Text = _coordinator.IsRefreshing
            ? Loc.T("最新データを取得中...", "Refreshing...")
            : PaceCalculator.FormatRelativeUpdated(_coordinator.LastUpdated, now);

        ClaudeCard.Visibility = s.ShowClaude ? Visibility.Visible : Visibility.Collapsed;
        AgyGeminiCard.Visibility = s.ShowAntigravityGemini ? Visibility.Visible : Visibility.Collapsed;
        AgyClaudeGptCard.Visibility = s.ShowAntigravityClaudeGpt ? Visibility.Visible : Visibility.Collapsed;
        CodexCard.Visibility = s.ShowCodex ? Visibility.Visible : Visibility.Collapsed;

        var visibleCards = new[] { ClaudeCard, AgyGeminiCard, AgyClaudeGptCard, CodexCard }
            .Where(c => c.Visibility == Visibility.Visible)
            .ToArray();

        for (int i = 0; i < visibleCards.Length; i++)
        {
            visibleCards[i].Margin = (i < visibleCards.Length - 1)
                ? new Thickness(0, 0, 0, 10)
                : new Thickness(0);
        }

        EmptyStateCard.Visibility = visibleCards.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        var showRemaining = s.ShowRemaining;
        if (s.ShowClaude) ClaudeCard.Update(_coordinator.ClaudeUsage, now, s.ShowBreakdown, showRemaining);
        if (s.ShowAntigravityGemini) AgyGeminiCard.Update(_coordinator.AntigravityGeminiUsage, now, showBreakdown: false, showRemaining);
        if (s.ShowAntigravityClaudeGpt) AgyClaudeGptCard.Update(_coordinator.AntigravityClaudeGptUsage, now, showBreakdown: false, showRemaining);
        if (s.ShowCodex) CodexCard.Update(_coordinator.CodexUsage, now, showBreakdown: false, showRemaining);

        var anyData =
            (s.ShowClaude && _coordinator.ClaudeUsage.HasData) ||
            (s.ShowAntigravityGemini && _coordinator.AntigravityGeminiUsage.HasData) ||
            (s.ShowAntigravityClaudeGpt && _coordinator.AntigravityClaudeGptUsage.HasData) ||
            (s.ShowCodex && _coordinator.CodexUsage.HasData);

        LiveStatusDot.Fill = _coordinator.IsRefreshing
            ? new SolidColorBrush(Color.FromRgb(96, 165, 250))
            : anyData
                ? new SolidColorBrush(Color.FromRgb(52, 211, 153))
                : new SolidColorBrush(Color.FromRgb(148, 163, 184));

        RefreshUpdateUi();
    }

    private void ApplyLocalization()
    {
        Title = Loc.AppTitle;
        HeaderTitleText.Text = _inSettingsMode ? Loc.SettingsTitle : Loc.AppTitle;
        HeaderSubtitleText.Text = _inSettingsMode
            ? $"AI Usage Monitor {_updateService.CurrentVersionText}"
            : Loc.HeaderSubtitle;

        OpenReleaseNotesBtn.Content = Loc.T("詳細", "Notes");
        EmptyStateTitleText.Text = Loc.T("表示するプロバイダーが選択されていません", "No providers selected");
        EmptyStateActionBtn.Content = Loc.T("設定で表示項目を選ぶ", "Select providers in Settings");

        // Settings labels
        SettingsLangSectionText.Text = Loc.T("表示言語 / Language", "Language / 表示言語");
        LangAutoRadio.Content = Loc.T("自動", "Auto");
        SettingsDisplayModeSectionText.Text = Loc.T("割合の表示モード", "Percentage display");
        ModeUsedRadio.Content = Loc.T("使用済み (%)", "Used (%)");
        ModeRemainingRadio.Content = Loc.T("残り (%)", "Remaining (%)");
        SettingsProvidersSectionText.Text = Loc.T("表示するプロバイダー", "Visible Providers");
        ToggleAgyGeminiText.Text = Loc.T("Antigravity（Gemini 群）", "Antigravity (Gemini)");
        ToggleAgyClaudeGptText.Text = Loc.T("Antigravity（Claude / GPT 群）", "Antigravity (Claude / GPT)");

        SettingsIntervalSectionText.Text = Loc.T("自動更新の間隔", "Auto-refresh interval");
        Interval30sRadio.Content = Loc.T("30秒", "30s");
        Interval60sRadio.Content = Loc.T("60秒", "60s");
        Interval3mRadio.Content = Loc.T("3分", "3m");
        Interval5mRadio.Content = Loc.T("5分", "5m");
        Interval10mRadio.Content = Loc.T("10分", "10m");
        CustomSecondsLabelText.Text = Loc.T("秒単位で指定 (10〜3600)", "Custom seconds (10–3600)");
        CustomSecondsUnitText.Text = Loc.T("秒", "sec");
        ApplyCustomSecondsBtn.Content = Loc.T("適用", "Apply");
        ShortIntervalHintText.Text = Loc.T(
            "※ 短すぎる間隔は API 側のレート制限にかかる場合があります",
            "* Very short intervals may trigger API rate limits");
        UpdateIntervalSummaryText(_settingsService.Current.RefreshIntervalSeconds);

        SettingsOffsetLabelText.Text = Loc.T("タスクバー水平位置の微調整", "Taskbar horizontal offset");
        ToggleShowWidgetText.Text = Loc.T("タスクバーに常時表示", "Show on taskbar");
        ToggleShowWindowLabelsText.Text = Loc.T("タスクバーに枠ラベル (5h / 7d) を表示", "Show 5h / 7d labels on taskbar");
        ToggleSwapWindowRowsText.Text = Loc.T("タスクバーの上下段を入替 (7dを上 / 5hを下)", "Swap taskbar rows (7d top / 5h bottom)");
        ToggleHideFullscreenText.Text = Loc.T("フルスクリーン時は自動非表示", "Hide in fullscreen");
        ToggleStartupText.Text = Loc.T("Windows 起動時に自動起動", "Launch at Windows startup");
        ToggleAutoUpdateText.Text = Loc.T("アップデートを自動確認", "Auto-check for updates");

        BackToOverviewBtn.Content = Loc.T("概要に戻る", "Back");
        ExitAppBtn.Content = Loc.T("アプリを終了", "Exit");

        RefreshBtn.ToolTip = Loc.T("今すぐ更新", "Refresh now");
        SettingsBtn.ToolTip = Loc.T("設定", "Settings");
    }

    private void RefreshUpdateUi()
    {
        SettingsVersionText.Text = Loc.T($"現在: {_updateService.CurrentVersionText}", $"Current: {_updateService.CurrentVersionText}");

        var state = _updateService.State;
        var update = _updateService.AvailableUpdate;

        var showBanner = update != null &&
            (state == UpdateState.UpdateAvailable || state == UpdateState.Downloading || state == UpdateState.Applying);

        UpdateBanner.Visibility = showBanner ? Visibility.Visible : Visibility.Collapsed;

        if (showBanner && update != null)
        {
            UpdateBannerTitle.Text = state switch
            {
                UpdateState.Downloading => Loc.T($"更新をダウンロード中 ({_updateService.DownloadProgress}%)", $"Downloading update ({_updateService.DownloadProgress}%)"),
                UpdateState.Applying => Loc.T("アップデートを適用して再起動中...", "Applying update and restarting..."),
                _ => Loc.T($"新しいバージョン {update.TagName} が利用可能です", $"Version {update.TagName} is available")
            };
            UpdateBannerSub.Text = state == UpdateState.UpdateAvailable && !_updateService.PreviousAttemptFailed
                ? Loc.T("ワンクリックで自動ダウンロード＆再起動します", "Download and restart with one click")
                : _updateService.StatusMessage;
            ApplyUpdateBtn.IsEnabled = state == UpdateState.UpdateAvailable;
            ApplyUpdateBtn.Content = state == UpdateState.Downloading
                ? $"{_updateService.DownloadProgress}%"
                : state == UpdateState.Applying
                    ? Loc.T("適用中...", "Applying...")
                    : Loc.T("今すぐ更新", "Update now");
        }

        SettingsUpdateStatusText.Text = state switch
        {
            UpdateState.UpToDate => Loc.T($"最新版です ({_updateService.CurrentVersionText})", $"Up to date ({_updateService.CurrentVersionText})"),
            UpdateState.UpdateAvailable when update != null => Loc.T($"新しいバージョン {update.TagName} が利用可能です", $"Version {update.TagName} is available"),
            UpdateState.Idle => Loc.T("GitHub Releases から最新を確認", "Check GitHub Releases for updates"),
            _ => string.IsNullOrWhiteSpace(_updateService.StatusMessage)
                ? Loc.T("GitHub Releases から最新を確認", "Check GitHub Releases for updates")
                : _updateService.StatusMessage
        };

        CheckUpdateBtn.IsEnabled = state != UpdateState.Checking &&
                                   state != UpdateState.Downloading &&
                                   state != UpdateState.Applying;

        CheckUpdateBtn.Content = state == UpdateState.UpdateAvailable
            ? Loc.T("今すぐ更新", "Update now")
            : Loc.T("更新を確認", "Check");
    }

    private void UpdateRefreshSpinner(bool spinning)
    {
        RefreshBtn.IsEnabled = !spinning;
        if (spinning)
        {
            _spinAnimation ??= new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(900))
            {
                RepeatBehavior = RepeatBehavior.Forever
            };
            RefreshIconRotate.BeginAnimation(RotateTransform.AngleProperty, _spinAnimation);
        }
        else
        {
            RefreshIconRotate.BeginAnimation(RotateTransform.AngleProperty, null);
            RefreshIconRotate.Angle = 0;
        }
    }

    private void SetSettingsMode(bool showSettings)
    {
        _inSettingsMode = showSettings;
        OverviewScrollViewer.Visibility = showSettings ? Visibility.Collapsed : Visibility.Visible;
        SettingsScrollViewer.Visibility = showSettings ? Visibility.Visible : Visibility.Collapsed;
        ApplyLocalization();

        if (showSettings)
        {
            LoadSettingsControls();
        }
    }

    private void LoadSettingsControls()
    {
        _isLoadingSettingsUi = true;
        var s = _settingsService.Current;

        LangAutoRadio.IsChecked = s.Language == "auto";
        LangJaRadio.IsChecked = s.Language == "ja";
        LangEnRadio.IsChecked = s.Language == "en";

        ModeUsedRadio.IsChecked = !s.ShowRemaining;
        ModeRemainingRadio.IsChecked = s.ShowRemaining;

        ShowClaudeToggle.IsChecked = s.ShowClaude;
        ShowAgyGeminiToggle.IsChecked = s.ShowAntigravityGemini;
        ShowAgyClaudeGptToggle.IsChecked = s.ShowAntigravityClaudeGpt;
        ShowCodexToggle.IsChecked = s.ShowCodex;

        SyncIntervalControls(s.RefreshIntervalSeconds);

        TaskbarOffsetSlider.Value = s.TaskbarOffsetX;
        OffsetValueText.Text = $"{s.TaskbarOffsetX} px";

        ShowWidgetToggle.IsChecked = s.ShowTaskbarWidget;
        ShowWindowLabelsToggle.IsChecked = s.ShowTaskbarWindowLabels;
        SwapWindowRowsToggle.IsChecked = s.SwapTaskbarWindowRows;
        HideFullscreenToggle.IsChecked = s.HideOnFullscreen;
        StartupToggle.IsChecked = s.LaunchAtStartup;
        AutoUpdateToggle.IsChecked = s.AutoCheckUpdates;

        _isLoadingSettingsUi = false;
    }

    private void SyncIntervalControls(int seconds)
    {
        Interval30sRadio.IsChecked = seconds == 30;
        Interval60sRadio.IsChecked = seconds == 60;
        Interval3mRadio.IsChecked = seconds == 180;
        Interval5mRadio.IsChecked = seconds == 300;
        Interval10mRadio.IsChecked = seconds == 600;
        CustomSecondsBox.Text = seconds.ToString();
        UpdateIntervalSummaryText(seconds);
    }

    private void UpdateIntervalSummaryText(int seconds)
    {
        if (CurrentIntervalSummaryText == null) return;
        if (seconds < 60)
        {
            CurrentIntervalSummaryText.Text = Loc.IsJapanese ? $"{seconds}秒ごと" : $"Every {seconds}s";
        }
        else if (seconds % 60 == 0)
        {
            var mins = seconds / 60;
            CurrentIntervalSummaryText.Text = Loc.IsJapanese ? $"{mins}分 ({seconds}秒) ごと" : $"Every {mins}m ({seconds}s)";
        }
        else
        {
            CurrentIntervalSummaryText.Text = Loc.IsJapanese ? $"{seconds}秒ごと" : $"Every {seconds}s";
        }
    }

    private void LanguageRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (_isLoadingSettingsUi) return;

        var lang = sender == LangJaRadio ? "ja"
                 : sender == LangEnRadio ? "en"
                 : "auto";

        _settingsService.Current.Language = lang;
        _settingsService.Save();
    }

    private void DisplayModeRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (_isLoadingSettingsUi) return;

        _settingsService.Current.UsageDisplayMode = sender == ModeRemainingRadio ? "remaining" : "used";
        _settingsService.Save();
    }

    private void IntervalRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (_isLoadingSettingsUi) return;

        var secs = sender == Interval30sRadio ? 30
                 : sender == Interval60sRadio ? 60
                 : sender == Interval3mRadio ? 180
                 : sender == Interval5mRadio ? 300
                 : 600;

        _settingsService.Current.RefreshIntervalSeconds = secs;
        _isLoadingSettingsUi = true;
        CustomSecondsBox.Text = secs.ToString();
        UpdateIntervalSummaryText(secs);
        _isLoadingSettingsUi = false;
        _settingsService.Save();
    }

    private void CustomSecondsBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        e.Handled = !e.Text.All(char.IsDigit);
    }

    private void CustomSecondsBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ApplyCustomSeconds();
            e.Handled = true;
        }
    }

    private void ApplyCustomSecondsBtn_Click(object sender, RoutedEventArgs e)
    {
        ApplyCustomSeconds();
    }

    private void ApplyCustomSeconds()
    {
        if (!int.TryParse(CustomSecondsBox.Text.Trim(), out var secs))
        {
            CustomSecondsBox.Text = _settingsService.Current.RefreshIntervalSeconds.ToString();
            return;
        }

        secs = Math.Clamp(secs, AppSettings.MinRefreshSeconds, AppSettings.MaxRefreshSeconds);
        _settingsService.Current.RefreshIntervalSeconds = secs;

        _isLoadingSettingsUi = true;
        SyncIntervalControls(secs);
        _isLoadingSettingsUi = false;

        _settingsService.Save();
    }

    private void TaskbarOffsetSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (OffsetValueText == null) return;
        var px = (int)Math.Round(e.NewValue);
        OffsetValueText.Text = $"{px} px";
        if (_isLoadingSettingsUi) return;

        _settingsService.Current.TaskbarOffsetX = px;
        _settingsService.Save();
    }

    private void SettingToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_isLoadingSettingsUi) return;

        var s = _settingsService.Current;
        s.ShowClaude = ShowClaudeToggle.IsChecked == true;
        s.ShowAntigravityGemini = ShowAgyGeminiToggle.IsChecked == true;
        s.ShowAntigravityClaudeGpt = ShowAgyClaudeGptToggle.IsChecked == true;
        s.ShowCodex = ShowCodexToggle.IsChecked == true;
        s.ShowTaskbarWidget = ShowWidgetToggle.IsChecked == true;
        s.ShowTaskbarWindowLabels = ShowWindowLabelsToggle.IsChecked == true;
        s.SwapTaskbarWindowRows = SwapWindowRowsToggle.IsChecked == true;
        s.HideOnFullscreen = HideFullscreenToggle.IsChecked == true;
        s.LaunchAtStartup = StartupToggle.IsChecked == true;
        s.AutoCheckUpdates = AutoUpdateToggle.IsChecked == true;
        _settingsService.Save();
    }

    private async void CheckUpdateBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_updateService.State == UpdateState.UpdateAvailable && _updateService.AvailableUpdate != null)
        {
            await _updateService.DownloadAndApplyUpdateAsync(() => ExitRequested?.Invoke());
        }
        else
        {
            await _updateService.CheckForUpdatesAsync(manual: true);
        }
    }

    private async void ApplyUpdateBtn_Click(object sender, RoutedEventArgs e)
    {
        await _updateService.DownloadAndApplyUpdateAsync(() => ExitRequested?.Invoke());
    }

    private void OpenReleasePageBtn_Click(object sender, RoutedEventArgs e)
    {
        _updateService.OpenReleasePage();
    }

    private async void RefreshBtn_Click(object sender, RoutedEventArgs e)
    {
        await _coordinator.RefreshAsync(force: true);
    }

    private void SettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        SetSettingsMode(!_inSettingsMode);
        UpdateLayout();
    }

    private void BackToOverviewBtn_Click(object sender, RoutedEventArgs e)
    {
        SetSettingsMode(false);
        UpdateLayout();
    }

    private void ExitAppBtn_Click(object sender, RoutedEventArgs e)
    {
        ExitRequested?.Invoke();
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (_inSettingsMode) SetSettingsMode(false);
            else Hide();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _clockTimer.Stop();
        base.OnClosed(e);
    }
}
