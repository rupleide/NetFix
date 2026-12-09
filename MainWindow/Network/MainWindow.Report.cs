using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using NetFix.Services;

namespace NetFix;

public partial class MainWindow
{
    private const int ReportLogLines = 150;
    private bool _reportRunning;

    private async void SupportReportBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_reportRunning) return;
        _reportRunning = true;
        try
        {
            AppendLog("Собираю отчёт для поддержки…", "info");
            string text = await BuildSupportReportAsync();
            string file = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                $"NetFix_отчёт_{DateTime.Now:yyyy-MM-dd_HH-mm}.txt");
            await File.WriteAllTextAsync(file, text, new UTF8Encoding(true));
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true })?.Dispose(); }
            catch (Exception ex) { ServiceDebugLog.Write("report", $"Не открылся проводник: {ex.Message}"); }
            AppendLog("Отчёт сохранён на рабочем столе.", "ok");
            ShowNotification("Отчёт готов", "Файл лежит на рабочем столе. Отправьте его в поддержку: в нём версии, настройки и последние строки журнала.", isError: false);
        }
        catch (Exception ex)
        {
            AppendLog($"Не удалось собрать отчёт: {ex.Message}", "error");
            ShowNotification("Отчёт не собран", ex.Message, isError: true);
        }
        finally
        {
            _reportRunning = false;
        }
    }

    private async Task<string> BuildSupportReportAsync()
    {
        var sb = new StringBuilder();
        string zapretDir = Path.GetDirectoryName(_settings.ZapretPath) ?? "";
        var status = DiagnosticsEngine.CheckAppStatus();
        var cache = ZapretConfigService.LoadCache();

        sb.AppendLine($"NetFix {AppVersion.Display}");
        sb.AppendLine($"Дата: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"Windows: {System.Runtime.InteropServices.RuntimeInformation.OSDescription}");
        sb.AppendLine();
        sb.AppendLine("== Компоненты ==");
        sb.AppendLine($"Zapret: {ReadVersion(Path.Combine(zapretDir, "version.txt"))}, ветка {_settings.ZapretGeneration}, {(status.ZapretRunning ? "запущен" : "не запущен")}");
        sb.AppendLine($"TgWsProxy: {ReadVersion(Path.Combine(zapretDir, "tgwsproxy_version.txt"))}, {(status.TgWsProxyRunning ? "запущен" : "не запущен")}");
        sb.AppendLine($"Стратегия: {(string.IsNullOrEmpty(cache?.CurrentConfig) ? "не выбрана" : cache.CurrentConfig)}");
        sb.AppendLine($"Проверенных стратегий: {cache?.ValidConfigs.Count ?? 0} рабочих, {cache?.PartialConfigs.Count ?? 0} частично");
        sb.AppendLine();
        sb.AppendLine("== Настройки ==");
        sb.AppendLine($"Режим: {_settings.Mode}; Zapret: {_settings.EnableZapret}; TgWsProxy: {_settings.EnableTgWsProxy}");
        sb.AppendLine($"Автопочинка: {_settings.AutoRepair}; макс. производительность: {_settings.MaxPerformance}; экономия видеокарты: {_settings.PerformanceMode}");
        sb.AppendLine($"Моды: стратегии {_settings.ActiveStrategyMods.Count}, списки {_settings.ActiveListMods.Count}, hosts {_settings.ActiveHostsMods.Count}");
        sb.AppendLine($"Схема: при включении {_settings.PostStartActions.Count}, при выключении {_settings.PostStopActions.Count}, по запуску программ {_settings.AutoStartPrograms.Count}");
        sb.AppendLine();
        sb.AppendLine("== Сайты ==");
        foreach (var result in await SiteProbe.ProbeAllAsync(SiteProbe.All))
            sb.AppendLine($"{result.Site.Name}: {(result.Ok ? $"открывается, {result.Milliseconds} мс" : $"не открывается ({result.Error})")}");
        sb.AppendLine();
        sb.AppendLine($"== Журнал служб (последние {ReportLogLines} строк) ==");
        sb.AppendLine(ReadLogTail(ServiceDebugLog.LogPath, ReportLogLines));

        return Anonymize(sb.ToString());
    }

    private static string ReadVersion(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path).Trim() : "не установлен"; }
        catch (Exception ex) { return $"не прочитана ({ex.Message})"; }
    }

    private static string ReadLogTail(string path, int lines)
    {
        try
        {
            if (!File.Exists(path)) return "(журнала нет)";
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            var queue = new Queue<string>(lines);
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                if (queue.Count == lines) queue.Dequeue();
                queue.Enqueue(line);
            }
            return string.Join(Environment.NewLine, queue);
        }
        catch (Exception ex)
        {
            return $"(журнал не прочитан: {ex.Message})";
        }
    }

    private static string Anonymize(string text) =>
        string.IsNullOrWhiteSpace(Environment.UserName)
            ? text
            : text.Replace(Environment.UserName, "user", StringComparison.OrdinalIgnoreCase);
}
