using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using NetFix.Models;
using NetFix.Services;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using Cursors = System.Windows.Input.Cursors;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Image = System.Windows.Controls.Image;
using Orientation = System.Windows.Controls.Orientation;
using Path = System.Windows.Shapes.Path;
using Brushes = System.Windows.Media.Brushes;
using Panel = System.Windows.Controls.Panel;
using Point = System.Windows.Point;
using Rectangle = System.Windows.Shapes.Rectangle;
using RadioButton = System.Windows.Controls.RadioButton;

namespace NetFix;

public partial class MainWindow
{
    private enum OnboardStageState { Waiting, Active, Done, Warning, Failed }

    private const int OnboardScreenWelcome = 0;
    private const int OnboardScreenPurpose = 1;
    private const int OnboardScreenSafety = 2;
    private const int OnboardScreenMethod = 3;
    private const int OnboardScreenTheme = 19;
    private const int OnboardScreenManualStart = 17;
    private const int OnboardScreenVersion = 18;
    private const int OnboardScreenInstall = 16;
    private const int OnboardScreenDone = 15;

    private const string DarkThemeHint = "Спокойный тёмный вид.";
    private const string LightThemeHint = "Светлый вид для яркого освещения.";

    private static readonly Color OnboardWhite = NetFix.Services.ThemeService.Rgb(0xF4, 0xF4, 0xF5);
    private static readonly Color OnboardGray = NetFix.Services.ThemeService.Rgb(0xA1, 0xA1, 0xAA);
    private static readonly Color OnboardGreen = NetFix.Services.ThemeService.Rgb(0x22, 0xC5, 0x5E);
    private static readonly Color OnboardRed = NetFix.Services.ThemeService.Rgb(0xEF, 0x44, 0x44);
    private static readonly Color OnboardYellow = NetFix.Services.ThemeService.Rgb(0xEA, 0xB3, 0x08);
    private static readonly Color OnboardDotIdle = NetFix.Services.ThemeService.Argb(0x2E, 0xFF, 0xFF, 0xFF);

    private Grid? _onboardRootGrid;
    private ContentControl? _onboardContentHost;
    private Image? _onboardGlow;
    private TranslateTransform? _onboardGlowShift;
    private ScaleTransform? _onboardGlowScale;
    private Grid? _onboardDots;
    private StackPanel? _onboardFooterButtons;
    private BitmapSource? _onboardRedGlow;
    private Color? _onboardGlowTint;
    private bool _onboardTransitioning;
    private int _onboardPendingScreen = -1;
    private int _onboardCurrentScreen = -1;
    private int _onboardRunId;
    private long _onboardLastParallaxTick;
    private bool _onboardFinishing;
    private string? _onboardTheme;

    private static SolidColorBrush OnboardBrush(Color color) => new(color);

    private static SolidColorBrush OnboardFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private FontFamily OnboardFontAccent => (FontFamily)FindResource("FontAccent");
    private FontFamily OnboardFontText => (FontFamily)FindResource("FontText");

    private void ShowOnboarding()
    {
        OnboardLayer.Visibility = Visibility.Visible;
        OnboardLayer.Opacity = 1;
        Opacity = 1;
        OnboardLayer.ClipToBounds = false;
        SetOnboardBackgroundPaused(true);
        _onboardRootGrid = null;
        _onboardContentHost = null;
        _onboardTransitioning = false;
        _onboardFinishing = false;
        _onboardPendingScreen = -1;
        _onboardCurrentScreen = -1;
        _onboardGlowTint = null;
        _onboardIsManual = false;
        _onboardTheme = null;
        _onboardForceReserve = false;
        _onboardZapretGeneration = ZapretPaths.GenerationV2;
        ShowOnboardScreen(OnboardScreenWelcome);
    }

    private void SetOnboardBackgroundPaused(bool paused)
    {
        var state = paused ? Visibility.Hidden : Visibility.Visible;
        MainPageContainer.Visibility = state;
        AppHeaderBar.Visibility = state;
        if (paused) _auroraTimer?.Stop();
        else _auroraTimer?.Start();
    }

    private void EnsureOnboardRoot()
    {
        if (_onboardRootGrid is not null && _onboardContentHost is not null) return;

        _onboardRootGrid = new Grid { Background = Brushes.Transparent };
        TextOptions.SetTextFormattingMode(_onboardRootGrid, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(_onboardRootGrid, TextRenderingMode.Grayscale);
        _onboardRootGrid.SnapsToDevicePixels = true;
        _onboardRootGrid.UseLayoutRounding = true;

        _onboardGlowShift = new TranslateTransform();
        _onboardGlowScale = new ScaleTransform(1, 1);
        _onboardGlow = new Image
        {
            Width = 360,
            Height = 360,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -160, -160, 0),
            IsHitTestVisible = false,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new TransformGroup { Children = { _onboardGlowScale, _onboardGlowShift } },
            Source = CornerGlowFor(false)
        };
        _onboardRootGrid.Children.Add(_onboardGlow);
        _onboardGlowTint = null;

        var noise = new ImageBrush(new BitmapImage(new Uri("pack://application:,,,/Assets/noise.png")))
        {
            TileMode = TileMode.Tile,
            ViewportUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(0, 0, 512, 512),
            Stretch = Stretch.None,
            Opacity = 0.04
        };
        noise.Freeze();
        _onboardRootGrid.Children.Add(new Rectangle { Fill = noise, IsHitTestVisible = false });

        _onboardContentHost = new ContentControl
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Margin = new Thickness(0, 24, 0, 0)
        };
        _onboardRootGrid.Children.Add(_onboardContentHost);
        _onboardRootGrid.Children.Add(CreateOnboardFooter());

        _onboardRootGrid.MouseMove += (_, e) => ApplyOnboardParallax(e.GetPosition(_onboardRootGrid));
        _onboardRootGrid.MouseLeave += (_, _) => ResetOnboardParallax();

