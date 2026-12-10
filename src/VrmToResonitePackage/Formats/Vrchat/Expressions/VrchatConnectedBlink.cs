using VrmToResonitePackage.Expressions;
using VrmToResonitePackage.Unity;

namespace VrmToResonitePackage.Vrchat;

internal sealed partial class VrchatBlinkLoop
{
    public static VrchatBlinkLoop ReadConnected(UnityScene controller, YamlNode startup,
        Dictionary<string, float> defaults, Func<YamlNode, YamlNode> clip,
        Func<ExpressionBinding, float?> readBaseline,
        out KeyValuePair<ExpressionBinding, float>? inheritedDefault)
    {
        inheritedDefault = null;
        if (startup == null) return null;
        var startupMotion = startup["m_Motion"];
        var startupClip = clip(startupMotion);
        if ((startupMotion?.FileID ?? 0) != 0 && startupClip == null) return null;
        Dictionary<ExpressionBinding, float> startupValues = null;
        if (startupClip != null && !TryReadConstantShapes(startupClip, out startupValues)) return null;

        var boolParameters = (controller.Documents.Values.FirstOrDefault(document => document.ClassId == 91)?
            .Root?["m_AnimatorParameters"]?.Seq ?? new())
            .Where(parameter => parameter["m_Type"]?.AsInt() == 4)
            .Select(parameter => parameter["m_Name"]?.AsString())
            .Where(name => name != null).ToHashSet(StringComparer.Ordinal);
        var owners = new VrchatAnimatorGraph(controller).Owners;
        VrchatBlinkLoop found = null;
        float inheritedWeight = 0;
        foreach (var entryRef in VrchatAnimatorDefaults.ActiveTransitions(controller, startup["m_Transitions"]?.Seq))
        {
            YamlNode entry = controller.Doc(entryRef.FileID ?? 0)?.Root;
            if (entry?["m_IsExit"]?.AsBool() == true) continue;
            YamlNode closed = controller.Doc(entry?["m_DstState"]?.FileID ?? 0)?.Root;
            if (closed == null || !IsBlinkName(closed["m_Name"]?.AsString() ?? "")) continue;
            foreach (var gate in (entry["m_Conditions"]?.Seq ?? new())
                .Where(condition => condition["m_ConditionMode"]?.AsInt() is 1 or 2 &&
                    boolParameters.Contains(condition["m_ConditionEvent"]?.AsString()))
                .Select(condition => (Name: condition["m_ConditionEvent"].AsString(),
                    On: condition["m_ConditionMode"].AsInt() == 1)).Distinct())
            {
                if (!defaults.ContainsKey(gate.Name) || Selected(startup, gate.Name, gate.On) != entry) continue;
                YamlNode exit = Selected(closed, gate.Name, gate.On);
                if (exit?["m_IsExit"]?.AsBool() == true || !HasGate(exit, gate.Name, gate.On)) continue;
                YamlNode opened = controller.Doc(exit["m_DstState"]?.FileID ?? 0)?.Root;
                if (opened == null) continue;
                YamlNode returnToStartup = Selected(opened, gate.Name, !gate.On);
                YamlNode returnToClosed = Selected(opened, gate.Name, gate.On);
                if (!RouteTo(returnToStartup, startup, gate.Name, !gate.On) ||
                    !RouteTo(returnToClosed, closed, gate.Name, gate.On)) continue;
                var blink = ReadConnectedPoses(clip(closed["m_Motion"]), clip(opened?["m_Motion"]));
                if (blink == null || HasVisibilityCurves(startupClip, blink.InitialValues.Keys)) continue;
                ExpressionBinding binding = blink.InitialValues.Keys.Single();
                float? weight = startupValues != null && startupValues.TryGetValue(binding, out float value)
                    ? (value == 0 ? 0 : null)
                    : readBaseline(binding);
                if (weight == null) continue;
                if (found != null) return null;
                inheritedWeight = weight.Value;
                found = blink;
            }
        }
        if (found != null && inheritedWeight != 0)
        {
            inheritedDefault = new(found.InitialValues.Keys.Single(), inheritedWeight);
            return null;
        }
        return found;

        YamlNode Selected(YamlNode state, string gate, bool value)
        {
            var machines = new List<YamlNode>();
            for (YamlNode machine = owners.GetValueOrDefault(state);
                machine != null && !machines.Contains(machine); machine = owners.GetValueOrDefault(machine))
                machines.Add(machine);
            var references = machines.AsEnumerable().Reverse().SelectMany(machine =>
                    VrchatAnimatorDefaults.ActiveTransitions(controller, machine["m_AnyStateTransitions"]?.Seq)
                        .Select(reference => (Reference: reference, AnyState: true)))
                .Concat(VrchatAnimatorDefaults.ActiveTransitions(controller, state["m_Transitions"]?.Seq)
                    .Select(reference => (Reference: reference, AnyState: false)));
            foreach (var (reference, anyState) in references)
            {
                YamlNode transition = controller.Doc(reference.FileID ?? 0)?.Root;
                if (transition == null || (anyState &&
                    controller.Doc(transition["m_DstState"]?.FileID ?? 0)?.Root == state &&
                    transition["m_CanTransitionToSelf"]?.AsBool() != true)) continue;
                if ((transition["m_Conditions"]?.Seq ?? new()).All(condition =>
                {
                    string parameter = condition["m_ConditionEvent"]?.AsString();
                    if (parameter == null) return false;
                    float current = parameter == gate ? (value ? 1 : 0) :
                        defaults.TryGetValue(parameter, out float baseline) ? baseline : float.NaN;
                    return float.IsFinite(current) && VrchatAnimatorGraph.Matches(condition, current);
                })) return transition["m_HasExitTime"]?.AsBool() == true ? null : transition;
            }
            return null;
        }

        bool RouteTo(YamlNode transition, YamlNode destination, string gate, bool value) =>
            transition?["m_IsExit"]?.AsBool() != true && HasGate(transition, gate, value) &&
            controller.Doc(transition["m_DstState"]?.FileID ?? 0)?.Root == destination;
    }

