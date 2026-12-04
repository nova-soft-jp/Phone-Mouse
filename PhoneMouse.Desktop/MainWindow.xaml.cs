using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using System.Windows.Forms;
using Microsoft.Win32;
using Wpf.Ui.Appearance;
using System.Diagnostics;

namespace PhoneMouse.Desktop;

public partial class MainWindow : Wpf.Ui.Controls.FluentWindow
{
    private readonly PhoneMouseServer server = new();
    private readonly DesktopNotifications notifications = new();
    private NotifyIcon? tray;
    private readonly System.Windows.Threading.DispatcherTimer trayAppearanceTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private (bool Connected, bool White)? trayAppearance;
    private CursorMarker? cursorMarker;
    private bool exiting;
    private bool connected;
    private bool inputPaused;
    private bool connectionActionsVisible;
    private bool menuOpen;
    private bool darkTheme = true;
    private bool loadingStartupOption;
    private System.Windows.Controls.Border? lastChangedSetting;
    // XAML initialization fires Checked events for initially checked boxes.
    // Keep preference persistence disabled until InitializeComponent finishes.
    private bool loadingNotificationPreferences = true;
    private bool notifyConnection = true;
    private bool notifyDisconnect = true;
    private bool notifyError = true;
    private AppUpdate? availableUpdate;
    private readonly Version runningVersion = new(AppUpdate.CurrentVersion.ToString(3));
    private readonly Dictionary<Version, UpdateEntry> updateEntries = UpdateHistory.Bundled.ToDictionary(entry => entry.Version);
    private readonly List<ConnectionHistoryEntry> connectionHistory = ConnectionHistoryStore.Load();
    private bool? lastHistoryConnectionState;
    private readonly HashSet<Version> seenUpdateVersions = [];
    private bool hasUnseenUpdate;
    private Version? unseenUpdateFromVersion;
    private bool updateInProgress;
    private Task? updatePreparation;
    private readonly CancellationTokenSource updateCancellation = new();
    private static System.Threading.Timer? shutdownDeadline;
    public MainWindow()
    {
        InitializeComponent();
        AppVersionText.Text = $"バージョン {AppUpdate.CurrentVersion.ToString(3)}";
        LoadThemePreference();
        ApplyTheme(darkTheme, false);
        RefreshConnectionHistory();
        loadingNotificationPreferences = true;
        LoadNotificationPreferences();
        NotifyConnectionCheck.IsChecked = notifyConnection;
        NotifyDisconnectCheck.IsChecked = notifyDisconnect;
        NotifyErrorCheck.IsChecked = notifyError;
        loadingNotificationPreferences = false;
        loadingStartupOption = true;
        AutoStartCheck.IsChecked = IsAutoStartEnabled();
        loadingStartupOption = false;
        Loaded += OnLoaded;
        Closing += OnClosing;
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        server.Updated += OnServerUpdated;
        server.CursorLocateRequested += OnCursorLocateRequested;
        PrepareLaunchReveal();
    }

    private void PrepareLaunchReveal()
    {
        LaunchReveal.Logo = Icon is BitmapFrame iconFrame
            ? iconFrame.Decoder.Frames.MaxBy(frame => frame.PixelWidth)
            : Icon as BitmapSource;

        if (LaunchReveal.Logo is null)
        {
            LaunchReveal.Visibility = Visibility.Collapsed;
            return;
        }

        ContentRendered += PlayLaunchReveal;
    }

