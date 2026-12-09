using System.Diagnostics;
using System.Windows;
using System.Windows.Media;

using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace NetFix.Controls;

public sealed class NewYearLayer : FrameworkElement
{
    private const double MaxDelta = 0.05;
    private static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(16);
    private const double FadeSeconds = 0.6;
    private const double GarlandDropSeconds = 0.9;
    private const double GarlandDropHeight = 34;
    private const double BulbWaveStart = 0.45;
    private const double BulbWaveSpan = 1.1;
    private const double BulbPopSeconds = 0.32;
    private const double OrnamentStart = 0.7;
    private const double OrnamentStagger = 0.18;
    private const double OrnamentDropSeconds = 1.1;
    private const double OrnamentKick = 0.5;
    private const double FlakeIntroSpan = 1.6;
    private const double FlakePopSeconds = 0.5;
    private const double IntroSeconds = 4;
    private const double WindStrength = 22;
    private const double WireTop = 3;
    private const double BulbSpacing = 44;
    private const double SegmentWidth = 130;
    private const int Levels = 8;
    private const int BaseFlakes = 90;
    private const double BaseArea = 900.0 * 700.0;

    private struct Flake
    {
        public float X;
        public float Y;
        public float Speed;
        public float Radius;
        public float Phase;
        public float Amplitude;
        public float Frequency;
        public byte Layer;
    }

    private struct Bulb
    {
        public float X;
        public float Y;
        public float Phase;
        public int Color;
        public int Index;
    }

    private struct Ornament
    {
        public float PivotX;
        public float PivotY;
        public float Length;
        public float Radius;
        public float Period;
        public float Phase;
        public float Amplitude;
        public int Color;
    }

    private static readonly bool Light = Services.ThemeService.IsLight;

    private static readonly Color[] BulbColors =
    [
        Color.FromRgb(0xEF, 0x44, 0x44),
        Color.FromRgb(0x22, 0xC5, 0x5E),
        Color.FromRgb(0xEA, 0xB3, 0x08),
        Color.FromRgb(0x3B, 0x82, 0xF6)
    ];

    private static readonly Color[] OrnamentColors =
    [
        Color.FromRgb(0xDC, 0x26, 0x26),
        Color.FromRgb(0xEA, 0xB3, 0x08),
        Color.FromRgb(0x3B, 0x82, 0xF6),
        Light ? Color.FromRgb(0x94, 0xA3, 0xB8) : Color.FromRgb(0xCB, 0xD5, 0xE1)
    ];

    private static readonly Color[] FlakeColors = Light
        ? [Color.FromRgb(0x9D, 0xB6, 0xF2), Color.FromRgb(0x7F, 0xA2, 0xF0), Color.FromRgb(0x60, 0xA5, 0xFA)]
        : [Color.FromRgb(0xE4, 0xEE, 0xFF), Color.FromRgb(0xEE, 0xF4, 0xFF), Color.FromRgb(0xFF, 0xFF, 0xFF)];

    private static readonly double[] FlakeAlphas = Light ? [0.75, 0.85, 0.92] : [0.55, 0.8, 0.95];

    private static readonly Brush[] FlakeBrushes = BuildFlakeBrushes();
    private static readonly Pen? FlakeRim = Light ? Frozen(new Pen(new SolidColorBrush(Color.FromArgb(0x48, 0x4F, 0x6F, 0xB8)), 0.6)) : null;

