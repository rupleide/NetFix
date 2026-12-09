using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using NetFix.Models;
using NetFix.Services;
using Button = System.Windows.Controls.Button;
using Clipboard = System.Windows.Clipboard;
using Path = System.IO.Path;

namespace NetFix;

public partial class MainWindow
{
    private const int JournalTailLines = 400;
    private const int ReportTailLines = 1500;

    private static readonly string TgWsProxyLogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TgWsProxy", "proxy.log");

    private int _journalTab;
    private DispatcherTimer? _journalTimer;
    private bool _journalLoading;
    private bool _diagFixesBuilt;
    private int _journalSeenTab = -1;
    private long _journalSeenLength = -1;
    private DateTime _journalSeenWrite;
    private DateTime _zapretSnapshotAt;

    private void DiagCardJournal_Click(object sender, RoutedEventArgs e)
    {
        ShowDiagScreen(DiagJournalScreen);
        MoveSegmentThumb(JournalSegmentThumb, JournalSegmentThumbShift, _journalTab);
        JournalText.Text = "";
        _journalSeenTab = -1;
        _journalTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, async (_, _) => await LoadJournalAsync(), Dispatcher);
        _journalTimer.Start();
        _ = LoadJournalAsync();
    }

    private void StopJournal() => _journalTimer?.Stop();

    private void JournalTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string tag || !int.TryParse(tag, out int tab)) return;
        HideSegmentHover(btn);
        if (tab == _journalTab) return;
        _journalTab = tab;
        MoveSegmentThumb(JournalSegmentThumb, JournalSegmentThumbShift, tab);
        JournalText.Text = "";
        _journalSeenTab = -1;
        _ = LoadJournalAsync();
    }

    private async Task LoadJournalAsync()
    {
        if (_journalLoading || !DiagJournalScreen.IsVisible) return;
        _journalLoading = true;
        try
        {
            int tab = _journalTab;
            string path = tab == 2 ? TgWsProxyLogPath : ServiceDebugLog.LogPath;
            var file = new FileInfo(path);
            long length = file.Exists ? file.Length : -1;
            DateTime written = file.Exists ? file.LastWriteTimeUtc : default;
            bool fileUnchanged = tab == _journalSeenTab && length == _journalSeenLength && written == _journalSeenWrite;
            bool snapshotDue = tab == 1 && (DateTime.UtcNow - _zapretSnapshotAt).TotalSeconds >= 10;
            if (fileUnchanged && !snapshotDue) return;

            string text = tab switch
            {
                1 => await BuildZapretJournalAsync(JournalTailLines),
                2 => await Task.Run(() => BuildTgWsJournal(JournalTailLines)),
                _ => await Task.Run(() => BuildNetFixJournal(JournalTailLines))
            };
            if (tab != _journalTab) return;
            _journalSeenTab = tab;
            _journalSeenLength = length;
            _journalSeenWrite = written;
            if (tab == 1) _zapretSnapshotAt = DateTime.UtcNow;

            JournalInfoText.Text = $"{path} · обновлено {DateTime.Now:HH:mm:ss}";
            if (text == JournalText.Text) return;

            bool atEnd = JournalText.VerticalOffset + JournalText.ViewportHeight >= JournalText.ExtentHeight - 24;
            double offset = JournalText.VerticalOffset;
            JournalText.Text = text;
            if (atEnd)
                JournalText.ScrollToEnd();
            else
                JournalText.ScrollToVerticalOffset(offset);
        }
        catch (Exception ex)
        {
            JournalInfoText.Text = $"Не удалось прочитать журнал: {ex.Message}";
        }
        finally
        {
            _journalLoading = false;
        }
    }

    private static List<string> ReadTail(string path, int maxLines)
    {
        if (!File.Exists(path)) return [];
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        const int maxBytes = 1024 * 1024;
        if (stream.Length > maxBytes)
            stream.Seek(-maxBytes, SeekOrigin.End);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var lines = reader.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        if (stream.Length > maxBytes && lines.Count > 0)
            lines.RemoveAt(0);
        return lines.Count > maxLines ? lines[^maxLines..] : lines;
    }

    private static bool IsZapretLine(string line) => line.Contains("[zapret") || line.Contains("[apply");

    private static string BuildNetFixJournal(int maxLines)
    {
        var lines = ReadTail(ServiceDebugLog.LogPath, maxLines * 4).Where(l => !IsZapretLine(l)).ToList();
        if (lines.Count > maxLines) lines = lines[^maxLines..];
        return lines.Count == 0 ? "Журнал NetFix пока пуст." : string.Join(Environment.NewLine, lines);
    }

    private static string BuildTgWsJournal(int maxLines)
    {
        if (!File.Exists(TgWsProxyLogPath))
            return "Журнал TgWsProxy не найден. Он появится после первого запуска TgWsProxy.";
        var lines = ReadTail(TgWsProxyLogPath, maxLines * 6)
            .Where(l => !(l.Contains("stats: total=0") && l.Contains("active=0")))
            .ToList();
        if (lines.Count > maxLines) lines = lines[^maxLines..];
        return lines.Count == 0 ? "В журнале TgWsProxy нет событий, только пустая статистика без подключений." : string.Join(Environment.NewLine, lines);
    }

    private async Task<string> BuildZapretJournalAsync(int maxLines)
    {
        var sb = new StringBuilder();
        sb.AppendLine("── Действия NetFix со службой Zapret ──");
        var lines = await Task.Run(() => ReadTail(ServiceDebugLog.LogPath, maxLines * 6).Where(IsZapretLine).ToList());
        if (lines.Count > maxLines) lines = lines[^maxLines..];
        sb.AppendLine(lines.Count == 0 ? "Пока ничего не записано." : string.Join(Environment.NewLine, lines));
        sb.AppendLine();

        sb.AppendLine($"── Состояние сейчас ({DateTime.Now:HH:mm:ss}) ──");
        foreach (var line in await ZapretServiceController.DescribeAsync())
            sb.AppendLine(line);
        string zapretDir = GetZapretDirectoryPath();
        sb.AppendLine($"Версия Zapret: {GetInstalledZapretVersion(_settings.ZapretPath) ?? "не установлен"}");
        var cache = ZapretConfigService.LoadCache();
        sb.AppendLine($"Стратегия: {(string.IsNullOrEmpty(cache?.CurrentConfig) ? "не выбрана" : cache!.CurrentConfig)}");
        sb.AppendLine($"Игровой фильтр: {ZapretOptionsService.GetGameFilterMode(zapretDir)}");
        sb.AppendLine($"IPSet: {ZapretOptionsService.GetIPSetMode(zapretDir, out int ipsetLines)} ({ipsetLines} записей)");
        sb.Append($"Запуск вместе с Windows: {(_settings.SkipZapretOnBoot ? "выключен" : "включён")}");
        return sb.ToString();
    }

    private void JournalCopy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(JournalText.Text);
            FlashButtonText(JournalCopyText, "Скопировано", "Копировать");
        }
        catch (Exception ex)
        {
            JournalInfoText.Text = $"Не удалось скопировать: {ex.Message}";
        }
    }

    private void JournalOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        string path = _journalTab == 2 ? TgWsProxyLogPath : ServiceDebugLog.LogPath;
        try
        {
            if (File.Exists(path))
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            else if (Directory.Exists(Path.GetDirectoryName(path)))
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Path.GetDirectoryName(path)}\"") { UseShellExecute = true });
            else
                JournalInfoText.Text = "Папка журнала ещё не создана.";
        }
        catch (Exception ex)
        {
            JournalInfoText.Text = $"Не удалось открыть папку: {ex.Message}";
        }
    }

    private async void JournalSaveReport_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            JournalSaveText.Text = "Сохраняю…";
            var sb = new StringBuilder();
            sb.AppendLine($"Отчёт NetFix {AppVersion.Current} · {DateTime.Now:dd.MM.yyyy HH:mm:ss}");
            sb.AppendLine($"Windows: {Environment.OSVersion}, {(Environment.Is64BitOperatingSystem ? "x64" : "x86")}");
            sb.AppendLine();
            sb.AppendLine("════════ ZAPRET ════════");
            sb.AppendLine(await BuildZapretJournalAsync(ReportTailLines));
            sb.AppendLine();
            sb.AppendLine("════════ TGWSPROXY ════════");
            sb.AppendLine(await Task.Run(() => BuildTgWsJournal(ReportTailLines)));
            sb.AppendLine();
            sb.AppendLine("════════ NETFIX ════════");
            sb.AppendLine(await Task.Run(() => BuildNetFixJournal(ReportTailLines)));

            string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                $"NetFix_отчёт_{DateTime.Now:yyyy-MM-dd_HH-mm}.txt");
            await File.WriteAllTextAsync(file, sb.ToString(), Encoding.UTF8);
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true });
            JournalInfoText.Text = $"Отчёт сохранён на рабочий стол: {Path.GetFileName(file)}";
            FlashButtonText(JournalSaveText, "Сохранено", "Сохранить отчёт");
        }
        catch (Exception ex)
        {
            JournalSaveText.Text = "Сохранить отчёт";
            JournalInfoText.Text = $"Не удалось сохранить отчёт: {ex.Message}";
        }
    }

    private void FlashButtonText(TextBlock label, string flash, string normal)
    {
        label.Text = flash;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            label.Text = normal;
        };
        timer.Start();
    }

    private void BuildDiagFixes()
    {
        if (_diagFixesBuilt) return;
        _diagFixesBuilt = true;

        DiagFixesHost.Children.Add(DiagFixRow("LucideRotateCw", "Исправить службу Zapret", "Запустит service.bat и перезапустит Zapret, если он не запускается",
            (status) =>
            {
                status.Text = "Исправляю… ход работы - в «Журнале работы»";
                FixServiceBtn_Click(this, new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            }));
        DiagFixesHost.Children.Add(FaqSeparator());
        DiagFixesHost.Children.Add(DiagFixRow("LucideGlobe", "Очистить кеш DNS", "Если сайт не открывается после смены DNS или hosts",
            async (status) =>
            {
                status.Text = "Очищаю…";
                await Task.Run(ZapretOptionsService.FlushDnsCache);
                AppendLog("Кеш DNS Windows очищен", "ok");
                status.Text = $"Готово, кеш очищен в {DateTime.Now:HH:mm}";
            }));
        DiagFixesHost.Children.Add(FaqSeparator());
        DiagFixesHost.Children.Add(DiagFixRow("LucideFlaskConical", "Проверить все стратегии", "Подберёт рабочую стратегию под вашего провайдера, около 10 минут",
            (status) => TestConfigsBtn_Click(this, new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent))));
    }

    private Button DiagFixRow(string iconKey, string title, string subtitle, Action<TextBlock> onClick)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(FaqIcon(iconKey));

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(FaqText(title, 14, primary: true));
        var status = FaqText(subtitle, 12.5, primary: false, top: 2);
        text.Children.Add(status);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var chevron = FaqChevron();
        Grid.SetColumn(chevron, 2);
        grid.Children.Add(chevron);

        var btn = new Button { Style = (Style)FindResource("FaqRowButton"), Content = grid };
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(btn, true);
        btn.Click += (_, _) => onClick(status);
        return btn;
    }
}
