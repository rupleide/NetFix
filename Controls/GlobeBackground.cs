using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace NetFix.Controls;

public enum GlobeStatus
{
    Off,
    Connecting,
    Connected,
    Error
}

public sealed class GlobeBackground : FrameworkElement
{
    private const double Tau = Math.PI * 2.0;
    private const double RadPerDeg = Math.PI / 180.0;
    private const double TiltRadians = 34.0 * RadPerDeg;
    private const double FocusOffset = 0.22;
    private const double SpinSpeed = Tau / 120.0;
    private const double SwayAmplitude = 0.16;
    private const double SwayPeriod = 22.0;
    private const double CometSpeed = 0.32;
    private const double RipplePeriod = 2.4;
    private const double ScanPeriod = 1.2;
    private const double StateTransitionSeconds = 0.35;
    private const double ArcInSeconds = 0.45;
    private const double ArcOutSeconds = 0.25;
    private const double ArcStaggerSeconds = 0.06;
    private const double Cos60 = 0.5;
    private const double Sin60 = 0.8660254037844386;

    private const int FullSampleCount = 48_000;
    private const int LiteSampleCount = 20_000;
    private const int AlphaSteps = 16;
    private const int ArcSegments = 48;
    private const int MaxEndpointCount = 5;
    private const double LowQualityFrameSeconds = 1.0 / 30;

    private static readonly (double Lat, double Lon)[] RussianHomes =
    [
        (55.75, 37.62), (59.93, 30.34), (55.79, 49.12), (56.33, 44.00), (56.84, 60.60),
        (53.20, 50.15), (47.23, 39.72), (45.04, 38.98), (51.67, 39.18), (54.73, 55.95),
        (58.01, 56.23), (55.16, 61.40), (48.71, 44.51), (57.63, 39.87), (54.19, 37.62)
    ];


    private static readonly (double Lat, double Lon)[] EndpointPool =
    [
        (52.37, 4.90), (50.11, 8.68), (60.57, 27.19), (1.35, 103.82), (51.51, -0.13),
        (48.86, 2.35), (59.33, 18.07), (52.23, 21.01), (41.01, 28.98), (25.20, 55.27),
        (43.24, 76.95), (35.68, 139.69), (37.57, 126.98), (22.32, 114.17), (19.08, 72.88),
        (40.71, -74.01), (37.77, -122.42), (-23.55, -46.63), (-33.87, 151.21), (30.04, 31.24),
        (-26.20, 28.05)
    ];

    private static readonly double[] FullDots;
    private static readonly int FullDotCount;
    private static readonly double[] LiteDots;
    private static readonly int LiteDotCount;

    private double[] _homeVec = [];
    private double[][] _arcSamples = [];
    private double _focusAngle;


    private static readonly bool LightTheme = NetFix.Services.ThemeService.IsLight;

    private static readonly Color[] StatusColors = LightTheme
        ?
        [
            Color.FromRgb(0x71, 0x71, 0x7A),
            Color.FromRgb(0x52, 0x52, 0x5B),
            Color.FromRgb(0x52, 0x52, 0x5B),
            Color.FromRgb(0xB4, 0x23, 0x18)
        ]
        :
        [
            Color.FromRgb(0x70, 0x70, 0x78),
            Color.FromRgb(0x98, 0x98, 0xA2),
            Color.FromRgb(0xA0, 0xA0, 0xAA),
            Color.FromRgb(0xA6, 0x56, 0x58)
        ];
    private static readonly double[] StatusAlphas = LightTheme ? [0.40, 0.52, 0.52, 0.46] : [0.68, 0.82, 0.90, 0.62];
    private static readonly double GreenAlphaScale = LightTheme ? 0.78 : 1.0;
    private static readonly Color GreenMidColor = LightTheme ? Color.FromRgb(0x2E, 0x94, 0x55) : Color.FromRgb(0x52, 0xB8, 0x78);
    private static readonly Color GreenCoreColor = LightTheme ? Color.FromRgb(0x13, 0x73, 0x33) : Color.FromRgb(0x22, 0xC5, 0x5E);

    private const double DotSigma = 0.85;
    private const int SubPixelPhases = 16;

    private WriteableBitmap? _dotBitmap;
    private double _dotScale = 1.0;
    private Int32Rect _dotDirty;
    private double _kernelSigma = -1;
    private int _kernelRadius;
    private float[] _kernelTable = [];
    private static readonly SolidColorBrush[] GreenBrushes = new SolidColorBrush[AlphaSteps];
    private static readonly SolidColorBrush[] ErrorRedBrushes = new SolidColorBrush[AlphaSteps];
    private static readonly SolidColorBrush[] CometBrushes = new SolidColorBrush[AlphaSteps];
    private static readonly Pen[] ArcPens = new Pen[AlphaSteps];
    private static readonly Pen[] ArcGlowPens = new Pen[AlphaSteps];
    private static readonly Pen[] RingPens = new Pen[AlphaSteps];

