using System.Security.Cryptography;
using System.Text;

namespace VrmToResonitePackage.Expressions;

/// <summary>Serializable, engine-independent subset shared by the importer and scene compiler.</summary>
public sealed class ExpressionModel
{
    public Dictionary<string, ExpressionParameter> Parameters { get; } = new(StringComparer.Ordinal);
    public List<ExpressionClip> Clips { get; } = new();
    // Null preserves the VRM/manual-model catalog. VRChat separates detected candidates
    // from complete face curves needed to compile fixed poses and their baseline resets.
    public List<ExpressionClip> DetectedExpressions { get; set; }
    public List<ExpressionLayer> Layers { get; } = new();
    // Optional fixed-pose mapping for sources without an Animator (VRM).
    // Indexed by [left, right]; L0R0 defines the default and null cells release to it.
    internal string[,] GestureTable { get; set; }
    // Deferred until the selected face renderer and its authored weights are resolved.
    internal Vrchat.FaceEmoPatterns ImportedPatterns { get; set; }
    public List<ExpressionMenuControl> Menu { get; } = new();
    public List<string> Diagnostics { get; } = new();
}

public sealed record ExpressionParameter(string Name, int Type, float Default, bool Saved = false);
public sealed record ExpressionBinding(string Path, string Shape)
{
    public string Key => Path + "\n" + Shape;
    public string Id => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Key))).ToLowerInvariant()[..24];
}
public sealed record ExpressionKey(float Time, float Value, float InSlope, float OutSlope);
public sealed class ExpressionCurve
{
    public ExpressionBinding Binding { get; init; }
    public List<ExpressionKey> Keys { get; } = new();

    // Unity's unweighted Hermite interpolation. Stepped segments use infinite slopes.
    public float Sample(float time) => (float)Sample((double)time);

    internal double Sample(double time)
    {
        if (Keys.Count == 1 || time <= Keys[0].Time) return Keys[0].Value;
        if (time >= Keys[^1].Time) return Keys[^1].Value;
        int first = 1, last = Keys.Count - 1;
        while (first < last)
        {
            int middle = first + (last - first) / 2;
            if (time >= Keys[middle].Time) first = middle + 1;
            else last = middle;
        }
        var a = Keys[first - 1];
        var b = Keys[first];
        if (float.IsInfinity(a.OutSlope) || float.IsInfinity(b.InSlope)) return a.Value;
        double duration = b.Time - (double)a.Time, t = (time - a.Time) / duration;
        double t2 = t * t, t3 = t2 * t;
        return (2 * t3 - 3 * t2 + 1) * a.Value + (t3 - 2 * t2 + t) * duration * a.OutSlope
            + (-2 * t3 + 3 * t2) * b.Value + (t3 - t2) * duration * b.InSlope;
    }
}

public sealed class ExpressionClip
{
    public string Id { get; init; }
    public string Name { get; init; }
    public string Source { get; init; }
    // Optional importer metadata; only VRM standard presets currently supply icons.
    internal string MenuIconUrl { get; init; }
    public float Duration { get; set; }
    public bool Loop { get; init; }
    public List<ExpressionCurve> Curves { get; } = new();
}

public sealed class ExpressionLayer
{
    public string Id { get; init; }
    public string Name { get; init; }
    public float Weight { get; init; } = 1;
    public int DefaultState { get; set; }
    // Explicit approximation for validated Entry/Exit selectors: empty motions pass through the lower stream.
    public bool EmptyStatesUseBaseStream { get; init; }
    public List<ExpressionState> States { get; } = new();
    public List<ExpressionTransition> Entry { get; } = new();
    public List<ExpressionTransition> Transitions { get; } = new();
}

public sealed record ExpressionState(string Name, string ClipId, float Speed, bool WriteDefaults, string TimeParameter = null)
{
    // A gesture-weight motion is sampled at a fixed position; its playback speed does not advance time.
    internal static bool SupportsSpeed(float speed, string timeParameter) => float.IsFinite(speed) &&
        (speed > 0 || timeParameter is "GestureLeftWeight" or "GestureRightWeight");
}
public sealed class ExpressionTransition
{
    public int Source { get; init; } = -1;
    public int Destination { get; init; }
    public bool CanTransitionToSelf { get; init; }
    public bool HasExitTime { get; init; }
    public float ExitTime { get; init; }
    public float Duration { get; init; }
    public bool FixedDuration { get; init; }
    public float Offset { get; init; }
    public List<ExpressionCondition> Conditions { get; } = new();
}

public sealed record ExpressionCondition(string Parameter, int Mode, float Threshold)
{
    public bool Matches(float value) => Mode switch
    {
        1 => value != 0, 2 => value == 0, 3 => value > Threshold, 4 => value < Threshold,
        6 => value == Threshold, 7 => value != Threshold, _ => false,
    };
}

public sealed class ExpressionMenuControl
{
    public string Name { get; init; }
    public string Parameter { get; init; }
    public float Value { get; init; }
    public int Type { get; init; }
    public List<ExpressionMenuControl> Children { get; } = new();
}