    private void PlayLaunchReveal(object? sender, EventArgs e)
    {
        ContentRendered -= PlayLaunchReveal;
        var hold = TimeSpan.FromMilliseconds(700);
        var gestureDuration = TimeSpan.FromMilliseconds(480);
        var swing = new DoubleAnimationUsingKeyFrames
        {
            BeginTime = hold,
            FillBehavior = FillBehavior.Stop,
        };
        var swingEase = new SineEase { EasingMode = EasingMode.EaseInOut };
        swing.KeyFrames.Add(new EasingDoubleKeyFrame(-17, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(130)), swingEase));
        swing.KeyFrames.Add(new EasingDoubleKeyFrame(17, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(325)), swingEase));
        swing.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(gestureDuration), swingEase));

        var zoom = new DoubleAnimationUsingKeyFrames
        {
            BeginTime = hold + gestureDuration,
        };
        zoom.KeyFrames.Add(new EasingDoubleKeyFrame(-1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(170)),
            new CubicEase { EasingMode = EasingMode.EaseOut }));
        zoom.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(310)),
            new QuadraticEase { EasingMode = EasingMode.EaseIn }));
        zoom.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(750)),
            new PowerEase { Power = 1.3, EasingMode = EasingMode.EaseIn }));
        zoom.Completed += (_, _) => LaunchReveal.Visibility = Visibility.Collapsed;
        LaunchReveal.BeginAnimation(StartupReveal.SwingAngleProperty, swing);
        LaunchReveal.BeginAnimation(StartupReveal.ProgressProperty, zoom);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        var savedNotes = UpdateHistory.ReadNotes(runningVersion);
        if (!string.IsNullOrWhiteSpace(savedNotes))
            updateEntries.TryAdd(runningVersion, new(runningVersion, runningVersion.ToString(3), savedNotes));
        UpdateHistory.RecordLaunch(runningVersion);
        hasUnseenUpdate = UpdateHistory.HasPendingUpdate();
        unseenUpdateFromVersion = UpdateHistory.ReadPendingUpdateFrom();
        seenUpdateVersions.UnionWith(UpdateHistory.ReadSeenVersions());
        UpdateNewBadge.Visibility = hasUnseenUpdate ? Visibility.Visible : Visibility.Collapsed;
        MenuUpdateDot.Visibility = hasUnseenUpdate ? Visibility.Visible : Visibility.Collapsed;
        RefreshUpdateHistory();
        _ = LoadPublishedHistoryAsync();
        try { CreateTray(); await server.StartAsync(); }
        catch (Exception ex) { OnServerUpdated(new(server.Current.Url, server.Current.Qr, false, $"サーバーを開始できませんでした: {ex.Message}", true)); }
        try
        {
            availableUpdate = await AppUpdate.CheckAsync();
            if (exiting || availableUpdate is null) return;
            UpdateStatus.Text = $"バージョン {availableUpdate.Version.ToString(3)} があります。";
            UpdatePanel.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("Phone-Mouse update check: {0}", ex);
        }
    }

    private async Task LoadPublishedHistoryAsync()
    {
        try
        {
            var entries = await AppUpdate.GetPublishedHistoryAsync(runningVersion, updateCancellation.Token);
            if (exiting) return;
            foreach (var entry in entries)
                updateEntries.TryAdd(entry.Version, entry);
            RefreshUpdateHistory();
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("Phone-Mouse published update history: {0}", ex);
        }
    }

    private void RefreshUpdateHistory() =>
        UpdateHistoryItems.ItemsSource = updateEntries.Values.Where(entry => entry.Version <= runningVersion)
            .OrderByDescending(entry => entry.Version)
            .Select(entry => entry with
            {
                IsNew = hasUnseenUpdate && (unseenUpdateFromVersion is { } from
                    ? entry.Version > from && !seenUpdateVersions.Contains(entry.Version)
                    : entry.Version == runningVersion && !seenUpdateVersions.Contains(entry.Version))
            }).ToArray();

    private void UpdateHistoryItem_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: UpdateEntry entry } || !entry.IsNew) return;
        seenUpdateVersions.Add(entry.Version);
        UpdateHistory.MarkVersionSeen(entry.Version, seenUpdateVersions);
        RefreshUpdateHistory();
        if (unseenUpdateFromVersion is { } from && !updateEntries.Values.Any(item =>
                item.Version > from && item.Version <= runningVersion && !seenUpdateVersions.Contains(item.Version)))
            ClearUpdateAnnouncement();
        e.Handled = true;
    }

    private void ShowUpdateHistory(string? heading = null, string? notes = null)
    {
        ShowView("updates");
        UpdateHistoryHeading.Text = heading ?? "";
        UpdateHistoryPreview.Text = notes ?? "";
        UpdateHistoryPreview.Visibility = string.IsNullOrWhiteSpace(notes) ? Visibility.Collapsed : Visibility.Visible;
        UpdateHistoryBanner.Visibility = heading is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void PreviewUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (availableUpdate is { } update)
            ShowUpdateHistory($"バージョン {update.Version.ToString(3)} の更新内容",
                string.IsNullOrWhiteSpace(update.Notes) ? "このリリースには更新内容の記載がありません。" : update.Notes);
    }

    private async void InstallUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (exiting || updateInProgress || availableUpdate is null) return;
        updateInProgress = true;
        UpdateButton.IsEnabled = false;
        UpdateStatus.Text = "更新をダウンロードしています…";
        try
        {
            updatePreparation = availableUpdate.PrepareAsync(updateCancellation.Token);
            await updatePreparation;
        }
        catch (Exception ex)
        {
            if (exiting) return;
            Trace.TraceWarning("Phone-Mouse update: {0}", ex);
            UpdateStatus.Text = "更新を準備できませんでした。通信や保存先を確認して、もう一度お試しください。";
            UpdateButton.IsEnabled = true;
            return;
        }
        finally { updateInProgress = false; updatePreparation = null; }
        UpdateStatus.Text = "更新して再起動しています…";
        await ExitAsync();
    }

    private void CreateTray()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Phone-Mouseを表示", null, (_, _) => RestoreWindow());
        menu.Items.Add("設定", null, (_, _) => OpenSettingsFromTray());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("終了", null, OnTrayExit);
        tray = new NotifyIcon { Text = "Phone-Mouse - 未接続", ContextMenuStrip = menu };
        UpdateTrayIcon();
        tray.Visible = true;
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) RestoreWindow(); };
        trayAppearanceTimer.Tick += (_, _) => UpdateTrayIcon();
        trayAppearanceTimer.Start();
    }

    private async void OnTrayExit(object? sender, EventArgs e) => await ExitAsync();

    private void OpenSettingsFromTray()
    {
        RestoreWindow();
        ShowView("settings");
    }

    private async Task ExitAsync()
    {
        if (exiting) return;
        exiting = true;
        trayAppearanceTimer.Stop();

        // Keep the deadline armed until the process exits, including WPF teardown.
        shutdownDeadline = new System.Threading.Timer(
            _ => Environment.Exit(0), null, TimeSpan.FromSeconds(6), Timeout.InfiniteTimeSpan);
        try
        {
            updateCancellation.Cancel();
            Hide();
            if (lastHistoryConnectionState == true)
                ConnectionHistoryStore.Append(connectionHistory, new(DateTimeOffset.Now, "切断", "PCでPhone-Mouseを終了しました。"));
            if (tray is not null) tray.Visible = false;
            server.Updated -= OnServerUpdated;
            server.CursorLocateRequested -= OnCursorLocateRequested;
            cursorMarker?.Close();
            var shutdown = Task.Run(async () => await server.DisposeAsync());
            await Task.WhenAll(shutdown, updatePreparation ?? Task.CompletedTask).WaitAsync(TimeSpan.FromSeconds(3));
        }
        catch (Exception ex)
        {
            Trace.TraceError("Phone-Mouse shutdown: {0}", ex);
        }
        finally
        {
            System.Windows.Application.Current.Shutdown();
        }
    }

    private void OnCursorLocateRequested() => Dispatcher.BeginInvoke(() =>
    {
        if (!exiting) (cursorMarker ??= new CursorMarker()).ShowAtCursor();
    });

    private void OnServerUpdated(ServerUpdate update)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (exiting) return;
            UpdateConnectionActionsVisibility(update.Connected);
            RecordConnectionTransition(update);
            UrlText.Text = update.Url;
            AddressText.Text = Uri.TryCreate(update.Url, UriKind.Absolute, out var addressUri)
                ? addressUri.Authority
                : "接続先を確認できません";
            ConnectionHint.Text = update.Connected
                ? "接続中です。スマホを操作できます。"
                : update.IsError && !string.IsNullOrWhiteSpace(update.Notice)
                    ? update.Notice ?? "接続を開始できませんでした。ネットワーク設定を確認してください。"
                    : "スマホも同じWi-Fiに接続してください。VPNやゲストWi-Fiで届かない場合は、PCのQRを更新して読み直します。";
            ConnectionStageText.Text = update.Connected && update.SignalBars >= 0
                ? "③ 操作接続完了"
                : update.PhonePageOpened
                    ? "② スマホがページを開きました。操作接続を確認中です。"
                    : "① QRコード表示中。スマホで読み取ってください。";
            if (update.Qr.Length > 0)
            {
                using var ms = new MemoryStream(update.Qr);
                var bitmap = new BitmapImage(); bitmap.BeginInit(); bitmap.CacheOption = BitmapCacheOption.OnLoad; bitmap.StreamSource = ms; bitmap.EndInit(); bitmap.Freeze(); QrImage.Source = bitmap;
            }
            connected = update.Connected;
            var displayedBars = !update.Connected || update.SignalBars < 0 ? 3 : update.SignalBars;
            SignalBar1.Visibility = displayedBars >= 1 ? Visibility.Visible : Visibility.Collapsed;
            SignalBar2.Visibility = displayedBars >= 2 ? Visibility.Visible : Visibility.Collapsed;
            SignalBar3.Visibility = displayedBars >= 3 ? Visibility.Visible : Visibility.Collapsed;
            SignalSlash.Visibility = update.Connected ? Visibility.Collapsed : Visibility.Visible;
            var signalDescription = !update.Connected ? "通信状態：未接続" : update.SignalBars switch
            {
                < 0 => "通信状態：確認中",
                0 => "通信状態：非常に不安定",
                _ => $"通信状態：{displayedBars}本"
            };
            System.Windows.Automation.AutomationProperties.SetName(SignalIcon, signalDescription);
            SignalIcon.ToolTip = signalDescription;
            var dotColor = update.Connected ? System.Windows.Media.Color.FromRgb(55, 205, 125) : System.Windows.Media.Color.FromRgb(240, 82, 82);
            var textColor = update.Connected ? System.Windows.Media.Color.FromRgb(91, 224, 153) : System.Windows.Media.Color.FromRgb(248, 113, 113);
            StatusDot.Fill = new SolidColorBrush(dotColor);
            MenuStatusDot.Fill = new SolidColorBrush(dotColor);
            StatusText.Text = MenuStatusText.Text = update.Connected ? "接続中" : "未接続";
            StatusText.Foreground = MenuStatusText.Foreground = new SolidColorBrush(textColor);
            if (tray is not null)
            {
                UpdateTrayIcon();
                tray.Text = update.Connected ? "Phone-Mouse - 接続中" : "Phone-Mouse - 未接続";
            }
            if (update.Notice is not null && ShouldShowNotice(update))
                notifications.Show(update.IsError ? "Phone-Mouse - エラー" : "Phone-Mouse", update.Notice);
        });
    }

    private void RecordConnectionTransition(ServerUpdate update)
    {
        if (lastHistoryConnectionState is null && !update.Connected)
        {
            lastHistoryConnectionState = update.Connected;
            return;
        }

        if (lastHistoryConnectionState == update.Connected)
        {
            // A closed phone tab first enters the reconnect grace period, then expires later.
            // Record the final expiry even though the active socket was already closed.
            if (!update.Connected && update.IsDisconnectNotice && !string.IsNullOrWhiteSpace(update.Notice))
            {
                ConnectionHistoryStore.Append(connectionHistory, new(DateTimeOffset.Now, "切断", update.Notice));
                RefreshConnectionHistory();
            }
            return;
        }
        lastHistoryConnectionState = update.Connected;

        var isConnected = update.Connected;
        var eventName = isConnected ? "接続" : update.IsError ? "エラー" : update.ConnectionReason is not null ? "一時中断" : "切断";
        var reason = isConnected
            ? update.Notice ?? "スマホが接続しました。"
            : update.ConnectionReason ?? update.Notice ?? (update.IsError ? "接続中にエラーが発生しました。" : "スマホとの接続が終了しました。");
        ConnectionHistoryStore.Append(connectionHistory, new(DateTimeOffset.Now, eventName, reason));
        RefreshConnectionHistory();
    }

    private void RefreshConnectionHistory()
    {
        if (ConnectionHistoryPreview is null) return;
        var rows = ConnectionHistoryRow.Create(connectionHistory);
        var latest = rows.FirstOrDefault();
        ConnectionHistoryPreview.Text = latest is null
            ? "接続履歴はまだありません。接続・切断の時刻と理由がここに表示されます。"
            : string.Join("\n", new[] { $"{latest.Event}　{latest.TimeLabel}", latest.RelatedTimeLabel, latest.Reason }
                .Where(line => line is not null));
        ConnectionHistoryItems.ItemsSource = rows;
    }

    private void OpenConnectionHistory_Click(object sender, RoutedEventArgs e)
    {
        RefreshConnectionHistory();
        ConnectionHistoryOverlay.Visibility = Visibility.Visible;
        AnimateConnectionHistory(open: true);
    }

    private void CloseConnectionHistory_Click(object sender, RoutedEventArgs e) => AnimateConnectionHistory(open: false);

    private void AnimateConnectionHistory(bool open)
    {
        var duration = TimeSpan.FromMilliseconds(380);
        var easing = new QuadraticEase { EasingMode = EasingMode.EaseOut };
        var opacity = new DoubleAnimation(open ? 0 : 1, open ? 1 : 0, duration) { EasingFunction = easing };
        var scaleX = new DoubleAnimation(open ? 0.78 : 1, open ? 1 : 0.78, duration) { EasingFunction = easing };
        var scaleY = new DoubleAnimation(open ? 0.78 : 1, open ? 1 : 0.78, duration) { EasingFunction = easing };
        if (!open)
            opacity.Completed += (_, _) =>
            {
                ConnectionHistoryOverlay.Visibility = Visibility.Collapsed;
                ConnectionHistoryOverlay.Opacity = 0;
                ConnectionHistoryScale.ScaleX = ConnectionHistoryScale.ScaleY = 0.78;
            };
        ConnectionHistoryOverlay.BeginAnimation(OpacityProperty, opacity);
        ConnectionHistoryScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleX);
        ConnectionHistoryScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleY);
    }

    private void UpdateConnectionActionsVisibility(bool isConnected)
    {
        if (connectionActionsVisible == isConnected) return;
        connectionActionsVisible = isConnected;
        var extraWidth = PauseInputButton.Width + PauseInputButton.Margin.Left
            + DisconnectButton.Width + DisconnectButton.Margin.Left;
        var shift = extraWidth / 2;
        var duration = TimeSpan.FromMilliseconds(420);
        var easing = new QuadraticEase { EasingMode = EasingMode.EaseOut };

        if (isConnected)
        {
            PauseInputButton.BeginAnimation(UIElement.OpacityProperty, null);
            DisconnectButton.BeginAnimation(UIElement.OpacityProperty, null);
            ConnectionStatusTransform.BeginAnimation(TranslateTransform.XProperty, null);
            PauseInputButton.Visibility = Visibility.Visible;
            DisconnectButton.Visibility = Visibility.Visible;
            PauseInputButton.Opacity = 0;
            DisconnectButton.Opacity = 0;
            ConnectionStatusTransform.X = shift;
            ConnectionStatusRow.UpdateLayout();
            ConnectionStatusTransform.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(shift, 0, duration) { EasingFunction = easing });
            PauseInputButton.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(0, 1, duration) { EasingFunction = easing });
            DisconnectButton.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(0, 1, duration) { EasingFunction = easing });
            return;
        }

        if (inputPaused)
        {
            inputPaused = false;
            server.SetInputPaused(false);
            PauseInputButton.Content = "一時停止";
            PauseInputButton.ToolTip = "スマホからの操作を一時停止します";
        }

        var remainingFades = 2;
        EventHandler finishFade = (_, _) =>
        {
            if (--remainingFades > 0) return;
            PauseInputButton.BeginAnimation(UIElement.OpacityProperty, null);
            DisconnectButton.BeginAnimation(UIElement.OpacityProperty, null);
            ConnectionStatusTransform.BeginAnimation(TranslateTransform.XProperty, null);
            ConnectionStatusTransform.X = -shift;
            PauseInputButton.Visibility = Visibility.Collapsed;
            DisconnectButton.Visibility = Visibility.Collapsed;
            PauseInputButton.Opacity = 0;
            DisconnectButton.Opacity = 0;
            ConnectionStatusRow.UpdateLayout();
            ConnectionStatusTransform.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(-shift, 0, duration) { EasingFunction = easing });
        };
        var pauseFade = new DoubleAnimation(PauseInputButton.Opacity, 0, duration) { EasingFunction = easing };
        var disconnectFade = new DoubleAnimation(DisconnectButton.Opacity, 0, duration) { EasingFunction = easing };
        pauseFade.Completed += finishFade;
        disconnectFade.Completed += finishFade;
        PauseInputButton.BeginAnimation(UIElement.OpacityProperty, pauseFade);
        DisconnectButton.BeginAnimation(UIElement.OpacityProperty, disconnectFade);
    }

    private void PauseInput_Click(object sender, RoutedEventArgs e)
    {
        inputPaused = !inputPaused;
        server.SetInputPaused(inputPaused);
        PauseInputButton.Content = inputPaused ? "再開" : "一時停止";
        PauseInputButton.ToolTip = inputPaused ? "スマホからの操作を再開します" : "スマホからの操作を一時停止します";
    }

    private async void Disconnect_Click(object sender, RoutedEventArgs e)
    {
        DisconnectButton.IsEnabled = false;
        try { await server.RefreshAsync(); }
        catch (Exception ex)
        {
            Trace.TraceWarning("Phone-Mouse disconnect: {0}", ex);
            if (notifyError)
                notifications.Show("Phone-Mouse - エラー", $"切断できませんでした: {ex.Message}");
        }
        finally { if (!exiting) DisconnectButton.IsEnabled = true; }
    }

    private bool ShouldShowNotice(ServerUpdate update)
    {
        if (update.IsError) return notifyError;
        if (update.IsConnectionNotice) return notifyConnection;
        if (update.IsDisconnectNotice) return notifyDisconnect;
        return true;
    }

    private void UpdateTrayIcon()
    {
        if (tray is null || exiting) return;
        var appearance = (Connected: connected, White: UseWhiteTrayIcon(EstimateTrayBackground()));
        if (trayAppearance == appearance) return;
        var oldIcon = tray.Icon;
        tray.Icon = CreateStatusIcon(appearance.Connected, appearance.White);
        trayAppearance = appearance;
        oldIcon?.Dispose();
    }

    private static System.Drawing.Color EstimateTrayBackground()
    {
        if (SystemInformation.HighContrast) return System.Drawing.SystemColors.Control;
        const string personalize = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        if (Registry.GetValue(personalize, "SystemUsesLightTheme", 1) is not 0) return System.Drawing.Color.White;
        if (Registry.GetValue(personalize, "ColorPrevalence", 0) is 1 && DwmGetColorizationColor(out var accent, out _) == 0)
            return System.Drawing.Color.FromArgb(unchecked((int)(accent | 0xff000000u)));
        return System.Drawing.Color.FromArgb(32, 32, 32);
    }

    private static bool UseWhiteTrayIcon(System.Drawing.Color background)
    {
        static double Linear(byte value)
        {
            double channel = value / 255.0;
            return channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);
        }

        double luminance = 0.2126 * Linear(background.R) + 0.7152 * Linear(background.G) + 0.0722 * Linear(background.B);
        return 1.05 / (luminance + 0.05) > (luminance + 0.05) / 0.05;
    }

    private static Icon CreateStatusIcon(bool isConnected, bool white)
    {
        string color = white ? "light" : "dark";
        using var iconStream = typeof(MainWindow).Assembly.GetManifestResourceStream($"PhoneMouse.Desktop.assets.mouse-phone-tray-{color}.ico")
            ?? throw new InvalidOperationException("アプリアイコンを読み込めません。");
        using var source = new Icon(iconStream, SystemInformation.SmallIconSize);
        using var bitmap = source.ToBitmap();
        using (var graphics = Graphics.FromImage(bitmap))
        using (var dot = new System.Drawing.SolidBrush(isConnected ? System.Drawing.Color.LimeGreen : System.Drawing.Color.Red))
        using (var outline = new System.Drawing.Pen(System.Drawing.Color.White, 1.5f))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.ScaleTransform(bitmap.Width / 32f, bitmap.Height / 32f);
            graphics.FillEllipse(dot, 20, 20, 11, 11);
            graphics.DrawEllipse(outline, 20, 20, 11, 11);
        }
        var handle = bitmap.GetHicon();
        try { using var temporary = System.Drawing.Icon.FromHandle(handle); return (System.Drawing.Icon)temporary.Clone(); }
        finally { DestroyIcon(handle); }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetColorizationColor(out uint color, [MarshalAs(UnmanagedType.Bool)] out bool opaqueBlend);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(nint handle);

    private async void RefreshQr_Click(object sender, RoutedEventArgs e) => await server.RefreshAsync();
    private void CopyUrl_Click(object sender, RoutedEventArgs e) { if (!string.IsNullOrWhiteSpace(UrlText.Text)) { System.Windows.Clipboard.SetText(UrlText.Text); notifications.Show("Phone-Mouse", "URLをコピーしました"); } }
    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button b) return;
        var key = b.Tag?.ToString() ?? "home";
        if (key == "report")
        {
            SetMenuOpen(false);
            try
            {
                Process.Start(new ProcessStartInfo("https://github.com/nova-soft-jp/Phone-Mouse/issues/new?template=bug_report.yml") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                if (notifyError) notifications.Show("Phone-Mouse", $"報告フォームを開けませんでした: {ex.Message}");
            }
            return;
        }
        if (key == "updates") ShowUpdateHistory();
        else ShowView(key);
    }

    private void ShowView(string key)
    {
        if (key == "home" && hasUnseenUpdate)
            ClearUpdateAnnouncement();
        HomeView.Visibility = key == "home" ? Visibility.Visible : Visibility.Collapsed;
        HistoryView.Visibility = key == "updates" ? Visibility.Visible : Visibility.Collapsed;
        DetailView.Visibility = key is not ("home" or "settings" or "updates") ? Visibility.Visible : Visibility.Collapsed;
        SettingsView.Visibility = key == "settings" ? Visibility.Visible : Visibility.Collapsed;
        if (key is not ("home" or "settings" or "updates")) (DetailTitle.Text, DetailText.Text) = key switch
        {
            "guide" => ("接続ガイド", "1. PCとスマートフォンを同じWi-Fiに接続します。\n\n2. スマートフォンのカメラでホーム画面のQRコードを読み取り、表示されたURLを開きます。\n\n3. 接続中の表示になれば準備完了です。\n\n接続できない場合は、PCとスマートフォンが同じネットワークにいるか、WindowsのファイアウォールでPhone-Mouseが許可されているか確認してください。QRコードを更新すると古いリンクは使えなくなります。"),
            "controls" => ("スマートフォンでの操作", "1本指でなぞる：カーソル移動\n\n1本指でタップ：左クリック（すばやく2回でダブルクリック）\n\n2本指でタップ：右クリック\n\n2本指で上下に動かす：スクロール\n\n押したまま動かす：ドラッグ\n\n左右スワイプ：前／次のページ\n\n上部の入力欄：PCへ文字を送信"),
            "window" => ("ウィンドウと終了", "ウィンドウ右上の「×」を押すと通知領域に移動し、スマートフォンとの接続が続きます。再表示するには、タスクバー右下のPhone-Mouseアイコンをクリックします。\n\n完全に終了するときは、通知領域のPhone-Mouseアイコンを右クリックして「終了」を選びます。"),
            _ => ("接続できないとき", "・PCとスマートフォンが同じWi-Fiに接続されているか確認してください。\n\n・QRコードを更新した場合は、新しいQRコードを読み取ってください。\n\n・スマートフォン側で前の接続タブを閉じてから、もう一度QRコードを読み取ってください。\n\n・Windowsのファイアウォールが通信を止めていないか確認してください。")
        };
        SetMenuOpen(false);
    }

    private void ClearUpdateAnnouncement()
    {
        hasUnseenUpdate = false;
        unseenUpdateFromVersion = null;
        UpdateHistory.MarkUpdateSeen();
        FadeOutUpdateIndicator(MenuUpdateDot);
        FadeOutUpdateIndicator(UpdateNewBadge);
        RefreshUpdateHistory();
    }

    private static void FadeOutUpdateIndicator(UIElement element)
    {
        if (element.Visibility != Visibility.Visible) return;
        var animation = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(450));
        animation.Completed += (_, _) =>
        {
            element.Visibility = Visibility.Collapsed;
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = 1;
        };
        element.BeginAnimation(UIElement.OpacityProperty, animation);
    }

    private void MenuToggle_Click(object sender, RoutedEventArgs e) => SetMenuOpen(!menuOpen);
    private void MenuScrim_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e) => SetMenuOpen(false);
    private void SetMenuOpen(bool open)
    {
        if (menuOpen == open) return;
        menuOpen = open;
        var transform = (TranslateTransform)NavigationDrawer.RenderTransform;
        NavigationDrawer.IsHitTestVisible = open;
        if (open) { NavigationDrawer.Visibility = Visibility.Visible; MenuScrim.Visibility = Visibility.Visible; }
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        transform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(open ? 0 : -280, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
        var scrimAnimation = new DoubleAnimation(open ? 0.42 : 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease };
        scrimAnimation.Completed += (_, _) => { if (!open) { NavigationDrawer.Visibility = Visibility.Collapsed; MenuScrim.Visibility = Visibility.Collapsed; } };
        MenuScrim.BeginAnimation(OpacityProperty, scrimAnimation);
    }

    private void DarkTheme_Click(object sender, RoutedEventArgs e) => ApplyTheme(true, true);
    private void LightTheme_Click(object sender, RoutedEventArgs e) => ApplyTheme(false, true);
    private void ApplyTheme(bool dark, bool save)
    {
        darkTheme = dark;
        AppTitleBar.ApplicationTheme = dark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        SetBrush("AppBackground", dark ? "#101318" : "#FFFFFF");
        SetBrush("SidebarBackground", dark ? "#151A21" : "#FFFFFF");
        SetBrush("PanelBackground", dark ? "#171D25" : "#F3F5F8");
        SetBrush("ChangedSettingBackground", dark ? "#293240" : "#E3EAF5");
        SetBrush("PanelBorder", dark ? "#2B3440" : "#D5DCE5");
        SetBrush("MainText", dark ? "#E9EDF4" : "#202833");
        SetBrush("SecondaryText", dark ? "#AAB4C2" : "#586575");
        SetBrush("ButtonSurface", dark ? "#252B34" : "#FFFFFF");
        SetBrush("ButtonHoverSurface", dark ? "#343D49" : "#EEF1F5");
        SetBrush("ButtonText", dark ? "#F5F7FA" : "#202833");
        SetBrush("AccentSurface", dark ? "#C98BE3" : "#B76CD1");
        SetBrush("AccentHoverSurface", dark ? "#D6A5EA" : "#A95DC5");
        SetBrush("AccentText", "#24152B");
        ThemeStatus.Text = dark ? "現在：ダーク" : "現在：ライト";
        DarkThemeButton.IsEnabled = !dark;
        LightThemeButton.IsEnabled = dark;
        if (save) try { Directory.CreateDirectory(Path.GetDirectoryName(ThemePath)!); File.WriteAllText(ThemePath, dark ? "dark" : "light"); } catch { }
    }
    private static void SetBrush(string key, string color) => System.Windows.Application.Current.Resources[key] = new SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(color));
    private string ThemePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhoneMouse", "ui-theme.txt");
    private void LoadThemePreference() { try { darkTheme = !File.Exists(ThemePath) || File.ReadAllText(ThemePath).Trim() != "light"; } catch { darkTheme = true; } }
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "Phone-Mouse";
    private static bool IsAutoStartEnabled()
    {
        try { using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath); return key?.GetValue(RunValueName) is not null; }
        catch { return false; }
    }
    private void AutoStart_Changed(object sender, RoutedEventArgs e)
    {
        if (loadingStartupOption) return;
        var enabled = AutoStartCheck.IsChecked == true;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, true);
            if (key is null) throw new InvalidOperationException("自動起動の設定を保存できませんでした。");
            if (enabled)
            {
                var executable = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
                if (string.IsNullOrWhiteSpace(executable)) throw new InvalidOperationException("アプリの場所を確認できませんでした。");
                key.SetValue(RunValueName, $"\"{executable}\"");
                AutoStartStatus.Text = "WindowsにサインインしたときにPhone-Mouseを起動します。";
            }
            else
            {
                key.DeleteValue(RunValueName, false);
                AutoStartStatus.Text = "PC起動時の自動起動はオフです。";
            }
            HighlightChangedSetting(sender);
        }
        catch (Exception ex)
        {
            loadingStartupOption = true;
            AutoStartCheck.IsChecked = !enabled;
            loadingStartupOption = false;
            AutoStartStatus.Text = $"設定を保存できませんでした: {ex.Message}";
        }
    }

    private string NotificationPreferencesPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhoneMouse", "notifications.json");
    private void LoadNotificationPreferences()
    {
        try
        {
            if (!File.Exists(NotificationPreferencesPath)) return;
            using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(NotificationPreferencesPath));
            var root = document.RootElement;
            if (root.TryGetProperty("connection", out var connection)) notifyConnection = connection.GetBoolean();
            if (root.TryGetProperty("disconnect", out var disconnect)) notifyDisconnect = disconnect.GetBoolean();
            if (root.TryGetProperty("error", out var error)) notifyError = error.GetBoolean();
        }
        catch { }
    }

    private void NotificationPreference_Changed(object sender, RoutedEventArgs e)
    {
        if (loadingNotificationPreferences) return;
        notifyConnection = NotifyConnectionCheck.IsChecked == true;
        notifyDisconnect = NotifyDisconnectCheck.IsChecked == true;
        notifyError = NotifyErrorCheck.IsChecked == true;
        HighlightChangedSetting(sender);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(NotificationPreferencesPath)!);
            var preferences = new { connection = notifyConnection, disconnect = notifyDisconnect, error = notifyError };
            File.WriteAllText(NotificationPreferencesPath, System.Text.Json.JsonSerializer.Serialize(preferences));
        }
        catch (Exception ex)
        {
            if (notifyError) notifications.Show("Phone-Mouse", $"通知設定を保存できませんでした: {ex.Message}");
        }
    }

    private void HighlightChangedSetting(object sender)
    {
        if (sender is not System.Windows.Controls.CheckBox { Parent: System.Windows.Controls.Border row }) return;
        lastChangedSetting?.ClearValue(System.Windows.Controls.Border.BackgroundProperty);
        row.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "ChangedSettingBackground");
        lastChangedSetting = row;
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (exiting)
        {
            if (tray is not null)
            {
                var icon = tray.Icon;
                tray.Dispose();
                icon?.Dispose();
            }
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            return;
        }

        e.Cancel = true;
        Hide();
    }
    private void RestoreWindow() { if (exiting) return; Show(); WindowState = WindowState.Normal; Activate(); }
    private void OnDisplayChanged(object? sender, EventArgs e) { }
}
