using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using FlowDirection = System.Windows.FlowDirection;
using FontFamily = System.Windows.Media.FontFamily;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Point = System.Windows.Point;

namespace NetFix.Controls;

public sealed class MouseTrailLayer : FrameworkElement
{
    private const double CellWidth = 7;
    private const double CellHeight = 10;
    private const double FontSize = 9.5;
    private const double LineRadius = 17;
    private const double FadePerSecond = 1.7;
    private const double VisibleLevel = 0.05;
    private const double DotLevel = 0.18;
    private const double GlyphFlipsPerSecond = 2.5;
    private const int Tones = 14;
    private const int MaxRipples = 18;
    private const double BreakSeconds = 0.1;
    private const double BreakDistance = 320;
    private const string Symbols = "01·";

    private readonly record struct RippleKind(double Speed, double Radius, double Width, double Strength);

    private static readonly RippleKind ClickRipple = new(380, 300, 11, 1.0);
    private static readonly RippleKind ClickEcho = new(270, 210, 8, 0.65);

    private sealed class Ripple(Point center, RippleKind kind, double delay)
    {
        public Point Center { get; } = center;
        public RippleKind Kind { get; } = kind;
        public double Age { get; set; } = -delay;
        public double Radius => Math.Max(0, Age) * Kind.Speed;
        public double Fade => Math.Max(0, 1 - Radius / Kind.Radius);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorPoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetCursorPos(out CursorPoint point);

    private static readonly bool LightTheme = Services.ThemeService.IsLight;

    private readonly List<Ripple> _ripples = [];
    private float[] _heat = [];
    private uint[][] _tiles = [];
    private uint[] _empty = [];
    private WriteableBitmap? _bitmap;
    private double _scale = 1;
    private int _tileWidth;
    private int _tileHeight;
    private int _columns;
    private int _rows;
    private Int32Rect _painted;
    private Point? _lastPoint;
    private long _lastMoveTimestamp;
    private double _time;
    private long _lastTimestamp;
    private TimeSpan _lastRenderingTime;
    private bool _renderingHooked;
    private bool _active;
    private Window? _window;

    public MouseTrailLayer()
    {
        IsHitTestVisible = false;
        Loaded += (_, _) => Attach();
        Unloaded += (_, _) => Detach();
        SizeChanged += (_, _) => Rebuild();
    }

    public bool Active
    {
        get => _active;
        set
        {
            if (_active == value) return;
            _active = value;
            Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            if (!value) Clear();
        }
    }

    private void Attach()
    {
        Detach();
        _window = Window.GetWindow(this);
        if (_window is null) return;
        _window.PreviewMouseMove += OnPointerMove;
        _window.PreviewMouseDown += OnPointerDown;
        _window.MouseLeave += OnPointerLeave;
    }

    private void Detach()
    {
        StopRendering();
        if (_window is null) return;
        _window.PreviewMouseMove -= OnPointerMove;
        _window.PreviewMouseDown -= OnPointerDown;
        _window.MouseLeave -= OnPointerLeave;
        _window = null;
    }

    private void Rebuild()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;

        _scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        _tileWidth = Math.Max(1, (int)Math.Round(CellWidth * _scale));
        _tileHeight = Math.Max(1, (int)Math.Round(CellHeight * _scale));
        _columns = Math.Max(1, (int)(ActualWidth * _scale) / _tileWidth);
        _rows = Math.Max(1, (int)(ActualHeight * _scale) / _tileHeight);
        _heat = new float[_columns * _rows];
        _empty = new uint[_tileWidth * _tileHeight];
        _tiles = BuildTiles();
        _bitmap = new WriteableBitmap(_columns * _tileWidth, _rows * _tileHeight, 96 * _scale, 96 * _scale, PixelFormats.Pbgra32, null);
        _painted = default;
        InvalidateVisual();
    }

    private uint[][] BuildTiles()
    {
        Color faint = LightTheme ? Color.FromRgb(0x5B, 0x64, 0x75) : Color.FromRgb(0x9C, 0xA0, 0xAA);
        Color strong = LightTheme ? Color.FromRgb(0x0B, 0x10, 0x1C) : Color.FromRgb(0xFF, 0xFF, 0xFF);
        var tiles = new uint[Symbols.Length * Tones][];

        for (int symbol = 0; symbol < Symbols.Length; symbol++)
        {
            byte[] mask = RasterizeMask(Symbols[symbol]);
            for (int tone = 0; tone < Tones; tone++)
            {
                double level = (tone + 1.0) / Tones;
                double alpha = (22 + 228 * Math.Pow(level, 1.25)) / 255;
                double red = faint.R + (strong.R - faint.R) * level;
                double green = faint.G + (strong.G - faint.G) * level;
                double blue = faint.B + (strong.B - faint.B) * level;

                var tile = new uint[mask.Length];
                for (int i = 0; i < mask.Length; i++)
                {
                    double a = mask[i] / 255.0 * alpha;
                    tile[i] = (uint)(a * 255) << 24 | (uint)(red * a) << 16 | (uint)(green * a) << 8 | (uint)(blue * a);
                }
                tiles[symbol * Tones + tone] = tile;
            }
        }
        return tiles;
    }

