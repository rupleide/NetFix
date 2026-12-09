using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using NetFix.Models;
using NetFix.Services;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;

namespace NetFix;

public partial class MainWindow
{
    private static readonly Color DnsYellow = NetFix.Services.ThemeService.Rgb(0xEA, 0xB3, 0x08);

    private readonly Dictionary<string, DnsProbeResult> _dnsProbes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IReadOnlyList<DnsServiceResult>> _dnsServices = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _dnsProbing = new(StringComparer.OrdinalIgnoreCase);
    private DispatcherTimer? _dnsResultTimer;
    private bool _dnsBusy;
    private bool _dnsScanning;
    private bool _dnsConfirmOpen;
    private int _dnsViewVersion;

    private void OnDnsViewOpened()
    {
        ResetDnsTransientState();
        _ = RefreshDnsCatalogIfDueAsync();
    }

    private void ResetDnsTransientState()
    {
        _dnsViewVersion++;
        if (_dnsConfirmOpen)
        {
            SmoothClear(DnsConfirmHost);
            _dnsConfirmOpen = false;
        }
        StopDnsResultTimer();
        SmoothClear(DnsResultHost);
        DnsProgress.Visibility = Visibility.Collapsed;
    }

    private async Task RefreshDnsCatalogIfDueAsync()
    {
        if (!DnsCatalogService.IsDue(_settings)) return;
        int version = _dnsViewVersion;
        try
        {
            var result = await DnsCatalogService.RefreshAsync(_settings);
            if (version != _dnsViewVersion || !HeaderDnsView.IsVisible) return;
            if (result == DnsCatalogRefreshResult.Updated) LoadDnsServers();
            else UpdateDnsInfoText();
        }
        catch (Exception ex)
        {
            UiLog($"DNS: автообновление списка не удалось: {ex.Message}");
        }
    }

    private void UpdateDnsInfoText(string? extra = null)
    {
        var catalog = DnsCatalogService.Current;
        string text;
        if (DnsCatalogService.Source == DnsCatalogSource.BuiltIn)
            text = "Список встроенный. Нажмите «Обновить список», чтобы получить свежий.";
        else
        {
            var updated = DnsCatalogService.UpdatedAtUtc?.ToLocalTime();
            text = updated is null
                ? $"Список из сети, версия {catalog.Revision}."
                : $"Список из сети, версия {catalog.Revision}, обновлён {updated.Value.ToString("d MMMM, HH:mm", System.Globalization.CultureInfo.GetCultureInfo("ru-RU"))}.";
        }
        DnsInfoText.Text = extra is null ? text : $"{extra} {text}";
    }

    private async void DnsRefreshBtn_Click(object s, RoutedEventArgs e)
    {
        if (_dnsBusy) return;
        try
        {
            _dnsBusy = true;
            DnsRefreshBtn.IsEnabled = false;
            DnsProgress.Visibility = Visibility.Visible;
            int before = DnsCatalogService.Current.Revision;
            var result = await DnsCatalogService.RefreshAsync(_settings);
            LoadDnsServers();
            UpdateDnsInfoText(result switch
            {
                DnsCatalogRefreshResult.Updated => "Список обновлён.",
                DnsCatalogRefreshResult.Same => "Новых серверов нет.",
                _ => "Не удалось получить список, остался прежний."
            });
            if (result == DnsCatalogRefreshResult.Failed)
                UiLog($"DNS: список не обновлён (версия {before})");
        }
        catch (Exception ex)
        {
            UiLog($"DNS: ошибка обновления списка: {ex.Message}");
            UpdateDnsInfoText("Не удалось получить список.");
        }
        finally
        {
            DnsProgress.Visibility = Visibility.Collapsed;
            DnsRefreshBtn.IsEnabled = true;
            _dnsBusy = false;
        }
    }

