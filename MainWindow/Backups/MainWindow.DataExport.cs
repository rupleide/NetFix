using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shell;
using NetFix.Services;

using CheckBox = System.Windows.Controls.CheckBox;
using Path = System.IO.Path;

namespace NetFix;

public partial class MainWindow
{
    private sealed record ExportPartInfo(ExportPart Part, string Title, string Hint);

    private static readonly ExportPartInfo[] ExportPartInfos =
    [
        new(ExportPart.Settings, "Настройки и статистика", "Все настройки, статистика треков, свои DNS, включённые моды"),
        new(ExportPart.Strategies, "Стратегии", "Результаты проверки и выбранная стратегия для Zapret 1 и Zapret 2"),
        new(ExportPart.Mods, "Моды", "Стратегии, списки доменов, hosts и сборки из раздела «Моды»"),
        new(ExportPart.ZapretFiles, "Свои списки Zapret", "Свои домены и исключения, игровой фильтр, обход по IP-адресам"),
        new(ExportPart.TgWsProxy, "Настройки TgWsProxy", "Порт, ключ и остальные параметры прокси"),
        new(ExportPart.Tracks, "Свои треки", "Треки из редактора и импортированные карты osu!")
    ];

    private bool _dataTransferRunning;

    private void ExportSettings_Click(object s, RoutedEventArgs e)
    {
        if (_dataTransferRunning) return;
        var rows = new StackPanel();
        var choices = new List<(ExportPart Part, CheckBox Box)>();
        foreach (var info in ExportPartInfos)
        {
            long size = AppDataExportService.MeasurePart(info.Part);
            if (size == 0) continue;
            string sizeText = info.Part == ExportPart.Tracks
                ? $"{FormatExportSize(size)}, треков: {AppDataExportService.CountTrackFiles()}"
                : FormatExportSize(size);
            var box = DataPartRow(info.Title, $"{info.Hint} · {sizeText}", isChecked: true);
            if (rows.Children.Count > 0) rows.Children.Add(FaqSeparator());
            rows.Children.Add(box);
            choices.Add((info.Part, box));
        }

        if (choices.Count == 0)
        {
            ShowNotification("Нечего экспортировать", "Настроек, стратегий и модов пока нет.", isError: false, isWarning: true);
            return;
        }

        ShowDialogCard(
            "Экспорт данных NetFix",
            "Сохраню всё выбранное в один файл .netfix. Его можно перенести на другой компьютер или в новую Windows и загрузить через «Импорт».",
            "LucideUpload",
            DialogTone.Normal,
            "Экспортировать",
            () => _ = ExportDataAsync(choices.Where(c => c.Box.IsChecked == true).Select(c => c.Part).ToList()),
            secondaryText: "Отмена",
            wideContent: FaqGroup(rows, 0, 4),
            width: 500);
    }

    private async Task ExportDataAsync(List<ExportPart> parts)
    {
        if (parts.Count == 0) return;
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Экспорт данных NetFix",
            Filter = $"Данные NetFix (*{AppDataExportService.FileExtension})|*{AppDataExportService.FileExtension}",
            FileName = $"NetFix_{DateTime.Now:yyyy-MM-dd_HH-mm}{AppDataExportService.FileExtension}"
        };
        if (dlg.ShowDialog() != true) return;

