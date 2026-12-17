using VrmToResonitePackage.Expressions;
using VrmToResonitePackage.Unity;

namespace VrmToResonitePackage.Vrchat;

internal static partial class UnityWeightedExpressionCurve
{
    internal static bool HasSynchronizedBlink(IReadOnlyList<YamlNode> first, IReadOnlyList<YamlNode> second,
        float start, float stop, float? speed)
    {
        var left = ReadTimedKeys(first, out var leftWeights);
        var right = ReadTimedKeys(second, out var rightWeights);
        if (left == null || right == null) return false;
        if (left.Keys.SequenceEqual(right.Keys) && leftWeights.SequenceEqual(rightWeights)) return true;
        if (!TryBake(left, leftWeights) || !TryBake(right, rightWeights)) return false;
        return SameInterpolation(left, right) || speed is float playback && playback != 0 &&
            float.IsFinite(start) && float.IsFinite(stop) && stop > start && SameBlinkFrames(left, right, start, stop, playback);
    }

    private static ExpressionCurve ReadTimedKeys(IReadOnlyList<YamlNode> serialized, out (double In, double Out)[] weights)
    {
        weights = new (double, double)[serialized.Count];
        if (serialized.Count == 0) return null;
        var curve = new ExpressionCurve();
        for (int i = 0; i < serialized.Count; i++)
        {
            var key = serialized[i];
            var point = new ExpressionKey(key["time"]?.AsFloat(float.NaN) ?? float.NaN,
                (key["value"]?.AsFloat(float.NaN) ?? float.NaN) / 100,
                (key["inSlope"]?.AsFloat(float.NaN) ?? 0) / 100,
                (key["outSlope"]?.AsFloat(float.NaN) ?? 0) / 100);
            float mode = key["weightedMode"]?.AsFloat(float.NaN) ?? 0;
            if (!float.IsFinite(point.Time) || !float.IsFinite(point.Value) || float.IsNaN(point.InSlope) ||
                float.IsNaN(point.OutSlope) || i > 0 && point.Time <= curve.Keys[^1].Time ||
                mode is not (0 or 1 or 2 or 3) || !TryReadWeights(key, (int)mode, out weights[i])) return null;
            curve.Keys.Add(point);
        }
        return curve;
    }

    // Between successive keys of either curve, both baked segments are cubic or held.
    // Four interior values determine each polynomial without sampling across step jumps.
    private static bool SameInterpolation(ExpressionCurve left, ExpressionCurve right)
    {
        var times = left.Keys.Select(key => key.Time).Union(right.Keys.Select(key => key.Time)).Order().ToArray();
        const double tolerance = 1e-7;
        for (int i = 1; i < times.Length; i++)
        {
            double start = times[i - 1], duration = times[i] - start;
            for (int point = 1; point <= 4; point++)
            {
                double time = start + duration * point / 5;
                if (!(Math.Abs(left.Sample(time) - right.Sample(time)) <= tolerance)) return false;
            }
        }
        return Math.Abs(left.Keys[^1].Value - right.Keys[^1].Value) <= tolerance;
    }

    // Match the first completed open/close/open cycle in ResoPonBlinkReference.SampleDefaultFx.
    private static bool SameBlinkFrames(ExpressionCurve left, ExpressionCurve right, float start, float stop, float speed)
    {
        const int sampleRate = 60;
        double duration = stop - (double)start;
        bool leftOpen = false, rightOpen = false, closed = false;
        for (int frame = 1; frame <= 120 * sampleRate; frame++)
        {
            double position = (frame * (double)speed / sampleRate) % duration;
            double time = start + (position < 0 ? position + duration : position);
            double a = left.Sample(time), b = right.Sample(time);
            if (closed)
            {
                if (a <= 0.01 || b <= 0.01) return a <= 0.01 && b <= 0.01;
                continue;
            }
            bool leftClosed = leftOpen && a >= 0.99, rightClosed = rightOpen && b >= 0.99;
            if (leftClosed != rightClosed) return false;
            closed = leftClosed;
            leftOpen |= a <= 0.01;
            rightOpen |= b <= 0.01;
        }
        return false;
    }
}
