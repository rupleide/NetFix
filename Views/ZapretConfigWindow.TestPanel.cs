using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using NetFix.Services;
using Color = System.Windows.Media.Color;

namespace NetFix.Views;

public partial class ZapretConfigWindow
{
    private const double TestPanelWidth = 380;
    private const double TestPanelSeconds = 0.32;
    private const int DefaultTestCount = 12;

    private static readonly Color LogGray = NetFix.Services.ThemeService.Rgb(0xA1, 0xA1, 0xAA);
    private static readonly Color LogRed = NetFix.Services.ThemeService.Rgb(0xEF, 0x44, 0x44);

    private DispatcherTimer? _panelTimer;
    private bool _panelOpen;
    private double _closedWidth;
    private bool _singleTestRunning;
    private int _singleTestRun;
    private bool _introFromList;

    private void OpenTestPanel()
    {
        if (_panelOpen) return;
        _panelOpen = true;
        _closedWidth = Width;
        var area = SystemParameters.WorkArea;
        double width = _closedWidth + TestPanelWidth;
        double left = Math.Max(area.Left, Math.Min(Left - TestPanelWidth / 2, area.Right - width));
        TweenPanel(width, left, TestPanelWidth);
    }

    private void CloseTestPanel(bool animate)
    {
        if (!_panelOpen) return;
        _panelOpen = false;
        double left = Left + (Width - _closedWidth) / 2;
        if (!animate)
        {
            _panelTimer?.Stop();
            TestPanel.Width = 0;
            Width = _closedWidth;
            Left = left;
            return;
        }
        TweenPanel(_closedWidth, left, 0);
    }

    private void TweenPanel(double toWidth, double toLeft, double toPanel)
    {
        _panelTimer?.Stop();
        double fromWidth = Width, fromLeft = Left, fromPanel = TestPanel.Width;
        bool opening = toPanel > fromPanel;
        var clock = Stopwatch.StartNew();
        var timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
        timer.Tick += (_, _) =>
        {
            double t = Math.Min(1, clock.Elapsed.TotalSeconds / (opening ? TestPanelSeconds : TestPanelSeconds * 0.8));
            double k = opening ? 1 - Math.Pow(1 - t, 4) : t * t * (3 - 2 * t);
            if (opening)
            {
                Width = fromWidth + (toWidth - fromWidth) * k;
                Left = fromLeft + (toLeft - fromLeft) * k;
                TestPanel.Width = fromPanel + (toPanel - fromPanel) * k;
            }
            else
            {
                TestPanel.Width = fromPanel + (toPanel - fromPanel) * k;
                Width = fromWidth + (toWidth - fromWidth) * k;
                Left = fromLeft + (toLeft - fromLeft) * k;
            }
            if (t < 1) return;
            timer.Stop();
        };
        _panelTimer = timer;
        timer.Start();
    }

    private async Task TestCurrentConfigAsync(string? configName = null)
    {
        var configToTest = !string.IsNullOrEmpty(configName) ? configName
            : !string.IsNullOrEmpty(_selectedConfig) ? _selectedConfig : _cache?.CurrentConfig;
        if (_cache is null || string.IsNullOrEmpty(configToTest) || _singleTestRunning) return;

        var config = FindConfig(configToTest);
        int run = ++_singleTestRun;
        _singleTestRunning = true;
        int total = config is { IsFromMod: false, TotalTests: > 0 } ? config.TotalTests : DefaultTestCount;
        int done = 0;

        TestConfigTitle.Text = config?.DisplayName ?? configToTest;
        TestConfigSub.Text = config is null || config.IsFromMod
            ? "Конфиг из мода"
            : $"Прошлая проверка: {config.SuccessCount}/{config.TotalTests} · {config.PingText}";
        TestLogBox.Document.Blocks.Clear();
        SaveTestResultBtn.Visibility = Visibility.Hidden;
        SetTestProgress(done, total, NetFix.Services.ThemeService.PrimaryFill);
        PrimaryBtn.IsEnabled = false;
        SecondaryBtn.IsEnabled = false;
        OpenTestPanel();

        if (!await RemoveServiceBeforeTestAsync(run)) return;

        (bool isWorking, string message) result;
        try
        {
            result = await ZapretConfigService.TestSingleConfigAsync(_zapretPath, configToTest, status => Dispatcher.Invoke(() =>
            {
                if (run != _singleTestRun || !_singleTestRunning) return;
                if (status.Contains("[HEADER]")) return;
                if (status.Contains("🟢"))
                {
                    done++;
                    if (done > total) total = done;
                    SetTestProgress(done, total, NetFix.Services.ThemeService.PrimaryFill);
                }
                string line = CleanLogLine(status);
                if (line.Length > 0) AppendColoredLog(line, LogLineColor(status), TestLogBox, TestLogScroll);
            }));
        }
        catch (Exception ex)
        {
            result = (false, $"Проверка прервалась: {ex.Message}");
        }

        if (run != _singleTestRun || !_singleTestRunning) return;
        _singleTestRunning = false;
        PrimaryBtn.IsEnabled = true;
        SecondaryBtn.IsEnabled = true;

        var accent = result.isWorking ? ColorWorking : LogRed;
        SetTestProgress(result.isWorking ? total : done, total, accent);
        TestProgressText.Text = result.isWorking ? "Конфиг работает" : "Конфиг не прошёл проверку";
        AppendColoredLog("", LogGray, TestLogBox, TestLogScroll);
        AppendColoredLog(CleanLogLine(result.message), accent, TestLogBox, TestLogScroll);
        ShowSaveTestResultButton();
    }

