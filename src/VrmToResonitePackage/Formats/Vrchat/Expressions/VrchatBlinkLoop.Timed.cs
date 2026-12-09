using VrmToResonitePackage.Expressions;
using VrmToResonitePackage.Unity;

namespace VrmToResonitePackage.Vrchat;

internal sealed partial class VrchatBlinkLoop
{
    public static VrchatBlinkLoop ReadTimed(UnityScene controller, YamlNode machine,
        IReadOnlyDictionary<string, float> defaults, Func<YamlNode, YamlNode> clip, VrchatAvatar avatar)
    {
        if (machine == null || (machine["m_AnyStateTransitions"]?.Seq?.Count ?? 0) != 0 ||
            (machine["m_EntryTransitions"]?.Seq?.Count ?? 0) != 0) return null;

        long current = machine["m_DefaultState"]?.FileID ?? 0;
        var visited = new Dictionary<long, int>();
        var path = new List<(YamlNode State, YamlNode Clip, ExpressionBinding Raised)>();
        int cycleStart = -1;
        for (int step = 0; step <= (machine["m_ChildStates"]?.Seq?.Count ?? 0); step++)
        {
            if (visited.TryGetValue(current, out int index))
            {
                cycleStart = index;
                break;
            }
            var state = controller.Doc(current)?.Root;
            if (state == null) return null;
            visited.Add(current, path.Count);
            float speed = state["m_Speed"]?.AsFloat() ?? float.NaN;
            if (!float.IsFinite(speed) || speed <= 0 || state["m_SpeedParameterActive"]?.AsBool() == true ||
                state["m_TimeParameterActive"]?.AsBool() == true ||
                state["m_CycleOffsetParameterActive"]?.AsBool() == true ||
                (state["m_CycleOffset"]?.AsFloat() ?? 0) != 0) return null;
            var motion = clip(state["m_Motion"]);
            if (!TryTimedEyelid(motion, out var raised)) return null;
            path.Add((state, motion, raised));

            YamlNode departure = null;
            float earliestExit = float.PositiveInfinity;
            var transitions = VrchatAnimatorDefaults.ActiveTransitions(controller, state["m_Transitions"]?.Seq);
            foreach (var reference in transitions)
            {
                var transition = controller.Doc(reference.FileID ?? 0)?.Root;
                if (!(transition["m_Conditions"]?.Seq ?? new()).All(condition =>
                        defaults.TryGetValue(condition["m_ConditionEvent"]?.AsString() ?? "", out float value) &&
                        VrchatAnimatorGraph.Matches(condition, value))) continue;
                if (transition["m_HasExitTime"]?.AsBool() != true) return null;
                float exit = transition["m_ExitTime"]?.AsFloat(float.NaN) ?? float.NaN;
                if (!float.IsFinite(exit) || exit < 0) return null;
                if (exit >= earliestExit) continue;
                earliestExit = exit;
                departure = transition;
            }
            if (departure == null || departure["m_IsExit"]?.AsBool() == true) return null;
            if (!PlaysTimedState(motion, raised, departure, earliestExit)) return null;
            long destination = departure["m_DstState"]?.FileID ?? 0;
            if (destination == 0) return null;
            if (controller.Doc(destination)?.ClassId != 1102) return null;
            if (TryTimedEyelid(clip(controller.Doc(destination).Root["m_Motion"]), out var nextRaised) &&
                nextRaised != null && (departure["m_Conditions"]?.Seq?.Count ?? 0) != 0 &&
                !transitions.Any(reference =>
                {
                    var alternative = controller.Doc(reference.FileID ?? 0)?.Root;
                    return alternative?["m_DstState"]?.FileID == destination &&
                        alternative["m_HasExitTime"]?.AsBool() == true &&
                        (alternative["m_Conditions"]?.Seq?.Count ?? 0) == 0;
                })) return null;
            current = destination;
        }
        if (cycleStart < 0 || path.Count - cycleStart < 2) return null;
        var raisedStates = path.Skip(cycleStart).Where(entry => entry.Raised != null).ToArray();
        if (raisedStates.Length != 1) return null;
        ExpressionBinding binding = raisedStates[0].Raised;
        if (path.Any(entry => entry.Raised == null && !HasTimedNeutral(entry.State, entry.Clip, binding, avatar)) ||
            path.Take(cycleStart).Any(entry => entry.Raised != null)) return null;

        return FromOpenBindings(binding);
    }

    private static bool TryTimedEyelid(YamlNode clip, out ExpressionBinding raised)
    {
        raised = null;
        if (clip == null) return false;
        foreach (var curve in clip["m_FloatCurves"]?.Seq ?? new())
        {
            string attribute = curve["attribute"]?.AsString();
            string path = curve["path"]?.AsString();
            if (curve["classID"]?.AsInt() != 137 || path == null ||
                attribute?.StartsWith("blendShape.", StringComparison.Ordinal) != true) continue;
            string shape = attribute["blendShape.".Length..];
            if (!IsBlinkName(shape)) continue;
            var keys = curve["curve"]?["m_Curve"]?.Seq;
            if (keys == null || keys.Count == 0) return false;
            var values = keys.Select(key => key["value"]?.AsFloat() ?? float.NaN).ToArray();
            var times = keys.Select(key => key["time"]?.AsFloat() ?? float.NaN).ToArray();
            if (values.Any(value => !float.IsFinite(value) || value < 0 || value > 100) ||
                times.Any(time => !float.IsFinite(time)) ||
                Enumerable.Range(1, times.Length - 1).Any(index => times[index] <= times[index - 1])) return false;
            if (values.Max() == 0)
            {
                if (keys.Any(key => !FlatOrStep(key["inSlope"]?.AsFloat() ?? 0) ||
                    !FlatOrStep(key["outSlope"]?.AsFloat() ?? 0))) return false;
                continue;
            }
            bool closed = values.All(value => value == 100) && keys.All(key =>
                FlatOrStep(key["inSlope"]?.AsFloat() ?? 0) && FlatOrStep(key["outSlope"]?.AsFloat() ?? 0));
            bool pulse = values[0] == 0 && values[^1] == 0 && values.Max() == 100;
            if ((!closed && !pulse) || raised != null || SidePreset(shape) != "blink") return false;
            raised = new(path, shape);
            if (HasVisibilityCurves(clip, new[] { raised })) return false;
        }
        return true;
    }

