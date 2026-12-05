using System.Numerics;
using Elements.Core;

namespace VrmToResonitePackage.Vrchat;

internal static partial class VrchatMaterialBuilder
{
    internal sealed record BakedImage(Elements.Assets.Bitmap2D Pixels, Vector2 Offset);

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
                u.Include(swap ? texture.Height : texture.Width, scale.X, offset.X, sampler.Point,
                    swap ? sampler.WrapV : sampler.WrapU, swap ? texture.VariesV : texture.VariesU);
                v.Include(swap ? texture.Width : texture.Height, scale.Y, offset.Y, sampler.Point,
                    swap ? sampler.WrapU : sampler.WrapV, swap ? texture.VariesU : texture.VariesV);
                return;
            }
            if (!float.IsFinite(offset.X) || !float.IsFinite(offset.Y))
                throw new InvalidOperationException("Nonfinite layer offset.");
            double sin = Math.Abs(Math.Sin(angle)), cos = Math.Abs(Math.Cos(angle));
            double width = texture.VariesU ? texture.Width : 0, height = texture.VariesV ? texture.Height : 0;
            u.IncludeProjection(Math.Abs((double)scale.X) * (width * cos + height * sin));
            v.IncludeProjection(Math.Abs((double)scale.Y) * (width * sin + height * cos));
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
    private readonly List<Input> inputs = new();
    private double density;
    private bool periodic = true;
    private readonly record struct Input(int Pixels, double Scale, double Offset, double Center)
    {
        public double Density => Pixels * Math.Abs(Scale);
        public double Phase(int n) => n * (Center / Pixels - Offset) / Scale - Center;
    }

    public void Include(int pixels, float scale, float offset, bool point, int wrap, bool varies)
    {
        if (!float.IsFinite(scale) || !float.IsFinite(offset))
            throw new InvalidOperationException("Nonfinite texture transform.");
        if (!varies || pixels <= 1 || scale == 0) return;
        var input = new Input(pixels, scale, offset, point ? 0 : 0.5);
        density = Math.Max(density, input.Density);
        inputs.Add(input);
        periodic &= wrap <= 0 && scale == MathF.Truncate(scale);
    }

    // Oblique texel edges cross both axes; keep their projected density and fixed UV origin.
    public void IncludeProjection(double projectedDensity)
    {
        if (projectedDensity == 0) return;
        density = Math.Max(density, projectedDensity);
        periodic = false;
    }

    public (int Size, float Offset) Resolve(string label, bool allowShift, bool reduceOversized, bool outputPoint)
    {
        if (!double.IsFinite(density)) throw new InvalidDataException($"Nonfinite {label} density.");
        if (density > Limit)
        {
            if (!reduceOversized)
                throw new InvalidOperationException($"Transformed {label} requires {density} texels, exceeding the {Limit} per-axis limit");
            UniLog.Warning($"{label} resolution reduced from {density} to {Limit} on one axis.");
            return (Limit, 0);
        }
        int minimum = Math.Max(1, (int)Math.Ceiling(density));
        if (inputs.Count == 0) return (minimum, 0);
        var anchor = inputs.MaxBy(input => input.Density);
        bool movable = allowShift && periodic;
        double Shift(int n) => movable ? Math.Round(anchor.Phase(n)) - anchor.Phase(n) : 0;
        // Point changes at edges, linear at centers. All knots must land on the output grid.
        bool Aligned(Input input, int n, double shift)
        {
            double step = n / input.Density, phase = input.Phase(n) + shift;
            return Math.Abs(step - Math.Round(step)) * Math.Max(1, input.Density) < 0.001 &&
                   Math.Abs(phase - Math.Round(phase)) < 0.001;
        }
        int searchLimit = Math.Min(Limit, Math.Max(64, minimum * 4));
        bool approximateLinearWithPoint = outputPoint && inputs.Exists(input => input.Center != 0);
        if (!approximateLinearWithPoint)
        {
            for (int n = minimum; n <= searchLimit; n++)
            {
                double shift = Shift(n);
                if (inputs.TrueForAll(input => Aligned(input, n, shift)))
                    return (n, (float)(shift / n));
            }
        }
        // Fixed-origin masks need extra samples to retain extrema between output centers.
        int factor = movable ? 4 : Math.Clamp(1024 / minimum, 3, 17);
        if (!movable && factor % 2 == 0) factor--;
        int width = Math.Min(Limit, minimum * factor);
        if (movable) width -= width % (int)anchor.Density;
        if (!approximateLinearWithPoint)
            UniLog.Warning($"{label} texel positions cannot align within {searchLimit} samples; approximating this axis.");
        return (width, (float)(Shift(width) / width));
    }
}
