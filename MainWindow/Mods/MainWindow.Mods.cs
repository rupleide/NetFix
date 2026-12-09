using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using NetFix.Models;
using NetFix.Services;
using NetFix.Services.Mods;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using Brushes = System.Windows.Media.Brushes;
using TextBox = System.Windows.Controls.TextBox;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;

namespace NetFix;

public partial class MainWindow
{
    private bool _modsStrategyShowActiveOnly;
    private readonly HashSet<string> _modsExpanded = [];
    private string _modsStrategyNote = "";
    private List<ModEntry>? _modsHomeActiveShown;

    private static readonly (string[] Keys, string Icon)[] ModIconHints =
    [
        (["cloudflare", "калуд"], "LucideCloud"),
        (["league", "riot"], "LucideSwords"),
        (["chatg", "gemin", "openai"], "LucideBot"),
        (["twitter", "твитер", "x/"], "LucideAtSign"),
        (["tiktok", "тик ток", "тикток"], "LucideSmartphone"),
        (["sky", "скай", "ская"], "LucideFeather"),
        (["sample", "семпл"], "LucideAudioWaveform"),
        (["ea &", "origin", "photon", "steam", "epic"], "LucideGamepad2"),
        (["dns_malw", "malw"], "LucideServer"),
        (["geo_hide", "geohide"], "LucideMapPin"),
        (["для всего"], "LucideGlobe"),
    ];

    private string ModIcon(ModEntry mod)
    {
        if (!string.IsNullOrWhiteSpace(mod.Icon) && TryFindResource(mod.Icon) is Geometry) return mod.Icon;
        string probe = $"{mod.Name} {System.IO.Path.GetFileName(mod.FolderPath)}".ToLowerInvariant();
        foreach (var (keys, icon) in ModIconHints)
            if (keys.Any(probe.Contains)) return icon;
        return ModTypeIcon(mod.Type);
    }

    private static string ModTypeTitle(ModType type) => type switch
    {
        ModType.Strategy => ".bat-стратегия",
        ModType.List => "Список доменов",
        ModType.Hosts => "Hosts-файл",
        _ => "Мод"
    };

    private static string ModTypeIcon(ModType type) => type switch
    {
        ModType.Strategy => "LucideLayers",
        ModType.List => "LucideList",
        ModType.Hosts => "LucideFileText",
        _ => "LucideLayoutGrid"
    };

    private string ModCountLine(ModType type)
    {
        int all = _allMods.Count(m => m.Type == type);
        int on = _allMods.Count(m => m.Type == type && m.IsActive);
        return all == 0 ? "Пока нет модов" : $"Включено {on} из {all}";
    }