    private void ShowSaveTestResultButton()
    {
        var tested = ZapretConfigService.LastSingleTestResult;
        if (tested is null || tested.Tests.Count == 0) return;
        SaveTestResultBtn.Content = "Записать результат";
        SaveTestResultBtn.IsEnabled = true;
        SaveTestResultBtn.Visibility = Visibility.Visible;
    }

    private void SaveTestResultBtn_Click(object sender, RoutedEventArgs e)
    {
        var tested = ZapretConfigService.LastSingleTestResult;
        if (tested is null || _cache is null) return;
        try
        {
            ZapretConfigService.StoreTestResult(_cache, tested);
            RenderFilterPills();
            RenderRows();
            RenderCurrentCard();
            SaveTestResultBtn.Content = "Записано";
            SaveTestResultBtn.IsEnabled = false;
            string note = tested.IsValid ? "Конфиг записан в рабочие"
                : tested.IsPartiallyUsable ? "Конфиг записан в частично рабочие"
                : "Конфиг не прошёл ни одного теста и убран из списка";
            AppendColoredLog(note, LogGray, TestLogBox, TestLogScroll);
        }
        catch (Exception ex)
        {
            AppendColoredLog($"Не удалось записать результат: {ex.Message}", LogRed, TestLogBox, TestLogScroll);
        }
    }

    private async Task<bool> RemoveServiceBeforeTestAsync(int run)
    {
        bool running = ZapretServiceController.IsWinwsRunning();
        if (!running && !ZapretServiceController.ServiceExists()) return true;

        if (running) ConfigToRestore ??= _cache?.CurrentConfig;
        AppendColoredLog("Удаляю службу Zapret, как «Remove Services» в service.bat…", LogGray, TestLogBox, TestLogScroll);
        bool removed = await ZapretServiceController.RemoveServiceAsync();
        if (run != _singleTestRun || !_singleTestRunning) return false;

        RenderCurrentCard();
        if (removed) return true;

        _singleTestRunning = false;
        PrimaryBtn.IsEnabled = true;
        SecondaryBtn.IsEnabled = true;
        TestProgressText.Text = "Служба не удалена";
        AppendColoredLog(ZapretServiceController.LastError ?? "Не удалось удалить службу zapret, проверка не запущена.", LogRed, TestLogBox, TestLogScroll);
        return false;
    }

    private void SetTestProgress(int done, int total, Color fill)
    {
        double fraction = total <= 0 ? 0 : Math.Clamp((double)done / total, 0, 1);
        TestProgressText.Text = $"{done} из {total} тестов";
        TestPercentText.Text = $"{Math.Round(fraction * 100)}%";
        double track = TestProgressFill.Parent is FrameworkElement parent && parent.ActualWidth > 0 ? parent.ActualWidth : TestPanelWidth - 44;
        TestProgressFill.Background = new SolidColorBrush(fill);
        TestProgressFill.Width = track * fraction;
    }

    private static Color LogLineColor(string status)
    {
        if (status.Contains("НЕ РАБОТАЕТ") || status.Contains("Ошибка") || status.Contains("❌")) return LogRed;
        if (status.Contains("ЧАСТИЧНО")) return ColorPartial;
        if (status.Contains("РАБОТАЕТ")) return ColorWorking;
        return LogGray;
    }

    private static string CleanLogLine(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value == 0xFE0F || Rune.GetUnicodeCategory(rune) == System.Globalization.UnicodeCategory.OtherSymbol) continue;
            builder.Append(rune.ToString());
        }
        return builder.ToString().Trim();
    }

    private void StopSingleTest()
    {
        if (!_singleTestRunning) return;
        _singleTestRunning = false;
        _singleTestRun++;
        try
        {
            ZapretConfigService.StopRunningTests();
            foreach (var proc in ZapretServiceController.GetWinwsProcesses())
            {
                try
                {
                    ForceKillProcessTree(proc.Id);
                    proc.Dispose();
                }
                catch (Exception ex) { Console.WriteLine($"Не удалось остановить winws: {ex.Message}"); }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Не удалось остановить проверку: {ex.Message}");
        }
        PrimaryBtn.IsEnabled = true;
        SecondaryBtn.IsEnabled = true;
    }

    private void TestPanelCloseBtn_Click(object sender, RoutedEventArgs e)
    {
        StopSingleTest();
        CloseTestPanel(animate: true);
    }

    private void CheckAllLink_Click(object sender, RoutedEventArgs e)
    {
        StopSingleTest();
        CloseTestPanel(animate: true);
        ShowCheckAllIntro(fromList: true);
    }

    private void ShowCheckAllIntro(bool fromList)
    {
        _introFromList = fromList;
        HideListMode();
        StatusPanel.Visibility = Visibility.Visible;
        ProgressBarContainer.Visibility = Visibility.Collapsed;
        LogContainer.Visibility = Visibility.Collapsed;

        SetStatus("LucideFlaskConical", StatusNeutral, fromList ? "Проверить все конфиги заново" : "Сначала проверим все конфиги",
            "NetFix по очереди запустит каждый конфиг, проверит Discord, YouTube и другие сайты и запомнит те, что работают. Это займёт около 10 минут, но потом не придётся перебирать конфиги вручную.\n\n" +
            "Бывает, что конфиг работает частично: Discord открывается, а часть сайтов не грузится. После проверки у вас будет список рабочих конфигов, и если с одним что-то перестанет открываться, достаточно выбрать другой.");

        SetMainButton(SecondaryBtn, PrimaryBtn);
        SecondaryBtn.Content = "Начать проверку";
        PrimaryBtn.Content = "Отмена";
        PrimaryBtn.Visibility = Visibility.Visible;
        if (fromList) PlayEnter(StatusPanel);
    }
}
