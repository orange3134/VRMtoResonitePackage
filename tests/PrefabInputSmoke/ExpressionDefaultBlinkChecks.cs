using VrmToResonitePackage.Unity;
using VrmToResonitePackage.Vrchat;

internal static class ExpressionDefaultBlinkChecks
{
    public static void Run(Func<string, string, string, string> asset, string selected)
    {
        const string controllerGuid = "74ba0100000000000000000000000001";
        const string clipGuid = "74ba0100000000000000000000000002";
        const string parametersGuid = "74ba0100000000000000000000000003";
        const string emptyGuid = "74ba0100000000000000000000000004";
        const string overrideGuid = "74ba0100000000000000000000000005";
        string controller = $$"""
--- !u!91 &9100000
AnimatorController:
  m_AnimatorParameters:
  - m_Name: FaceBank
    m_Type: 3
    m_DefaultInt: 0
  m_AnimatorLayers:
  - m_StateMachine: {fileID: 100}
  - m_StateMachine: {fileID: 200}
    m_DefaultWeight: 1
  - m_StateMachine: {fileID: 500}
    m_DefaultWeight: 0
--- !u!1107 &100
AnimatorStateMachine:
  m_DefaultState: {fileID: 101}
--- !u!1102 &101
AnimatorState:
  m_Motion: {fileID: 0}
--- !u!1107 &200
AnimatorStateMachine:
  m_ChildStates:
  - m_State: {fileID: 201}
  m_ChildStateMachines:
  - m_StateMachine: {fileID: 300}
  m_EntryTransitions:
  - {fileID: 401}
  m_DefaultState: {fileID: 201}
--- !u!1102 &201
AnimatorState:
  m_Motion: {fileID: 0}
--- !u!1107 &300
AnimatorStateMachine:
  m_ChildStates:
  - m_State: {fileID: 301}
  - m_State: {fileID: 302}
  m_DefaultState: {fileID: 301}
--- !u!1102 &301
AnimatorState:
  m_Speed: 8
  m_Motion: {fileID: 7400000, guid: {{emptyGuid}}}
  m_Transitions:
  - {fileID: 402}
--- !u!1102 &302
AnimatorState:
  m_Motion: {fileID: 7400000, guid: {{clipGuid}}}
--- !u!1109 &401
AnimatorTransition:
  m_Conditions:
  - m_ConditionMode: 6
    m_ConditionEvent: FaceBank
    m_EventTreshold: 2
  m_DstStateMachine: {fileID: 300}
--- !u!1101 &402
AnimatorStateTransition:
  m_DstState: {fileID: 302}
  m_HasExitTime: 1
  m_ExitTime: 0
--- !u!1107 &500
AnimatorStateMachine:
  m_DefaultState: {fileID: 501}
--- !u!1102 &501
AnimatorState:
  m_Motion: {fileID: 7400000, guid: {{overrideGuid}}}
""";
        string descriptor = $$"""
customExpressions: 1
expressionParameters: {fileID: 11400000, guid: {{parametersGuid}}}
baseAnimationLayers:
- type: 5
  animatorController: {fileID: 9100000, guid: {{controllerGuid}}}
""";
        string Curve(string name, params int[] values) =>
            "  - curve:\n      m_Curve:\n" + string.Concat(values.Select((value, index) =>
                $"      - time: {index}\n        value: {value}\n")) +
                $"    attribute: blendShape.{name}\n    path: Head/Face\n    classID: 137\n";
        string clip = "--- !u!74 &7400000\nAnimationClip:\n  m_AnimationClipSettings:\n    m_LoopTime: 1\n  m_FloatCurves:\n" +
            Curve("まばたき", 0, 100, 0, 100, 0) + Curve("eyeBlinkLeft", 0) + Curve("eyeBlinkRight", 0) +
            Curve("Mouth", 40, 20, 40) + Curve("Pupil", 70);
        string empty = "--- !u!74 &7400000\nAnimationClip:\n  m_AnimationClipSettings:\n    m_StopTime: 1\n  m_FloatCurves: []\n";
        void WriteParameters(int bank, int type = 0) =>
            asset("Assets/DefaultFaceParameters.asset", parametersGuid, $$"""
--- !u!114 &11400000
MonoBehaviour:
  m_Script: {fileID: -1506855854, guid: 67cc4cb7839cd3741b63733d5adf0442}
  parameters:
  - name: FaceBank
    valueType: {{type}}
    defaultValue: {{bank}}
""");
        VrchatAvatar Parse(string graph, string motion, string settings)
        {
            asset("Assets/DefaultFace.controller", controllerGuid, graph);
            asset("Assets/DefaultFace.anim", clipGuid, motion);
            using var package = UnityPackage.Open(selected);
            var avatar = new VrchatAvatar { VisemeRendererPath = "Head/Face" };
            VrchatAnimatorFaceParser.Apply(package, UnityYaml.ParseFlatDocument(settings), avatar);
            return avatar;
        }

        asset("Assets/EmptyFace.anim", emptyGuid, empty);
        asset("Assets/OverrideFace.anim", overrideGuid, "--- !u!74 &7400000\nAnimationClip:\n  m_FloatCurves:\n" +
            Curve("まばたき", 0));
        WriteParameters(2);
        var detected = Parse(controller, clip, descriptor);
        Check(detected.Blink is { MeshGameObjectPath: "Head/Face", BlendShapeName: "まばたき", Preset: "blink" } &&
            detected.AdditionalBlinks.Count == 0 && detected.BlinkInitialValues.Count == 1 &&
            detected.BlinkInitialValues.Single().Value == 0,
            "descriptor expression defaults select the authored blink in a mixed startup loop");
        Check(VrchatModelAdapter.ToVrmModel(detected).Expressions.Single(e => e.Preset == "blink")
            .Binds.Single().Weight == 1, "the selected eyelid reaches the avatar adapter at full weight");
        Check(Parse(controller.Replace("m_DefaultInt: 0", "m_DefaultInt: 2"), clip, descriptor).Blink?.BlendShapeName == "まばたき",
            "matching Animator and expression defaults also select the authored blink");
        Check(Parse(controller, clip, descriptor.Replace("customExpressions: 1", "customExpressions: 0")).Blink == null,
            "disabled custom expressions cannot activate an inactive face bank");
        WriteParameters(2, type: 1);
        Check(Parse(controller, clip, descriptor).Blink == null,
            "an expression parameter with an incompatible type cannot activate the blink bank");
        WriteParameters(0);
        Check(Parse(controller, clip, descriptor).Blink == null, "an inactive face bank cannot supply the blink");
        WriteParameters(2);
        Check(Parse(controller, clip.Replace("blendShape.まばたき", "blendShape.Smile"), descriptor).Blink == null,
            "unrelated motion cannot supply a blink");
        Check(Parse(controller, clip.Replace("value: 100", "value: 40"), descriptor).Blink == null,
            "partially closing the eyelid cannot supply a full blink");
        Check(Parse(controller, clip.Replace("value: 0", "value: 20"), descriptor).Blink == null,
            "a nonzero eyelid baseline cannot supply an open pose");
        Check(Parse(controller, clip.Replace("blendShape.まばたき", "blendShape.まばたき左"), descriptor).Blink == null,
            "a single moving eyelid cannot supply an authored binocular blink");
        Check(Parse(controller, clip.Replace("path: Head/Face", "path: Other/Face"), descriptor).Blink == null,
            "a different renderer with the same leaf name cannot supply the face blink");
        Check(Parse(controller, clip.Replace("    m_LoopTime: 1", "    m_LoopTime: 1\n    m_StopTime: 0.5"), descriptor).Blink == null,
            "closing keys outside the loop's playback interval cannot supply a blink");
        Check(Parse(controller.Replace("    m_DefaultWeight: 0", "    m_DefaultWeight: 1"), clip, descriptor).Blink == null,
            "a later active FX layer writing the same eyelid blocks the inferred blink");
        Check(Parse(controller.Replace("m_ExitTime: 0", "m_ExitTime: 1.5"), clip, descriptor).Blink == null,
            "an exit time beyond the empty clip's playback cannot lead to the inferred blink");
        Check(Parse(controller.Replace("m_Speed: 8", "m_Speed: -1"), clip, descriptor).Blink == null,
            "a reverse-playing relay cannot establish a reachable blink");
        Check(Parse(controller.Replace("m_Speed: 8", "m_Speed: 8\n  m_SpeedParameterActive: 1"), clip, descriptor).Blink == null,
            "a parameter controlling relay playback prevents proving the blink is reachable");
        Check(Parse(controller, clip + "  - attribute: m_IsActive\n    path: Head\n    classID: 1\n", descriptor).Blink == null,
            "a visibility track on an ancestor blocks the blink");
        Check(Parse(controller.Replace("    m_DefaultWeight: 1", "    m_DefaultWeight: 0.5"), clip, descriptor).Blink == null,
            "a partially weighted layer cannot supply a full blink");
        asset("Assets/EmptyFace.anim", emptyGuid, empty.Replace("  m_FloatCurves: []\n", "  m_FloatCurves:\n" + Curve("Mouth", 20)));
        Check(Parse(controller, clip, descriptor).Blink == null, "an animated state cannot be crossed as an empty relay");
        Console.WriteLine("PASS: blink in the face loop selected by descriptor expression defaults");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
