using System.Globalization;
using System.Windows;
using System.Windows.Media;

using Brush = System.Windows.Media.Brush;
using FlowDirection = System.Windows.FlowDirection;
using FontFamily = System.Windows.Media.FontFamily;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace NetFix.Controls;

public sealed class VectorText : FrameworkElement
{
    private static Brush DefaultForeground()
    {
        if (!NetFix.Services.ThemeService.IsLight) return System.Windows.Media.Brushes.White;
        var brush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x18, 0x18, 0x1B));
        brush.Freeze();
        return brush;
    }

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(VectorText),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, OnTextAppearanceChanged));

    public static readonly DependencyProperty FontFamilyProperty = DependencyProperty.Register(
        nameof(FontFamily), typeof(FontFamily), typeof(VectorText),
        new FrameworkPropertyMetadata(new FontFamily("Segoe UI"), FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, OnTextAppearanceChanged));

    public static readonly DependencyProperty FontSizeProperty = DependencyProperty.Register(
        nameof(FontSize), typeof(double), typeof(VectorText),
        new FrameworkPropertyMetadata(14.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, OnTextAppearanceChanged));

    public static readonly DependencyProperty FontWeightProperty = DependencyProperty.Register(
        nameof(FontWeight), typeof(FontWeight), typeof(VectorText),
        new FrameworkPropertyMetadata(FontWeights.Normal, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, OnTextAppearanceChanged));

    public static readonly DependencyProperty ForegroundProperty = DependencyProperty.Register(
        nameof(Foreground), typeof(Brush), typeof(VectorText),
        new FrameworkPropertyMetadata(DefaultForeground(), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TextTrimmingProperty = DependencyProperty.Register(
        nameof(TextTrimming), typeof(TextTrimming), typeof(VectorText),
        new FrameworkPropertyMetadata(TextTrimming.None, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, OnTextAppearanceChanged));

    public static readonly DependencyProperty OpticalCenterProperty = DependencyProperty.Register(
        nameof(OpticalCenter), typeof(bool), typeof(VectorText),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    private Geometry? _geometry;
    private double _opticalOffsetY;
    private Size _textSize;
    private double _maxWidth = double.PositiveInfinity;

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public FontFamily FontFamily
    {
        get => (FontFamily)GetValue(FontFamilyProperty);
        set => SetValue(FontFamilyProperty, value);
    }

    public double FontSize
    {
        get => (double)GetValue(FontSizeProperty);
        set => SetValue(FontSizeProperty, value);
    }

    public FontWeight FontWeight
    {
        get => (FontWeight)GetValue(FontWeightProperty);
        set => SetValue(FontWeightProperty, value);
    }

    public bool OpticalCenter
    {
        get => (bool)GetValue(OpticalCenterProperty);
        set => SetValue(OpticalCenterProperty, value);
    }

    public TextTrimming TextTrimming
    {
        get => (TextTrimming)GetValue(TextTrimmingProperty);
        set => SetValue(TextTrimmingProperty, value);
    }

    public Brush Foreground
    {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    private static void OnTextAppearanceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is VectorText text) text._geometry = null;
    }

    private void EnsureGeometry()
    {
        if (_geometry is not null) return;

        var formatted = new FormattedText(
            Text ?? "",
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            new Typeface(FontFamily, FontStyles.Normal, FontWeight, FontStretches.Normal),
            FontSize,
            System.Windows.Media.Brushes.White,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);

        if (TextTrimming != TextTrimming.None && !double.IsInfinity(_maxWidth) && _maxWidth > 0)
        {
            formatted.MaxTextWidth = _maxWidth;
            formatted.MaxLineCount = 1;
            formatted.Trimming = TextTrimming;
        }

        _textSize = new Size(formatted.WidthIncludingTrailingWhitespace, formatted.Height);
        var typeface = new Typeface(FontFamily, FontStyles.Normal, FontWeight, FontStretches.Normal);
        double capsHeight = typeface.CapsHeight * FontSize;
        _opticalOffsetY = formatted.Height / 2 - (formatted.Baseline - capsHeight / 2);
        var geometry = formatted.BuildGeometry(new Point(0, 0));
        geometry.Freeze();
        _geometry = geometry;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (TextTrimming != TextTrimming.None && !_maxWidth.Equals(availableSize.Width))
        {
            _maxWidth = availableSize.Width;
            _geometry = null;
        }
        EnsureGeometry();
        return _textSize;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        EnsureGeometry();
        if (_geometry is null) return;

        if (OpticalCenter)
        {
            drawingContext.PushTransform(new TranslateTransform(0, Math.Round(_opticalOffsetY * 2) / 2));
            drawingContext.DrawGeometry(Foreground, null, _geometry);
            drawingContext.Pop();
            return;
        }

        drawingContext.DrawGeometry(Foreground, null, _geometry);
    }
}
