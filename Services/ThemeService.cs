using System.Windows;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using Shape = System.Windows.Shapes.Shape;

namespace NetFix.Services;

public static class ThemeService
{
    public const string Dark = "Dark";
    public const string Light = "Light";
    public const string FollowSystem = "System";
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string AppsUseLightThemeValue = "AppsUseLightTheme";
    private const string ColorKeyPrefix = "Nc_";
    private const double ShadowRoom = 12;

    private static readonly IReadOnlyDictionary<string, Color> LightPalette = new Dictionary<string, Color>
    {
        ["ColorBackground"] = Color.FromRgb(0xEC, 0xEF, 0xF5),
        ["ColorSurface"] = Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF),
        ["ColorSurfaceHover"] = Color.FromArgb(0xFF, 0xF5, 0xF7, 0xFB),
        ["ColorSurfacePressed"] = Color.FromArgb(0xFF, 0xE6, 0xE9, 0xF0),
        ["ColorBorder"] = Color.FromArgb(0xFF, 0xD9, 0xDC, 0xE5),
        ["ColorBorderHover"] = Color.FromArgb(0xFF, 0xB9, 0xBD, 0xC9),
        ["ColorTextPrimary"] = Color.FromRgb(0x1C, 0x20, 0x24),
        ["ColorTextSecondary"] = Color.FromRgb(0x60, 0x64, 0x6C),
        ["ColorTextMuted"] = Color.FromRgb(0x66, 0x6A, 0x74),
        ["ColorSuccess"] = Color.FromRgb(0x13, 0x73, 0x33),
        ["ColorWarning"] = Color.FromRgb(0x97, 0x5A, 0x04),
        ["ColorDanger"] = Color.FromRgb(0xC8, 0x1E, 0x1E),
        ["Nc_ScrimDim"] = Color.FromArgb(0x59, 0, 0, 0),
        ["Nc_ShadowBlack"] = Color.FromArgb(0x40, 0, 0, 0),
        ["Nc_ScrimPickerEdge"] = Color.FromArgb(0, 0, 0, 0),
        ["Nc_ScrimPickerTop"] = Color.FromArgb(0x33, 0, 0, 0),
        ["Nc_ScrimPickerMid"] = Color.FromArgb(0x40, 0, 0, 0),
        ["Nc_ScrimPickerBottom"] = Color.FromArgb(0x20, 0, 0, 0),
        ["ColorBorderStrong"] = Color.FromRgb(0x76, 0x77, 0x85),
        ["ColorOutlineHover"] = Color.FromRgb(0xEE, 0xF2, 0xF8),
        ["ColorOutlinePress"] = Color.FromRgb(0xDE, 0xE6, 0xF2),
        ["ColorSelectedCardFill"] = Color.FromArgb(0x12, 0x1D, 0x4E, 0xD8),
        ["ColorSelectedCardBorder"] = Color.FromArgb(0x99, 0x1D, 0x4E, 0xD8),
        ["ColorPopupBorder"] = Color.FromRgb(0xC3, 0xC8, 0xD4),
        ["ColorSwitchTrack"] = Color.FromRgb(0xE3, 0xE6, 0xEE),
        ["ColorSwitchThumb"] = Color.FromRgb(0x6B, 0x6F, 0x7B),
        ["ColorSwitchThumbOn"] = Color.FromRgb(0xFF, 0xFF, 0xFF),
        ["ColorInputBackground"] = Color.FromRgb(0xF3, 0xF5, 0xF9),
        ["ColorFocusRing"] = Color.FromRgb(0x1D, 0x4E, 0xD8),
        ["ColorCaret"] = Color.FromRgb(0x18, 0x18, 0x1B),
        ["ColorSelection"] = Color.FromRgb(0x3B, 0x82, 0xF6),
        ["ColorScrollThumb"] = Color.FromRgb(0x8F, 0x94, 0xA3),
        ["ColorScrollThumbHover"] = Color.FromRgb(0x6B, 0x70, 0x7D),
        ["ColorSliderThumb"] = Color.FromRgb(0x1D, 0x4E, 0xD8),
        ["ColorSliderFill"] = Color.FromRgb(0x1D, 0x4E, 0xD8),
        ["ColorPrimaryFill"] = Color.FromRgb(0x1D, 0x4E, 0xD8),
        ["ColorPrimaryRing"] = Color.FromRgb(0x1A, 0x43, 0xBA),
        ["ColorOnPrimary"] = Color.FromRgb(0xFF, 0xFF, 0xFF),
        ["ColorToolTipBackground"] = Color.FromRgb(0xFF, 0xFF, 0xFF),
        ["ColorToolTipBorder"] = Color.FromRgb(0xC9, 0xCE, 0xDA),
        ["ColorToolTipTitle"] = Color.FromRgb(0x1C, 0x20, 0x24),
        ["ColorToolTipBody"] = Color.FromRgb(0x50, 0x54, 0x5C),
        ["ColorCaptionHover"] = Color.FromRgb(0xE4, 0xE7, 0xEF),
        ["ColorCloseHover"] = Color.FromRgb(0xDC, 0x26, 0x26),
        ["ColorCaptionGlyph"] = Color.FromRgb(0x18, 0x18, 0x1B),
        ["ColorScrim"] = Color.FromArgb(LightScrimAlpha, 0x18, 0x18, 0x1B),
        ["ColorPrimaryHover"] = Color.FromArgb(0x24, 0x00, 0x00, 0x00),
        ["ColorPrimaryPress"] = Color.FromArgb(0x38, 0x00, 0x00, 0x00),
        ["ColorCaptionPress"] = Color.FromArgb(0x38, 0x00, 0x00, 0x00),
        ["ColorCaptionSoftPress"] = Color.FromArgb(0x1C, 0x0F, 0x17, 0x2A),
        ["ColorCardPress"] = Color.FromArgb(0x12, 0x1E, 0x29, 0x50)
    };

    private static readonly IReadOnlyDictionary<uint, uint> LightOverrides = new Dictionary<uint, uint>
    {
        [0xFF161616] = 0xFFECEFF5,
        [0xFF1E1E1E] = 0xFFFFFFFF,
        [0xFF222226] = 0xFFEEF2F8,
        [0xFF252525] = 0xFFEEF2F8,
        [0xFF262626] = 0xFFEEF2F8,
        [0xFF333333] = 0xFFD0D6E1,
        [0xFFF4F4F5] = 0xFF18181B,
        [0xFFE4E4E7] = 0xFF27272A,
        [0xFFA1A1AA] = 0xFF4A4E58,
        [0xFF999999] = 0xFF50545E,
        [0xFF888888] = 0xFF575B65,
        [0xFF8A8A93] = 0xFF575B65,
        [0xFF8A8A90] = 0xFF575B65,
        [0xFF777777] = 0xFF5F636D,
        [0xFF77777A] = 0xFF5F636D,
        [0xFF71717A] = 0xFF5F636D,
        [0xFF6B7280] = 0xFF5F636D,
        [0xFF666666] = 0xFF5F636D,
        [0xFF666669] = 0xFF5F636D,
        [0xFF555555] = 0xFF666A74,
        [0xFF555558] = 0xFF666A74,
        [0xFF52525B] = 0xFF666A74,
        [0xFF3B82F6] = 0xFF1D4ED8,
        [0xFF2563EB] = 0xFF1D4ED8,
        [0xFF60A5FA] = 0xFF1D63D8,
        [0xFF93C5FD] = 0xFF1D5FC4,
        [0xFF6366F1] = 0xFF4F46E5,
        [0xFF818CF8] = 0xFF4F52E0,
        [0xFF7C6AF7] = 0xFF5B45E0,
        [0xFFA78BFA] = 0xFF6D3FE0,
        [0xFF8B5CF6] = 0xFF6D28D9,
        [0xFFA855F7] = 0xFF7E22CE,
        [0xFF22C55E] = 0xFF137333,
        [0xFF21C155] = 0xFF147A3A,
        [0xFF16A34A] = 0xFF147A3A,
        [0xFF1EA34D] = 0xFF147A3A,
        [0xFF4ADE80] = 0xFF147A3A,
        [0xFFEF4444] = 0xFFCB2020,
        [0xFFF43F5E] = 0xFFD01345,
        [0xFFEAB308] = 0xFF975A04,
        [0xFFF59E0B] = 0xFFAD4E08,
        [0xFFFB923C] = 0xFFC2410C,
        [0xFFF97316] = 0xFFC2410C,
        [0xFFE84D8A] = 0xFFC21D63,
        [0xFF06B6D4] = 0xFF0E7490,
        [0xFF0891B2] = 0xFF0E7490
    };

    private static readonly (double Level, uint Light)[] SurfaceRamp =
    [
        (0, 0xFFFFFF), (10, 0xF7F8FB), (18, 0xF3F5F9), (22, 0xECEFF5), (25, 0xFFFFFF), (32, 0xFFFFFF), (34, 0xF3F5F9),
        (38, 0xF3F5F9), (40, 0xE8EBF2), (46, 0xE8EBF2), (51, 0xDDE0E9), (58, 0xD6D9E3), (63, 0xD1D5E0), (77, 0xC3C7D2)
    ];

    private static readonly (double Dark, double Light)[] LuminanceCurve =
    [
        (0.30, 0.78), (0.35, 0.72), (0.45, 0.56), (0.63, 0.31), (0.80, 0.16), (0.957, 0.085), (1.00, 0.07)
    ];

    private const double LightScrimAlphaFactor = 0.5;
    private const byte LightScrimAlpha = 0x4D;
    private const double TranslucentWhiteAlphaExponent = 1.7;
    private const double DarkTintMaxLightness = 0.28;
    private const double NeutralMaxSaturation = 0.12;
    private const double SurfaceMaxLightness = 0.30;
    private const double FaintAlphaKnee = 0.024;
    private const double FaintAlphaKneeBoost = 0.065;
    private const double FaintAlphaLimit = 0.10;
    private const byte VividTintAlphaLimit = 0x60;
    private const byte VeilRed = 0x1E;
    private const byte VeilGreen = 0x29;
    private const byte VeilBlue = 0x50;
    private const double CardMinRadius = 14;
    private const double CardMinWidth = 60;
    private const double CardMinHeight = 40;
    private const int NeutralChannelSpread = 30;
    private const double GlowMinSaturation = 0.8;
    private const double GlowMinLightness = 0.42;
    private const double GlowMaxLightness = 0.52;
    private static readonly Color NeutralGlowTint = Color.FromRgb(0x3B, 0x82, 0xF6);

    private static Dictionary<string, Color>? _darkPalette;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Shape, Tuple<System.Windows.Media.Brush?, System.Windows.Media.Brush?>> RestingBrushes = new();

    public static string Current { get; private set; } = Dark;

    public static bool IsLight => Current == Light;

    public static void Apply(string? theme)
    {
        var resources = System.Windows.Application.Current?.Resources;
        if (resources is null) return;

        var target = Resolve(theme);
        Current = target;
        _darkPalette ??= CaptureDarkPalette(resources);

        foreach (var (key, color) in _darkPalette)
            SetInOwner(resources, key, target == Light ? ResolveLight(key, color) : color);
    }

    public static string Resolve(string? theme) => theme switch
    {
        Light => Light,
        FollowSystem => WindowsUsesLightTheme() ? Light : Dark,
        _ => Dark
    };

    public static bool WindowsUsesLightTheme()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue(AppsUseLightThemeValue) is int value && value != 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Не удалось узнать тему Windows: {ex.Message}");
            return false;
        }
    }

    public static void EnableCardShadows()
    {
        EventManager.RegisterClassHandler(typeof(System.Windows.Controls.Border), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler(OnBorderSized));
        EventManager.RegisterClassHandler(typeof(System.Windows.Controls.ScrollViewer), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler(OnScrollViewerSized));
    }

    public static void EnableCloseGlyphContrast()
    {
        var buttons = typeof(System.Windows.Controls.Button);
        EventManager.RegisterClassHandler(buttons, UIElement.MouseEnterEvent, new System.Windows.Input.MouseEventHandler(OnButtonEnter));
        EventManager.RegisterClassHandler(buttons, UIElement.MouseLeaveEvent, new System.Windows.Input.MouseEventHandler(OnButtonLeave));
    }

    private static void OnButtonEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button button || !IsCloseButton(button)) return;
        foreach (var glyph in Glyphs(button))
        {
            RestingBrushes.TryAdd(glyph, Tuple.Create<System.Windows.Media.Brush?, System.Windows.Media.Brush?>(glyph.Stroke, glyph.Fill));
            if (glyph.Stroke is not null) glyph.SetCurrentValue(Shape.StrokeProperty, System.Windows.Media.Brushes.White);
            if (glyph.Fill is not null) glyph.SetCurrentValue(Shape.FillProperty, System.Windows.Media.Brushes.White);
        }
    }

    private static void OnButtonLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button button || !IsCloseButton(button)) return;
        foreach (var glyph in Glyphs(button))
        {
            if (!RestingBrushes.TryGetValue(glyph, out var resting)) continue;
            glyph.SetCurrentValue(Shape.StrokeProperty, resting.Item1);
            glyph.SetCurrentValue(Shape.FillProperty, resting.Item2);
            RestingBrushes.Remove(glyph);
        }
    }

    private static bool IsCloseButton(System.Windows.Controls.Button button)
    {
        var style = button.Style;
        return style is not null
            && (ReferenceEquals(style, button.TryFindResource("CloseIconButton"))
                || ReferenceEquals(style, button.TryFindResource("CaptionCloseButton")));
    }

    private static IEnumerable<Shape> Glyphs(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent))
        {
            if (child is Shape shape)
            {
                yield return shape;
            }
            else if (child is DependencyObject nested)
            {
                foreach (var inner in Glyphs(nested)) yield return inner;
            }
        }
    }

    private static void OnBorderSized(object sender, SizeChangedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Border border || border.Effect is not null) return;
        if (border.CornerRadius.TopLeft < CardMinRadius || border.ActualWidth < CardMinWidth || border.ActualHeight < CardMinHeight) return;
        var surface = System.Windows.Application.Current.Resources["BrushSurface"];
        if (!ReferenceEquals(border.Background, surface) || IsInsideCard(border, surface)) return;
        var shadow = new System.Windows.Media.Effects.DropShadowEffect
        {
            Color = Color.FromRgb(VeilRed, VeilGreen, VeilBlue),
            Opacity = 0.14,
            BlurRadius = 16,
            ShadowDepth = 3,
            Direction = 270
        };
        shadow.Freeze();
        border.Effect = shadow;
    }

    private static readonly DependencyProperty ShadowRoomAddedProperty =
        DependencyProperty.RegisterAttached("ShadowRoomAdded", typeof(bool), typeof(ThemeService), new PropertyMetadata(false));

    private static void OnScrollViewerSized(object sender, SizeChangedEventArgs e)
    {
        if (sender is not System.Windows.Controls.ScrollViewer viewer || viewer.TemplatedParent is not null) return;
        if (viewer.HorizontalScrollBarVisibility is System.Windows.Controls.ScrollBarVisibility.Auto or System.Windows.Controls.ScrollBarVisibility.Visible) return;
        if (viewer.Content is not FrameworkElement content || content is not (System.Windows.Controls.Panel or System.Windows.Controls.ItemsControl)) return;
        if ((bool)content.GetValue(ShadowRoomAddedProperty)) return;
        content.SetValue(ShadowRoomAddedProperty, true);

        double left = Math.Max(0, ShadowRoom - content.Margin.Left - viewer.Padding.Left);
        double right = Math.Max(0, ShadowRoom - content.Margin.Right - viewer.Padding.Right);
        if (left == 0 && right == 0) return;

        var inner = content.Margin;
        content.Margin = new Thickness(inner.Left + left, inner.Top, inner.Right + right, inner.Bottom);
        var outer = viewer.Margin;
        viewer.Margin = new Thickness(outer.Left - left, outer.Top, outer.Right - right, outer.Bottom);
    }

    private static bool IsInsideCard(DependencyObject element, object surface)
    {
        for (var parent = VisualTreeHelper.GetParent(element); parent is not null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is System.Windows.Controls.Border outer && ReferenceEquals(outer.Background, surface)) return true;
        }
        return false;
    }

    public static bool IsNeutral(Color color) =>
        Math.Max(color.R, Math.Max(color.G, color.B)) - Math.Min(color.R, Math.Min(color.G, color.B)) < NeutralChannelSpread;

    public static Color LightGlowTint(Color color)
    {
        if (IsNeutral(color)) return NeutralGlowTint;
        var (hue, saturation, lightness) = ToHsl(color);
        return FromHsl(color.A, hue, Math.Max(saturation, GlowMinSaturation), Math.Clamp(lightness, GlowMinLightness, GlowMaxLightness));
    }

    public static Color Rgb(byte r, byte g, byte b) => Map(Color.FromRgb(r, g, b));

    public static Color White => Map(Colors.White);

    public static Color PrimaryFill => IsLight ? LightPalette["ColorPrimaryFill"] : Color.FromRgb(0xF4, 0xF4, 0xF5);

    public static Color OnPrimary => IsLight ? LightPalette["ColorOnPrimary"] : Color.FromRgb(0x16, 0x16, 0x16);

    public static System.Windows.Media.Brush WhiteBrush => new SolidColorBrush(White);

    public static SolidColorBrush Brush(string hex)
    {
        var parsed = (Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);
        return new SolidColorBrush(Map(parsed));
    }

    public static Color Argb(byte a, byte r, byte g, byte b) => Map(Color.FromArgb(a, r, g, b));

    public static Color Scrim(byte darkAlpha) => IsLight
        ? Color.FromArgb((byte)Math.Round(darkAlpha * LightScrimAlphaFactor), 0x18, 0x18, 0x1B)
        : Color.FromArgb(darkAlpha, 0, 0, 0);

    public static Color Map(Color color)
    {
        if (!IsLight) return color;

        if (color is { R: 0, G: 0, B: 0, A: > 0 and < 255 })
            return Scrim(color.A);

        var (hue, saturation, lightness) = ToHsl(color);
        if (color.A < VividTintAlphaLimit && saturation >= NeutralMaxSaturation && lightness >= DarkTintMaxLightness)
            return color;

        uint opaque = 0xFF000000 | ((uint)color.R << 16) | ((uint)color.G << 8) | color.B;
        if (LightOverrides.TryGetValue(opaque, out var overridden))
            return Color.FromArgb(color.A, (byte)(overridden >> 16), (byte)(overridden >> 8), (byte)overridden);

        if (saturation < NeutralMaxSaturation)
        {
            if (color.A < 255 && lightness > 0.9)
                return Color.FromArgb(BoostTranslucentAlpha(color.A), VeilRed, VeilGreen, VeilBlue);
            if (lightness <= SurfaceMaxLightness)
                return Surface(color.A, lightness * 255);
            byte channel = (byte)Math.Round(Interpolate(lightness) * 255);
            return Cool(color.A, channel);
        }

        if (lightness < DarkTintMaxLightness)
            return FromHsl(color.A, hue, Math.Min(0.75, saturation), 0.95 - lightness * 0.25);

        double darkened = Math.Min(lightness, 0.34);
        return FromHsl(color.A, hue, Math.Min(1, saturation + 0.05), darkened);
    }

    private static Color Cool(byte alpha, byte value)
    {
        double k = Math.Clamp((252 - value) / 40.0, 0, 1);
        return Color.FromArgb(alpha,
            (byte)Math.Clamp(value - 3 * k, 0, 255),
            (byte)Math.Clamp(value - 1 * k, 0, 255),
            (byte)Math.Clamp(value + 4 * k, 0, 255));
    }

    private static byte BoostTranslucentAlpha(byte alpha)
    {
        double opacity = alpha / 255.0;
        double strong = 1 - Math.Pow(1 - Math.Max(opacity, FaintAlphaLimit), TranslucentWhiteAlphaExponent);
        if (opacity >= FaintAlphaLimit) return (byte)Math.Round(255 * strong);
        double faint = opacity < FaintAlphaKnee
            ? opacity * FaintAlphaKneeBoost / FaintAlphaKnee
            : FaintAlphaKneeBoost + (opacity - FaintAlphaKnee) * (strong - FaintAlphaKneeBoost) / (FaintAlphaLimit - FaintAlphaKnee);
        return (byte)Math.Round(255 * faint);
    }

    private static Color Surface(byte alpha, double level)
    {
        for (int i = 1; i < SurfaceRamp.Length; i++)
        {
            var (x1, high) = SurfaceRamp[i];
            if (level > x1 + 0.5) continue;
            var (x0, low) = SurfaceRamp[i - 1];
            double t = Math.Clamp((level - x0) / (x1 - x0), 0, 1);
            byte Mix(int shift) => (byte)Math.Round(((low >> shift) & 0xFF) * (1 - t) + ((high >> shift) & 0xFF) * t);
            return Color.FromArgb(alpha, Mix(16), Mix(8), Mix(0));
        }
        uint last = SurfaceRamp[^1].Light;
        return Color.FromArgb(alpha, (byte)(last >> 16), (byte)(last >> 8), (byte)last);
    }

    private static bool SetInOwner(ResourceDictionary dictionary, string key, Color color)
    {
        foreach (var merged in dictionary.MergedDictionaries)
        {
            if (SetInOwner(merged, key, color)) return true;
        }
        if (!dictionary.Contains(key)) return false;
        dictionary[key] = color;
        return true;
    }

    private static Color ResolveLight(string key, Color dark)
    {
        if (LightPalette.TryGetValue(key, out var fixedLight)) return fixedLight;
        return Map(dark);
    }

    private static Dictionary<string, Color> CaptureDarkPalette(ResourceDictionary resources)
    {
        var captured = new Dictionary<string, Color>();
        foreach (var key in LightPalette.Keys)
        {
            if (resources[key] is Color color)
                captured[key] = color;
        }
        CaptureGenerated(resources, captured);
        return captured;
    }

    private static void CaptureGenerated(ResourceDictionary dictionary, Dictionary<string, Color> captured)
    {
        foreach (var entry in dictionary.Keys)
        {
            if (entry is string key && key.StartsWith(ColorKeyPrefix, StringComparison.Ordinal) && dictionary[key] is Color color)
                captured[key] = color;
        }
        foreach (var merged in dictionary.MergedDictionaries)
            CaptureGenerated(merged, captured);
    }

    private static double Interpolate(double lightness)
    {
        for (int i = 1; i < LuminanceCurve.Length; i++)
        {
            var (x1, y1) = LuminanceCurve[i];
            if (lightness > x1) continue;
            var (x0, y0) = LuminanceCurve[i - 1];
            double t = (lightness - x0) / (x1 - x0);
            return y0 + (y1 - y0) * t;
        }
        return LuminanceCurve[^1].Light;
    }

    private static (double Hue, double Saturation, double Lightness) ToHsl(Color color)
    {
        double r = color.R / 255.0, g = color.G / 255.0, b = color.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double lightness = (max + min) / 2;
        double delta = max - min;
        if (delta < 1e-9) return (0, 0, lightness);
        double saturation = lightness > 0.5 ? delta / (2 - max - min) : delta / (max + min);
        double hue = max == r ? (g - b) / delta + (g < b ? 6 : 0)
            : max == g ? (b - r) / delta + 2
            : (r - g) / delta + 4;
        return (hue / 6, saturation, lightness);
    }

    private static Color FromHsl(byte alpha, double hue, double saturation, double lightness)
    {
        double q = lightness < 0.5 ? lightness * (1 + saturation) : lightness + saturation - lightness * saturation;
        double p = 2 * lightness - q;
        byte Channel(double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            double v = t < 1.0 / 6 ? p + (q - p) * 6 * t
                : t < 0.5 ? q
                : t < 2.0 / 3 ? p + (q - p) * (2.0 / 3 - t) * 6
                : p;
            return (byte)Math.Round(v * 255);
        }
        return Color.FromArgb(alpha, Channel(hue + 1.0 / 3), Channel(hue), Channel(hue - 1.0 / 3));
    }
}
