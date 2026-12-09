using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;

using Point = System.Windows.Point;

namespace NetFix.Controls;

public sealed partial class AsciiShapeBackground
{
    private void CollectShape(double width, double height)
    {
        for (int i = 0; i < BucketCount; i++)
        {
            _indices[i].Clear();
            _offsets[i].Clear();
        }

        double centerX = width * CenterXFraction;
        double centerY = height * CenterYFraction;
        double smaller = Math.Min(width, height);

        switch (_shape)
        {
            case AsciiShape.Cube:
                CollectCube(width, height);
                break;
            case AsciiShape.Heart:
                CollectCloud(centerX, centerY, smaller * HeartSizeFraction * HeartPulse(), Turn(10, _spin * 85, 0));
                break;
            case AsciiShape.Skull:
                double unit = Math.Min(width * SkullSizeByWidth, height * SkullSizeByHeight);
                double sway = Math.Sin(_spin * 2.2) * 38;
                double nod = 4 + Math.Sin(_time * 0.7) * 9;
                CollectCloud(centerX - width * SkullSideOffset, centerY, unit, Turn(nod, 24 + sway, 0));
                CollectCloud(centerX + width * SkullSideOffset, centerY, unit, Turn(nod, -24 + sway, 0));
                break;
            default:
                CollectCloud(centerX, centerY, smaller * KnotSizeFraction, Turn(24 * Math.Sin(_time * 0.4), 34 * Math.Sin(_time * 0.29), _spin * 60));
                break;
        }
    }

    private double HeartPulse()
    {
        double phase = _time * HeartBeatsPerSecond % 1.0;
        double first = Math.Exp(-Math.Pow((phase - 0.12) / 0.06, 2));
        double second = Math.Exp(-Math.Pow((phase - 0.36) / 0.07, 2));
        return 1 + 0.09 * first + 0.05 * second;
    }

    private static Matrix3D Turn(double pitch, double yaw, double roll)
    {
        var rotation = Matrix3D.Identity;
        rotation.Rotate(new Quaternion(new Vector3D(0, 0, 1), roll));
        rotation.Rotate(new Quaternion(new Vector3D(0, 1, 0), yaw));
        rotation.Rotate(new Quaternion(new Vector3D(1, 0, 0), pitch));
        return rotation;
    }

