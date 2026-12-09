using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NetFix.Services;

using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace NetFix.Controls;

public sealed class SnowCap : FrameworkElement
{
    private const double CardTop = 12;
    private const double SampleStep = 1.5;
    private const double IntroSeconds = 0.75;
    private const double IntroStaggerMs = 90;

    private static event Action<TimeSpan>? IntroRequested;

    public static void PlayIntro(TimeSpan delay) => IntroRequested?.Invoke(delay);

    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(
        nameof(CornerRadius), typeof(double), typeof(SnowCap),
        new FrameworkPropertyMetadata(20.0, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SnowCap)d)._geometry = null));

    private static readonly bool Light = ThemeService.IsLight;

    private static readonly Brush Fill = Freeze(new LinearGradientBrush(
        [
            new GradientStop(Color.FromRgb(0xFF, 0xFF, 0xFF), 0),
            new GradientStop(Light ? Color.FromRgb(0xF3, 0xF7, 0xFF) : Color.FromRgb(0xF1, 0xF5, 0xFC), 0.45),
            new GradientStop(Light ? Color.FromRgb(0xD6, 0xE2, 0xF6) : Color.FromRgb(0xC3, 0xD0, 0xE4), 1)
        ],
        new Point(0, 0), new Point(0, 1)));

    private static readonly Brush Shadow = Freeze(new SolidColorBrush(Light ? Color.FromArgb(0x30, 0x47, 0x5C, 0x8A) : Color.FromArgb(0x50, 0x00, 0x00, 0x00)));
    private static readonly Pen? Rim = Light ? Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromRgb(0xC7, 0xD2, 0xFE))), 0.8)) : null;
    private static readonly Pen Highlight = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF))), 1));
    private static readonly Pen Fluff = Freeze(new Pen(Freeze(new SolidColorBrush(Light ? Color.FromArgb(0x55, 0xE8, 0xF0, 0xFF) : Color.FromArgb(0x48, 0xFF, 0xFF, 0xFF))), 2.2) { LineJoin = PenLineJoin.Round });
    private static readonly Transform ShadowShift = Freeze(new TranslateTransform(0, 1.6));

    private Geometry? _geometry;
    private Geometry? _ridge;
    private double _builtWidth;

    public SnowCap()
    {
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
        Loaded += (_, _) =>
        {
            IntroRequested -= OnIntroRequested;
            IntroRequested += OnIntroRequested;
        };
        Unloaded += (_, _) => IntroRequested -= OnIntroRequested;
    }

    private void OnIntroRequested(TimeSpan delay)
    {
        if (!IsVisible || ActualHeight <= 0) return;

        double order = 0;
        if (Window.GetWindow(this) is { } window)
            order = TranslatePoint(new Point(0, 0), window).X / Math.Max(1, window.ActualWidth) * 4 + TranslatePoint(new Point(0, 0), window).Y / Math.Max(1, window.ActualHeight) * 2;

        var begin = delay + TimeSpan.FromMilliseconds(order * IntroStaggerMs);
        var length = TimeSpan.FromSeconds(IntroSeconds);
        var scale = new ScaleTransform(0.55, 0);
        RenderTransformOrigin = new Point(0.5, CardTop / ActualHeight);
        RenderTransform = scale;
        Opacity = 0;

        var settle = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.6 };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.55, 1, length) { BeginTime = begin, EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut } });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0, 1, length) { BeginTime = begin, EasingFunction = settle });
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromSeconds(IntroSeconds * 0.5)) { BeginTime = begin };
        fade.Completed += (_, _) =>
        {
            BeginAnimation(OpacityProperty, null);
            Opacity = 1;
        };
        BeginAnimation(OpacityProperty, fade);
    }

    public double CornerRadius
    {
        get => (double)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth;
        if (width < 60 || ActualHeight <= CardTop) return;

        if (_geometry is null || Math.Abs(_builtWidth - width) > 0.5)
        {
            (_geometry, _ridge) = Build(width, CornerRadius);
            _builtWidth = width;
        }

        dc.PushTransform(ShadowShift);
        dc.DrawGeometry(Shadow, null, _geometry);
        dc.Pop();
        dc.DrawGeometry(null, Fluff, _geometry);
        dc.DrawGeometry(Fill, Rim, _geometry);
        dc.DrawGeometry(null, Highlight, _ridge);
    }

    private static (Geometry Cap, Geometry Ridge) Build(double width, double radius)
    {
        var random = new Random((int)width * 7919 + (int)radius);
        double p1 = random.NextDouble() * Math.Tau;
        double p2 = random.NextDouble() * Math.Tau;
        double p3 = random.NextDouble() * Math.Tau;

        var topBumps = RandomBumps(random, width, 7, 15, 0.3, 1.1);
        var bottomBumps = RandomBumps(random, width, 9, 20, 0.2, 0.9);

        double start = 0.6;
        double end = width - 0.6;
        int count = (int)Math.Ceiling((end - start) / SampleStep);
        var top = new Point[count + 1];
        var bottom = new Point[count + 1];

        for (int i = 0; i <= count; i++)
        {
            double x = Math.Min(start + i * SampleStep, end);
            double edge = CardEdge(x, width, radius);
            double fromSide = Math.Min(x, width - x);
            double taper = Math.Clamp(fromSide / (radius * 0.9), 0.22, 1);
            taper = taper * taper * (3 - 2 * taper);

            double height = (2.9 + 1.1 * Math.Sin(x / 27 + p1) + 0.35 * Math.Sin(x / 11.3 + p2) + Bumps(x, topBumps)) * taper;
            double depth = 2 + 0.45 * Math.Sin(x / 17 + p3) + 0.3 * Math.Sin(x / 7.1 + p1) + Bumps(x, bottomBumps);
            depth *= taper;

            top[i] = new Point(x, edge - height);
            bottom[i] = new Point(x, edge + depth);
        }

        var cap = new StreamGeometry();
        using (var context = cap.Open())
        {
            context.BeginFigure(top[0], true, true);
            context.PolyLineTo(top[1..], true, true);
            Array.Reverse(bottom);
            context.PolyLineTo(bottom, true, true);
        }
        cap.Freeze();

        int ridgeStart = (int)(radius * 0.6 / SampleStep);
        int ridgeEnd = count - ridgeStart;
        var ridge = new StreamGeometry();
        if (ridgeEnd > ridgeStart + 2)
        {
            using var context = ridge.Open();
            var first = top[ridgeStart];
            context.BeginFigure(new Point(first.X, first.Y + 0.9), false, false);
            for (int i = ridgeStart + 1; i <= ridgeEnd; i++)
                context.LineTo(new Point(top[i].X, top[i].Y + 0.9), true, true);
        }
        ridge.Freeze();
        return (cap, ridge);
    }

    private static (double Center, double HalfWidth, double Height)[] RandomBumps(Random random, double width, double minWidth, double maxWidth, double minHeight, double maxHeight)
    {
        var bumps = new List<(double, double, double)>();
        double x = random.NextDouble() * minWidth;
        while (x < width)
        {
            double span = minWidth + random.NextDouble() * (maxWidth - minWidth);
            bumps.Add((x + span / 2, span / 2, minHeight + random.NextDouble() * (maxHeight - minHeight)));
            x += span * (0.55 + random.NextDouble() * 0.5);
        }
        return [.. bumps];
    }

    private static double Bumps(double x, (double Center, double HalfWidth, double Height)[] bumps)
    {
        double sum = 0;
        for (int i = 0; i < bumps.Length; i++)
        {
            double t = (x - bumps[i].Center) / bumps[i].HalfWidth;
            if (t is > -1 and < 1) sum += bumps[i].Height * 0.5 * (1 + Math.Cos(Math.PI * t));
        }
        return sum;
    }

    private static double CardEdge(double x, double width, double radius)
    {
        double fromSide = Math.Min(x, width - x);
        if (fromSide >= radius) return CardTop;
        double dx = radius - fromSide;
        return CardTop + radius - Math.Sqrt(Math.Max(0, radius * radius - dx * dx));
    }

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
