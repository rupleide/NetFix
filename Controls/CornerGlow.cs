using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

using Color = System.Windows.Media.Color;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Image = System.Windows.Controls.Image;

namespace NetFix.Controls;

public static class CornerGlow
{
    public const double Size = 360;

    public static BitmapSource Create(double scale, Color? tint = null)
    {
        bool light = NetFix.Services.ThemeService.IsLight;
        double centerAlpha = light ? (tint is null ? 22.0 : 34.0) : (tint is null ? 14.0 : 30.0);
        double middleAlpha = light ? (tint is null ? 9.0 : 14.0) : (tint is null ? 6.0 : 12.0);
        Color color = tint ?? Color.FromRgb(255, 255, 255);
        if (light) color = NetFix.Services.ThemeService.LightGlowTint(color);
        double red = color.R / 255.0;
        double green = color.G / 255.0;
        double blue = color.B / 255.0;
        int size = Math.Max(2, (int)Math.Round(Size * scale));
        double half = size / 2.0;
        var pixels = new byte[size * size * 4];
        var random = new Random(7);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                double dx = x + 0.5 - half;
                double dy = y + 0.5 - half;
                double t = Math.Sqrt(dx * dx + dy * dy) / half;
                double alpha = t >= 1 ? 0
                    : t < 0.5 ? centerAlpha + (middleAlpha - centerAlpha) * (t / 0.5)
                    : middleAlpha * (1 - (t - 0.5) / 0.5);
                double noise = random.NextDouble() - random.NextDouble();
                byte value = (byte)Math.Clamp(Math.Floor(alpha + 0.5 + noise), 0, 255);
                int i = (y * size + x) * 4;
                pixels[i] = (byte)Math.Round(value * blue);
                pixels[i + 1] = (byte)Math.Round(value * green);
                pixels[i + 2] = (byte)Math.Round(value * red);
                pixels[i + 3] = value;
            }
        }
        var bitmap = BitmapSource.Create(size, size, 96 * scale, 96 * scale, PixelFormats.Pbgra32, null, pixels, size * 4);
        bitmap.Freeze();
        return bitmap;
    }

    public static void Attach(Image target)
    {
        ArgumentNullException.ThrowIfNull(target);
        target.Width = Size;
        target.Height = Size;
        target.HorizontalAlignment = HorizontalAlignment.Right;
        target.VerticalAlignment = VerticalAlignment.Top;
        target.Margin = new Thickness(0, -160, -160, 0);
        target.IsHitTestVisible = false;
        target.Stretch = Stretch.Fill;
        RenderOptions.SetBitmapScalingMode(target, BitmapScalingMode.NearestNeighbor);
        double scale = VisualTreeHelper.GetDpi(target).DpiScaleX;
        target.Source = Create(scale);
    }
}