        OnboardContent.Content = _onboardRootGrid;
    }

    private void ApplyOnboardParallax(Point position)
    {
        if (_onboardCurrentScreen != OnboardScreenWelcome || _onboardGlowShift is null || _onboardRootGrid is null) return;
        long now = Environment.TickCount64;
        if (now - _onboardLastParallaxTick < 33) return;
        _onboardLastParallaxTick = now;
        double width = Math.Max(1, _onboardRootGrid.ActualWidth);
        double height = Math.Max(1, _onboardRootGrid.ActualHeight);
        double targetX = (position.X / width - 0.5) * -10;
        double targetY = (position.Y / height - 0.5) * -10;
        var ease = new SineEase { EasingMode = EasingMode.EaseOut };
        _onboardGlowShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(targetX, TimeSpan.FromSeconds(0.3)) { EasingFunction = ease });
        _onboardGlowShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(targetY, TimeSpan.FromSeconds(0.3)) { EasingFunction = ease });
    }

    private void ResetOnboardParallax()
    {
        if (_onboardGlowShift is null) return;
        var ease = new SineEase { EasingMode = EasingMode.EaseOut };
        _onboardGlowShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, TimeSpan.FromSeconds(0.4)) { EasingFunction = ease });
        _onboardGlowShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromSeconds(0.4)) { EasingFunction = ease });
    }

    private FrameworkElement CreateOnboardFooter()
    {
        _onboardDots = new Grid
        {
            Width = 360,
            Height = 4,
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 28, 0, 0),
            IsHitTestVisible = false
        };
        return _onboardDots;
    }

    private (int Step, int Total) GetOnboardStepInfo(int screen)
    {
        if (!_onboardIsManual)
        {
            return screen switch
            {
                OnboardScreenWelcome => (1, 8),
                OnboardScreenPurpose => (2, 8),
                OnboardScreenSafety => (3, 8),
                OnboardScreenTheme => (4, 8),
                OnboardScreenMethod => (5, 8),
                OnboardScreenVersion => (6, 8),
                OnboardScreenInstall => (7, 8),
                OnboardScreenDone => (8, 8),
                _ => (1, 8)
            };
        }
        return screen switch
        {
            OnboardScreenWelcome => (1, 9),
            OnboardScreenPurpose => (2, 9),
            OnboardScreenSafety => (3, 9),
            OnboardScreenTheme => (4, 9),
            OnboardScreenMethod => (5, 9),
            OnboardScreenManualStart => (6, 9),
            4 or 5 or 6 or 7 or 8 or 9 => (7, 9),
            10 or 11 or 12 or 13 => (8, 9),
            OnboardScreenDone => (9, 9),
            _ => (1, 9)
        };
    }

    private void UpdateOnboardFooter(int step, int total)
    {
        if (_onboardDots is null) return;
        if (_onboardDots.Children.Count != total)
        {
            _onboardDots.Children.Clear();
            _onboardDots.ColumnDefinitions.Clear();
            for (int i = 0; i < total; i++)
            {
                if (i > 0) _onboardDots.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
                _onboardDots.ColumnDefinitions.Add(new ColumnDefinition());
                var slot = new Grid();
                slot.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = OnboardFrozenBrush(OnboardDotIdle) });
                slot.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(2),
                    Background = OnboardBrush(OnboardGray),
                    RenderTransformOrigin = new Point(0, 0.5),
                    RenderTransform = new ScaleTransform(0, 1)
                });
                Grid.SetColumn(slot, i * 2);
                _onboardDots.Children.Add(slot);
            }
        }

        var spline = new KeySpline(0.32, 0.72, 0, 1);
        for (int i = 0; i < total; i++)
        {
            var fill = (Border)((Grid)_onboardDots.Children[i]).Children[1];
            var scale = (ScaleTransform)fill.RenderTransform;
            var grow = new DoubleAnimationUsingKeyFrames();
            grow.KeyFrames.Add(new SplineDoubleKeyFrame(i + 1 <= step ? 1 : 0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.5)), spline));
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            ((SolidColorBrush)fill.Background).BeginAnimation(SolidColorBrush.ColorProperty,
                new ColorAnimation(i + 1 == step ? OnboardWhite : OnboardGray, TimeSpan.FromSeconds(0.3)));
        }
    }

    private void SetOnboardFooter(string? primary, Action? onPrimary, string? secondary = null, Action? onSecondary = null)
    {
        if (_onboardFooterButtons is null) return;
        _onboardFooterButtons.Children.Clear();

        if (primary is not null && onPrimary is not null)
        {
            var button = new Button
            {
                Style = (Style)FindResource("OnboardPrimaryButton"),
                Content = primary,
                MinWidth = 180
            };
            button.Click += (_, _) => onPrimary();
            _onboardFooterButtons.Children.Add(button);
        }
        if (secondary is not null && onSecondary is not null)
        {
            var link = new Button
            {
                Style = (Style)FindResource("TextLinkButton"),
                Content = secondary,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, primary is null ? 0 : 6, 0, 0)
            };
            link.Click += (_, _) => onSecondary();
            _onboardFooterButtons.Children.Add(link);
        }
    }

    private void ShowOnboardScreen(int screen)
    {
        EnsureOnboardRoot();
        if (_onboardTransitioning)
        {
            _onboardPendingScreen = screen;
            return;
        }

        if (_onboardContentHost?.Content is FrameworkElement old)
        {
            _onboardTransitioning = true;
            var shift = old.RenderTransform as TranslateTransform ?? new TranslateTransform();
            old.RenderTransform = shift;
            var ease = new SineEase { EasingMode = EasingMode.EaseIn };
            var duration = TimeSpan.FromSeconds(0.1);
            var fade = new DoubleAnimation(0, duration) { EasingFunction = ease };
            fade.Completed += (_, _) =>
            {
                _onboardTransitioning = false;
                int next = _onboardPendingScreen >= 0 ? _onboardPendingScreen : screen;
                _onboardPendingScreen = -1;
                RenderOnboardScreen(next);
            };
            shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-8, duration) { EasingFunction = ease });
            _onboardFooterButtons?.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromSeconds(0.1)));
            old.BeginAnimation(OpacityProperty, fade);
            return;
        }
        RenderOnboardScreen(screen);
    }

    private void RenderOnboardScreen(int screen)
    {
        if (_onboardContentHost is null) return;
        _onboardCurrentScreen = screen;
        _onboardRunId++;

        var (step, total) = GetOnboardStepInfo(screen);
        UpdateOnboardFooter(step, total);
        SetOnboardGlow(null);

        var stack = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Width = 480,
            Margin = new Thickness(32, 32, 32, 0)
        };
        _onboardFooterButtons = new StackPanel
        {
            Orientation = Orientation.Vertical,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 26, 0, 0),
            Height = 78
        };
        if (OnboardHeroIconFor(screen) is { } heroKey)
            stack.Children.Add(OnboardHeroIcon(heroKey));

        switch (screen)
        {
            case OnboardScreenWelcome: BuildOnboardWelcome(stack); break;
            case OnboardScreenPurpose: BuildOnboardPurpose(stack); break;
            case OnboardScreenSafety: BuildOnboardSafety(stack); break;
            case OnboardScreenMethod: BuildOnboardMethod(stack); break;
            case OnboardScreenTheme: BuildOnboardTheme(stack); break;
            case 4: BuildOnboardZapretChoice(stack); break;
            case 5: BuildOnboardLetsDoIt(stack); break;
            case 6: BuildOnboardDownloadArchive(stack); break;
            case 7: BuildOnboardExtract(stack); break;
            case 8: BuildOnboardZapretSelectBat(stack); break;
            case 9: BuildOnboardZapretSuccess(stack); break;
            case 10: BuildOnboardTgWsChoice(stack); break;
            case 11: BuildOnboardTgWsDownload(stack); break;
            case 12: BuildOnboardTgWsMove(stack); break;
            case 13: BuildOnboardTgWsSelectExe(stack); break;
            case OnboardScreenDone: BuildOnboardDone(stack); break;
            case OnboardScreenInstall: BuildOnboardInstall(stack); break;
            case OnboardScreenManualStart: BuildOnboardManualStart(stack); break;
            case OnboardScreenVersion: BuildOnboardVersion(stack); break;
        }

        if (!stack.Children.Contains(_onboardFooterButtons))
        {
            if (_onboardFooterButtons.Children.Count == 0) _onboardFooterButtons.Visibility = Visibility.Collapsed;
            stack.Children.Add(_onboardFooterButtons);
        }
        _onboardContentHost.Content = stack;
        CascadeOnboard(stack, screen == OnboardScreenWelcome ? 80 : 55);
    }

    private static string? OnboardHeroIconFor(int screen) => screen switch
    {
        OnboardScreenPurpose => "LucideGlobe",
        OnboardScreenSafety => "LucideShield",
        OnboardScreenMethod => "LucideDownload",
        OnboardScreenTheme => "LucideSunMoon",
        OnboardScreenVersion => "LucideLayers",
        OnboardScreenManualStart => "LucideFolderOpen",
        4 or 7 or 8 or 12 => "LucideFolderOpen",
        5 or 6 or 11 => "LucideDownload",
        9 => "LucideCircleCheck",
        10 or 13 => "TelegramLogoIcon",
        _ => null
    };

    private Path HeroPath(string data, Color color) => HeroPath(Geometry.Parse(data), color);

    private static Path HeroPath(Geometry geometry, Color color) => new()
    {
        Data = geometry,
        Stroke = OnboardFrozenBrush(color),
        StrokeThickness = 2,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
        StrokeLineJoin = PenLineJoin.Round
    };

    private static bool OnboardLowTier => RenderCapability.Tier >> 16 < 2;

    private static void PopOnboard(FrameworkElement element, double delayMs, double from = 0.8, double seconds = 0.5)
    {
        var begin = TimeSpan.FromMilliseconds(delayMs);
        var scale = new ScaleTransform(from, from);
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.RenderTransform = scale;
        var grow = new DoubleAnimationUsingKeyFrames { BeginTime = begin };
        grow.KeyFrames.Add(new SplineDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(seconds)), PanelOpenSpline));
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        element.Opacity = 0;
        element.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(seconds * 0.7))
        {
            BeginTime = begin,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut }
        });
    }

    private const double OnboardShadowRoom = 16;

    private Image OnboardRaster(FrameworkElement content, double width, double height)
    {
        content.Width = width;
        content.Height = height;
        double room = NetFix.Services.ThemeService.IsLight && content is Border ? OnboardShadowRoom : 0;
        double fullWidth = width + room * 2;
        double fullHeight = height + room * 2;
        var host = new Grid { Width = fullWidth, Height = fullHeight };
        host.Children.Add(content);
        host.Measure(new System.Windows.Size(fullWidth, fullHeight));
        host.Arrange(new Rect(0, 0, fullWidth, fullHeight));
        host.UpdateLayout();
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX * 4;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(fullWidth * scale), (int)Math.Ceiling(fullHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(host);
        bitmap.Freeze();
        var image = new Image { Source = bitmap, Width = fullWidth, Height = fullHeight, Margin = new Thickness(-room), Stretch = Stretch.Fill, IsHitTestVisible = false };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.Fant);
        return image;
    }

    private Image OnboardDot(double diameter, Color color) =>
        OnboardRaster(new Ellipse { Fill = OnboardFrozenBrush(color) }, diameter, diameter);

    private Image OnboardGlyphLayer(Geometry geometry, Color color, bool filled = false)
    {
        var canvas = new Canvas();
        if (filled) canvas.Children.Add(new Path { Data = geometry, Fill = OnboardFrozenBrush(color), Stretch = Stretch.Uniform, Width = 24, Height = 24 });
        else canvas.Children.Add(HeroPath(geometry, color));
        return OnboardRaster(canvas, 24, 24);
    }

    private Image OnboardGlyphLayer(string data, Color color) => OnboardGlyphLayer(Geometry.Parse(data), color);

    private static void LoopOnboard(IAnimatable target, DependencyProperty property, double[] values, double[] seconds)
    {
        var spline = new KeySpline(0.42, 0, 0.58, 1);
        var anim = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(900), RepeatBehavior = new RepeatBehavior(3) };
        double time = 0;
        for (int i = 0; i < values.Length; i++)
        {
            time += seconds[i];
            anim.KeyFrames.Add(new SplineDoubleKeyFrame(values[i], KeyTime.FromTimeSpan(TimeSpan.FromSeconds(time)), spline));
        }
        target.BeginAnimation(property, anim);
    }

    private Grid OnboardRings(double size, Color tint, bool animated, bool orbiters = true)
    {
        bool tinted = tint != OnboardWhite;
        var host = new Grid { Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false };
        double[] ratios = [0.995, 0.716, 0.437];
        byte[] whiteAlpha = [0x12, 0x17, 0x0D];
        byte[] tintAlpha = [0x22, 0x55, 0x2A];
        var ringSet = new Grid();
        for (int i = 0; i < ratios.Length; i++)
        {
            byte alpha = tinted ? tintAlpha[i] : whiteAlpha[i];
            ringSet.Children.Add(new Ellipse
            {
                Width = size * ratios[i],
                Height = size * ratios[i],
                Stroke = OnboardFrozenBrush(Color.FromArgb(alpha, tint.R, tint.G, tint.B)),
                StrokeThickness = 1
            });
        }
        var rings = OnboardRaster(ringSet, size, size);
        host.Children.Add(rings);
        PopOnboard(rings, 60, 0.9, 0.7);
        if (!animated || OnboardLowTier) return host;

        var sparkles = new Canvas { Width = size, Height = size, IsHitTestVisible = false };
        double[][] points = [[0.12, 0.2, 0], [0.88, 0.16, 0.3], [0.93, 0.64, 0.6], [0.07, 0.78, 0.8], [0.62, 0.96, 0.15]];
        foreach (var point in points)
        {
            var dot = OnboardDot(3.5, tinted ? tint : OnboardWhite);
            dot.Opacity = 0;
            Canvas.SetLeft(dot, point[0] * size - 1.75);
            Canvas.SetTop(dot, point[1] * size - 1.75);
            dot.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 0.5, TimeSpan.FromSeconds(1.3))
            {
                BeginTime = TimeSpan.FromMilliseconds(700 + point[2] * 1500),
                AutoReverse = true,
                RepeatBehavior = new RepeatBehavior(3),
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            });
            sparkles.Children.Add(dot);
        }
        host.Children.Add(sparkles);

        if (orbiters)
        {
            Grid Orbiter(double ratio, double dotSize, double seconds, double from, double to, byte alpha)
            {
                var turn = new RotateTransform();
                var holder = new Grid { RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = turn, IsHitTestVisible = false };
                var dot = OnboardDot(dotSize, Color.FromArgb(alpha, tint.R, tint.G, tint.B));
                dot.HorizontalAlignment = HorizontalAlignment.Center;
                dot.VerticalAlignment = VerticalAlignment.Top;
                dot.Margin = new Thickness(0, size * (1 - ratio) / 2 - dotSize / 2, 0, 0);
                holder.Children.Add(dot);
                turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(from, to, TimeSpan.FromSeconds(seconds)) { RepeatBehavior = RepeatBehavior.Forever, SpeedRatio = 1 });
                return holder;
            }
            host.Children.Add(Orbiter(ratios[1], 5, 14, 0, 360, 0xB0));
            host.Children.Add(Orbiter(ratios[0], 3.5, 26, 180, -180, 0x70));
        }

        double rippleSize = size * ratios[2];
        var rippleScale = new ScaleTransform(1, 1);
        var ripple = OnboardRaster(new Ellipse { Stroke = OnboardFrozenBrush(Color.FromArgb(0x99, tint.R, tint.G, tint.B)), StrokeThickness = 1.5 }, rippleSize, rippleSize);
        ripple.RenderTransformOrigin = new Point(0.5, 0.5);
        ripple.RenderTransform = rippleScale;
        ripple.Opacity = 0;
        double reach = ratios[1] / ratios[2] * 1.3;
        var grow = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromSeconds(1.1), RepeatBehavior = new RepeatBehavior(3) };
        grow.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        grow.KeyFrames.Add(new SplineDoubleKeyFrame(reach, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(2.8)), PanelOpenSpline));
        grow.KeyFrames.Add(new DiscreteDoubleKeyFrame(reach, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(3.4))));
        rippleScale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        rippleScale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        var fade = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromSeconds(1.1), RepeatBehavior = new RepeatBehavior(3) };
        fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.8, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        fade.KeyFrames.Add(new SplineDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(2.8)), PanelOpenSpline));
        fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(3.4))));
        ripple.BeginAnimation(OpacityProperty, fade);
        host.Children.Add(ripple);
        return host;
    }

    private Viewbox BuildHeroGlyph(string key, Color tint)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };
        var glyph = new Viewbox { Width = 26, Height = 26, Child = canvas, RenderTransformOrigin = new Point(0.5, 0.5) };
        var scale = new ScaleTransform(1, 1);
        var turn = new RotateTransform();
        glyph.RenderTransform = new TransformGroup { Children = { scale, turn } };

        Image Moving(Image layer, out TranslateTransform shift)
        {
            shift = new TranslateTransform();
            layer.RenderTransform = shift;
            canvas.Children.Add(layer);
            return layer;
        }

        switch (key)
        {
            case "LucideDownload":
            {
                canvas.Children.Add(OnboardGlyphLayer("M 21 15 v 4 a 2 2 0 0 1 -2 2 H 5 a 2 2 0 0 1 -2 -2 v -4", tint));
                Moving(OnboardGlyphLayer("M 12 15 V 3 M 7 10 l 5 5 5 -5", tint), out var arrow);
                LoopOnboard(arrow, TranslateTransform.YProperty, [-2, 3, 3, -2], [0.01, 0.6, 0.25, 0.7]);
                break;
            }
            case "LucideLayers":
            {
                Moving(OnboardGlyphLayer("M 12.83 2.18 a 2 2 0 0 0 -1.66 0 L 2.6 6.08 a 1 1 0 0 0 0 1.83 l 8.58 3.91 a 2 2 0 0 0 1.66 0 l 8.58 -3.9 a 1 1 0 0 0 0 -1.83 Z", tint), out var top);
                canvas.Children.Add(OnboardGlyphLayer("M 2 12 a 1 1 0 0 0 0.58 0.91 l 8.6 3.91 a 2 2 0 0 0 1.65 0 l 8.58 -3.9 A 1 1 0 0 0 22 12", tint));
                Moving(OnboardGlyphLayer("M 2 17 a 1 1 0 0 0 0.58 0.91 l 8.6 3.91 a 2 2 0 0 0 1.65 0 l 8.58 -3.9 A 1 1 0 0 0 22 17", tint), out var bottom);
                LoopOnboard(top, TranslateTransform.YProperty, [-2, -2, 0, 0], [0.5, 0.5, 0.5, 0.5]);
                LoopOnboard(bottom, TranslateTransform.YProperty, [2, 2, 0, 0], [0.5, 0.5, 0.5, 0.5]);
                break;
            }
            case "LucideShield":
            {
                canvas.Children.Add(OnboardGlyphLayer((Geometry)FindResource(key), tint));
                var tick = HeroPath("M 9 12 l 2 2 4 -4", OnboardGreen);
                canvas.Children.Add(tick);
                DrawOnboardStroke(tick, 6, 700, 0.6);
                LoopOnboard(scale, ScaleTransform.ScaleXProperty, [1.07, 1], [1, 1]);
                LoopOnboard(scale, ScaleTransform.ScaleYProperty, [1.07, 1], [1, 1]);
                break;
            }
            case "TelegramLogoIcon":
            {
                Moving(OnboardGlyphLayer((Geometry)FindResource(key), tint, true), out var flight);
                LoopOnboard(flight, TranslateTransform.XProperty, [-1, 1.5, 1.5, -1], [0.01, 0.7, 0.2, 0.9]);
                LoopOnboard(flight, TranslateTransform.YProperty, [1, -1.5, -1.5, 1], [0.01, 0.7, 0.2, 0.9]);
                break;
            }
            case "LucideGlobe":
            {
                canvas.Children.Add(OnboardGlyphLayer((Geometry)FindResource(key), tint));
                turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.8))
                {
                    BeginTime = TimeSpan.FromMilliseconds(500),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
                });
                break;
            }
            case "LucideFolderOpen":
            {
                canvas.Children.Add(OnboardGlyphLayer((Geometry)FindResource(key), tint));
                LoopOnboard(turn, RotateTransform.AngleProperty, [-6, 6], [1, 1]);
                break;
            }
            case "LucideSunMoon":
            {
                canvas.Children.Add(OnboardGlyphLayer((Geometry)FindResource(key), tint));
                LoopOnboard(turn, RotateTransform.AngleProperty, [-14, 14], [1.3, 1.3]);
                break;
            }
            default:
            {
                canvas.Children.Add(OnboardGlyphLayer((Geometry)FindResource(key), tint));
                LoopOnboard(scale, ScaleTransform.ScaleXProperty, [1.1, 1], [0.8, 0.8]);
                LoopOnboard(scale, ScaleTransform.ScaleYProperty, [1.1, 1], [0.8, 0.8]);
                break;
            }
        }
        return glyph;
    }

    private FrameworkElement OnboardHeroIcon(string key)
    {
        bool success = key == "LucideCircleCheck";
        Color tint = success ? OnboardGreen : OnboardWhite;
        var host = OnboardRings(148, tint, true);
        host.Margin = new Thickness(0, 0, 0, 12);

        var body = OnboardRaster(new Border
        {
            CornerRadius = new CornerRadius(28),
            Background = (Brush)FindResource("BrushSurface"),
            BorderBrush = success ? OnboardFrozenBrush(Color.FromArgb(0x80, OnboardGreen.R, OnboardGreen.G, OnboardGreen.B)) : (Brush)FindResource("BrushBorder"),
            BorderThickness = new Thickness(1)
        }, 56, 56);
        var circle = new Grid { Width = 56, Height = 56, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        circle.Children.Add(body);
        var glyph = BuildHeroGlyph(key, tint);
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        glyph.VerticalAlignment = VerticalAlignment.Center;
        circle.Children.Add(glyph);
        PopOnboard(circle, 120, 0.7, 0.55);
        host.Children.Add(circle);
        return host;
    }

    private static void CascadeOnboard(StackPanel stack, double stepMs)
    {
        double delay = 0;
        foreach (UIElement child in stack.Children)
        {
            if (child is not FrameworkElement element) continue;
            if (element is Panel panel && Equals(panel.Tag, "cascade"))
            {
                double inner = delay;
                foreach (UIElement part in panel.Children)
                {
                    if (part is FrameworkElement partElement) PlayOnboardEnter(partElement, inner, 14);
                    inner += 45;
                }
                delay = inner;
                continue;
            }
            PlayOnboardEnter(element, delay, 14);
            delay += stepMs;
        }
    }

    private static void PlayOnboardEnter(FrameworkElement element, double delayMs, double offset)
    {
        var begin = TimeSpan.FromMilliseconds(delayMs);
        var duration = TimeSpan.FromSeconds(0.34);
        if (element.RenderTransform is not TranslateTransform shift)
        {
            shift = new TranslateTransform();
            element.RenderTransform = shift;
        }
        var slide = new DoubleAnimationUsingKeyFrames { BeginTime = begin };
        slide.KeyFrames.Add(new DiscreteDoubleKeyFrame(offset, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        slide.KeyFrames.Add(new SplineDoubleKeyFrame(0, KeyTime.FromTimeSpan(duration), PanelOpenSpline));
        shift.BeginAnimation(TranslateTransform.YProperty, slide);

        element.Opacity = 0;
        element.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration)
        {
            BeginTime = begin,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut }
        });
    }

    private static void DrawOnboardStroke(Shape shape, double lengthInThickness, double delayMs, double seconds)
    {
        shape.StrokeDashArray = [lengthInThickness, lengthInThickness];
        shape.StrokeDashOffset = lengthInThickness;
        var draw = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(delayMs) };
        draw.KeyFrames.Add(new SplineDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(seconds)), PanelOpenSpline));
        shape.BeginAnimation(Shape.StrokeDashOffsetProperty, draw);
    }

    private void SetOnboardGlow(Color? tint)
    {
        if (_onboardGlow is null || _onboardGlowTint == tint) return;
        _onboardGlowTint = tint;
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        BitmapSource source = tint is null
            ? CornerGlowFor(false)
            : tint == OnboardGreen
                ? CornerGlowFor(true)
                : _onboardRedGlow ??= CreateCornerGlow(scale, tint);

        var glow = _onboardGlow;
        var fadeOut = new DoubleAnimation(0, TimeSpan.FromSeconds(0.18)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseIn } };
        fadeOut.Completed += (_, _) =>
        {
            glow.Source = source;
            glow.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.45)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut } });
        };
        glow.BeginAnimation(OpacityProperty, fadeOut);
    }

    private void PulseOnboardGlow()
    {
        if (_onboardGlowScale is null) return;
        var pulse = new DoubleAnimationUsingKeyFrames();
        pulse.KeyFrames.Add(new SplineDoubleKeyFrame(1.2, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.5)), PanelOpenSpline));
        pulse.KeyFrames.Add(new SplineDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.3)), PanelOpenSpline));
        _onboardGlowScale.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
        _onboardGlowScale.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
    }

    private TextBlock OnboardTitleText(string text, double bottom = 10) => new()
    {
        Text = text,
        FontFamily = OnboardFontAccent,
        FontSize = 28,
        FontWeight = FontWeights.SemiBold,
        Foreground = (Brush)FindResource("BrushTextPrimary"),
        HorizontalAlignment = HorizontalAlignment.Center,
        TextAlignment = TextAlignment.Center,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 0, bottom)
    };

    private TextBlock OnboardSubText(string text, double bottom = 24) => new()
    {
        Text = text,
        FontFamily = OnboardFontText,
        FontSize = 14,
        Foreground = (Brush)FindResource("BrushTextSecondary"),
        HorizontalAlignment = HorizontalAlignment.Center,
        TextAlignment = TextAlignment.Center,
        TextWrapping = TextWrapping.Wrap,
        LineHeight = 21,
        MaxWidth = 440,
        Margin = new Thickness(0, 0, 0, bottom)
    };

    private TextBlock OnboardCardTitle(string text, double top = 0) => new()
    {
        Text = text,
        FontFamily = OnboardFontAccent,
        FontSize = 15,
        FontWeight = FontWeights.SemiBold,
        Foreground = (Brush)FindResource("BrushTextPrimary"),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, top, 0, 0)
    };

    private TextBlock OnboardCardText(string text, double top = 3) => new()
    {
        Text = text,
        FontFamily = OnboardFontText,
        FontSize = 12.5,
        Foreground = (Brush)FindResource("BrushTextSecondary"),
        TextWrapping = TextWrapping.Wrap,
        LineHeight = 18,
        Margin = new Thickness(0, top, 0, 0)
    };

    private Viewbox OnboardIcon(string key, double size, Color stroke, double thickness = 2)
    {
        if (key.EndsWith("LogoIcon", StringComparison.Ordinal))
        {
            return new Viewbox
            {
                Width = size,
                Height = size,
                Child = new Path { Data = (Geometry)FindResource(key), Width = 24, Height = 24, Stretch = Stretch.Uniform, Fill = OnboardFrozenBrush(stroke) }
            };
        }
        return new Viewbox
        {
            Width = size,
            Height = size,
            Child = new Path
            {
                Data = (Geometry)FindResource(key),
                Width = 24,
                Height = 24,
                Stroke = OnboardFrozenBrush(stroke),
                StrokeThickness = thickness,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round
            }
        };
    }

    private Border OnboardIconTile(string key)
    {
        return new Border
        {
            Width = 40,
            Height = 40,
            CornerRadius = new CornerRadius(14),
            Background = OnboardFrozenBrush(NetFix.Services.ThemeService.Argb(0x14, 0xFF, 0xFF, 0xFF)),
            BorderBrush = (Brush)FindResource("BrushBorder"),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = OnboardIcon(key, 20, OnboardWhite)
        };
    }

    private Border OnboardCard(UIElement child, Thickness padding) => new()
    {
        Background = (Brush)FindResource("BrushSurface"),
        BorderBrush = (Brush)FindResource("BrushBorder"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(20),
        Padding = padding,
        Child = child
    };

    private void BuildOnboardWelcome(StackPanel p)
    {
        const double size = 224;
        const double center = size / 2;
        const double orbit = size * 0.716 / 2;
        int runId = _onboardRunId;
        bool lively = !OnboardLowTier;

        var scene = new Canvas { Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 22) };
        scene.Children.Add(OnboardRings(size, OnboardWhite, true, false));

        double[] angles = [-150, -30, 90];
        string[] icons = ["LucideGlobe", "TelegramLogoIcon", "DiscordLogoIcon"];
        var points = new List<Point>();
        var linesCanvas = new Canvas();
        var lineBrush = OnboardFrozenBrush(NetFix.Services.ThemeService.Rgb(0x52, 0x52, 0x5B));
        foreach (double angle in angles)
        {
            double rad = angle * Math.PI / 180;
            var point = new Point(center + orbit * Math.Cos(rad), center + orbit * Math.Sin(rad));
            points.Add(point);
            linesCanvas.Children.Add(new Path
            {
                Data = Geometry.Parse(FormattableString.Invariant($"M {point.X:0.##} {point.Y:0.##} L {center} {center}")),
                Stroke = lineBrush,
                StrokeThickness = 1.5,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            });
        }

        var spinTurn = new RotateTransform();
        var spin = new Canvas { Width = size, Height = size, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = spinTurn };
        var linesImage = OnboardRaster(linesCanvas, size, size);
        linesImage.Opacity = 0;
        linesImage.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.7)) { BeginTime = TimeSpan.FromMilliseconds(650), EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut } });
        spin.Children.Add(linesImage);

        if (lively)
        {
            for (int i = 0; i < points.Count; i++)
            {
                var shift = new TranslateTransform();
                var pulse = OnboardDot(5, OnboardWhite);
                pulse.RenderTransform = shift;
                pulse.Opacity = 0;
                Canvas.SetLeft(pulse, points[i].X - 2.5);
                Canvas.SetTop(pulse, points[i].Y - 2.5);
                var begin = TimeSpan.FromMilliseconds(1700 + i * 520);
                DoubleAnimationUsingKeyFrames Track(double distance)
                {
                    var anim = new DoubleAnimationUsingKeyFrames { BeginTime = begin, RepeatBehavior = RepeatBehavior.Forever, SpeedRatio = 1 };
                    anim.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                    anim.KeyFrames.Add(new SplineDoubleKeyFrame(distance, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.0)), PanelOpenSpline));
                    anim.KeyFrames.Add(new DiscreteDoubleKeyFrame(distance, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(2.8))));
                    return anim;
                }
                shift.BeginAnimation(TranslateTransform.XProperty, Track(center - points[i].X));
                shift.BeginAnimation(TranslateTransform.YProperty, Track(center - points[i].Y));
                var glow = new DoubleAnimationUsingKeyFrames { BeginTime = begin, RepeatBehavior = RepeatBehavior.Forever, SpeedRatio = 1 };
                glow.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                glow.KeyFrames.Add(new LinearDoubleKeyFrame(0.9, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.15))));
                glow.KeyFrames.Add(new LinearDoubleKeyFrame(0.9, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.8))));
                glow.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.0))));
                glow.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(2.8))));
                pulse.BeginAnimation(OpacityProperty, glow);
                spin.Children.Add(pulse);
            }
        }
        scene.Children.Add(spin);

        var orbitDuration = TimeSpan.FromSeconds(48);
        var startAt = TimeSpan.FromMilliseconds(1200);
        for (int i = 0; i < points.Count; i++)
        {
            var body = new Border
            {
                CornerRadius = new CornerRadius(20),
                Background = (Brush)FindResource("BrushSurface"),
                BorderBrush = (Brush)FindResource("BrushBorder"),
                BorderThickness = new Thickness(1),
                Child = OnboardIcon(icons[i], 18, OnboardWhite)
            };
            var image = OnboardRaster(body, 40, 40);
            var ownTurn = new RotateTransform(0, 20, 20);
            var orbitTurn = new RotateTransform(0, center - (points[i].X - 20), center - (points[i].Y - 20));
            image.RenderTransform = new TransformGroup { Children = { ownTurn, orbitTurn } };
            var holder = new Grid { Width = 40, Height = 40 };
            holder.Children.Add(image);
            Canvas.SetLeft(holder, points[i].X - 20);
            Canvas.SetTop(holder, points[i].Y - 20);
            PopOnboard(holder, 450 + i * 110, 0.6, 0.5);
            scene.Children.Add(holder);
            if (lively)
            {
                ownTurn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, -360, orbitDuration) { BeginTime = startAt, RepeatBehavior = RepeatBehavior.Forever, SpeedRatio = 1 });
                orbitTurn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, orbitDuration) { BeginTime = startAt, RepeatBehavior = RepeatBehavior.Forever, SpeedRatio = 1 });
            }
        }
        if (lively)
            spinTurn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, orbitDuration) { BeginTime = startAt, RepeatBehavior = RepeatBehavior.Forever, SpeedRatio = 1 });

        Image Orb(Color stroke, Color border)
        {
            var zap = new Path
            {
                Data = (Geometry)FindResource("LucideZap"),
                Width = 24,
                Height = 24,
                Stroke = OnboardFrozenBrush(stroke),
                StrokeThickness = 2,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round
            };
            return OnboardRaster(new Border
            {
                CornerRadius = new CornerRadius(38),
                Background = (Brush)FindResource("BrushSurface"),
                BorderBrush = OnboardFrozenBrush(border),
                BorderThickness = new Thickness(2),
                Child = new Viewbox { Width = 32, Height = 32, Child = zap }
            }, 76, 76);
        }
        var orbHost = new Grid { Width = 76, Height = 76 };
        orbHost.Children.Add(Orb(OnboardWhite, NetFix.Services.ThemeService.Argb(0x1A, 0xFF, 0xFF, 0xFF)));
        var orbLit = Orb(OnboardGreen, Color.FromArgb(0x88, OnboardGreen.R, OnboardGreen.G, OnboardGreen.B));
        orbLit.Opacity = 0;
        var lightUp = TimeSpan.FromMilliseconds(1000);
        orbLit.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.5)) { BeginTime = lightUp });
        orbHost.Children.Add(orbLit);
        Canvas.SetLeft(orbHost, center - 38);
        Canvas.SetTop(orbHost, center - 38);
        PopOnboard(orbHost, 200, 0.7, 0.6);
        scene.Children.Add(orbHost);

        Task.Delay(lightUp).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
        {
            if (runId != _onboardRunId || _onboardCurrentScreen != OnboardScreenWelcome) return;
            SetOnboardGlow(OnboardGreen);
        }));
        p.Children.Add(scene);

        p.Children.Add(OnboardTitleText("Добро пожаловать в NetFix"));
        p.Children.Add(OnboardSubText("Настроим доступ к сайтам и Telegram на этом компьютере. Это займёт пару минут.", 0));
        SetOnboardFooter("Начать настройку", () => ShowOnboardScreen(OnboardScreenPurpose));
    }

    private void BuildOnboardPurpose(StackPanel p)
    {
        p.Children.Add(OnboardTitleText("Что настроит NetFix"));
        p.Children.Add(OnboardSubText("Два компонента, каждый отвечает за своё."));

        var cards = new StackPanel { Tag = "cascade" };

        Border Card(string icon, string title, string text, bool last)
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var tile = OnboardIconTile(icon);
            tile.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(tile);
            var body = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            body.Children.Add(OnboardCardTitle(title));
            body.Children.Add(OnboardCardText(text));
            Grid.SetColumn(body, 1);
            row.Children.Add(body);
            var card = OnboardCard(row, new Thickness(18, 16, 18, 16));
            card.Margin = new Thickness(0, 0, 0, last ? 0 : 12);
            return card;
        }
        cards.Children.Add(Card("LucideGlobe", "Сайты и приложения", "Zapret помогает открывать сайты и приложения, например Discord и YouTube.", false));
        cards.Children.Add(Card("TelegramLogoIcon", "Telegram", "Отдельный прокси помогает Telegram подключиться.", true));
        p.Children.Add(cards);

        SetOnboardFooter("Продолжить", () => ShowOnboardScreen(OnboardScreenSafety), "Назад", () => ShowOnboardScreen(OnboardScreenWelcome));
    }

    private void BuildOnboardSafety(StackPanel p)
    {
        p.Children.Add(OnboardTitleText("Что важно знать"));
        p.Children.Add(OnboardSubText("Коротко о правах и приватности."));

        Grid Row(string icon, string title, string text)
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var tile = OnboardIconTile(icon);
            tile.VerticalAlignment = VerticalAlignment.Top;
            row.Children.Add(tile);
            var body = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            body.Children.Add(OnboardCardTitle(title));
            body.Children.Add(OnboardCardText(text));
            Grid.SetColumn(body, 1);
            row.Children.Add(body);
            return row;
        }

        var rows = new StackPanel();
        rows.Children.Add(Row("LucideShield", "Права администратора", "Они нужны для установки и запуска сетевых компонентов Windows."));
        rows.Children.Add(new Border
        {
            Height = 1,
            Margin = new Thickness(0, 16, 0, 16),
            Background = (Brush)FindResource("BrushBorder")
        });
        rows.Children.Add(Row("LucideEye", "Приватность", "NetFix не собирает данные и не отправляет аналитику. Zapret и прокси нужны только для доступа к сайтам и Telegram."));
        p.Children.Add(OnboardCard(rows, new Thickness(20)));

        var link = new Button
        {
            Style = (Style)FindResource("TextLinkButton"),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 12, 0, 0),
            Content = "Исходный код на GitHub"
        };
        link.Click += (_, _) => OpenUrl("https://github.com/rupleide/NetFix");
        p.Children.Add(link);

        SetOnboardFooter("Продолжить", () => ShowOnboardScreen(OnboardScreenTheme), "Назад", () => ShowOnboardScreen(OnboardScreenPurpose));
    }

    private RadioButton OnboardChoice(string group, string icon, string title, string text, bool isChecked, string? badge, Action onChecked, FrameworkElement? leading = null, bool enabled = true, bool badgeMuted = false, bool stacked = false)
    {
        var grid = new Grid();
        if (stacked)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        else
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
        }
        FrameworkElement tile = leading ?? OnboardIconTile(icon);
        tile.VerticalAlignment = stacked ? VerticalAlignment.Top : VerticalAlignment.Center;
        if (stacked) tile.HorizontalAlignment = HorizontalAlignment.Left;
        grid.Children.Add(tile);

        var body = new StackPanel { Margin = stacked ? new Thickness(0, 12, 0, 0) : new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
        titleRow.Children.Add(OnboardCardTitle(title));
        if (badge is not null)
        {
            titleRow.Children.Add(new Border
            {
                Background = OnboardFrozenBrush(badgeMuted ? NetFix.Services.ThemeService.Argb(0x1F, 0xFF, 0xFF, 0xFF) : NetFix.Services.ThemeService.Argb(0x1F, 0x22, 0xC5, 0x5E)),
                CornerRadius = new CornerRadius(10),
                Height = 20,
                Padding = new Thickness(8, 0, 8, 1),
                Margin = new Thickness(10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = badge,
                    FontFamily = OnboardFontText,
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = badgeMuted ? (Brush)FindResource("BrushTextSecondary") : (Brush)FindResource("BrushSuccess"),
                    VerticalAlignment = VerticalAlignment.Center
                }
            });
        }
        body.Children.Add(titleRow);
        body.Children.Add(OnboardCardText(text));
        if (stacked) Grid.SetRow(body, 1); else Grid.SetColumn(body, 1);
        grid.Children.Add(body);

        var radio = new RadioButton
        {
            Style = (Style)FindResource("OnboardChoiceCard"),
            GroupName = group,
            Padding = stacked ? new Thickness(16) : new Thickness(18, 16, 48, 16),
            Margin = new Thickness(0, 0, 0, 12),
            Content = grid,
            IsChecked = isChecked,
            IsEnabled = enabled,
            Opacity = enabled ? 1 : 0.5
        };
        radio.Checked += (_, _) => onChecked();
        System.Windows.Automation.AutomationProperties.SetName(radio, title);
        System.Windows.Automation.AutomationProperties.SetHelpText(radio, text);
        return radio;
    }

    private RadioButton OnboardThemeChoice(string group, string theme, string text, bool isChecked, Action onChecked, bool stacked = false)
    {
        bool light = theme == NetFix.Services.ThemeService.Light;
        var preview = light
            ? OnboardThemePreview(Color.FromRgb(0xF4, 0xF4, 0xF5), Color.FromRgb(0x27, 0x27, 0x2A), false)
            : OnboardThemePreview(Color.FromRgb(0x14, 0x14, 0x14), Color.FromRgb(0xF4, 0xF4, 0xF5), false);
        return OnboardChoice(group, "", light ? "Светлая" : "Тёмная", text, isChecked, null, onChecked, preview, stacked: stacked);
    }

    private Border OnboardThemePreview(Color back, Color bar, bool split)
    {
        var inner = new Grid { Clip = new RectangleGeometry(new Rect(0, 0, 54, 38), 11, 11) };
        inner.Children.Add(new Border { Background = OnboardFrozenBrush(back) });
        if (split)
        {
            inner.Children.Add(new Border
            {
                Background = OnboardFrozenBrush(Color.FromRgb(0xF4, 0xF4, 0xF5)),
                HorizontalAlignment = HorizontalAlignment.Right,
                Width = 28
            });
        }
        var lines = new StackPanel { Margin = new Thickness(8, 9, 8, 0) };
        lines.Children.Add(new Border { Height = 4, Width = 22, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Background = OnboardFrozenBrush(bar) });
        lines.Children.Add(new Border { Height = 3, Width = 34, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 5, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Background = OnboardFrozenBrush(Color.FromArgb(0x66, bar.R, bar.G, bar.B)) });
        inner.Children.Add(lines);
        return new Border
        {
            Width = 56,
            Height = 40,
            CornerRadius = new CornerRadius(12),
            ClipToBounds = true,
            BorderBrush = (Brush)FindResource("BrushBorder"),
            BorderThickness = new Thickness(1),
            Child = inner
        };
    }

    private void BuildOnboardTheme(StackPanel p)
    {
        p.Children.Add(OnboardTitleText("Тема оформления"));
        p.Children.Add(OnboardSubText("Тему можно сменить в настройках."));

        string picked = _onboardTheme ?? (_settings.Theme == NetFix.Services.ThemeService.Resolve(NetFix.Services.ThemeService.FollowSystem) ? NetFix.Services.ThemeService.FollowSystem : _settings.Theme);
        bool lightPicked = picked == NetFix.Services.ThemeService.Light;
        bool darkPicked = picked == NetFix.Services.ThemeService.Dark;
        string lightHint = NetFix.Services.ThemeService.IsLight
            ? LightThemeHint
            : "Для яркого освещения. NetFix перезапустится в конце настройки.";
        string windowsTheme = NetFix.Services.ThemeService.WindowsUsesLightTheme() ? "светлая" : "тёмная";
        p.Children.Add(OnboardChoice("onboardTheme", "", "Как в системе", $"Возьмёт тему Windows, сейчас там {windowsTheme}. Потом её можно сменить в настройках.", !lightPicked && !darkPicked, null, () => _onboardTheme = NetFix.Services.ThemeService.FollowSystem,
            OnboardThemePreview(Color.FromRgb(0x14, 0x14, 0x14), Color.FromRgb(0xF4, 0xF4, 0xF5), true)));
        p.Children.Add(OnboardThemeChoice("onboardTheme", NetFix.Services.ThemeService.Dark, DarkThemeHint, darkPicked, () => _onboardTheme = NetFix.Services.ThemeService.Dark));
        p.Children.Add(OnboardThemeChoice("onboardTheme", NetFix.Services.ThemeService.Light, lightHint, lightPicked, () => _onboardTheme = NetFix.Services.ThemeService.Light));

        SetOnboardFooter("Продолжить", () => ShowOnboardScreen(OnboardScreenMethod), "Назад", () => ShowOnboardScreen(OnboardScreenSafety));
    }

    private void BuildOnboardMethod(StackPanel p)
    {
        p.Children.Add(OnboardTitleText("Как установить компоненты?"));
        p.Children.Add(OnboardSubText("Можно доверить установку NetFix или использовать уже скачанные файлы."));

        p.Children.Add(OnboardChoice("onboardMethod", "LucideDownload", "Установить автоматически",
            "NetFix скачает и подготовит компоненты.", !_onboardIsManual, null, () => _onboardIsManual = false));
        p.Children.Add(OnboardChoice("onboardMethod", "LucideFolderOpen", "Указать файлы вручную",
            "Подойдёт, если Zapret и прокси уже есть на компьютере.", _onboardIsManual, null, () => _onboardIsManual = true));

        var caption = new TextBlock
        {
            FontFamily = OnboardFontText,
            FontSize = 12.5,
            Foreground = (Brush)FindResource("BrushTextSecondary"),
            HorizontalAlignment = HorizontalAlignment.Center,
            Height = 18,
            Margin = new Thickness(0, 2, 0, 0)
        };
        void SetCaption(bool manual)
        {
            string text = manual ? "На следующем шаге вы укажете файлы" : "NetFix скачает компоненты сам";
            if (caption.Text.Length == 0) { caption.Text = text; return; }
            var hide = new DoubleAnimation(0, TimeSpan.FromSeconds(0.08));
            hide.Completed += (_, _) =>
            {
                caption.Text = text;
                caption.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.12)));
            };
            caption.BeginAnimation(OpacityProperty, hide);
        }
        SetCaption(_onboardIsManual);
        foreach (var child in p.Children.OfType<RadioButton>())
            child.Checked += (_, _) => SetCaption(_onboardIsManual);
        p.Children.Add(caption);

        SetOnboardFooter("Продолжить",
            () => ShowOnboardScreen(_onboardIsManual ? OnboardScreenManualStart : OnboardScreenVersion),
            "Назад", () => ShowOnboardScreen(OnboardScreenTheme));
    }

    private void BuildOnboardVersion(StackPanel p)
    {
        p.Children.Add(OnboardTitleText("Выберите версию Zapret"));
        p.Children.Add(OnboardSubText("Версию можно сменить в настройках."));

        p.Children.Add(OnboardChoice("onboardVersion", "LucideLayers", "Zapret 2",
            "Новая версия с поддержкой Lua. Начните с неё.", _onboardZapretGeneration == ZapretPaths.GenerationV2,
            "Рекомендуется", () => _onboardZapretGeneration = ZapretPaths.GenerationV2));
        p.Children.Add(OnboardChoice("onboardVersion", "LucideHistory", "Zapret 1",
            "Запасной вариант, если Zapret 2 у вас не заработает.", _onboardZapretGeneration == ZapretPaths.GenerationV1,
            null, () => _onboardZapretGeneration = ZapretPaths.GenerationV1));

        SetOnboardFooter("Установить", () => ShowOnboardScreen(OnboardScreenInstall), "Назад", () => ShowOnboardScreen(OnboardScreenMethod));
    }

    private void BuildOnboardManualStart(StackPanel p)
    {
        p.Children.Add(OnboardTitleText("Ручная настройка"));
        p.Children.Add(OnboardSubText("Потребуется скачать два компонента, Zapret и TgWsProxy, и указать к ним путь."));
        SetOnboardFooter("Начать", () => ShowOnboardScreen(4), "Назад", () => ShowOnboardScreen(OnboardScreenMethod));
    }

    private void AddOnboardTitle(StackPanel p, string text) => p.Children.Add(OnboardTitleText(text));

    private void AddOnboardSub(StackPanel p, string text) => p.Children.Add(OnboardSubText(text));

    private void AddOnboardBtn(StackPanel p, string text, string bgHex, Action action, string foreground = "#ffffff", bool stretch = false)
    {
        bool quiet = string.Equals(bgHex, "#2e2e2e", StringComparison.OrdinalIgnoreCase);
        var button = new Button
        {
            Style = (Style)FindResource(quiet ? "TextLinkButton" : "OnboardPrimaryButton"),
            Content = text,
            MinWidth = quiet ? 0 : 240,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, quiet ? 4 : 10)
        };
        button.Click += (_, _) => action();
        p.Children.Add(button);
    }

    private sealed class OnboardStageRow
    {
        public required Border Root { get; init; }
        public required Grid IconHost { get; init; }
        public required TextBlock Title { get; init; }
        public required TextBlock Status { get; init; }
        public RotateTransform? Spin { get; set; }
    }

    private OnboardStageRow CreateOnboardStageRow(string title)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var iconHost = new Grid { Width = 20, Height = 20, VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = new Point(0.5, 0.5) };
        grid.Children.Add(iconHost);

        var text = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var titleBlock = OnboardCardTitle(title);
        titleBlock.FontSize = 14;
        var statusBlock = OnboardCardText("Ждёт", 1);
        text.Children.Add(titleBlock);
        text.Children.Add(statusBlock);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var row = new OnboardStageRow
        {
            Root = OnboardCard(grid, new Thickness(14, 12, 14, 12)),
            IconHost = iconHost,
            Title = titleBlock,
            Status = statusBlock
        };
        row.Root.CornerRadius = new CornerRadius(16);
        row.Root.Margin = new Thickness(0, 0, 0, 8);
        SetOnboardStage(row, OnboardStageState.Waiting, "Ждёт");
        return row;
    }

    private void SetOnboardStage(OnboardStageRow row, OnboardStageState state, string status)
    {
        (string key, Color color) = state switch
        {
            OnboardStageState.Active => ("LucideRotateCw", OnboardWhite),
            OnboardStageState.Done => ("LucideCircleCheck", OnboardGreen),
            OnboardStageState.Warning => ("LucideCircleAlert", OnboardYellow),
            OnboardStageState.Failed => ("LucideCircleAlert", OnboardRed),
            _ => ("LucideClock", OnboardGray)
        };

        row.IconHost.BeginAnimation(OpacityProperty, null);
        row.IconHost.Children.Clear();
        row.IconHost.Children.Add(OnboardIcon(key, 20, color));
        row.IconHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0.3, 1, TimeSpan.FromSeconds(0.2)));

        if (state == OnboardStageState.Active)
        {
            row.Spin = new RotateTransform();
            row.IconHost.RenderTransform = row.Spin;
            row.Spin.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.1)) { RepeatBehavior = RepeatBehavior.Forever, SpeedRatio = 1 });
        }
        else
        {
            row.Spin?.BeginAnimation(RotateTransform.AngleProperty, null);
            row.IconHost.RenderTransform = Transform.Identity;
            row.Spin = null;
        }

        row.Status.Text = status;
        row.Status.Foreground = state switch
        {
            OnboardStageState.Done => OnboardFrozenBrush(OnboardGreen),
            OnboardStageState.Warning => OnboardFrozenBrush(OnboardYellow),
            OnboardStageState.Failed => OnboardFrozenBrush(OnboardRed),
            _ => (Brush)FindResource("BrushTextSecondary")
        };
    }

    private static string StripOnboardLogSymbols(string message)
    {
        var chars = message.Where(c => c is not ('✅' or '❌' or '⚠' or '️')).ToArray();
        return new string(chars).Trim();
    }

    private void BuildOnboardInstall(StackPanel p)
    {
        int runId = _onboardRunId;
        bool IsAlive() => runId == _onboardRunId && _onboardCurrentScreen == OnboardScreenInstall;
        bool wantV2 = _onboardZapretGeneration == ZapretPaths.GenerationV2;

        p.Children.Add(OnboardTitleText("Устанавливаю компоненты", 16));

        const double ringSize = 148;
        const double ringThickness = 4;
        double trackDiameter = ringSize * 0.716;
        double circumferenceUnits = Math.PI * trackDiameter / ringThickness;
        var ringHost = OnboardRings(ringSize, OnboardWhite, true);
        ringHost.Margin = new Thickness(0, 0, 0, 8);
        ringHost.Children.Add(new Ellipse
        {
            Width = trackDiameter,
            Height = trackDiameter,
            Stroke = (Brush)FindResource("BrushBorder"),
            StrokeThickness = ringThickness
        });
        var ring = new Ellipse
        {
            Width = trackDiameter,
            Height = trackDiameter,
            Stroke = OnboardBrush(OnboardWhite),
            StrokeThickness = ringThickness,
            StrokeDashArray = [circumferenceUnits, circumferenceUnits],
            StrokeDashOffset = circumferenceUnits,
            StrokeDashCap = PenLineCap.Round,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new RotateTransform(-90)
        };
        ringHost.Children.Add(ring);
        var percent = new TextBlock
        {
            Text = "0 %",
            FontFamily = OnboardFontAccent,
            FontSize = 26,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("BrushTextPrimary"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        ringHost.Children.Add(percent);
        p.Children.Add(ringHost);

        var metrics = new TextBlock
        {
            Text = "Подключаюсь",
            FontFamily = OnboardFontText,
            FontSize = 13,
            Foreground = (Brush)FindResource("BrushTextSecondary"),
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            Height = 20,
            Margin = new Thickness(0, 0, 0, 14)
        };
        p.Children.Add(metrics);

        var layout = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var zapretRow = CreateOnboardStageRow(wantV2 ? "Zapret 2" : "Zapret 1");
        var proxyRow = CreateOnboardStageRow("Прокси Telegram");
        layout.Children.Add(zapretRow.Root);
        layout.Children.Add(proxyRow.Root);
        var statusHost = new Grid { Height = 144 };
        statusHost.Children.Add(layout);
        p.Children.Add(statusHost);

        var note = new TextBlock
        {
            Text = "Проверяю доступ к GitHub",
            FontFamily = OnboardFontText,
            FontSize = 12.5,
            Foreground = (Brush)FindResource("BrushTextSecondary"),
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Height = 36,
            Margin = new Thickness(0, 8, 0, 0)
        };
        p.Children.Add(note);

        var logBox = new System.Windows.Controls.RichTextBox
        {
            Background = Brushes.Transparent,
            Foreground = (Brush)FindResource("BrushTextSecondary"),
            BorderThickness = new Thickness(0),
            FontFamily = (FontFamily)FindResource("FontMono"),
            FontSize = 12,
            IsReadOnly = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        logBox.Document.PagePadding = new Thickness(12);
        var logCard = OnboardCard(logBox, new Thickness(2));
        logCard.Height = 136;
        logCard.VerticalAlignment = VerticalAlignment.Center;
        logCard.Opacity = 0;
        logCard.Visibility = Visibility.Collapsed;
        statusHost.Children.Add(logCard);

        long lastBytes = 0;
        long lastTick = Environment.TickCount64;
        long lastUi = 0;
        double speed = 0;
        void OnBytes(long done, long total)
        {
            long now = Environment.TickCount64;
            if (done < lastBytes)
            {
                lastBytes = 0;
                lastTick = now;
                speed = 0;
            }
            if (now - lastTick >= 400)
            {
                double instant = (done - lastBytes) / Math.Max(0.001, (now - lastTick) / 1000.0);
                speed = speed <= 0 ? instant : speed * 0.6 + instant * 0.4;
                lastBytes = done;
                lastTick = now;
            }
            if (now - lastUi < 150 && done != total) return;
            lastUi = now;
            double shownSpeed = speed;
            Dispatcher.BeginInvoke(() =>
            {
                if (!IsAlive()) return;
                metrics.Text = FormatOnboardTransfer(done, total, shownSpeed);
            });
        }
        AutoDownloadService.DownloadBytesChanged += OnBytes;

        var chevronTurn = new RotateTransform();
        var chevron = OnboardIcon("LucideChevronDown", 14, OnboardGray);
        chevron.Margin = new Thickness(-2, 1, 0, 0);
        chevron.VerticalAlignment = VerticalAlignment.Center;
        chevron.IsHitTestVisible = false;
        chevron.RenderTransformOrigin = new Point(0.5, 0.5);
        chevron.RenderTransform = chevronTurn;
        var details = new Button
        {
            Style = (Style)FindResource("TextLinkButton"),
            Content = "Подробнее"
        };
        var detailsRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
        detailsRow.Children.Add(details);
        detailsRow.Children.Add(chevron);
        bool logOpen = false;
        details.Click += (_, _) =>
        {
            logOpen = !logOpen;
            var shown = logOpen ? logCard : (FrameworkElement)layout;
            var hidden = logOpen ? (FrameworkElement)layout : logCard;
            details.Content = logOpen ? "Скрыть" : "Подробнее";
            var fadeOut = new DoubleAnimation(0, TimeSpan.FromSeconds(0.12)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseIn } };
            fadeOut.Completed += (_, _) =>
            {
                if (logOpen != (shown == logCard)) return;
                hidden.Visibility = Visibility.Collapsed;
                shown.Visibility = Visibility.Visible;
                var enter = new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.2)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut } };
                shown.BeginAnimation(OpacityProperty, enter);
            };
            hidden.BeginAnimation(OpacityProperty, fadeOut);
            var turn = new DoubleAnimationUsingKeyFrames();
            turn.KeyFrames.Add(new SplineDoubleKeyFrame(logOpen ? 180 : 0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.3)), PanelOpenSpline));
            chevronTurn.BeginAnimation(RotateTransform.AngleProperty, turn);
        };
        p.Children.Add(detailsRow);
        p.Children.Add(_onboardFooterButtons!);

        void AppendLog(string message)
        {
            string clean = StripOnboardLogSymbols(message);
            if (clean.Length == 0) return;
            Dispatcher.BeginInvoke(() =>
            {
                if (!IsAlive()) return;
                var para = new System.Windows.Documents.Paragraph { Margin = new Thickness(0, 1, 0, 1) };
                para.Inlines.Add(new System.Windows.Documents.Run(clean));
                logBox.Document.Blocks.Add(para);
                logBox.ScrollToEnd();
            });
        }

        void SetRing(double fraction, bool animate = true)
        {
            fraction = Math.Clamp(fraction, 0, 1);
            double offset = circumferenceUnits * (1 - fraction);
            if (animate)
            {
                ring.BeginAnimation(Shape.StrokeDashOffsetProperty, new DoubleAnimation(offset, TimeSpan.FromSeconds(0.3))
                {
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut }
                });
            }
            else
            {
                ring.BeginAnimation(Shape.StrokeDashOffsetProperty, null);
                ring.StrokeDashOffset = offset;
            }
            percent.Text = $"{(int)Math.Round(fraction * 100)} %";
        }

        SetOnboardStage(zapretRow, OnboardStageState.Active, "Скачиваю");

        Task.Run(async () =>
        {
            bool useReserve = _onboardForceReserve;
            if (!useReserve)
            {
                var availability = await GitHubAvailabilityChecker.CheckAvailabilityAsync();
                if (availability == GitHubAvailabilityResult.Available)
                {
                    AppendLog("GitHub доступен. Начинаю загрузку.");
                    Dispatcher.BeginInvoke(() => { if (IsAlive()) note.Text = "GitHub доступен"; });
                }
                else
                {
                    string reason = availability == GitHubAvailabilityResult.Timeout ? "таймаут подключения" : "блокировка или проблемы с сетью";
                    AppendLog($"GitHub недоступен ({reason}). Беру встроенную резервную копию.");
                    useReserve = true;
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (!IsAlive()) return;
                        note.Text = "GitHub недоступен, беру встроенную копию";
                    });
                }
            }

            bool installV2 = wantV2;
            bool success = await AutoDownloadService.AutoInstallAllAsync(
                message => AppendLog(message),
                progress => Dispatcher.BeginInvoke(() =>
                {
                    if (!IsAlive()) return;
                    SetRing(installV2 ? progress * 0.75 : progress);
                    if (progress < 0.5) return;
                    if (!installV2 && zapretRow.Status.Text != "Установлен")
                        SetOnboardStage(zapretRow, OnboardStageState.Done, "Установлен");
                    if (installV2 && zapretRow.Status.Text != "Устанавливаю")
                        SetOnboardStage(zapretRow, OnboardStageState.Active, "Устанавливаю");
                    if (proxyRow.Status.Text == "Ждёт")
                        SetOnboardStage(proxyRow, OnboardStageState.Active, "Скачиваю");
                }),
                error => AppendLog("Ошибка: " + error),
                preserveLists: true,
                forceReserve: useReserve);

            bool v2Installed = false;
            if (success && installV2)
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (!IsAlive()) return;
                    SetRing(0.85);
                    SetOnboardStage(proxyRow, OnboardStageState.Done, "Установлен");
                    SetOnboardStage(zapretRow, OnboardStageState.Active, "Ставлю Zapret 2");
                });
                AppendLog("Устанавливаю Zapret 2.");
                try
                {
                    ZapretRelease? latest;
                    if (useReserve && ReserveComponentProvider.ZapretMetadataFor(ZapretPaths.GenerationV2) is { } reserveV2)
                    {
                        AppendLog($"GitHub недоступен, ставлю встроенную копию Zapret 2 {reserveV2.Version}.");
                        latest = new ZapretRelease(reserveV2.Version, null, null, IsEmbedded: true);
                    }
                    else
                    {
                        var releases = await ZapretVersionService.GetAvailableAsync(forceRefresh: true, generation: ZapretPaths.GenerationV2);
                        latest = releases.Releases.FirstOrDefault(r => !r.IsEmbedded) ?? releases.Releases.FirstOrDefault();
                        if (latest is null) AppendLog(releases.Warning ?? "Релиз Zapret 2 найти не удалось. Остаётся Zapret 1.");
                    }
                    v2Installed = latest is not null
                        && await ZapretVersionService.InstallAsync(latest, pinVersion: false, message => AppendLog(message), ZapretPaths.GenerationV2)
                        && await ZapretSwitchService.SwitchAsync(ZapretPaths.GenerationV2, message => AppendLog(message));
                }
                catch (Exception ex)
                {
                    AppendLog($"Zapret 2 установить не удалось: {ex.Message}");
                }
            }

            if (success && !v2Installed && ZapretPaths.Active != ZapretPaths.GenerationV1)
            {
                try
                {
                    if (!await ZapretSwitchService.SwitchAsync(ZapretPaths.GenerationV1, message => AppendLog(message)))
                        AppendLog(ZapretSwitchService.LastError ?? "Не удалось вернуть Zapret 1");
                }
                catch (Exception ex)
                {
                    AppendLog($"Не удалось вернуть Zapret 1: {ex.Message}");
                }
            }

            AutoDownloadService.DownloadBytesChanged -= OnBytes;
            Dispatcher.BeginInvoke(() =>
            {
                if (!IsAlive()) return;
                metrics.Text = success ? "Всё скачано" : string.Empty;
                if (success)
                {
                    _settings = SettingsService.Load();
                    LoadSettingsToPanel();

                    SetRing(1);
                    ring.Stroke = OnboardBrush(OnboardGreen);
                    SetOnboardStage(proxyRow, OnboardStageState.Done, "Установлен");
                    if (wantV2 && v2Installed)
                    {
                        SetOnboardStage(zapretRow, OnboardStageState.Done, "Установлен");
                        note.Text = useReserve ? "Всё установлено из встроенной копии. Обновить можно позже в настройках" : "Всё установлено";
                    }
                    else if (wantV2)
                    {
                        zapretRow.Title.Text = "Zapret 1";
                        SetOnboardStage(zapretRow, OnboardStageState.Warning, "Установлен Zapret 1");
                        note.Text = "Zapret 2 не установился, работает Zapret 1. Повторить можно в настройках → «Zapret».";
                        note.Foreground = OnboardFrozenBrush(OnboardYellow);
                    }
                    else
                    {
                        SetOnboardStage(zapretRow, OnboardStageState.Done, "Установлен");
                        note.Text = "Всё установлено";
                    }
                    SoundService.Play(UiSound.Success);
                    SetOnboardFooter("Дальше", () => ShowOnboardScreen(OnboardScreenDone));
                    PlayOnboardEnter(_onboardFooterButtons!, 0, 6);
                }
                else
                {
                    ring.Stroke = OnboardBrush(OnboardRed);
                    var failed = proxyRow.Status.Text == "Ждёт" ? zapretRow : proxyRow;
                    SetOnboardStage(failed, OnboardStageState.Failed, "Не удалось");
                    note.Text = "Не удалось скачать компоненты. Можно попробовать ещё раз или указать файлы вручную.";
                    note.Foreground = OnboardFrozenBrush(OnboardRed);
                    SetOnboardGlow(OnboardRed);
                    SoundService.Play(UiSound.Error);
                    SetOnboardFooter("Повторить", () => ShowOnboardScreen(OnboardScreenInstall), "Указать файлы", () =>
                    {
                        _onboardIsManual = true;
                        ShowOnboardScreen(OnboardScreenManualStart);
                    });
                    PlayOnboardEnter(_onboardFooterButtons!, 0, 6);
                }
            });
        });
    }

    private static string FormatOnboardTransfer(long done, long total, double bytesPerSecond)
    {
        var ru = CultureInfo.GetCultureInfo("ru-RU");
        string amount = total > 0
            ? string.Format(ru, "{0:0.#} из {1:0.#} МБ", done / 1048576.0, total / 1048576.0)
            : string.Format(ru, "{0:0.#} МБ", done / 1048576.0);
        return bytesPerSecond > 1024
            ? string.Format(ru, "{0} · {1:0.0} МБ/с", amount, bytesPerSecond / 1048576.0)
            : amount;
    }

    private void BuildOnboardDone(StackPanel p)
    {
        var settings = SettingsService.Load();
        bool zapretOk = !string.IsNullOrEmpty(settings.ZapretPath) && File.Exists(settings.ZapretPath);
        bool proxyOk = !string.IsNullOrEmpty(settings.TgWsProxyPath) && File.Exists(settings.TgWsProxyPath);
        bool proxySkipped = !settings.EnableTgWsProxy;
        bool allOk = zapretOk && (proxyOk || proxySkipped);
        Color accent = allOk ? OnboardGreen : OnboardYellow;

        var rings = OnboardRings(148, accent, true);
        rings.Margin = new Thickness(0, 0, 0, 14);
        var badge = new Grid { Width = 72, Height = 72, HorizontalAlignment = HorizontalAlignment.Center };
        badge.Children.Add(new Ellipse { Fill = OnboardFrozenBrush(Color.FromArgb(0x1A, accent.R, accent.G, accent.B)) });
        var ringShape = new Ellipse
        {
            Stroke = OnboardFrozenBrush(accent),
            StrokeThickness = 2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Margin = new Thickness(1),
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new RotateTransform(-90)
        };
        badge.Children.Add(ringShape);
        DrawOnboardStroke(ringShape, 113, 0, 0.7);

        var tick = new Path
        {
            Data = (Geometry)FindResource("LucideCheck"),
            Width = 24,
            Height = 24,
            Stroke = OnboardFrozenBrush(accent),
            StrokeThickness = 2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        };
        DrawOnboardStroke(tick, 14, 450, 0.45);
        badge.Children.Add(new Viewbox { Width = 34, Height = 34, Child = tick });
        rings.Children.Add(badge);
        p.Children.Add(rings);

        p.Children.Add(OnboardTitleText(allOk ? "NetFix готов к запуску" : "Установка завершена частично"));
        p.Children.Add(OnboardSubText(allOk
            ? proxySkipped
                ? "На главном экране вы сможете запустить Zapret."
                : settings.TgWsProxySilentStart
                    ? "На главном экране вы сможете запустить Zapret и прокси Telegram."
                    : "Запустите обход на главном экране. Когда Telegram предложит прокси, нажмите «Подключить»."
            : "Недостающий компонент можно добавить позже в настройках.", 22));

        string zapretTitle = ZapretPaths.Active == ZapretPaths.GenerationV2 ? "Zapret 2 установлен" : "Zapret 1 установлен";
        var rows = new StackPanel();
        rows.Children.Add(CreateOnboardResultRow(zapretOk ? zapretTitle : "Zapret не найден", zapretOk));
        rows.Children.Add(CreateOnboardResultRow(
            proxySkipped ? "Прокси Telegram пропущен" : proxyOk ? "Прокси Telegram установлен" : "Прокси Telegram не найден",
            proxyOk || proxySkipped));
        p.Children.Add(rows);

        var mobile = new Button
        {
            Style = (Style)FindResource("TextLinkButton"),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 8, 0, 0),
            Content = "NetFix Mobile для Android на GitHub"
        };
        mobile.Click += (_, _) => OpenUrl("https://github.com/rupleide/NetFixMobile");
        p.Children.Add(mobile);

        SetOnboardGlow(accent);
        PulseOnboardGlow();
        SoundService.Play(allOk ? UiSound.Completion : UiSound.Error);

        SetOnboardFooter("Открыть NetFix", FinishOnboarding);
    }

    private FrameworkElement CreateOnboardResultRow(string text, bool ok)
    {
        var row = CreateOnboardStageRow(text);
        row.Status.Visibility = Visibility.Collapsed;
        SetOnboardStage(row, ok ? OnboardStageState.Done : OnboardStageState.Warning, string.Empty);
        row.Root.Padding = new Thickness(14, 10, 14, 10);
        return row.Root;
    }

    private void FinishOnboarding()
    {
        if (_onboardFinishing) return;
        _onboardFinishing = true;
        _onboardRunId++;
        SettingsService.MarkOnboarded();
        _settings = SettingsService.Load();
        _settings.Zapret2OfferShown = true;
        SettingsService.Save(_settings);
        string chosenTheme = NetFix.Services.ThemeService.Resolve(_onboardTheme ?? _settings.Theme);
        if (chosenTheme != _settings.Theme)
        {
            _settings = SettingsService.Load();
            _settings.Theme = chosenTheme;
            SettingsService.Save(_settings);
            if (chosenTheme != NetFix.Services.ThemeService.Current)
            {
                RestartApp();
                return;
            }
        }
        if (_onboardContentHost?.Content is FrameworkElement current) current.IsHitTestVisible = false;

        var spline = new KeySpline(0.4, 0, 0.2, 1);
        var length = TimeSpan.FromMilliseconds(420);

        void Fade(UIElement element, double delayMs, double seconds)
        {
            var anim = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(delayMs) };
            anim.KeyFrames.Add(new SplineDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(seconds)), spline));
            element.BeginAnimation(OpacityProperty, anim);
        }

        if (_onboardContentHost?.Content is StackPanel stack)
        {
            int count = stack.Children.Count;
            for (int i = 0; i < count; i++)
            {
                if (stack.Children[i] is not FrameworkElement element) continue;
                double spread = i - (count - 1) / 2.0;
                double delay = Math.Abs(spread) * 28;
                var shift = new TranslateTransform();
                var scale = new ScaleTransform(1, 1);
                element.RenderTransformOrigin = new Point(0.5, 0.5);
                element.RenderTransform = new TransformGroup { Children = { scale, shift } };
                var move = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(delay) };
                move.KeyFrames.Add(new SplineDoubleKeyFrame(spread * 16, KeyTime.FromTimeSpan(length), spline));
                shift.BeginAnimation(TranslateTransform.YProperty, move);
                var shrink = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(delay) };
                shrink.KeyFrames.Add(new SplineDoubleKeyFrame(element is Grid ? 1.22 : 0.95, KeyTime.FromTimeSpan(length), spline));
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, shrink);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, shrink);
                Fade(element, delay, 0.38);
            }
        }
        if (_onboardDots is not null) Fade(_onboardDots, 0, 0.3);
        if (_onboardGlow is not null)
        {
            Fade(_onboardGlow, 0, 0.6);
            if (_onboardGlowScale is not null)
            {
                var swell = new DoubleAnimationUsingKeyFrames();
                swell.KeyFrames.Add(new SplineDoubleKeyFrame(1.3, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.6)), spline));
                _onboardGlowScale.BeginAnimation(ScaleTransform.ScaleXProperty, swell);
                _onboardGlowScale.BeginAnimation(ScaleTransform.ScaleYProperty, swell);
            }
        }

        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(380) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            SetOnboardBackgroundPaused(false);
            _isEntranceAnimating = false;
            PlayEpicMainEntranceAnimation(0);
            OnboardLayer.IsHitTestVisible = false;
            var reveal = new DoubleAnimationUsingKeyFrames();
            reveal.KeyFrames.Add(new SplineDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(650)), new KeySpline(0.32, 0.72, 0, 1)));
            reveal.Completed += (_, _) =>
            {
                OnboardLayer.BeginAnimation(OpacityProperty, null);
                OnboardLayer.ClipToBounds = true;
                OnboardLayer.Visibility = Visibility.Collapsed;
                OnboardLayer.Opacity = 1;
                OnboardLayer.IsHitTestVisible = true;
                OnboardContent.Content = null;
                _onboardRootGrid = null;
                _onboardContentHost = null;
                _onboardCurrentScreen = -1;
                _onboardFinishing = false;
            };
            OnboardLayer.BeginAnimation(OpacityProperty, reveal);
        };
        timer.Start();
    }
}
