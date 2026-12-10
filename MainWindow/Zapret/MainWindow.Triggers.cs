using System.Diagnostics;
using NetFix.Services;
using System.Windows;
using System.Windows.Threading;

namespace NetFix;

public partial class MainWindow
{
    private static readonly TimeSpan TriggerInterval = TimeSpan.FromSeconds(3);

    private DispatcherTimer? _triggerTimer;
    private readonly Dictionary<string, bool> _watchedRunning = new(StringComparer.OrdinalIgnoreCase);

    private void StartProgramTriggerWatcher()
    {
        if (_triggerTimer is not null) return;
        _triggerTimer = new DispatcherTimer { Interval = TriggerInterval };
        _triggerTimer.Tick += (_, _) => CheckProgramTriggers();
        _triggerTimer.Start();
    }

    private void CheckProgramTriggers()
    {
        var watched = _settings.AutoStartPrograms;
        if (watched.Count == 0)
        {
            _watchedRunning.Clear();
            return;
        }

        string? started = null;
        foreach (var program in watched)
        {
            if (!SecurityGuards.CanQueryProcessName(program.Target)) continue;
            var target = program.Target.Trim();
            var processes = Process.GetProcessesByName(target);
            bool running = processes.Length > 0;
            foreach (var process in processes) process.Dispose();

            if (_watchedRunning.TryGetValue(target, out bool was) && !was && running) started ??= program.Title;
            _watchedRunning[target] = running;
        }

        if (started is null) return;
        if (_isConnected || IsBypassBusy || IsZapretSwitching || IsTgWsSwitching || !FixBtn.IsEnabled) return;

        AppendLog($"Запущен {started}. Включаю обход.", "info");
        FixBtn_Click(FixBtn, new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    }
}
