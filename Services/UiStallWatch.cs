using System.Diagnostics;
using System.Windows.Threading;

namespace NetFix.Services;

public static class UiStallWatch
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Threshold = TimeSpan.FromMilliseconds(700);
    private static bool _started;

    public static void Start(Dispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        if (_started) return;
        _started = true;
        _ = Task.Run(() => WatchAsync(dispatcher));
    }

    private static async Task WatchAsync(Dispatcher dispatcher)
    {
        try
        {
            while (!dispatcher.HasShutdownStarted)
            {
                await Task.Delay(Interval);
                var clock = Stopwatch.StartNew();
                await dispatcher.InvokeAsync(() => { }, DispatcherPriority.Input);
                if (clock.Elapsed >= Threshold)
                    ServiceDebugLog.Write("ui-stall", $"Интерфейс не отвечал {clock.ElapsedMilliseconds} мс, задач в очереди пула: {ThreadPool.PendingWorkItemCount}");
            }
        }
        catch (OperationCanceledException)
        {
            Debug.WriteLine("UiStallWatch: приложение закрывается");
        }
    }
}
