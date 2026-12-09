using System.Windows;
using System.Windows.Media;

using Point = System.Windows.Point;

namespace NetFix.Controls;

internal sealed class AsciiGlyphMatcher
{
    public const int Regions = 6;
    private const string Symbols = "·.:'`^-_=+~<>/\\|()v0123456789←↑→↓↔↕↖↗↘↙";
    private const double EmSize = 100;
    private const int SamplesPerAxis = 7;
    private const double AscentShare = 0.80;
    private const double CellHeightShare = 1.04;

    private readonly ushort[] _glyphs;
    private readonly float[] _vectors;

    public AsciiGlyphMatcher(GlyphTypeface typeface)
    {
        var glyphs = new List<ushort>();
        var vectors = new List<float>();
        foreach (char symbol in Symbols)
        {
            if (!typeface.CharacterToGlyphMap.TryGetValue(symbol, out ushort glyph)) continue;
            var outline = typeface.GetGlyphOutline(glyph, EmSize, EmSize);
            double width = typeface.AdvanceWidths[glyph] * EmSize;
            glyphs.Add(glyph);
            for (int region = 0; region < Regions; region++)
                vectors.Add(Coverage(outline, width, region));
        }

        _glyphs = [.. glyphs];
        _vectors = [.. vectors];
        NormalizeByRegion();
    }

    public ushort Match(ReadOnlySpan<float> sample)
    {
        int best = 0;
        float bestDistance = float.MaxValue;
        for (int i = 0; i < _glyphs.Length; i++)
        {
            float distance = 0;
            for (int region = 0; region < Regions; region++)
            {
                float delta = _vectors[i * Regions + region] - sample[region];
                distance += delta * delta;
            }
            if (distance >= bestDistance) continue;
            bestDistance = distance;
            best = i;
        }
        return _glyphs[best];
    }

    private static float Coverage(Geometry outline, double width, int region)
    {
        int column = region % 2;
        int row = region / 2;
        double height = EmSize * CellHeightShare;
        double centerX = width * (column == 0 ? 0.28 : 0.72);
        double centerY = -EmSize * AscentShare + height * ((row + 0.5) / 3 + (column == 0 ? 0.035 : -0.035));
        double radius = width * 0.27;

        int inside = 0, total = 0;
        for (int i = 0; i < SamplesPerAxis; i++)
        {
            for (int j = 0; j < SamplesPerAxis; j++)
            {
                double dx = (i + 0.5) / SamplesPerAxis * 2 - 1;
                double dy = (j + 0.5) / SamplesPerAxis * 2 - 1;
                if (dx * dx + dy * dy > 1) continue;
                total++;
                if (outline.FillContains(new Point(centerX + dx * radius, centerY + dy * radius))) inside++;
            }
        }
        return total == 0 ? 0 : inside / (float)total;
    }

    private void NormalizeByRegion()
    {
        for (int region = 0; region < Regions; region++)
        {
            float max = 0;
            for (int i = 0; i < _glyphs.Length; i++)
                max = Math.Max(max, _vectors[i * Regions + region]);
            if (max <= 0) continue;
            for (int i = 0; i < _glyphs.Length; i++)
                _vectors[i * Regions + region] /= max;
        }
    }
}
