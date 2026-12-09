using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NetFix.Models;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Path = System.IO.Path;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace NetFix;

public partial class MainWindow
{
    private const int CoverWidth = 320;
    private const int CoverHeight = 180;
    private static readonly string[] CoverFileNames = ["cover.jpg", "cover.png", "cover.jpeg"];
    private readonly Dictionary<string, ImageSource> _coverCache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly Color[][] CoverPalettes =
    [
        [Color.FromRgb(0x2A, 0x08, 0x10), Color.FromRgb(0x7F, 0x12, 0x2A), Color.FromRgb(0xC8, 0x1E, 0x3C), Color.FromRgb(0xF4, 0x3F, 0x5E), Color.FromRgb(0xFF, 0x8A, 0x9E)],
        [Color.FromRgb(0x2B, 0x14, 0x02), Color.FromRgb(0x8A, 0x45, 0x05), Color.FromRgb(0xD9, 0x77, 0x06), Color.FromRgb(0xF5, 0x9E, 0x0B), Color.FromRgb(0xFC, 0xD3, 0x4D)],
        [Color.FromRgb(0x05, 0x22, 0x10), Color.FromRgb(0x0C, 0x5E, 0x2C), Color.FromRgb(0x16, 0x9A, 0x47), Color.FromRgb(0x22, 0xC5, 0x5E), Color.FromRgb(0x86, 0xEF, 0xAC)],
        [Color.FromRgb(0x14, 0x10, 0x33), Color.FromRgb(0x37, 0x2E, 0x7A), Color.FromRgb(0x5B, 0x50, 0xC8), Color.FromRgb(0x81, 0x8C, 0xF8), Color.FromRgb(0xC7, 0xD2, 0xFE)],
    ];

    private readonly Dictionary<(Color, double), BitmapSource> _tileGlowCache = [];

    private BitmapSource TileGlow(Color tint, double peakAlpha)
    {
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var key = (Color.FromRgb(tint.R, tint.G, tint.B), peakAlpha * 1000 + scale);
        if (_tileGlowCache.TryGetValue(key, out var cached)) return cached;
        var bitmap = Controls.CardGlow.Create(scale, tint, peakAlpha);
        _tileGlowCache[key] = bitmap;
        return bitmap;
    }

    private BitmapSource GrayTileGlow() => TileGlow(NetFix.Services.ThemeService.Rgb(0xD4, 0xD4, 0xD8), 11);

    private BitmapSource TrackTileGlow(NoteMap map) =>
        TileGlow(CoverPalettes[StableHash(map.Title ?? map.LevelDir ?? "track") % CoverPalettes.Length][3], 24);

    private static int StableHash(string text)
    {
        unchecked
        {
            int hash = (int)2166136261;
            foreach (char c in text) hash = (hash ^ c) * 16777619;
            return hash & int.MaxValue;
        }
    }

    private ImageSource TrackCover(NoteMap map)
    {
        string key = map.LevelDir ?? map.Title ?? "track";
        if (_coverCache.TryGetValue(key, out var cached)) return cached;
        var cover = LoadCustomCover(map.LevelDir) ?? GenerateCover(map.Title ?? key);
        _coverCache[key] = cover;
        return cover;
    }

    private void ForgetCover(NoteMap map) => ForgetCoverKey(map.LevelDir ?? map.Title ?? "track");

    private void ForgetCoverKey(string key)
    {
        _coverCache.Remove(key);
        _coverTintCache.Remove(key);
    }

    private static ImageSource? LoadCustomCover(string? dir)
    {
        if (dir is not null && File.Exists(dir) && dir.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            return LoadArchiveCover(dir);
        if (dir is null || !Directory.Exists(dir)) return null;
        try
        {
            string? file = CoverFileNames.Select(n => Path.Combine(dir, n)).FirstOrDefault(File.Exists)
                ?? Directory.GetFiles(dir).FirstOrDefault(f => f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".png", StringComparison.OrdinalIgnoreCase));
            if (file is null) return null;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.DecodePixelWidth = 480;
            image.UriSource = new Uri(file);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Обложка из {dir} не загрузилась: {ex.Message}");
            return null;
        }
    }

