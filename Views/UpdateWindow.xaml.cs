using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NetFix.Services;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using ColorConverter = System.Windows.Media.ColorConverter;

namespace NetFix.Views;

public partial class UpdateWindow : Window
{
    private enum UpdateState { Warning, Checking, Error, UpToDate, Available, ConfirmSkip, Downloading, DownloadError }

    private const string NeutralColor = "#A1A1AA";
    private const string SuccessColor = "#22c55e";
    private const string WarningColor = "#eab308";
    private const string ErrorColor = "#ef4444";
    private const double FallbackBarWidth = 300;
    private const double IndeterminateWidth = 80;

    private UpdateState _state;
    private string _downloadUrl = "";
    private string _newVersion = "";
    private readonly CancellationTokenSource _downloadCancellation = new();
    private Color _glowTint = Controls.CardGlow.Gray;
    private double _glowPeak = Controls.CardGlow.SurfacePeak;
    private Brush? _titleBaseBrush;
    private TranslateTransform? _titleShimmerShift;
    private const string ReleasesUrl = "https://github.com/rupleide/NetFix/releases";
    private static readonly TimeSpan GlowPulse = TimeSpan.FromSeconds(2.2);
    private static readonly TimeSpan IconBobDuration = TimeSpan.FromSeconds(1.1);
    private static readonly TimeSpan ShimmerCycle = TimeSpan.FromSeconds(4.5);
    private static readonly TimeSpan ShimmerPass = TimeSpan.FromSeconds(1.6);

    public bool ReduceMotion { get; set; }

    public UpdateWindow()
    {
        InitializeComponent();
        NetFix.Controls.WindowEnter.Attach(this, WindowShell);
        Loaded += (_, _) => ApplyGlow();
        Closed += (_, _) => _downloadCancellation.Cancel();
        ShowWarningState();
    }

