using System.Drawing;

namespace InputLogic
{
    internal static class MovementPaths
    {
        private static readonly int[] permutation = CreatePermutation();

        internal static bool IsBypassedByCurve(string? path) => path is "Cubic Bezier" or "Exponential";

        private static int[] CreatePermutation()
        {
            // perlin noise permutation table
            int[] seed = [
                151,160,137,91,90,15,131,13,201,95,96,53,194,233,7,225,
                140,36,103,30,69,142,8,99,37,240,21,10,23,190,6,148,
                247,120,234,75,0,26,197,62,94,252,219,203,117,35,11,32,
                57,177,33,88,237,149,56,87,174,20,125,136,171,168,68,175,
                74,165,71,134,139,48,27,166,77,146,158,231,83,111,229,122,
                60,211,133,230,220,105,92,41,55,46,245,40,244,102,143,54,
                65,25,63,161,1,216,80,73,209,76,132,187,208,89,18,169,
                200,196,135,130,116,188,159,86,164,100,109,198,173,186,3,64,
                52,217,226,250,124,123,5,202,38,147,118,126,255,82,85,212,
                207,206,59,227,47,16,58,17,182,189,28,42,223,183,170,213,
                119,248,152,2,44,154,163,70,221,153,101,155,167,43,172,9,
                129,22,39,253,19,98,108,110,79,113,224,232,178,185,112,104,
                218,246,97,228,251,34,242,193,238,210,144,12,191,179,162,241,
                81,51,145,235,249,14,239,107,49,192,214,31,181,199,106,157,
                184,84,204,176,115,121,50,45,127,4,150,254,138,236,205,93,
                222,114,67,29,24,72,243,141,128,195,78,66,215,61,156,180];
            return [.. seed, .. seed];
        }

        internal static PointF GetCommand(string path, PointF end, double sensitivity)
        {
            var start = PointF.Empty;
            double progress = 1 - sensitivity;
            return path switch
            {
                "Cubic Bezier" => CubicBezier(start, end, start, end, progress),
                "Exponential" => Exponential(start, end, progress + 0.2, 3.0),
                "Perlin Noise" => PerlinNoise(start, end, progress, 20, 0.5),
                _ => Lerp(start, end, progress)
            };
        }

        private static PointF CubicBezier(PointF start, PointF end, PointF control1, PointF control2, double t)
        {
            double u = 1 - t;
            double tt = t * t;
            double uu = u * u;

            double x = uu * u * start.X + 3 * uu * t * control1.X + 3 * u * tt * control2.X + tt * t * end.X;
            double y = uu * u * start.Y + 3 * uu * t * control1.Y + 3 * u * tt * control2.Y + tt * t * end.Y;

            return new PointF((float)x, (float)y);
        }

        private static PointF Lerp(PointF start, PointF end, double t)
        {
            return new PointF((float)(start.X + (end.X - start.X) * t),
                (float)(start.Y + (end.Y - start.Y) * t));
        }

        private static PointF Exponential(PointF start, PointF end, double t, double exponent = 2.0)
        {
            double progress = Math.Pow(t, exponent);
            double x = start.X + (end.X - start.X) * progress;
            double y = start.Y + (end.Y - start.Y) * progress;
            return new PointF((float)x, (float)y);
        }

        private static PointF PerlinNoise(PointF start, PointF end, double t, double amplitude = 10.0, double frequency = 0.1)
        {
            double baseX = start.X + (end.X - start.X) * t;
            double baseY = start.Y + (end.Y - start.Y) * t;

            double noiseX = Noise(t * frequency, 0) * amplitude;
            double noiseY = Noise(t * frequency, 100) * amplitude;

            double perpX = -(end.Y - start.Y);
            double perpY = end.X - start.X;
            double perpLength = Math.Sqrt(perpX * perpX + perpY * perpY);

            if (perpLength > 0)
            {
                perpX /= perpLength;
                perpY /= perpLength;
            }

            double finalX = baseX + perpX * noiseX + noiseY * 0.3;
            double finalY = baseY + perpY * noiseX + noiseY * 0.3;

            return new PointF((float)finalX, (float)finalY);
        }

        private static double Fade(double t)
        {
            return t * t * t * (t * (t * 6 - 15) + 10);
        }

        private static double Lerp(double a, double b, double t)
        {
            return a + t * (b - a);
        }

        private static double Grad(int hash, double x, double y)
        {
            int h = hash & 15;
            double u = h < 8 ? x : y;
            double v = h < 4 ? y : h == 12 || h == 14 ? x : 0;
            return ((h & 1) == 0 ? u : -u) + ((h & 2) == 0 ? v : -v);
        }

        private static double Noise(double x, double y)
        {
            double floorX = Math.Floor(x);
            double floorY = Math.Floor(y);
            int X = (int)floorX & 255;
            int Y = (int)floorY & 255;

            x -= floorX;
            y -= floorY;

            double u = Fade(x);
            double v = Fade(y);

            int A = permutation[X] + Y;
            int AA = permutation[A];
            int AB = permutation[A + 1];
            int B = permutation[X + 1] + Y;
            int BA = permutation[B];
            int BB = permutation[B + 1];

            return Lerp(Lerp(Grad(permutation[AA], x, y),
                           Grad(permutation[BA], x - 1, y), u),
                      Lerp(Grad(permutation[AB], x, y - 1),
                           Grad(permutation[BB], x - 1, y - 1), u), v);
        }
    }
}
