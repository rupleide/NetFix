using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using NetFix.Services;

using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Application    = System.Windows.Application;
using Color          = System.Windows.Media.Color;
using Cursors        = System.Windows.Input.Cursors;
using Button         = System.Windows.Controls.Button;

namespace NetFix;

public partial class TrayPopup : Window
{
    private static readonly SolidColorBrush _brushGreen = Frozen(NetFix.Services.ThemeService.Rgb(0x22, 0xC5, 0x5E));
    private static readonly SolidColorBrush _brushYellow = Frozen(NetFix.Services.ThemeService.Rgb(0xEA, 0xB3, 0x08));
    private static readonly SolidColorBrush _brushRed = Frozen(NetFix.Services.ThemeService.Rgb(0xEF, 0x44, 0x44));
    private static readonly SolidColorBrush _brushGray = Frozen(NetFix.Services.ThemeService.Rgb(0xA1, 0xA1, 0xAA));
    private static readonly SolidColorBrush _brushText = Frozen(NetFix.Services.ThemeService.Rgb(0xF4, 0xF4, 0xF5));
    private static readonly SolidColorBrush _brushTransparent = Frozen(Colors.Transparent);

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private const double LightShadowOpacity = 0.28;

    public static DateTime LastClosedTime { get; private set; }

    private static readonly TimeSpan StatusRefreshInterval = TimeSpan.FromMilliseconds(700);
    private readonly DispatcherTimer _statusTimer = new() { Interval = StatusRefreshInterval };

    public TrayPopup()
    {
        InitializeComponent();
        NetFix.Controls.WindowEnter.Attach(this, Shell, withSound: false);

        VersionRun.Text = " " + AppVersion.Display;
        if (ThemeService.IsLight) ShellShadow.Opacity = LightShadowOpacity;

        Deactivated += (_, _) => SafeClose();

        Loaded += OnLoaded;
        _statusTimer.Tick += (_, _) => UpdateStatus();
    }

    protected override void OnClosed(EventArgs e)
    {
        LastClosedTime = DateTime.UtcNow;
        _statusTimer.Stop();
        base.OnClosed(e);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Controls.CardGlow.Attach(Shell, this, Controls.CardGlow.SurfacePeak);
        UpdateStatus();
        _statusTimer.Start();
        await UpdatePingAsync();
        await UpdateDnsSectionAsync();
    }

    private void SafeClose()
    {
        if (!IsMouseOver)
            Dispatcher.BeginInvoke(Close);
    }


    private void UpdateStatus()
    {
        var s = DiagnosticsEngine.CheckAppStatus();
        var main = Application.Current.MainWindow as MainWindow;
        bool bypassBusy = main is { IsBypassBusy: true };
        bool zapretSwitching = main is { IsZapretSwitching: true };
        bool tgWsSwitching = main is { IsTgWsSwitching: true };
        RefreshServiceRow(s.ZapretRunning, zapretSwitching, bypassBusy, ZapretSwitch, ZapretDot, ZapretStatus, ZapretGlow);
        RefreshServiceRow(s.TgWsProxyRunning, tgWsSwitching, bypassBusy, TgWsSwitch, TgWsDot, TgWsStatus, TgWsGlow);
        bool busy = bypassBusy || zapretSwitching || tgWsSwitching;
        RestartAllBtn.IsEnabled = !busy;
        StopAllBtn.IsEnabled = !busy && (s.ZapretRunning || s.TgWsProxyRunning);
    }

    private static void RefreshServiceRow(bool running, bool switching, bool bypassBusy, Button toggle,
        System.Windows.Shapes.Ellipse dot, TextBlock status, Controls.SideGlow glow)
    {
        if (switching && !toggle.IsEnabled && status.Text.EndsWith('…')) return;

        ApplyServiceState(running, toggle, dot, status);
        glow.SetActive(running);
        toggle.IsEnabled = !switching && !bypassBusy;
    }

    private static void ApplyServiceState(bool running, Button toggle, System.Windows.Shapes.Ellipse dot, TextBlock status)
    {
        toggle.Tag = running ? "On" : "Off";
        toggle.IsEnabled = true;
        dot.Fill = running ? _brushGreen : _brushGray;
        status.Text = running ? "Работает" : "Выключен";
        status.Foreground = running ? _brushGreen : _brushGray;
    }

    private static void ShowBusy(Button toggle, System.Windows.Shapes.Ellipse dot, TextBlock status, bool starting)
    {
        toggle.IsEnabled = false;
        toggle.Tag = starting ? "On" : "Off";
        dot.Fill = _brushYellow;
        status.Text = starting ? "Запускаю…" : "Останавливаю…";
        status.Foreground = _brushYellow;
    }

