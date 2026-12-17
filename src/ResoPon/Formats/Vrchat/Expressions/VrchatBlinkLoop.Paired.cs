using System.Text.RegularExpressions;
using VrmToResonitePackage.Expressions;
using VrmToResonitePackage.Unity;

namespace VrmToResonitePackage.Vrchat;

internal sealed partial class VrchatBlinkLoop
{
    private const string EmptySdkRightHandMask = "903ce375d5f609d44b9f00b425d6eda9";

    public static VrchatBlinkLoop ReadPaired(UnityPackage package, YamlNode layer, UnityScene controller,
        YamlNode machine, YamlNode startup, Func<YamlNode, YamlNode> clip,
        IReadOnlyDictionary<string, float> defaults)
    {
        if (startup == null || !AllowsEyelids(layer?["m_Mask"]) || !AllowsEyelids(layer?["m_AvatarMask"]) ||
            (layer?["m_SyncedLayerIndex"]?.AsInt() ?? -1) >= 0) return null;
        YamlNode closedState = controller.Doc(machine?["m_DefaultState"]?.FileID ?? 0)?.Root;
        if (closedState == null || !IsBlinkName(closedState["m_Name"]?.AsString() ?? "") ||
            !UsesUnshiftedPlayback(closedState) || !UsesUnshiftedPlayback(startup)) return null;
        var transitions = VrchatAnimatorDefaults.ActiveTransitions(controller, closedState["m_Transitions"]?.Seq);
        var firstEnabled = transitions.Select(reference => controller.Doc(reference.FileID ?? 0)?.Root)
            .FirstOrDefault(transition => transition != null &&
                (transition["m_Conditions"]?.Seq ?? new()).All(condition =>
                    defaults.TryGetValue(condition["m_ConditionEvent"]?.AsString() ?? "", out float value) &&
                    VrchatAnimatorGraph.Matches(condition, value)));
        if (firstEnabled == null || firstEnabled["m_HasExitTime"]?.AsBool() == true ||
            firstEnabled["m_IsExit"]?.AsBool() == true ||
            (firstEnabled["m_TransitionOffset"]?.AsFloat(float.NaN) ?? 0) != 0 ||
            controller.Doc(firstEnabled["m_DstState"]?.FileID ?? 0)?.Root != startup) return null;

        YamlNode closedClip = clip(closedState["m_Motion"]), idleClip = clip(startup["m_Motion"]);
        var idleSettings = idleClip?["m_AnimationClipSettings"];
        if (idleSettings?["m_LoopTime"]?.AsBool() == true ||
            (idleSettings?["m_CycleOffset"]?.AsFloat(float.NaN) ?? 0) != 0 ||
            !TryReadConstantShapes(closedClip, out var closedShapes) ||
            !TryIncomingBlendSeconds(firstEnabled, closedClip, 1, out float blendSeconds))
            return null;
        var raised = closedShapes.Where(shape => shape.Value == 100).ToArray();
        if (raised.Length != 2 || raised[0].Key.Path != raised[1].Key.Path ||
            !raised.Any(shape => SidePreset(shape.Key.Shape) == "blinkLeft") ||
            !raised.Any(shape => SidePreset(shape.Key.Shape) == "blinkRight")) return null;
        var left = raised.SingleOrDefault(shape => SidePreset(shape.Key.Shape) == "blinkLeft").Key;
        var right = raised.SingleOrDefault(shape => SidePreset(shape.Key.Shape) == "blinkRight").Key;
        if (left == null || right == null || PairStem(left.Shape) != PairStem(right.Shape) ||
            !(IsBlinkName(left.Shape) ||
              left.Shape.Contains("eye", StringComparison.OrdinalIgnoreCase) &&
              (left.Shape.Contains("close", StringComparison.OrdinalIgnoreCase) ||
               left.Shape.Contains("lid", StringComparison.OrdinalIgnoreCase)) ||
              left.Shape.Contains('目') && left.Shape.Contains('閉'))) return null;
        var curves = idleClip?["m_FloatCurves"]?.Seq ?? new();
        var leftCurves = curves.Where(curve => Matches(curve, left)).ToArray();
        var rightCurves = curves.Where(curve => Matches(curve, right)).ToArray();
        if (leftCurves.Length != 1 || rightCurves.Length != 1 ||
            !SynchronizedPulse(leftCurves[0], rightCurves[0], idleSettings, blendSeconds) ||
            HasVisibilityCurves(closedClip, new[] { left, right }) ||
            HasVisibilityCurves(idleClip, new[] { left, right })) return null;

        return FromOpenBindings(left, right);

        bool AllowsEyelids(YamlNode mask)
        {
            if ((mask?.FileID ?? 0) == 0) return true;
            if (mask.FileID != 31900000 || mask.Guid == null) return false;
            var asset = package?.ByGuid(mask.Guid);
            if (asset == null) return mask.Guid.Equals(EmptySdkRightHandMask, StringComparison.OrdinalIgnoreCase);
            var document = package.ReadAssetDocument(mask.Guid, 31900000);
            return document?.ClassId == 319 && document.Root?["m_Elements"]?.Seq?.Count == 0;
        }
    }

