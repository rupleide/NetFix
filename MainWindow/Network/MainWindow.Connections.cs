using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using System.Windows.Threading;
using NetFix.Models;
using NetFix.Services;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using Clipboard = System.Windows.Clipboard;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Image = System.Windows.Controls.Image;
using Orientation = System.Windows.Controls.Orientation;
using Path = System.IO.Path;

namespace NetFix;

public partial class MainWindow
{
    private const int ConnMaxRows = 150;

    private readonly object _connAnalysisLock = new();
    private bool _connSystemMode;
    private string _connFilter = "all";
    private bool _connShowLocal;
    private bool _connRefreshing;
    private int _connTick;
    private string _connSignature = "";
    private readonly HashSet<string> _connExpanded = [];
    private readonly Dictionary<string, string> _connActionNotes = [];
    private List<ConnectionDetailModel> _connLast = [];
    private string _connPrimaryKey = "";
    private ConnectionSummaryModel _connLastSummary = new();

    private void StartConnectionAnalysis()
    {
        lock (_connAnalysisLock)
        {
            if (_connAnalysisActive) return;
            _connAnalysisActive = true;
            ConnectionAnalysisService.ZapretDirectory = GetZapretDirectoryPath();

            try
            {
                _dnsEtwMonitor ??= new DnsEtwMonitor();
                _dnsEtwMonitor.Start();
            }
            catch (Exception ex)
            {
                UiLog($"Анализ соединений: ETW не запустился: {ex.Message}");
            }

            _connAnalysisTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(1500), DispatcherPriority.Background, (_, _) => RefreshConnections(), Dispatcher);
            _connAnalysisTimer.Start();
        }