    private static ImageSource? LoadArchiveCover(string zipPath)
    {
        try
        {
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            var entry = CoverFileNames.Select(n => archive.Entries.FirstOrDefault(e => e.Name.Equals(n, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(e => e is not null);
            if (entry is null) return null;

            using var buffer = new MemoryStream();
            using (var source = entry.Open())
                source.CopyTo(buffer);
            buffer.Position = 0;

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 480;
            image.StreamSource = buffer;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Обложка из {zipPath} не загрузилась: {ex.Message}");
            return null;
        }
    }

    private ImageSource GenerateCover(string seedText)
    {
        int seed = StableHash(seedText);
        var palette = CoverPalettes[seed % CoverPalettes.Length];
        var random = new Random(seed);
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double w = CoverWidth, h = CoverHeight;

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(palette[0], palette[1], new Point(0, 0), new Point(1, 1)), null, new Rect(0, 0, w, h));
            switch ((seed / CoverPalettes.Length) % 4)
            {
                case 0: DrawWaves(dc, palette, random, w, h); break;
                case 1: DrawMountains(dc, palette, random, w, h); break;
                case 2: DrawArcs(dc, palette, random, w, h); break;
                default: DrawShards(dc, palette, random, w, h); break;
            }
        }

        int pw = (int)Math.Round(w * scale), ph = (int)Math.Round(h * scale);
        var target = new RenderTargetBitmap(pw, ph, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        target.Render(visual);
        var pixels = new byte[pw * ph * 4];
        target.CopyPixels(pixels, pw * 4, 0);
        var noise = new Random(seed ^ 0x5bd1e995);
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int n = (int)Math.Round((noise.NextDouble() - noise.NextDouble()) * 2.2);
            for (int c = 0; c < 3; c++) pixels[i + c] = (byte)Math.Clamp(pixels[i + c] + n, 0, pixels[i + 3]);
        }
        var bitmap = BitmapSource.Create(pw, ph, 96 * scale, 96 * scale, PixelFormats.Pbgra32, null, pixels, pw * 4);
        bitmap.Freeze();
        return bitmap;
    }

    private static Brush CoverBrush(Color a, Color b, double angle)
    {
        var brush = new LinearGradientBrush(a, b, angle);
        brush.Freeze();
        return brush;
    }

    private static void DrawWaves(DrawingContext dc, Color[] p, Random r, double w, double h)
    {
        for (int layer = 0; layer < 4; layer++)
        {
            double baseY = h * (0.25 + layer * 0.2) + r.NextDouble() * 12;
            double amp = 18 + r.NextDouble() * 22;
            double phase = r.NextDouble() * Math.PI * 2;
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(new Point(0, h), true, true);
                for (double x = 0; x <= w; x += 8)
                    g.LineTo(new Point(x, baseY + Math.Sin(x / w * Math.PI * 1.6 + phase) * amp), true, true);
                g.LineTo(new Point(w, h), true, true);
            }
            geometry.Freeze();
            dc.DrawGeometry(CoverBrush(p[Math.Min(4, layer + 1)], p[Math.Max(0, layer)], 90), null, geometry);
            var crest = new Pen(new SolidColorBrush(Color.FromArgb(0x55, p[4].R, p[4].G, p[4].B)), 1.2);
            crest.Freeze();
            dc.DrawGeometry(null, crest, geometry);
        }
    }

    private static void DrawMountains(DrawingContext dc, Color[] p, Random r, double w, double h)
    {
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x50, p[4].R, p[4].G, p[4].B)), null, new Point(w * (0.55 + r.NextDouble() * 0.3), h * 0.3), 34, 34);
        for (int layer = 0; layer < 4; layer++)
        {
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                double y0 = h * (0.45 + layer * 0.14);
                g.BeginFigure(new Point(0, h), true, true);
                g.LineTo(new Point(0, y0), true, true);
                double x = 0;
                while (x < w)
                {
                    x += 30 + r.NextDouble() * 50;
                    g.LineTo(new Point(Math.Min(w, x), y0 - 10 - r.NextDouble() * 40), true, true);
                    x += 20 + r.NextDouble() * 40;
                    g.LineTo(new Point(Math.Min(w, x), y0 + r.NextDouble() * 12), true, true);
                }
                g.LineTo(new Point(w, h), true, true);
            }
            geometry.Freeze();
            dc.DrawGeometry(CoverBrush(p[Math.Min(4, 3 - layer + 1)], p[Math.Max(0, 1 - layer + 1)], 70), null, geometry);
        }
    }

    private static void DrawArcs(DrawingContext dc, Color[] p, Random r, double w, double h)
    {
        var center = new Point(w * (r.NextDouble() < 0.5 ? 0.15 : 0.85), h * (0.9 + r.NextDouble() * 0.3));
        for (int i = 7; i >= 1; i--)
        {
            double radius = i * 34;
            var color = p[Math.Min(4, 1 + (i % 4))];
            dc.DrawEllipse(CoverBrush(color, p[Math.Max(0, (i % 4))], 45), null, center, radius, radius);
        }
        var ring = new Pen(new SolidColorBrush(Color.FromArgb(0x66, p[4].R, p[4].G, p[4].B)), 2);
        ring.Freeze();
        dc.DrawEllipse(null, ring, new Point(w * (0.3 + r.NextDouble() * 0.4), h * 0.35), 26, 26);
    }

    private static void DrawShards(DrawingContext dc, Color[] p, Random r, double w, double h)
    {
        for (int i = 0; i < 7; i++)
        {
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(new Point(r.NextDouble() * w, r.NextDouble() * h * 0.3), true, true);
                g.LineTo(new Point(r.NextDouble() * w, h * (0.4 + r.NextDouble() * 0.6)), true, true);
                g.LineTo(new Point(r.NextDouble() * w, h * (0.6 + r.NextDouble() * 0.4)), true, true);
            }
            geometry.Freeze();
            var a = p[1 + r.Next(4)];
            dc.DrawGeometry(CoverBrush(Color.FromArgb(0xD0, a.R, a.G, a.B), Color.FromArgb(0x60, p[1].R, p[1].G, p[1].B), r.Next(360)), null, geometry);
        }
    }
}