    private async Task UpdatePingAsync()
    {
        try
        {
            if (MainWindow.LastLatencyMs is long last) ShowPing(last);
            ShowPing(await Task.Run(MainWindow.MeasureLatencyAsync));
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Трей: задержка не измерена: {ex.Message}");
            ShowPing(null);
        }
    }

    private void ShowPing(long? latency)
    {
        PingValue.Text = latency is long value ? $"{value} мс" : "- мс";
        PingValue.Foreground = latency >= 100 ? _brushYellow : _brushGray;
    }


    private async Task UpdateDnsSectionAsync()
    {
        try
        {
            var settings = SettingsService.Load();
            if (!settings.EffectiveQuickDnsInTray)
            {
                DnsSection.Visibility = Visibility.Collapsed;
                return;
            }

            DnsSection.Visibility = Visibility.Visible;
            var (activeName, isDhcp, configuredDns) = await Task.Run(() =>
            {
                var dnsSettings = DnsManagerService.GetPhysicalDnsSettings();
                var name = DnsManagerService.DetectActiveDnsName(settings);
                return (name, dnsSettings.IsDhcp, dnsSettings.ConfiguredDns);
            });

            CurrentDnsLabel.Text = activeName;
            PopulateDnsServersList(isDhcp, configuredDns, settings);
        }
        catch
        {
            DnsSection.Visibility = Visibility.Collapsed;
        }
    }

