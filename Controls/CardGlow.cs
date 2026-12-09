using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

using Color = System.Windows.Media.Color;

namespace NetFix.Controls;

public static class CardGlow
{
    public const double Radius = 150;
    public const double GroupPeak = 11;
    public const double SurfacePeak = 13;
    public const double DangerPeak = 30;
    public const double TonedPeak = 24;
    public static readonly Color Gray = NetFix.Services.ThemeService.Rgb(0xD4, 0xD4, 0xD8);
    public static readonly Color Danger = NetFix.Services.ThemeService.Rgb(0xEF, 0x44, 0x44);

    private const string MarkerKey = "NetFixCardGlow";

    public static BitmapSource Create(double scale, Color tint, double peakAlpha)
    {
        int size = Math.Max(2, (int)Math.Round(Radius * scale));
        return Build(size, size, tint, peakAlpha, scale, 11, (x, y) =>
        {
            double dx = x + 0.5, dy = size - y - 0.5;
            return Math.Sqrt(dx * dx + dy * dy) / size;
        });
    }

    public static BitmapSource Build(int width, int height, Color tint, double peakAlpha, double scale, int seed, Func<int, int, double> distance, double power = 1.6)
    {
        var pixels = new byte[width * height * 4];
        var random = new Random(seed);
        if (NetFix.Services.ThemeService.IsLight)
        {
            peakAlpha = LightPeak(tint, peakAlpha);
            tint = NetFix.Services.ThemeService.LightGlowTint(tint);
        }
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                double t = distance(x, y);
                double fall = t >= 1 ? 0 : Math.Pow(0.5 * (1 + Math.Cos(Math.PI * t)), power);
                double alpha = peakAlpha * fall;
                int i = (y * width + x) * 4;
                pixels[i + 3] = Dither(alpha, random);
                pixels[i] = Math.Min(Dither(alpha * tint.B / 255.0, random), pixels[i + 3]);
                pixels[i + 1] = Math.Min(Dither(alpha * tint.G / 255.0, random), pixels[i + 3]);
                pixels[i + 2] = Math.Min(Dither(alpha * tint.R / 255.0, random), pixels[i + 3]);
            }
        }
        var bitmap = BitmapSource.Create(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32, null, pixels, width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    private static double LightPeak(Color tint, double darkPeak) => NetFix.Services.ThemeService.IsNeutral(tint)
        ? Math.Clamp(darkPeak * 1.5, 14, 22)
        : Math.Clamp(darkPeak * 1.15, 18, 36);

    private static byte Dither(double value, Random random) =>
        (byte)Math.Clamp(Math.Floor(value + 0.5 + (random.NextDouble() - random.NextDouble())), 0, 255);

    public static void Wrap(Border card, BitmapSource glow)
    {
        ArgumentNullException.ThrowIfNull(card);
        if (card.Resources.Contains(MarkerKey)) return;
        var brush = new ImageBrush(glow) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Bottom, TileMode = TileMode.None };
        card.Resources[MarkerKey] = brush;
        UIElement? content = card.Child;
        card.Child = null;
        var host = new Grid();
        if (content is not null) host.Children.Add(content);
        var padding = card.Padding;
        double inner = Math.Max(0, card.CornerRadius.TopLeft - card.BorderThickness.Left);
        host.Children.Add(new Border
        {
            IsHitTestVisible = false,
            CornerRadius = new CornerRadius(inner),
            Margin = new Thickness(-padding.Left, -padding.Top, -padding.Right, -padding.Bottom),
            Background = brush
        });
        card.Child = host;
    }

    public static void Retint(Border card, BitmapSource glow)
    {
        ArgumentNullException.ThrowIfNull(card);
        if (card.Resources[MarkerKey] is ImageBrush brush) brush.ImageSource = glow;
        else Wrap(card, glow);
    }

    public static void Attach(Border card, Visual dpiSource, double peakAlpha = GroupPeak)
    {
        ArgumentNullException.ThrowIfNull(dpiSource);
        double scale = VisualTreeHelper.GetDpi(dpiSource).DpiScaleX;
        Wrap(card, Create(scale, Gray, peakAlpha));
    }
}
