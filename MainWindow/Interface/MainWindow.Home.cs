using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NetFix.Controls;
using NetFix.Services;

using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using Path = System.IO.Path;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;

namespace NetFix;

public partial class MainWindow
{
    private const string IdleLine1 = "Включить";
    private const string IdleLine2 = "нажмите, чтобы начать";
    private const string WorkingLine1 = "Подключение…";
    private const string ConnectedLine1 = "Подключено";
    private const double LogDrawerHeight = 432;

    private static readonly Color LightAccentColor = Color.FromRgb(0x1D, 0x4E, 0xD8);
    private static readonly Color LightSuccessColor = Color.FromRgb(0x13, 0x73, 0x33);
    private static readonly Color LightDangerColor = Color.FromRgb(0xB4, 0x23, 0x18);
    private static readonly Color LightBorderColor = Color.FromRgb(0xD9, 0xDC, 0xE5);
    private static readonly Color LightShadowColor = Color.FromRgb(0x1C, 0x24, 0x40);
    private static readonly Color LightFaceEdgeColor = Color.FromRgb(0xEE, 0xF2, 0xF8);
    private static readonly Color LightFaceRingColor = Color.FromRgb(0xA0, 0xAB, 0xBF);

    private static readonly Color IdleIconColor = NetFix.Services.ThemeService.IsLight
        ? LightAccentColor
        : NetFix.Services.ThemeService.Rgb(0xa1, 0xa1, 0xaa);
    private static readonly Color WorkingIconColorA = NetFix.Services.ThemeService.IsLight
        ? LightAccentColor
        : NetFix.Services.ThemeService.Rgb(0xa1, 0xa1, 0xaa);
    private static readonly Color WorkingIconColorB = NetFix.Services.ThemeService.IsLight
        ? Color.FromRgb(0x31, 0x5F, 0xC5)
        : NetFix.Services.ThemeService.Rgb(0xf4, 0xf4, 0xf5);
    private static readonly Color SuccessColor = NetFix.Services.ThemeService.Rgb(0x22, 0xc5, 0x5e);
    private static readonly Color WarningColor = NetFix.Services.ThemeService.Rgb(0xea, 0xb3, 0x08);
    private static readonly Color DangerColor = NetFix.Services.ThemeService.Rgb(0xef, 0x44, 0x44);
    private static readonly Color SecondaryTextColor = NetFix.Services.ThemeService.Rgb(0xa1, 0xa1, 0xaa);
    private static readonly Color MutedColor = NetFix.Services.ThemeService.Rgb(0x71, 0x71, 0x7a);

    private const int DwmWindowCornerPreference = 33;
    private const int DwmCornerRound = 2;

    private const double AuraOrbSize = 238;
    private const double AuraTransitionSeconds = 1.2;

    private const int AuraBitmapSize = 384;
    private const double OrbGlowSize = 270;

    private static readonly Dictionary<(GlobeStatus Status, int Layer), ImageBrush> AuraBrushCache = [];
    private static readonly object AuraBrushCacheLock = new();
    private readonly System.Windows.Shapes.Ellipse _auraSpot1Prev = new() { IsHitTestVisible = false };
    private readonly System.Windows.Shapes.Ellipse _auraSpot2Prev = new() { IsHitTestVisible = false };
    private readonly Stopwatch _auraClock = Stopwatch.StartNew();
    private double _auraThrottleLast;
    private bool _auraRendering;

    private const int ActivityFeedMaxLines = 5;
    private static readonly double[] ActivityLineOpacities = [1.0, 0.62, 0.42, 0.28, 0.18];

    private static readonly (string[] Keys, string Text)[] ActivityPhrases =
    [
        (["Нет интернета"], "Нет интернета"),
        (["Интернет есть", "[ ПОДКЛЮЧЕНО ]"], "Интернет есть"),
        (["Проверяю подключение к интернет", "СЕТЕВАЯ СРЕДА"], "Проверяю интернет"),
        (["АНАЛИЗ ТРАФИКА"], "Ищу блокировки"),
        (["блокировка протоколов"], "Найдена блокировка DPI"),
        (["Доступность серверов Telegram"], "Проверяю Telegram"),
        (["ЗАПУСК ИСПРАВЛЕНИЙ", "БЫСТРЫЙ ЗАПУСК"], "Запускаю обход"),
        (["ИСПРАВЛЕНИЕ ZAPRET"], "Исправляю Zapret"),
        (["Удаляю службу"], "Удаляю службу Zapret"),
        (["Выгружаю драйвер"], "Выгружаю WinDivert"),
        (["Создаю службу заново"], "Создаю службу Zapret"),
        (["Перезапускаю всё"], "Перезапускаю всё"),
        (["Перезапускаю Zapret"], "Перезапускаю Zapret"),
        (["Перезапускаю TgWsProxy"], "Перезапускаю TgWsProxy"),
        (["Выключаю обход"], "Выключаю обход"),
        (["Обход выключен"], "Обход выключен"),
        (["Выключаю Zapret"], "Выключаю Zapret"),
        (["Zapret выключен"], "Zapret выключен"),
        (["Не удалось остановить Zapret", "Zapret не остановился"], "Zapret не остановился"),
        (["Выключаю TgWsProxy"], "Выключаю TgWsProxy"),
        (["TgWsProxy выключен"], "TgWsProxy выключен"),
        (["Не удалось остановить TgWsProxy"], "TgWsProxy не остановился"),
        (["Zapret не запустился", "Не удалось запустить Zapret"], "Zapret не запустился"),
        (["Zapret не запущен", "Запускаю service.bat", "Запускаю Zapret", "Поднимаю Zapret"], "Запускаю Zapret"),
        (["Не удалось запустить TgWsProxy", "Не удалось запустить tg-ws-proxy"], "TgWsProxy не запустился"),
        (["Запускаю TgWsProxy", "Запускаю tg-ws-proxy", "TgWsProxy не запущен"], "Запускаю TgWsProxy"),
        (["Zapret перезапущен", "Zapret запущен", "Zapret снова работает"], "Zapret запущен"),
        (["TgWsProxy запущен"], "TgWsProxy запущен"),
        (["Zapret уже запущен", "Zapret включен", "Zapret работает"], "Zapret работает"),
        (["tg-ws-proxy уже запущен", "TgWsProxy уже работает", "Прокси настроен"], "TgWsProxy работает"),
        (["Нахожу Zapret"], "Файл Zapret не найден"),
        (["Нахожу tg-ws-proxy"], "Файл TgWsProxy не найден"),
        (["Стратегия не выбрана", "Конфиг Zapret не выбран", "Конфиг не выбран"], "Стратегия не выбрана"),
        (["Всё запущено", "Готово!"], "Готово")
    ];

    private const string StrategyChangedPrefix = "Стратегия изменена:";
    private const string UpdateSearchText = "Ищу обновления…";
    private int _activityUpdateChecks;
    private Grid? _activityUpdateRow;
    private readonly List<(string Text, string Kind)> _activityUpdateResults = [];