    public static readonly DependencyProperty StatusProperty = DependencyProperty.Register(
        nameof(Status),
        typeof(GlobeStatus),
        typeof(GlobeBackground),
        new FrameworkPropertyMetadata(GlobeStatus.Off, OnStatusChanged));

    public static readonly DependencyProperty LowQualityProperty = DependencyProperty.Register(
        nameof(LowQuality),
        typeof(bool),
        typeof(GlobeBackground),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, OnLowQualityChanged));

    public static readonly DependencyProperty CenterXFractionProperty = DependencyProperty.Register(
        nameof(CenterXFraction),
        typeof(double),
        typeof(GlobeBackground),
        new FrameworkPropertyMetadata(0.5, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CenterYFractionProperty = DependencyProperty.Register(
        nameof(CenterYFraction),
        typeof(double),
        typeof(GlobeBackground),
        new FrameworkPropertyMetadata(0.5, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty RadiusFractionProperty = DependencyProperty.Register(
        nameof(RadiusFraction),
        typeof(double),
        typeof(GlobeBackground),
        new FrameworkPropertyMetadata(0.48, FrameworkPropertyMetadataOptions.AffectsRender));

    private bool _renderingHooked;
    private TimeSpan _lastRenderingTime;
    private long _frameSlot = -1;
    private double _frameAccumulator;
    private readonly double[] _arcProgress = new double[MaxEndpointCount];
    private readonly double[] _arcStaggerRemaining = new double[MaxEndpointCount];
    private double[] _endpointVecs = [];
    private double _homeLat;
    private double _homeLon;

    private Window? _ownerWindow;
    private long _lastTimestamp;
    private double _time;
    private double _freeAngle;
    private double _seekDelta;
    private double _focusState;
    private bool _focusing;

    private GlobeStatus _fromStatus = GlobeStatus.Off;
    private GlobeStatus _toStatus = GlobeStatus.Off;
    private double _stateBlend = 1.0;
    private double _liveAlpha;
    private double _scanAlpha;
    private double _homeAlpha;

    static GlobeBackground()
    {
        (FullDots, FullDotCount) = BuildLandDots(FullSampleCount);
        (LiteDots, LiteDotCount) = BuildLandDots(LiteSampleCount);

        Color greenCore = GreenCoreColor;
        Color errorRed = LightTheme ? Color.FromRgb(0xB4, 0x23, 0x18) : Color.FromRgb(0xEF, 0x44, 0x44);
        Color cometColor = LightTheme ? Color.FromRgb(0x27, 0x27, 0x2A) : Color.FromRgb(0xF4, 0xF4, 0xF5);

        for (int i = 0; i < AlphaSteps; i++)
        {
            byte alpha = (byte)Math.Round(255.0 * i / (AlphaSteps - 1));

            var greenBrush = new SolidColorBrush(Color.FromArgb(alpha, greenCore.R, greenCore.G, greenCore.B));
            greenBrush.Freeze();
            GreenBrushes[i] = greenBrush;

            var errorBrush = new SolidColorBrush(Color.FromArgb(alpha, errorRed.R, errorRed.G, errorRed.B));
            errorBrush.Freeze();
            ErrorRedBrushes[i] = errorBrush;

            var cometBrush = new SolidColorBrush(Color.FromArgb(alpha, cometColor.R, cometColor.G, cometColor.B));
            cometBrush.Freeze();
            CometBrushes[i] = cometBrush;

            var arcPen = new Pen(greenBrush, 1.5)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round
            };
            arcPen.Freeze();
            ArcPens[i] = arcPen;

            var glowPen = new Pen(greenBrush, 6.0)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round
            };
            glowPen.Freeze();
            ArcGlowPens[i] = glowPen;

            var ringPen = new Pen(greenBrush, 1.5);
            ringPen.Freeze();
            RingPens[i] = ringPen;
        }
    }

    public GlobeBackground()
    {
        IsHitTestVisible = false;
        PickRandomHome();
        _freeAngle = WrapTau(_focusAngle - 0.9);

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        IsVisibleChanged += OnVisibilityChanged;
        SizeChanged += OnSizeChanged;
    }

    private bool _paused;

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

    public GlobeStatus Status
    {
        get => (GlobeStatus)GetValue(StatusProperty);
        set => SetValue(StatusProperty, value);
    }

    public bool LowQuality
    {
        get => (bool)GetValue(LowQualityProperty);
        set => SetValue(LowQualityProperty, value);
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

    public double RadiusFraction
    {
        get => (double)GetValue(RadiusFractionProperty);
        set => SetValue(RadiusFractionProperty, value);
    }

    private static void OnStatusChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not GlobeBackground globe) return;
        globe.HandleStatusChanged((GlobeStatus)e.NewValue);
    }

    private static void OnLowQualityChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not GlobeBackground globe) return;
        globe.UpdateAnimationState();
    }

    private void HandleStatusChanged(GlobeStatus next)
    {
        if (next == _toStatus) return;

        _fromStatus = _toStatus;
        _toStatus = next;
        _stateBlend = 0.0;

        bool wantsFocus = next == GlobeStatus.Connecting || next == GlobeStatus.Connected;
        if (wantsFocus && !_focusing)
        {
            PickRandomHome();
            _seekDelta = WrapPi(_freeAngle - _focusAngle);
            _focusing = true;
        }
        else if (!wantsFocus && _focusing)
        {
            _freeAngle = WrapTau(GetDisplayAngle());
            _focusing = false;
        }

        if (next == GlobeStatus.Connected)
        {
            for (int k = 0; k < _endpointVecs.Length / 3; k++)
            {
                _arcStaggerRemaining[k] = k * ArcStaggerSeconds;
            }
        }

        InvalidateVisual();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        AttachWindowEvents();
        UpdateAnimationState();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        DetachWindowEvents();
        StopRendering();
    }

    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        UpdateAnimationState();
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateAnimationState();
    }

    private void OnOwnerWindowChanged(object? sender, EventArgs e)
    {
        UpdateAnimationState();
    }

    private void OnOwnerWindowVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        UpdateAnimationState();
    }

    private void AttachWindowEvents()
    {
        DetachWindowEvents();
        _ownerWindow = Window.GetWindow(this);
        if (_ownerWindow is null) return;

        _ownerWindow.StateChanged += OnOwnerWindowChanged;
        _ownerWindow.IsVisibleChanged += OnOwnerWindowVisibleChanged;
        _ownerWindow.Closed += OnOwnerWindowChanged;
    }

    private void DetachWindowEvents()
    {
        if (_ownerWindow is null) return;

        _ownerWindow.StateChanged -= OnOwnerWindowChanged;
        _ownerWindow.IsVisibleChanged -= OnOwnerWindowVisibleChanged;
        _ownerWindow.Closed -= OnOwnerWindowChanged;
        _ownerWindow = null;
    }

    private bool ShouldAnimate()
    {
        if (_paused || !IsLoaded || !IsVisible) return false;
        if (ActualWidth <= 0 || ActualHeight <= 0) return false;
        if (_ownerWindow is not null && (!_ownerWindow.IsVisible || _ownerWindow.WindowState == WindowState.Minimized))
        {
            return false;
        }
        return true;
    }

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
        _lastRenderingTime = TimeSpan.Zero;
        _frameAccumulator = 0;
        CompositionTarget.Rendering += OnRendering;
    }

    private void StopRendering()
    {
        if (!_renderingHooked) return;
        _renderingHooked = false;
        CompositionTarget.Rendering -= OnRendering;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (e is RenderingEventArgs args)
        {
            if (args.RenderingTime == _lastRenderingTime) return;
            _lastRenderingTime = args.RenderingTime;
        }

        if (!ShouldAnimate())
        {
            StopRendering();
            return;
        }

        if (!FrameGate.IsDue(e, ref _frameSlot)) return;

        long now = Stopwatch.GetTimestamp();
        double dt = (now - _lastTimestamp) / (double)Stopwatch.Frequency;
        _lastTimestamp = now;
        if (dt <= 0.0) dt = 0.016;
        if (dt > 0.1) dt = 0.1;

        if (LowQuality)
        {
            _frameAccumulator += dt;
            if (_frameAccumulator < LowQualityFrameSeconds) return;
            dt = Math.Min(_frameAccumulator, 0.1);
            _frameAccumulator = 0;
        }

        AdvanceFrame(dt);
    }

    private void AdvanceFrame(double dt)
    {

        _time += dt;

        double focusTarget = _focusing ? 1.0 : 0.0;
        _focusState += (focusTarget - _focusState) * Math.Min(1.0, dt * 3.8);
        if (Math.Abs(focusTarget - _focusState) < 0.002) _focusState = focusTarget;

        if (!_focusing)
        {
            _freeAngle = WrapTau(_freeAngle + SpinSpeed * (1.0 - _focusState) * dt);
        }

        if (_stateBlend < 1.0)
        {
            _stateBlend = Math.Min(1.0, _stateBlend + dt / StateTransitionSeconds);
        }

        double liveTarget = _toStatus == GlobeStatus.Connected ? 1.0 : 0.0;
        _liveAlpha = MoveTowards(_liveAlpha, liveTarget, dt / StateTransitionSeconds);

        double scanTarget = _toStatus == GlobeStatus.Connecting ? 1.0 : 0.0;
        _scanAlpha = MoveTowards(_scanAlpha, scanTarget, dt / StateTransitionSeconds);

        double homeTarget = _toStatus switch
        {
            GlobeStatus.Off => 0.0,
            GlobeStatus.Error => 0.65,
            _ => 1.0
        };
        _homeAlpha = MoveTowards(_homeAlpha, homeTarget, dt / StateTransitionSeconds);

        for (int k = 0; k < _endpointVecs.Length / 3; k++)
        {
            if (_toStatus == GlobeStatus.Connected && !LowQuality)
            {
                if (_focusState > 0.85)
                {
                    if (_arcStaggerRemaining[k] > 0.0)
                    {
                        _arcStaggerRemaining[k] = Math.Max(0.0, _arcStaggerRemaining[k] - dt);
                    }
                    else
                    {
                        _arcProgress[k] = Math.Min(1.0, _arcProgress[k] + dt / ArcInSeconds);
                    }
                }
            }
            else
            {
                _arcProgress[k] = Math.Max(0.0, _arcProgress[k] - dt / ArcOutSeconds);
            }
        }

        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth;
        double height = ActualHeight;
        if (width <= 0 || height <= 0) return;

        double radius = Math.Min(width, height) * RadiusFraction;
        double cx = width * CenterXFraction;
        double cy = height * CenterYFraction;

        double angle = GetDisplayAngle();
        double cosA = Math.Cos(angle);
        double sinA = Math.Sin(angle);
        double cosT = Math.Cos(TiltRadians);
        double sinT = Math.Sin(TiltRadians);

        DrawDots(dc, width, height, cx, cy, radius, cosA, sinA, cosT, sinT);

        if (!LowQuality)
        {
            DrawArcs(dc, cx, cy, radius, cosA, sinA, cosT, sinT);
            DrawHome(dc, cx, cy, radius, cosA, sinA, cosT, sinT);
        }
        else if (_homeAlpha > 0.02)
        {
            DrawSimpleHome(dc, cx, cy, radius, cosA, sinA, cosT, sinT);
        }
    }

    private void EnsureDotBitmap(double width, double height)
    {
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int pixelWidth = Math.Max(1, (int)Math.Ceiling(width * scale));
        int pixelHeight = Math.Max(1, (int)Math.Ceiling(height * scale));
        if (_dotBitmap is not null && _dotBitmap.PixelWidth == pixelWidth && _dotBitmap.PixelHeight == pixelHeight && _dotScale == scale)
            return;

        _dotScale = scale;
        _dotBitmap = new WriteableBitmap(pixelWidth, pixelHeight, 96 * scale, 96 * scale, PixelFormats.Pbgra32, null);
        _dotDirty = new Int32Rect(0, 0, 0, 0);
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
    }

    private void EnsureKernel(double sigma)
    {
        if (Math.Abs(sigma - _kernelSigma) < 0.001) return;

        _kernelSigma = sigma;
        _kernelRadius = Math.Max(1, (int)Math.Ceiling(sigma * 2.2));
        int taps = _kernelRadius * 2 + 1;
        _kernelTable = new float[SubPixelPhases * taps];
        for (int phase = 0; phase < SubPixelPhases; phase++)
        {
            double offset = (double)phase / SubPixelPhases;
            for (int k = 0; k < taps; k++)
            {
                double d = k - _kernelRadius - offset;
                _kernelTable[phase * taps + k] = (float)Math.Exp(-(d * d) / (2 * sigma * sigma));
            }
        }
    }

    private static double SmoothStep(double edge0, double edge1, double x)
    {
        double t = Math.Clamp((x - edge0) / (edge1 - edge0), 0.0, 1.0);
        return t * t * (3.0 - 2.0 * t);
    }

    private unsafe void DrawDots(
        DrawingContext dc,
        double width,
        double height,
        double cx,
        double cy,
        double radius,
        double cosA,
        double sinA,
        double cosT,
        double sinT)
    {
        EnsureDotBitmap(width, height);
        WriteableBitmap bitmap = _dotBitmap!;
        double scale = _dotScale;
        double sigma = DotSigma * scale;
        EnsureKernel(sigma);

        int bw = bitmap.PixelWidth;
        int bh = bitmap.PixelHeight;
        int kr = _kernelRadius;
        int taps = kr * 2 + 1;
        double pcx = cx * scale;
        double pcy = cy * scale;
        double pr = radius * scale;

        int left = Math.Clamp((int)Math.Floor(pcx - pr) - kr - 1, 0, bw);
        int top = Math.Clamp((int)Math.Floor(pcy - pr) - kr - 1, 0, bh);
        int right = Math.Clamp((int)Math.Ceiling(pcx + pr) + kr + 2, 0, bw);
        int bottom = Math.Clamp((int)Math.Ceiling(pcy + pr) + kr + 2, 0, bh);
        var dirty = new Int32Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));

        Color fromColor = StatusColors[(int)_fromStatus];
        Color toColor = StatusColors[(int)_toStatus];
        double blend = _stateBlend;
        double baseR = fromColor.R + (toColor.R - fromColor.R) * blend;
        double baseG = fromColor.G + (toColor.G - fromColor.G) * blend;
        double baseB = fromColor.B + (toColor.B - fromColor.B) * blend;
        double baseAlpha = StatusAlphas[(int)_fromStatus] + (StatusAlphas[(int)_toStatus] - StatusAlphas[(int)_fromStatus]) * blend;

        bool green = _liveAlpha > 0.05;
        Color gray = StatusColors[(int)GlobeStatus.Connected];
        double live = _liveAlpha;
        double midR = gray.R + (GreenMidColor.R - gray.R) * live;
        double midG = gray.G + (GreenMidColor.G - gray.G) * live;
        double midB = gray.B + (GreenMidColor.B - gray.B) * live;
        double coreR = gray.R + (GreenCoreColor.R - gray.R) * live;
        double coreG = gray.G + (GreenCoreColor.G - gray.G) * live;
        double coreB = gray.B + (GreenCoreColor.B - gray.B) * live;
        double coreAlpha = 0.90 + 0.04 * live;
        double greenBase = 0.90 * GreenAlphaScale;
        double coreAlphaScaled = coreAlpha * GreenAlphaScale;

        double areaNorm = 1.0 / (2.0 * DotSigma * DotSigma);
        double[] dots = LowQuality ? LiteDots : FullDots;
        int dotCount = LowQuality ? LiteDotCount : FullDotCount;
        float[] kernel = _kernelTable;

        bitmap.Lock();
        try
        {
            byte* buffer = (byte*)bitmap.BackBuffer;
            int stride = bitmap.BackBufferStride;

            ClearRegion(buffer, stride, _dotDirty);
            ClearRegion(buffer, stride, dirty);

            for (int i = 0; i < dotCount; i++)
            {
                int idx = i * 3;
                double x = dots[idx];
                double y = dots[idx + 1];
                double z = dots[idx + 2];

                double z1 = -x * sinA + z * cosA;
                double pz = y * sinT + z1 * cosT;
                if (pz <= 0.04) continue;

                double px = x * cosA + z * sinA;
                double py = y * cosT - z1 * sinT;

                double depthAlpha = Math.Min(1.0, 1.05 * Math.Pow(pz, 0.9));
                double dotRadius = 0.6 + 0.5 * pz;
                double energy = Math.Min(1.0, dotRadius * dotRadius * areaNorm);

                double r, g, b, a;
                if (green)
                {
                    double t = SmoothStep(0.56, 0.30, px * px + py * py);
                    r = midR + (coreR - midR) * t;
                    g = midG + (coreG - midG) * t;
                    b = midB + (coreB - midB) * t;
                    a = greenBase + (coreAlphaScaled - greenBase) * t;
                }
                else
                {
                    r = baseR;
                    g = baseG;
                    b = baseB;
                    a = baseAlpha;
                }

                double peak = a * depthAlpha * energy;
                if (peak <= 0.004) continue;

                double sx = pcx + px * pr;
                double sy = pcy - py * pr;
                int ix = (int)Math.Floor(sx);
                int iy = (int)Math.Floor(sy);
                int phaseX = Math.Clamp((int)((sx - ix) * SubPixelPhases), 0, SubPixelPhases - 1) * taps;
                int phaseY = Math.Clamp((int)((sy - iy) * SubPixelPhases), 0, SubPixelPhases - 1) * taps;

                float fr = (float)r;
                float fg = (float)g;
                float fb = (float)b;
                float fpeak = (float)peak;

                for (int ky = 0; ky < taps; ky++)
                {
                    int yy = iy + ky - kr;
                    if ((uint)yy >= (uint)bh) continue;
                    float wy = kernel[phaseY + ky] * fpeak;
                    if (wy < 0.002f) continue;
                    byte* row = buffer + yy * stride;

                    for (int kx = 0; kx < taps; kx++)
                    {
                        int xx = ix + kx - kr;
                        if ((uint)xx >= (uint)bw) continue;
                        float alpha = wy * kernel[phaseX + kx];
                        if (alpha < 0.002f) continue;
                        if (alpha > 1f) alpha = 1f;

                        byte* pixel = row + xx * 4;
                        float keep = 1f - alpha;
                        pixel[0] = (byte)(fb * alpha + pixel[0] * keep);
                        pixel[1] = (byte)(fg * alpha + pixel[1] * keep);
                        pixel[2] = (byte)(fr * alpha + pixel[2] * keep);
                        pixel[3] = (byte)(255f * alpha + pixel[3] * keep);
                    }
                }
            }

            if (_dotDirty.Width > 0 && _dotDirty.Height > 0)
                bitmap.AddDirtyRect(_dotDirty);
            if (dirty.Width > 0 && dirty.Height > 0)
                bitmap.AddDirtyRect(dirty);
        }
        finally
        {
            bitmap.Unlock();
        }

        _dotDirty = dirty;
        dc.DrawImage(bitmap, new Rect(0, 0, bw / scale, bh / scale));
    }

    private static unsafe void ClearRegion(byte* buffer, int stride, Int32Rect region)
    {
        if (region.Width <= 0 || region.Height <= 0) return;
        int bytes = region.Width * 4;
        for (int y = region.Y; y < region.Y + region.Height; y++)
            new Span<byte>(buffer + y * stride + region.X * 4, bytes).Clear();
    }

    private const int ArcFadeLevels = 12;

    private readonly List<(Point From, Point To)>[] _arcFadeSegments = CreateArcFadeBuckets();

    private static List<(Point From, Point To)>[] CreateArcFadeBuckets()
    {
        var buckets = new List<(Point From, Point To)>[ArcFadeLevels];
        for (int i = 0; i < ArcFadeLevels; i++)
            buckets[i] = new List<(Point From, Point To)>(ArcSegments);
        return buckets;
    }

    private static double DepthFade(double pz) =>
        Math.Min(1.0, 1.05 * Math.Pow(Math.Clamp(pz, 0.04, 1.0), 0.9));

    private void DrawArcs(
        DrawingContext dc,
        double cx,
        double cy,
        double radius,
        double cosA,
        double sinA,
        double cosT,
        double sinT)
    {
        for (int k = 0; k < _endpointVecs.Length / 3; k++)
        {
            double raw = _arcProgress[k];
            if (raw <= 0.001) continue;

            double value = DecelerateEase(raw);
            double[] samples = _arcSamples[k];
            double end = value * ArcSegments;
            int lastWhole = Math.Min(ArcSegments, (int)Math.Floor(end));

            for (int level = 0; level < ArcFadeLevels; level++)
                _arcFadeSegments[level].Clear();

            bool hasPrevious = false;
            Point previousPoint = default;
            double previousFade = 0;
            for (int j = 0; j <= lastWhole + 1; j++)
            {
                double px, py, pz;
                if (j <= lastWhole)
                {
                    int idx = j * 3;
                    ProjectPoint(samples[idx], samples[idx + 1], samples[idx + 2], cosA, sinA, cosT, sinT, out px, out py, out pz);
                }
                else if (end > lastWhole && lastWhole < ArcSegments)
                {
                    ProjectArcAt(samples, value, cosA, sinA, cosT, sinT, out px, out py, out pz);
                }
                else
                {
                    break;
                }

                if (pz <= 0.0 && px * px + py * py <= 1.0)
                {
                    hasPrevious = false;
                    continue;
                }

                var point = new Point(cx + px * radius, cy - py * radius);
                double fade = DepthFade(pz);
                if (hasPrevious)
                {
                    int level = Math.Clamp((int)Math.Round((previousFade + fade) * 0.5 * (ArcFadeLevels - 1)), 0, ArcFadeLevels - 1);
                    _arcFadeSegments[level].Add((previousPoint, point));
                }
                previousPoint = point;
                previousFade = fade;
                hasPrevious = true;
            }

            for (int level = 1; level < ArcFadeLevels; level++)
            {
                var segments = _arcFadeSegments[level];
                if (segments.Count == 0) continue;

                var geometry = new StreamGeometry();
                using (StreamGeometryContext ctx = geometry.Open())
                {
                    foreach (var (from, to) in segments)
                    {
                        ctx.BeginFigure(from, false, false);
                        ctx.LineTo(to, true, true);
                    }
                }
                geometry.Freeze();

                double levelFade = (double)level / (ArcFadeLevels - 1);
                int glowIdx = AlphaIndex(0.18 * value * levelFade);
                if (glowIdx > 0) dc.DrawGeometry(null, ArcGlowPens[glowIdx], geometry);

                int arcIdx = AlphaIndex(0.85 * value * levelFade);
                if (arcIdx > 0) dc.DrawGeometry(null, ArcPens[arcIdx], geometry);
            }

            if (raw >= 0.999)
            {
                int e = k * 3;
                ProjectPoint(
                    _endpointVecs[e], _endpointVecs[e + 1], _endpointVecs[e + 2],
                    cosA, sinA, cosT, sinT,
                    out double ex, out double ey, out double ez);

                if (ez > 0.0)
                {
                    int nodeIdx = AlphaIndex(_liveAlpha * DepthFade(ez));
                    if (nodeIdx > 0)
                    {
                        dc.DrawEllipse(GreenBrushes[nodeIdx], null, new Point(cx + ex * radius, cy - ey * radius), 2.5, 2.5);
                    }
                }

                if (_liveAlpha > 0.01)
                {
                    double head = (_time * CometSpeed + k * 0.29) % 1.0;
                    for (int q = 0; q < 4; q++)
                    {
                        double u = head - q * 0.025;
                        if (u < 0.0) break;

                        ProjectArcAt(samples, u, cosA, sinA, cosT, sinT, out double sx, out double sy, out double sz);
                        if (!(sz > 0.0 || sx * sx + sy * sy > 1.0)) continue;

                        Point pos = new(cx + sx * radius, cy - sy * radius);
                        if (q == 0)
                        {
                            int glowAlphaIdx = AlphaIndex(0.22 * _liveAlpha * DepthFade(sz));
                            if (glowAlphaIdx > 0)
                            {
                                dc.DrawEllipse(CometBrushes[glowAlphaIdx], null, pos, 7.0, 7.0);
                            }
                        }

                        double fadeOut = 1.0 - q * 0.28;
                        int cometIdx = AlphaIndex(_liveAlpha * fadeOut * DepthFade(sz));
                        if (cometIdx > 0)
                        {
                            double r = 2.6 - q * 0.5;
                            dc.DrawEllipse(CometBrushes[cometIdx], null, pos, r, r);
                        }
                    }
                }
            }
        }
    }

    private void DrawHome(
        DrawingContext dc,
        double cx,
        double cy,
        double radius,
        double cosA,
        double sinA,
        double cosT,
        double sinT)
    {
        if (_homeAlpha <= 0.01) return;

        ProjectPoint(
            _homeVec[0], _homeVec[1], _homeVec[2],
            cosA, sinA, cosT, sinT,
            out double px, out double py, out double pz);
        if (pz <= 0.0) return;

        Point pos = new(cx + px * radius, cy - py * radius);

        if (_liveAlpha > 0.01)
        {
            double phase = (_time / RipplePeriod) % 1.0;
            double eased = DecelerateEase(phase);
            int ringIdx = AlphaIndex((1.0 - phase) * 0.5 * _liveAlpha);
            if (ringIdx > 0)
            {
                double ringRadius = 4.0 + 22.0 * eased;
                dc.DrawEllipse(null, RingPens[ringIdx], pos, ringRadius, ringRadius);
            }
        }

        if (_scanAlpha > 0.01)
        {
            for (int ring = 0; ring < 2; ring++)
            {
                double phase = (_time / ScanPeriod + ring * 0.5) % 1.0;
                double eased = DecelerateEase(phase);
                int ringIdx = AlphaIndex((1.0 - phase) * 0.6 * _scanAlpha);
                if (ringIdx > 0)
                {
                    double ringRadius = 4.0 + 30.8 * eased;
                    dc.DrawEllipse(null, RingPens[ringIdx], pos, ringRadius, ringRadius);
                }
            }
        }

        SolidColorBrush[] palette = _toStatus == GlobeStatus.Error ? ErrorRedBrushes : GreenBrushes;
        int haloIdx = AlphaIndex(0.22 * _homeAlpha);
        if (haloIdx > 0) dc.DrawEllipse(palette[haloIdx], null, pos, 9.0, 9.0);

        int dotIdx = AlphaIndex(_homeAlpha);
        if (dotIdx > 0) dc.DrawEllipse(palette[dotIdx], null, pos, 4.0, 4.0);
    }

    private void DrawSimpleHome(
        DrawingContext dc,
        double cx,
        double cy,
        double radius,
        double cosA,
        double sinA,
        double cosT,
        double sinT)
    {
        ProjectPoint(
            _homeVec[0], _homeVec[1], _homeVec[2],
            cosA, sinA, cosT, sinT,
            out double px, out double py, out double pz);
        if (pz <= 0.0) return;

        Point pos = new(cx + px * radius, cy - py * radius);
        SolidColorBrush[] palette = _toStatus == GlobeStatus.Error ? ErrorRedBrushes : GreenBrushes;
        int dotIdx = AlphaIndex(_homeAlpha);
        if (dotIdx > 0) dc.DrawEllipse(palette[dotIdx], null, pos, 3.5, 3.5);
    }

    private double GetDisplayAngle()
    {
        if (!_focusing) return _freeAngle;
        return _focusAngle + _seekDelta * (1.0 - _focusState) + SwayAmplitude * Math.Sin(_time * Tau / SwayPeriod) * _focusState;
    }

    private static void ProjectPoint(
        double x,
        double y,
        double z,
        double cosA,
        double sinA,
        double cosT,
        double sinT,
        out double px,
        out double py,
        out double pz)
    {
        px = x * cosA + z * sinA;
        double z1 = -x * sinA + z * cosA;
        py = y * cosT - z1 * sinT;
        pz = y * sinT + z1 * cosT;
    }

    private static void ProjectArcAt(
        double[] samples,
        double fraction,
        double cosA,
        double sinA,
        double cosT,
        double sinT,
        out double px,
        out double py,
        out double pz)
    {
        double position = Math.Clamp(fraction, 0.0, 1.0) * ArcSegments;
        int index = Math.Min(ArcSegments - 1, (int)Math.Floor(position));
        double t = position - index;
        int a = index * 3;
        int b = a + 3;
        double x = samples[a] + (samples[b] - samples[a]) * t;
        double y = samples[a + 1] + (samples[b + 1] - samples[a + 1]) * t;
        double z = samples[a + 2] + (samples[b + 2] - samples[a + 2]) * t;
        ProjectPoint(x, y, z, cosA, sinA, cosT, sinT, out px, out py, out pz);
    }

    private static (double[] Dots, int Count) BuildLandDots(int samples)
    {
        double[] buffer = new double[samples * 3];
        int count = 0;
        double golden = Math.PI * (3.0 - Math.Sqrt(5.0));

        for (int i = 0; i < samples; i++)
        {
            double y = 1.0 - 2.0 * (i + 0.5) / samples;
            double ring = Math.Sqrt(1.0 - y * y);
            double phi = golden * i;
            double x = Math.Cos(phi) * ring;
            double z = Math.Sin(phi) * ring;
            double lat = Math.Asin(y) / RadPerDeg;
            double lon = Math.Atan2(x, z) / RadPerDeg;
            if (GlobeLandMask.IsLand(lat, lon))
            {
                int offset = count * 3;
                buffer[offset] = x;
                buffer[offset + 1] = y;
                buffer[offset + 2] = z;
                count++;
            }
        }

        double[] trimmed = new double[count * 3];
        Array.Copy(buffer, trimmed, trimmed.Length);
        return (trimmed, count);
    }

    private static double[] GeoToUnit(double latDeg, double lonDeg)
    {
        double lat = latDeg * RadPerDeg;
        double lon = lonDeg * RadPerDeg;
        return [Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat), Math.Cos(lat) * Math.Cos(lon)];
    }

    private void PickRandomHome()
    {
        var (lat, lon) = RussianHomes[Random.Shared.Next(RussianHomes.Length)];
        _homeLat = lat + (Random.Shared.NextDouble() - 0.5) * 2.0;
        _homeLon = lon + (Random.Shared.NextDouble() - 0.5) * 3.0;

        _homeVec = GeoToUnit(_homeLat, _homeLon);
        _focusAngle = -_homeLon * RadPerDeg + FocusOffset;
        PickRandomEndpoints();
    }

    private const double MinArcDegrees = 8;
    private const double MaxArcDegrees = 62;

    private static double AngularDistanceDegrees(double lat1, double lon1, double lat2, double lon2)
    {
        double[] a = GeoToUnit(lat1, lon1);
        double[] b = GeoToUnit(lat2, lon2);
        double dot = Math.Clamp(a[0] * b[0] + a[1] * b[1] + a[2] * b[2], -1, 1);
        return Math.Acos(dot) / RadPerDeg;
    }

    private void PickRandomEndpoints()
    {
        var distant = EndpointPool
            .Where(p => AngularDistanceDegrees(_homeLat, _homeLon, p.Lat, p.Lon) is > MinArcDegrees and < MaxArcDegrees)
            .OrderBy(_ => Random.Shared.Next())
            .Take(Random.Shared.Next(3, MaxEndpointCount + 1))
            .ToArray();

        var vecs = new double[distant.Length * 3];
        var arcs = new double[distant.Length][];
        for (int i = 0; i < distant.Length; i++)
        {
            double[] end = GeoToUnit(distant[i].Lat, distant[i].Lon);
            vecs[i * 3] = end[0];
            vecs[i * 3 + 1] = end[1];
            vecs[i * 3 + 2] = end[2];
            arcs[i] = BuildArc(_homeVec, end, ArcSegments);
        }

        _endpointVecs = vecs;
        _arcSamples = arcs;
        Array.Clear(_arcProgress);
    }

    private static double[] BuildArc(double[] a, double[] b, int segments)
    {
        double dot = Math.Clamp(a[0] * b[0] + a[1] * b[1] + a[2] * b[2], -0.9999, 0.9999);
        double omega = Math.Acos(dot);
        double sinOmega = Math.Sin(omega);
        double lift = 0.06 + 0.22 * (omega / Math.PI);
        double[] result = new double[(segments + 1) * 3];

        for (int j = 0; j <= segments; j++)
        {
            double t = (double)j / segments;
            double wa = Math.Sin((1.0 - t) * omega) / sinOmega;
            double wb = Math.Sin(t * omega) / sinOmega;
            double h = 1.0 + lift * Math.Sin(Math.PI * t);
            int offset = j * 3;
            result[offset] = (a[0] * wa + b[0] * wb) * h;
            result[offset + 1] = (a[1] * wa + b[1] * wb) * h;
            result[offset + 2] = (a[2] * wa + b[2] * wb) * h;
        }

        return result;
    }

    private static int AlphaIndex(double alpha) =>
        Math.Clamp((int)Math.Round(alpha * (AlphaSteps - 1)), 0, AlphaSteps - 1);

    private static double DecelerateEase(double t)
    {
        double inv = 1.0 - Math.Clamp(t, 0.0, 1.0);
        return 1.0 - inv * inv * inv;
    }

    private static double MoveTowards(double current, double target, double maxDelta)
    {
        double diff = target - current;
        if (Math.Abs(diff) <= maxDelta) return target;
        return current + Math.Sign(diff) * maxDelta;
    }

    private static double WrapPi(double angle)
    {
        double a = angle % Tau;
        if (a > Math.PI) a -= Tau;
        if (a < -Math.PI) a += Tau;
        return a;
    }

    private static double WrapTau(double angle)
    {
        double a = angle % Tau;
        return a < 0.0 ? a + Tau : a;
    }

    private static Color LerpColor(Color a, Color b, double t)
    {
        byte r = (byte)Math.Round(a.R + (b.R - a.R) * t);
        byte g = (byte)Math.Round(a.G + (b.G - a.G) * t);
        byte bl = (byte)Math.Round(a.B + (b.B - a.B) * t);
        return Color.FromRgb(r, g, bl);
    }
}