    private static bool HasGate(YamlNode transition, string name, bool value) =>
        (transition?["m_Conditions"]?.Seq ?? new()).Any(condition =>
            condition["m_ConditionEvent"]?.AsString() == name &&
            condition["m_ConditionMode"]?.AsInt() == (value ? 1 : 2));

    private static VrchatBlinkLoop ReadConnectedPoses(YamlNode closed, YamlNode opened)
    {
        if (!TryReadConstantShapes(closed, out var closedShapes) ||
            !TryReadConstantShapes(opened, out var openShapes) || openShapes.Values.Any(value => value != 0))
            return null;
        var raised = closedShapes.Where(shape => shape.Value != 0).ToArray();
        if (raised.Length != 1 || raised[0].Value != 100 ||
            !IsBlinkName(raised[0].Key.Shape) || SidePreset(raised[0].Key.Shape) != "blink" ||
            !openShapes.ContainsKey(raised[0].Key) ||
            HasVisibilityCurves(closed, new[] { raised[0].Key }) ||
            HasVisibilityCurves(opened, new[] { raised[0].Key })) return null;

        return FromOpenBindings(raised[0].Key);
    }

    private static bool TryReadConstantShapes(YamlNode clip, out Dictionary<ExpressionBinding, float> values)
    {
        values = new();
        if (clip == null) return false;
        foreach (var curve in clip["m_FloatCurves"]?.Seq ?? new())
        {
            string attribute = curve["attribute"]?.AsString();
            string path = curve["path"]?.AsString();
            if (curve["classID"]?.AsInt() != 137 || path == null ||
                attribute?.StartsWith("blendShape.", StringComparison.Ordinal) != true) continue;
            var keys = curve["curve"]?["m_Curve"]?.Seq;
            if (keys == null || keys.Count == 0) return false;
            float value = keys[0]["value"]?.AsFloat() ?? float.NaN;
            if (!float.IsFinite(value) || value < 0 || value > 100 || keys.Any(key =>
                key["value"]?.AsFloat() != value || (key["inSlope"]?.AsFloat() ?? 0) != 0 ||
                (key["outSlope"]?.AsFloat() ?? 0) != 0)) return false;
            if (!values.TryAdd(new(path, attribute["blendShape.".Length..]), value)) return false;
        }
        return true;
    }
}
