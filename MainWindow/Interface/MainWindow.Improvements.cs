using System.IO;
using NetFix.Models;
using NetFix.Services;

namespace NetFix;

public partial class MainWindow
{
    private bool _speedTestPostponed;
    private Task? _speedTestTask;

    private bool RefuseWhileServiceSwitching()
    {
        if (!IsZapretSwitching && !IsTgWsSwitching) return false;
        AppendLog("Дождитесь, пока закончится включение или выключение сервиса.", "warn");
        return true;
    }

    private bool RefuseWhileBypassBusy()
    {
        if (!IsBypassBusy) return false;
        AppendLog("Дождитесь окончания текущей операции на главном экране.", "warn");
        return true;
    }

    private void RunStartupSpeedTest()
    {
        if (_settings.MaxPerformance) return;

        if (_settings.StartMinimizedToTray && Environment.GetCommandLineArgs().Contains("--autostart"))
        {
            _speedTestPostponed = true;
            return;
        }
        _ = RunSpeedTestOnceAsync();
    }

    private Task RunSpeedTestOnceAsync()
    {
        if (_speedTestTask is null or { IsCompleted: true })
            _speedTestTask = Task.Run(RunSpeedTestAsync);
        return _speedTestTask;
    }

    private void RunPostponedSpeedTest()
    {
        if (!_speedTestPostponed) return;
        _speedTestPostponed = false;
        _netTimer?.Start();
        _ = RunSpeedTestOnceAsync();
    }

    private bool ComponentsPresent() =>
        (!_settings.EnableZapret || File.Exists(_settings.ZapretPath))
        && (!_settings.EnableTgWsProxy || File.Exists(_settings.TgWsProxyPath));

    private async Task<bool> ConfirmInternetOrStopAsync(CancellationToken cancel)
    {
        bool online;
        try
        {
            online = await DiagnosticsEngine.CheckInternetAsync(cancel).WaitAsync(cancel)
                || await DiagnosticsEngine.CheckInternetAsync(cancel).WaitAsync(cancel);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            await FinishCancelledStartAsync();
            return false;
        }
        if (online || _settings.ForceNetworkOk) return true;

        StopLongCheckTimer();
        _checkInProgress = false;
        _startCancel = null;
        SetFixBtnDisconnected();
        FixBtn.IsEnabled = true;
        PlayErrorRing();
        AppendLog("Нет интернета, проверка невозможна. Подключитесь к сети и нажмите кнопку ещё раз.", "error", activityText: "Нет интернета");
        return false;
    }

    private void WarnAboutGeoHideConflict(ModEntry mod)
    {
        string folder = Path.GetFileName(mod.FolderPath);
        if (!folder.Equals("geo_hide", StringComparison.OrdinalIgnoreCase) && !mod.Name.Contains("GeoHide", StringComparison.OrdinalIgnoreCase)) return;
        if (!DnsManagerService.DetectActiveDnsName(_settings).Contains("GeoHide", StringComparison.OrdinalIgnoreCase)) return;

        ShowNotification("GeoHide включён дважды",
            "Сейчас работают и DNS от GeoHide, и его hosts-мод. Вместе они мешают друг другу, оставьте что-то одно.",
            isError: false, isWarning: true);
    }
}
