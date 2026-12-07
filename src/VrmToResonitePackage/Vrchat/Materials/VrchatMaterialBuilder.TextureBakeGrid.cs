using System.Numerics;
using Elements.Core;

namespace VrmToResonitePackage.Vrchat;

internal static partial class VrchatMaterialBuilder
{
    internal sealed record BakedImage(Elements.Assets.Bitmap2D Pixels, Vector2 Offset)
    {
        public Vector2 Scale { get; init; } = Vector2.One;
    }

    private sealed class TextureBakeLayout
    {
        private readonly TextureBakeAxis u = new(), v = new();

        public void Include(BakeTexture texture, Vector2 scale, Vector2 offset, float angle = 0)
        {
            if (texture == null) return;
            var sampler = texture.Sampler;
            // A quarter turn exchanges the two source axes. Rotation is around UV (0.5,0.5).
            float turns = angle / (MathF.PI / 2);
            if (turns == MathF.Truncate(turns) && Math.Abs(turns) <= 4)
            {
                int quarter = ((int)turns + 4) % 4;
                bool swap = quarter % 2 != 0;
                if (quarter is 2 or 3) { scale.X = -scale.X; offset.X = 1 - offset.X; }
                if (quarter is 1 or 2) { scale.Y = -scale.Y; offset.Y = 1 - offset.Y; }
                u.Include(swap ? texture.VaryingHeight : texture.VaryingWidth, scale.X, offset.X, sampler.Point,
                    swap ? sampler.WrapV : sampler.WrapU);
                v.Include(swap ? texture.VaryingWidth : texture.VaryingHeight, scale.Y, offset.Y, sampler.Point,
                    swap ? sampler.WrapU : sampler.WrapV);
                return;
            }
            if (!float.IsFinite(offset.X) || !float.IsFinite(offset.Y))
                throw new InvalidOperationException("Nonfinite layer offset.");
            double sin = Math.Abs(Math.Sin(angle)), cos = Math.Abs(Math.Cos(angle));
            double width = texture.VaryingWidth, height = texture.VaryingHeight;
            u.IncludeProjection(Math.Abs((double)scale.X) * (width * cos + height * sin), sampler.Point);
            v.IncludeProjection(Math.Abs((double)scale.Y) * (width * sin + height * cos), sampler.Point);
        }

        public TextureBakeGrid Resolve(string label, BakeSampler output, bool canMove = true,
            bool reduceOversized = false)
        {
            var (width, x) = u.Resolve(label, canMove && output.WrapU <= 0, reduceOversized, output.Point);
            var (height, y) = v.Resolve(label, canMove && output.WrapV <= 0, reduceOversized, output.Point);
            return new(width, height, new(x, y));
        }
    }
}

// Offset is added by the output material and subtracted while sampling the source.
internal readonly record struct TextureBakeGrid(int Width, int Height, Vector2 Offset)
{
    public Vector2 SourceUV(int x, int y) => new Vector2((x + 0.5f) / Width, (y + 0.5f) / Height) - Offset;
}

internal sealed class TextureBakeAxis
{
    internal const int Limit = 8192;
    // Binary float tilings have an exact common frequency. Its reciprocal spans a whole
    // number of cycles of every input, even when a tiling is fractional or negative.
    internal static double CommonFrequency(double first, double second)
    {
        first = Math.Abs(first);
        second = Math.Abs(second);
        while (second != 0) (first, second) = (second, first % second);
        return first;
    }

    private readonly List<Input> inputs = new();
    private double pointDensity, linearDensity;
    private bool periodic = true;
    private readonly record struct Input(int Pixels, double Scale, double Offset, double Center)
    {
        public double Density => Pixels * Math.Abs(Scale);
        public double Phase(int n) => n * (Center / Pixels - Offset) / Scale - Center;
    }

