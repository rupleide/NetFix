using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NetFix.Models;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using HorizontalAlignment = System.Windows.HorizontalAlignment;

namespace NetFix;

public partial class MainWindow
{
    private readonly Dictionary<string, Color> _coverTintCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(Color, double), BitmapSource> _underGlowCache = [];

    private Border GlowGroup(UIElement content, double topMargin = 0, double padding = 4)
    {
        var card = FaqGroup(content, topMargin, padding);
        AddCardGlow(card, GrayTileGlow());
        return card;
    }

    private BitmapSource DialogGlow(DialogTone tone) => tone switch
    {
        DialogTone.Error => TileGlow(Controls.CardGlow.Danger, Controls.CardGlow.DangerPeak),
        DialogTone.Warning or DialogTone.Success => TileGlow(DialogToneColor(tone), Controls.CardGlow.TonedPeak),
        _ => NeutralDialogGlow()
    };

    private BitmapSource NeutralDialogGlow() => TileGlow(Controls.CardGlow.Gray, PanelGlowPeak);

    private void AddCardGlow(Border card, BitmapSource glow)
    {
        Controls.CardGlow.Wrap(card, glow);
    }

    private static void WrapWithGlow(Border card, UIElement? content, BitmapSource glow)
    {
        card.Child = content;
        Controls.CardGlow.Wrap(card, glow);
    }

    private void ApplyGlowToCards(DependencyObject root, double peak = 0)
    {
        var surface = (Brush)FindResource("BrushSurface");
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(root);
        var glow = peak > 0 ? TileGlow(NetFix.Services.ThemeService.Rgb(0xD4, 0xD4, 0xD8), peak) : GrayTileGlow();
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            if (node is Border card && ReferenceEquals(card.Background, surface) && card.CornerRadius.TopLeft >= 20)
                AddCardGlow(card, glow);
            foreach (object child in LogicalTreeHelper.GetChildren(node))
                if (child is DependencyObject next) queue.Enqueue(next);
        }
    }

    private const double HomeGlowPeak = 11;
    private const double PanelGlowPeak = 13;

    private void ApplyHomeGlow()
    {
        var glow = TileGlow(NetFix.Services.ThemeService.Rgb(0xD4, 0xD4, 0xD8), HomeGlowPeak);
        foreach (var button in new[] { StrategyCard, ServicesCard, QuickTelegramBtn, QuickAppBtn, MainLogBlock })
            button.Tag = glow;
        ApplyGlowToCards(MainPage, HomeGlowPeak);
        AddCardGlow(LogDrawer, glow);
    }

    private Color CoverTint(NoteMap map)
    {
        string key = map.LevelDir ?? map.Title ?? "track";
        if (_coverTintCache.TryGetValue(key, out var cached)) return cached;
        var tint = AverageTint(TrackCover(map));
        _coverTintCache[key] = tint;
        return tint;
    }

    private static Color AverageTint(ImageSource source)
    {
        var fallback = NetFix.Services.ThemeService.Rgb(0xE4, 0xE4, 0xE7);
        if (source is not BitmapSource bitmap || bitmap.PixelWidth < 1 || bitmap.PixelHeight < 1) return fallback;
        try
        {
            const int side = 16;
            var scaled = new TransformedBitmap(bitmap, new ScaleTransform((double)side / bitmap.PixelWidth, (double)side / bitmap.PixelHeight));
            var converted = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);
            int width = converted.PixelWidth, height = converted.PixelHeight;
            var pixels = new byte[width * height * 4];
            converted.CopyPixels(pixels, width * 4, 0);
            double r = 0, g = 0, b = 0, total = 0;
            for (int i = 0; i < pixels.Length; i += 4)
            {
                double pb = pixels[i], pg = pixels[i + 1], pr = pixels[i + 2], pa = pixels[i + 3] / 255.0;
                if (pa < 0.05) continue;
                double max = Math.Max(pr, Math.Max(pg, pb)), min = Math.Min(pr, Math.Min(pg, pb));
                double weight = pa * (0.15 + (max <= 0 ? 0 : (max - min) / max));
                r += pr * weight;
                g += pg * weight;
                b += pb * weight;
                total += weight;
            }
            if (total <= 0) return fallback;
            return Brighten(r / total, g / total, b / total);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Цвет обложки не определён: {ex.Message}");
            return fallback;
        }
    }

    private static Color Brighten(double r, double g, double b)
    {
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double delta = max - min;
        double saturation = max <= 0 ? 0 : delta / max;
        double hue = 0;
        if (delta > 0)
        {
            if (max == r) hue = ((g - b) / delta) % 6;
            else if (max == g) hue = (b - r) / delta + 2;
            else hue = (r - g) / delta + 4;
            hue *= 60;
            if (hue < 0) hue += 360;
        }
        if (saturation < 0.08) return NetFix.Services.ThemeService.Rgb(0xE4, 0xE4, 0xE7);
        saturation = Math.Clamp(saturation, 0.25, 0.85);
        double value = Math.Clamp(max / 255.0 + 0.35, 0.6, 0.95);
        double c = value * saturation, x = c * (1 - Math.Abs(hue / 60 % 2 - 1)), m = value - c;
        (double rr, double gg, double bb) = (int)(hue / 60) switch
        {
            0 => (c, x, 0.0),
            1 => (x, c, 0.0),
            2 => (0.0, c, x),
            3 => (0.0, x, c),
            4 => (x, 0.0, c),
            _ => (c, 0.0, x)
        };
        return Color.FromRgb((byte)Math.Round((rr + m) * 255), (byte)Math.Round((gg + m) * 255), (byte)Math.Round((bb + m) * 255));
    }

    private BitmapSource UnderGlow(Color tint)
    {
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var key = (Color.FromRgb((byte)(tint.R / 8 * 8), (byte)(tint.G / 8 * 8), (byte)(tint.B / 8 * 8)), scale);
        if (_underGlowCache.TryGetValue(key, out var cached)) return cached;
        if (_underGlowCache.Count > 24) _underGlowCache.Clear();
        int width = Math.Max(2, (int)Math.Round(UnderGlowWidth * scale)), height = Math.Max(2, (int)Math.Round(UnderGlowHeight * scale));
        var bitmap = BuildGlowBitmap(width, height, key.Item1, UnderGlowPeak, scale, 23, (x, y) =>
        {
            double dx = (x + 0.5 - width / 2.0) / (width / 2.0), dy = (y + 0.5 - height / 2.0) / (height / 2.0);
            return Math.Sqrt(dx * dx + dy * dy);
        }, 0.85);
        _underGlowCache[key] = bitmap;
        return bitmap;
    }

    private static BitmapSource BuildGlowBitmap(int width, int height, Color tint, double peakAlpha, double scale, int seed, Func<int, int, double> distance, double power = 1.6) =>
        Controls.CardGlow.Build(width, height, tint, peakAlpha, scale, seed, distance, power);

    private const double UnderGlowWidth = 620;
    private const double UnderGlowHeight = 120;
    private const double UnderGlowPeak = 57;
}