    private async void DnsCheckAllBtn_Click(object s, RoutedEventArgs e)
    {
        if (_dnsBusy || _dnsScanning) return;
        try
        {
            _dnsScanning = true;
            DnsCheckAllBtn.IsEnabled = false;
            DnsProgress.Visibility = Visibility.Visible;
            int version = _dnsViewVersion;
            var servers = DnsManagerService.GetAllServers(_settings).Where(x => x.Primary != "dhcp").ToList();
            for (int i = 0; i < servers.Count && version == _dnsViewVersion; i++)
            {
                DnsInfoText.Text = $"Проверяю {i + 1} из {servers.Count}: {servers[i].Name}";
                await ProbeDnsServerAsync(servers[i]);
            }
            if (version == _dnsViewVersion) UpdateDnsInfoText("Проверка завершена.");
        }
        catch (Exception ex)
        {
            UiLog($"DNS: проверка всех серверов прервана: {ex.Message}");
        }
        finally
        {
            if (!_dnsBusy) DnsProgress.Visibility = Visibility.Collapsed;
            DnsCheckAllBtn.IsEnabled = true;
            _dnsScanning = false;
        }
    }

    private void DnsAddBtn_Click(object s, RoutedEventArgs e) => ShowAddCustomDnsDialog();

    private void DnsExportBtn_Click(object s, RoutedEventArgs e)
    {
        try
        {
            if (_settings.CustomDnsServers is not { Count: > 0 } custom)
            {
                ShowDnsResult("Нечего экспортировать", "Своих DNS пока нет. Добавьте сервер кнопкой «Свой DNS».", false, true);
                return;
            }
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Экспорт своих DNS",
                Filter = "Список DNS NetFix (*.json)|*.json",
                FileName = "netfix-dns.json",
                AddExtension = true,
                DefaultExt = ".json"
            };
            if (dialog.ShowDialog(this) != true) return;
            DnsCustomListService.Export(dialog.FileName, custom);
            ShowDnsResult("Список сохранён", $"Серверов в файле: {custom.Count}. Файл можно импортировать на другом компьютере.", true, false);
        }
        catch (Exception ex)
        {
            UiLog($"DNS: экспорт не удался: {ex.Message}");
            ShowDnsResult("Не удалось сохранить список", ex.Message, false, false);
        }
    }

    private void DnsImportBtn_Click(object s, RoutedEventArgs e)
    {
        try
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Импорт своих DNS",
                Filter = "Список DNS NetFix (*.json)|*.json"
            };
            if (dialog.ShowDialog(this) != true) return;

            _settings.CustomDnsServers ??= [];
            var summary = DnsCustomListService.Import(dialog.FileName, _settings.CustomDnsServers);
            if (summary.Error is not null)
            {
                ShowDnsResult("Не удалось импортировать", summary.Error, false, false);
                return;
            }
            if (summary.Added > 0) SettingsService.Save(_settings);
            LoadDnsServers();
            var detail = summary.Skipped > 0
                ? $"Добавлено: {summary.Added}. Пропущено: {summary.Skipped} (повторы, неверные адреса или лишние записи)."
                : $"Добавлено: {summary.Added}.";
            ShowDnsResult(summary.Added > 0 ? "Список импортирован" : "Ничего не добавлено", detail, summary.Added > 0, summary.Added == 0);
        }
        catch (Exception ex)
        {
            UiLog($"DNS: импорт не удался: {ex.Message}");
            ShowDnsResult("Не удалось импортировать", ex.Message, false, false);
        }
    }

    private void DnsResetAllBtn_Click(object s, RoutedEventArgs e) => ShowResetAllDnsConfirmDialog();

    private void DnsSearchBox_TextChanged(object s, TextChangedEventArgs e)
    {
        DnsSearchPlaceholder.Visibility = DnsSearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        DnsSearchClearBtn.Visibility = DnsSearchBox.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        LoadDnsServers();
    }

    private void DnsSearchClearBtn_Click(object s, RoutedEventArgs e)
    {
        DnsSearchBox.Clear();
        DnsSearchBox.Focus();
    }

    private static bool MatchesDnsQuery(DnsServerInfo server, string query)
    {
        if (server.Name.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        if (server.Primary.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        if (server.Secondary.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        if (server.Description.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        if (server.Tags is null) return false;
        foreach (var tag in server.Tags)
            if (tag.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        return DescribeDnsTags(server).Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private void LoadDnsServers()
    {
        DnsListContainer.Children.Clear();
        var (isDhcp, configured) = DnsManagerService.GetPhysicalDnsSettings();
        var query = DnsSearchBox.Text.Trim();
        var servers = DnsManagerService.GetAllServers(_settings)
            .Where(x => query.Length == 0 || MatchesDnsQuery(x, query))
            .ToList();
        if (servers.Count == 0)
        {
            var empty = ComponentText("Ничего не найдено", 13, FontWeights.Normal, ThemeBrush("BrushTextSecondary"));
            empty.Margin = new Thickness(14, 16, 14, 16);
            DnsListContainer.Children.Add(empty);
        }

        for (int i = 0; i < servers.Count; i++)
        {
            if (i > 0)
                DnsListContainer.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(NetFix.Services.ThemeService.Argb(0x14, 0xFF, 0xFF, 0xFF)), Margin = new Thickness(10, 0, 10, 0) });
            var server = servers[i];
            bool active = server.Primary == "dhcp"
                ? isDhcp || configured.Count == 0
                : !isDhcp && configured.Contains(server.Primary);
            DnsListContainer.Children.Add(CreateDnsRow(server, active));
        }
        UpdateDnsInfoText();
    }

    private Button CreateDnsRow(DnsServerInfo server, bool active)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var info = new StackPanel { Margin = new Thickness(0, 9, 8, 9) };
        var title = new StackPanel { Orientation = Orientation.Horizontal };
        title.Children.Add(ComponentText(server.Name, 14, FontWeights.SemiBold, ThemeBrush("BrushTextPrimary")));
        if (active) title.Children.Add(CreateActiveBadge());
        info.Children.Add(title);

        var desc = ComponentText(server.Description, 12.5, FontWeights.Normal, ThemeBrush("BrushTextSecondary"));
        desc.TextWrapping = TextWrapping.Wrap;
        desc.Margin = new Thickness(0, 3, 0, 0);
        info.Children.Add(desc);

        var meta = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
        if (server.Primary != "dhcp")
        {
            var address = server.Secondary.Length == 0 ? server.Primary : $"{server.Primary} · {server.Secondary}";
            var addressText = ComponentText(address, 11.5, FontWeights.Normal, ThemeBrush("BrushTextMuted"));
            addressText.FontFamily = (System.Windows.Media.FontFamily)FindResource("FontMono");
            meta.Children.Add(addressText);
            var tags = DescribeDnsTags(server);
            if (tags.Length > 0)
                meta.Children.Add(ComponentText($"  ·  {tags}", 11.5, FontWeights.Normal, ThemeBrush("BrushTextMuted")));
        }
        if (meta.Children.Count > 0) info.Children.Add(meta);

        if (_dnsProbes.TryGetValue(server.Primary, out var probe))
        {
            var (probeText, probeColor) = probe.Verdict switch
            {
                DnsProbeVerdict.Ok => ($"Отвечает, {probe.LatencyMs} мс", BackupAccentGreen),
                DnsProbeVerdict.Spoofed => ("Провайдер подменяет ответы", BackupAccentRed),
                DnsProbeVerdict.NoAnswer => ("Не отвечает", DnsYellow),
                _ => ("Ответ не распознан", DnsYellow)
            };
            var line = ComponentText(probeText, 12, FontWeights.SemiBold, new SolidColorBrush(probeColor));
            line.Margin = new Thickness(0, 3, 0, 0);
            info.Children.Add(line);
        }
        else if (_dnsProbing.Contains(server.Primary))
        {
            var line = ComponentText("Проверяю ответ и сервисы…", 12, FontWeights.Normal, ThemeBrush("BrushTextSecondary"));
            line.Margin = new Thickness(0, 3, 0, 0);
            info.Children.Add(line);
        }
        if (_dnsServices.TryGetValue(server.Primary, out var serviceResults))
            info.Children.Add(CreateServiceChips(serviceResults));
        grid.Children.Add(info);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (server.Primary != "dhcp")
        {
            bool checking = _dnsProbing.Contains(server.Primary);
            var check = new Button
            {
                Style = (Style)FindResource("OutlinePillButton"),
                MinWidth = 92,
                Margin = new Thickness(0, 0, server.IsCustom ? 4 : 0, 0),
                IsEnabled = !checking,
                ToolTip = "Проверить ответ сервера и доступность YouTube, Discord, ChatGPT, Gemini",
                Content = checking ? "Проверяю…" : _dnsServices.ContainsKey(server.Primary) ? "Повторить" : "Проверить"
            };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(check, true);
            check.Click += (_, args) =>
            {
                args.Handled = true;
                _ = ProbeDnsServerAsync(server);
            };
            actions.Children.Add(check);
        }
        if (server.IsCustom)
        {
            var delete = new Button
            {
                Style = (Style)FindResource("IconButton"),
                Width = 30,
                Height = 30,
                ToolTip = "Удалить",
                Content = CreateComponentIcon("LucideTrash", 18, ComponentNeutral)
            };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(delete, true);
            delete.Click += (_, args) =>
            {
                args.Handled = true;
                ShowDeleteCustomDnsConfirmDialog(server);
            };
            actions.Children.Add(delete);
        }
        Grid.SetColumn(actions, 1);
        grid.Children.Add(actions);

        var row = new Button
        {
            Style = (Style)FindResource("ServiceRowButton"),
            Height = double.NaN,
            MinHeight = 56,
            Content = grid,
            ToolTip = active ? "Этот DNS уже включён" : "Нажмите, чтобы включить"
        };
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(row, true);
        row.Click += (_, _) =>
        {
            if (!active) ShowDnsConfirm(server);
        };
        return row;
    }

    private StackPanel CreateServiceChips(IReadOnlyList<DnsServiceResult> results)
    {
        int works = results.Count(r => r.Level == DnsServiceLevel.Works);
        int fails = results.Count(r => r.Level == DnsServiceLevel.Fails);
        var summaryColor = works == results.Count ? BackupAccentGreen : fails == results.Count ? BackupAccentRed : DnsYellow;
        var summaryText = works == results.Count
            ? "Открывается всё"
            : fails == results.Count
                ? "Ничего не открывается"
                : $"Открывается {works} из {results.Count}";

        var host = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        host.Children.Add(ComponentText(summaryText, 12.5, FontWeights.SemiBold, new SolidColorBrush(summaryColor)));

        var panel = new WrapPanel { Margin = new Thickness(0, 5, 0, 0) };
        foreach (var result in results)
        {
            var (color, icon) = result.Level switch
            {
                DnsServiceLevel.Works => (BackupAccentGreen, "LucideCheck"),
                DnsServiceLevel.Limited => (DnsYellow, "LucideCircleAlert"),
                _ => (BackupAccentRed, "LucideX")
            };
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            var glyph = CreateComponentIcon(icon, 13, color);
            glyph.Margin = new Thickness(0, 0, 5, 0);
            glyph.VerticalAlignment = VerticalAlignment.Center;
            content.Children.Add(glyph);
            content.Children.Add(ComponentText(result.Name, 12, FontWeights.SemiBold, new SolidColorBrush(color)));
            panel.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(8, 3, 10, 3),
                Margin = new Thickness(0, 0, 6, 6),
                Background = new SolidColorBrush(Color.FromArgb(0x1A, color.R, color.G, color.B)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x4A, color.R, color.G, color.B)),
                BorderThickness = new Thickness(1),
                ToolTip = $"{result.Name}: {result.Detail}",
                Child = content
            });
        }
        host.Children.Add(panel);
        return host;
    }

    private static string DescribeDnsTags(DnsServerInfo server)
    {
        var parts = new List<string>();
        if (server.DohTemplate.Length > 0) parts.Add("DoH");
        if (server.Primary6.Length > 0) parts.Add("IPv6");
        foreach (var tag in server.Tags ?? [])
        {
            switch (tag)
            {
                case "ai": parts.Add("для ИИ"); break;
                case "adblock": parts.Add("без рекламы"); break;
                case "family": parts.Add("семейный"); break;
                case "unstable": parts.Add("часто подменяется"); break;
            }
        }
        return string.Join(", ", parts.Distinct());
    }

    private async Task ProbeDnsServerAsync(DnsServerInfo server)
    {
        if (_dnsProbing.Contains(server.Primary)) return;
        int version = _dnsViewVersion;
        _dnsProbing.Add(server.Primary);
        _dnsProbes.Remove(server.Primary);
        _dnsServices.Remove(server.Primary);
        LoadDnsServers();
        try
        {
            var report = await DnsServiceCheckService.CheckAsync(server);
            _dnsProbes[server.Primary] = report.Probe;
            _dnsServices[server.Primary] = report.Services;
        }
        catch (Exception ex)
        {
            UiLog($"DNS: проверка {server.Primary} не удалась: {ex.Message}");
            _dnsProbes[server.Primary] = new DnsProbeResult(DnsProbeVerdict.Error, 0, ex.Message);
        }
        finally
        {
            _dnsProbing.Remove(server.Primary);
        }
        if (version == _dnsViewVersion) LoadDnsServers();
    }

    private void ShowDnsConfirm(DnsServerInfo server)
    {
        if (_dnsBusy || _dnsConfirmOpen) return;
        _dnsConfirmOpen = true;
        SmoothClear(DnsResultHost);

        bool toSystem = server.Primary == "dhcp";
        var body = new StackPanel();
        body.Children.Add(new TextBlock
        {
            Text = toSystem ? "Вернуть DNS по умолчанию?" : $"Включить «{server.Name}»?",
            FontFamily = (System.Windows.Media.FontFamily)FindResource("FontAccent"),
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeBrush("BrushTextPrimary"),
            TextWrapping = TextWrapping.Wrap
        });

        string message = toSystem
            ? "Адреса DNS будут браться у роутера или провайдера."
            : server.DohTemplate.Length > 0
                ? $"{server.Primary} · {server.Secondary}. Запросы пойдут по защищённому каналу DoH."
                : $"{server.Primary} · {server.Secondary}. Запросы пойдут без шифрования.";
        var text = ComponentText(message.Replace(" · .", "."), 12, FontWeights.Normal, ThemeBrush("BrushTextSecondary"));
        text.TextWrapping = TextWrapping.Wrap;
        text.Margin = new Thickness(0, 4, 0, 0);
        body.Children.Add(text);

        if (!toSystem && (server.Tags?.Contains("unstable") ?? false))
        {
            var plate = CreateVersionWarning("У части провайдеров ответы этого DNS подменяются. Перед включением NetFix это проверит.");
            plate.Margin = new Thickness(0, 10, 0, 0);
            body.Children.Add(plate);
        }

        var apply = CreateComponentButton("Включить", filled: true);
        apply.MinWidth = 112;
        apply.Click += (_, _) =>
        {
            CloseDnsConfirm();
            _ = ApplyDnsServerAsync(server);
        };
        var cancel = CreateComponentButton("Отмена", filled: false);
        cancel.Margin = new Thickness(8, 0, 0, 0);
        cancel.Click += (_, _) => CloseDnsConfirm();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(apply);
        buttons.Children.Add(cancel);
        body.Children.Add(buttons);

        var confirmCard = new Border
        {
            Background = ThemeBrush("BrushSurface"),
            BorderBrush = ThemeBrush("BrushBorder"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(20),
            Padding = new Thickness(14),
            Margin = new Thickness(0, 0, 0, 12),
            Child = body
        };
        AddCardGlow(confirmCard, GrayTileGlow());
        SmoothShow(DnsConfirmHost, confirmCard);
        PlayEnterAnimation(DnsConfirmHost, 8, 0.2);
        DnsConfirmHost.BringIntoView();
    }

    private void CloseDnsConfirm()
    {
        SmoothClear(DnsConfirmHost);
        _dnsConfirmOpen = false;
    }

    private async Task ApplyDnsServerAsync(DnsServerInfo server, bool force = false)
    {
        if (_dnsBusy) return;
        _dnsBusy = true;
        int version = _dnsViewVersion;
        DnsProgress.Visibility = Visibility.Visible;
        if (!_dnsScanning)
            DnsInfoText.Text = server.Primary == "dhcp" ? "Возвращаю DNS по умолчанию…" : $"Проверяю {server.Name} и включаю…";
        SmoothClear(DnsResultHost);
        DnsApplyResult result;
        try
        {
            await BackupService.CreateAsync("Перед сменой DNS", isAuto: true, includeZapret: false);
            result = await DnsManagerService.ApplyCheckedAsync(server, force);
        }
        catch (Exception ex)
        {
            UiLog($"DNS: ошибка применения {server.Name}: {ex.Message}");
            result = new DnsApplyResult(false, false, $"Не удалось сменить DNS: {ex.Message}");
        }
        finally
        {
            if (!_dnsScanning) DnsProgress.Visibility = Visibility.Collapsed;
            _dnsBusy = false;
        }

        UiLog($"DNS: {server.Name}: {(result.Applied ? "применён" : "не применён")}: {result.Message}");
        if (result.Probe is not null) _dnsProbes[server.Primary] = result.Probe;
        if (version != _dnsViewVersion) return;
        LoadDnsServers();
        ShowDnsResult(result.Applied ? (result.Warning ? $"{server.Name}: включён с оговоркой" : $"{server.Name}: включён") : $"{server.Name}: не включён",
            result.Message, result.Applied, result.Warning,
            result.CanForce ? () => _ = ApplyDnsServerAsync(server, force: true) : null);
        if (result.Applied) ShowDnsBrowserHint();
    }

    private void ShowDnsBrowserHint()
    {
        if (!_settings.ShowDnsBrowserHint) return;
        ShowDialogCard(
            "Перезапустите браузер",
            "Браузер помнит старые адреса сайтов. Закройте его полностью и откройте снова или откройте нужный сайт в режиме инкогнито, чтобы новый DNS заработал.",
            "LucideGlobe",
            DialogTone.Normal,
            "Понятно",
            null,
            secondaryText: null,
            linkText: "Больше не показывать",
            onLink: () =>
            {
                _settings.ShowDnsBrowserHint = false;
                SettingsService.Save(_settings);
            });
    }

    private void StopDnsResultTimer()
    {
        _dnsResultTimer?.Stop();
        _dnsResultTimer = null;
    }

    private void ShowDnsResult(string title, string detail, bool ok, bool warning, Action? forceApply = null)
    {
        StopDnsResultTimer();
        var accent = !ok ? BackupAccentRed : warning ? DnsYellow : BackupAccentGreen;
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = CreateComponentIcon(ok && !warning ? "LucideCircleCheck" : "LucideCircleAlert", 18, accent);
        icon.VerticalAlignment = VerticalAlignment.Top;
        icon.Margin = new Thickness(0, 1, 8, 0);
        head.Children.Add(icon);

        var text = new StackPanel();
        text.Children.Add(ComponentText(title, 14, FontWeights.SemiBold, ThemeBrush("BrushTextPrimary")));
        var sub = ComponentText(detail, 12, FontWeights.Normal, ThemeBrush("BrushTextSecondary"));
        sub.TextWrapping = TextWrapping.Wrap;
        sub.Margin = new Thickness(0, 3, 0, 0);
        text.Children.Add(sub);
        if (forceApply is not null)
        {
            var force = new Button
            {
                Content = "Всё равно включить",
                Style = (Style)FindResource("TextLinkButton"),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 6, 0, 0)
            };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(force, true);
            force.Click += (_, _) =>
            {
                StopDnsResultTimer();
                SmoothClear(DnsResultHost);
                forceApply();
            };
            text.Children.Add(force);
        }
        Grid.SetColumn(text, 1);
        head.Children.Add(text);

        var close = new Button
        {
            Style = (Style)FindResource("CloseIconButton"),
            Width = 28,
            Height = 28,
            VerticalAlignment = VerticalAlignment.Top,
            ToolTip = "Закрыть"
        };
        close.Content = CreateCloseGlyph(close, 14);
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(close, true);
        close.Click += (_, _) =>
        {
            StopDnsResultTimer();
            SmoothClear(DnsResultHost);
        };
        Grid.SetColumn(close, 2);
        head.Children.Add(close);

        var resultCard = new Border
        {
            CornerRadius = new CornerRadius(20),
            Padding = new Thickness(12),
            Margin = new Thickness(0, 0, 0, 12),
            Background = new SolidColorBrush(Color.FromArgb(0x14, accent.R, accent.G, accent.B)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x38, accent.R, accent.G, accent.B)),
            BorderThickness = new Thickness(1),
            Child = head
        };
        AddCardGlow(resultCard, GrayTileGlow());
        SmoothShow(DnsResultHost, resultCard);
        PlayEnterAnimation(DnsResultHost, 8, 0.22);

        if (ok && !warning)
        {
            _dnsResultTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
            _dnsResultTimer.Tick += (_, _) =>
            {
                if (DnsResultHost.IsMouseOver) return;
                StopDnsResultTimer();
                SmoothClear(DnsResultHost);
            };
            _dnsResultTimer.Start();
        }
    }
}
