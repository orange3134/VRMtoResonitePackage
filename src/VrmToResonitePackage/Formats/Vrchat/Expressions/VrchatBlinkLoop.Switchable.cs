using VrmToResonitePackage.Unity;

namespace VrmToResonitePackage.Vrchat;

internal sealed partial class VrchatBlinkLoop
{
    public static VrchatBlinkLoop ReadSwitchable(UnityScene controller, YamlNode machine, YamlNode settings,
        Func<YamlNode, YamlNode> clip)
    {
        var children = machine?["m_ChildStates"]?.Seq;
        if (children?.Count != 2 || machine["m_AnyStateTransitions"]?.Seq?.Count > 0 ||
            machine["m_EntryTransitions"]?.Seq?.Count > 0 || machine["m_ChildStateMachines"]?.Seq?.Count > 0)
            return null;
        long playing = machine["m_DefaultState"]?.FileID ?? 0;
        var states = children.Select(child => child["m_State"]?.FileID ?? 0).ToArray();
        if (playing == 0 || !states.Contains(playing) || states[0] == states[1]) return null;
        long paused = states.First(id => id != playing);
        var on = controller.Doc(playing)?.Root;
        var off = controller.Doc(paused)?.Root;
        var pulse = Read(clip(on?["m_Motion"]));
        if (pulse == null || on["m_TimeParameterActive"]?.AsBool() == true ||
            on["m_SpeedParameterActive"]?.AsBool() == true || (on["m_Speed"]?.AsFloat() ?? 1) <= 0) return null;
        var idle = clip(off?["m_Motion"]);
        if (idle == null || idle["m_FloatCurves"]?.Seq?.Count > 0) return null;

        var stop = Switch(on, paused);
        var resume = Switch(off, playing);
        string parameter = stop?["m_ConditionEvent"]?.AsString();
        if (parameter == null || resume?["m_ConditionEvent"]?.AsString() != parameter) return null;
        var declaration = settings["m_AnimatorParameters"]?.Seq?.FirstOrDefault(p =>
            p["m_Name"]?.AsString() == parameter && p["m_Type"]?.AsInt() == 4);
        if (declaration == null) return null;
        bool defaultValue = declaration["m_DefaultBool"]?.AsBool() == true;
        return resume["m_ConditionMode"]?.AsInt() == (defaultValue ? 1 : 2) &&
            stop["m_ConditionMode"]?.AsInt() == (defaultValue ? 2 : 1) ? pulse : null;

        YamlNode Switch(YamlNode state, long destination)
        {
            var first = VrchatAnimatorDefaults.ActiveTransitions(controller, state?["m_Transitions"]?.Seq).FirstOrDefault();
            var edge = controller.Doc(first?.FileID ?? 0)?.Root;
            if (edge?["m_DstState"]?.FileID != destination || edge["m_IsExit"]?.AsBool() == true ||
                edge["m_HasExitTime"]?.AsBool() == true) return null;
            var conditions = edge["m_Conditions"]?.Seq;
            return conditions?.Count == 1 ? conditions[0] : null;
        }
    }
}
