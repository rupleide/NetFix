using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;
using NetFix.Models;
using NetFix.Services.Mods;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using Color = System.Windows.Media.Color;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;
using Path = System.IO.Path;

namespace NetFix;

public partial class MainWindow
{
    private sealed record ModImportPreview(ModMeta Meta, ModType Type, string Contents, IReadOnlyList<string> Dangerous, bool AlreadyInstalled);

    private Grid? _modsImportReturnScreen;
    private string _modsImportReturnTitle = "Моды";

    private async Task ShowModImportAsync(string zipPath)
    {
        var preview = await Task.Run(() => ReadModImportPreview(zipPath));
        if (preview.Error is not null || preview.Preview is null)
        {
            _modsStrategyNote = $"Не удалось открыть мод: {preview.Error ?? "файл повреждён"}";
            AppendLog(_modsStrategyNote, "error");
            if (ModsStrategyListScreen.Visibility == Visibility.Visible) RenderModsStrategies();
            return;
        }

        var current = new[] { ModsHomeScreen, ModsStrategyListScreen, ModsFileEditorScreen }.FirstOrDefault(g => g.Visibility == Visibility.Visible);
        if (current is not null && current != ModsImportScreen)
        {
            _modsImportReturnScreen = current;
            _modsImportReturnTitle = ModsHeaderTitle.Text;
        }
        ShowModsSubScreen(ModsImportScreen, "Импорт мода");
        RenderModImport(zipPath, preview.Preview);
        PlayEnterAnimation(ModsImportScreen, 12, 0.28);
    }

