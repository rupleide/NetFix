using System.Windows.Media;
using System.Windows.Media.Animation;
using NetFix.Models;
using NetFix.Services;

namespace NetFix;

public partial class MainWindow
{
    private static readonly TimeSpan StartCancelGuard = TimeSpan.FromSeconds(1);

    private CancellationTokenSource? _startCancel;
    private DateTime _startRequestedAt;
    private (bool Zapret, bool TgWs) _runningBeforeStart;

    private bool CanCancelStart =>
        _startCancel is { IsCancellationRequested: false }
        && (_checkInProgress || _autoFixRunning)
        && !_isInstalling;

    private void CancelStart()
    {
        if (!CanCancelStart) return;

        _startCancel!.Cancel();
        StopLongCheckTimer();
        FixBtn.IsEnabled = false;
        AnimateButtonLabel(WorkingLine1, "Отменяю...");
        SetupProgLbl.Text = "Возвращаю как было...";
        AppendLog("Отменяю запуск…", "info");
    }

    private async Task FinishCancelledStartAsync()
    {
        try
        {
            var now = DiagnosticsEngine.CheckAppStatus();
            if (!_runningBeforeStart.Zapret && now.ZapretRunning) await ZapretServiceController.StopAsync();
            if (!_runningBeforeStart.TgWs && now.TgWsProxyRunning) await KillTgWsProxyProcessesAsync();
        }
        catch (Exception ex)
        {
            AppendLog($"Не всё удалось остановить: {ex.Message}", "warn");
        }
        finally
        {
            _startCancel = null;
            _checkInProgress = false;
            _autoFixRunning = false;
            _discord.IsScanning = false;
            SpinOffset.BeginAnimation(RotateTransform.AngleProperty, null);
            SpinRotation2.BeginAnimation(RotateTransform.AngleProperty, null);
            SetFixBtnDisconnected();
            FixBtn.IsEnabled = true;
            var status = DiagnosticsEngine.CheckAppStatus();
            ReportCancelOutcome(status);
            _discord.SetAllGood(status.ZapretRunning, status.TgWsProxyRunning);
            DiscardPendingStatusRequests();
            UpdateActiveApps();
        }
    }

    private void ReportCancelOutcome(AppStatus status)
    {
        var leftover = DescribeRunning(
            !_runningBeforeStart.Zapret && status.ZapretRunning,
            !_runningBeforeStart.TgWs && status.TgWsProxyRunning);
        if (leftover is null)
        {
            SoundService.PlayPowerOff();
            AppendLog("Запуск отменён", "info");
            return;
        }

        SoundService.PlayFinal(success: false);
        AppendLog($"Запуск отменён, но остановить не удалось: {leftover}. Проверьте раздел «Сервисы».", "warn", activityText: $"Ещё работает: {leftover}");
    }

    private static string? DescribeRunning(bool zapret, bool tgWs) => (zapret, tgWs) switch
    {
        (true, true) => "Zapret и TgWsProxy",
        (true, false) => "Zapret",
        (false, true) => "TgWsProxy",
        _ => null
    };
}
