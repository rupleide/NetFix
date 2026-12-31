using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using NetFix.Models;
using NetFix.Services;

namespace NetFix.Views;

public partial class ZapretConfigWindow
{
    private bool _genevaRunning;
    private CancellationTokenSource? _genevaCts;

    private static readonly Color GenevaLogColor = ThemeService.Rgb(0x88, 0x88, 0x88);
    private static readonly Color GenevaOkColor = ThemeService.Rgb(0x22, 0xc5, 0x5e);
    private static readonly Color GenevaWarnColor = ThemeService.Rgb(0xea, 0xb3, 0x08);
    private static readonly Color GenevaErrColor = ThemeService.Rgb(0xef, 0x44, 0x44);

    private async void GenevaLink_Click(object sender, RoutedEventArgs e)
    {
        if (_genevaRunning) return;
        await RunGenevaSelectionAsync();
    }

    private async Task RunGenevaSelectionAsync()
    {
        // До остановки службы Zapret в RunEvolutionAsync запоминаем текущий конфиг: если пользователь
        // закроет окно без «Выбрать конфиг» (или нажмёт «Отмена»), MainWindow вернёт прежнюю стратегию.
        ConfigToRestore ??= ZapretConfigService.LoadCacheFor(ZapretPaths.GenerationV2)?.CurrentConfig;

        var rootV2 = ZapretPaths.RootFor(ZapretPaths.GenerationV2);
        var winws2 = Path.Combine(rootV2, "bin", "winws2.exe");
        if (!ZapretPaths.IsInstalled(ZapretPaths.GenerationV2) || !File.Exists(winws2))
        {
            SetStatus("LucideCircleAlert", StatusError, "Zapret 2 не установлен",
                "Генетический подбор работает на Zapret 2 (winws2.exe). Установите его в настройках → «Zapret», затем повторите.");
            return;
        }

        _genevaRunning = true;
        _genevaCts = new CancellationTokenSource();
        GenevaLink.IsEnabled = false;
        HideListMode();
        CloseTestPanel(animate: false);
        StatusPanel.Visibility = Visibility.Visible;
        ProgressBarContainer.Visibility = Visibility.Collapsed;
        LogContainer.Visibility = Visibility.Visible;
        LogTextBox.Document.Blocks.Clear();

        SetStatus("LucideFlaskConical", StatusNeutral, "🧬 Генетический подбор",
            "Останавливаю Zapret, прогоняю поколения стратегий на winws2.exe напрямую (без службы). Это займёт пару минут.");
        SecondaryBtn.Content = "Отмена";
        SetMainButton(SecondaryBtn, PrimaryBtn);
        PrimaryBtn.Visibility = Visibility.Collapsed;

        void Log(string msg) => Dispatcher.Invoke(() => AppendColoredLog(msg, msg.StartsWith("❌") || msg.StartsWith("⚠️") ? GenevaErrColor : GenevaLogColor));
        void LogOk(string msg) => Dispatcher.Invoke(() => AppendColoredLog(msg, GenevaOkColor));

        try
        {
            Log("Поколение 0: разбираю стратегии Flowseal из C:\\Zapret\\v2 …");
            var progress = new Progress<(int gen, int individual, int total, double bestScore)>(p =>
            {
                if (p.gen == 0) return;
                Dispatcher.Invoke(() =>
                {
                    var pct = Math.Min(100, p.individual * 100 / Math.Max(1, p.total));
                    ProgressText.Text = $"Поколение {p.gen}: особь {p.individual}/{p.total} ({pct}%) · score {p.bestScore:0}";
                });
            });

            var winner = await GeneticStrategyService.RunEvolutionAsync(
                rootV2,
                GeneticStrategyService.DefaultGenerations,
                GeneticStrategyService.DefaultPopulation,
                Log,
                _genevaCts.Token,
                progress);

            if (winner is null)
            {
                SetStatus("LucideCircleAlert", StatusError, "Подбор не удался",
                    "Не удалось собрать Поколение 0 из C:\\Zapret\\v2. Проверьте, что Zapret 2 установлен и в папке есть .bat-стратегии.");
                SecondaryBtn.Content = "Закрыть";
                return;
            }

            // Не сохраняем пустышку 0/5 под видом «Стратегия подобрана».
            if (winner.PassedTests == 0)
            {
                SetStatus("LucideCircleAlert", StatusError, "Рабочая стратегия не найдена",
                    $"За {GeneticStrategyService.DefaultGenerations} поколений ни одна особь не прошла ни одного теста (0/{winner.TotalTargets}). Эволюция не дала рабочего результата — попробуйте ещё раз или запустите «Проверить все стратегии».");
                SecondaryBtn.Content = "Закрыть";
                return;
            }

            var bat = await GeneticStrategyService.SaveWinnerAsync(winner, rootV2);
            if (bat is null)
            {
                SetStatus("LucideCircleAlert", StatusError, "Не удалось сохранить победителя",
                    "Стратегия найдена, но запись .bat в C:\\Zapret\\v2 не удалась (нет прав?). Запустите NetFix от администратора.");
                SecondaryBtn.Content = "Закрыть";
                return;
            }

            _cache = ZapretConfigService.LoadCacheFor(ZapretPaths.GenerationV2) ?? _cache;
            LogOk($"Победитель сохранён как {Path.GetFileName(bat)} — теперь в списке стратегий (кэш обновлён).");
            LogOk($"Фитнес: {winner.PassedTests}/{winner.TotalTargets} тестов, пинг {winner.AvgPing} мс, score {winner.Score:0}.");

            SetStatus("LucideCircleCheck", StatusSuccess, "Стратегия подобрана",
                $"Готово: {Path.GetFileName(bat)} — {winner.PassedTests}/{winner.TotalTargets} тестов, пинг {winner.AvgPing} мс. Откройте список и примените её.");
            SecondaryBtn.Content = "Выбрать конфиг";
            PrimaryBtn.Content = "Закрыть";
            PrimaryBtn.Visibility = Visibility.Visible;
            // Зелёная плашка «Стратегия подобрана» и лог поколений остаются на экране;
            // переход в список делает сам пользователь кнопкой «Выбрать конфиг» (SecondaryBtn).
        }
        catch (OperationCanceledException)
        {
            Log("Подбор отменён.");
            SetStatus("LucideTriangleAlert", StatusWarning, "Подбор отменён", "Генетический подбор остановлен. Уже сохранённые поколения не записываются.");
            SecondaryBtn.Content = "Закрыть";
            PrimaryBtn.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            Log($"Ошибка: {ex.Message}");
            SetStatus("LucideCircleAlert", StatusError, "Подбор прервался", ex.Message);
            SecondaryBtn.Content = "Закрыть";
            PrimaryBtn.Visibility = Visibility.Collapsed;
        }
        finally
        {
            _genevaRunning = false;
            _genevaCts?.Dispose();
            _genevaCts = null;
            GenevaLink.IsEnabled = true;
        }
    }
}