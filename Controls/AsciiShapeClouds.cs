using System.Windows.Media.Media3D;

namespace NetFix.Controls;

internal readonly record struct ShapePoint(Vector3D Position, Vector3D Normal, bool Hollow);

internal static class AsciiShapeClouds
{
    private const double Bound = 1.4;
    private const double CoarseStep = 0.08;
    private const int Subdivisions = 5;
    private const int KnotSegments = 900;
    private const int KnotSides = 80;
    private const double KnotThickness = 0.17;
    private const double GradientStep = 0.002;

    private static readonly Lazy<ShapePoint[]> HeartCloud = new(() => Build(Heart, null));
    private static readonly Lazy<ShapePoint[]> SkullCloud = new(() => Build(Skull, IsSkullHollow));
    private static readonly Lazy<ShapePoint[]> KnotCloud = new(BuildKnot);

    public static ShapePoint[] For(AsciiShape shape) => shape switch
    {
        AsciiShape.Heart => HeartCloud.Value,
        AsciiShape.Skull => SkullCloud.Value,
        _ => KnotCloud.Value
    };

    private static ShapePoint[] Build(Func<double, double, double, double> field, Func<Vector3D, bool>? isHollow)
    {
        var points = new List<ShapePoint>();
        double fineStep = CoarseStep / Subdivisions;
        int steps = (int)(Bound * 2 / CoarseStep);
        for (int i = 0; i < steps; i++)
        {
            for (int j = 0; j < steps; j++)
            {
                for (int k = 0; k < steps; k++)
                {
                    var corner = new Vector3D(-Bound + i * CoarseStep, -Bound + j * CoarseStep, -Bound + k * CoarseStep);
                    var middle = corner + new Vector3D(CoarseStep, CoarseStep, CoarseStep) / 2;
                    if (!TryProject(field, middle, CoarseStep * 1.6, out _, out _)) continue;

                    for (int cell = 0; cell < Subdivisions * Subdivisions * Subdivisions; cell++)
                    {
                        var sample = corner + new Vector3D(
                            cell % Subdivisions + 0.5,
                            cell / Subdivisions % Subdivisions + 0.5,
                            cell / (Subdivisions * Subdivisions) + 0.5) * fineStep;
                        if (!TryProject(field, sample, fineStep * 0.5, out var position, out var normal)) continue;
                        points.Add(new ShapePoint(position, normal, isHollow?.Invoke(position) == true));
                    }
                }
            }
        }
        return [.. points];
    }

    private static bool TryProject(Func<double, double, double, double> field, Vector3D sample, double reach,
        out Vector3D position, out Vector3D normal)
    {
        position = normal = default;
        double value = field(sample.X, sample.Y, sample.Z);
        if (Math.Abs(value) > 0.9) return false;

        var gradient = Gradient(field, sample.X, sample.Y, sample.Z);
        double length = gradient.Length;
        if (length < 1e-6) return false;

        double distance = value / length;
        if (Math.Abs(distance) > reach) return false;

        normal = gradient / length;
        position = sample - normal * distance;
        return true;
    }

    private static ShapePoint[] BuildKnot()
    {
        var points = new ShapePoint[KnotSegments * KnotSides];
        for (int i = 0; i < KnotSegments; i++)
        {
            double t = i * Math.Tau / KnotSegments;
            var center = KnotCurve(t);
            var tangent = KnotCurve(t + 0.001) - KnotCurve(t - 0.001);
            tangent.Normalize();
            var side = Vector3D.CrossProduct(tangent, new Vector3D(0, 0, 1));
            side.Normalize();
            var up = Vector3D.CrossProduct(side, tangent);

            for (int j = 0; j < KnotSides; j++)
            {
                double angle = j * Math.Tau / KnotSides;
                var normal = side * Math.Cos(angle) + up * Math.Sin(angle);
                points[i * KnotSides + j] = new ShapePoint(center + normal * KnotThickness, normal, false);
            }
        }
        return points;
    }

    private static Vector3D KnotCurve(double t)
    {
        double radius = 0.82 + 0.30 * Math.Cos(3 * t);
        return new Vector3D(radius * Math.Cos(2 * t), radius * Math.Sin(2 * t), 0.34 * Math.Sin(3 * t));
    }

    private static Vector3D Gradient(Func<double, double, double, double> field, double x, double y, double z) => new(
        (field(x + GradientStep, y, z) - field(x - GradientStep, y, z)) / (2 * GradientStep),
        (field(x, y + GradientStep, z) - field(x, y - GradientStep, z)) / (2 * GradientStep),
        (field(x, y, z + GradientStep) - field(x, y, z - GradientStep)) / (2 * GradientStep));

