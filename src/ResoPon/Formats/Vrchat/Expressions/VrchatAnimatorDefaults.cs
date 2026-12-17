using ResoPon.Contracts;
using VrmToResonitePackage.Unity;

namespace VrmToResonitePackage.Vrchat;

internal static class VrchatAnimatorDefaults
{
    internal static IEnumerable<ExpressionParameter> ExtractParameters(UnityPackage package, YamlNode descriptor)
    {
        var reference = descriptor?["expressionParameters"];
        if (descriptor?["customExpressions"]?.AsBool() != true || reference?.Guid == null ||
            (reference.FileID ?? 0) == 0) yield break;
        var document = package.ReadAssetDocument(reference.Guid, reference.FileID.Value);
        var script = document?.Root?["m_Script"];
        if (document?.ClassId != 114 || script?.Guid != VrchatConstants.AvatarDescriptorScriptGuid ||
            script.FileID != -1506855854) yield break;
        foreach (var p in document.Root["parameters"]?.Seq ?? new())
            yield return new ExpressionParameter
            {
                Name = p["name"]?.AsString(),
                Type = p["valueType"]?.AsInt(-1) ?? -1,
                Value = p["defaultValue"]?.AsFloat(float.NaN) ?? float.NaN,
            };
    }

    internal static Dictionary<string, (int Type, float Value)> Defaults(IEnumerable<ExpressionParameter> parameters)
    {
        var result = new Dictionary<string, (int, float)>(StringComparer.Ordinal);
        foreach (var group in parameters.GroupBy(p => p.Name, StringComparer.Ordinal))
        {
            if (group.Count() != 1) continue;
            var p = group.First();
            AddParameter(result, p.Name, p.Type, p.Value);
        }
        return result;
    }

    internal static void AddParameter(Dictionary<string, (int Type, float Value)> result, string name, int type, float value)
    {
        if (string.IsNullOrEmpty(name) || !float.IsFinite(value)) return;
        if (type == 0 && (double)value is >= int.MinValue and <= int.MaxValue) result.Add(name, (3, (int)value));
        if (type == 1) result.Add(name, (1, value));
        if (type == 2) result.Add(name, (4, value != 0 ? 1 : 0));
    }

    /// <summary>Solo applies to siblings in one transition list, before testing conditions.</summary>
    internal static IEnumerable<YamlNode> ActiveTransitions(UnityScene controller, IEnumerable<YamlNode> references)
    {
        var unmuted = (references ?? Enumerable.Empty<YamlNode>()).Where(reference =>
            controller.Doc(reference.FileID ?? 0)?.Root is {} node && node["m_Mute"]?.AsBool() != true).ToArray();
        bool solo = unmuted.Any(reference => controller.Doc(reference.FileID ?? 0).Root["m_Solo"]?.AsBool() == true);
        return solo ? unmuted.Where(reference => controller.Doc(reference.FileID ?? 0).Root["m_Solo"]?.AsBool() == true) : unmuted;
    }

