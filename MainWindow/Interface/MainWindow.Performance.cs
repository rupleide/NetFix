using System.Windows;

namespace NetFix;

public partial class MainWindow
{
    private static readonly TimeSpan NormalPingInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan EconomyPingInterval = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan NormalStatusInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan EconomyStatusInterval = TimeSpan.FromSeconds(3);
    private const int EconomyNetworkCheckEveryTicks = 10;

    private TimeSpan PingInterval => _settings.MaxPerformance ? EconomyPingInterval : NormalPingInterval;
    private TimeSpan StatusInterval => _settings.MaxPerformance ? EconomyStatusInterval : NormalStatusInterval;
    private int NetworkCheckEveryTicks => _settings.MaxPerformance ? EconomyNetworkCheckEveryTicks : NETWORK_CHECK_EVERY_TICKS;

    private void ApplyPerformanceModes()
    {
        bool max = _settings.MaxPerformance;
        HomeGlobe.LowQuality = _settings.PerformanceMode;
        HomeShape.LowQuality = _settings.PerformanceMode;
        ApplyHomeBackground();
        ApplyMouseTrail();
        ApplyNewYear();
        GlobeHost.Visibility = max ? Visibility.Collapsed : Visibility.Visible;
        OrbAuraCanvas.Visibility = max ? Visibility.Collapsed : Visibility.Visible;
        if (!max) Dispatcher.BeginInvoke(UpdateGlobePlacement, System.Windows.Threading.DispatcherPriority.Loaded);
        PerformanceModeCB.IsEnabled = !max;
        PerformanceModeCB.Opacity = max ? 0.45 : 1;

        if (_pingTimer is not null) _pingTimer.Interval = PingInterval;
        if (_monitorTimer is not null) _monitorTimer.Interval = StatusInterval;

        if (max)
        {
            _auroraTimer?.Stop();
            _netTimer?.Stop();
        }
        else if (IsVisible)
        {
            _auroraTimer?.Start();
            _netTimer?.Start();
        }
    }
}
