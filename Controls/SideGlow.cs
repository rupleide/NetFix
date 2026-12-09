using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using Color = System.Windows.Media.Color;
using HorizontalAlignment = System.Windows.HorizontalAlignment;

namespace NetFix.Controls;

public sealed class SideGlow : Grid
{
    private const double NeutralPeak = 20;
    private const double TintedPeak = 26;
    private const double PillInset = 5;
    public static readonly Color Running = NetFix.Services.ThemeService.Rgb(0x22, 0xC5, 0x5E);
    private readonly Border _fill = new() { CornerRadius = new CornerRadius(12), Margin = new Thickness(PillInset, 0, 0, 0) };
    private readonly Border _outline;
    private readonly Border _bar;
    private readonly ScaleTransform _barScale = new(1, 0);
    private Color _tint = NetFix.Services.ThemeService.White;
    private bool _active;
    private bool _fromRight;

    public SideGlow()
    {
        IsHitTestVisible = false;
        Opacity = 0;

        _outline = new Border { CornerRadius = _fill.CornerRadius, Margin = _fill.Margin, BorderThickness = new Thickness(1) };
        _bar = new Border
        {
            Width = 2,
            Height = 22,
            CornerRadius = new CornerRadius(0, 2, 2, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            RenderTransformOrigin = new(0.5, 0.5),
            RenderTransform = _barScale
        };
        Children.Add(_fill);
        Children.Add(_outline);
        Children.Add(_bar);
        PaintAccent();

        _fill.SizeChanged += (_, _) => PaintFill();
    }

    public double Inset
    {
        get => _fill.Margin.Left;
        set => _fill.Margin = _outline.Margin = new Thickness(value, 0, 0, 0);
    }

    public double Radius
    {
        get => _fill.CornerRadius.TopLeft;
        set => _fill.CornerRadius = _outline.CornerRadius = new CornerRadius(value);
    }

    public double BarShift
    {
        get => -_bar.Margin.Left;
        set => _bar.Margin = new Thickness(-value, 0, 0, 0);
    }

    public bool FromRight
    {
        get => _fromRight;
        set
        {
            _fromRight = value;
            PaintAccent();
            PaintFill();
        }
    }

    public Color Tint
    {
        get => _tint;
        set
        {
            if (_tint == value) return;
            _tint = value;
            PaintAccent();
            PaintFill();
        }
    }

    private void PaintAccent()
    {
        bool light = NetFix.Services.ThemeService.IsLight;
        var edge = light ? NetFix.Services.ThemeService.LightGlowTint(_tint) : _tint;
        var accent = light && NetFix.Services.ThemeService.IsNeutral(_tint) ? edge : _tint;
        var outline = new LinearGradientBrush { StartPoint = new(_fromRight ? 1 : 0, 0), EndPoint = new(_fromRight ? 0 : 1, 0) };
        outline.GradientStops.Add(new GradientStop(Color.FromArgb(0x30, edge.R, edge.G, edge.B), 0));
        outline.GradientStops.Add(new GradientStop(Color.FromArgb(0x0D, edge.R, edge.G, edge.B), 0.45));
        outline.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, edge.R, edge.G, edge.B), 0.8));
        outline.Freeze();
        _outline.BorderBrush = outline;
        var solid = new SolidColorBrush(accent);
        solid.Freeze();
        _bar.Background = solid;
        _bar.Effect = new DropShadowEffect { Color = accent, BlurRadius = 8, ShadowDepth = 0, Opacity = 0.35 };
    }

    public void SetActive(bool active)
    {
        if (_active == active) return;
        _active = active;
        if (active)
        {
            if (_fill.Background is null) PaintFill();
            BeginAnimation(OpacityProperty, Appear(1, 0.24));
            _barScale.BeginAnimation(ScaleTransform.ScaleYProperty, Appear(1, 0.32));
            return;
        }
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromSeconds(0.26)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
        _barScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0, TimeSpan.FromSeconds(0.22)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } });
    }

    private static DoubleAnimationUsingKeyFrames Appear(double value, double seconds) => new()
    {
        KeyFrames = { new SplineDoubleKeyFrame(value, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(seconds)), new KeySpline(0.32, 0.72, 0, 1)) }
    };

    private void PaintFill()
    {
        if (!_active)
        {
            _fill.Background = null;
            return;
        }
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int width = (int)Math.Round(_fill.ActualWidth * scale);
        int height = (int)Math.Round(_fill.ActualHeight * scale);
        if (width < 1 || height < 1) return;
        _fill.Background = new ImageBrush(CardGlow.Build(width, height, _tint, _tint == NetFix.Services.ThemeService.White ? NeutralPeak : TintedPeak, scale, 23, (x, y) =>
        {
            double dx = (_fromRight ? width - x - 0.5 : x + 0.5) / (width * 0.75), dy = (y + 0.5 - height / 2.0) / (height * 1.3);
            return Math.Sqrt(dx * dx + dy * dy);
        }, 1.2));
    }
}
