using System.Windows;
using System.Windows.Controls;
using System.Windows.Shell;
using NetFix.Models;
using NetFix.Services;
using NetFix.Services.Mods;
using Path = System.IO.Path;
using CheckBox = System.Windows.Controls.CheckBox;

namespace NetFix;

public partial class MainWindow
{
    private sealed record RecommendedMod(ModType Type, string Folder, string Title, string Hint);

    private static readonly RecommendedMod[] RecommendedMods =
    [
        new(ModType.Hosts, YtimgPinService.ModFolderName, "Превью YouTube", "Возвращает картинки к видео"),
        new(ModType.Hosts, "dns_malw_link", "ChatGPT, Gemini, Claude, Spotify", "dns.malw.link, обновляется сам"),
        new(ModType.Hosts, "Блокировка IP-логгеров", "Защита от IP-логгеров", "Ссылки, которые узнают ваш IP"),
        new(ModType.List, "Meta - Instagram, Facebook, WhatsApp, Threads", "Instagram, Facebook, WhatsApp", "И Threads"),
        new(ModType.List, "X (Twitter)", "X (Twitter)", "Лента, картинки и видео"),
        new(ModType.List, "SoundCloud", "SoundCloud", "Музыка и плеер"),
        new(ModType.List, "Rutracker", "Rutracker", "Сайт, оформление и картинки fastpic"),
        new(ModType.List, "Сайты модов - Nexus Mods, Modrinth, itch.io", "Сайты модов для игр", "Nexus Mods, Modrinth, itch.io")
    ];

    private const string RecommendedModsLogHint =
        "Чтобы открыть больше сайтов и сервисов (превью YouTube, Instagram, X, ИИ), зайдите в «Моды» и включите рекомендуемые: «Моды» → «Помощь» → «Добавить рекомендуемые моды».";

    private bool AnyRecommendedModActive() => RecommendedMods.Any(info =>
        (info.Type == ModType.Hosts ? _settings.ActiveHostsMods : _settings.ActiveListMods)
            .Contains(info.Folder, StringComparer.OrdinalIgnoreCase));

    private void OfferRecommendedModsOnFirstVisit()
    {
        if (_settings.RecommendedModsOffered) return;
        _settings.RecommendedModsOffered = true;
        SaveModsSettings();
        if (FindRecommendedMods().All(pair => pair.Mod.IsActive)) return;
        ShowRecommendedModsDialog();
    }

    private List<(RecommendedMod Info, ModEntry Mod)> FindRecommendedMods()
    {
        var found = new List<(RecommendedMod, ModEntry)>();
        foreach (var info in RecommendedMods)
        {
            var mod = _allMods.FirstOrDefault(m => m.Type == info.Type
                && string.Equals(Path.GetFileName(m.FolderPath), info.Folder, StringComparison.OrdinalIgnoreCase));
            if (mod is not null) found.Add((info, mod));
        }
        return found;
    }

    private void ShowRecommendedModsDialog()
    {
        var available = FindRecommendedMods();
        if (available.Count == 0)
        {
            ShowNotification("Рекомендуемые моды", "Рекомендуемые моды не найдены в папке Mods. Переустановите NetFix, чтобы вернуть стандартный набор.", isError: false, isWarning: true);
            return;
        }

        bool aiDnsActive = DnsManagerService.DetectActiveDnsName(_settings) is { Length: > 0 } dnsName
            && dnsName.Contains("malw", StringComparison.OrdinalIgnoreCase);

        var choices = new List<(ModEntry Mod, CheckBox Box)>();
        var counter = FaqText("", 12, primary: false);
        counter.Margin = new Thickness(8, 10, 8, 0);
        void UpdateCounter()
        {
            int picked = choices.Count(c => c.Box.IsEnabled && c.Box.IsChecked == true);
            int already = choices.Count(c => !c.Box.IsEnabled);
            counter.Text = (picked, already) switch
            {
                (0, 0) => "Ничего не выбрано",
                (0, _) => $"Уже включено: {already}. Новых не выбрано",
                (_, 0) => $"Будет включено: {picked}",
                _ => $"Будет включено: {picked}, уже включено: {already}"
            };
        }

        var groups = new StackPanel();
        AddRecommendedGroup(groups, "HOSTS-ФАЙЛЫ · РАБОТАЮТ СРАЗУ", available.Where(p => p.Info.Type == ModType.Hosts), first: true);
        AddRecommendedGroup(groups, "СПИСКИ ДОМЕНОВ · ПОСЛЕ ПЕРЕЗАПУСКА ZAPRET", available.Where(p => p.Info.Type == ModType.List), first: false);

        void AddRecommendedGroup(StackPanel host, string caption, IEnumerable<(RecommendedMod Info, ModEntry Mod)> items, bool first)
        {
            var rows = new StackPanel();
            foreach (var (info, mod) in items)
            {
                bool skipForDns = aiDnsActive && info.Folder == "dns_malw_link";
                var box = RecommendedModRow(info, mod, skipForDns);
                box.Checked += (_, _) => UpdateCounter();
                box.Unchecked += (_, _) => UpdateCounter();
                if (rows.Children.Count > 0) rows.Children.Add(FaqSeparator());
                rows.Children.Add(box);
                choices.Add((mod, box));
            }
            if (rows.Children.Count == 0) return;
            host.Children.Add(FaqGroupHeader(caption, first));
            host.Children.Add(FaqGroup(rows, 0, 4));
        }

        UpdateCounter();
        var scroller = new ScrollViewer
        {
            Style = (Style)FindResource("OverlayScrollViewer"),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = Math.Max(220, ActualHeight - 300),
            Content = groups
        };
        var body = new StackPanel { Children = { scroller, counter } };

        string message = aiDnsActive
            ? "Набор, который чаще всего нужен для обхода блокировок. Сейчас включён DNS от dns.malw.link, поэтому его hosts-мод не отмечен: вместе они мешают друг другу."
            : "Набор, который чаще всего нужен для обхода блокировок. Любой мод потом можно выключить в разделе «Моды».";

        ShowDialogCard(
            "Рекомендуемые моды",
            message,
            "LucideStar",
            DialogTone.Normal,
            "Включить",
            () => EnableRecommendedMods(choices.Where(c => c.Box.IsEnabled && c.Box.IsChecked == true).Select(c => c.Mod).ToList()),
            secondaryText: "Отмена",
            wideContent: body,
            width: 500);
    }