    private static bool FlatOrStep(float slope) => slope == 0 || float.IsPositiveInfinity(slope);

    private static bool PlaysTimedState(YamlNode clip, ExpressionBinding raised, YamlNode transition, float exit)
    {
        float blend = transition["m_TransitionDuration"]?.AsFloat(0) ?? 0;
        var settings = clip["m_AnimationClipSettings"];
        float start = settings?["m_StartTime"]?.AsFloat(0) ?? 0;
        float stop = settings?["m_StopTime"]?.AsFloat(float.NaN) ?? float.NaN;
        if ((settings?["m_CycleOffset"]?.AsFloat() ?? 0) != 0 ||
            (transition["m_TransitionOffset"]?.AsFloat() ?? 0) != 0) return false;
        if (!float.IsFinite(stop))
            stop = (clip["m_FloatCurves"]?.Seq ?? new()).SelectMany(curve => curve["curve"]?["m_Curve"]?.Seq ?? new())
                .Select(key => key["time"]?.AsFloat(float.NaN) ?? float.NaN)
                .Where(float.IsFinite).DefaultIfEmpty(float.NaN).Max();
        if (!float.IsFinite(blend) || blend < 0 ||
            exit == 0 && blend == 0 || !float.IsFinite(start) || !float.IsFinite(stop) || stop <= start) return false;
        float playedUntil = start + exit * (stop - start);
        if (!float.IsFinite(playedUntil)) return false;
        if (raised == null) return true;
        var matches = (clip["m_FloatCurves"]?.Seq ?? new()).Where(candidate =>
            candidate["classID"]?.AsInt() == 137 && candidate["path"]?.AsString() == raised.Path &&
            candidate["attribute"]?.AsString() == "blendShape." + raised.Shape).ToArray();
        if (matches.Length != 1) return false;
        var keys = matches[0]["curve"]?["m_Curve"]?.Seq;
        if (exit == 0 && blend > 0)
            return keys != null && keys.Count > 0 && keys.All(key => key["value"]?.AsFloat() == 100 &&
                FlatOrStep(key["inSlope"]?.AsFloat() ?? 0) && FlatOrStep(key["outSlope"]?.AsFloat() ?? 0));
        return keys != null && keys.Any(key => key["value"]?.AsFloat() == 100 &&
            key["time"]?.AsFloat(float.NaN) is float time && float.IsFinite(time) &&
            time >= start && time <= stop && time < playedUntil);
    }

    private static bool HasTimedNeutral(YamlNode state, YamlNode clip, ExpressionBinding binding, VrchatAvatar avatar)
    {
        if (HasVisibilityCurves(clip, new[] { binding })) return false;
        var curves = clip["m_FloatCurves"]?.Seq ?? new();
        var matched = curves.Where(curve => curve["classID"]?.AsInt() == 137 &&
            curve["path"]?.AsString() == binding.Path &&
            curve["attribute"]?.AsString() == "blendShape." + binding.Shape).ToArray();
        return matched.Length == 1 || matched.Length == 0 && curves.Count == 0 &&
            state["m_WriteDefaultValues"]?.AsBool() == true && HasSerializedOpenWeight(avatar, binding);
    }

    private static bool HasSerializedOpenWeight(VrchatAvatar avatar, ExpressionBinding binding)
    {
        var candidates = avatar.RendererMaterials.Where(renderer =>
            renderer.SourcePath != null
                ? UnityModelPath.Normalize(renderer.SourcePath) == UnityModelPath.Normalize(binding.Path)
                : binding.Path == renderer.RendererGameObjectName).ToArray();
        if (candidates.Length != 1) return false;
        var selected = candidates[0];
        var names = avatar.BlendShapeNamesFor(selected.FbxGuid, selected.RendererGameObjectName,
            selected.PrefabObjectKey, selected.SourcePath);
        if (names == null) return false;
        int index = -1;
        for (int i = 0; i < names.Count; i++)
            if (names[i] == binding.Shape)
            {
                if (index >= 0) return false;
                index = i;
            }
        if (index < 0) return false;
        var weights = selected.InitialBlendShapes.Where(weight => weight.Index == index).ToArray();
        if (weights.Length == 1) return weights[0].Weight == 0;
        if (weights.Length != 0 || selected.FbxGuid == null || selected.SourcePath == null) return false;
        var source = new VrchatModelRendererReference(selected.FbxGuid, selected.SourcePath);
        if (!avatar.ModelBlendShapeNamesByPath.TryGetValue(source, out var sourceNames) ||
            index >= sourceNames.Count || sourceNames[index] != binding.Shape) return false;
        return !avatar.FbxBlendShapeDefaultWeights.TryGetValue(source, out var defaults) ||
            index < defaults.Count && defaults[index] == 0;
    }
}