    private void PopulateDnsServersList(bool isDhcp, List<string> configuredDns, Models.AppSettings settings)
    {
        DnsServersList.Children.Clear();
        var allServers = DnsManagerService.GetAllServers(settings);

        foreach (var server in allServers)
        {
            bool isActive = server.Primary == "dhcp"
                ? (isDhcp || configuredDns.Count == 0)
                : (!isDhcp && configuredDns.Contains(server.Primary));

            var itemBorder = new Border
            {
                Background = _brushTransparent,
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 1, 0, 1),
                Cursor = Cursors.Hand,
                Tag = server
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleBlock = new TextBlock
            {
                Text = server.Name,
                Foreground = isActive ? _brushGreen : _brushText,
                FontSize = 12.5,
                FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };

            var mark = new Viewbox
            {
                Width = 13,
                Height = 13,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 0),
                Visibility = isActive ? Visibility.Visible : Visibility.Collapsed,
                Child = new System.Windows.Shapes.Path
                {
                    Data = (Geometry)System.Windows.Application.Current.FindResource("LucideCheck"),
                    Width = 24,
                    Height = 24,
                    Stroke = _brushGreen,
                    StrokeThickness = 2,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round
                }
            };

            Grid.SetColumn(titleBlock, 0);
            Grid.SetColumn(mark, 1);
            grid.Children.Add(titleBlock);
            grid.Children.Add(mark);
            var row = new Grid();
            if (isActive)
            {
                var glow = new Controls.SideGlow { Margin = new Thickness(-10, -7, -10, -7), Tint = Controls.SideGlow.Running };
                glow.Loaded += (_, _) => glow.SetActive(true);
                row.Children.Add(glow);
            }
            row.Children.Add(grid);
            itemBorder.Child = row;

            var hoverBrush = new SolidColorBrush(NetFix.Services.ThemeService.Argb(0, 0xFF, 0xFF, 0xFF));
            if (!isActive) itemBorder.Background = hoverBrush;
            itemBorder.MouseEnter += (_, _) =>
            {
                if (!isActive) hoverBrush.BeginAnimation(SolidColorBrush.ColorProperty,
                    new System.Windows.Media.Animation.ColorAnimation(NetFix.Services.ThemeService.Argb(0x14, 0xFF, 0xFF, 0xFF), TimeSpan.FromMilliseconds(75)));
            };
            itemBorder.MouseLeave += (_, _) =>
            {
                if (!isActive) hoverBrush.BeginAnimation(SolidColorBrush.ColorProperty,
                    new System.Windows.Media.Animation.ColorAnimation(NetFix.Services.ThemeService.Argb(0, 0xFF, 0xFF, 0xFF), TimeSpan.FromMilliseconds(100)));
            };

            SoundService.Wire(itemBorder, UIElement.MouseLeftButtonUpEvent);
            itemBorder.MouseLeftButtonUp += async (s, e) =>
            {
                e.Handled = true;
                itemBorder.IsHitTestVisible = false;
                titleBlock.Text = "Применение...";

                var applied = await DnsManagerService.ApplyCheckedAsync(server);
                bool ok = applied.Applied;
                if (!ok) Console.WriteLine($"Трей: DNS {server.Name} не применён: {applied.Message}");
                await Task.Delay(300);

                await UpdateDnsSectionAsync();
                AnimateDnsList(false);

                if (Application.Current.MainWindow is MainWindow mainWin)
                {
                    mainWin.Dispatcher.Invoke(() => mainWin.RefreshDnsServersList());
                }
            };

            DnsServersList.Children.Add(itemBorder);
        }
    }

    private bool _isDnsAnimating;

    private void AnimateDnsList(bool expand)
    {
        if (_isDnsAnimating) return;
        _isDnsAnimating = true;

        double bottom = Top + ActualHeight;

        if (expand)
        {
            DnsServersScroll.Visibility = Visibility.Visible;
            DnsServersScroll.Height = 0;
            TurnDnsChevron(180);

            DnsServersList.Measure(new System.Windows.Size(230, double.PositiveInfinity));
            double targetH = Math.Min(Math.Max(DnsServersList.DesiredSize.Height + 4, 36), 180);

            var anim = new DoubleAnimation(0, targetH, new Duration(TimeSpan.FromMilliseconds(200)))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };

            EventHandler? renderHandler = null;
            renderHandler = (s, e) =>
            {
                Top = bottom - ActualHeight;
            };
            CompositionTarget.Rendering += renderHandler;

            anim.Completed += (s, e) =>
            {
                CompositionTarget.Rendering -= renderHandler;
                DnsServersScroll.BeginAnimation(HeightProperty, null);
                DnsServersScroll.Height = double.NaN;
                DnsServersScroll.MaxHeight = 180;
                UpdateLayout();
                Top = bottom - ActualHeight;
                _isDnsAnimating = false;
            };

            DnsServersScroll.BeginAnimation(HeightProperty, anim);
        }
        else
        {
            TurnDnsChevron(0);
            double currentH = DnsServersScroll.ActualHeight;

            var anim = new DoubleAnimation(currentH, 0, new Duration(TimeSpan.FromMilliseconds(160)))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };

            EventHandler? renderHandler = null;
            renderHandler = (s, e) =>
            {
                Top = bottom - ActualHeight;
            };
            CompositionTarget.Rendering += renderHandler;

            anim.Completed += (s, e) =>
            {
                CompositionTarget.Rendering -= renderHandler;
                DnsServersScroll.BeginAnimation(HeightProperty, null);
                DnsServersScroll.Visibility = Visibility.Collapsed;
                DnsServersScroll.Height = double.NaN;
                UpdateLayout();
                Top = bottom - ActualHeight;
                _isDnsAnimating = false;
            };

            DnsServersScroll.BeginAnimation(HeightProperty, anim);
        }
    }

    private void TurnDnsChevron(double angle)
    {
        DnsChevronTurn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(angle, TimeSpan.FromMilliseconds(200))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
    }

    private void DnsToggleBtn_Click(object s, RoutedEventArgs e)
    {
        e.Handled = true;
        bool isShown = DnsServersScroll.Visibility == Visibility.Visible && DnsServersScroll.ActualHeight > 5;
        AnimateDnsList(!isShown);
    }

    private async void ZapretSwitch_Click(object s, RoutedEventArgs e)
    {
        var main = Application.Current.MainWindow as MainWindow;
        if (ZapretSwitchService.IsSwitching || main is { IsZapretSwitching: true } || main is { IsBypassBusy: true }) return;

        var running = DiagnosticsEngine.CheckAppStatus().ZapretRunning;
        ShowBusy(ZapretSwitch, ZapretDot, ZapretStatus, starting: !running);
        ZapretGlow.SetActive(false);
        ServiceDebugLog.Write("tray", $"Zapret: КЛИК в трее, факт winws={(running ? "запущен" : "нет")} → {(running ? "останавливаю" : "запускаю")}");
        main?.BeginTrayZapretOperation(stopping: running);
        try
        {
            await ToggleZapretAsync(running, main);
        }
        catch (Exception ex)
        {
            ServiceDebugLog.Write("tray", $"Zapret: исключение {ex.GetType().Name}: {ex.Message}");
            main?.ReportAction($"Zapret: {ex.Message}", "error");
        }
        finally
        {
            main?.EndTrayZapretOperation();
        }

        ServiceDebugLog.Write("tray", $"Zapret: операция в трее завершена, winws={(ZapretServiceController.IsWinwsRunning() ? "запущен" : "нет")}");
        UpdateStatus();
    }

    private static async Task ToggleZapretAsync(bool running, MainWindow? main)
    {
        if (running)
        {
            main?.ReportAction("Выключаю Zapret…", "info");
            bool stopped = await ZapretServiceController.StopAsync();
            if (stopped) NetFix.Services.SoundService.PlayPowerOff();
            else NetFix.Services.SoundService.PlayFinal(success: false);
            main?.ReportAction(stopped ? "Zapret выключен" : "Не удалось остановить Zapret", stopped ? "ok" : "warn");
        }
        else
        {
            var settings = SettingsService.Load();
            if (!string.IsNullOrEmpty(settings.ZapretPath) && System.IO.File.Exists(settings.ZapretPath))
            {
                var cache = ZapretConfigService.LoadCache();
                if (cache?.CurrentConfig is { Length: > 0 })
                {
                    main?.ReportAction("Запускаю Zapret…", "info");
                    bool started = await ZapretConfigService.ApplyConfigAsync(settings.ZapretPath, cache.CurrentConfig);
                    main?.ReportAction(started ? "Zapret запущен" : AdminRights.ZapretStartFailedText, started ? "ok" : "error");
                }
                else
                {
                    main?.ReportAction("Стратегия Zapret не выбрана, открываю выбор стратегии", "warn");
                    main?.OpenStrategyPickerFromTray();
                }
            }
        }
    }

    private async void TgWsSwitch_Click(object s, RoutedEventArgs e)
    {
        var mainWindow = Application.Current.MainWindow as MainWindow;
        if (mainWindow is { IsTgWsSwitching: true } || mainWindow is { IsBypassBusy: true }) return;

        var running = DiagnosticsEngine.CheckAppStatus().TgWsProxyRunning;
        ShowBusy(TgWsSwitch, TgWsDot, TgWsStatus, starting: !running);
        TgWsGlow.SetActive(false);
        mainWindow?.BeginTrayTgWsOperation(stopping: running);
        try
        {
            await ToggleTgWsProxyAsync(running, mainWindow);
        }
        catch (Exception ex)
        {
            ServiceDebugLog.Write("tray", $"TgWsProxy: исключение {ex.GetType().Name}: {ex.Message}");
            mainWindow?.ReportAction($"TgWsProxy: {ex.Message}", "error");
        }
        finally
        {
            mainWindow?.EndTrayTgWsOperation();
        }

        UpdateStatus();
    }

    private static async Task ToggleTgWsProxyAsync(bool running, MainWindow? mainWindow)
    {
        if (running)
        {
            mainWindow?.ReportAction("Выключаю TgWsProxy…", "info");
            foreach (var p in Process.GetProcessesByName("TgWsProxy"))
            {
                try { p.Kill(); }
                catch (Exception ex) { ServiceDebugLog.Write("tray", $"TgWsProxy: PID {p.Id} не завершён: {ex.Message}"); }
                finally { p.Dispose(); }
            }
            await Task.Delay(500);
            bool stillRunning = DiagnosticsEngine.CheckAppStatus().TgWsProxyRunning;
            if (!stillRunning) NetFix.Services.SoundService.PlayPowerOff();
            else NetFix.Services.SoundService.PlayFinal(success: false);
            mainWindow?.ReportAction(stillRunning ? "Не удалось остановить TgWsProxy" : "TgWsProxy выключен", stillRunning ? "warn" : "ok");
        }
        else
        {
            var settings = SettingsService.Load();
            if (string.IsNullOrEmpty(settings.TgWsProxyPath) || !System.IO.File.Exists(settings.TgWsProxyPath))
            {
                mainWindow?.ReportAction("Файл TgWsProxy не найден. Проверьте путь в настройках.", "error");
                return;
            }

            mainWindow?.ReportAction("Запускаю TgWsProxy…", "info");
            NetFix.Services.UserLauncher.Open(settings.TgWsProxyPath);
            await Task.Delay(1000);
            bool started = DiagnosticsEngine.CheckAppStatus().TgWsProxyRunning;
            mainWindow?.ReportAction(started ? "TgWsProxy запущен" : "TgWsProxy пока не запустился", started ? "ok" : "warn");
        }
    }


    private void RestartAllBtn_Click(object s, RoutedEventArgs e)
    {
        Close();
        (Application.Current.MainWindow as MainWindow)?.RestartAllFromTray();
    }

    private void StopAllBtn_Click(object s, RoutedEventArgs e)
    {
        Close();
        (Application.Current.MainWindow as MainWindow)?.StopAllFromTray();
    }

    private void ConfigBtn_Click(object s, RoutedEventArgs e)
    {
        Close();
        Application.Current.Dispatcher.BeginInvoke(() =>
        {
            var main = Application.Current.MainWindow as MainWindow;
            if (main == null) return;
            main.ShowFromTray();
            var settings = SettingsService.Load();
            if (!string.IsNullOrEmpty(settings.ZapretPath) && System.IO.File.Exists(settings.ZapretPath))
            {
                var w = new Views.ZapretConfigWindow(settings.ZapretPath, testMode: false) { Owner = main };
                w.ShowDialog();
            }
        });
    }

    private void OpenBtn_Click(object s, RoutedEventArgs e)
    {
        Close();
        Application.Current.Dispatcher.BeginInvoke(() =>
            (Application.Current.MainWindow as MainWindow)?.ShowFromTray());
    }

    private void ExitBtn_Click(object s, RoutedEventArgs e)
    {
        Close();
        (Application.Current.MainWindow as MainWindow)?.ForceExit();
    }
}