    private bool _logDrawerOpen;
    private bool _homeActionRunning;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplySystemRoundedCorners();
    }

    private void ApplySystemRoundedCorners()
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        int preference = DwmCornerRound;
        int hr = DwmSetWindowAttribute(hwnd, DwmWindowCornerPreference, ref preference, sizeof(int));
        if (hr != 0) return;

        RootBorder.BorderThickness = new Thickness(0);
        _systemRoundedCorners = true;
        UpdateMainGridClip();
    }

    private void InitHomeScreen()
    {
        DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock))
            .AddValueChanged(SetupProgLbl, (_, _) => MirrorProgressToButton());

        MainPageContainer.SizeChanged += (_, _) => UpdateGlobePlacement();
        FixBtn.SizeChanged += (_, _) => UpdateGlobePlacement();
        Dispatcher.BeginInvoke(UpdateGlobePlacement, System.Windows.Threading.DispatcherPriority.Loaded);

        InitOrbAura();
        ApplyActivityFeedMode();
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Maximized)
                WindowState = WindowState.Normal;
        };
        UpdateStrategyCard();
        UpdateQuickLaunchButton();
        ApplyLightHomeLayers();
        SetHomeVisualState(GlobeStatus.Off);
    }

    private void ApplyLightHomeLayers()
    {
        if (!NetFix.Services.ThemeService.IsLight) return;

        var border = FrozenBrush(LightBorderColor);
        var bar = FrozenBrush(Colors.White);
        AppHeaderBar.Background = bar;
        AppHeaderBar.BorderBrush = border;
        AppBottomBar.Background = bar;
        AppBottomBar.BorderBrush = border;

        IdleRingOuter.Stroke = FrozenBrush(WithAlpha(LightAccentColor, 0.6));
        SpinArc.Stroke = FrozenBrush(LightAccentColor);
        SuccessArc.Stroke = FrozenBrush(LightSuccessColor);
        ErrorRing.Stroke = FrozenBrush(LightDangerColor);
        SetFixButtonIconColor(IdleIconColor);

        FixBtn.ApplyTemplate();
        var face = FixBtn.Template.FindName("bd", FixBtn) as System.Windows.Shapes.Ellipse;
        if (face is not null)
        {
            var faceFill = new RadialGradientBrush
            {
                Center = new System.Windows.Point(0.5, 0.3),
                GradientOrigin = new System.Windows.Point(0.5, 0.3),
                RadiusX = 0.86,
                RadiusY = 0.86
            };
            faceFill.GradientStops.Add(new GradientStop(Colors.White, 0));
            faceFill.GradientStops.Add(new GradientStop(LightFaceEdgeColor, 0.68));
            faceFill.GradientStops.Add(new GradientStop(LightFaceEdgeColor, 1));
            faceFill.Freeze();
            face.Fill = faceFill;
            face.Stroke = FrozenBrush(LightFaceRingColor);
            face.StrokeThickness = 1;
        }
        if (FixBtn.Template.FindName("brightLayer", FixBtn) is System.Windows.Shapes.Ellipse connected)
        {
            var fill = new LinearGradientBrush(Colors.White, Color.FromRgb(0xDC, 0xF1, 0xE3), 90);
            fill.Freeze();
            connected.Fill = fill;
        }

        if (_settings.MaxPerformance) return;

        if (face is not null) face.Effect = CreateLightShadow(36, 10, 0.22);

        var tileShadow = CreateLightShadow(18, 4, 0.13);
        foreach (var button in new[] { StrategyCard, ServicesCard, QuickTelegramBtn, QuickAppBtn, MainLogBlock })
        {
            button.ApplyTemplate();
            if (VisualTreeHelper.GetChildrenCount(button) > 0
                && VisualTreeHelper.GetChild(button, 0) is Grid { Children.Count: > 0 } root
                && root.Children[0] is Border surface)
                surface.Effect = tileShadow;
        }

        if (StrategyCard.Parent is not Grid tiles) return;
        foreach (var tile in tiles.Children.OfType<Border>())
            tile.Effect = tileShadow;
    }

    private static SolidColorBrush FrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static System.Windows.Media.Effects.DropShadowEffect CreateLightShadow(double blur, double depth, double opacity)
    {
        var shadow = new System.Windows.Media.Effects.DropShadowEffect
        {
            Color = LightShadowColor,
            BlurRadius = blur,
            ShadowDepth = depth,
            Direction = 270,
            Opacity = opacity
        };
        shadow.Freeze();
        return shadow;
    }

    private void UpdateGlobePlacement()
    {
        if (GlobeHost.ActualWidth <= 0 || GlobeHost.ActualHeight <= 0 || FixBtn.ActualWidth <= 0) return;

        var offset = GetLayoutOffset(FixBtn, MainPageContainer);
        HomeGlobe.CenterXFraction = (offset.X + FixBtn.ActualWidth / 2) / GlobeHost.ActualWidth;
        HomeGlobe.CenterYFraction = (offset.Y + FixBtn.ActualHeight / 2) / GlobeHost.ActualHeight;
        HomeShape.CenterXFraction = HomeGlobe.CenterXFraction;
        HomeShape.CenterYFraction = HomeGlobe.CenterYFraction;
    }

    private static Vector GetLayoutOffset(Visual element, Visual ancestor)
    {
        var total = new Vector();
        DependencyObject? current = element;
        while (current is Visual visual && !ReferenceEquals(visual, ancestor))
        {
            total += VisualTreeHelper.GetOffset(visual);
            current = VisualTreeHelper.GetParent(visual);
        }
        return total;
    }

    private static (Color Color, double Alpha) AuraStyleFor(GlobeStatus status) => NetFix.Services.ThemeService.IsLight
        ? status switch
        {
            GlobeStatus.Connected => (Color.FromRgb(0x7F, 0xD3, 0x9A), 0.30),
            GlobeStatus.Connecting => (Color.FromRgb(0x8F, 0xB0, 0xF8), 0.28),
            GlobeStatus.Error => (Color.FromRgb(0xF0, 0x8A, 0x80), 0.22),
            _ => (Color.FromRgb(0x9A, 0x9A, 0xA6), 0.10)
        }
        : status switch
        {
            GlobeStatus.Connected => (Color.FromRgb(0x22, 0xc5, 0x5e), 0.28),
            GlobeStatus.Connecting => (Color.FromRgb(0x3b, 0x82, 0xf6), 0.22),
            GlobeStatus.Error => (Color.FromRgb(0xef, 0x44, 0x44), 0.13),
            _ => (Color.FromRgb(0xd4, 0xd4, 0xd8), 0.13)
        };

    private static Color OrbGlowColorFor(GlobeStatus status) => NetFix.Services.ThemeService.IsLight
        ? status switch
        {
            GlobeStatus.Connected => Color.FromRgb(0x7F, 0xD3, 0x9A),
            GlobeStatus.Connecting => Color.FromRgb(0x8F, 0xB0, 0xF8),
            GlobeStatus.Error => Color.FromRgb(0xF0, 0x8A, 0x80),
            _ => Color.FromRgb(0x9A, 0x9A, 0xA6)
        }
        : status switch
        {
            GlobeStatus.Connected => Color.FromRgb(0x22, 0xc5, 0x5e),
            GlobeStatus.Connecting => Color.FromRgb(0x3b, 0x82, 0xf6),
            GlobeStatus.Error => Color.FromRgb(0xef, 0x44, 0x44),
            _ => Color.FromRgb(0xd4, 0xd4, 0xd8)
        };

    private static ImageBrush GetAuraBrush(GlobeStatus status, int layer)
    {
        lock (AuraBrushCacheLock)
        {
            if (AuraBrushCache.TryGetValue((status, layer), out var cached)) return cached;

            bool light = NetFix.Services.ThemeService.IsLight;
            var (color, alpha) = AuraStyleFor(status);
            var brush = layer switch
            {
                0 => BuildSkiaRadialBrush(color, alpha, 17),
                1 => BuildSkiaRadialBrush(color, alpha * 0.6, 29),
                2 => BuildSkiaRadialBrush(OrbGlowColorFor(status), light ? 0.22 : 0.4, 41),
                _ => BuildSkiaRadialBrush(light ? Color.FromRgb(0x7F, 0xD3, 0x9A) : Color.FromRgb(0x22, 0xc5, 0x5e), light ? 0.12 : 0.16, 53)
            };
            AuraBrushCache[(status, layer)] = brush;
            return brush;
        }
    }

    private static ImageBrush BuildSkiaRadialBrush(Color color, double peakAlpha, int seed)
    {
        const int size = AuraBitmapSize;
        var pixels = new byte[size * size * 4];
        var random = new Random(seed);
        double half = size / 2.0;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                double dx = (x + 0.5 - half) / half;
                double dy = (y + 0.5 - half) / half;
                double t = Math.Sqrt(dx * dx + dy * dy);
                if (t >= 1) continue;

                double alpha = peakAlpha * (1 - t);
                double premultiplied = NetFix.Services.ThemeService.IsLight ? alpha : alpha * (1 - t);
                double noise = (random.NextDouble() + random.NextDouble() - 1) * 1.5;

                double a = Math.Clamp(alpha * 255 + noise, 0, 255);
                double k = Math.Clamp(premultiplied * 255 + noise, 0, a) / 255;
                int index = (y * size + x) * 4;
                pixels[index] = (byte)Math.Round(Math.Min(a, color.B * k));
                pixels[index + 1] = (byte)Math.Round(Math.Min(a, color.G * k));
                pixels[index + 2] = (byte)Math.Round(Math.Min(a, color.R * k));
                pixels[index + 3] = (byte)Math.Round(a);
            }
        }

        var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(
            size, size, 96, 96, PixelFormats.Pbgra32, null, pixels, size * 4);
        bitmap.Freeze();
        var brush = new ImageBrush(bitmap) { Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
        brush.Freeze();
        return brush;
    }

    private static Color WithAlpha(Color color, double alpha) =>
        Color.FromArgb((byte)Math.Round(Math.Clamp(alpha, 0, 1) * 255), color.R, color.G, color.B);

    private void InitOrbAura()
    {
        _auraSpot1Prev.RenderTransform = OrbAuraSpot1Transform;
        _auraSpot2Prev.RenderTransform = OrbAuraSpot2Transform;
        OrbAuraCanvas.Children.Insert(0, _auraSpot2Prev);
        OrbAuraCanvas.Children.Insert(0, _auraSpot1Prev);
        ConnectedGlow.Width = OrbGlowSize;
        ConnectedGlow.Height = OrbGlowSize;
        OrbAuraCanvas.IsVisibleChanged += (_, _) => UpdateAuraRendering();
        StateChanged += (_, _) => UpdateHomeBackgroundPause();
        Activated += (_, _) => UpdateHomeBackgroundPause();
        Deactivated += (_, _) => UpdateHomeBackgroundPause();
        IsVisibleChanged += (_, _) => UpdateAuraRendering();
        UpdateAuraFrame();
        UpdateAuraRendering();
    }

    private bool IsWindowIdle => !IsActive || WindowState == WindowState.Minimized;

    private void UpdateAuraRendering()
    {
        bool shouldRun = OrbAuraCanvas.IsVisible && IsVisible && !IsWindowIdle && !_logDrawerOpen
                         && HomeGlobe is not null && HomeGlobe.Status != GlobeStatus.Off;
        if (shouldRun == _auraRendering) return;
        _auraRendering = shouldRun;
        if (shouldRun)
            CompositionTarget.Rendering += OnAuraRendering;
        else
            CompositionTarget.Rendering -= OnAuraRendering;
    }

    private void OnAuraRendering(object? sender, EventArgs e)
    {
        if (_auraClock.Elapsed.TotalMilliseconds - _auraThrottleLast < 30.0) return;
        _auraThrottleLast = _auraClock.Elapsed.TotalMilliseconds;
        UpdateAuraFrame();
    }

    private void UpdateAuraFrame()
    {
        double clock = _auraClock.Elapsed.TotalSeconds;
        double angle1 = clock % 6 / 6 * Math.Tau;
        double angle2 = Math.Tau - clock % 9 / 9 * Math.Tau;
        double pulsePhase = clock % 6 / 3;
        double pulse = 0.65 + 0.2 * (pulsePhase < 1 ? pulsePhase : 2 - pulsePhase);
        double orbitRadius = AuraOrbSize * 0.2;
        double spotRadius = AuraOrbSize * 1.3 * pulse;
        double spot2Radius = spotRadius * 0.75;

        PlaceAuraSpot(OrbAuraSpot1, _auraSpot1Prev, OrbAuraSpot1Transform,
            Math.Cos(angle1) * orbitRadius, Math.Sin(angle1) * orbitRadius, spotRadius);
        PlaceAuraSpot(OrbAuraSpot2, _auraSpot2Prev, OrbAuraSpot2Transform,
            Math.Cos(angle2) * orbitRadius * 0.7, Math.Sin(angle2) * orbitRadius * 0.7, spot2Radius);
    }

    private static void PlaceAuraSpot(System.Windows.Shapes.Ellipse spot, System.Windows.Shapes.Ellipse previous,
        TranslateTransform transform, double x, double y, double radius)
    {
        spot.Width = previous.Width = radius * 2;
        spot.Height = previous.Height = radius * 2;
        transform.X = x - radius;
        transform.Y = y - radius;
    }

    private void SetAuraColor(GlobeStatus status)
    {
        CrossFadeAura(OrbAuraSpot1, _auraSpot1Prev, GetAuraBrush(status, 0));
        CrossFadeAura(OrbAuraSpot2, _auraSpot2Prev, GetAuraBrush(status, 1));
    }

    private static void CrossFadeAura(System.Windows.Shapes.Ellipse current, System.Windows.Shapes.Ellipse previous, Brush next)
    {
        if (ReferenceEquals(current.Fill, next)) return;

        var duration = TimeSpan.FromSeconds(AuraTransitionSeconds);
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };

        previous.Fill = current.Fill;
        previous.BeginAnimation(OpacityProperty, new DoubleAnimation(current.Opacity, 0, duration) { EasingFunction = ease });
        current.Fill = next;
        current.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
    }

    private void SetHomeVisualState(GlobeStatus status)
    {
        HomeGlobe.Status = status;
        UpdateAuraRendering();
        HomeShape.Status = status;
        SetAuraColor(status);

        ConnectedGlow.Fill = GetAuraBrush(status, 2);

        UpdateCornerGlows(status == GlobeStatus.Connected);
        ConnectedGlow.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0.35, 1, TimeSpan.FromSeconds(0.45))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });

        var iconColor = status == GlobeStatus.Connected ? SuccessColor : SecondaryTextColor;
        foreach (var icon in new[] { StrategyIcon })
        {
            var stroke = new SolidColorBrush(((SolidColorBrush)icon.Stroke).Color);
            icon.Stroke = stroke;
            stroke.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(iconColor, TimeSpan.FromSeconds(0.45)));
        }

        if (FixBtn.Template.FindName("brightLayer", FixBtn) is UIElement bright)
        {
            bright.BeginAnimation(OpacityProperty,
                new DoubleAnimation(status == GlobeStatus.Connected ? 1 : 0, TimeSpan.FromSeconds(0.45)));
        }

        if (FixBtn.Template.FindName("BtnLine3", FixBtn) is TextBlock line3)
            line3.Visibility = status == GlobeStatus.Connected ? Visibility.Visible : Visibility.Collapsed;

        if (FixBtn.Template.FindName("BtnLine2", FixBtn) is TextBlock line2)
        {
            line2.Foreground = new SolidColorBrush(status switch
            {
                GlobeStatus.Connecting => NetFix.Services.ThemeService.Rgb(0xa1, 0xa1, 0xaa),
                GlobeStatus.Connected => NetFix.Services.ThemeService.Rgb(0xd4, 0xd4, 0xd8),
                GlobeStatus.Error => NetFix.Services.ThemeService.Rgb(0xc9, 0xa9, 0xa9),
                _ => NetFix.Services.ThemeService.Rgb(0x8a, 0x8a, 0x90)
            });
        }
    }

    private void SetButtonLine2Mono(bool mono)
    {
        if (FixBtn.Template.FindName("BtnLine2", FixBtn) is not TextBlock line2) return;
        line2.FontFamily = (FontFamily)FindResource(mono ? "FontMono" : "FontText");
        line2.FontSize = mono ? 15 : 13;
    }

    private void SetButtonLine2Text(string text)
    {
        if (FixBtn.Template.FindName("BtnLine2", FixBtn) is TextBlock line2)
            line2.Text = text;
    }

    private void MirrorProgressToButton()
    {
        if (_isConnected) return;
        if (!_checkInProgress && !_autoFixRunning && !_isInstalling) return;

        var text = SetupProgLbl.Text?.Trim();
        if (string.IsNullOrEmpty(text)) return;
        SetButtonLine2Text(text);
    }

    private static string FormatConnectedTime(TimeSpan elapsed) =>
        $"{(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";

    private const string LatencyProbeUrl = "http://cp.cloudflare.com/generate_204";
    private const int LatencySamples = 3;

    private static readonly System.Net.Http.HttpClient LatencyClient = new(new System.Net.Http.SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        ConnectTimeout = TimeSpan.FromSeconds(3)
    })
    {
        Timeout = TimeSpan.FromSeconds(4)
    };

    private static async Task<long?> MeasureHttpLatencyAsync()
    {
        try
        {
            using (var warmup = await LatencyClient.GetAsync(LatencyProbeUrl, System.Net.Http.HttpCompletionOption.ResponseHeadersRead))
            {
                if (!warmup.IsSuccessStatusCode) return null;
            }

            var samples = new List<long>(LatencySamples);
            for (int i = 0; i < LatencySamples; i++)
            {
                var stopwatch = Stopwatch.StartNew();
                using var response = await LatencyClient.GetAsync(LatencyProbeUrl, System.Net.Http.HttpCompletionOption.ResponseHeadersRead);
                stopwatch.Stop();
                if (response.IsSuccessStatusCode)
                    samples.Add(stopwatch.ElapsedMilliseconds);
            }

            if (samples.Count == 0) return null;
            samples.Sort();
            return Math.Max(1, samples[samples.Count / 2]);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"HTTP latency: {ex.Message}");
            return null;
        }
    }

    private void UpdateStrategyCard()
    {
        var cache = ZapretConfigService.LoadCache();
        string? fullName = cache is not null && !string.IsNullOrEmpty(cache.CurrentConfig)
            ? cache.GetDisplayName(cache.CurrentConfig)
            : null;
        StrategyNameLbl.Text = fullName is null ? "не выбрана" : ShortStrategyName(fullName);
        StrategyCard.ToolTip = fullName;
    }

    private static readonly System.Text.RegularExpressions.Regex GeneralStrategyRegex =
        new(@"^general\s*\((?<inner>.+)\)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    private static string ShortStrategyName(string name)
    {
        var trimmed = name.Trim();
        if (trimmed.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[..^4].TrimEnd();

        var match = GeneralStrategyRegex.Match(trimmed);
        return match.Success ? match.Groups["inner"].Value.Trim() : trimmed;
    }

    private void StrategyCard_Click(object sender, RoutedEventArgs e) => SelectConfigBtn_Click(sender, e);

    private bool _servicesZapretRunning;
    private bool _servicesTgWsRunning;

    private bool _servicesUpdateAvailable;
    private bool _servicesError;

    private static readonly Brush ServicesErrorBrush = CreateFrozenBrush(0xef, 0x44, 0x44);

    private void TrackServiceError(string msg, string kind)
    {
        if (kind != "error") return;
        if (!msg.Contains("Zapret", StringComparison.OrdinalIgnoreCase)
            && !msg.Contains("TgWsProxy", StringComparison.OrdinalIgnoreCase)
            && !msg.Contains("Не запустилось", StringComparison.OrdinalIgnoreCase)) return;

        _servicesError = true;
        UpdateServicesCard();
    }

    private void UpdateServicesCard()
    {
        (string value, string note) = (_servicesError, _servicesUpdateAvailable, _servicesZapretRunning, _servicesTgWsRunning) switch
        {
            (true, _, _, _) => ("Ошибка", "подробнее в логе"),
            (_, true, _, _) => ("Обновление", "есть новые версии"),
            (_, _, true, true) => ("Работают", "Zapret и TgWsProxy"),
            (_, _, true, false) => ("Работает", "только Zapret"),
            (_, _, false, true) => ("Работает", "только TgWsProxy"),
            _ => ("Выключены", "Zapret и TgWsProxy")
        };

        ServicesCardValue.Text = value;
        ServicesCardValue.Foreground = _servicesError ? ServicesErrorBrush : (Brush)FindResource("BrushTextPrimary");
        ServicesCardNote.Text = note;
    }

    private void ActionChangeStrategy_Click(object sender, RoutedEventArgs e) => SelectConfigBtn_Click(sender, e);

    private void UpdateQuickLaunchButton()
    {
        var title = string.IsNullOrWhiteSpace(_settings.QuickLaunchTitle) ? "YouTube" : _settings.QuickLaunchTitle.Trim();
        QuickAppLbl.Text = title;
        QuickAppBtn.ToolTip = $"Открыть {title}";

        var target = _settings.QuickLaunchTarget ?? "";
        bool isYouTube = target.Contains("youtube", StringComparison.OrdinalIgnoreCase)
                         || target.Contains("youtu.be", StringComparison.OrdinalIgnoreCase);
        QuickAppIcon.Data = (Geometry)FindResource(isYouTube ? "IconYouTube" : "IconOpenExternal");
    }

    private void QuickLaunchBox_LostFocus(object sender, RoutedEventArgs e) => SaveQuickLaunchSettings();

    private void BrowseQuickLaunch_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Программа для второй кнопки",
            Filter = "Программы (*.exe)|*.exe|Все файлы (*.*)|*.*"
        };
        if (dialog.ShowDialog(this) != true) return;

        QuickLaunchTargetBox.Text = dialog.FileName;
        if (string.IsNullOrWhiteSpace(QuickLaunchTitleBox.Text) || QuickLaunchTitleBox.Text.Trim() == "YouTube")
            QuickLaunchTitleBox.Text = Path.GetFileNameWithoutExtension(dialog.FileName);
        SaveQuickLaunchSettings();
    }

    private void SaveQuickLaunchSettings()
    {
        if (!_settingsLoaded) return;

        var title = QuickLaunchTitleBox.Text.Trim();
        var target = QuickLaunchTargetBox.Text.Trim().Trim('"');
        if (target.Length > 0 && !File.Exists(target) && !target.Contains("://", StringComparison.Ordinal))
            target = "https://" + target;

        if (title == _settings.QuickLaunchTitle && target == _settings.QuickLaunchTarget) return;

        _settings.QuickLaunchTitle = title;
        _settings.QuickLaunchTarget = target;
        QuickLaunchTargetBox.Text = target;
        SettingsService.Save(_settings);
        UpdateQuickLaunchButton();
    }

    private void QuickTelegramBtn_Click(object sender, RoutedEventArgs e)
    {
        var desktopExe = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Telegram Desktop", "Telegram.exe");

        if (LaunchAsUser(File.Exists(desktopExe) ? desktopExe : "tg://"))
            return;

        AppendLog("Не удалось открыть Telegram. Проверьте, что Telegram Desktop установлен.", "warn");
    }

    private void QuickAppBtn_Click(object sender, RoutedEventArgs e)
    {
        var target = _settings.QuickLaunchTarget?.Trim();
        if (string.IsNullOrEmpty(target))
        {
            AppendLog("Не задано, что открывать второй кнопкой.", "warn");
            return;
        }

        if (!LaunchAsUser(target))
            AppendLog($"Не удалось открыть: {target}", "warn");
    }

    private bool LaunchAsUser(string target)
    {
        try
        {
            NetFix.Services.UserLauncher.Open(target);
            return true;
        }
        catch (Exception ex)
        {
            AppendLog($"Ошибка запуска: {ex.Message}", "error");
            return false;
        }
    }

    private bool _repairAttention;

    private void SetRepairAttention(bool needed)
    {
        if (_repairAttention == needed) return;
        _repairAttention = needed;
        RepairHintText.Text = needed ? "Zapret не запустился" : "Не запускается Zapret?";
        RepairHintText.Foreground = needed
            ? new SolidColorBrush(NetFix.Services.ThemeService.Rgb(0xEF, 0x44, 0x44))
            : (System.Windows.Media.Brush)FindResource("BrushTextSecondary");
        FixServiceBtn.Style = (Style)FindResource(needed ? "PillButton" : "TextLinkButton");
        FixServiceBtn.Margin = new Thickness(needed ? 12 : 2, 0, 0, 0);
        PlayEnterAnimation(FixServiceBtn, 6, 0.24);
    }

    private bool IsHomeBusy => _checkInProgress || _autoFixRunning || _isInstalling || _homeActionRunning;

    private static string? ToActivityPhrase(string msg, string kind)
    {
        int strategyIndex = msg.IndexOf(StrategyChangedPrefix, StringComparison.OrdinalIgnoreCase);
        if (strategyIndex >= 0)
            return "Стратегия: " + msg[(strategyIndex + StrategyChangedPrefix.Length)..].Trim();

        if (msg.StartsWith("Не запустилось:", StringComparison.OrdinalIgnoreCase))
            return msg;

        foreach (var (keys, text) in ActivityPhrases)
        {
            foreach (var key in keys)
            {
                if (msg.Contains(key, StringComparison.OrdinalIgnoreCase))
                    return text;
            }
        }
        return kind == "error" ? "Ошибка, подробнее в логе" : null;
    }

    public void ReportAction(string message, string kind) => AppendLog(message, kind);

    private void ReportTgWsProxyLaunchActivity()
    {
        bool running = DiagnosticsEngine.CheckAppStatus().TgWsProxyRunning;
        AppendLog(running ? "TgWsProxy работает" : "TgWsProxy не запустился",
            running ? "ok" : "error", activityOnly: true);
    }

    private void ReportFastComponentActivity(string component, bool running)
    {
        string text = running ? $"{component} уже работает" : $"Файл {component} не найден";
        AppendLog(text, running ? "ok" : "warn", activityText: text);
    }

    private void ReportComponentUpdateActivity(bool needsUpdate, string reason)
    {
        var (text, kind) = reason switch
        {
            "Все компоненты актуальны" => ("Обновления компонентов не найдены", "info"),
            "Компоненты не установлены" => (reason, "warn"),
            _ => (reason, needsUpdate ? "update" : "warn")
        };
        AppendLog(text, kind, activityOnly: true, updateSearch: false);
    }

    private static (string Text, string Kind) DescribeComponentUpdateActivity(
        bool zapretNeedsUpdate, string zapretCurrent, string zapretLatest,
        bool tgWsProxyNeedsUpdate, string tgWsProxyCurrent, string tgWsProxyLatest)
    {
        List<string> updates = [];
        if (zapretNeedsUpdate) updates.Add($"Zapret {TrimVersionPrefix(zapretLatest)}");
        if (tgWsProxyNeedsUpdate) updates.Add($"TgWsProxy {TrimVersionPrefix(tgWsProxyLatest)}");
        if (updates.Count > 0) return ($"Найдено обновление: {string.Join(", ", updates)}", "update");
        if (zapretCurrent.Length == 0 && tgWsProxyCurrent.Length == 0) return ("Компоненты не установлены", "warn");
        if ((zapretCurrent.Length > 0 && zapretLatest.Length == 0) ||
            (tgWsProxyCurrent.Length > 0 && tgWsProxyLatest.Length == 0))
            return ("Не удалось проверить все обновления", "warn");
        return ("Всё обновлено", "ok");
    }

    private void ApplyActivityFeedMode()
    {
        ActivityFeed.Visibility = _settings.ShowActivityFeed ? Visibility.Visible : Visibility.Collapsed;
        ActivityFeed.Opacity = 1;
        if (!_settings.ShowActivityFeed)
        {
            while (ActivityFeed.Children.Count > 0)
                RemoveActivityRow(0);
        }
        else if (_activityUpdateChecks > 0 && _activityUpdateRow is null)
        {
            _activityUpdateRow = PushActivity(UpdateSearchText, "info", UpdateSearchText);
        }
    }

    private void UpdateActivitySearch(string message, string kind, bool started)
    {
        if (started)
        {
            if (_activityUpdateChecks++ == 0)
                _activityUpdateRow = PushActivity(UpdateSearchText, "info", UpdateSearchText);
            return;
        }

        if (_activityUpdateChecks == 0) return;
        _activityUpdateResults.Add((message, kind));
        if (--_activityUpdateChecks > 0) return;

        var result = _activityUpdateResults.LastOrDefault(entry => entry.Kind == "update" && entry.Text.StartsWith("Найдено", StringComparison.Ordinal));
        if (result.Text is null)
            result = _activityUpdateResults.FirstOrDefault(entry => entry.Kind == "update");
        if (result.Text is null)
            result = _activityUpdateResults.FirstOrDefault(entry => entry.Kind is "warn" or "error");
        if (result.Text is null)
            result = _activityUpdateResults.FirstOrDefault(entry => entry.Kind == "info");
        if (result.Text is null)
            result = _activityUpdateResults.Count == 1 ? _activityUpdateResults[0] : ("Всё обновлено", "ok");
        _activityUpdateResults.Clear();

        var row = _activityUpdateRow;
        _activityUpdateRow = null;
        if (!_settings.ShowActivityFeed) return;
        if (row is null)
        {
            PushActivity(result.Text, result.Kind, result.Text);
            return;
        }

        SetActivityRow(row, result.Text, result.Kind);
        int index = ActivityFeed.Children.IndexOf(row);
        bool matchesBefore = HasMatchingActivityText(index - 1, result.Text);
        bool matchesAfter = HasMatchingActivityText(index + 1, result.Text);
        if (matchesBefore || matchesAfter)
        {
            if (matchesBefore && matchesAfter)
                RemoveActivityRow(index - 1);
            else
                SetActivityRow((Grid)ActivityFeed.Children[matchesAfter ? index + 1 : index - 1], result.Text, result.Kind);
            index = ActivityFeed.Children.IndexOf(row);
            RemoveActivityRow(index);
            AnimateActivityRows(null);
        }
    }

    private bool HasMatchingActivityText(int index, string text) =>
        index >= 0 && index < ActivityFeed.Children.Count &&
        ActivityFeed.Children[index] is Grid row && SameActivityText(row, text);

    private static bool SameActivityText(Grid row, string text) =>
        string.Equals(((VectorText)row.Children[1]).Text, text, StringComparison.OrdinalIgnoreCase);

    private static void SetActivityRow(Grid row, string text, string kind)
    {
        ((VectorText)row.Children[1]).Text = text;
        var brush = new SolidColorBrush(kind switch
        {
            "error" => DangerColor,
            "warn" => WarningColor,
            "update" => NetFix.Services.ThemeService.Rgb(0xfb, 0x92, 0x3c),
            "ok" or "final" => SuccessColor,
            _ => NetFix.Services.ThemeService.Rgb(0x71, 0x71, 0x7a)
        });
        brush.Freeze();
        ((System.Windows.Shapes.Ellipse)row.Children[0]).Fill = brush;
    }

    private Grid? PushActivity(string msg, string kind, string? activityText = null)
    {
        if (!_settings.ShowActivityFeed || kind is "spacer" or "frame") return null;
        string? text = activityText ?? ToActivityPhrase(msg, kind);
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = text.Trim().ReplaceLineEndings(" ");
        int count = ActivityFeed.Children.Count;
        if (HasMatchingActivityText(count - 1, text))
        {
            var previous = (Grid)ActivityFeed.Children[count - 1];
            SetActivityRow(previous, text, kind);
            return previous;
        }

        var row = new Grid
        {
            Margin = new Thickness(0, 3, 0, 3),
            ClipToBounds = true,
            RenderTransform = new TranslateTransform()
        };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 6,
            Height = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        });
        var label = new VectorText
        {
            FontFamily = (FontFamily)FindResource("FontText"),
            FontWeight = FontWeights.Medium,
            FontSize = 13,
            Foreground = (Brush)FindResource("BrushTextPrimary"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            OpticalCenter = true,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(label, 1);
        row.Children.Add(label);
        SetActivityRow(row, text, kind);

        ActivityFeed.Children.Add(row);
        while (ActivityFeed.Children.Count > ActivityFeedMaxLines)
            RemoveActivityRow(0);

        AnimateActivityRows(row);
        return row;
    }

    private void RemoveActivityRow(int index)
    {
        var row = (Grid)ActivityFeed.Children[index];
        row.BeginAnimation(OpacityProperty, null);
        ((TranslateTransform)row.RenderTransform).BeginAnimation(TranslateTransform.YProperty, null);
        if (ReferenceEquals(row, _activityUpdateRow))
            _activityUpdateRow = null;
        ActivityFeed.Children.RemoveAt(index);
    }

    private void AnimateActivityRows(Grid? newRow)
    {
        var duration = TimeSpan.FromSeconds(0.25);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var fadeEase = new CubicEase { EasingMode = EasingMode.EaseIn };
        int count = ActivityFeed.Children.Count;
        for (int i = 0; i < count; i++)
        {
            var element = (UIElement)ActivityFeed.Children[i];
            double target = ActivityLineOpacities[Math.Min(count - 1 - i, ActivityLineOpacities.Length - 1)];
            double from = ReferenceEquals(element, newRow) ? 0 : element.Opacity;
            element.BeginAnimation(OpacityProperty, null);
            element.Opacity = target;
            if (from != target)
                element.BeginAnimation(OpacityProperty, new DoubleAnimation(from, target,
                    from > target ? TimeSpan.FromMilliseconds(150) : duration)
                { EasingFunction = from > target ? fadeEase : ease, FillBehavior = FillBehavior.Stop });
        }
        if (newRow?.RenderTransform is TranslateTransform offset)
            offset.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(6, 0, duration)
            { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
    }

    private void UpdateLogBar(string msg, string kind, string? activityText = null)
    {
        PushActivity(msg, kind, activityText);
        LastLogLbl.Text = $"{DateTime.Now:HH:mm:ss}  {msg}";
        var color = kind switch
        {
            "error" => DangerColor,
            "warn" => WarningColor,
            "ok" or "final" => SuccessColor,
            _ => SecondaryTextColor
        };
        LastLogLbl.Foreground = new SolidColorBrush(color);
        LogBarActionLbl.Text = kind == "error" ? "Подробнее" : "Развернуть";
    }

    private void LogBar_Click(object sender, RoutedEventArgs e) => SetLogDrawerOpen(true);

    private void LogDrawerClose_Click(object sender, RoutedEventArgs e) => SetLogDrawerOpen(false);

    private void LogDrawerBackdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => SetLogDrawerOpen(false);

    private bool _logDrawerOpening;
    private bool _logDrawerCloseQueued;

    private void SetLogDrawerOpen(bool open)
    {
        if (!open && _logDrawerOpening)
        {
            _logDrawerCloseQueued = true;
            return;
        }
        if (open)
            _logDrawerCloseQueued = false;
        if (_logDrawerOpen == open) return;
        _logDrawerOpen = open;

        if (open)
        {
            LogDrawer.Visibility = Visibility.Visible;
            LogDrawerBackdrop.Visibility = Visibility.Visible;
            HeaderDimLayer.Visibility = Visibility.Visible;
            FitLogBoxToDrawer();
            LogBoxClipGeom.BeginAnimation(RectangleGeometry.RectProperty, null);
            LogBoxClipGeom.Rect = new Rect(0, 0, 1200, LogBoxWrapper.Height);
            LogBox.ScrollToEnd();
            UpdateHomeBackgroundPause();
        }

        LogDrawer.CacheMode ??= new BitmapCache { RenderAtScale = 1, SnapsToDevicePixels = true };

        Dispatcher.BeginInvoke(() => AnimateLogDrawer(open), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void AnimateLogDrawer(bool open)
    {
        if (_logDrawerOpen != open) return;

        double target = open ? 0 : LogDrawerHeight;
        double remaining = Math.Clamp(Math.Abs(target - LogDrawerTransform.Y) / LogDrawerHeight, 0, 1);
        var duration = PanelSlideDuration(open, remaining);
        var spline = open ? PanelOpenSpline : PanelCloseSpline;

        var slide = new DoubleAnimationUsingKeyFrames();
        slide.KeyFrames.Add(new SplineDoubleKeyFrame(target, KeyTime.FromTimeSpan(duration), spline));
        _logDrawerOpening = open;
        slide.Completed += (_, _) =>
        {
            LogDrawer.CacheMode = null;
            if (_logDrawerOpen)
            {
                _logDrawerOpening = false;
                if (_logDrawerCloseQueued)
                {
                    _logDrawerCloseQueued = false;
                    SetLogDrawerOpen(false);
                }
                return;
            }
            LogDrawer.Visibility = Visibility.Collapsed;
            LogDrawerBackdrop.Visibility = Visibility.Collapsed;
            HeaderDimLayer.Visibility = Visibility.Collapsed;
            UpdateHomeBackgroundPause();
        };
        StartSlideProbe(open ? "Лог: открытие" : "Лог: закрытие", () => LogDrawerTransform.Y, duration);
        LogDrawerTransform.BeginAnimation(TranslateTransform.YProperty, slide);

        var dim = CreatePanelDim(open);
        LogDrawerBackdrop.BeginAnimation(OpacityProperty, dim);
        HeaderDimLayer.BeginAnimation(OpacityProperty, dim);
    }

    private void StartSlideProbe(string label, Func<double> position, TimeSpan duration)
    {
        var frameTimes = new List<double>();
        var positions = new List<double> { position() };
        var clock = Stopwatch.StartNew();
        TimeSpan lastRenderingTime = TimeSpan.Zero;

        void OnProbeFrame(object? sender, EventArgs e)
        {
            if (e is RenderingEventArgs args)
            {
                if (args.RenderingTime == lastRenderingTime) return;
                lastRenderingTime = args.RenderingTime;
            }
            frameTimes.Add(clock.Elapsed.TotalMilliseconds);
            positions.Add(position());
            if (clock.Elapsed < duration) return;

            CompositionTarget.Rendering -= OnProbeFrame;
            double maxGap = 0;
            for (int i = 1; i < frameTimes.Count; i++)
                maxGap = Math.Max(maxGap, frameTimes[i] - frameTimes[i - 1]);
            double maxStep = 0;
            for (int i = 1; i < positions.Count; i++)
                maxStep = Math.Max(maxStep, Math.Abs(positions[i] - positions[i - 1]));
            double fps = frameTimes.Count / Math.Max(0.001, clock.Elapsed.TotalSeconds);
            string head = string.Join(" → ", positions.Take(6).Select(p => p.ToString("0")));
            UiLog($"{label}: {frameTimes.Count} кадров за {clock.Elapsed.TotalMilliseconds:0} мс, {fps:0} к/с, макс. пауза {maxGap:0} мс, макс. шаг {maxStep:0} px, путь {head} … {positions[^1]:0}");
        }

        CompositionTarget.Rendering += OnProbeFrame;
    }

    private void FitLogBoxToDrawer()
    {
        LogDrawer.UpdateLayout();
        double available = LogDrawerGrid.RowDefinitions[2].ActualHeight;
        if (available < 100) return;
        LogBoxWrapper.Height = available;
        LogBox.Height = available;
    }

    private bool TryCloseLogDrawerByEscape(Key key)
    {
        if (key != Key.Escape || !_logDrawerOpen) return false;
        SetLogDrawerOpen(false);
        return true;
    }

    private const double MenuHintChance = 0.3;

    private void FixBtn_UserClick(object sender, RoutedEventArgs e)
    {
        FixBtn_Click(sender, e);
        OfferBigButtonMenuHint();
    }

    private void OfferBigButtonMenuHint()
    {
        if (_settings.BigButtonMenuHintShown || _activeDialogOverlay is not null) return;
        if (Random.Shared.NextDouble() >= MenuHintChance) return;

        _settings.BigButtonMenuHintShown = true;
        SettingsService.Save(_settings);
        ShowDialogCard(
            "У большой кнопки есть меню",
            "Нажмите на неё правой кнопкой мыши. Там можно выключить или перезапустить всё, отдельно включить или выключить Zapret и TgWsProxy и сменить стратегию.",
            "LucideMouse",
            DialogTone.Normal,
            "Понятно",
            null,
            secondaryText: null);
    }

    private void FixBtn_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is FrameworkElement anchor && NetFix.Controls.MenuToggle.ClosedByThisPress(anchor))
        {
            e.Handled = true;
            return;
        }
        NetFix.Controls.MenuToggle.Watch(FixActionMenu);

        var tgProcesses = System.Diagnostics.Process.GetProcessesByName("TgWsProxy");
        var st = new NetFix.Models.AppStatus { ZapretRunning = ZapretServiceController.IsWinwsRunning(), TgWsProxyRunning = tgProcesses.Length > 0 };
        foreach (var process in tgProcesses) process.Dispose();
        bool busy = _checkInProgress || _autoFixRunning || _isInstalling || _homeActionRunning || IsZapretSwitching || IsTgWsSwitching;
        bool anyRunning = st.ZapretRunning || st.TgWsProxyRunning;
        bool zapretConfigured = !string.IsNullOrEmpty(_settings.ZapretPath) && File.Exists(_settings.ZapretPath);
        bool tgConfigured = !string.IsNullOrEmpty(_settings.TgWsProxyPath) && File.Exists(_settings.TgWsProxyPath);

        ActionStopAll.IsEnabled = !busy && anyRunning;
        ActionRestartAll.IsEnabled = !busy;
        ActionToggleZapret.IsEnabled = !busy && (st.ZapretRunning || zapretConfigured);
        ActionToggleZapretLbl.Text = st.ZapretRunning ? "Выключить Zapret" : "Включить Zapret";
        ActionRestartZapret.Visibility = st.ZapretRunning ? Visibility.Visible : Visibility.Collapsed;
        ActionToggleTgWs.IsEnabled = !busy && (st.TgWsProxyRunning || tgConfigured);
        ActionToggleTgWsLbl.Text = st.TgWsProxyRunning ? "Выключить TgWsProxy" : "Включить TgWsProxy";
        ActionRestartTgWs.Visibility = st.TgWsProxyRunning ? Visibility.Visible : Visibility.Collapsed;
        ActionChangeStrategy.IsEnabled = !busy && zapretConfigured;
    }

    private async Task TurnOffAllAsync()
    {
        var scheme = _settings.PostStopActions.ToList();
        if (scheme.Count > 0)
        {
            await TurnOffBySchemeAsync(scheme);
            return;
        }

        AppendLog("Выключаю обход…", "info");
        await StopEverythingAsync();
        SetFixBtnDisconnected();
        UpdateActiveApps();
        var status = DiagnosticsEngine.CheckAppStatus();
        if (DescribeRunning(status.ZapretRunning, status.TgWsProxyRunning) is { } running)
        {
            AppendLog($"Ещё работает: {running}. Проверьте раздел «Сервисы».", "warn", activityText: $"Ещё работает: {running}");
            NetFix.Services.SoundService.PlayFinal(success: false);
        }
        else
        {
            NetFix.Services.SoundService.PlayPowerOff();
            AppendLog("Обход выключен. Нажмите кнопку, чтобы включить снова.", "ok");
        }
    }

    private async Task StopEverythingAsync()
    {
        var st = DiagnosticsEngine.CheckAppStatus();
        if (st.ZapretRunning)
        {
            AppendLog("Выключаю Zapret…", activityOnly: true);
            await ZapretServiceController.StopAsync();
        }
        if (st.TgWsProxyRunning)
        {
            AppendLog("Выключаю TgWsProxy…", activityOnly: true);
            await KillTgWsProxyProcessesAsync();
        }
    }

    private static async Task KillTgWsProxyProcessesAsync()
    {
        var processes = Process.GetProcessesByName("TgWsProxy");
        foreach (var p in processes)
        {
            try { p.Kill(entireProcessTree: true); }
            catch (Exception ex) { Debug.WriteLine($"TgWsProxy kill: {ex.Message}"); }
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        foreach (var p in processes)
        {
            try { await p.WaitForExitAsync(timeout.Token); }
            catch (Exception ex) { Debug.WriteLine($"TgWsProxy wait: {ex.Message}"); }
            finally { p.Dispose(); }
        }
    }

    private async Task RunHomeActionAsync(Func<Task> action)
    {
        if (_homeActionRunning || RefuseWhileServiceSwitching()) return;
        _homeActionRunning = true;
        FixBtn.IsEnabled = false;
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            AppendLog($"Ошибка: {ex.Message}", "error");
        }
        finally
        {
            _homeActionRunning = false;
            FixBtn.IsEnabled = true;
            DiscardPendingStatusRequests();
            UpdateActiveApps();
            SyncButtonWithRunningServices();
        }
    }

    private void DiscardPendingStatusRequests() =>
        _lastAppliedStatusRequest = Interlocked.Increment(ref _statusRequestCounter);

    private void SyncButtonWithRunningServices()
    {
        bool allRunning = AllEnabledServicesRunning(DiagnosticsEngine.CheckAppStatus());
        if (!allRunning && _isConnected)
            SetFixBtnDisconnected();
        else if (allRunning && !_isConnected && !IsBypassBusy)
            SetConnectedFromStatus();
    }

    private bool AllEnabledServicesRunning(NetFix.Models.AppStatus st) =>
        (_settings.EnableZapret || _settings.EnableTgWsProxy)
        && (!_settings.EnableZapret || st.ZapretRunning)
        && (!_settings.EnableTgWsProxy || st.TgWsProxyRunning);

    internal bool IsBypassBusy => _checkInProgress || _autoFixRunning || _isInstalling || _homeActionRunning || _backupOperationRunning;

    internal void StopAllFromTray() => ActionStopAll_Click(this, new RoutedEventArgs());

    internal void RestartAllFromTray() => ActionRestartAll_Click(this, new RoutedEventArgs());

    private async void ActionStopAll_Click(object sender, RoutedEventArgs e) =>
        await RunHomeActionAsync(TurnOffAllAsync);

    private async void ActionRestartAll_Click(object sender, RoutedEventArgs e)
    {
        bool stopped = false;
        await RunHomeActionAsync(async () =>
        {
            AppendLog("Перезапускаю всё…", "info");
            await StopEverythingAsync();
            var status = DiagnosticsEngine.CheckAppStatus();
            if (DescribeRunning(status.ZapretRunning, status.TgWsProxyRunning) is { } running)
            {
                AppendLog($"Перезапуск отменён: не удалось остановить {running}.", "warn", activityText: $"Ещё работает: {running}");
                NetFix.Services.SoundService.PlayFinal(success: false);
                return;
            }
            SetFixBtnDisconnected();
            stopped = true;
        });
        if (stopped)
            FixBtn_Click(FixBtn, new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    }

    private async void ActionToggleZapret_Click(object sender, RoutedEventArgs e)
    {
        if (DiagnosticsEngine.CheckAppStatus().ZapretRunning)
        {
            await RunHomeActionAsync(async () =>
            {
                AppendLog("Выключаю Zapret…", "info");
                bool ok = await ZapretServiceController.StopAsync();
                if (ok) NetFix.Services.SoundService.PlayPowerOff();
                AppendLog(ok ? "Zapret выключен" : $"Zapret не остановился: {ZapretServiceController.LastError}", ok ? "ok" : "error");
            });
            return;
        }

        await RunHomeActionAsync(() => StartZapretWithCurrentConfigAsync("Запускаю Zapret"));
    }

    private async void ActionRestartZapret_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        FixActionMenu.IsOpen = false;
        await RunHomeActionAsync(() => StartZapretWithCurrentConfigAsync("Перезапускаю Zapret"));
    }

    private async Task StartZapretWithCurrentConfigAsync(string action)
    {
        var cache = ZapretConfigService.LoadCache();
        if (cache is null || string.IsNullOrEmpty(cache.CurrentConfig))
        {
            AppendLog("Стратегия не выбрана, выберите её в карточке «Стратегия».", "warn");
            return;
        }

        AppendLog($"{action} ({cache.GetDisplayName(cache.CurrentConfig)})…", "info");
        bool ok = await ZapretConfigService.ApplyConfigAsync(_settings.ZapretPath, cache.CurrentConfig);
        AppendLog(ok ? "Zapret запущен" : $"Zapret не запустился: {ZapretConfigService.LastApplyError}", ok ? "ok" : "error");
        if (!ok) SetRepairAttention(true);
    }

    private async void ActionToggleTgWs_Click(object sender, RoutedEventArgs e)
    {
        if (DiagnosticsEngine.CheckAppStatus().TgWsProxyRunning)
        {
            await RunHomeActionAsync(async () =>
            {
                AppendLog("Выключаю TgWsProxy…", "info");
                await KillTgWsProxyProcessesAsync();
                if (DiagnosticsEngine.CheckAppStatus().TgWsProxyRunning)
                {
                    NetFix.Services.SoundService.PlayFinal(success: false);
                    AppendLog("Не удалось остановить TgWsProxy", "warn");
                    return;
                }
                NetFix.Services.SoundService.PlayPowerOff();
                AppendLog("TgWsProxy выключен", "ok");
            });
            return;
        }

        await RunHomeActionAsync(async () =>
        {
            AppendLog("Запускаю TgWsProxy…", "info");
            StartTgWsProxyWithActivation();
            await Task.Delay(1500);
        });
    }

    private async void ActionRestartTgWs_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        FixActionMenu.IsOpen = false;
        await RunHomeActionAsync(async () =>
        {
            AppendLog("Перезапускаю TgWsProxy…", "info");
            await KillTgWsProxyProcessesAsync();
            await Task.Delay(800);
            StartTgWsProxyWithActivation();
            await Task.Delay(1500);
        });
    }
}