    private static (ModImportPreview? Preview, string? Error) ReadModImportPreview(string zipPath)
    {
        try
        {
            using var archive = ZipFile.OpenRead(zipPath);
            var metaEntry = archive.GetEntry("mod.json");
            if (metaEntry is null) return (null, "в архиве нет mod.json");
            ModMeta? meta;
            using (var reader = new StreamReader(metaEntry.Open()))
                meta = System.Text.Json.JsonSerializer.Deserialize<ModMeta>(reader.ReadToEnd(), new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (meta is null || string.IsNullOrWhiteSpace(meta.Name)) return (null, "не удалось прочитать описание мода");

            var type = meta.Type switch { "list" => ModType.List, "hosts" => ModType.Hosts, "build" => ModType.Build, _ => ModType.Strategy };
            var dangerous = new List<string>();
            string contents;
            var bat = archive.GetEntry("strategy.bat");
            var list = archive.GetEntry("list.txt");
            if (bat is not null)
            {
                string text;
                using (var reader = new StreamReader(bat.Open()))
                    text = reader.ReadToEnd();
                string temp = Path.Combine(Path.GetTempPath(), $"netfix_import_{Guid.NewGuid():N}.bat");
                try
                {
                    File.WriteAllText(temp, text);
                    dangerous.AddRange(ModActivator.AnalyzeBatFile(temp));
                }
                finally
                {
                    if (File.Exists(temp)) File.Delete(temp);
                }
                contents = $".bat-файл{(string.IsNullOrEmpty(meta.SourceFileName) ? "" : $" «{meta.SourceFileName}»")}";
            }
            else if (list is not null)
            {
                int count = 0;
                using (var reader = new StreamReader(list.Open()))
                {
                    while (reader.ReadLine() is { } line)
                    {
                        string trimmed = line.Trim();
                        if (trimmed.Length > 0 && !trimmed.StartsWith('#')) count++;
                    }
                }
                contents = type == ModType.Hosts ? $"Записей hosts: {count}" : $"Доменов и адресов: {count}";
            }
            else
            {
                contents = "Файлов для Zapret в моде нет";
            }

            string root = type switch { ModType.List => ModScanner.ListsRoot, ModType.Hosts => ModScanner.HostsRoot, _ => ModScanner.StrategiesRoot };
            bool installed = Directory.Exists(Path.Combine(root, ModPackager.SanitizeFileName(meta.Name)));
            return (new ModImportPreview(meta, type, contents, dangerous, installed), null);
        }
        catch (Exception ex)
        {
            return (null, ex.Message);
        }
    }

    private Grid ImportInfoRow(string icon, string title, string subtitle, Brush? accent = null)
    {
        var row = new Grid { MinHeight = 52, Margin = new Thickness(10, 0, 10, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        var glyph = FaqIcon(icon, 20);
        if (accent is not null && glyph is Viewbox { Child: System.Windows.Shapes.Path path }) path.Stroke = accent;
        row.Children.Add(glyph);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 8, 0, 8) };
        var head = FaqText(title, 14, primary: true);
        if (accent is not null) head.Foreground = accent;
        text.Children.Add(head);
        text.Children.Add(FaqText(subtitle, 12.5, primary: false, top: 2));
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        return row;
    }

    private void RenderModImport(string zipPath, ModImportPreview preview)
    {
        ModsImportContent.Children.Clear();
        ModsImportActions.Children.Clear();
        var meta = preview.Meta;
        var fakeEntry = new ModEntry(meta.Name, meta.Author, meta.Version ?? "", meta.Description, preview.Type, Path.Combine(ModScanner.StrategiesRoot, meta.Name), null) { Icon = meta.Icon };

        var head = new Grid { Margin = new Thickness(14, 14, 14, 12) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.Children.Add(new Border
        {
            Width = 52, Height = 52, CornerRadius = new CornerRadius(16), VerticalAlignment = VerticalAlignment.Top,
            Background = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0x26, 0x26, 0x26)),
            Child = new Grid { Children = { FaqIcon(ModIcon(fakeEntry), 26) }, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        });
        var title = new StackPanel { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(FaqText(meta.Name, 18, primary: true));
        var parts = new List<string> { ModTypeTitle(preview.Type) };
        if (!string.IsNullOrWhiteSpace(meta.Author)) parts.Add(meta.Author);
        if (!string.IsNullOrWhiteSpace(meta.Version)) parts.Add(meta.Version.StartsWith('v') ? meta.Version : $"v{meta.Version}");
        title.Children.Add(FaqText(string.Join(" · ", parts), 12.5, primary: false, top: 3));
        if (!string.IsNullOrWhiteSpace(meta.Description))
        {
            var desc = FaqText(meta.Description, 13, primary: false, top: 8);
            desc.Foreground = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xD4, 0xD4, 0xD8));
            title.Children.Add(desc);
        }
        Grid.SetColumn(title, 1);
        head.Children.Add(title);

        var details = new StackPanel();
        details.Children.Add(ImportInfoRow("LucideFileText", "Что внутри", preview.Contents));
        var yellow = new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xEA, 0xB3, 0x08));
        if (preview.Type == ModType.Strategy)
        {
            details.Children.Add(FaqSeparator());
            details.Children.Add(ImportInfoRow("LucideCircleAlert", "Мод запускает .bat-файл", "Устанавливайте моды только из источников, которым доверяете", yellow));
        }
        if (preview.Dangerous.Count > 0)
        {
            details.Children.Add(FaqSeparator());
            details.Children.Add(ImportInfoRow("LucideCircleAlert", "Подозрительные команды", string.Join(", ", preview.Dangerous), DiagRed));
        }

        var card = new StackPanel { Children = { head, FaqSeparator(), details } };
        ModsImportContent.Children.Add(FaqGroupHeader("МОД ИЗ ФАЙЛА", first: true));
        ModsImportContent.Children.Add(GlowGroup(card));

        var enable = new CheckBox { Style = (Style)FindResource("SettingsSwitchRow"), IsChecked = preview.Dangerous.Count == 0 && !preview.AlreadyInstalled };
        WindowChrome.SetIsHitTestVisibleInChrome(enable, true);
        var enableGrid = new Grid();
        enableGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        enableGrid.ColumnDefinitions.Add(new ColumnDefinition());
        enableGrid.Children.Add(FaqIcon("LucidePower", 20));
        var enableText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        enableText.Children.Add(FaqText("Включить сразу после импорта", 14, primary: true));
        enableText.Children.Add(FaqText(preview.Type switch
        {
            ModType.Strategy => "Стратегия появится в списке «Стратегия» в «Сервисах»",
            ModType.List => "Список запишется в файлы Zapret",
            _ => "Записи добавятся в системный файл hosts"
        }, 12.5, primary: false, top: 2));
        Grid.SetColumn(enableText, 1);
        enableGrid.Children.Add(enableText);
        enable.Content = enableGrid;
        ModsImportContent.Children.Add(FaqGroupHeader("ПОСЛЕ ИМПОРТА"));
        ModsImportContent.Children.Add(GlowGroup(new StackPanel { Children = { enable } }));

        var status = FaqText(preview.AlreadyInstalled ? $"Мод «{meta.Name}» уже установлен. Удалите старую версию, чтобы импортировать заново." : "", 12.5, primary: false);
        status.Margin = new Thickness(8, 12, 8, 0);
        status.Visibility = preview.AlreadyInstalled ? Visibility.Visible : Visibility.Collapsed;
        if (preview.AlreadyInstalled) status.Foreground = DiagRed;
        ModsImportContent.Children.Add(status);

        var import = new Button { Style = (Style)FindResource("PillButton"), Content = new TextBlock { Text = "Импортировать" }, IsEnabled = !preview.AlreadyInstalled, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Style = (Style)FindResource("OutlinePillButton"), Content = new TextBlock { Text = "Отмена" } };
        WindowChrome.SetIsHitTestVisibleInChrome(import, true);
        WindowChrome.SetIsHitTestVisibleInChrome(cancel, true);
        cancel.Click += (_, _) => CloseModImport();
        import.Click += async (_, _) =>
        {
            import.IsEnabled = false;
            cancel.IsEnabled = false;
            try
            {
                var (entry, error) = await ModPackager.ImportAsync(zipPath, _settings.ActiveStrategyMods ?? [], _settings.ActiveListMods ?? [], _settings.ActiveHostsMods ?? []);
                if (entry is null)
                {
                    status.Foreground = DiagRed;
                    status.Text = $"Не получилось: {error ?? "ошибка импорта"}";
                    status.Visibility = Visibility.Visible;
                    import.IsEnabled = true;
                    cancel.IsEnabled = true;
                    return;
                }
                _allMods.Add(entry);
                SaveModsSettings();
                if (enable.IsChecked == true && !entry.IsActive) ToggleModActive(entry, true);
                AppendLog($"Мод «{entry.Name}» импортирован", "ok");
                ShowModsTypeList(entry.Type);
                _modsStrategyNote = $"Мод «{entry.Name}» импортирован{(entry.IsActive ? " и включён" : "")}.";
                RenderModsStrategies();
            }
            catch (Exception ex)
            {
                status.Foreground = DiagRed;
                status.Text = $"Не получилось: {ex.Message}";
                status.Visibility = Visibility.Visible;
                import.IsEnabled = true;
                cancel.IsEnabled = true;
            }
        };
        ModsImportActions.Children.Add(import);
        ModsImportActions.Children.Add(cancel);
    }

    private void CloseModImport()
    {
        var target = _modsImportReturnScreen ?? ModsHomeScreen;
        ShowModsSubScreen(target, _modsImportReturnTitle);
        if (target == ModsHomeScreen)
        {
            _modsHomeActiveShown = null;
            RenderModsHome();
        }
        else if (target == ModsStrategyListScreen)
        {
            RenderModsStrategies();
        }
        PlayEnterAnimation(target, 12, 0.28);
    }
}