    public static Dictionary<long, YamlNode> Resolve(UnityScene controller, YamlNode settings,
        Dictionary<string, float> parameters, IReadOnlyDictionary<string, int> driverParameterTypes,
        Func<YamlNode, YamlNode> readClip = null)
    {
        var states = new Dictionary<long, YamlNode>();
        var entered = new HashSet<YamlNode>();
        var owners = new Dictionary<YamlNode, long>();
        var parents = new Dictionary<long, long>();
        foreach (YamlNode layer in settings?["m_AnimatorLayers"]?.Seq ?? new())
        {
            long machine = layer["m_StateMachine"]?.FileID ?? 0;
            IndexMachine(machine, 0);
            states[machine] = Entry(machine, new());
        }
        // Parameter drivers also run on zero-weight control layers. Only Set is deterministic.
        for (int pass = 0; pass < 32; pass++)
        {
            bool changed = false;
            foreach (YamlNode state in states.Values.Where(s => s != null))
            {
                if (!entered.Add(state) || driverParameterTypes == null) continue;
                foreach (YamlNode reference in state["m_StateMachineBehaviours"]?.Seq ?? new())
                {
                    YamlNode behaviour = controller.Doc(reference.FileID ?? 0)?.Root;
                    YamlNode script = behaviour?["m_Script"];
                    if (script?.Guid != VrchatConstants.AvatarDescriptorScriptGuid || script.FileID != -706344726 ||
                        behaviour["m_Enabled"]?.AsBool() == false) continue;
                    foreach (YamlNode parameter in behaviour["parameters"]?.Seq ?? new())
                    {
                        string name = parameter["name"]?.AsString();
                        if (name == null || !driverParameterTypes.TryGetValue(name, out int type)) continue;
                        if (parameter["type"]?.AsInt() != 0)
                        {
                            parameters.Remove(name);
                            continue;
                        }
                        float value = parameter["value"]?.AsFloat() ?? 0;
                        switch (type)
                        {
                            case 1: parameters[name] = value; break;
                            case 3: parameters[name] = (int)MathF.Round(value); break;
                            case 4: parameters[name] = value > 0.5f ? 1 : 0; break;
                        }
                    }
                }
            }
            foreach (long machine in states.Keys.ToArray())
            {
                YamlNode state = states[machine];
                if (state == null) continue;
                // Only the active state machine and its ancestors contribute Any State
                // transitions. Sibling machines must not affect the current expression.
                var path = new List<long>();
                long current = owners.GetValueOrDefault(state, machine);
                while (current != 0 && !path.Contains(current))
                {
                    path.Add(current);
                    current = parents.GetValueOrDefault(current);
                }
                path.Reverse();
                var anyState = path.SelectMany(id =>
                    ActiveTransitions(controller, controller.Doc(id)?.Root?["m_AnyStateTransitions"]?.Seq)).ToList();
                var transitions = anyState.Concat(ActiveTransitions(controller, state["m_Transitions"]?.Seq));
                foreach (YamlNode reference in transitions)
                {
                    YamlNode transition = controller.Doc(reference.FileID ?? 0)?.Root;
                    if (!Enabled(transition)) continue;
                    if (transition["m_IsExit"]?.AsBool() == true || transition["m_HasExitTime"]?.AsBool() == true &&
                        (!CanLeaveEmptyClipAtStart(state, transition) || anyState.Contains(reference) ||
                        transitions.Any(other => other != reference && Enabled(controller.Doc(other.FileID ?? 0)?.Root))))
                    {
                        states[machine] = null;
                        changed = true;
                        break;
                    }
                    YamlNode next = controller.Doc(transition["m_DstState"]?.FileID ?? 0)?.Root;
                    if (next == null && (transition["m_DstStateMachine"]?.FileID ?? 0) != 0)
                        next = Entry(transition["m_DstStateMachine"].FileID.Value, new());
                    if (next == null) continue;
                    if (next == state && anyState.Contains(reference) &&
                        transition["m_CanTransitionToSelf"]?.AsBool() != true) continue;
                    // A cycle cannot be reduced to one permanent startup expression.
                    states[machine] = entered.Contains(next) ? null : next;
                    changed = true;
                    break;
                }
            }
            if (!changed) return states;
        }
        // A startup graph that fails to settle is not safe to turn into a permanent face driver.
        return new();

        bool CanLeaveEmptyClipAtStart(YamlNode state, YamlNode transition)
        {
            float exitTime = transition["m_ExitTime"]?.AsFloat(float.NaN) ?? float.NaN;
            float speed = state["m_Speed"]?.AsFloat(float.NaN) ?? 1;
            if (readClip == null || exitTime != 0 || !float.IsFinite(speed) || speed <= 0 ||
                (transition["m_DstState"]?.FileID ?? 0) == 0 || (transition["m_Conditions"]?.Seq?.Count ?? 0) != 0 ||
                (transition["m_TransitionOffset"]?.AsFloat(float.NaN) ?? 0) != 0 ||
                state["m_SpeedParameterActive"]?.AsBool() == true || state["m_TimeParameterActive"]?.AsBool() == true ||
                state["m_CycleOffsetParameterActive"]?.AsBool() == true ||
                (state["m_CycleOffset"]?.AsFloat(float.NaN) ?? 0) != 0) return false;
            var clip = readClip(state["m_Motion"]);
            float start = clip?["m_AnimationClipSettings"]?["m_StartTime"]?.AsFloat(float.NaN) ?? 0;
            float stop = clip?["m_AnimationClipSettings"]?["m_StopTime"]?.AsFloat(float.NaN) ?? float.NaN;
            return clip != null && float.IsFinite(start) && float.IsFinite(stop) && stop > start &&
                (clip["m_ClipBindingConstant"]?["genericBindings"]?.Seq?.Count ?? 0) == 0 &&
                (clip["m_Events"]?.Seq?.Count ?? 0) == 0 &&
                (clip["m_FloatCurves"]?.Seq?.Count ?? 0) == 0 && (clip["m_PPtrCurves"]?.Seq?.Count ?? 0) == 0 &&
                (clip["m_RotationCurves"]?.Seq?.Count ?? 0) == 0 && (clip["m_CompressedRotationCurves"]?.Seq?.Count ?? 0) == 0 &&
                (clip["m_EulerCurves"]?.Seq?.Count ?? 0) == 0 && (clip["m_PositionCurves"]?.Seq?.Count ?? 0) == 0 &&
                (clip["m_ScaleCurves"]?.Seq?.Count ?? 0) == 0;
        }

        void IndexMachine(long id, long parent)
        {
            if (id == 0 || !parents.TryAdd(id, parent)) return;
            var node = controller.Doc(id)?.Root;
            foreach (var child in node?["m_ChildStates"]?.Seq ?? new())
            {
                var state = controller.Doc(child["m_State"]?.FileID ?? 0)?.Root;
                if (state != null) owners[state] = id;
            }
            foreach (var child in node?["m_ChildStateMachines"]?.Seq ?? new())
                IndexMachine(child["m_StateMachine"]?.FileID ?? 0, id);
        }

        YamlNode Entry(long machine, HashSet<long> visited)
        {
            if (machine == 0 || !visited.Add(machine)) return null;
            YamlNode node = controller.Doc(machine)?.Root;
            foreach (YamlNode reference in ActiveTransitions(controller, node?["m_EntryTransitions"]?.Seq))
            {
                YamlNode transition = controller.Doc(reference.FileID ?? 0)?.Root;
                if (!Enabled(transition)) continue;
                long state = transition["m_DstState"]?.FileID ?? 0;
                if (state != 0) return OwnedState(state, machine);
                long child = transition["m_DstStateMachine"]?.FileID ?? 0;
                IndexMachine(child, machine);
                return Entry(child, visited);
            }
            return OwnedState(node?["m_DefaultState"]?.FileID ?? 0, machine);
        }

        YamlNode OwnedState(long id, long machine)
        {
            var state = controller.Doc(id)?.Root;
            if (state != null) owners.TryAdd(state, machine);
            return state;
        }

        bool Enabled(YamlNode transition) => transition != null && transition["m_Mute"]?.AsBool() != true &&
            (transition["m_Conditions"]?.Seq ?? new()).All(Matches);

        bool Matches(YamlNode condition)
        {
            if (!parameters.TryGetValue(condition["m_ConditionEvent"]?.AsString() ?? "", out float value)) return false;
            return VrchatAnimatorGraph.Matches(condition, value);
        }
    }
}
