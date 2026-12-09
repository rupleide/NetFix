using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;

using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using Point = System.Windows.Point;

namespace NetFix.Controls;

public enum AsciiShape
{
    Cube,
    Heart,
    Skull,
    Knot
}

public sealed partial class AsciiShapeBackground : FrameworkElement
{
    private const double HeartSizeFraction = 0.35;
    private const double KnotSizeFraction = 0.36;
    private const double SkullSizeByWidth = 0.20;
    private const double SkullSizeByHeight = 0.30;
    private const double SkullSideOffset = 0.335;
    private const double HeartBeatsPerSecond = 0.9;
    private const double HalfSizeFraction = 0.27;
    private const double CameraDistanceFactor = 6.0;
    private const double FrameSeconds = 1.0 / 30.0;
    private const double LowQualityFrameSeconds = 1.0 / 15.0;
    private const double BaseSpinSpeed = 0.28;
    private const double ConnectingSpinFactor = 3.2;
    private const double SpinEaseRate = 2.5;
    private const double GlyphChangesPerSecond = 0.7;
    private const double TitleFadeStart = 215;
    private const double TitleFadeEnd = 140;
    private const byte TitleFadeAlpha = 0x1C;
    private const int EdgeBucket = 4;
    private const int BackEdgeBucket = 5;
    private const int ToneBucket = 6;
    private const int ToneCount = 6;
    private const int BucketCount = ToneBucket + ToneCount;

    private static readonly string[] ShadeGlyphs = ["··:", "·17-", "27↑→41", "804←↓5"];
    private const string EdgeGlyphs = "→↓↘↗";
    private const string BackGlyphs = "·";

    private static readonly bool LightTheme = Services.ThemeService.IsLight;
    private static readonly Color InkColor = LightTheme ? Color.FromRgb(0x3F, 0x4B, 0x66) : Color.FromRgb(0xD4, 0xD4, 0xD8);
    private static readonly byte[] BucketAlphas = LightTheme
        ? [0x3A, 0x56, 0x76, 0x98, 0xC0, 0x30, 0x40, 0x5A, 0x78, 0x98, 0xBA, 0xE0]
        : [0x2A, 0x42, 0x5E, 0x7C, 0xAA, 0x22, 0x30, 0x4A, 0x68, 0x88, 0xAC, 0xD2];

    private static readonly SolidColorBrush[] BucketBrushes = CreateBrushes();
    private static readonly GlyphTypeface? Glyphs = CreateGlyphTypeface();
    private static readonly AsciiGlyphMatcher? Matcher = Glyphs is null ? null : new AsciiGlyphMatcher(Glyphs);
    private static readonly Vector3D LightDirection = Normalized(new Vector3D(-0.45, -0.65, -0.6));

    private readonly List<ushort>[] _indices = new List<ushort>[BucketCount];
    private readonly List<Point>[] _offsets = new List<Point>[BucketCount];

    private bool _renderingHooked;
    private bool _paused;
    private long _lastTimestamp;
    private double _frameAccumulator;
    private double _time;
    private double _spin = 0.6;
    private double _spinSpeed = BaseSpinSpeed;
    private Window? _ownerWindow;
    private GlobeStatus _status = GlobeStatus.Off;
    private AsciiShape _shape = AsciiShape.Cube;
    private double[] _depths = [];
    private float[] _inks = [];