    private CheckBox RecommendedModRow(RecommendedMod info, ModEntry mod, bool skipForDns)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(ModIconBox(mod));

        var title = FaqText(info.Title, 13.5, primary: true);
        title.TextWrapping = TextWrapping.NoWrap;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        string hint = mod.IsActive ? "Уже включён" : skipForDns ? "Не нужен, пока включён DNS dns.malw.link" : info.Hint;
        var subtitle = FaqText(hint, 12, primary: false, top: 1);
        subtitle.TextWrapping = TextWrapping.NoWrap;
        subtitle.TextTrimming = TextTrimming.CharacterEllipsis;
        if (mod.IsActive) subtitle.Foreground = new System.Windows.Media.SolidColorBrush(ThemeService.Rgb(0x22, 0xC5, 0x5E));
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, subtitle } };
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var box = new CheckBox
        {
            Style = (Style)FindResource("SettingsSwitchRow"),
            Content = grid,
            IsChecked = mod.IsActive || !skipForDns,
            IsEnabled = !mod.IsActive,
            ToolTip = mod.Description
        };
        WindowChrome.SetIsHitTestVisibleInChrome(box, true);
        return box;
    }

    private async void EnableRecommendedMods(List<ModEntry> mods)
    {
        try
        {
            var toEnable = mods.Where(m => !m.IsActive).ToList();
            if (toEnable.Count == 0) return;

            foreach (var mod in toEnable)
            {
                mod.IsActive = true;
                var list = mod.Type == ModType.Hosts ? _settings.ActiveHostsMods : _settings.ActiveListMods;
                var dirName = ModScanner.GetModDirName(mod);
                if (!list.Contains(dirName)) list.Add(dirName);
            }
            SaveModsSettings();

            bool hasHosts = toEnable.Any(m => m.Type == ModType.Hosts);
            bool hasLists = toEnable.Any(m => m.Type == ModType.List);
            if (hasHosts) _hostsDirty = true;
            if (hasLists) _listsDirty = true;

            var hostsMods = _allMods.Where(m => m.Type == ModType.Hosts).ToList();
            var listMods = _allMods.Where(m => m.Type == ModType.List).ToList();
            var (hostsOk, hostsError) = hasHosts ? await Task.Run(() => ModActivator.ApplyHostsMods(hostsMods)) : (true, null);
            var (listsOk, listsError) = hasLists ? await Task.Run(() => ModActivator.ApplyListModsToAll(listMods)) : (true, null);

            if (!hostsOk) RollBackRecommended(toEnable, ModType.Hosts, hostsError ?? "не удалось записать файл hosts");
            if (!listsOk) RollBackRecommended(toEnable, ModType.List, listsError ?? "не удалось записать списки Zapret");

            int enabled = toEnable.Count(m => m.IsActive);
            AppendLog($"Рекомендуемые моды: включено {enabled} из {toEnable.Count}", enabled == toEnable.Count ? "ok" : "warn");
            if (toEnable.Any(m => m.IsActive && ModScanner.GetModDirName(m) == YtimgPinService.ModFolderName))
                CheckYoutubePreviewPin();

            _modsHomeActiveShown = null;
            RefreshModsLists();
            if (ModsHomeScreen.Visibility == Visibility.Visible) RenderModsHome();
            bool listsNeedRestart = toEnable.Any(m => m.IsActive && m.Type == ModType.List);
            ShowNotification(enabled == toEnable.Count ? "Моды включены" : "Включены не все моды",
                listsNeedRestart ? $"Включено модов: {enabled}. Перезапустите Zapret, чтобы заработали списки доменов." : $"Включено модов: {enabled}.",
                isError: false, isWarning: enabled != toEnable.Count);
        }
        catch (Exception ex)
        {
            AppendLog($"Рекомендуемые моды не включились: {ex.Message}", "error");
        }
    }

    private void RollBackRecommended(List<ModEntry> mods, ModType type, string error)
    {
        foreach (var mod in mods.Where(m => m.Type == type))
        {
            mod.IsActive = false;
            (type == ModType.Hosts ? _settings.ActiveHostsMods : _settings.ActiveListMods).Remove(ModScanner.GetModDirName(mod));
        }
        SaveModsSettings();
        AppendLog($"Рекомендуемые моды ({(type == ModType.Hosts ? "hosts" : "списки доменов")}) не включились: {error}", "error");
    }
}