    private static double Heart(double x, double y, double z)
    {
        double body = x * x + 2.25 * z * z + y * y - 1;
        double cube = y * y * y;
        return body * body * body - x * x * cube - 0.1125 * z * z * cube;
    }

    private static double Skull(double x, double y, double z)
    {
        double side = Math.Abs(x);

        double bone = Ellipsoid(x, y - 0.24, z + 0.08, 0.80, 0.76, 0.86);
        bone = Blend(bone, RoundBox(x, y + 0.27, z - 0.30, 0.42, 0.28, 0.30, 0.18), 0.16);
        bone = Blend(bone, Ellipsoid(side - 0.46, y + 0.23, z - 0.42, 0.21, 0.15, 0.24), 0.10);
        bone = Blend(bone, Ellipsoid(side - 0.30, y - 0.23, z - 0.70, 0.30, 0.09, 0.17), 0.08);

        double jaw = RoundBox(x, y + 0.86, z - 0.34, 0.36, 0.13, 0.25, 0.10);
        jaw = Blend(jaw, Capsule(side, y, z, new Vector3D(0.56, -0.25, -0.02), new Vector3D(0.38, -0.84, 0.24), 0.09), 0.10);
        bone = Math.Min(bone, jaw);
        bone = Math.Min(bone, RoundBox(x, y + 0.66, z - 0.40, 0.30, 0.14, 0.20, 0.06));

        bone = Math.Max(bone, -SkullCavities(x, y, z));
        bone = Math.Max(bone, -Ellipsoid(side - 0.94, y + 0.10, z - 0.28, 0.26, 0.34, 0.46));
        return bone;
    }

    private static double SkullCavities(double x, double y, double z)
    {
        double side = Math.Abs(x);
        double eyes = Ellipsoid(side - 0.32, y + 0.01, z - 0.84, 0.25, 0.22, 0.40);
        double noseLow = Ellipsoid(side - 0.05, y + 0.34, z - 0.80, 0.09, 0.11, 0.32);
        double noseHigh = Ellipsoid(x, y + 0.24, z - 0.80, 0.07, 0.12, 0.30);
        return Math.Min(eyes, Math.Min(noseLow, noseHigh));
    }

    private static bool IsSkullHollow(Vector3D point)
    {
        if (SkullCavities(point.X, point.Y, point.Z) < 0.025) return true;
        if (point.Z < 0.38 || Math.Abs(point.X) > 0.34) return false;
        if (Math.Abs(point.Y + 0.66) < 0.032) return true;

        bool teethRow = Math.Abs(point.Y + 0.66) < 0.15;
        double toothPhase = Math.Abs(point.X / 0.12 - Math.Round(point.X / 0.12));
        return teethRow && toothPhase < 0.13;
    }

    private static double Ellipsoid(double x, double y, double z, double rx, double ry, double rz)
    {
        double ux = x / rx, uy = y / ry, uz = z / rz;
        double k0 = Math.Sqrt(ux * ux + uy * uy + uz * uz);
        double vx = ux / rx, vy = uy / ry, vz = uz / rz;
        double k1 = Math.Sqrt(vx * vx + vy * vy + vz * vz);
        return k1 < 1e-9 ? -Math.Min(rx, Math.Min(ry, rz)) : k0 * (k0 - 1) / k1;
    }

    private static double RoundBox(double x, double y, double z, double hx, double hy, double hz, double round)
    {
        double qx = Math.Abs(x) - hx + round;
        double qy = Math.Abs(y) - hy + round;
        double qz = Math.Abs(z) - hz + round;
        double ox = Math.Max(qx, 0), oy = Math.Max(qy, 0), oz = Math.Max(qz, 0);
        return Math.Sqrt(ox * ox + oy * oy + oz * oz) + Math.Min(Math.Max(qx, Math.Max(qy, qz)), 0) - round;
    }

    private static double Capsule(double x, double y, double z, Vector3D from, Vector3D to, double radius)
    {
        var offset = new Vector3D(x, y, z) - from;
        var axis = to - from;
        double along = Math.Clamp(Vector3D.DotProduct(offset, axis) / axis.LengthSquared, 0, 1);
        return (offset - axis * along).Length - radius;
    }

    private static double Blend(double a, double b, double radius)
    {
        double h = Math.Max(radius - Math.Abs(a - b), 0) / radius;
        return Math.Min(a, b) - h * h * radius * 0.25;
    }
}
