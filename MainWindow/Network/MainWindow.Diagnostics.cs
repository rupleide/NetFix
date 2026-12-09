using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shell;
using NetFix.Models;
using NetFix.Services;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;

namespace NetFix;

public partial class MainWindow
{
    private bool _diagRunning;

    public void ShowDiagnosticsTab()
    {
        bool alreadyOpen = DiagPage.IsVisible;
        MainPage.Visibility = Visibility.Collapsed;
        GamePage.Visibility = Visibility.Collapsed;
        FaqPage.Visibility = Visibility.Collapsed;
        ModsPage.Visibility = Visibility.Collapsed;
        DiagPage.Visibility = Visibility.Visible;

        DiagNavBtn.Foreground = NetFix.Services.ThemeService.WhiteBrush;
        GameNavBtn.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));
        FaqNavBtn.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));
        ModsNavBtn.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x88, 0x88, 0x88));

        if (alreadyOpen)
        {
            if (DiagHomeScreen.Visibility != Visibility.Visible)
                ShowDiagScreen(DiagHomeScreen);
            return;
        }

        SetCornerGlow(DiagCornerGlow);
        BuildDiagTiles();
        ApplyGlowToCards(DiagPage);
        StopConnectionAnalysis();
        StopJournal();
        BuildDiagFixes();
        DiagHomeScreen.Visibility = Visibility.Visible;
        DiagConnectionScreen.Visibility = Visibility.Collapsed;
        DiagAvailabilityScreen.Visibility = Visibility.Collapsed;
        DiagJournalScreen.Visibility = Visibility.Collapsed;
        PlayPageEnterAnimation(DiagPage, DiagCornerGlow, 18, 0.34);
    }

    private bool _diagIntroBuilt;

    private void BuildDiagIntro()
    {
        if (_diagIntroBuilt || _diagRunning || DiagResults.Children.Count > 0) return;
        _diagIntroBuilt = true;
        DiagResults.Children.Add(FaqGroupHeader("ЧТО ПРОВЕРИМ", first: true));
        var top = new UniformGrid { Columns = 2, Margin = new Thickness(-5, 0, -5, 0) };
        top.Children.Add(DiagCheckCard("TelegramLogoIcon", "Серверы Telegram", "Доступность пяти дата-центров по портам 443, 80 и 5222, задержка до каждого.", NetFix.Services.ThemeService.Rgb(0x38, 0xBD, 0xF8)));
        top.Children.Add(DiagCheckCard("DiscordLogoIcon", "Голос Discord", "Шлюз, медиасервер и UDP-порты голосовых каналов.", NetFix.Services.ThemeService.Rgb(0x81, 0x8C, 0xF8)));
        var bottom = new UniformGrid { Columns = 2, Margin = new Thickness(-5, 0, -5, 0) };
        bottom.Children.Add(DiagCheckCard("LucideGlobe", "DNS", "Не подменяет ли провайдер адреса сайтов: сравнение с защищённым DNS.", NetFix.Services.ThemeService.Rgb(0x2D, 0xD4, 0xBF)));
        bottom.Children.Add(DiagCheckCard("LucideShield", "DPI и замедление", "Режет ли провайдер соединения по имени сайта и замедляет ли загрузку медиа.", NetFix.Services.ThemeService.Rgb(0xA7, 0x8B, 0xFA)));
        DiagResults.Children.Add(top);
        DiagResults.Children.Add(bottom);
    }

    private Border DiagCheckCard(string iconKey, string title, string text, Color tint)
    {
        var iconBox = new Border
        {
            Width = 40, Height = 40, CornerRadius = new CornerRadius(12), VerticalAlignment = VerticalAlignment.Top,
            Background = FaqTintFill(tint, 0x2A),
            Child = new Grid { Children = { FaqTintedIcon(iconKey, 20, tint) }, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        var body = new StackPanel { Margin = new Thickness(14, 0, 0, 0) };
        body.Children.Add(FaqText(title, 14.5, primary: true));
        body.Children.Add(FaqText(text, 12.5, primary: false, top: 3));
        Grid.SetColumn(body, 1);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(iconBox);
        grid.Children.Add(body);
        var card = FaqGroup(grid, padding: 16);
        card.Margin = new Thickness(5, 0, 5, 10);
        AddCardGlow(card, TileGlow(tint, 24));
        return card;
    }

    private void BuildDiagTiles()
    {
        BuildDiagIntro();
        if (DiagTilesHost.Children.Count > 0) return;
        DiagTilesHost.Children.Add(DiagTile("LucideScanSearch", "Диагностика доступности",
            "Проверит, что блокирует провайдер: серверы Telegram, голос Discord, DNS и DPI. Около минуты.",
            NetFix.Services.ThemeService.Rgb(0x38, 0xBD, 0xF8), () => DiagCardAvailability_Click(this, new RoutedEventArgs())));
        DiagTilesHost.Children.Add(DiagTile("LucideActivity", "Анализ соединений",
            "Покажет в реальном времени, через что идёт трафик каждого приложения: Zapret, TgWsProxy, VPN или напрямую.",
            NetFix.Services.ThemeService.Rgb(0xA7, 0x8B, 0xFA), () => DiagCardTestConnection_Click(this, new RoutedEventArgs())));
        DiagTilesHost.Children.Add(DiagTile("LucideFileText", "Журнал работы",
            "Подробные логи NetFix, Zapret и TgWsProxy. Можно скопировать или сохранить для поддержки.",
            NetFix.Services.ThemeService.Rgb(0x2D, 0xD4, 0xBF), () => DiagCardJournal_Click(this, new RoutedEventArgs())));
    }

    private Button DiagTile(string iconKey, string title, string text, Color tint, Action onClick)
    {
        var iconBox = new Border
        {
            Width = 44, Height = 44, CornerRadius = new CornerRadius(13), HorizontalAlignment = HorizontalAlignment.Left,
            Background = FaqTintFill(tint, 0x2A),
            Child = new Grid { Children = { FaqTintedIcon(iconKey, 22, tint) }, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        var watermark = FaqTintedIcon(iconKey, 84, tint, 0.09);
        watermark.HorizontalAlignment = HorizontalAlignment.Right;
        watermark.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetRowSpan(watermark, 2);

        var body = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        body.Children.Add(FaqText(title, 16, primary: true));
        body.Children.Add(FaqText(text, 12.5, primary: false, top: 4));
        Grid.SetRow(body, 1);

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(watermark);
        grid.Children.Add(iconBox);
        grid.Children.Add(body);

        var button = new Button
        {
            Style = (Style)FindResource("GameTileButton"), Tag = TileGlow(tint, 28), Content = grid,
            Padding = new Thickness(18, 16, 16, 16), Margin = new Thickness(5, 0, 5, 0)
        };
        WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        button.Click += (_, _) => onClick();
        return button;
    }

    private void ShowDiagScreen(FrameworkElement screen)
    {
        if (screen != DiagConnectionScreen)
            StopConnectionAnalysis();
        if (screen != DiagJournalScreen)
            StopJournal();
        DiagJournalScreen.Visibility = screen == DiagJournalScreen ? Visibility.Visible : Visibility.Collapsed;
        DiagHomeScreen.Visibility = screen == DiagHomeScreen ? Visibility.Visible : Visibility.Collapsed;
        DiagConnectionScreen.Visibility = screen == DiagConnectionScreen ? Visibility.Visible : Visibility.Collapsed;
        DiagAvailabilityScreen.Visibility = screen == DiagAvailabilityScreen ? Visibility.Visible : Visibility.Collapsed;
        PlayEnterAnimation(screen, 12, 0.28);
    }

    private void DiagCardTestConnection_Click(object sender, RoutedEventArgs e)
    {
        ShowDiagScreen(DiagConnectionScreen);
        StartConnectionAnalysis();
    }

    private void DiagCardAvailability_Click(object sender, RoutedEventArgs e) => ShowDiagScreen(DiagAvailabilityScreen);

    private void DiagSubScreenBack_Click(object sender, RoutedEventArgs e) => ShowDiagScreen(DiagHomeScreen);

    private void DiagRunBtn_Click(object s, RoutedEventArgs e)
    {
        if (_diagRunning) return;
        _diagRunning = true;
        _discord.IsScanning = true;
        _discord.SetDiagnostics(0, 0);

        DiagRunBtn.IsHitTestVisible = false;
        DiagRunBtnText.Text = "Проверяю…";
        DiagProg.Value = 0;
        DiagProg.Visibility = Visibility.Visible;
        DiagProgLbl.Text = "Запускаю диагностику…";
        DiagResults.Children.Clear();

        Task.Run(async () =>
        {
            try
            {
                var report = await DiagnosticsEngine.RunFullDiagnosticsAsync(
                    (ratio, label) => Dispatcher.Invoke(() =>
                    {
                        DiagProg.Value = ratio * 100;
                        DiagProgLbl.Text = label;
                    }));
                Dispatcher.Invoke(() => RenderDiagReport(report));
            }
            catch (Exception ex)
            {
                Dispatcher.Invoke(() =>
                {
                    AppendLog($"Диагностика доступности: {ex.Message}", "error");
                    FinishDiagRun("Проверка не удалась, подробнее в логе");
                });
            }
        });
    }

    private void FinishDiagRun(string status)
    {
        _diagRunning = false;
        SoundService.Play(UiSound.Completion);
        DiagRunBtn.IsHitTestVisible = true;
        DiagRunBtnText.Text = "Проверить снова";
        DiagProg.Visibility = Visibility.Collapsed;
        DiagProgLbl.Text = status;
        _discord.IsScanning = false;
    }

    private void RenderDiagReport(DiagReport r)
    {
        DiagResults.Children.Clear();

        DiagResults.Children.Add(FaqGroupHeader("ИТОГ"));
        var verdicts = new StackPanel();
        var (_, title, detail, ck) = DiagnosticsEngine.HumanVerdict(r);
        verdicts.Children.Add(DiagVerdictRow("TelegramLogoIcon", title, detail, ck));
        verdicts.Children.Add(FaqSeparator());
        var (_, dtitle, ddetail, dck) = DiagnosticsEngine.DiscordVerdict(r);
        verdicts.Children.Add(DiagVerdictRow("DiscordLogoIcon", dtitle, ddetail, dck));
        DiagResults.Children.Add(GlowGroup(verdicts));

        if (r.AppStatus is { } a)
        {
            DiagResults.Children.Add(FaqGroupHeader("ПРИЛОЖЕНИЯ"));
            var apps = new StackPanel();
            apps.Children.Add(DiagAppRow("TelegramLogoIcon", "Telegram", a.TelegramRunning, a.TelegramProcName));
            apps.Children.Add(FaqSeparator());
            apps.Children.Add(DiagAppRow("DiscordLogoIcon", "Discord", a.DiscordRunning, a.DiscordProcName));
            apps.Children.Add(FaqSeparator());
            apps.Children.Add(DiagAppRow("LucideLayers", "Zapret", a.ZapretRunning, a.ZapretProcName));
            apps.Children.Add(FaqSeparator());
            apps.Children.Add(DiagAppRow("TelegramLogoIcon", "TgWsProxy", a.TgWsProxyRunning, a.TgWsProxyProcName));
            DiagResults.Children.Add(GlowGroup(apps));
        }

        if (r.DcResults.Count > 0)
        {
            DiagResults.Children.Add(FaqGroupHeader("СЕРВЕРЫ TELEGRAM"));
            var servers = new StackPanel { Margin = new Thickness(8) };
            var dcGroups = r.DcResults.GroupBy(d => d.DcId).OrderBy(g => g.Key).ToList();
            var grid = new UniformGrid { Columns = Math.Min(5, dcGroups.Count), Margin = new Thickness(-4, 0, -4, 0) };
            foreach (var dc in dcGroups)
                grid.Children.Add(DiagServerTile(dc.ToList()));
            servers.Children.Add(grid);
            if (r.AppStatus?.TgWsProxyRunning == true)
                servers.Children.Add(FaqText("TgWsProxy включён, Telegram работает через него. Проверка обращается к серверам напрямую, мимо прокси, поэтому они могут быть «недоступны». Это нормально.", 12.5, primary: false, top: 10));
            DiagResults.Children.Add(GlowGroup(servers, padding: 0));
        }

        DiagResults.Children.Add(FaqGroupHeader("ВАЖНО"));
        var note = new Grid { Margin = new Thickness(10, 0, 10, 0), MinHeight = 46 };
        note.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        note.ColumnDefinitions.Add(new ColumnDefinition());
        note.Children.Add(FaqIcon("LucideInfo"));
        var noteText = FaqText("Отправка файлов в Telegram через TgWsProxy может идти медленно, без VPN это не исправить. Просмотр и загрузка фото, видео и стикеров работают нормально.", 12.5, primary: false);
        noteText.Margin = new Thickness(0, 10, 0, 10);
        noteText.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(noteText, 1);
        note.Children.Add(noteText);
        DiagResults.Children.Add(GlowGroup(note));

        PlayEnterAnimation(DiagResults, 12, 0.3);
        FinishDiagRun("Готово · " + DateTime.Now.ToString("HH:mm"));
        _discord.SetAllGood(r.AppStatus?.ZapretRunning == true, r.AppStatus?.TgWsProxyRunning == true);
    }

    private static readonly SolidColorBrush DiagGreen = CreateFrozenBrush(0x22, 0xC5, 0x5E);
    private static readonly SolidColorBrush DiagYellow = CreateFrozenBrush(0xEA, 0xB3, 0x08);
    private static readonly SolidColorBrush DiagRed = CreateFrozenBrush(0xEF, 0x44, 0x44);
    private static readonly SolidColorBrush DiagGray = CreateFrozenBrush(0xA1, 0xA1, 0xAA);

    private static SolidColorBrush DiagStatusBrush(string key) => key switch
    {
        "green" => DiagGreen,
        "yellow" => DiagYellow,
        "red" => DiagRed,
        _ => DiagGray
    };

    private Grid DiagVerdictRow(string iconKey, string title, string detail, string colorKey)
    {
        var row = new Grid { Margin = new Thickness(10, 0, 10, 0), MinHeight = 58 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(FaqIcon(iconKey));

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 9, 12, 9) };
        text.Children.Add(FaqText(title, 14, primary: true));
        if (!string.IsNullOrWhiteSpace(detail))
            text.Children.Add(FaqText(detail.Replace('\n', ' '), 12.5, primary: false, top: 2));
        Grid.SetColumn(text, 1);
        row.Children.Add(text);

        var dot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = DiagStatusBrush(colorKey), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(dot, 2);
        row.Children.Add(dot);
        return row;
    }

    private Grid DiagAppRow(string iconKey, string name, bool running, string? procName)
    {
        var row = new Grid { Margin = new Thickness(10, 0, 10, 0), Height = 46 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(FaqIcon(iconKey));

        var title = FaqText(name, 14, primary: true);
        title.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(title, 1);
        row.Children.Add(title);

        var status = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        status.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 6, Height = 6, Margin = new Thickness(0, 1, 7, 0), VerticalAlignment = VerticalAlignment.Center,
            Fill = running ? DiagGreen : DiagGray
        });
        string label = running ? (string.IsNullOrEmpty(procName) ? "Запущен" : $"Запущен · {procName}") : "Не запущен";
        status.Children.Add(FaqText(label, 12.5, primary: false));
        Grid.SetColumn(status, 2);
        row.Children.Add(status);
        return row;
    }

    private Border DiagServerTile(List<DcResult> checks)
    {
        var dc = checks[0];
        var ok = checks.Where(c => c.Ok && c.LatencyMs.HasValue).ToList();
        int? ping = ok.Count > 0 ? (int)Math.Round(ok.Min(c => c.LatencyMs!.Value)) : null;
        var brush = ping is null ? DiagRed : ok.Count < checks.Count ? DiagYellow : ping <= 100 ? DiagGreen : ping <= 200 ? DiagYellow : DiagRed;

        var head = new Grid();
        head.Children.Add(FaqText($"DC {dc.DcId}", 14, primary: true));
        head.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 7, Height = 7, Fill = brush,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center
        });

        var stack = new StackPanel();
        stack.Children.Add(head);
        stack.Children.Add(FaqText(dc.Ip, 11.5, primary: false, top: 6));
        var ms = FaqText(ping is null ? "Недоступен" : $"{ping} мс", 12.5, primary: true, top: 2);
        ms.Foreground = brush;
        stack.Children.Add(ms);
        stack.Children.Add(FaqText($"Портов: {ok.Count} из {checks.Count}", 11.5, primary: false, top: 1));

        return new Border
        {
            Background = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x16, 0x16, 0x16)),
            BorderBrush = (Brush)FindResource("BrushBorder"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(4),
            Child = stack
        };
    }
}