    private void CollectCloud(double centerX, double centerY, double unit, Matrix3D rotation)
    {
        double cellWidth = LowQuality ? 9 : 6.5;
        double cellHeight = LowQuality ? 15 : 11;
        double subWidth = cellWidth / 2;
        double subHeight = cellHeight / 3;
        double reach = unit * 1.75;
        int columns = (int)Math.Ceiling(reach / cellWidth) * 2 + 2;
        int rows = (int)Math.Ceiling(reach / cellHeight) * 2 + 2;
        int subColumns = columns * 2;
        int subRows = rows * 3;
        int subCells = subColumns * subRows;
        if (_depths.Length < subCells)
        {
            _depths = new double[subCells];
            _inks = new float[subCells];
        }
        Array.Fill(_depths, double.PositiveInfinity, 0, subCells);
        Array.Clear(_inks, 0, subCells);

        double distance = unit * CameraDistanceFactor;
        var halfway = LightDirection + new Vector3D(0, 0, -1);
        halfway.Normalize();

        foreach (var point in AsciiShapeClouds.For(_shape))
        {
            Vector3D position = rotation.Transform(new Vector3D(point.Position.X, -point.Position.Y, -point.Position.Z)) * unit;
            Vector3D normal = rotation.Transform(new Vector3D(point.Normal.X, -point.Normal.Y, -point.Normal.Z));
            double depth = position.Z + distance;
            double facing = -(normal.X * position.X + normal.Y * position.Y + normal.Z * depth);
            if (facing <= 0) continue;

            double scale = distance / depth;
            int column = (int)Math.Floor(position.X * scale / subWidth) + columns;
            int row = (int)Math.Floor(position.Y * scale / subHeight) + subRows / 2;
            if (column < 0 || column >= subColumns || row < 0 || row >= subRows) continue;

            int cell = row * subColumns + column;
            if (position.Z >= _depths[cell]) continue;
            _depths[cell] = position.Z;
            _inks[cell] = Ink(normal, halfway, point.Hollow);
        }

        Span<float> sample = stackalloc float[AsciiGlyphMatcher.Regions];
        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                float peak = 0, sum = 0;
                for (int region = 0; region < AsciiGlyphMatcher.Regions; region++)
                {
                    float ink = _inks[(row * 3 + region / 2) * subColumns + column * 2 + region % 2];
                    sample[region] = ink;
                    peak = Math.Max(peak, ink);
                    sum += ink;
                }
                if (peak < 0.04f) continue;

                for (int region = 0; region < AsciiGlyphMatcher.Regions; region++)
                    sample[region] = MathF.Pow(sample[region] / peak, 1.9f) * peak;

                int tone = Math.Clamp((int)(sum / AsciiGlyphMatcher.Regions * ToneCount * 1.1f), 0, ToneCount - 1);
                var drawAt = new Point(centerX + (column - columns / 2) * cellWidth,
                    -(centerY + (row - rows / 2.0) * cellHeight + cellHeight * 0.78));
                _indices[ToneBucket + tone].Add(Matcher!.Match(sample));
                _offsets[ToneBucket + tone].Add(drawAt);
            }
        }
    }

    private static float Ink(Vector3D normal, Vector3D halfway, bool hollow)
    {
        if (hollow) return LightTheme ? 1f : 0.05f;

        double diffuse = Math.Max(0, Vector3D.DotProduct(normal, LightDirection));
        double shine = Math.Pow(Math.Max(0, Vector3D.DotProduct(normal, halfway)), 22);
        double rim = Math.Pow(1 - Math.Min(1, Math.Abs(normal.Z)), 3);
        double light = 0.10 + 0.72 * Math.Pow(diffuse, 1.35) + 0.45 * shine + 0.22 * rim;
        return (float)Math.Clamp(LightTheme ? 1.05 - light : light, 0.12, 1);
    }

    private void AddShaded(Vector3D normal, int hash, Point drawAt)
    {
        double lambert = Math.Max(0, Vector3D.DotProduct(normal, LightDirection));
        int shade = Math.Clamp((int)(lambert * 4.2), 0, ShadeGlyphs.Length - 1);
        int tick = (int)(_time * GlyphChangesPerSecond + hash % 97 / 97.0);
        string set = ShadeGlyphs[shade];
        Add(shade, set[(int)((uint)(hash / 97 + tick * 31) % (uint)set.Length)], drawAt);
    }

    private void CollectCube(double width, double height)
    {
        double cellWidth = LowQuality ? 15 : 11;
        double cellHeight = LowQuality ? 20 : 15;
        double half = Math.Min(width, height) * HalfSizeFraction;
        double distance = half * CameraDistanceFactor;
        double centerX = width * CenterXFraction;
        double centerY = height * CenterYFraction;
        double reach = half * 2.0;
        double edgeWidth = cellWidth * 0.75 / half;

        var rotation = Matrix3D.Identity;
        rotation.Rotate(new Quaternion(new Vector3D(0, 0, 1), 12 * Math.Sin(_time * 0.19)));
        rotation.Rotate(new Quaternion(new Vector3D(0, 1, 0), _spin * 180 / Math.PI));
        rotation.Rotate(new Quaternion(new Vector3D(1, 0, 0), 28 + 16 * Math.Sin(_time * 0.23)));
        var inverse = rotation;
        inverse.Invert();

        Vector3D origin = inverse.Transform(new Vector3D(0, 0, -distance));
        int columns = (int)Math.Ceiling(reach / cellWidth);
        int rows = (int)Math.Ceiling(reach / cellHeight);
        Span<double> point = stackalloc double[3];

        for (int row = -rows; row <= rows; row++)
        {
            for (int column = -columns; column <= columns; column++)
            {
                double screenX = column * cellWidth;
                double screenY = row * cellHeight;
                Vector3D direction = inverse.Transform(new Vector3D(screenX, screenY, distance));
                if (!Intersect(origin, direction, half, out double enter, out double exit, out int axis)) continue;

                var drawAt = new Point(centerX + screenX - cellWidth / 2, -(centerY + screenY + cellHeight / 3));
                int hash = unchecked((column * 73856093) ^ (row * 19349663) ^ (axis * 83492791)) & 0x7FFFFFFF;

                Fill(point, origin + direction * enter, half);
                double u = Math.Abs(point[(axis + 1) % 3]);
                double v = Math.Abs(point[(axis + 2) % 3]);
                if (Math.Max(u, v) > 1 - edgeWidth)
                {
                    int along = u > v ? (axis + 2) % 3 : (axis + 1) % 3;
                    Add(EdgeBucket, EdgeGlyph(rotation, along), drawAt);
                    continue;
                }

                Fill(point, origin + direction * exit, half);
                if (IsNearEdge(point, edgeWidth * 0.8))
                {
                    Add(BackEdgeBucket, BackGlyphs[0], drawAt);
                    continue;
                }

                Vector3D hit = origin + direction * enter;
                double side = Math.Sign(axis == 0 ? hit.X : axis == 1 ? hit.Y : hit.Z);
                var normal = new Vector3D(axis == 0 ? side : 0, axis == 1 ? side : 0, axis == 2 ? side : 0);
                AddShaded(rotation.Transform(normal), hash, drawAt);
            }
        }
    }

    private void Add(int bucket, char symbol, Point offset)
    {
        if (!Glyphs!.CharacterToGlyphMap.TryGetValue(symbol, out ushort index)) return;
        _indices[bucket].Add(index);
        _offsets[bucket].Add(offset);
    }

    private static char EdgeGlyph(Matrix3D rotation, int along)
    {
        Vector3D axis = rotation.Transform(new Vector3D(along == 0 ? 1 : 0, along == 1 ? 1 : 0, along == 2 ? 1 : 0));
        double angle = Math.Atan2(axis.Y, axis.X) * 180 / Math.PI;
        if (angle < 0) angle += 180;
        return angle switch
        {
            < 22.5 or >= 157.5 => EdgeGlyphs[0],
            < 67.5 => EdgeGlyphs[2],
            < 112.5 => EdgeGlyphs[1],
            _ => EdgeGlyphs[3]
        };
    }

    private static void Fill(Span<double> target, Vector3D point, double half)
    {
        target[0] = point.X / half;
        target[1] = point.Y / half;
        target[2] = point.Z / half;
    }

    private static bool IsNearEdge(ReadOnlySpan<double> point, double edgeWidth)
    {
        int extreme = 0;
        for (int i = 0; i < 3; i++)
            if (Math.Abs(point[i]) > 1 - edgeWidth) extreme++;
        return extreme >= 2;
    }

    private static bool Intersect(Vector3D origin, Vector3D direction, double half, out double enter, out double exit, out int enterAxis)
    {
        enter = double.NegativeInfinity;
        exit = double.PositiveInfinity;
        enterAxis = 0;
        for (int axis = 0; axis < 3; axis++)
        {
            double o = axis == 0 ? origin.X : axis == 1 ? origin.Y : origin.Z;
            double d = axis == 0 ? direction.X : axis == 1 ? direction.Y : direction.Z;
            if (Math.Abs(d) < 1e-9)
            {
                if (Math.Abs(o) > half) return false;
                continue;
            }

            double near = (-half - o) / d;
            double far = (half - o) / d;
            if (near > far) (near, far) = (far, near);
            if (near > enter)
            {
                enter = near;
                enterAxis = axis;
            }
            exit = Math.Min(exit, far);
        }
        return enter <= exit && exit > 0;
    }
}
