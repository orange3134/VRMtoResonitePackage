using VrmToResonitePackage.Expressions;
using VrmToResonitePackage.Unity;

namespace VrmToResonitePackage.Vrchat;

internal sealed partial class VrchatBlinkLoop
{
    public static VrchatBlinkLoop ReadSwitchable(UnityScene controller, YamlNode machine, YamlNode settings,
        Func<YamlNode, YamlNode> clip, Func<string, string, bool> preferredFaceChannel = null,
        Func<ExpressionBinding, bool> allowsCompanion = null)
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
        float speed = PlaybackSpeed(on);
        if (speed <= 0) return null;
        var pulse = Read(clip(on["m_Motion"]), preferredFaceChannel, allowsCompanion: allowsCompanion,
            sampleSpeed: SamplingSpeed(on, speed));
        if (pulse == null) return null;
        var idle = clip(off?["m_Motion"]);
        if (idle == null || idle["m_FloatCurves"]?.Seq?.Count > 0) return null;

        var playingTransitions = Transitions(on).ToArray();
        var stop = Switch(playingTransitions.FirstOrDefault(), paused);
        var resume = Switch(Transitions(off).FirstOrDefault(), playing);
        string parameter = stop?["m_ConditionEvent"]?.AsString();
        if (parameter == null || resume?["m_ConditionEvent"]?.AsString() != parameter) return null;
        var declaration = settings["m_AnimatorParameters"]?.Seq?.FirstOrDefault(p =>
            p["m_Name"]?.AsString() == parameter && p["m_Type"]?.AsInt() == 4);
        if (declaration == null) return null;
        bool defaultValue = declaration["m_DefaultBool"]?.AsBool() == true;
        int stopMode = defaultValue ? 2 : 1;
        if (resume["m_ConditionMode"]?.AsInt() != (defaultValue ? 1 : 2) ||
            stop["m_ConditionMode"]?.AsInt() != stopMode) return null;
        foreach (var edge in playingTransitions.Skip(1))
        {
            if (edge["m_Conditions"]?.Seq?.Any(condition =>
                condition["m_ConditionEvent"]?.AsString() == parameter &&
                condition["m_ConditionMode"]?.AsInt() == stopMode) != true) return null;
        }
        return pulse;

        IEnumerable<YamlNode> Transitions(YamlNode state) =>
            VrchatAnimatorDefaults.ActiveTransitions(controller, state?["m_Transitions"]?.Seq)
                .Select(reference => controller.Doc(reference.FileID ?? 0).Root);

        static YamlNode Switch(YamlNode edge, long destination)
        {
            if (edge?["m_DstState"]?.FileID != destination || edge["m_IsExit"]?.AsBool() == true ||
                edge["m_HasExitTime"]?.AsBool() == true) return null;
            var conditions = edge["m_Conditions"]?.Seq;
            return conditions?.Count == 1 ? conditions[0] : null;
        }
    }
}
