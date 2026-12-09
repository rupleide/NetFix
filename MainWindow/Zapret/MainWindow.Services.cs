using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NetFix.Services;

namespace NetFix;

public partial class MainWindow
{
    public const double ServicesPanelWidth = 360;

    private static readonly KeySpline PanelOpenSpline = new(0.32, 0.72, 0, 1);
    private static readonly KeySpline PanelCloseSpline = new(0.4, 0, 0.2, 1);

    private static TimeSpan PanelSlideDuration(bool open, double remaining) =>
        TimeSpan.FromSeconds(open ? 0.5 * Math.Max(0.55, remaining) : 0.42 * Math.Max(0.6, remaining));

    private bool _servicesOpen;

    private static AnimationTimeline CreateServicesViewSlide(double from, double to)
    {
        var slide = new DoubleAnimationUsingKeyFrames();
        slide.KeyFrames.Add(new SplineDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.42)), PanelOpenSpline));
        return slide;
    }

    private static AnimationTimeline CreatePanelDim(bool open) =>
        new DoubleAnimation(open ? 1 : 0, TimeSpan.FromSeconds(open ? 0.3 : 0.34))
        {
            EasingFunction = new SineEase { EasingMode = open ? EasingMode.EaseOut : EasingMode.EaseIn }
        };

    private void UpdateHomeBackgroundPause()
    {
        bool covered = _logDrawerOpen || IsWindowIdle;
        HomeShape.Paused = covered;
        if (covered)
        {
            HomeGlobe.Paused = true;
            HomeGlobe.CacheMode ??= new BitmapCache { RenderAtScale = 1 };
        }
        else
        {
            HomeGlobe.CacheMode = null;
            HomeGlobe.Paused = false;
        }
        UpdateAuraRendering();
    }

    private bool _servicesOpening;
    private bool _servicesCloseQueued;

    private void AnimateServicesPanel(bool open)
    {
        if (!open && _servicesOpening)
        {
            _servicesCloseQueued = true;
            return;
        }
        if (open)
            _servicesCloseQueued = false;

        if (_servicesOpen == open && (open ? ServicesLayer.Visibility == Visibility.Visible : ServicesLayer.Visibility != Visibility.Visible))
            return;
        _servicesOpen = open;
        QueueHeaderTabsUpdate();
        SoundService.Play(open ? UiSound.PanelOpen : UiSound.PanelClose);

        if (open)
        {
            ServicesLayer.Visibility = Visibility.Visible;
            ApplyGlowToCards(ServicesPanel, PanelGlowPeak);
        }

        double target = open ? 0 : ServicesPanelWidth;
        double remaining = Math.Clamp(Math.Abs(target - ServicesTrans.X) / ServicesPanelWidth, 0, 1);
        var duration = PanelSlideDuration(open, remaining);

        ServicesPanel.CacheMode ??= new BitmapCache { RenderAtScale = 1, SnapsToDevicePixels = true };
        var slide = new DoubleAnimationUsingKeyFrames();
        slide.KeyFrames.Add(new SplineDoubleKeyFrame(target, KeyTime.FromTimeSpan(duration), open ? PanelOpenSpline : PanelCloseSpline));
        _servicesOpening = open;
        slide.Completed += (_, _) =>
        {
            ServicesPanel.CacheMode = null;
            if (_servicesOpen)
            {
                _servicesOpening = false;
                if (_servicesCloseQueued)
                {
                    _servicesCloseQueued = false;
                    AnimateServicesPanel(false);
                }
                return;
            }
            ServicesLayer.Visibility = Visibility.Collapsed;
            ResetServicesPanelViews();
        };
        StartSlideProbe(open ? "Сервисы: открытие" : "Сервисы: закрытие", () => ServicesTrans.X, duration);
        ServicesTrans.BeginAnimation(TranslateTransform.XProperty, slide);

        ServicesBackdrop.BeginAnimation(OpacityProperty, CreatePanelDim(open));
    }

    private bool _zapretGlowRunning, _tgWsGlowRunning, _zapretGlowUpdate, _tgWsGlowUpdate;

    private void RefreshServiceGlows()
    {
        ShowServiceGlow(ZapretServiceGlow, _zapretGlowRunning, _zapretGlowUpdate);
        ShowServiceGlow(TgWsServiceGlow, _tgWsGlowRunning, _tgWsGlowUpdate);
    }

    private static void ShowServiceGlow(NetFix.Controls.SideGlow glow, bool running, bool needsUpdate)
    {
        if (running || needsUpdate) glow.Tint = needsUpdate ? ServicesUpdateAccentBrush.Color : NetFix.Controls.SideGlow.Running;
        glow.SetActive(running || needsUpdate);
    }

    private void ApplyServicesVersionInfo(bool checkFailed, string zapretCurrent, bool zapretNeedsUpdate, string zapretLatest,
        string tgWsProxyCurrent, bool tgWsProxyNeedsUpdate, string tgWsProxyLatest)
    {
        if (!checkFailed)
        {
            ServicesZapretVersion.Text = FormatInstalledVersion(zapretCurrent);
            ServicesTgWsVersion.Text = FormatInstalledVersion(tgWsProxyCurrent);
        }

        _zapretGlowUpdate = !checkFailed && zapretNeedsUpdate;
        _tgWsGlowUpdate = !checkFailed && tgWsProxyNeedsUpdate;
        RefreshServiceGlows();

        string zapretNew = TrimVersionPrefix(zapretLatest);
        string tgWsNew = TrimVersionPrefix(tgWsProxyLatest);

        (string iconKey, string title, string note, bool canUpdate) = (checkFailed, zapretNeedsUpdate, tgWsProxyNeedsUpdate) switch
        {
            (true, _, _) => ("LucideCircleAlert", "Не удалось проверить", "Нет ответа от GitHub", false),
            (_, true, true) => ("LucideCircleArrowDown", "Доступны обновления", $"Zapret {zapretNew}, TgWsProxy {tgWsNew}", true),
            (_, true, false) => ("LucideCircleArrowDown", $"Доступна Zapret {zapretNew}", $"Сейчас {TrimVersionPrefix(zapretCurrent)}", true),
            (_, false, true) => ("LucideCircleArrowDown", $"Доступна TgWsProxy {tgWsNew}", $"Сейчас {TrimVersionPrefix(tgWsProxyCurrent)}", true),
            _ => ("LucideCircleCheck", "Всё обновлено", "Стоят последние версии", false)
        };

        ServicesUpdateIcon.Data = (Geometry)FindResource(iconKey);
        ServicesUpdateIcon.Stroke = canUpdate ? ServicesUpdateAccentBrush : ServicesUpdateMutedBrush;
        ServicesUpdateText.Text = title;
        ServicesUpdateNote.Text = note;
        UpdateComponentsBtn.Visibility = canUpdate ? Visibility.Visible : Visibility.Collapsed;
        ServicesRecheckBtn.Visibility = canUpdate ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void ServicesRecheckBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!ServicesRecheckBtn.IsEnabled) return;

        ServicesRecheckBtn.IsEnabled = false;
        ServicesUpdateText.Text = "Проверяю обновления…";
        ServicesUpdateNote.Text = "Zapret и TgWsProxy";
        var spin = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9)) { RepeatBehavior = RepeatBehavior.Forever, SpeedRatio = 1 };
        ServicesRecheckSpin.BeginAnimation(RotateTransform.AngleProperty, spin);
        try
        {
            await UpdateVersionStatusAsync();
        }
        finally
        {
            ServicesRecheckSpin.BeginAnimation(RotateTransform.AngleProperty, null);
            ServicesRecheckSpin.Angle = 0;
            ServicesRecheckBtn.IsEnabled = true;
        }
    }

    private static readonly SolidColorBrush ServicesUpdateAccentBrush = CreateFrozenBrush(0xfb, 0x92, 0x3c);
    private static readonly SolidColorBrush ServicesUpdateMutedBrush = CreateFrozenBrush(0xa1, 0xa1, 0xaa);

    private static string FormatInstalledVersion(string version) =>
        string.IsNullOrEmpty(version) ? "не установлен" : TrimVersionPrefix(version);

    private static string TrimVersionPrefix(string version) =>
        version.StartsWith('v') || version.StartsWith('V') ? version[1..] : version;

    private async void UpdateServicesDnsValue()
    {
        try
        {
            var (isDhcp, configured) = await Task.Run(DnsManagerService.GetPhysicalDnsSettings);
            if (isDhcp || configured.Count == 0)
            {
                ServicesDnsValue.Text = "Автоматически";
                return;
            }

            var known = DnsManagerService.GetAllServers(_settings)
                .FirstOrDefault(server => configured.Contains(server.Primary));
            ServicesDnsValue.Text = known?.Name ?? configured[0];
        }
        catch (Exception ex)
        {
            UiLog($"Сервисы: не удалось прочитать DNS: {ex.Message}");
            ServicesDnsValue.Text = "-";
        }
    }
}
