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

        // Прогрев кэша градиентов ауры запускаем сразу, не дожидаясь PrewarmDelay:
        // GetAuraBrush строит BitmapSource 384×384 (147 456 пикселей × 4 слоя × 4 состояния)
        // и в конце вызывает .Freeze() — ImageBrush потокобезопасен. Если пользователь нажмёт
        // «Включить» в первые секунды, UI-поток просто возьмёт готовый кэш под lock без фриза.
        _ = Task.Run(() =>
        {
            foreach (GlobeStatus st in Enum.GetValues<GlobeStatus>())
                for (int layer = 0; layer < 4; layer++)
                    GetAuraBrush(st, layer);
        });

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