    private static bool UsesUnshiftedPlayback(YamlNode state) =>
        (state["m_Speed"]?.AsFloat(float.NaN) ?? 1) == 1 &&
        (state["m_CycleOffset"]?.AsFloat(float.NaN) ?? 0) == 0 &&
        state["m_CycleOffsetParameterActive"]?.AsBool() != true &&
        state["m_SpeedParameterActive"]?.AsBool() != true &&
        state["m_TimeParameterActive"]?.AsBool() != true;

    private static string PairStem(string name) => Regex.Replace(
        Regex.Replace(name.Replace('左', '*').Replace('右', '*'),
            "left|right", "*", RegexOptions.IgnoreCase),
        @"(^|[_. -])[lr](?=$|[_. -])", "$1*", RegexOptions.IgnoreCase);

    private static bool Matches(YamlNode curve, ExpressionBinding binding) =>
        curve["classID"]?.AsInt() == 137 && curve["path"]?.AsString() == binding.Path &&
        curve["attribute"]?.AsString() == "blendShape." + binding.Shape;

    private static bool SynchronizedPulse(YamlNode left, YamlNode right, YamlNode settings, float blendSeconds)
    {
        var a = left["curve"]?["m_Curve"]?.Seq;
        var b = right["curve"]?["m_Curve"]?.Seq;
        if (a == null || b == null || a.Count != b.Count || a.Count < 3) return false;
        float start = settings?["m_StartTime"]?.AsFloat(float.NaN) ?? 0;
        float stop = settings?["m_StopTime"]?.AsFloat(float.NaN) ?? (a[^1]["time"]?.AsFloat(float.NaN) ?? float.NaN);
        if (!float.IsFinite(start) || !float.IsFinite(stop) || stop <= start) return false;

        float fullyWeightedFrom = start + blendSeconds;
        int firstPlayed = -1, lastPlayed = -1;
        bool playsOpenKeyAfterBlend = false;
        bool playsClosedKey = false;
        for (int i = 0; i < a.Count; i++)
        {
            float time = a[i]["time"]?.AsFloat() ?? float.NaN;
            float value = a[i]["value"]?.AsFloat() ?? float.NaN;
            float inSlope = a[i]["inSlope"]?.AsFloat() ?? 0;
            float outSlope = a[i]["outSlope"]?.AsFloat() ?? 0;
            if (!float.IsFinite(time) || !float.IsFinite(value) || value < -0.01f || value > 100 ||
                !float.IsFinite(inSlope) || !float.IsFinite(outSlope) ||
                time != b[i]["time"]?.AsFloat() || value != b[i]["value"]?.AsFloat() ||
                inSlope != (b[i]["inSlope"]?.AsFloat() ?? 0) ||
                outSlope != (b[i]["outSlope"]?.AsFloat() ?? 0) ||
                i > 0 && time <= a[i - 1]["time"]?.AsFloat()) return false;
            if (time < start || time > stop) continue;
            if (firstPlayed < 0) firstPlayed = i;
            lastPlayed = i;
            if (time < fullyWeightedFrom) continue;
            playsClosedKey |= playsOpenKeyAfterBlend && value == 100;
            playsOpenKeyAfterBlend |= IsOpen(a[i]);
        }
        return playsClosedKey && IsOpen(a[0]) && IsOpen(a[^1]) && IsOpen(a[firstPlayed]) && IsOpen(a[lastPlayed]);

        static bool IsOpen(YamlNode key) => MathF.Abs(key["value"].AsFloat()) < 0.01f;
    }
}
