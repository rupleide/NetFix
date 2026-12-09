using System.Windows;
using System.Windows.Threading;

namespace NetFix;

public partial class MainWindow
{
    private static readonly TimeSpan PrewarmDelay = TimeSpan.FromSeconds(3);
    private bool _panelsPrewarmed;

    private async Task PrewarmPanelsAsync()
    {
        if (_panelsPrewarmed) return;
        _panelsPrewarmed = true;

        await Task.Delay(PrewarmDelay);
        foreach (FrameworkElement layer in new FrameworkElement[] { ServicesLayer, SettingsLayer, LogDrawer })
        {
            await Dispatcher.InvokeAsync(() => LayOutHidden(layer), DispatcherPriority.ApplicationIdle);
        }
    }

    private void LayOutHidden(FrameworkElement layer)
    {
        if (layer.Visibility != Visibility.Collapsed) return;

        var clock = System.Diagnostics.Stopwatch.StartNew();
        layer.Visibility = Visibility.Hidden;
        layer.UpdateLayout();
        layer.Visibility = Visibility.Collapsed;
        UiLog($"Прогрев: {layer.Name} за {clock.ElapsedMilliseconds} мс");
    }
}
