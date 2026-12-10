using System.IO;
using System.Windows;
using NetFix.Services;

namespace NetFix;

public partial class MainWindow
{
    private static readonly TimeSpan PostStartFirstDelay = TimeSpan.FromMilliseconds(800);
    private static readonly TimeSpan PostStartStepDelay = TimeSpan.FromMilliseconds(500);

    private Views.ScenarioWindow? _scenarioWindow;

    private void ActionConfigureLaunch_Click(object sender, RoutedEventArgs e) => ShowScenarioWindow();

    private void ShowScenarioWindow()
    {
        if (_scenarioWindow is not null && _scenarioWindow.IsVisible && !Controls.WindowEnter.IsLeaving(_scenarioWindow))
        {
            _scenarioWindow.Activate();
            return;
        }

        var window = new Views.ScenarioWindow(_settings) { Owner = this };
        _scenarioWindow = window;
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_scenarioWindow, window)) _scenarioWindow = null;
        };
        window.Show();
    }

    private async void StartPostStartActions() => await RunSchemeAsync(_settings.PostStartActions.ToList(), PostStartFirstDelay);

    private async Task RunSchemeAsync(List<NetFix.Models.PostStartAction> steps, TimeSpan firstDelay)
    {
        if (steps.Count == 0) return;
        try
        {
            if (firstDelay > TimeSpan.Zero) await Task.Delay(firstDelay);
            foreach (var step in steps)
            {
                await RunSchemeStepAsync(step);
                await Task.Delay(PostStartStepDelay);
            }
        }
        catch (Exception ex)
        {
            AppendLog($"Схема прервана: {ex.Message}", "error");
        }
    }

    private async Task RunSchemeStepAsync(NetFix.Models.PostStartAction step)
    {
        switch (step.Kind)
        {
            case NetFix.Models.ScenarioStepKind.OpenSite:
                if (!SecurityGuards.IsSafeHttpUrl(step.Target))
                {
                    AppendLog($"Не открыто: «{step.Title}», разрешены только http/https адреса.", "warn");
                    break;
                }
                AppendLog($"Открываю «{step.Title}»", "info");
                LaunchAsUser(step.Target);
                break;

            case NetFix.Models.ScenarioStepKind.OpenProgram:
                if (!SecurityGuards.IsAllowedProgramTarget(step.Target) || !File.Exists(step.Target))
                {
                    AppendLog($"Не открыто: «{step.Title}», файл не найден или тип не разрешён.", "warn");
                    break;
                }
                AppendLog($"Открываю «{step.Title}»", "info");
                LaunchAsUser(step.Target);
                break;

            case NetFix.Models.ScenarioStepKind.StartTgWsProxy:
                if (DiagnosticsEngine.CheckAppStatus().TgWsProxyRunning) break;
                if (string.IsNullOrEmpty(_settings.TgWsProxyPath) || !File.Exists(_settings.TgWsProxyPath))
                {
                    AppendLog("TgWsProxy не запущен: файл не найден.", "warn");
                    break;
                }
                AppendLog("Запускаю TgWsProxy…", "info");
                StartTgWsProxyWithActivation();
                await Task.Delay(1500);
                break;

            case NetFix.Models.ScenarioStepKind.StopTgWsProxy:
                AppendLog("Выключаю TgWsProxy…", "info");
                await KillTgWsProxyProcessesAsync();
                break;

            case NetFix.Models.ScenarioStepKind.StopZapret:
                AppendLog("Выключаю Zapret…", "info");
                bool stopped = await ZapretServiceController.StopAsync();
                if (!stopped) AppendLog($"Zapret не остановился: {ZapretServiceController.LastError}", "warn");
                break;

            case NetFix.Models.ScenarioStepKind.CloseProcess:
                CloseProgramByName(step);
                break;
        }
    }

    private void CloseProgramByName(NetFix.Models.PostStartAction step)
    {
        if (!SecurityGuards.IsSafeProcessName(step.Target))
        {
            AppendLog($"Не закрыто: «{step.Title}», имя процесса запрещено.", "warn");
            return;
        }

        var processName = step.Target.Trim();
        var processes = System.Diagnostics.Process.GetProcessesByName(processName);
        if (processes.Length == 0)
        {
            AppendLog($"«{step.Title}» не запущен", "info");
            return;
        }

        var processDetails = new List<string>();
        foreach (var process in processes)
        {
            try
            {
                processDetails.Add(ProcessSafety.TryGetProcessPath(process) ?? process.ProcessName);
            }
            finally { process.Dispose(); }
        }

        ShowConfirmDialog(
            "Закрыть процесс?",
            $"Закрыть все процессы «{step.Title}» ({processes.Length})?\n\n{string.Join("\n", processDetails.Take(5))}",
            confirmed =>
            {
                if (!confirmed) return;
                AppendLog($"Закрываю «{step.Title}»", "info");
                var currentProcesses = System.Diagnostics.Process.GetProcessesByName(processName);
                foreach (var process in currentProcesses)
                {
                    try { process.Kill(); }
                    catch (Exception ex) { AppendLog($"Не удалось закрыть «{step.Title}»: {ex.Message}", "warn"); }
                    finally { process.Dispose(); }
                }
            },
            confirmText: "Закрыть",
            confirmIsDestructive: true);
    }

    private async Task TurnOffBySchemeAsync(List<NetFix.Models.PostStartAction> steps)
    {
        AppendLog("Выключаю по схеме…", "info");
        await RunSchemeAsync(steps, TimeSpan.Zero);
        SetFixBtnDisconnected();
        UpdateActiveApps();
        NetFix.Services.SoundService.PlayPowerOff();
        AppendLog("Схема выключения выполнена.", "ok");
    }
}