    private void Header_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed) DragMove();
    }

    private void MinBtn_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void CaptionCloseBtn_Click(object sender, RoutedEventArgs e) => Close();

    public void InitWithUpdate(string newVersion, string downloadUrl) => ShowUpdateAvailableState(newVersion, downloadUrl);

    private void ShowWarningState()
    {
        _state = UpdateState.Warning;
        SetStatus("LucideTriangleAlert", WarningColor,
            "Проверка обновлений",
            "Перед проверкой выключите VPN и остановите Zapret и TgWsProxy, иначе GitHub может не ответить.");
        HideProgress();
        VersionPanel.Visibility = Visibility.Collapsed;
        SetButtons("Проверить", "Отмена");
    }

    private void ShowCheckingState()
    {
        _state = UpdateState.Checking;
        SetStatus("LucideRefreshCw", NeutralColor, "Проверяю обновления", "Подключаюсь к GitHub…");
        VersionPanel.Visibility = Visibility.Collapsed;
        ShowIndeterminateProgress();
        SetButtons(null, "Отмена");
    }

    private void ShowErrorState()
    {
        _state = UpdateState.Error;
        SetStatus("LucideCircleAlert", ErrorColor,
            "GitHub не ответил",
            "Выключите VPN и Zapret и попробуйте снова. Если не поможет, скачайте новую версию со страницы NetFix на GitHub.");
        HideProgress();
        VersionPanel.Visibility = Visibility.Collapsed;
        SetButtons("Попробовать снова", "Отмена");
    }

    private void ShowUpToDateState()
    {
        _state = UpdateState.UpToDate;
        SetStatus("LucideCircleCheck", SuccessColor,
            "У вас последняя версия",
            $"Установлен NetFix {AppVersion.Current}, обновлять ничего не нужно.");
        HideProgress();
        VersionPanel.Visibility = Visibility.Collapsed;
        SetButtons("Готово", null);
    }

    private void ShowUpdateAvailableState(string newVersion, string downloadUrl)
    {
        _state = UpdateState.Available;
        _newVersion = newVersion;
        _downloadUrl = downloadUrl;
        SetStatus("LucideArrowDownToLine", SuccessColor,
            "Доступна новая версия",
            "Обновление скачается с GitHub и установится само. NetFix закроется на время установки и откроется снова.",
            hero: true);
        HideProgress();
        ShowVersions(SuccessColor);
        SetButtons("Установить", "Отмена");
    }

    private void ShowConfirmSkipState()
    {
        _state = UpdateState.ConfirmSkip;
        SetStatus("LucideTriangleAlert", WarningColor,
            "Точно не хотите обновить NetFix?",
            "В новой версии много нового: то, что раньше не работало, может заработать стабильнее, плюс полезные улучшения.");
        HideProgress();
        ShowVersions(WarningColor);
        SetButtons("Обновить", "Отмена");
    }

    private void ShowDownloadingState()
    {
        _state = UpdateState.Downloading;
        SetStatus("LucideArrowDownToLine", SuccessColor,
            "Скачиваю обновление",
            "Не закрывайте окно, иначе загрузка прервётся.",
            hero: true);
        ShowVersions(SuccessColor);
        ShowIndeterminateProgress();
        SetButtons(null, "Отмена");
    }

    private void ShowDownloadErrorState()
    {
        _state = UpdateState.DownloadError;
        SetStatus("LucideCircleAlert", ErrorColor,
            "Не удалось скачать обновление",
            "Проверьте интернет, выключите VPN и попробуйте ещё раз.");
        HideProgress();
        ShowVersions(SuccessColor);
        SetButtons("Попробовать снова", "Отмена");
    }

    private async Task CheckWithRetriesAsync()
    {
        const int maxAttempts = 3;

        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            if (_state != UpdateState.Checking) return;

            bool isFallback = attempt == maxAttempts;
            StatusText.Text = attempt == 1
                ? "Подключаюсь к GitHub…"
                : $"Подключаюсь к GitHub, попытка {attempt} из {maxAttempts}…";

            var (hasUpdate, newVersion, downloadUrl, error) = await UpdateService.CheckAsync(useWebFallback: isFallback);
            if (_state != UpdateState.Checking) return;

            if (string.IsNullOrEmpty(error) && !string.IsNullOrEmpty(newVersion))
            {
                if (hasUpdate)
                    ShowUpdateAvailableState(newVersion, downloadUrl);
                else
                    ShowUpToDateState();
                return;
            }

            if (attempt < maxAttempts)
                await Task.Delay(1500);
        }

        if (_state == UpdateState.Checking)
            ShowErrorState();
    }

    private async Task DownloadAsync()
    {
        ShowDownloadingState();
        try
        {
            _speedClock.Restart();
            _speedSampleBytes = 0;
            _speedSampleMs = 0;
            _bytesPerSecond = 0;
            await UpdateService.DownloadAndInstallAsync(_downloadUrl, null, _downloadCancellation.Token,
                (downloaded, total) => Dispatcher.Invoke(() => ReportBytes(downloaded, total)));
        }
        catch (OperationCanceledException) when (_downloadCancellation.IsCancellationRequested)
        {
            Console.WriteLine("Скачивание обновления отменено");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Скачивание обновления не удалось: {ex.Message}");
            ShowDownloadErrorState();
        }
    }

    private async void PrimaryBtn_Click(object sender, RoutedEventArgs e)
    {
        switch (_state)
        {
            case UpdateState.Warning:
            case UpdateState.Error:
                ShowCheckingState();
                await CheckWithRetriesAsync();
                break;
            case UpdateState.Available:
            case UpdateState.ConfirmSkip:
            case UpdateState.DownloadError:
                await DownloadAsync();
                break;
            case UpdateState.UpToDate:
                Close();
                break;
        }
    }

    private void SecondaryBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_state == UpdateState.Available)
        {
            ShowConfirmSkipState();
            return;
        }
        Close();
    }

    private void SetStatus(string iconKey, string colorHex, string title, string message, bool hero = false)
    {
        TitleText.Text = title;
        StatusText.Text = message;
        if (TryFindResource(iconKey) is Geometry icon)
            StatusIcon.Data = icon;
        var color = ToColor(colorHex);
        StatusIcon.Stroke = new SolidColorBrush(color);
        StatusIconTile.Background = new SolidColorBrush(Color.FromArgb(0x1F, color.R, color.G, color.B));
        StatusIconTile.BorderBrush = new SolidColorBrush(Color.FromArgb(hero ? (byte)0x55 : (byte)0x26, color.R, color.G, color.B));
        WhatsNewLink.Visibility = hero && !string.IsNullOrEmpty(_newVersion) ? Visibility.Visible : Visibility.Collapsed;
        if (hero) StartHero(color);
        else StopHero();
        (_glowTint, _glowPeak) = colorHex switch
        {
            ErrorColor => (Controls.CardGlow.Danger, Controls.CardGlow.DangerPeak),
            WarningColor or SuccessColor => (color, Controls.CardGlow.TonedPeak),
            _ => (Controls.CardGlow.Gray, Controls.CardGlow.SurfacePeak)
        };
        ApplyGlow();
    }

    private void ShowVersions(string newColorHex)
    {
        var color = ToColor(newColorHex);
        CurrentVersionText.Text = AppVersion.Current;
        NewVersionText.Text = _newVersion;
        NewVersionText.Foreground = new SolidColorBrush(color);
        NewVersionLabel.Foreground = new SolidColorBrush(color);
        NewVersionGlow.Color = color;
        VersionArrow.Stroke = new SolidColorBrush(Color.FromArgb(0xCC, color.R, color.G, color.B));
        VersionPanel.Visibility = string.IsNullOrEmpty(_newVersion) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void WhatsNewLink_Click(object sender, RoutedEventArgs e)
    {
        var url = string.IsNullOrEmpty(_newVersion) ? ReleasesUrl : $"{ReleasesUrl}/tag/v{_newVersion.TrimStart('v')}";
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Не удалось открыть {url}: {ex.Message}");
        }
    }

    private readonly System.Diagnostics.Stopwatch _speedClock = new();
    private long _speedSampleBytes;
    private long _speedSampleMs;
    private double _bytesPerSecond;
    private const double SpeedSmoothing = 0.3;

    private void ReportBytes(long downloaded, long total)
    {
        if (_state != UpdateState.Downloading) return;

        long now = _speedClock.ElapsedMilliseconds;
        long deltaMs = now - _speedSampleMs;
        if (deltaMs >= 150)
        {
            double instant = (downloaded - _speedSampleBytes) * 1000.0 / deltaMs;
            _bytesPerSecond = _bytesPerSecond <= 0 ? instant : _bytesPerSecond + (instant - _bytesPerSecond) * SpeedSmoothing;
            _speedSampleBytes = downloaded;
            _speedSampleMs = now;
        }

        if (total > 0)
            SetProgress((double)downloaded / total);

        ProgressDetails.Visibility = Visibility.Visible;
        ProgressAmount.Text = total > 0
            ? $"{Math.Floor(downloaded * 100.0 / total)}%  ·  {FormatMegabytes(downloaded)} из {FormatMegabytes(total)} МБ"
            : $"{FormatMegabytes(downloaded)} МБ";
        if (_bytesPerSecond <= 0)
        {
            ProgressSpeed.Text = "";
            return;
        }
        string speed = $"{FormatMegabytes((long)_bytesPerSecond)} МБ/с";
        ProgressSpeed.Text = total > 0 && downloaded < total
            ? $"{speed}  ·  ещё {FormatRemaining((total - downloaded) / _bytesPerSecond)}"
            : speed;
    }

    private static string FormatMegabytes(long bytes) =>
        (bytes / 1048576.0).ToString(bytes < 10 * 1048576L ? "0.0" : "0", System.Globalization.CultureInfo.GetCultureInfo("ru-RU"));

    private static string FormatRemaining(double seconds) => seconds switch
    {
        < 1 => "меньше секунды",
        < 60 => $"{Math.Ceiling(seconds)} с",
        _ => $"{Math.Floor(seconds / 60)} мин {Math.Ceiling(seconds % 60)} с"
    };

    private void StartHero(Color color)
    {
        IconGlow.Fill = new RadialGradientBrush(Color.FromArgb(0x50, color.R, color.G, color.B), Color.FromArgb(0, color.R, color.G, color.B));
        StartTitleShimmer(color);
        if (ReduceMotion)
        {
            IconGlow.Opacity = 0.8;
            return;
        }

        var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
        IconGlow.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1, GlowPulse) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease });
        IconBob.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-1.5, 1.5, IconBobDuration) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease });
        ArrowNudge.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-1.5, 2, IconBobDuration) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease });
    }

    private void StopHero()
    {
        IconGlow.BeginAnimation(OpacityProperty, null);
        IconGlow.Opacity = 0;
        IconBob.BeginAnimation(TranslateTransform.YProperty, null);
        ArrowNudge.BeginAnimation(TranslateTransform.XProperty, null);
        _titleShimmerShift?.BeginAnimation(TranslateTransform.XProperty, null);
        _titleShimmerShift = null;
        if (_titleBaseBrush is not null)
            TitleText.Foreground = _titleBaseBrush;
    }

    private void StartTitleShimmer(Color color)
    {
        _titleBaseBrush ??= TitleText.Foreground;
        var baseColor = _titleBaseBrush is SolidColorBrush solid ? solid.Color : Colors.White;
        var highlight = Color.FromRgb((byte)((color.R + 255) / 2), (byte)((color.G + 255) / 2), (byte)((color.B + 255) / 2));
        _titleShimmerShift?.BeginAnimation(TranslateTransform.XProperty, null);
        var shift = new TranslateTransform(-1.2, 0);
        _titleShimmerShift = shift;
        TitleText.Foreground = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5),
            RelativeTransform = shift,
            GradientStops =
            [
                new GradientStop(baseColor, 0),
                new GradientStop(baseColor, 0.38),
                new GradientStop(ThemeService.Map(highlight), 0.5),
                new GradientStop(baseColor, 0.62),
                new GradientStop(baseColor, 1)
            ]
        };
        if (ReduceMotion) return;

        var pass = new DoubleAnimationUsingKeyFrames { Duration = ShimmerCycle, RepeatBehavior = RepeatBehavior.Forever };
        pass.KeyFrames.Add(new DiscreteDoubleKeyFrame(-1.2, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        pass.KeyFrames.Add(new SplineDoubleKeyFrame(1.2, KeyTime.FromTimeSpan(ShimmerPass), new KeySpline(0.32, 0.72, 0, 1)));
        pass.KeyFrames.Add(new DiscreteDoubleKeyFrame(1.2, KeyTime.FromTimeSpan(ShimmerCycle)));
        shift.BeginAnimation(TranslateTransform.XProperty, pass);
    }

    private void SetButtons(string? primary, string? secondary)
    {
        PrimaryBtn.Content = primary;
        PrimaryBtn.Visibility = primary is null ? Visibility.Collapsed : Visibility.Visible;
        SecondaryBtn.Content = secondary;
        SecondaryBtn.Visibility = secondary is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private double BarWidth => ProgressTrack.ActualWidth > 0 ? ProgressTrack.ActualWidth : FallbackBarWidth;

    private void ShowIndeterminateProgress()
    {
        ProgressArea.Visibility = Visibility.Visible;
        ProgressDetails.Visibility = Visibility.Collapsed;
        ProgressFill.Width = 0;
        IndeterminateBar.Visibility = Visibility.Visible;
        var animation = new DoubleAnimation
        {
            From = -IndeterminateWidth,
            To = BarWidth,
            Duration = TimeSpan.FromSeconds(1.3),
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        BarTranslate.BeginAnimation(TranslateTransform.XProperty, animation);
    }

    private void SetProgress(double fraction)
    {
        StopIndeterminate();
        ProgressArea.Visibility = Visibility.Visible;
        ProgressFill.Background = new SolidColorBrush(ToColor(SuccessColor));
        ProgressFill.Width = BarWidth * Math.Clamp(fraction, 0, 1);
    }

    private void HideProgress()
    {
        StopIndeterminate();
        ProgressFill.Width = 0;
        ProgressDetails.Visibility = Visibility.Collapsed;
        ProgressArea.Visibility = Visibility.Collapsed;
    }

    private void StopIndeterminate()
    {
        BarTranslate.BeginAnimation(TranslateTransform.XProperty, null);
        IndeterminateBar.Visibility = Visibility.Collapsed;
    }

    private static Color ToColor(string hex) =>
        ThemeService.Map((Color)new ColorConverter().ConvertFrom(hex)!);

    private void ApplyGlow()
    {
        if (!IsLoaded) return;
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        Controls.CardGlow.Retint(WindowShell, Controls.CardGlow.Create(scale, _glowTint, _glowPeak));
    }
}