        _connSignature = "";
        MoveSegmentThumb(ConnModeThumb, ConnModeThumbShift, _connSystemMode ? 1 : 0);
        ApplyConnMode();
        LoadConnProcesses();
    }

    private void StopConnectionAnalysis()
    {
        lock (_connAnalysisLock)
        {
            if (!_connAnalysisActive && _dnsEtwMonitor is null && _connAnalysisTimer is null) return;
            _connAnalysisActive = false;
            _connAnalysisTimer?.Stop();
            ConnectionAnalysisService.ResetCpuHistory();
            try
            {
                _dnsEtwMonitor?.Stop();
                _dnsEtwMonitor?.Dispose();
            }
            catch (Exception ex)
            {
                UiLog($"Анализ соединений: ошибка остановки ETW: {ex.Message}");
            }
            _dnsEtwMonitor = null;
        }
        SetConnPicker(false, animate: false);
    }

    private void ConnMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string tag) return;
        HideSegmentHover(btn);
        bool system = tag == "1";
        if (system == _connSystemMode) return;
        _connSystemMode = system;
        MoveSegmentThumb(ConnModeThumb, ConnModeThumbShift, system ? 1 : 0);
        ApplyConnMode();
        _connSignature = "";
        RefreshConnections();
    }

    private void ApplyConnMode()
    {
        if (_connPickerOpen) SetConnPicker(false, animate: false);
        ConnAppPickerHost.Visibility = _connSystemMode ? Visibility.Collapsed : Visibility.Visible;
        ConnAppContent.Visibility = _connSystemMode ? Visibility.Collapsed : Visibility.Visible;
        ConnSystemContent.Visibility = _connSystemMode ? Visibility.Visible : Visibility.Collapsed;
        PlayEnterAnimation(_connSystemMode ? ConnSystemContent : ConnAppContent, 10, 0.26);
    }

    private void LoadConnProcesses()
    {
        Task.Run(() =>
        {
            List<ProcessItemModel> procs;
            try
            {
                procs = ConnectionAnalysisService.GetRunningProcesses();
            }
            catch (Exception ex)
            {
                UiLog($"Анализ соединений: список процессов: {ex.Message}");
                return;
            }
            Dispatcher.Invoke(() =>
            {
                if (!_connAnalysisActive) return;
                _allProcesses = procs;
                if (_selectedConnApp is not null)
                {
                    var same = procs.FirstOrDefault(p => p.AppKey == _selectedConnApp.AppKey && p.AppName == _selectedConnApp.AppName);
                    if (same is not null) _selectedConnApp = same;
                }
                _selectedConnApp ??= procs.Where(p => p.IsCommonApp).OrderByDescending(p => p.ConnectionCount).FirstOrDefault()
                    ?? procs.OrderByDescending(p => p.ConnectionCount).FirstOrDefault();
                UpdateConnPickerHeader();
                if (_connPickerOpen) BuildConnAppList(ConnAppSearchBox.Text.Trim());
                RefreshConnections();
            });
        });
    }

    private void UpdateConnPickerHeader()
    {
        var app = _selectedConnApp;
        ConnAppIcon.Source = app?.Icon;
        ConnAppName.Text = app?.DisplayName ?? "Нет приложений с сетью";
        ConnAppMeta.Text = app is null
            ? "Откройте программу, которая выходит в интернет"
            : $"{ConnCount(app.ConnectionCount)} · {app.ProcessIds.Count} {Plural(app.ProcessIds.Count, "процесс", "процесса", "процессов")}";
    }

    private bool _connPickerOpen;

    private void ConnAppPicker_Click(object sender, RoutedEventArgs e) => SetConnPicker(!_connPickerOpen, animate: true);

    private void SetConnPicker(bool open, bool animate)
    {
        if (_connPickerOpen == open && animate) return;
        _connPickerOpen = open;
        if (open)
        {
            ConnAppSearchBox.Text = "";
            BuildConnAppList("");
            ConnPickerOverlay.Visibility = Visibility.Visible;
            ConnPickerScrim.Visibility = Visibility.Visible;
            AttachConnPicker(true);
        }

        var duration = TimeSpan.FromSeconds(animate ? (open ? 0.3 : 0.24) : 0);
        AnimateExpander(ConnAppListHost, open, animate);
        var fade = new DoubleAnimation(open ? 1 : 0, duration) { EasingFunction = new SineEase { EasingMode = open ? EasingMode.EaseOut : EasingMode.EaseIn } };
        if (!open)
            fade.Completed += (_, _) =>
            {
                if (_connPickerOpen) return;
                ConnPickerOverlay.Visibility = Visibility.Collapsed;
                ConnPickerScrim.Visibility = Visibility.Collapsed;
                AttachConnPicker(false);
            };
        ConnPickerScrim.BeginAnimation(OpacityProperty, fade);

        var turn = new DoubleAnimationUsingKeyFrames();
        turn.KeyFrames.Add(new SplineDoubleKeyFrame(open ? 180 : 0, KeyTime.FromTimeSpan(duration), PanelOpenSpline));
        ConnAppChevronTurn.BeginAnimation(RotateTransform.AngleProperty, turn);
        if (open)
            Dispatcher.BeginInvoke(() => ConnAppSearchBox.Focus(), DispatcherPriority.Input);
    }

    private void AttachConnPicker(bool attached)
    {
        ConnAppPickerHost.CornerRadius = attached ? new CornerRadius(20, 20, 0, 0) : new CornerRadius(20);
        ConnAppPickerHost.Background = attached ? new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x1D, 0x1D, 0x1D)) : (Brush)FindResource("BrushSurface");
        System.Windows.Controls.Panel.SetZIndex(ConnAppPickerHost, attached ? 7 : 0);
    }

    private void ConnPickerScrim_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e) => SetConnPicker(false, animate: true);

    private void ConnAppSearchBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Escape) return;
        SetConnPicker(false, animate: true);
        e.Handled = true;
    }

    private void ConnAppSearchClearBtn_Click(object sender, RoutedEventArgs e)
    {
        ConnAppSearchBox.Text = "";
        ConnAppSearchBox.Focus();
    }

    private void ConnAppSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        ConnAppSearchPlaceholder.Visibility = ConnAppSearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ConnAppSearchClearBtn.Visibility = ConnAppSearchBox.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        BuildConnAppList(ConnAppSearchBox.Text.Trim());
    }

    private void BuildConnAppList(string filter)
    {
        ConnAppList.Children.Clear();
        var list = _allProcesses
            .Where(p => filter.Length == 0
                || p.DisplayName.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || p.AppName.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || p.WindowTitle.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || p.ProcessIds.Any(id => id.ToString().Contains(filter, StringComparison.Ordinal)))
            .OrderByDescending(p => p.IsCommonApp)
            .ThenByDescending(p => p.ConnectionCount)
            .ToList();

        if (list.Count == 0)
        {
            ConnAppList.Children.Add(ConnNote("Ничего не нашлось"));
            return;
        }

        foreach (var app in list)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(new Image { Source = app.Icon, Width = 20, Height = 20, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center });
            var name = FaqText(app.DisplayName, 13.5, primary: true);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.TextWrapping = TextWrapping.NoWrap;
            name.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(name, 1);
            grid.Children.Add(name);
            var count = FaqText(ConnCount(app.ConnectionCount), 12, primary: false);
            count.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(count, 2);
            grid.Children.Add(count);

            var row = new Button { Style = (Style)FindResource("FaqRowButton"), Content = grid, MinHeight = 40, Padding = new Thickness(10, 6, 10, 6) };
            var picked = app;
            WindowChrome.SetIsHitTestVisibleInChrome(row, true);
            row.Click += (_, _) =>
            {
                SetConnPicker(false, animate: true);
                if (_selectedConnApp?.AppKey == picked.AppKey) return;
                _selectedConnApp = picked;
                _connExpanded.Clear();
                _connFilter = "all";
                _connSignature = "";
                UpdateConnPickerHeader();
                RefreshConnections();
                PlayEnterAnimation(ConnAppContent, 10, 0.26);
            };
            ConnAppList.Children.Add(row);
        }
    }

    private void RefreshConnections()
    {
        if (!_connAnalysisActive || !DiagConnectionScreen.IsVisible || _connRefreshing) return;
        _connTick++;
        if (_connTick % 8 == 0) LoadConnProcesses();

        _connRefreshing = true;
        int tgWsPort = TgWsProxySettingsService.GetPort();
        string strategy = ZapretConfigService.LoadCache()?.CurrentConfig ?? "";

        if (_connSystemMode)
        {
            Task.Run(() =>
            {
                SystemOverviewModel? overview = null;
                try { overview = ConnectionAnalysisService.GetSystemOverview(tgWsPort, strategy); }
                catch (Exception ex) { UiLog($"Анализ соединений (система): {ex.Message}"); }
                Dispatcher.Invoke(() =>
                {
                    _connRefreshing = false;
                    if (overview is not null && _connSystemMode) RenderConnSystem(overview);
                });
            });
            return;
        }

        var app = _selectedConnApp;
        if (app is null || app.ProcessIds.Count == 0)
        {
            _connRefreshing = false;
            ConnAppContent.Children.Clear();
            ConnAppContent.Children.Add(ConnNote("Выберите приложение, чтобы увидеть, куда и как оно подключается."));
            return;
        }

        var pids = app.ProcessIds.ToList();
        var etw = _dnsEtwMonitor;
        bool tgWsRunning = Process.GetProcessesByName("TgWsProxy").Length > 0;
        bool zapretRunning = ZapretServiceController.IsWinwsRunning();
        Task.Run(() =>
        {
            List<ConnectionDetailModel>? conns = null;
            ConnectionSummaryModel? summary = null;
            try
            {
                (conns, summary) = ConnectionAnalysisService.GetConnectionsForProcess(pids, etw, tgWsPort, tgWsRunning, zapretRunning, strategy, app.AppKey);
            }
            catch (Exception ex)
            {
                UiLog($"Анализ соединений: {ex.Message}");
            }
            Dispatcher.Invoke(() =>
            {
                _connRefreshing = false;
                if (conns is null || summary is null || _connSystemMode || _selectedConnApp != app) return;
                _connLast = conns;
                _connLastSummary = summary;
                RenderConnApp();
            });
        });
    }

    private static string ConnKey(ConnectionDetailModel c) =>
        $"{c.Protocol}|{c.LocalAddress}:{c.LocalPort}|{c.RemoteAddress}:{c.RemotePort}|{c.ProcessId}";

    private bool ConnPassesFilter(ConnectionDetailModel c) => _connFilter switch
    {
        "zapret" => c.PacketFilter.IsZapretActive,
        "vpn" => c.IsExternal && c.Routing.IsVpn,
        "direct" => c.IsExternal && !c.Routing.IsVpn,
        "proxy" => c.Proxy.HasProxy,
        "hosts" => c.Dns.IsHosts,
        _ => c.IsExternal || _connShowLocal || c.Proxy.HasProxy
    };

    private void RenderConnApp()
    {
        var all = _connLast;
        var visible = all.Where(ConnPassesFilter)
            .OrderByDescending(c => c.IsExternal)
            .ThenBy(c => ConnStateOrder(c.State))
            .ThenBy(c => string.IsNullOrEmpty(c.Dns.Domain) ? 1 : 0)
            .ThenBy(c => c.Dns.Domain, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.RemoteAddress, StringComparer.Ordinal)
            .ThenBy(c => c.RemotePort)
            .ThenBy(c => c.LocalPort)
            .ToList();
        string signature = string.Join(";", visible.Select(c =>
            $"{ConnKey(c)}{c.State}{c.Dns.Domain}{c.Routing.AdapterName}{c.PacketFilter.IsZapretActive}{c.Proxy.HasProxy}"))
            + $"|{_connFilter}|{_connShowLocal}|{all.Count}|{_connLastSummary.InternetCount}|{string.Join(",", _connLastSummary.StateCounts.Select(k => k.Key + k.Value))}";
        var primary = PickPrimaryConnection(all);
        signature += "|" + (primary is null ? "" : ConnKey(primary));
        if (signature == _connSignature) return;
        _connSignature = signature;

        double offset = ConnScroll.VerticalOffset;
        ConnAppContent.Children.Clear();
        var s = _connLastSummary;

        ConnAppContent.Children.Add(FaqGroupHeader("СЕЙЧАС"));
        var summary = new StackPanel();
        string routes = $"VPN: {s.VpnCount} · напрямую: {s.DirectCount} · через Zapret: {s.ZapretCount}" + (s.ProxyCount > 0 ? $" · через TgWsProxy: {s.ProxyCount}" : "");
        summary.Children.Add(ConnInfoRow("LucideActivity", $"В интернет: {s.InternetCount}", routes, s.LocalCount > 0 ? $"локальных: {s.LocalCount}" : null));
        summary.Children.Add(FaqSeparator());
        int tcpTotal = s.StateCounts.Values.Sum();
        string states = tcpTotal == 0 ? "Нет TCP-соединений" : string.Join(" · ", s.StateCounts
            .OrderByDescending(k => k.Value)
            .Select(k => $"{StateName(k.Key)}: {k.Value}"));
        var stateRow = ConnInfoRow("LucideGauge", $"TCP-соединения: {tcpTotal}", states, null);
        summary.Children.Add(stateRow);
        if (tcpTotal >= 500)
        {
            var warn = FaqText("Очень много соединений. Если сайты начали отваливаться, сохраните отчёт в «Журнале работы» и пришлите в поддержку.", 12.5, primary: false, top: 0);
            warn.Foreground = DiagYellow;
            warn.Margin = new Thickness(54, 0, 14, 10);
            summary.Children.Add(warn);
        }
        ConnAppContent.Children.Add(GlowGroup(summary));

        if (primary is not null)
        {
            ConnAppContent.Children.Add(FaqGroupHeader("ГЛАВНОЕ СОЕДИНЕНИЕ"));
            ConnAppContent.Children.Add(GlowGroup(ConnPrimaryCard(primary), padding: 0));
        }

        var filters = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        void AddFilter(string key, string title, int count)
        {
            if (count == 0 && key != "all" && _connFilter != key) return;
            bool active = _connFilter == key;
            var pill = new Button { Style = (Style)FindResource(active ? "PillButton" : "OutlinePillButton"), Margin = new Thickness(0, 0, 8, 8) };
            pill.Content = new TextBlock { Text = $"{title} {count}" };
            WindowChrome.SetIsHitTestVisibleInChrome(pill, true);
            pill.Click += (_, _) =>
            {
                if (_connFilter == key) return;
                _connFilter = key;
                _connSignature = "";
                RenderConnApp();
            };
            filters.Children.Add(pill);
        }
        AddFilter("all", "Все", s.InternetCount + (_connShowLocal ? s.LocalCount : 0));
        AddFilter("zapret", "Zapret", s.ZapretCount);
        AddFilter("vpn", "VPN", s.VpnCount);
        AddFilter("direct", "Напрямую", s.DirectCount);
        AddFilter("proxy", "TgWsProxy", s.ProxyCount);
        AddFilter("hosts", "hosts", s.HostsCount);
        ConnAppContent.Children.Add(filters);

        if (visible.Count == 0)
        {
            ConnAppContent.Children.Add(GlowGroup(ConnNote(all.Count == 0
                ? "У приложения сейчас нет соединений."
                : "Под этот фильтр сейчас ничего не подходит.")));
        }
        else
        {
            var list = new StackPanel();
            foreach (var conn in visible.Take(ConnMaxRows))
            {
                if (list.Children.Count > 0) list.Children.Add(FaqSeparator());
                list.Children.Add(ConnRow(conn));
            }
            if (visible.Count > ConnMaxRows)
            {
                list.Children.Add(FaqSeparator());
                list.Children.Add(ConnNote($"Показаны первые {ConnMaxRows} из {visible.Count}."));
            }
            ConnAppContent.Children.Add(GlowGroup(list));
        }

        if (s.LocalCount > 0 && _connFilter == "all")
        {
            var toggle = new Button
            {
                Style = (Style)FindResource("TextLinkButton"),
                Content = _connShowLocal ? "Скрыть локальные соединения" : $"Показать локальные соединения ({s.LocalCount})",
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(4, 8, 0, 0)
            };
            WindowChrome.SetIsHitTestVisibleInChrome(toggle, true);
            toggle.Click += (_, _) =>
            {
                _connShowLocal = !_connShowLocal;
                _connSignature = "";
                RenderConnApp();
            };
            ConnAppContent.Children.Add(toggle);
        }

        ConnScroll.ScrollToVerticalOffset(offset);
    }

    private ConnectionDetailModel? PickPrimaryConnection(List<ConnectionDetailModel> all)
    {
        var candidates = all.Where(c => (c.IsExternal || c.Proxy.HasProxy) && c.State is "ESTABLISHED" or "-" or "").ToList();
        if (candidates.Count == 0) candidates = all.Where(c => c.IsExternal).ToList();
        if (candidates.Count == 0)
        {
            _connPrimaryKey = "";
            return null;
        }

        var top = candidates
            .OrderByDescending(c => PlausibleBytes(c))
            .ThenByDescending(c => c.BytesPerSec)
            .ThenByDescending(c => !string.IsNullOrEmpty(c.Dns.Domain))
            .ThenBy(c => c.RemoteAddress, StringComparer.Ordinal)
            .First();
        var current = candidates.FirstOrDefault(c => ConnKey(c) == _connPrimaryKey);
        var chosen = current is not null && PlausibleBytes(current) >= PlausibleBytes(top) * 0.7 ? current : top;
        _connPrimaryKey = ConnKey(chosen);
        return chosen;
    }

    private const ulong MaxShownConnectionBytes = 4UL * 1024 * 1024 * 1024;

    private static ulong PlausibleBytes(ConnectionDetailModel c) => c.TotalBytes < MaxShownConnectionBytes ? c.TotalBytes : 0;

    private StackPanel ConnPrimaryCard(ConnectionDetailModel c)
    {
        var card = new StackPanel { Margin = new Thickness(16, 14, 16, 14) };
        string target = string.IsNullOrEmpty(c.Dns.Domain) ? $"{c.RemoteAddress}:{c.RemotePort}" : c.Dns.Domain;
        var title = FaqText(target, 16, primary: true);
        title.TextWrapping = TextWrapping.NoWrap;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        card.Children.Add(title);
        string traffic = PlausibleBytes(c) > 0 ? $"передано {c.TotalTrafficDisplay}" : "самое активное соединение приложения";
        if (!string.IsNullOrEmpty(c.SpeedDisplay)) traffic += $" · сейчас {c.SpeedDisplay}";
        card.Children.Add(FaqText(traffic, 12.5, primary: false, top: 2));

        var chain = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        void Step(string icon, string text)
        {
            if (chain.Children.Count > 0)
            {
                var arrow = FaqText("→", 13, primary: false);
                arrow.Margin = new Thickness(8, 6, 8, 0);
                chain.Children.Add(arrow);
            }
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            var ic = FaqIcon(icon, 16);
            ic.Margin = new Thickness(0, 0, 7, 0);
            content.Children.Add(ic);
            var label = FaqText(text, 12.5, primary: true);
            label.VerticalAlignment = VerticalAlignment.Center;
            content.Children.Add(label);
            chain.Children.Add(new Border
            {
                Background = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x16, 0x16, 0x16)),
                BorderBrush = (Brush)FindResource("BrushBorder"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(10, 6, 12, 6),
                Margin = new Thickness(0, 0, 0, 6),
                Child = content
            });
        }

        string appName = _selectedConnApp?.DisplayName ?? c.ProcessName;
        Step("LucideLayoutGrid", appName);
        if (c.PacketFilter.IsZapretActive) Step("LucideLayers", "Zapret");
        if (c.Proxy.HasProxy) Step("TelegramLogoIcon", $"TgWsProxy :{c.Proxy.ProxyPort}");
        else if (c.Routing.IsVpn) Step("LucideShield", $"VPN «{c.Routing.AdapterName}»");
        else Step(c.Routing.AdapterType == "Wi-Fi" ? "LucideWifi" : "LucideGlobe", $"Напрямую · {c.Routing.AdapterName}");
        Step("LucideActivity", string.IsNullOrEmpty(c.Dns.Domain) ? c.RemoteAddress : c.Dns.Domain);
        card.Children.Add(chain);

        string route = c.Proxy.HasProxy
            ? "через TgWsProxy, он сам доставляет трафик до Telegram"
            : c.Routing.IsVpn
                ? $"через VPN «{c.Routing.AdapterName}», провайдер видит только VPN"
                : $"напрямую через «{c.Routing.AdapterName}», без VPN";
        string zapret = c.PacketFilter.ServiceStatus == "Остановлен"
            ? ""
            : c.PacketFilter.IsZapretActive
                ? " Zapret обходит для него блокировку."
                : " Zapret его не трогает.";
        card.Children.Add(FaqText($"{appName} обменивается данными с {target} {route}.{zapret}", 13, primary: false, top: 6));

        string key = ConnKey(c);
        var note = FaqText(_connActionNotes.GetValueOrDefault(key, ""), 12.5, primary: false, top: 8);
        note.Visibility = string.IsNullOrEmpty(note.Text) ? Visibility.Collapsed : Visibility.Visible;
        var actions = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        if (c.IsExternal)
            actions.Children.Add(ConnExcludeButton(c, note, key));
        if (c.IsExternal && !c.PacketFilter.IsZapretActive)
            actions.Children.Add(ConnIncludeButton(c, note, key));
        card.Children.Add(actions);
        card.Children.Add(note);
        return card;
    }

    private static int ConnStateOrder(string state) => state switch
    {
        "ESTABLISHED" => 0,
        "SYN_SENT" or "SYN_RCVD" => 1,
        "CLOSE_WAIT" or "FIN_WAIT1" or "FIN_WAIT2" or "LAST_ACK" or "CLOSING" => 2,
        "TIME_WAIT" => 3,
        "LISTENING" => 5,
        _ => 4
    };

    private static string StateName(string state) => state switch
    {
        "ESTABLISHED" => "установлено",
        "TIME_WAIT" => "закрыты, ждут",
        "CLOSE_WAIT" => "закрываются",
        "SYN_SENT" => "подключаются",
        "SYN_RCVD" => "входящие",
        "FIN_WAIT1" or "FIN_WAIT2" or "LAST_ACK" or "CLOSING" => "завершаются",
        _ => state.ToLowerInvariant()
    };

    private StackPanel ConnRow(ConnectionDetailModel c)
    {
        string key = ConnKey(c);
        bool expanded = _connExpanded.Contains(key);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        string title = string.IsNullOrEmpty(c.Dns.Domain) ? c.RemoteAddress : c.Dns.Domain;
        var titleBlock = FaqText(title, 14, primary: true);
        titleBlock.TextWrapping = TextWrapping.NoWrap;
        titleBlock.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Children.Add(titleBlock);
        var sub = new List<string> { string.IsNullOrEmpty(c.Dns.Domain) ? $"порт {c.RemotePort}" : $"{c.RemoteAddress}:{c.RemotePort}", c.Protocol };
        if (!string.IsNullOrEmpty(c.State) && c.State != "-") sub.Add(StateName(c.State));
        if (!string.IsNullOrEmpty(c.SpeedDisplay)) sub.Add(c.SpeedDisplay);
        var subBlock = FaqText(string.Join(" · ", sub), 12, primary: false, top: 2);
        subBlock.TextWrapping = TextWrapping.NoWrap;
        subBlock.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Children.Add(subBlock);
        grid.Children.Add(text);

        var tags = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (key == _connPrimaryKey) tags.Children.Add(ConnTag("главное"));
        if (c.Proxy.HasProxy) tags.Children.Add(ConnTag("TgWsProxy"));
        else if (c.IsExternal) tags.Children.Add(ConnTag(c.Routing.IsVpn ? "VPN" : "Напрямую"));
        else tags.Children.Add(ConnTag("Локально"));
        if (c.PacketFilter.IsZapretActive) tags.Children.Add(ConnTag("Zapret"));
        if (c.Dns.IsHosts) tags.Children.Add(ConnTag("hosts"));
        Grid.SetColumn(tags, 1);
        grid.Children.Add(tags);

        var turn = new RotateTransform(expanded ? 180 : 0);
        var chevron = FaqChevron("LucideChevronDown", turn);
        Grid.SetColumn(chevron, 2);
        grid.Children.Add(chevron);

        var header = new Button { Style = (Style)FindResource("FaqRowButton"), Content = grid };
        WindowChrome.SetIsHitTestVisibleInChrome(header, true);

        var details = ConnDetails(c);
        var host = new Grid { ClipToBounds = true, Children = { details } };
        AnimateExpander(host, expanded, animate: false);

        header.Click += (_, _) =>
        {
            bool open = !_connExpanded.Contains(key);
            if (open) _connExpanded.Add(key); else _connExpanded.Remove(key);
            AnimateExpander(host, open, animate: true);
            var rotate = new DoubleAnimationUsingKeyFrames();
            rotate.KeyFrames.Add(new SplineDoubleKeyFrame(open ? 180 : 0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.3)), PanelOpenSpline));
            turn.BeginAnimation(RotateTransform.AngleProperty, rotate);
        };

        return new StackPanel { Children = { header, host } };
    }

    private StackPanel ConnDetails(ConnectionDetailModel c)
    {
        var steps = new StackPanel { Margin = new Thickness(10, 0, 10, 12) };
        string app = string.IsNullOrEmpty(c.ProcessName) ? $"PID {c.ProcessId}" : $"{c.ProcessName} · PID {c.ProcessId}";
        steps.Children.Add(ConnStep("LucideLayoutGrid", "Приложение", app));

        string address = c.Dns.IsHosts
            ? $"{c.Dns.Domain} → {c.RemoteAddress}, подменён файлом hosts"
            : !string.IsNullOrEmpty(c.Dns.Domain)
                ? $"{c.Dns.Domain} → {c.RemoteAddress} · домен узнан из DNS-запроса"
                : $"{c.RemoteAddress}, домен не определён (приложение могло узнать адрес раньше, чем открыт анализ)";
        steps.Children.Add(ConnStep("LucideGlobe", "Адрес", address));

        if (c.IsExternal || c.Proxy.HasProxy)
        {
            string zapret = c.PacketFilter.ServiceStatus == "Остановлен"
                ? "Zapret не запущен"
                : (c.PacketFilter.IsZapretActive ? "Обрабатывает: " : "Не обрабатывает: ") + c.PacketFilter.MatchedRule;
            steps.Children.Add(ConnStep("LucideLayers", "Zapret", zapret));
        }

        if (c.Proxy.HasProxy)
            steps.Children.Add(ConnStep("TelegramLogoIcon", "TgWsProxy", $"Идёт через локальный прокси 127.0.0.1:{c.Proxy.ProxyPort}, дальше TgWsProxy сам соединяется с Telegram"));

        if (c.IsExternal)
        {
            string exit = c.Routing.IsVpn
                ? $"Через VPN-адаптер «{c.Routing.AdapterName}»"
                : $"Напрямую через «{c.Routing.AdapterName}» ({c.Routing.AdapterType})";
            if (!string.IsNullOrEmpty(c.Routing.Gateway) && c.Routing.Gateway != "-") exit += $" · шлюз {c.Routing.Gateway}";
            steps.Children.Add(ConnStep(c.Routing.IsVpn ? "LucideShield" : "LucideWifi", "Выход в сеть", exit));
        }

        steps.Children.Add(ConnStep("LucideActivity", "Соединение",
            $"{c.Protocol} {c.LocalAddress}:{c.LocalPort} → {c.RemoteAddress}:{c.RemotePort} · {StateName(c.State)}" + (PlausibleBytes(c) > 0 ? $" · передано {c.TotalTrafficDisplay}" : "")));

        var actions = new WrapPanel { Margin = new Thickness(44, 8, 0, 0) };
        var copy = new Button { Style = (Style)FindResource("OutlinePillButton"), Margin = new Thickness(0, 0, 8, 0) };
        var copyText = new TextBlock { Text = "Копировать адрес" };
        copy.Content = copyText;
        copy.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(string.IsNullOrEmpty(c.Dns.Domain) ? $"{c.RemoteAddress}:{c.RemotePort}" : c.Dns.Domain);
                FlashButtonText(copyText, "Скопировано", "Копировать адрес");
            }
            catch (Exception ex)
            {
                UiLog($"Копирование адреса: {ex.Message}");
            }
        };
        actions.Children.Add(copy);

        string key = ConnKey(c);
        var note = FaqText(_connActionNotes.GetValueOrDefault(key, ""), 12.5, primary: false);
        note.Margin = new Thickness(44, 8, 0, 0);
        note.Visibility = string.IsNullOrEmpty(note.Text) ? Visibility.Collapsed : Visibility.Visible;

        if (c.IsExternal)
            actions.Children.Add(ConnExcludeButton(c, note, key));

        if (c.IsExternal && !c.PacketFilter.IsZapretActive)
            actions.Children.Add(ConnIncludeButton(c, note, key));

        steps.Children.Add(actions);
        steps.Children.Add(note);
        return steps;
    }

    private Button ConnExcludeButton(ConnectionDetailModel c, TextBlock note, string key)
    {
        bool byDomain = !string.IsNullOrEmpty(c.Dns.Domain);
        string target = byDomain
            ? (c.Dns.Domain.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? c.Dns.Domain[4..] : c.Dns.Domain)
            : c.RemoteAddress;
        var exclude = new Button { Style = (Style)FindResource("OutlinePillButton"), Margin = new Thickness(0, 0, 8, 0) };
        exclude.Content = new TextBlock { Text = $"Исключить {target} из Zapret" };
        exclude.ToolTip = byDomain
            ? "Zapret перестанет обрабатывать этот сайт, он пойдёт как без обхода"
            : "Домен неизвестен, поэтому в исключения попадёт сам адрес";
        WindowChrome.SetIsHitTestVisibleInChrome(exclude, true);
        exclude.Click += async (_, _) =>
        {
            if (!AddZapretExclusion(target, byDomain, out string error))
            {
                ShowConnNote(note, key, $"Не удалось добавить: {error}");
                return;
            }
            if (!ZapretServiceController.IsWinwsRunning())
            {
                ShowConnNote(note, key, $"{target} добавлен в исключения. Применится при следующем запуске Zapret.");
                return;
            }
            ShowConnNote(note, key, $"{target} добавлен в исключения. Перезапускаю Zapret, чтобы применить…");
            bool ok = await RestartZapretForListsAsync();
            ShowConnNote(note, key, ok
                ? $"Готово: {target} больше не идёт через Zapret."
                : $"{target} в исключениях, но Zapret не перезапустился, подробнее в «Журнале работы».");
        };
        return exclude;
    }

    private void ShowConnNote(TextBlock note, string key, string text)
    {
        _connActionNotes[key] = text;
        note.Text = text;
        note.Visibility = Visibility.Visible;
    }

    private bool AddZapretExclusion(string domain, bool byDomain, out string error)
    {
        error = "";
        try
        {
            string file = Path.Combine(GetZapretDirectoryPath(), "lists", byDomain ? "list-exclude-user.txt" : "ipset-exclude-user.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var lines = File.Exists(file) ? File.ReadAllLines(file).Select(l => l.Trim()).ToList() : [];
            if (!lines.Contains(domain, StringComparer.OrdinalIgnoreCase))
            {
                lines.Add(domain);
                File.WriteAllLines(file, lines.Where(l => l.Length > 0), new UTF8Encoding(false));
            }
            ZapretTrafficMatcher.Invalidate();
            AppendLog($"{domain} добавлен в исключения Zapret ({Path.GetFileName(file)})", "ok");
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            AppendLog($"Не удалось добавить {domain} в исключения Zapret: {ex.Message}", "error");
            return false;
        }
    }

    private Button ConnIncludeButton(ConnectionDetailModel c, TextBlock note, string key)
    {
        bool byDomain = !string.IsNullOrEmpty(c.Dns.Domain);
        string target = byDomain
            ? (c.Dns.Domain.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? c.Dns.Domain[4..] : c.Dns.Domain)
            : c.RemoteAddress;
        var include = new Button { Style = (Style)FindResource("OutlinePillButton"), Margin = new Thickness(0, 0, 8, 0) };
        include.Content = new TextBlock { Text = $"Добавить {target} в Zapret" };
        include.ToolTip = byDomain
            ? "Домен попадёт в список обхода Zapret (list-general-user.txt), служба перезапустится"
            : "Адрес попадёт в IP-список обхода Zapret (ipset-all-user.txt), служба перезапустится";
        WindowChrome.SetIsHitTestVisibleInChrome(include, true);
        include.Click += async (_, _) =>
        {
            if (!AddZapretTarget(target, byDomain, out string error))
            {
                ShowConnNote(note, key, $"Не удалось добавить: {error}");
                return;
            }
            if (!ZapretServiceController.IsWinwsRunning())
            {
                ShowConnNote(note, key, $"{target} добавлен в обход Zapret. Применится при следующем запуске.");
                return;
            }
            ShowConnNote(note, key, $"{target} добавлен в обход Zapret. Перезапускаю службу, чтобы применить…");
            bool ok = await RestartZapretForListsAsync();
            ShowConnNote(note, key, ok
                ? $"Готово: {target} теперь идёт через Zapret."
                : $"{target} в списке обхода, но Zapret не перезапустился, подробнее в «Журнале работы».");
        };
        return include;
    }

    public bool AddZapretTarget(string target, bool byDomain, out string error)
    {
        error = "";
        try
        {
            string file = Path.Combine(GetZapretDirectoryPath(), "lists", byDomain ? "list-general-user.txt" : "ipset-all-user.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var lines = File.Exists(file) ? File.ReadAllLines(file).Select(l => l.Trim()).ToList() : [];
            if (!lines.Contains(target, StringComparer.OrdinalIgnoreCase))
            {
                lines.Add(target);
                File.WriteAllLines(file, lines.Where(l => l.Length > 0), new UTF8Encoding(false));
            }
            ZapretTrafficMatcher.Invalidate();
            AppendLog($"{target} добавлен в обход Zapret ({Path.GetFileName(file)})", "ok");
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            AppendLog($"Не удалось добавить {target} в обход Zapret: {ex.Message}", "error");
            return false;
        }
    }

    public bool IsZapretTargetAdded(string target, bool byDomain)
    {
        try
        {
            string file = Path.Combine(GetZapretDirectoryPath(), "lists", byDomain ? "list-general-user.txt" : "ipset-all-user.txt");
            if (!File.Exists(file)) return false;
            return File.ReadAllLines(file).Any(l => l.Trim().Equals(target, StringComparison.OrdinalIgnoreCase));
        }
        catch { return false; }
    }

    public async Task<bool> RestartZapretForListsAsync()
    {
        var cache = ZapretConfigService.LoadCache();
        if (cache is null || string.IsNullOrEmpty(cache.CurrentConfig) || !ZapretServiceController.IsWinwsRunning()) return true;
        await ZapretServiceController.StopAsync(keepAutostart: true);
        bool ok = await ZapretConfigService.ApplyConfigAsync(_settings.ZapretPath, cache.CurrentConfig);
        AppendLog(ok ? "Zapret перезапущен с обновлёнными списками" : ZapretConfigService.LastApplyError ?? "Zapret не перезапустился", ok ? "ok" : "error");
        return ok;
    }

    private Grid ConnStep(string iconKey, string title, string detail)
    {
        var row = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        var icon = FaqIcon(iconKey, 18);
        icon.Margin = new Thickness(2, 1, 0, 0);
        icon.VerticalAlignment = VerticalAlignment.Top;
        row.Children.Add(icon);
        var text = new StackPanel();
        text.Children.Add(FaqText(title, 12, primary: false));
        var value = FaqText(detail, 13, primary: true, top: 1);
        value.FontWeight = FontWeights.Normal;
        text.Children.Add(value);
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        return row;
    }

    private Grid ConnInfoRow(string iconKey, string title, string subtitle, string? side)
    {
        var row = new Grid { Margin = new Thickness(10, 0, 10, 0), MinHeight = 54 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(FaqIcon(iconKey));
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 8, 0, 8) };
        text.Children.Add(FaqText(title, 14, primary: true));
        text.Children.Add(FaqText(subtitle, 12.5, primary: false, top: 2));
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        if (side is not null)
        {
            var sideText = FaqText(side, 12.5, primary: false);
            sideText.VerticalAlignment = VerticalAlignment.Center;
            sideText.Margin = new Thickness(12, 0, 0, 0);
            Grid.SetColumn(sideText, 2);
            row.Children.Add(sideText);
        }
        return row;
    }

    private Border ConnTag(string text) => new()
    {
        Background = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x26, 0x26, 0x26)),
        CornerRadius = new CornerRadius(9),
        Padding = new Thickness(8, 2, 8, 3),
        Margin = new Thickness(6, 0, 0, 0),
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock
        {
            Text = text,
            FontFamily = (FontFamily)FindResource("FontText"),
            FontSize = 11.5,
            Foreground = (Brush)FindResource("BrushTextSecondary")
        }
    };

    private TextBlock ConnNote(string text)
    {
        var note = FaqText(text, 13, primary: false);
        note.Margin = new Thickness(14, 12, 14, 12);
        return note;
    }

    private void RenderConnSystem(SystemOverviewModel m)
    {
        double offset = ConnScroll.VerticalOffset;
        ConnSystemContent.Children.Clear();

        ConnSystemContent.Children.Add(FaqGroupHeader("СЛУЖБЫ"));
        var services = new StackPanel();
        string strategy = string.IsNullOrEmpty(m.ZapretConfig) ? "стратегия не выбрана" : $"стратегия {m.ZapretConfig}";
        services.Children.Add(ConnStatusRow("LucideLayers", "Zapret", m.WinDivertLoaded ? $"Работает · {strategy}" : "Выключен", m.WinDivertLoaded));
        services.Children.Add(FaqSeparator());
        services.Children.Add(ConnStatusRow("TelegramLogoIcon", "TgWsProxy",
            m.TgWsProxyRunning ? $"Работает · порт {m.TgWsProxyPort} · подключено клиентов: {m.TgWsProxyConnectionsCount}" : "Выключен",
            m.TgWsProxyRunning));
        ConnSystemContent.Children.Add(GlowGroup(services));

        ConnSystemContent.Children.Add(FaqGroupHeader("ВЫХОД В ИНТЕРНЕТ"));
        var adapters = new StackPanel();
        foreach (var a in m.Adapters)
        {
            if (adapters.Children.Count > 0) adapters.Children.Add(FaqSeparator());
            string type = a.IsVpn ? "VPN" : a.Type;
            var parts = new List<string> { type, a.IpAddresses };
            if (a.Gateways != "-") parts.Add($"шлюз {a.Gateways}");
            if (a.DnsServers != "-") parts.Add($"DNS {a.DnsServers}");
            string icon = a.IsVpn ? "LucideShield" : a.Type == "Wi-Fi" ? "LucideWifi" : "LucideGlobe";
            adapters.Children.Add(ConnInfoRow(icon, a.Name, string.Join(" · ", parts), a.IsDefaultGateway ? "весь трафик идёт сюда" : null));
        }
        if (adapters.Children.Count == 0) adapters.Children.Add(ConnNote("Активных сетевых адаптеров не найдено."));
        ConnSystemContent.Children.Add(GlowGroup(adapters));

        ConnSystemContent.Children.Add(FaqGroupHeader("ПРИЛОЖЕНИЯ С СЕТЬЮ"));
        var procs = new StackPanel();
        foreach (var p in m.ActiveProcesses.OrderByDescending(p => p.BytesPerSec).ThenByDescending(p => p.SocketsCount).Take(20))
        {
            if (procs.Children.Count > 0) procs.Children.Add(FaqSeparator());
            procs.Children.Add(ConnProcessRow(p));
        }
        if (procs.Children.Count == 0) procs.Children.Add(ConnNote("Сейчас никто не выходит в сеть."));
        ConnSystemContent.Children.Add(GlowGroup(procs));

        ConnSystemContent.Children.Add(FaqGroupHeader($"ФАЙЛ HOSTS · {m.HostsEntries.Count}"));
        var hosts = new StackPanel();
        foreach (var h in m.HostsEntries.Take(12))
        {
            if (hosts.Children.Count > 0) hosts.Children.Add(FaqSeparator());
            hosts.Children.Add(ConnInfoRow("LucideFileText", h.Hostname, h.Ip, h.IsNetFixManaged ? "NetFix" : null));
        }
        if (m.HostsEntries.Count > 12)
        {
            hosts.Children.Add(FaqSeparator());
            hosts.Children.Add(ConnNote($"И ещё {m.HostsEntries.Count - 12}."));
        }
        if (hosts.Children.Count == 0) hosts.Children.Add(ConnNote("В файле hosts нет записей."));
        ConnSystemContent.Children.Add(GlowGroup(hosts));

        ConnScroll.ScrollToVerticalOffset(offset);
    }

    private Grid ConnStatusRow(string iconKey, string title, string subtitle, bool running)
    {
        var row = ConnInfoRow(iconKey, title, subtitle, null);
        var dot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = running ? DiagGreen : DiagGray, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(dot, 2);
        row.Children.Add(dot);
        return row;
    }

    private Button ConnProcessRow(SystemProcessActivityModel p)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new Image { Source = p.Icon, Width = 20, Height = 20, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center });

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var name = FaqText(string.IsNullOrEmpty(p.WindowTitle) ? p.ProcessName : $"{p.ProcessName} - {p.WindowTitle}", 14, primary: true);
        name.TextWrapping = TextWrapping.NoWrap;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Children.Add(name);
        var meta = new List<string> { ConnCount(p.SocketsCount) };
        if (p.BytesPerSec > 0) meta.Add(FormatConnSpeed(p.BytesPerSec));
        if (p.CpuPercent is double cpu) meta.Add($"CPU {cpu:F1}%");
        text.Children.Add(FaqText(string.Join(" · ", meta), 12, primary: false, top: 2));
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var tags = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
        tags.Children.Add(ConnTag(p.PrimaryRoute));
        foreach (var mod in p.RouteModifiers) tags.Children.Add(ConnTag(mod));
        Grid.SetColumn(tags, 2);
        grid.Children.Add(tags);

        var chevron = FaqChevron();
        Grid.SetColumn(chevron, 3);
        grid.Children.Add(chevron);

        var btn = new Button { Style = (Style)FindResource("FaqRowButton"), Content = grid, ToolTip = "Показать соединения этого приложения" };
        WindowChrome.SetIsHitTestVisibleInChrome(btn, true);
        btn.Click += (_, _) => OpenAppFromSystem(p.ProcessId, p.ProcessName);
        return btn;
    }

    private void OpenAppFromSystem(int pid, string processName)
    {
        var app = _allProcesses.FirstOrDefault(a => a.ProcessIds.Contains(pid))
            ?? _allProcesses.FirstOrDefault(a => a.AppName.Equals(processName, StringComparison.OrdinalIgnoreCase));
        if (app is null) return;
        _selectedConnApp = app;
        _connExpanded.Clear();
        _connFilter = "all";
        _connSystemMode = false;
        _connSignature = "";
        MoveSegmentThumb(ConnModeThumb, ConnModeThumbShift, 0);
        UpdateConnPickerHeader();
        ApplyConnMode();
        ConnScroll.ScrollToTop();
        RefreshConnections();
    }

    private static string FormatConnSpeed(double bytesPerSec) => bytesPerSec switch
    {
        >= 1024 * 1024 => $"{bytesPerSec / (1024 * 1024):F1} МБ/с",
        >= 1024 => $"{bytesPerSec / 1024:F0} КБ/с",
        _ => $"{bytesPerSec:F0} Б/с"
    };

    private static string ConnCount(int count) => $"{count} {Plural(count, "соединение", "соединения", "соединений")}";

    private static string Plural(int n, string one, string few, string many) => (n % 10, n % 100) switch
    {
        (1, not 11) => one,
        (2 or 3 or 4, < 12 or > 14) => few,
        _ => many
    };
}
