using System.Diagnostics;
using NetFix.Services;

namespace NetFix;

public partial class MainWindow
{
    private static readonly TimeSpan ConflictCheckDelay = TimeSpan.FromSeconds(4);
    private bool _antivirusHelpShown;
    private string? _pendingConflicts;

    private async Task CheckConflictingProgramsAsync()
    {
        try
        {
            await Task.Delay(ConflictCheckDelay);
            var found = await Task.Run(() => ConflictDetector.Find(_settings.ZapretPath, _settings.TgWsProxyPath));
            string signature = string.Join("; ", found);
            if (found.Count == 0 || signature == _settings.AcknowledgedConflicts)
            {
                if (found.Count == 0 && _settings.AcknowledgedConflicts.Length > 0)
                {
                    _settings.AcknowledgedConflicts = "";
                    SettingsService.Save(_settings);
                }
                return;
            }

            AppendLog($"Могут мешать обходу: {signature}", "warn", activityText: "Найдены мешающие программы");
            if (!_settings.ShowConflictWarning) return;
            _pendingConflicts = signature;
            ShowPendingConflicts();
        }
        catch (Exception ex)
        {
            UiLog($"Проверка мешающих программ: {ex.Message}");
        }
    }

    private void ShowPendingConflicts()
    {
        if (_pendingConflicts is not { } signature || !IsVisible || _activeDialogOverlay is not null) return;
        _pendingConflicts = null;

        ShowDialogCard(
            "Мешающие программы",
            $"Одновременно с NetFix работают: {signature}.\n\nОни могут ломать обход блокировок. Если что-то не открывается, закройте их и включите обход снова.",
            "LucideTriangleAlert",
            DialogTone.Warning,
            "Понятно",
            null,
            secondaryText: null,
            linkText: "Больше не показывать",
            onLink: () =>
            {
                _settings.ShowConflictWarning = false;
                SettingsService.Save(_settings);
                AppendLog("Предупреждение о мешающих программах отключено, они по-прежнему пишутся в журнал", "info");
            });
        _settings.AcknowledgedConflicts = signature;
        SettingsService.Save(_settings);
    }

    private void OfferAntivirusHelp(string? error)
    {
        if (_antivirusHelpShown || _activeDialogOverlay is not null || error?.Contains("антивирус", StringComparison.OrdinalIgnoreCase) != true) return;
        _antivirusHelpShown = true;

        ShowDialogCard(
            "Возможно, мешает антивирус",
            "Zapret не поднялся. NetFix не может точно определить причину, но часто это антивирус: он блокирует WinDivert, драйвер, через который работает Zapret.\n\n" +
            $"1. Защитник Windows: «Защита от вирусов и угроз» → «Управление настройками» → «Добавление или удаление исключений» → папка {ZapretPaths.RootV1}.\n" +
            $"2. Другой антивирус: добавьте {ZapretPaths.RootV1} в исключения в его настройках.\n" +
            "3. Если файлы уже удалены, восстановите их из карантина или переустановите компоненты.",
            "LucideShield",
            DialogTone.Warning,
            "Открыть Защитник",
            OpenDefenderSettings);
    }

    private void OpenDefenderSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("windowsdefender://threatsettings") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppendLog($"Не удалось открыть настройки Защитника: {ex.Message}", "error");
        }
    }
}