    public void Include(int pixels, float scale, float offset, bool point, int wrap)
    {
        if (!float.IsFinite(scale) || !float.IsFinite(offset))
            throw new InvalidOperationException("Nonfinite texture transform.");
        if (pixels <= 1 || scale == 0) return;
        var input = new Input(pixels, scale, offset, point ? 0 : 0.5);
        IncludeDensity(input.Density, point);
        inputs.Add(input);
        periodic &= wrap <= 0 && scale == MathF.Truncate(scale);
    }

    // Oblique texel edges cross both axes; keep their projected density and fixed UV origin.
    public void IncludeProjection(double projectedDensity, bool point)
    {
        if (projectedDensity == 0) return;
        IncludeDensity(projectedDensity, point);
        periodic = false;
    }

    private void IncludeDensity(double density, bool point)
    {
        if (point) pointDensity = Math.Max(pointDensity, density);
        else linearDensity = Math.Max(linearDensity, density);
    }

    public (int Size, float Offset) Resolve(string label, bool allowShift, bool reduceOversized, bool outputPoint)
    {
        double density = Math.Max(pointDensity, linearDensity);
        if (!double.IsFinite(density)) throw new InvalidDataException($"Nonfinite {label} density.");
        if (density > Limit)
        {
            if (!reduceOversized)
                throw new InvalidOperationException($"Transformed {label} requires {density} texels, exceeding the {Limit} per-axis limit");
            UniLog.Warning($"{label} resolution reduced from {density} to {Limit} on one axis.");
            return (Limit, 0);
        }
        int minimum = Math.Max(1, (int)Math.Ceiling(density));
        bool movable = allowShift && periodic;
        // Odd multiples at a fixed origin can retain the extrema of a linear input.
        int factor = movable ? 4 : Math.Clamp(1024 / minimum, 3, 17);
        if (!movable && factor % 2 == 0) factor--;
        // With different input and output filters, aligning texel boundaries alone still
        // spreads a step or quantizes a gradient over a whole source texel.
        double mismatchedDensity = outputPoint ? linearDensity : pointDensity;
        int filterMinimum = (int)Math.Min(Limit, Math.Ceiling(mismatchedDensity * (outputPoint ? factor : 4)));
        int firstSize = Math.Max(minimum, filterMinimum);
        // A point output must place point steps on boundaries. Smooth inputs only need
        // enough samples and can have extrema between those boundaries.
        var knots = outputPoint && pointDensity > 0 && linearDensity > 0
            ? inputs.FindAll(input => input.Center == 0) : inputs;
        if (knots.Count == 0) return (firstSize, 0);
        var anchor = knots.MaxBy(input => input.Density);
        double Shift(int n) => movable ? Math.Round(anchor.Phase(n)) - anchor.Phase(n) : 0;
        // Point changes at edges, linear at centers. All knots must land on the output grid.
        bool Aligned(Input input, int n, double shift)
        {
            double step = n / input.Density, phase = input.Phase(n) + shift;
            return Math.Abs(step - Math.Round(step)) * Math.Max(1, input.Density) < 0.001 &&
                   Math.Abs(phase - Math.Round(phase)) < 0.001;
        }
        int searchLimit = Math.Min(Limit, Math.Max(64, minimum * 4));
        bool approximateLinearWithPoint = outputPoint && pointDensity == 0;
        if (!approximateLinearWithPoint)
        {
            for (int n = firstSize; n <= searchLimit; n++)
            {
                double shift = Shift(n);
                if (knots.TrueForAll(input => Aligned(input, n, shift)))
                    return (n, (float)(shift / n));
            }
        }
        int width = Math.Max(filterMinimum, Math.Min(Limit, minimum * factor));
        if (movable) width -= width % (int)anchor.Density;
        if (!approximateLinearWithPoint)
            UniLog.Warning($"{label} texel positions cannot align within {searchLimit} samples; approximating this axis.");
        return (width, (float)(Shift(width) / width));
    }
}