        _dataTransferRunning = true;
        try
        {
            AppendLog("Экспорт: собираю данные…");
            int files = await AppDataExportService.ExportAsync(dlg.FileName, parts);
            long size = new FileInfo(dlg.FileName).Length;
            AppendLog($"Экспорт готов: {dlg.FileName} ({files} файлов, {FormatExportSize(size)})", "ok");
            ShowNotification("Экспорт готов",
                $"Сохранено: {string.Join(", ", parts.Select(ExportPartTitle))}.\n\nФайл: {Path.GetFileName(dlg.FileName)}, {FormatExportSize(size)}.",
                isError: false);
        }
        catch (Exception ex)
        {
            AppendLog($"Экспорт не удался: {ex.Message}", "error");
            ShowNotification("Экспорт не удался", ex.Message, isError: true);
        }
        finally
        {
            _dataTransferRunning = false;
        }
    }

    private void ImportSettings_Click(object s, RoutedEventArgs e)
    {
        if (_dataTransferRunning) return;
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Импорт данных NetFix",
            Filter = $"Данные NetFix (*{AppDataExportService.FileExtension};*.json)|*{AppDataExportService.FileExtension};*.json"
        };
        if (dlg.ShowDialog() != true) return;

        if (dlg.FileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            ImportLegacyTestResults(dlg.FileName);
            return;
        }

        var manifest = AppDataExportService.ReadManifest(dlg.FileName);
        if (manifest is null || manifest.Parts.Count == 0)
        {
            ShowNotification("Не получилось открыть файл", "Это не файл экспорта NetFix или он повреждён.", isError: true);
            return;
        }

        var rows = new StackPanel();
        var choices = new List<(ExportPart Part, CheckBox Box)>();
        foreach (var info in ExportPartInfos.Where(i => manifest.Parts.Contains(i.Part)))
        {
            var box = DataPartRow(info.Title, info.Part == ExportPart.Mods ? "Добавлю моды, которых нет. Ваши моды с тем же именем останутся" : info.Hint, isChecked: true);
            if (rows.Children.Count > 0) rows.Children.Add(FaqSeparator());
            rows.Children.Add(box);
            choices.Add((info.Part, box));
        }

        ShowDialogCard(
            "Импорт данных NetFix",
            $"Файл от {manifest.CreatedAt:dd.MM.yyyy HH:mm}, NetFix v{manifest.AppVersion}. Выбранное заменит текущие данные, перед этим сделаю резервную копию. После импорта NetFix перезапустится.",
            "LucideDownload",
            DialogTone.Normal,
            "Импортировать",
            () =>
            {
                manifest.Parts = choices.Where(c => c.Box.IsChecked == true).Select(c => c.Part).ToList();
                _ = ImportDataAsync(dlg.FileName, manifest);
            },
            secondaryText: "Отмена",
            wideContent: FaqGroup(rows, 0, 4),
            width: 500);
    }

    private async Task ImportDataAsync(string path, ExportManifest manifest)
    {
        if (manifest.Parts.Count == 0) return;
        _dataTransferRunning = true;
        try
        {
            AppendLog("Импорт: делаю резервную копию текущих данных…");
            bool touchesZapret = manifest.Parts.Contains(ExportPart.ZapretFiles) || manifest.Parts.Contains(ExportPart.Mods);
            await BackupService.CreateAsync("Перед импортом данных", isAuto: true, includeZapret: touchesZapret);

            var result = await AppDataExportService.ImportAsync(path, manifest);
            _settings = SettingsService.Load();
            AppendLog($"Импорт: загружено файлов {result.Files}, модов добавлено {result.ModsAdded}, оставлено своих {result.ModsKept}", "ok");
            if (result.Warning is not null) AppendLog(result.Warning, "warn");

            string zapretNote = manifest.Parts.Contains(ExportPart.ZapretFiles) || manifest.Parts.Contains(ExportPart.Strategies)
                ? " Если Zapret сейчас запущен, после перезапуска NetFix включите его заново, чтобы применились списки и стратегия."
                : "";
            ShowDialogCard(
                "Импорт завершён",
                $"Загружено: {string.Join(", ", result.Parts.Select(ExportPartTitle))}. Чтобы всё применилось, NetFix перезапустится.{zapretNote}",
                "LucideCircleCheck",
                DialogTone.Success,
                "Перезапустить",
                RestartApp,
                secondaryText: null);
        }
        catch (Exception ex)
        {
            AppendLog($"Импорт не удался: {ex.Message}. Прежние данные можно вернуть в «Сервисы» → «Версии и откат».", "error");
            ShowNotification("Импорт не удался", ex.Message, isError: true);
        }
        finally
        {
            _dataTransferRunning = false;
        }
    }

    private CheckBox DataPartRow(string title, string hint, bool isChecked)
    {
        var titleText = FaqText(title, 13.5, primary: true);
        var hintText = FaqText(hint, 12, primary: false, top: 1);
        hintText.TextWrapping = TextWrapping.Wrap;
        var box = new CheckBox
        {
            Style = (Style)FindResource("SettingsSwitchRow"),
            Content = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { titleText, hintText } },
            IsChecked = isChecked
        };
        WindowChrome.SetIsHitTestVisibleInChrome(box, true);
        return box;
    }

    private static string ExportPartTitle(ExportPart part) =>
        ExportPartInfos.FirstOrDefault(i => i.Part == part)?.Title is { Length: > 0 } title
            ? char.ToLower(title[0]) + title[1..]
            : part.ToString();

    private static string FormatExportSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} Б",
        < 1024 * 1024 => $"{bytes / 1024.0:0} КБ",
        _ => $"{bytes / (1024.0 * 1024):0.#} МБ"
    };
}