    private static readonly Brush[] GlowBrushes = BuildGlowBrushes();
    private static readonly Brush[] BodyBrushes = BuildBodyBrushes();
    private static readonly Brush SocketBrush = Frozen(new SolidColorBrush(Light ? Color.FromRgb(0x3F, 0x3F, 0x46) : Color.FromRgb(0x2A, 0x2A, 0x30)));
    private static readonly Brush JointHighlight = Frozen(new SolidColorBrush(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF)));
    private static readonly Pen WirePen = Frozen(new Pen(
        Frozen(new SolidColorBrush(Light ? Color.FromRgb(0x52, 0x52, 0x5B) : Color.FromRgb(0x3F, 0x3F, 0x46))), 1.4)
    { LineJoin = PenLineJoin.Round });

    private static readonly Brush[] BallBrushes = BuildBallBrushes();
    private static readonly Brush BallHighlight = Frozen(new RadialGradientBrush(
        [new GradientStop(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF), 0), new GradientStop(Color.FromArgb(0, 0xFF, 0xFF, 0xFF), 1)]));
    private static readonly Pen? BallRim = Light ? Frozen(new Pen(new SolidColorBrush(Color.FromArgb(0x38, 0, 0, 0)), 0.7)) : null;
    private static readonly Pen ThreadPen = Frozen(new Pen(
        Frozen(new SolidColorBrush(Light ? Color.FromRgb(0x71, 0x71, 0x7A) : Color.FromRgb(0xA1, 0xA1, 0xAA))), 0.8));
    private static readonly Pen CapPen = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromRgb(0xCA, 0x8A, 0x04))), 5)
    {
        StartLineCap = PenLineCap.Flat,
        EndLineCap = PenLineCap.Flat
    });

    internal static readonly Brush CapFill = Frozen(new LinearGradientBrush(
    [
        new GradientStop(Light ? Color.FromRgb(0xFF, 0xFF, 0xFF) : Color.FromArgb(0xF6, 0xFF, 0xFF, 0xFF), 0),
        new GradientStop(Light ? Color.FromRgb(0xEA, 0xF1, 0xFF) : Color.FromArgb(0xD8, 0xE8, 0xF1, 0xFF), 0.52),
        new GradientStop(Light ? Color.FromArgb(0x00, 0xDB, 0xE7, 0xFB) : Color.FromArgb(0x00, 0xC9, 0xD8, 0xF0), 1)
    ],
        new Point(0, 0), new Point(0, 1)));
    internal static readonly Brush CapSparkle = Frozen(new SolidColorBrush(Light ? Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0xE0, 0xFF, 0xFF, 0xFF)));
    internal static readonly Pen? CapRim = Light ? Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0xC7, 0xD2, 0xFE)), 0.9)) : null;
    internal static readonly Brush CapShadow = Frozen(new SolidColorBrush(Light ? Color.FromArgb(0x00, 0x7C, 0x93, 0xCC) : Color.FromArgb(0x00, 0, 0, 0)));
    internal static readonly Transform CapShadowShift = Frozen(new TranslateTransform(0, 1.5));

    private readonly Random _random = new(20261231);
    private readonly List<Rect> _capRects = [];
    private readonly List<Geometry> _capGeometries = [];
    private readonly List<Geometry> _sparkleGeometries = [];
    private Rect[] _capSnapshot = [];
    private Flake[] _flakes = [];
    private Bulb[] _bulbs = [];
    private Ornament[] _ornaments = [];
    private Geometry? _wire;
    private double _segmentWidth = SegmentWidth;
    private double _sag = 8;
    private double _time;
    private double _wind;
    private double _fade;
    private double _target;
    private long _lastTimestamp;
    private double _introStart = double.NegativeInfinity;
    private System.Windows.Threading.DispatcherTimer? _frameTimer;
    private bool _renderingHooked;
    private bool _smoothFrames;
    private bool _running;
    private bool _reduced;
    private bool _loaded;
    private Window? _window;

    public NewYearLayer()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        Visibility = Visibility.Collapsed;
        Opacity = 0;
        Loaded += (_, _) => Attach();
        Unloaded += (_, _) => Detach();
        SizeChanged += (_, _) => Rebuild();
        IsVisibleChanged += (_, _) => UpdateTicking();
    }

    public IList<Rect> SnowCapRects => _capRects;

    public bool Running
    {
        get => _running;
        set
        {
            if (_running == value) return;
            _running = value;
            if (value)
            {
                _target = 1;
                Visibility = Visibility.Visible;
            }
            else
            {
                _target = 0;
                if (!_renderingHooked) Hide();
            }
            UpdateTicking();
        }
    }

    public bool Reduced
    {
        get => _reduced;
        set
        {
            if (_reduced == value) return;
            _reduced = value;
            EnsureFlakes();
            InvalidateVisual();
        }
    }

    public void PlayIntro(TimeSpan delay)
    {
        _introStart = _time + delay.TotalSeconds;
        SyncFrameSource();
        InvalidateVisual();
    }

    private bool IntroActive => _time - _introStart < IntroSeconds;

    private double IntroProgress(double offset, double duration) =>
        Math.Clamp((_time - _introStart - offset) / duration, 0, 1);

    private static double EaseOutBack(double t, double amplitude = 1.6)
    {
        double u = t - 1;
        return 1 + (amplitude + 1) * u * u * u + amplitude * u * u;
    }

    private static double EaseOutCubic(double t)
    {
        double u = 1 - t;
        return 1 - u * u * u;
    }

    private static T Frozen<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t),
        (byte)(a.G + (b.G - a.G) * t),
        (byte)(a.B + (b.B - a.B) * t));

    private static Brush[] BuildFlakeBrushes()
    {
        var brushes = new Brush[FlakeColors.Length];
        for (int i = 0; i < brushes.Length; i++)
        {
            Color c = FlakeColors[i];
            double a = FlakeAlphas[i];
            brushes[i] = Frozen(new RadialGradientBrush(
            [
                new GradientStop(Color.FromArgb((byte)(255 * a), c.R, c.G, c.B), 0),
                new GradientStop(Color.FromArgb((byte)(255 * a * 0.82), c.R, c.G, c.B), 0.55),
                new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1)
            ]));
        }
        return brushes;
    }

    private static Brush[] BuildGlowBrushes()
    {
        var brushes = new Brush[BulbColors.Length * Levels];
        for (int color = 0; color < BulbColors.Length; color++)
        {
            Color c = BulbColors[color];
            for (int level = 0; level < Levels; level++)
            {
                double l = level / (double)(Levels - 1);
                double alpha = Light ? 0.06 + 0.42 * l : 0.08 + 0.62 * l;
                brushes[color * Levels + level] = Frozen(new RadialGradientBrush(
                [
                    new GradientStop(Color.FromArgb((byte)(255 * alpha), c.R, c.G, c.B), 0),
                    new GradientStop(Color.FromArgb((byte)(255 * alpha * 0.35), c.R, c.G, c.B), 0.45),
                    new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1)
                ]));
            }
        }
        return brushes;
    }

    private static Brush[] BuildBodyBrushes()
    {
        var brushes = new Brush[BulbColors.Length * Levels];
        Color dim = Light ? Color.FromRgb(0x71, 0x71, 0x7A) : Color.FromRgb(0x18, 0x18, 0x1B);
        for (int color = 0; color < BulbColors.Length; color++)
        {
            Color c = BulbColors[color];
            for (int level = 0; level < Levels; level++)
            {
                double l = level / (double)(Levels - 1);
                Color baseColor = Mix(dim, c, 0.45 + 0.55 * l);
                Color bright = Mix(baseColor, Color.FromRgb(0xFF, 0xFF, 0xFF), 0.55 * l);
                brushes[color * Levels + level] = Frozen(new RadialGradientBrush(
                    [new GradientStop(bright, 0), new GradientStop(baseColor, 1)])
                {
                    GradientOrigin = new Point(0.4, 0.3)
                });
            }
        }
        return brushes;
    }

    private static Brush[] BuildBallBrushes()
    {
        var brushes = new Brush[OrnamentColors.Length];
        for (int i = 0; i < brushes.Length; i++)
        {
            Color c = OrnamentColors[i];
            brushes[i] = Frozen(new RadialGradientBrush(
            [
                new GradientStop(Mix(c, Color.FromRgb(0xFF, 0xFF, 0xFF), 0.45), 0),
                new GradientStop(c, 0.5),
                new GradientStop(Mix(c, Color.FromRgb(0, 0, 0), 0.42), 1)
            ])
            {
                Center = new Point(0.5, 0.5),
                GradientOrigin = new Point(0.35, 0.3),
                RadiusX = 0.62,
                RadiusY = 0.62
            });
        }
        return brushes;
    }

    private void Attach()
    {
        Detach();
        _loaded = true;
        _window = Window.GetWindow(this);
        if (_window is not null)
        {
            _window.Activated += OnWindowStateChanged;
            _window.Deactivated += OnWindowStateChanged;
            _window.StateChanged += OnWindowStateChanged;
        }
        Rebuild();
        UpdateTicking();
    }

    private void Detach()
    {
        _loaded = false;
        StopRendering();
        if (_window is null) return;
        _window.Activated -= OnWindowStateChanged;
        _window.Deactivated -= OnWindowStateChanged;
        _window.StateChanged -= OnWindowStateChanged;
        _window = null;
    }

    private void OnWindowStateChanged(object? sender, EventArgs e) => UpdateTicking();

    private bool ShouldTick =>
        _loaded
        && (_target > 0 || _fade > 0)
        && IsVisible
        && (_window is null || (_window.IsActive && _window.WindowState != WindowState.Minimized));

    private void UpdateTicking()
    {
        if (ShouldTick) StartRendering();
        else StopRendering();
    }

    private void StartRendering()
    {
        if (_renderingHooked) return;
        _renderingHooked = true;
        _lastTimestamp = Stopwatch.GetTimestamp();
        SyncFrameSource();
    }

    private void StopRendering()
    {
        if (!_renderingHooked) return;
        _renderingHooked = false;
        _frameTimer?.Stop();
        if (_smoothFrames) CompositionTarget.Rendering -= OnFrame;
        _smoothFrames = false;
    }

    private bool NeedsSmoothFrames => IntroActive || _fade != _target;

    private void SyncFrameSource()
    {
        if (!_renderingHooked) return;
        bool smooth = NeedsSmoothFrames;
        _frameTimer ??= CreateFrameTimer();
        if (smooth == _smoothFrames && (smooth || _frameTimer.IsEnabled)) return;

        if (smooth)
        {
            _frameTimer.Stop();
            CompositionTarget.Rendering += OnFrame;
        }
        else
        {
            if (_smoothFrames) CompositionTarget.Rendering -= OnFrame;
            _frameTimer.Start();
        }
        _smoothFrames = smooth;
    }

    private void Hide()
    {
        _fade = 0;
        Opacity = 0;
        Visibility = Visibility.Collapsed;
    }

    private System.Windows.Threading.DispatcherTimer CreateFrameTimer()
    {
        var timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Render) { Interval = FrameInterval };
        timer.Tick += OnFrame;
        return timer;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        long now = Stopwatch.GetTimestamp();
        double elapsed = (now - _lastTimestamp) / (double)Stopwatch.Frequency;
        _lastTimestamp = now;
        double dt = Math.Min(elapsed, MaxDelta);

        _time += dt;
        UpdateFade(dt);
        if (_target <= 0 && _fade <= 0)
        {
            StopRendering();
            Hide();
            return;
        }

        if (_smoothFrames != NeedsSmoothFrames) SyncFrameSource();
        _wind = Math.Sin(_time * 0.11) * 0.6 + Math.Sin(_time * 0.27 + 1.3) * 0.4;
        StepFlakes((float)dt);
        InvalidateVisual();
    }

    private void UpdateFade(double dt)
    {
        double step = dt / FadeSeconds;
        _fade = _fade < _target ? Math.Min(_target, _fade + step) : Math.Max(_target, _fade - step);
        Opacity = _fade * _fade * (3 - 2 * _fade);
    }

    private void StepFlakes(float dt)
    {
        double width = ActualWidth;
        double height = ActualHeight;
        if (width <= 0 || height <= 0) return;

        for (int i = 0; i < _flakes.Length; i++)
        {
            ref Flake flake = ref _flakes[i];
            float depth = 0.5f + flake.Layer * 0.5f;
            flake.Y += flake.Speed * dt;
            flake.X += (float)(_wind * WindStrength * depth * dt);

            if (flake.Y > height + flake.Radius * 2)
            {
                flake.Y = -flake.Radius * 2;
                flake.X = (float)(_random.NextDouble() * width);
            }
            if (flake.X < -24) flake.X += (float)width + 48;
            else if (flake.X > width + 24) flake.X -= (float)width + 48;
        }
    }

    private int TargetFlakeCount()
    {
        double area = Math.Max(1, ActualWidth * ActualHeight);
        int count = (int)Math.Clamp(BaseFlakes * area / BaseArea, 70, 110);
        return _reduced ? Math.Max(20, count / 3) : count;
    }

    private void EnsureFlakes()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0)
        {
            _flakes = [];
            return;
        }

        int count = TargetFlakeCount();
        int previous = _flakes.Length;
        if (previous != count) Array.Resize(ref _flakes, count);

        for (int i = 0; i < count; i++)
        {
            bool created = i >= previous;
            if (created) _flakes[i] = NewFlake(i, true);
            else if (_flakes[i].X > ActualWidth + 24 || _flakes[i].Y > ActualHeight + 8)
                _flakes[i] = NewFlake(i, true);
        }
    }

    private Flake NewFlake(int index, bool anywhere)
    {
        double roll = (index * 0.6180339887) % 1.0;
        byte layer = (byte)(roll < 0.5 ? 0 : roll < 0.82 ? 1 : 2);
        double radius = layer switch
        {
            0 => 1.2 + _random.NextDouble() * 0.6,
            1 => 2.0 + _random.NextDouble() * 0.8,
            _ => 3.4 + _random.NextDouble() * 1.1
        };
        double speed = layer switch
        {
            0 => 18 + _random.NextDouble() * 12,
            1 => 35 + _random.NextDouble() * 15,
            _ => 60 + _random.NextDouble() * 25
        };

        return new Flake
        {
            X = (float)(_random.NextDouble() * ActualWidth),
            Y = anywhere ? (float)(_random.NextDouble() * ActualHeight) : -(float)radius * 2,
            Speed = (float)speed,
            Radius = (float)radius,
            Phase = (float)(_random.NextDouble() * Math.PI * 2),
            Amplitude = (float)(6 + _random.NextDouble() * 12),
            Frequency = (float)(0.35 + _random.NextDouble() * 0.6),
            Layer = layer
        };
    }

    private void Rebuild()
    {
        EnsureFlakes();
        BuildGarland();
        InvalidateVisual();
    }

    private double WireY(double x)
    {
        int segment = Math.Clamp((int)(x / _segmentWidth), 0, Math.Max(0, (int)Math.Round(ActualWidth / _segmentWidth) - 1));
        double t = Math.Clamp((x - segment * _segmentWidth) / _segmentWidth, 0, 1);
        return WireTop + 4 * _sag * t * (1 - t);
    }

    private void BuildGarland()
    {
        double width = ActualWidth;
        if (width <= 0 || ActualHeight <= 0)
        {
            _wire = null;
            _bulbs = [];
            _ornaments = [];
            return;
        }

        int segments = Math.Max(2, (int)Math.Round(width / SegmentWidth));
        _segmentWidth = width / segments;
        _sag = Math.Clamp(width * 0.011, 6, 10);

        var geometry = new StreamGeometry();
        using (StreamGeometryContext context = geometry.Open())
        {
            context.BeginFigure(new Point(0, WireTop), false, false);
            for (int i = 0; i < segments; i++)
            {
                double x0 = i * _segmentWidth;
                double x1 = x0 + _segmentWidth;
                context.QuadraticBezierTo(new Point((x0 + x1) / 2, WireTop + 2 * _sag), new Point(x1, WireTop), true, true);
            }
        }
        geometry.Freeze();
        _wire = geometry;

        var bulbs = new List<Bulb>();
        int perSegment = Math.Max(2, (int)Math.Round(_segmentWidth / BulbSpacing));
        int index = 0;
        for (int s = 0; s < segments; s++)
        {
            for (int k = 0; k < perSegment; k++)
            {
                double t = (k + 0.5) / perSegment;
                bulbs.Add(new Bulb
                {
                    X = (float)(s * _segmentWidth + t * _segmentWidth),
                    Y = (float)(WireTop + 4 * _sag * t * (1 - t)),
                    Phase = (float)(index * 1.7 % (Math.PI * 2)),
                    Color = index % BulbColors.Length,
                    Index = index
                });
                index++;
            }
        }
        _bulbs = bulbs.ToArray();

        float[] fractions = [0.16f, 0.4f, 0.66f, 0.88f];
        float[] lengths = [46, 70, 52, 80];
        float[] radii = [13, 11, 14, 12];
        float[] periods = [3.4f, 2.7f, 4.1f, 3.1f];
        float[] amplitudes = [0.13f, 0.1f, 0.15f, 0.11f];
        int[] colors = [0, 1, 2, 3];
        int count = width < 400 ? 2 : fractions.Length;
        var ornaments = new Ornament[count];
        for (int i = 0; i < count; i++)
        {
            double x = fractions[i] * width;
            ornaments[i] = new Ornament
            {
                PivotX = (float)x,
                PivotY = (float)WireY(x),
                Length = lengths[i],
                Radius = radii[i],
                Period = periods[i],
                Phase = i * 1.9f,
                Amplitude = amplitudes[i],
                Color = colors[i]
            };
        }
        _ornaments = ornaments;
    }

    private bool CapsChanged()
    {
        if (_capSnapshot.Length != _capRects.Count) return true;
        for (int i = 0; i < _capSnapshot.Length; i++)
            if (_capSnapshot[i] != _capRects[i]) return true;
        return false;
    }

    private void RebuildCaps()
    {
        _capSnapshot = _capRects.ToArray();
        _capGeometries.Clear();
        _sparkleGeometries.Clear();
        for (int i = 0; i < _capSnapshot.Length; i++)
        {
            Geometry? cap = BuildCap(_capSnapshot[i], i);
            if (cap is null) continue;
            _capGeometries.Add(cap);
            Geometry? sparkles = BuildSparkles(_capSnapshot[i], i);
            if (sparkles is not null) _sparkleGeometries.Add(sparkles);
        }
    }

    internal static Geometry? BuildCap(Rect rect, int index)
    {
        double left = rect.Left + 14;
        double right = rect.Right - 14;
        double span = right - left;
        if (span < 24 || rect.Width <= 0) return null;

        var random = new Random(index * 7919 + (int)rect.Left * 31 + (int)rect.Top);
        double baseY = rect.Top + 1.5;
        const double depth = 6;
        double taperLength = Math.Min(40, span / 2);

        var geometry = new StreamGeometry();
        using (StreamGeometryContext context = geometry.Open())
        {
            context.BeginFigure(new Point(left, baseY), true, true);
            double x = left;
            while (x < right - 0.5)
            {
                double width = 13 + random.NextDouble() * 12;
                if (right - x - width < 10) width = right - x;
                double center = x + width / 2;
                double edge = Math.Min(center - left, right - center) / taperLength;
                double taper = edge >= 1 ? 1 : edge * edge * (3 - 2 * edge);
                double height = (2.2 + 3.6 * random.NextDouble()) * Math.Max(taper, 0.18);
                context.ArcTo(new Point(x + width, baseY), new System.Windows.Size(width / 2, height), 0, false, SweepDirection.Clockwise, true, true);
                x += width;
            }
            context.LineTo(new Point(right, baseY + depth), false, false);
            context.LineTo(new Point(left, baseY + depth), false, false);
        }
        geometry.Freeze();
        return geometry;
    }

    internal static Geometry? BuildSparkles(Rect rect, int index) => null;

    protected override void OnRender(DrawingContext dc)
    {
        if (_fade <= 0 || ActualWidth <= 0 || ActualHeight <= 0) return;

        DrawCaps(dc);
        DrawGarland(dc);
        DrawOrnaments(dc);
        DrawFlakes(dc);
    }

    private void DrawCaps(DrawingContext dc)
    {
        if (CapsChanged()) RebuildCaps();
        for (int i = 0; i < _capGeometries.Count; i++)
        {
            Geometry cap = _capGeometries[i];
            dc.PushTransform(CapShadowShift);
            dc.DrawGeometry(CapShadow, null, cap);
            dc.Pop();
            dc.DrawGeometry(CapFill, CapRim, cap);
        }
        for (int i = 0; i < _sparkleGeometries.Count; i++)
            dc.DrawGeometry(CapSparkle, null, _sparkleGeometries[i]);
    }

    private void DrawGarland(DrawingContext dc)
    {
        if (_wire is null) return;
        bool intro = IntroActive;
        double drop = intro ? (1 - EaseOutBack(IntroProgress(0, GarlandDropSeconds), 1.2)) * GarlandDropHeight : 0;
        if (drop != 0) dc.PushTransform(new TranslateTransform(0, -drop));
        DrawGarlandBody(dc, intro);
        if (drop != 0) dc.Pop();
    }

    private void DrawGarlandBody(DrawingContext dc, bool intro)
    {
        dc.DrawGeometry(null, WirePen, _wire);
        int joints = (int)Math.Round(ActualWidth / _segmentWidth);
        for (int j = 1; j < joints; j++)
        {
            var joint = new Point(j * _segmentWidth, WireTop);
            dc.DrawEllipse(SocketBrush, null, joint, 2.6, 2.6);
            dc.DrawEllipse(JointHighlight, null, new Point(joint.X - 0.7, joint.Y - 0.8), 0.9, 0.9);
        }

        double chaseMix = Math.Clamp(0.5 + 0.9 * Math.Sin(_time * 0.22), 0, 1);
        double glowRadius = Light ? 11 : 14;
        for (int i = 0; i < _bulbs.Length; i++)
        {
            ref Bulb bulb = ref _bulbs[i];
            double twinkle = 0.55 + 0.45 * Math.Sin(_time * 2.2 + bulb.Phase);
            double chaseWave = Math.Sin(_time * 3.2 - bulb.Index * 0.75);
            double chase = 0.2 + 0.8 * (chaseWave > 0 ? chaseWave * chaseWave : 0);
            double level = twinkle + (chase - twinkle) * chaseMix;
            double pop = 1;
            if (intro)
            {
                double lit = IntroProgress(BulbWaveStart + BulbWaveSpan * bulb.X / Math.Max(1, ActualWidth), BulbPopSeconds);
                pop = EaseOutBack(lit, 2.2);
                level = lit < 1 ? Math.Max(lit * 1.4, 0) : level;
            }
            int step = Math.Clamp((int)(level * (Levels - 1) + 0.5), 0, Levels - 1);
            int slot = bulb.Color * Levels + step;

            double cy = bulb.Y + 8;
            dc.DrawRectangle(SocketBrush, null, new Rect(bulb.X - 1.8, bulb.Y - 0.5, 3.6, 4));
            if (pop <= 0) continue;
            if (!_reduced)
                dc.DrawEllipse(GlowBrushes[slot], null, new Point(bulb.X, cy), glowRadius * pop, glowRadius * pop);
            dc.DrawEllipse(BodyBrushes[slot], null, new Point(bulb.X, cy), 3.2 * pop, 4.6 * pop);
        }
    }

    private void DrawOrnaments(DrawingContext dc)
    {
        for (int i = 0; i < _ornaments.Length; i++)
        {
            ref Ornament o = ref _ornaments[i];
            double grow = 1;
            double kick = 0;
            if (IntroActive)
            {
                double p = IntroProgress(OrnamentStart + i * OrnamentStagger, OrnamentDropSeconds);
                if (p <= 0) continue;
                grow = EaseOutBack(p, 2.4);
                kick = OrnamentKick * (1 - EaseOutCubic(p)) * (i % 2 == 0 ? 1 : -1);
            }
            double length = o.Length * grow;
            double angle = o.Amplitude * Math.Sin(_time * (Math.PI * 2) / o.Period + o.Phase) + _wind * 0.035 + kick * Math.Sin((_time - _introStart) * 7);
            double dx = Math.Sin(angle);
            double dy = Math.Cos(angle);
            var pivot = new Point(o.PivotX, o.PivotY);
            var capStart = new Point(o.PivotX + dx * (length - 2), o.PivotY + dy * (length - 2));
            var capEnd = new Point(o.PivotX + dx * (length + 3), o.PivotY + dy * (length + 3));
            double ballDistance = length + 2 + o.Radius;
            var center = new Point(o.PivotX + dx * ballDistance, o.PivotY + dy * ballDistance);

            dc.DrawLine(ThreadPen, pivot, capStart);
            dc.DrawEllipse(BallBrushes[o.Color], BallRim, center, o.Radius, o.Radius);
            dc.DrawLine(CapPen, capStart, capEnd);
            dc.DrawEllipse(BallHighlight, null,
                new Point(center.X - o.Radius * 0.35, center.Y - o.Radius * 0.4), o.Radius * 0.36, o.Radius * 0.26);
        }
    }

    private void DrawFlakes(DrawingContext dc)
    {
        bool intro = IntroActive;
        for (int layer = 0; layer < FlakeBrushes.Length; layer++)
        {
            Brush brush = FlakeBrushes[layer];
            for (int i = 0; i < _flakes.Length; i++)
            {
                ref Flake flake = ref _flakes[i];
                if (flake.Layer != layer) continue;

                double radius = flake.Radius;
                if (intro)
                {
                    double appear = IntroProgress(FlakeIntroSpan * ((i * 0.381966) % 1.0), FlakePopSeconds);
                    if (appear <= 0) continue;
                    radius *= EaseOutBack(appear, 1.8);
                }
                double x = flake.X + flake.Amplitude * Math.Sin(flake.Frequency * _time + flake.Phase);
                var center = new Point(x, flake.Y);
                if (FlakeRim is not null && layer > 0)
                    dc.DrawEllipse(null, FlakeRim, center, radius * 0.85, radius * 0.85);
                dc.DrawEllipse(brush, null, center, radius, radius);
            }
        }
    }
}