    public static readonly DependencyProperty CenterXFractionProperty = DependencyProperty.Register(
        nameof(CenterXFraction),
        typeof(double),
        typeof(AsciiShapeBackground),
        new FrameworkPropertyMetadata(0.5, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CenterYFractionProperty = DependencyProperty.Register(
        nameof(CenterYFraction),
        typeof(double),
        typeof(AsciiShapeBackground),
        new FrameworkPropertyMetadata(0.5, FrameworkPropertyMetadataOptions.AffectsRender));

    public AsciiShapeBackground()
    {
        IsHitTestVisible = false;
        for (int i = 0; i < BucketCount; i++)
        {
            _indices[i] = [];
            _offsets[i] = [];
        }

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        IsVisibleChanged += (_, _) => UpdateAnimationState();
        SizeChanged += (_, _) => UpdateAnimationState();
    }

    public double CenterXFraction
    {
        get => (double)GetValue(CenterXFractionProperty);
        set => SetValue(CenterXFractionProperty, value);
    }

    public double CenterYFraction
    {
        get => (double)GetValue(CenterYFractionProperty);
        set => SetValue(CenterYFractionProperty, value);
    }

    public GlobeStatus Status
    {
        get => _status;
        set
        {
            if (_status == value) return;
            _status = value;
            InvalidateVisual();
        }
    }

    public bool LowQuality { get; set; }

    public AsciiShape Shape
    {
        get => _shape;
        set
        {
            if (_shape == value) return;
            _shape = value;
            InvalidateVisual();
        }
    }

    public bool Paused
    {
        get => _paused;
        set
        {
            if (_paused == value) return;
            _paused = value;
            UpdateAnimationState();
        }
    }

    private static SolidColorBrush[] CreateBrushes()
    {
        var brushes = new SolidColorBrush[BucketCount];
        for (int i = 0; i < BucketCount; i++)
        {
            brushes[i] = new SolidColorBrush(Color.FromArgb(BucketAlphas[i], InkColor.R, InkColor.G, InkColor.B));
            brushes[i].Freeze();
        }
        return brushes;
    }

    private static GlyphTypeface? CreateGlyphTypeface()
    {
        var typeface = new Typeface(new FontFamily("Consolas"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        return typeface.TryGetGlyphTypeface(out var glyphs) ? glyphs : null;
    }

    private static Vector3D Normalized(Vector3D vector)
    {
        vector.Normalize();
        return vector;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        DetachWindowEvents();
        _ownerWindow = Window.GetWindow(this);
        if (_ownerWindow is not null)
        {
            _ownerWindow.StateChanged += OnOwnerWindowChanged;
            _ownerWindow.IsVisibleChanged += OnOwnerWindowVisibleChanged;
        }
        UpdateAnimationState();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        DetachWindowEvents();
        StopRendering();
    }

    private void DetachWindowEvents()
    {
        if (_ownerWindow is null) return;
        _ownerWindow.StateChanged -= OnOwnerWindowChanged;
        _ownerWindow.IsVisibleChanged -= OnOwnerWindowVisibleChanged;
        _ownerWindow = null;
    }

    private void OnOwnerWindowChanged(object? sender, EventArgs e) => UpdateAnimationState();

    private void OnOwnerWindowVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) => UpdateAnimationState();

    private bool ShouldAnimate() =>
        !_paused && IsLoaded && IsVisible && ActualWidth > 0 && ActualHeight > 0
        && _ownerWindow is not { IsVisible: false } && _ownerWindow is not { WindowState: WindowState.Minimized };

    private void UpdateAnimationState()
    {
        if (ShouldAnimate())
            StartRendering();
        else
            StopRendering();
    }

    private void StartRendering()
    {
        if (_renderingHooked) return;
        _renderingHooked = true;
        _lastTimestamp = Stopwatch.GetTimestamp();
        _frameAccumulator = 0;
        CompositionTarget.Rendering += OnRendering;
        InvalidateVisual();
    }

    private void StopRendering()
    {
        if (!_renderingHooked) return;
        _renderingHooked = false;
        CompositionTarget.Rendering -= OnRendering;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (!ShouldAnimate())
        {
            StopRendering();
            return;
        }

        long now = Stopwatch.GetTimestamp();
        _frameAccumulator += (now - _lastTimestamp) / (double)Stopwatch.Frequency;
        _lastTimestamp = now;
        if (_frameAccumulator < (LowQuality ? LowQualityFrameSeconds : FrameSeconds)) return;

        double dt = Math.Min(_frameAccumulator, 0.1);
        _frameAccumulator = 0;
        double targetSpeed = _status == GlobeStatus.Connecting ? BaseSpinSpeed * ConnectingSpinFactor : BaseSpinSpeed;
        _spinSpeed += (targetSpeed - _spinSpeed) * Math.Min(1.0, dt * SpinEaseRate);
        _spin += _spinSpeed * dt;
        _time += dt;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth;
        double height = ActualHeight;
        if (width <= 0 || height <= 0 || Glyphs is null) return;

        CollectShape(width, height);

        float pixelsPerDip = (float)VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double fontSize = _shape == AsciiShape.Cube ? (LowQuality ? 18 : 14) : (LowQuality ? 15 : 11);
        dc.PushOpacity(_status == GlobeStatus.Off ? 0.85 : 1.0);
        dc.PushOpacityMask(TitleFadeMask(height * CenterYFraction, _shape == AsciiShape.Skull ? (byte)0x8C : TitleFadeAlpha));
        for (int bucket = BucketCount - 1; bucket >= 0; bucket--)
        {
            int count = _indices[bucket].Count;
            if (count == 0) continue;

            var run = new GlyphRun(Glyphs, 0, false, fontSize, pixelsPerDip, _indices[bucket].ToArray(), new Point(0, 0),
                new double[count], _offsets[bucket].ToArray(), null, null, null, null, null);
            dc.DrawGlyphRun(BucketBrushes[bucket], run);
        }
        dc.Pop();
        dc.Pop();
    }

    private static LinearGradientBrush TitleFadeMask(double centerY, byte topAlpha)
    {
        var mask = new LinearGradientBrush(Color.FromArgb(topAlpha, 0, 0, 0), Color.FromArgb(0xFF, 0, 0, 0),
            new Point(0, centerY - TitleFadeStart), new Point(0, centerY - TitleFadeEnd))
        {
            MappingMode = BrushMappingMode.Absolute
        };
        mask.Freeze();
        return mask;
    }
}
