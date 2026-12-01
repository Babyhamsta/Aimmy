using System.Collections.Immutable;
using System.Globalization;

namespace InputLogic;

internal readonly record struct CurvePoint(double X, double Y);

internal sealed class SensitivityCurve
{
    public const string ToggleKey = "Custom Sensitivity Curve";
    public const string PointsKey = "Sensitivity Curve Points";
    public const double Minimum = .01, Maximum = 1, DefaultSensitivity = .75;
    public const int MaxPoints = 8, Intervals = 256;

    public static readonly SensitivityCurve Flat = new([new(0, DefaultSensitivity), new(1, DefaultSensitivity)]);
    public static readonly SensitivityCurve PrecisionClose = new([new(0, .82), new(.45, .74), new(1, .62)]);
    public static readonly SensitivityCurve SnappyClose = new([new(0, .62), new(.50, .72), new(1, .80)]);
    public static readonly SensitivityCurve SCurve = new([new(0, .82), new(.30, .78), new(.70, .66), new(1, .60)]);
    public static readonly SensitivityCurve DeadzoneRamp = new([new(0, .86), new(.12, .84), new(.50, .72), new(1, .62)]);

    private readonly float[] _samples = new float[Intervals + 1];
    public ImmutableArray<CurvePoint> Points { get; }

    public SensitivityCurve(IEnumerable<CurvePoint> points)
    {
        var bounded = points.Select(p => p with { Y = Math.Clamp(p.Y, Minimum, Maximum) }).ToImmutableArray();
        if (bounded.Length is < 2 or > MaxPoints || bounded[0].X != 0 || bounded[^1].X != 1)
            throw new ArgumentException("Expected 2–8 points with endpoints at 0 and 1.", nameof(points));
        for (int i = 0; i < bounded.Length; i++)
            if (!double.IsFinite(bounded[i].Y) || (i > 0 && !(bounded[i].X > bounded[i - 1].X)))
                throw new ArgumentException("Expected finite points in strictly increasing distance order.", nameof(points));

        Points = bounded;
        Bake();
    }

    private void Bake()
    {
        int last = Points.Length - 1;
        Span<double> slopes = stackalloc double[last];
        Span<double> tangents = stackalloc double[last + 1];
        for (int i = 0; i < last; i++)
        {
            double slope = (Points[i + 1].Y - Points[i].Y) / (Points[i + 1].X - Points[i].X);
            slopes[i] = Math.Clamp(slope, -double.MaxValue, double.MaxValue);
        }
        tangents[0] = slopes[0];
        tangents[last] = slopes[^1];
        for (int i = 1; i < last; i++)
            tangents[i] = Math.Sign(slopes[i - 1]) == Math.Sign(slopes[i])
                ? .5 * slopes[i - 1] + .5 * slopes[i] : 0;

        // Fritsch–Carlson limiter. A flat secant pins both of its tangents to zero.
        for (int i = 0; i < last; i++)
        {
            double length = double.Hypot(tangents[i], tangents[i + 1]);
            double limit = 3 * Math.Abs(slopes[i]);
            if (length > limit)
            {
                double scale = limit / length;
                tangents[i] *= scale;
                tangents[i + 1] *= scale;
            }
        }

        int segment = 0;
        for (int i = 0; i <= Intervals; i++)
        {
            double x = (double)i / Intervals;
            while (x > Points[segment + 1].X) segment++;
            var a = Points[segment];
            var b = Points[segment + 1];
            double width = b.X - a.X;
            double t = (x - a.X) / width;
            double u = 1 - t;
            double y = (1 + 2 * t) * u * u * a.Y + (3 - 2 * t) * t * t * b.Y
                + t * u * width * (u * tangents[segment] - t * tangents[segment + 1]);
            _samples[i] = (float)Math.Clamp(y, Math.Min(a.Y, b.Y), Math.Max(a.Y, b.Y));
        }
    }

    public float Evaluate(float normalizedDistance)
    {
        if (!(normalizedDistance > 0)) return _samples[0]; // Includes NaN.
        if (normalizedDistance >= 1) return _samples[Intervals];
        float position = normalizedDistance * Intervals;
        int i = (int)position;
        return _samples[i] + (position - i) * (_samples[i + 1] - _samples[i]);
    }

    public string Serialize() => string.Join(",", Points.Select(p =>
        string.Create(CultureInfo.InvariantCulture, $"{p.X:R}:{p.Y:R}")));

    public static SensitivityCurve Deserialize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return Flat;
        var pairs = value.Split(',', MaxPoints + 1);
        if (pairs.Length is < 2 or > MaxPoints) return Flat;
        var points = new CurvePoint[pairs.Length];
        for (int i = 0; i < pairs.Length; i++)
        {
            var pair = pairs[i].AsSpan();
            int colon = pair.IndexOf(':');
            if (colon < 0 || !TryNumber(pair[..colon], out double x) || !TryNumber(pair[(colon + 1)..], out double y)
                || (i > 0 && x <= points[i - 1].X)) return Flat;
            points[i] = new(x, y);
        }
        return points[0].X == 0 && points[^1].X == 1 ? new(points) : Flat;
    }

    private static bool TryNumber(ReadOnlySpan<char> text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
}