    private byte[] RasterizeMask(char symbol)
    {
        var typeface = new Typeface(new FontFamily("Consolas"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        var text = new FormattedText(symbol.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            typeface, FontSize, Brushes.White, _scale);
        var visual = new DrawingVisual();
        TextOptions.SetTextRenderingMode(visual, TextRenderingMode.Grayscale);
        using (var context = visual.RenderOpen())
        {
            context.DrawText(text, new Point(
                (_tileWidth / _scale - text.Width) / 2,
                (_tileHeight / _scale - text.Height) / 2));
        }

        var target = new RenderTargetBitmap(_tileWidth, _tileHeight, 96 * _scale, 96 * _scale, PixelFormats.Pbgra32);
        target.Render(visual);
        var pixels = new uint[_tileWidth * _tileHeight];
        target.CopyPixels(pixels, _tileWidth * 4, 0);

        var mask = new byte[pixels.Length];
        for (int i = 0; i < pixels.Length; i++)
            mask[i] = (byte)(pixels[i] >> 24);
        return mask;
    }

    private void Clear()
    {
        StopRendering();
        Array.Clear(_heat);
        _ripples.Clear();
        _lastPoint = null;
        Paint();
    }

    private void OnPointerLeave(object sender, MouseEventArgs e) => _lastPoint = null;

    private void OnPointerMove(object sender, MouseEventArgs e)
    {
        if (!_active || _heat.Length == 0 || CursorPosition() is not { } point) return;

        long now = Stopwatch.GetTimestamp();
        bool continues = _lastPoint is { } last
            && (now - _lastMoveTimestamp) / (double)Stopwatch.Frequency < BreakSeconds
            && (point - last).Length < BreakDistance;
        StampLine(continues ? _lastPoint!.Value : point, point);
        _lastPoint = point;
        _lastMoveTimestamp = now;
        StartRendering();
    }

    private Point? CursorPosition()
    {
        if (PresentationSource.FromVisual(this) is null || !GetCursorPos(out var cursor)) return null;
        return PointFromScreen(new Point(cursor.X, cursor.Y));
    }

    private void OnPointerDown(object sender, MouseButtonEventArgs e)
    {
        _lastPoint = null;
        if (!_active || _heat.Length == 0 || CursorPosition() is not { } point) return;

        AddRipple(point, ClickRipple, 0);
        AddRipple(point, ClickEcho, 0.12);
        StartRendering();
    }

    private void AddRipple(Point center, RippleKind kind, double delay)
    {
        if (_ripples.Count >= MaxRipples) _ripples.RemoveAt(0);
        _ripples.Add(new Ripple(center, kind, delay));
    }

    private double CellWidthDip => _tileWidth / _scale;

    private double CellHeightDip => _tileHeight / _scale;

    private void StampLine(Point from, Point to)
    {
        int left = Math.Max(0, (int)((Math.Min(from.X, to.X) - LineRadius) / CellWidthDip));
        int right = Math.Min(_columns - 1, (int)((Math.Max(from.X, to.X) + LineRadius) / CellWidthDip));
        int top = Math.Max(0, (int)((Math.Min(from.Y, to.Y) - LineRadius) / CellHeightDip));
        int bottom = Math.Min(_rows - 1, (int)((Math.Max(from.Y, to.Y) + LineRadius) / CellHeightDip));
        Vector segment = to - from;
        double lengthSquared = segment.LengthSquared;

        for (int row = top; row <= bottom; row++)
        {
            for (int column = left; column <= right; column++)
            {
                var center = new Point((column + 0.5) * CellWidthDip, (row + 0.5) * CellHeightDip);
                double along = lengthSquared < 0.01 ? 0 : Math.Clamp((center - from) * segment / lengthSquared, 0, 1);
                double near = 1 - (center - (from + segment * along)).Length / LineRadius;
                if (near <= 0) continue;

                int cell = row * _columns + column;
                _heat[cell] = Math.Max(_heat[cell], (float)Math.Min(1, near * 1.35));
            }
        }
    }

    private void StartRendering()
    {
        if (_renderingHooked) return;
        _renderingHooked = true;
        _lastTimestamp = Stopwatch.GetTimestamp();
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

        long now = Stopwatch.GetTimestamp();
        double dt = Math.Min((now - _lastTimestamp) / (double)Stopwatch.Frequency, 0.1);
        _lastTimestamp = now;
        _time += dt;

        float fade = (float)(dt * FadePerSecond);
        bool alive = false;
        for (int i = 0; i < _heat.Length; i++)
        {
            if (_heat[i] == 0) continue;
            _heat[i] -= fade;
            if (_heat[i] < VisibleLevel) _heat[i] = 0;
            else alive = true;
        }

        for (int i = _ripples.Count - 1; i >= 0; i--)
        {
            _ripples[i].Age += dt;
            if (_ripples[i].Radius >= _ripples[i].Kind.Radius) _ripples.RemoveAt(i);
        }

        Paint();
        if (!alive && _ripples.Count == 0) StopRendering();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_bitmap is null) return;
        dc.DrawImage(_bitmap, new Rect(0, 0, _bitmap.PixelWidth / _scale, _bitmap.PixelHeight / _scale));
    }

    private Int32Rect ActiveCells()
    {
        int left = _columns, top = _rows, right = -1, bottom = -1;

        void Include(int fromColumn, int fromRow, int toColumn, int toRow)
        {
            left = Math.Min(left, Math.Max(0, fromColumn));
            top = Math.Min(top, Math.Max(0, fromRow));
            right = Math.Max(right, Math.Min(_columns - 1, toColumn));
            bottom = Math.Max(bottom, Math.Min(_rows - 1, toRow));
        }

        for (int i = 0; i < _heat.Length; i++)
            if (_heat[i] > 0)
                Include(i % _columns, i / _columns, i % _columns, i / _columns);

        foreach (var ripple in _ripples)
        {
            double reach = ripple.Radius + ripple.Kind.Width * 2;
            Include((int)((ripple.Center.X - reach) / CellWidthDip), (int)((ripple.Center.Y - reach) / CellHeightDip),
                (int)((ripple.Center.X + reach) / CellWidthDip), (int)((ripple.Center.Y + reach) / CellHeightDip));
        }

        return right < left || bottom < top ? default : new Int32Rect(left, top, right - left + 1, bottom - top + 1);
    }

    private static Int32Rect Union(Int32Rect a, Int32Rect b)
    {
        if (a.IsEmpty) return b;
        if (b.IsEmpty) return a;
        int left = Math.Min(a.X, b.X);
        int top = Math.Min(a.Y, b.Y);
        return new Int32Rect(left, top,
            Math.Max(a.X + a.Width, b.X + b.Width) - left,
            Math.Max(a.Y + a.Height, b.Y + b.Height) - top);
    }

    private unsafe void Paint()
    {
        if (_bitmap is null) return;

        Int32Rect current = ActiveCells();
        Int32Rect area = Union(current, _painted);
        _painted = current;
        if (area.IsEmpty) return;

        _bitmap.Lock();
        try
        {
            byte* buffer = (byte*)_bitmap.BackBuffer;
            int stride = _bitmap.BackBufferStride;

            for (int row = area.Y; row < area.Y + area.Height; row++)
            {
                for (int column = area.X; column < area.X + area.Width; column++)
                {
                    uint[] tile = TileAt(column, row);
                    for (int line = 0; line < _tileHeight; line++)
                    {
                        var target = new Span<uint>(buffer + (row * _tileHeight + line) * stride + column * _tileWidth * 4, _tileWidth);
                        tile.AsSpan(line * _tileWidth, _tileWidth).CopyTo(target);
                    }
                }
            }

            _bitmap.AddDirtyRect(new Int32Rect(area.X * _tileWidth, area.Y * _tileHeight, area.Width * _tileWidth, area.Height * _tileHeight));
        }
        finally
        {
            _bitmap.Unlock();
        }
    }

    private uint[] TileAt(int column, int row)
    {
        double level = _heat[row * _columns + column];
        if (_ripples.Count > 0)
            level = Math.Max(level, WaveLevel((column + 0.5) * CellWidthDip, (row + 0.5) * CellHeightDip));
        if (level < VisibleLevel) return _empty;

        int hash = unchecked((column * 73856093) ^ (row * 19349663)) & 0x7FFFFFFF;
        int symbol = level < DotLevel ? 2 : ((hash >> 3) + (int)(_time * GlyphFlipsPerSecond + hash % 7 / 7.0)) % 2;
        int tone = Math.Clamp((int)(level * Tones), 0, Tones - 1);
        return _tiles[symbol * Tones + tone];
    }

    private double WaveLevel(double x, double y)
    {
        double level = 0;
        foreach (var ripple in _ripples)
        {
            if (ripple.Age < 0) continue;
            double dx = x - ripple.Center.X;
            double dy = y - ripple.Center.Y;
            double offset = (Math.Sqrt(dx * dx + dy * dy) - ripple.Radius) / ripple.Kind.Width;
            if (Math.Abs(offset) > 2) continue;
            level = Math.Max(level, Math.Exp(-offset * offset) * ripple.Fade * ripple.Kind.Strength);
        }
        return level;
    }
}