    private void RenderModsHome()
    {
        ModsHomeContent.Children.Clear();
        ModsHomeContent.Children.Add(FaqGroupHeader("ВЫБЕРИТЕ РАЗДЕЛ", first: true));

        var tiles = new UniformGrid { Columns = 2, Margin = new Thickness(-5, 0, -5, 0) };
        tiles.Children.Add(ModsTile("LucideLayers", ".bat-стратегии", "Готовые способы обхода для игр и сервисов", ModCountLine(ModType.Strategy), ModTint(ModType.Strategy), () => ModsCardStrategies_Click(this, new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent))));
        tiles.Children.Add(ModsTile("LucideList", "Списки доменов", "Какие сайты пускать через Zapret или исключать", ModCountLine(ModType.List), ModTint(ModType.List), () => ChoiceDomainLists_Click(this, new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent))));
        tiles.Children.Add(ModsTile("LucideFileText", "Hosts-файлы", "Подмена адресов сайтов и сервисов", ModCountLine(ModType.Hosts), ModTint(ModType.Hosts), () => ChoiceHostsLists_Click(this, new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent))));
        tiles.Children.Add(ModsTile("LucideSlidersHorizontal", "Редактор файлов", "Правка .bat и .txt прямо в NetFix", "Списки и стратегии Zapret", NetFix.Services.ThemeService.Rgb(0xE4, 0xE4, 0xE7), () => ModsCardEditor_Click(this, new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent))));
        ModsHomeContent.Children.Add(tiles);

        ModsHomeContent.Children.Add(FaqGroupHeader("ВКЛЮЧЁННЫЕ МОДЫ"));
        _modsHomeActiveShown ??= _allMods.Where(m => m.IsActive).OrderBy(m => m.Type).ThenBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var active = _modsHomeActiveShown;
        var list = new StackPanel();
        foreach (var mod in active.Take(5))
        {
            if (list.Children.Count > 0) list.Children.Add(FaqSeparator());
            list.Children.Add(ModSwitchRow(mod, $"{ModTypeTitle(mod.Type)} · {ModMetaLine(mod)}"));
        }
        if (active.Count == 0)
            list.Children.Add(ConnNote("Ни один мод не включён. Включить можно в разделах выше."));
        list.Children.Add(FaqSeparator());
        list.Children.Add(FaqLinkRow("LucideLayoutGrid", active.Count > 5 ? $"Все моды · ещё {active.Count - 5}" : "Все моды", "Включённые моды всех разделов",
            () => ModsCardMyMods_Click(this, new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent))));
        ModsHomeContent.Children.Add(GlowGroup(list));

        ModsHomeContent.Children.Add(FaqGroupHeader("ПОМОЩЬ"));
        var help = new StackPanel();
        help.Children.Add(FaqLinkRow("LucideStar", "Добавить рекомендуемые моды", "Лучшие списки доменов и hosts-моды для обхода",
            ShowRecommendedModsDialog));
        help.Children.Add(FaqSeparator());
        help.Children.Add(FaqLinkRow("LucideRotateCcw", "Восстановить стандартные моды", "Скачать исходный набор, если моды пропали или сломались",
            ShowRestoreStandardModsDialog));
        help.Children.Add(FaqSeparator());
        help.Children.Add(FaqQuestionItem(new FaqQuestion("Как работают моды",
        [
            "Мод - это набор для Zapret: .bat-стратегия под конкретную игру или сервис, список доменов или hosts-файл.",
            "Включите мод переключателем, NetFix сразу добавит его в Zapret. Стратегия появится в списке «Стратегия» в «Сервисах», списки доменов и hosts запишутся в файлы.",
            "Списки доменов начинают работать после перезапуска Zapret. Hosts-файл действует сразу, но браузер может подхватить его только после своего перезапуска.",
            "Свои моды можно создать кнопкой «Создать», а чужие - добавить через «Импорт» из файла .netfix-mod."
        ]), null));
        help.Children.Add(FaqSeparator());
        help.Children.Add(FaqLinkRow("TelegramLogoIcon", "Ещё моды - в Telegram-канале NetFix", "Пользователи делятся рабочими стратегиями и списками",
            () => OpenTelegramChannel_Click(this, new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent))));
        ModsHomeContent.Children.Add(GlowGroup(help));
    }

    private static string ModMetaLine(ModEntry mod)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(mod.Author)) parts.Add(mod.Author);
        if (!string.IsNullOrWhiteSpace(mod.Version)) parts.Add(mod.Version.StartsWith('v') ? mod.Version : $"v{mod.Version}");
        if (mod.IsAutoMod) parts.Add("обновляется сам");
        return parts.Count == 0 ? "без описания" : string.Join(" · ", parts);
    }

    private static Color ModTint(ModType type) => type switch
    {
        ModType.Strategy => NetFix.Services.ThemeService.Rgb(0x38, 0xBD, 0xF8),
        ModType.List => NetFix.Services.ThemeService.Rgb(0x81, 0x8C, 0xF8),
        ModType.Hosts => NetFix.Services.ThemeService.Rgb(0x2D, 0xD4, 0xBF),
        _ => NetFix.Services.ThemeService.Rgb(0xE4, 0xE4, 0xE7)
    };

    private FrameworkElement ModIconBox(ModEntry mod)
    {
        var tint = ModTint(mod.Type);
        return new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(9), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            Background = FaqTintFill(tint, 0x24),
            Child = new Grid { Children = { FaqTintedIcon(ModIcon(mod), 16, tint) }, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
    }

    private Border ModTypeGroup(UIElement content, ModType type, double topMargin = 0)
    {
        var card = FaqGroup(content, topMargin, 4);
        AddCardGlow(card, TileGlow(ModTint(type), 20));
        return card;
    }

    private Border ModCountPill(string count, Color tint) => new()
    {
        HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 2, 8, 3), Margin = new Thickness(0, 7, 0, 0),
        Background = FaqTintFill(tint, 0x1F),
        Child = new TextBlock { Text = count, FontFamily = (FontFamily)FindResource("FontText"), FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(tint) }
    };

    private Button ModsTile(string icon, string title, string desc, string count, Color tint, Action onClick)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var watermark = FaqTintedIcon(icon, 76, tint, 0.08);
        watermark.HorizontalAlignment = HorizontalAlignment.Right;
        watermark.VerticalAlignment = VerticalAlignment.Center;
        watermark.Margin = new Thickness(0, 0, 26, 0);
        Grid.SetColumnSpan(watermark, 3);
        grid.Children.Add(watermark);
        grid.Children.Add(new Border
        {
            Width = 44, Height = 44, CornerRadius = new CornerRadius(13), VerticalAlignment = VerticalAlignment.Center,
            Background = FaqTintFill(tint, 0x2A),
            Child = new Grid { Children = { FaqTintedIcon(icon, 22, tint) }, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 8, 0) };
        text.Children.Add(FaqText(title, 15, primary: true));
        text.Children.Add(FaqText(desc, 12.5, primary: false, top: 2));
        text.Children.Add(ModCountPill(count, tint));
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        var chevron = FaqChevron();
        Grid.SetColumn(chevron, 2);
        grid.Children.Add(chevron);

        var btn = new Button { Style = (Style)FindResource("GameTileButton"), Tag = TileGlow(tint, 28), Padding = new Thickness(16, 14, 14, 14), Margin = new Thickness(5, 0, 5, 10), Content = grid };
        WindowChrome.SetIsHitTestVisibleInChrome(btn, true);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private CheckBox ModSwitchRow(ModEntry mod, string subtitle)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(ModIconBox(mod));
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(FaqText(mod.Name, 14, primary: true));
        text.Children.Add(FaqText(subtitle, 12.5, primary: false, top: 2));
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        string key = mod.FolderPath;
        if (_modSwitchRowCache.TryGetValue(key, out var cached))
        {
            DetachFromParent(cached);
            cached.Content = grid;
            if (cached.IsChecked != mod.IsActive) cached.IsChecked = mod.IsActive;
            return cached;
        }
        var row = new CheckBox { Style = (Style)FindResource("SettingsSwitchRow"), Content = grid, IsChecked = mod.IsActive };
        WindowChrome.SetIsHitTestVisibleInChrome(row, true);
        row.Checked += (_, _) => { if (FindModByFolder(key) is { } current) SetModActive(current, true); };
        row.Unchecked += (_, _) => { if (FindModByFolder(key) is { } current) SetModActive(current, false); };
        _modSwitchRowCache[key] = row;
        return row;
    }

    private readonly Dictionary<string, CheckBox> _modSwitchRowCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Button> _modToggleCache = new(StringComparer.OrdinalIgnoreCase);

    private ModEntry? FindModByFolder(string folder) =>
        _allMods.FirstOrDefault(m => string.Equals(m.FolderPath, folder, StringComparison.OrdinalIgnoreCase));

    private static void DetachFromParent(FrameworkElement element)
    {
        switch (element.Parent)
        {
            case System.Windows.Controls.Panel panel:
                panel.Children.Remove(element);
                break;
            case ContentControl control:
                control.Content = null;
                break;
            case Decorator decorator:
                decorator.Child = null;
                break;
        }
    }

    private void SetModActive(ModEntry mod, bool active)
    {
        if (mod.IsActive == active) return;
        ToggleModActive(mod, active);
        if (ModsHomeScreen.Visibility == Visibility.Visible)
            Dispatcher.BeginInvoke(RenderModsHome, System.Windows.Threading.DispatcherPriority.Background);
    }

    private ModType _modsListType = ModType.Strategy;

    private static string ModsListTitle(ModType type) => type switch
    {
        ModType.Strategy => ".bat-стратегии",
        ModType.List => "Списки доменов",
        _ => "Hosts-файлы"
    };

    private void ShowModsStrategies() => ShowModsTypeList(ModType.Strategy);

    private bool _modsAllMode;
    private ModType? _modsAllType;
    private string _modsQuery = "";
    private readonly WrapPanel _modsAllFilters = new() { Margin = new Thickness(0, 0, 0, 10) };
    private readonly StackPanel _modsAllList = new();
    private Border? _modsAllSearch;

    private void ShowModsAll()
    {
        _modsAllMode = true;
        _modsStrategyNote = "";
        _currentModsTab = _modsAllType ?? ModType.Strategy;
        ShowModsSubScreen(ModsStrategyListScreen, "Все моды");
        ModsStrategyContent.Children.Clear();
        ModsStrategyContent.Children.Add(_modsAllFilters);
        ModsStrategyContent.Children.Add(_modsAllSearch ??= ModsSearchBox());
        ModsStrategyContent.Children.Add(_modsAllList);
        ModsStrategyScroll.ScrollToVerticalOffset(0);
        RenderModsAll();
        PlayEnterAnimation(ModsStrategyListScreen, 12, 0.28);
    }

    private Border ModsSearchBox()
    {
        var search = CreateSearchBox("Поиск по названию, автору или описанию", compact: false, query =>
        {
            _modsQuery = query;
            RenderModsAll();
        });
        search.Margin = new Thickness(0, 0, 0, 4);
        return search;
    }

    private void RenderModsAll()
    {
        double offset = ModsStrategyScroll.VerticalOffset;
        _modsAllFilters.Children.Clear();
        void Filter(ModType? type, string title, int count)
        {
            bool selected = _modsAllType == type;
            var pill = new Button { Style = (Style)FindResource(selected ? "PillButton" : "OutlinePillButton"), Margin = new Thickness(0, 0, 8, 0) };
            pill.Content = new TextBlock { Text = $"{title} {count}" };
            WindowChrome.SetIsHitTestVisibleInChrome(pill, true);
            pill.Click += (_, _) =>
            {
                if (_modsAllType == type) return;
                _modsAllType = type;
                _currentModsTab = type ?? ModType.Strategy;
                RenderModsAll();
            };
            _modsAllFilters.Children.Add(pill);
        }
        Filter(null, "Все", _allMods.Count(m => m.Type != ModType.Build));
        Filter(ModType.Strategy, "Стратегии", _allMods.Count(m => m.Type == ModType.Strategy));
        Filter(ModType.List, "Списки", _allMods.Count(m => m.Type == ModType.List));
        Filter(ModType.Hosts, "Hosts", _allMods.Count(m => m.Type == ModType.Hosts));

        _modsAllList.Children.Clear();
        bool Matches(ModEntry mod) => _modsQuery.Length == 0
            || mod.Name.Contains(_modsQuery, StringComparison.CurrentCultureIgnoreCase)
            || (mod.Author?.Contains(_modsQuery, StringComparison.CurrentCultureIgnoreCase) ?? false)
            || (mod.Description?.Contains(_modsQuery, StringComparison.CurrentCultureIgnoreCase) ?? false);

        int shownTotal = 0;
        foreach (var type in new[] { ModType.Strategy, ModType.List, ModType.Hosts })
        {
            if (_modsAllType is { } only && only != type) continue;
            var mods = _allMods.Where(m => m.Type == type && Matches(m))
                .OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            if (mods.Count == 0) continue;
            shownTotal += mods.Count;
            _modsAllList.Children.Add(FaqGroupHeader(type switch { ModType.Strategy => ".BAT-СТРАТЕГИИ", ModType.List => "СПИСКИ ДОМЕНОВ", _ => "HOSTS-ФАЙЛЫ" }));
            var list = new StackPanel();
            foreach (var mod in mods)
            {
                if (list.Children.Count > 0) list.Children.Add(FaqSeparator());
                list.Children.Add(ModStrategyRow(mod));
            }
            _modsAllList.Children.Add(ModTypeGroup(list, type));
        }
        if (shownTotal == 0)
        {
            _modsAllList.Children.Add(FaqGroupHeader("МОДЫ"));
            _modsAllList.Children.Add(GlowGroup(new StackPanel { Children = { ConnNote(_modsQuery.Length > 0 ? "Ничего не найдено. Попробуйте другое слово." : "Модов пока нет. Нажмите «Создать» или «Импорт» сверху.") } }));
        }
        ModsStrategyScroll.ScrollToVerticalOffset(offset);
    }

    private void ShowModsTypeList(ModType type)
    {
        _modsAllMode = false;
        if (_modsListType != type)
        {
            _modsStrategyShowActiveOnly = false;
            _modsStrategyNote = "";
            ModsStrategyScroll.ScrollToVerticalOffset(0);
        }
        _modsListType = type;
        _currentModsTab = type;
        ShowModsSubScreen(ModsStrategyListScreen, ModsListTitle(type));
        RenderModsStrategies();
        PlayEnterAnimation(ModsStrategyListScreen, 12, 0.28);
    }

    private string ModsListInfo() => _modsListType switch
    {
        ModType.Strategy => "Включённая стратегия появляется в списке «Стратегия» в «Сервисах». «Использовать» - сразу запустить Zapret с ней.",
        ModType.List => "Включённый список сразу записывается в файлы Zapret и заработает после перезапуска Zapret.",
        _ => "Включённый мод NetFix сразу записывает в системный файл hosts. Браузер подхватит изменения после перезапуска."
    };

    private void RenderModsStrategies()
    {
        if (_modsAllMode)
        {
            RenderModsAll();
            return;
        }
        double offset = ModsStrategyScroll.VerticalOffset;
        ModsStrategyContent.Children.Clear();
        var type = _modsListType;
        var mods = _allMods.Where(m => m.Type == type)
            .OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        int onCount = mods.Count(m => m.IsActive);
        if (_modsStrategyShowActiveOnly && onCount == 0) _modsStrategyShowActiveOnly = false;

        var filters = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        void Filter(bool activeOnly, string title)
        {
            bool selected = _modsStrategyShowActiveOnly == activeOnly;
            var pill = new Button { Style = (Style)FindResource(selected ? "PillButton" : "OutlinePillButton"), Margin = new Thickness(0, 0, 8, 0) };
            pill.Content = new TextBlock { Text = title };
            WindowChrome.SetIsHitTestVisibleInChrome(pill, true);
            pill.Click += (_, _) =>
            {
                if (_modsStrategyShowActiveOnly == activeOnly) return;
                _modsStrategyShowActiveOnly = activeOnly;
                RenderModsStrategies();
            };
            filters.Children.Add(pill);
        }
        Filter(false, $"Все {mods.Count}");
        if (onCount > 0) Filter(true, $"Включённые {onCount}");
        ModsStrategyContent.Children.Add(filters);

        bool needsRestart = type == ModType.List && _listsDirty && ZapretServiceController.IsWinwsRunning();
        bool hasNote = !string.IsNullOrEmpty(_modsStrategyNote);
        var infoRow = new Grid { Margin = new Thickness(8, 8, 0, 0), MinHeight = 28 };
        infoRow.ColumnDefinitions.Add(new ColumnDefinition());
        infoRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        string infoText = hasNote ? _modsStrategyNote
            : needsRestart ? "Списки изменены. Перезапустите Zapret, чтобы они заработали."
            : ModsListInfo();
        var info = FaqText(infoText, 12.5, primary: hasNote || needsRestart);
        info.VerticalAlignment = VerticalAlignment.Center;
        infoRow.Children.Add(info);
        if (needsRestart)
        {
            var restart = ModActionButton("Перезапустить Zapret", "PillButton", () => RunModsZapretAsync(RestartZapretFromModsAsync));
            restart.Margin = new Thickness(12, 0, 0, 0);
            restart.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(restart, 1);
            infoRow.Children.Add(restart);
        }
        ModsStrategyContent.Children.Add(infoRow);

        ModsStrategyContent.Children.Add(FaqGroupHeader(type switch { ModType.Strategy => "СТРАТЕГИИ", ModType.List => "СПИСКИ", _ => "МОДЫ HOSTS" }));
        var shown = _modsStrategyShowActiveOnly ? mods.Where(m => m.IsActive).ToList() : mods;
        var list = new StackPanel();
        foreach (var mod in shown)
        {
            if (list.Children.Count > 0) list.Children.Add(FaqSeparator());
            list.Children.Add(ModStrategyRow(mod));
        }
        if (shown.Count == 0)
            list.Children.Add(ConnNote("Модов пока нет. Нажмите «Создать» или «Импорт» сверху."));
        ModsStrategyContent.Children.Add(ModTypeGroup(list, type));

        if (type == ModType.Hosts)
        {
            ModsStrategyContent.Children.Add(FaqGroupHeader("ФАЙЛ HOSTS"));
            var hosts = new StackPanel();
            hosts.Children.Add(FaqLinkRow("LucideFileText", "Показать файл hosts", "Открыть папку с системным файлом в проводнике",
                () => HostsOpenFolderBtn_Click(this, new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent))));
            hosts.Children.Add(FaqSeparator());
            hosts.Children.Add(FaqLinkRow("LucideRotateCcw", "Пересоздать файл hosts", "Вернуть стандартный файл Windows, все hosts-моды выключатся",
                () => HostsResetBtn_Click(this, new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent))));
            ModsStrategyContent.Children.Add(ModTypeGroup(hosts, type));
        }

        var more = new StackPanel();
        string moreTitle = type switch { ModType.Strategy => "Ещё стратегии", ModType.List => "Ещё списки", _ => "Ещё hosts-моды" };
        more.Children.Add(FaqLinkRow("TelegramLogoIcon", $"{moreTitle} - в Telegram-канале NetFix", "В комментариях пользователи делятся модами",
            () => OpenTelegramChannel_Click(this, new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent))));
        ModsStrategyContent.Children.Add(ModTypeGroup(more, type, topMargin: 14));

        ModsStrategyScroll.ScrollToVerticalOffset(offset);
    }

    private bool _modsZapretBusy;

    private async Task RunModsZapretAsync(Func<Task> action)
    {
        if (_modsZapretBusy) return;
        _modsZapretBusy = true;
        RenderModsStrategies();
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            _modsStrategyNote = $"Не получилось: {ex.Message}";
            AppendLog($"Ошибка при запуске Zapret из модов: {ex.Message}", "error");
        }
        finally
        {
            _modsZapretBusy = false;
            RenderModsStrategies();
        }
    }

    private async Task RestartZapretFromModsAsync()
    {
        if (!ZapretServiceController.IsWinwsRunning())
        {
            _listsDirty = false;
            _modsStrategyNote = "Zapret выключен, списки заработают при следующем запуске.";
            return;
        }
        if (string.IsNullOrEmpty(ZapretConfigService.LoadCache()?.CurrentConfig))
        {
            _modsStrategyNote = "Не знаю, с какой стратегией перезапускать, выберите стратегию в «Сервисах».";
            return;
        }
        _modsStrategyNote = "Перезапускаю Zapret…";
        RenderModsStrategies();
        bool ok = await RestartZapretForListsAsync();
        if (ok) _listsDirty = false;
        _modsStrategyNote = ok ? "Zapret перезапущен, списки работают." : $"Не получилось: {ZapretConfigService.LastApplyError ?? "Zapret не запустился"}";
    }

    private static string ModListTarget(ModEntry mod)
    {
        string file = mod.TargetFile ?? "";
        if (file.Contains("exclude", StringComparison.OrdinalIgnoreCase)) return "исключение";
        if (file.Contains("ipset", StringComparison.OrdinalIgnoreCase)) return "IP-адреса";
        if (file.StartsWith("list-general", StringComparison.OrdinalIgnoreCase)) return "через Zapret";
        return file;
    }

    private StackPanel ModStrategyRow(ModEntry mod)
    {
        string dir = ModScanner.GetModDirName(mod);
        string batName = ZapretConfigService.GetModBatName(dir);
        bool isCurrent = mod.Type == ModType.Strategy && ZapretConfigService.LoadCache()?.CurrentConfig == batName;
        bool running = isCurrent && ZapretServiceController.IsWinwsRunning();
        bool expanded = _modsExpanded.Contains(dir);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(ModIconBox(mod));

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        text.Children.Add(FaqText(mod.Name, 14, primary: true));
        string meta = ModMetaLine(mod);
        if (mod.Type == ModType.Strategy && !string.IsNullOrEmpty(mod.SourceFileName)) meta += $" · {mod.SourceFileName}";
        else if (mod.Type == ModType.List && ModListTarget(mod) is { Length: > 0 } target) meta += $" · {target}";
        text.Children.Add(FaqText(meta, 12.5, primary: false, top: 2));
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        if (isCurrent)
        {
            var status = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            status.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = 6, Height = 6, Margin = new Thickness(0, 1, 7, 0), VerticalAlignment = VerticalAlignment.Center,
                Fill = running ? DiagGreen : DiagGray
            });
            status.Children.Add(FaqText(running ? "Работает сейчас" : "Выбрана, Zapret выключен", 12.5, primary: false));
            Grid.SetColumn(status, 2);
            grid.Children.Add(status);
        }

        var turn = new RotateTransform(expanded ? 180 : 0);
        var chevron = FaqChevron("LucideChevronDown", turn);
        chevron.Margin = new Thickness(0, 0, 12, 0);
        Grid.SetColumn(chevron, 3);
        grid.Children.Add(chevron);

        string key = mod.FolderPath;
        if (_modToggleCache.TryGetValue(key, out var toggle))
        {
            DetachFromParent(toggle);
        }
        else
        {
            toggle = new Button { Style = (Style)FindResource("ServiceSwitch"), VerticalAlignment = VerticalAlignment.Center, Tag = mod.IsActive ? "On" : "Off" };
            WindowChrome.SetIsHitTestVisibleInChrome(toggle, true);
            toggle.Click += (_, e) =>
            {
                e.Handled = true;
                if (FindModByFolder(key) is { } current) ToggleModActive(current, !current.IsActive);
            };
            _modToggleCache[key] = toggle;
        }
        string tag = mod.IsActive ? "On" : "Off";
        if (!Equals(toggle.Tag, tag)) toggle.Tag = tag;
        toggle.ToolTip = mod.Type != ModType.Strategy ? null : mod.IsActive ? "В списке стратегий Zapret, нажмите, чтобы убрать" : "Добавить в список стратегий Zapret";
        Grid.SetColumn(toggle, 4);
        grid.Children.Add(toggle);

        var header = new Button { Style = (Style)FindResource("FaqRowButton"), Content = grid };
        WindowChrome.SetIsHitTestVisibleInChrome(header, true);

        var details = new StackPanel { Margin = new Thickness(44, 0, 10, 12) };
        if (!string.IsNullOrWhiteSpace(mod.Description))
            details.Children.Add(FaqText(mod.Description, 13, primary: false));
        var actions = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        if (mod.Type == ModType.Strategy && !running && IsStrategyModCompatible(mod))
        {
            var use = ModActionButton("Использовать", "PillButton", () => RunModsZapretAsync(() => UseModStrategyAsync(mod)));
            actions.Children.Add(use);
        }
        actions.Children.Add(ModActionButton("Редактировать", "OutlinePillButton", () => EditModCard_Click(new Button { Tag = mod }, new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent))));
        actions.Children.Add(ModActionButton("Экспорт", "OutlinePillButton", () => ExportSingleMod_Click(new Button { Tag = mod }, new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent))));
        actions.Children.Add(ModActionButton("Открыть папку", "OutlinePillButton", () => OpenModLocation_Click(new Button { Tag = mod }, new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent))));
        if (!mod.IsAutoMod)
        {
            var delete = ModActionButton("Удалить", "OutlinePillButton", () => DeleteModCard_Click(new Button { Tag = mod }, new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)));
            actions.Children.Add(delete);
        }
        details.Children.Add(actions);

        var host = new Grid { ClipToBounds = true, Children = { details } };
        AnimateExpander(host, expanded, animate: false);
        if (expanded) SetRowHoverSuppressed(header, true);
        header.Click += (_, _) =>
        {
            bool open = !_modsExpanded.Contains(dir);
            if (open) _modsExpanded.Add(dir); else _modsExpanded.Remove(dir);
            SetRowHoverSuppressed(header, open);
            AnimateExpander(host, open, animate: true);
            var rotate = new DoubleAnimationUsingKeyFrames();
            rotate.KeyFrames.Add(new SplineDoubleKeyFrame(open ? 180 : 0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.3)), PanelOpenSpline));
            turn.BeginAnimation(RotateTransform.AngleProperty, rotate);
        };

        return new StackPanel { Children = { header, host } };
    }

    private Button ModActionButton(string text, string style, Action onClick)
    {
        var btn = new Button { Style = (Style)FindResource(style), Margin = new Thickness(0, 0, 8, 6) };
        btn.Content = new TextBlock { Text = text };
        WindowChrome.SetIsHitTestVisibleInChrome(btn, true);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private Button ModActionButton(string text, string style, Func<Task> onClick)
    {
        var btn = new Button { Style = (Style)FindResource(style), Margin = new Thickness(0, 0, 8, 6), IsEnabled = !_modsZapretBusy };
        btn.Content = new TextBlock { Text = text };
        WindowChrome.SetIsHitTestVisibleInChrome(btn, true);
        btn.Click += async (_, _) =>
        {
            try
            {
                await onClick();
            }
            catch (Exception ex)
            {
                AppendLog($"Ошибка действия «{text}»: {ex.Message}", "error");
            }
        };
        return btn;
    }

    private async Task UseModStrategyAsync(ModEntry mod)
    {
        if (string.IsNullOrEmpty(_settings.ZapretPath))
        {
            _modsStrategyNote = "Zapret не установлен, сначала установите его на главном экране.";
            RenderModsStrategies();
            return;
        }
        if (!mod.IsActive) ToggleModActive(mod, true);
        if (!mod.IsActive)
        {
            RenderModsStrategies();
            return;
        }

        string batName = ZapretConfigService.GetModBatName(ModScanner.GetModDirName(mod));
        _modsStrategyNote = $"Запускаю Zapret со стратегией «{mod.Name}»…";
        AppendLog($"Запускаю Zapret со стратегией мода «{mod.Name}»", "info");

        bool ok = await ZapretConfigService.ApplyConfigAsync(_settings.ZapretPath, batName);
        if (ok)
        {
            var cache = ZapretConfigService.LoadCache() ?? new ZapretConfigCache();
            cache.CurrentConfig = batName;
            ZapretConfigService.SaveCache(cache);
            UpdateSelectedConfigDisplay();
            _modsStrategyNote = $"Zapret работает со стратегией «{mod.Name}».";
            AppendLog($"Zapret запущен со стратегией «{mod.Name}»", "ok");
        }
        else
        {
            string error = ZapretConfigService.LastApplyError ?? "Zapret не запустился";
            _modsStrategyNote = $"Не получилось: {error}";
            AppendLog(error, "error");
        }
    }
}
