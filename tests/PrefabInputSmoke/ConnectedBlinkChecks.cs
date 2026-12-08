using VrmToResonitePackage.Unity;
using VrmToResonitePackage.Vrchat;

internal static class ConnectedBlinkChecks
{
    public static void Run(Func<string, string, string, string> asset, string selected)
    {
        const string controllerGuid = "a8b10000000000000000000000000001";
        const string closedGuid = "a8b10000000000000000000000000002";
        const string openGuid = "a8b10000000000000000000000000003";

        string Curve(string shape, int weight, string path = "Body") =>
            $"  - curve:\n      m_Curve:\n      - time: 0\n        value: {weight}\n" +
            $"    attribute: blendShape.{shape}\n    path: {path}\n    classID: 137\n";
        string Clip(string curves) => "--- !u!74 &7400000\nAnimationClip:\n  m_AnimationClipSettings:\n" +
            "    m_LoopTime: 0\n  m_FloatCurves:\n" + curves;
        string closed = Clip(Curve("E_Blink", 0) + Curve("Smile", 0) + Curve("vrc.blink", 100));
        string open = Clip(Curve("vrc.blink", 0));
        asset("Assets/ConnectedClosed.anim", closedGuid, closed);
        asset("Assets/ConnectedOpen.anim", openGuid, open);

        string controller = $$"""
--- !u!91 &91
AnimatorController:
  m_AnimatorParameters:
  - m_Name: Face_Changing
    m_Type: 4
    m_DefaultBool: 0
  - m_Name: Face_Sleep
    m_Type: 4
    m_DefaultBool: 0
  m_AnimatorLayers:
  - m_StateMachine: {fileID: 100}
    m_DefaultWeight: 1
--- !u!1107 &100
AnimatorStateMachine:
  m_DefaultState: {fileID: 101}
  m_ChildStates:
  - m_State: {fileID: 101}
  - m_State: {fileID: 102}
  - m_State: {fileID: 103}
--- !u!1102 &101
AnimatorState:
  m_Name: Empty
  m_Motion: {fileID: 0}
  m_Transitions:
  - {fileID: 201}
--- !u!1102 &102
AnimatorState:
  m_Name: Blinking
  m_Motion: {fileID: 7400000, guid: {{closedGuid}}}
  m_Transitions:
  - {fileID: 202}
--- !u!1102 &103
AnimatorState:
  m_Name: Blink End
  m_Motion: {fileID: 7400000, guid: {{openGuid}}}
  m_Transitions:
  - {fileID: 203}
--- !u!1101 &201
AnimatorStateTransition:
  m_Conditions:
  - m_ConditionMode: 1
    m_ConditionEvent: Face_Changing
  - m_ConditionMode: 2
    m_ConditionEvent: Face_Sleep
  m_DstState: {fileID: 102}
--- !u!1101 &202
AnimatorStateTransition:
  m_Conditions:
  - m_ConditionMode: 2
    m_ConditionEvent: Face_Changing
  m_DstState: {fileID: 103}
--- !u!1101 &203
AnimatorStateTransition:
  m_Conditions: []
  m_DstState: {fileID: 101}
""";

        VrchatAvatar Parse(string source, bool descriptor = false)
        {
            asset("Assets/ConnectedBlink.controller", controllerGuid, source);
            using var package = UnityPackage.Open(selected);
            var avatar = new VrchatAvatar();
            if (descriptor)
                avatar.Blink = new VrchatBlink { MeshGameObjectPath = "Body", MeshGameObjectName = "Body",
                    BlendShapeName = "explicit", BlendShapeIndex = 9 };
            VrchatAnimatorFaceParser.Apply(package, UnityYaml.ParseFlatDocument(
                $"baseAnimationLayers:\n- type: 5\n  animatorController: {{guid: {controllerGuid}}}\n"), avatar);
            return avatar;
        }

        var detected = Parse(controller);
        Check(detected.Blink?.BlendShapeName == "vrc.blink" && detected.Blink.MeshGameObjectPath == "Body" &&
            detected.BlinkInitialValues.Count == 1 && detected.BlinkInitialValues.Single().Value == 0,
            "connected closed and open FX states identify one eyelid without resetting unrelated shapes");
        Check(VrchatModelAdapter.ToVrmModel(detected).Expressions.Single(e => e.Preset == "blink")
            .Binds.Single().Weight == 1, "connected FX eyelid reaches the avatar model");
        Check(Parse(controller, descriptor: true).Blink?.BlendShapeName == "explicit",
            "descriptor eyelid remains authoritative");
        Check(Parse(controller.Replace("  - {fileID: 201}", "")).Blink == null,
            "an unconnected named blink pose is not imported");
        Check(Parse(controller.Replace("  - {fileID: 202}", "")).Blink == null,
            "a closed state without its open transition is not imported");
        Check(Parse(controller.Replace("  m_DstState: {fileID: 102}",
            "  m_Mute: 1\n  m_DstState: {fileID: 102}")).Blink == null,
            "a muted entry transition cannot supply a blink");
        asset("Assets/ConnectedOpen.anim", openGuid, Clip(Curve("vrc.blink", 0, "Other/Body")));
        Check(Parse(controller).Blink == null, "the open pose must reset the same renderer");
        asset("Assets/ConnectedOpen.anim", openGuid, open);
        asset("Assets/ConnectedClosed.anim", closedGuid,
            Clip(Curve("E_Blink", 0) + Curve("Smile", 100) + Curve("vrc.blink", 100)));
        Check(Parse(controller).Blink == null, "a mixed facial expression is not an eyelid-only blink");
        asset("Assets/ConnectedClosed.anim", closedGuid, closed);
        Console.WriteLine("PASS: connected FX blink states and rejection cases");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
