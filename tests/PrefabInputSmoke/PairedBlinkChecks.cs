using VrmToResonitePackage.Unity;
using VrmToResonitePackage.Vrchat;

internal static class PairedBlinkChecks
{
    public static void Run(Func<string, string, string, string> asset, string selected)
    {
        const string graph = """
--- !u!1107 &10
AnimatorStateMachine:
  m_DefaultState: {fileID: 11}
--- !u!1102 &11
AnimatorState:
  m_Name: Blink
  m_Speed: 1
  m_Motion: {fileID: 7400000, guid: aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa}
  m_Transitions:
  - {fileID: 13}
--- !u!1101 &13
AnimatorStateTransition:
  m_Conditions:
  - m_ConditionMode: 6
    m_ConditionEvent: GestureRight
    m_EventTreshold: 0
  m_DstState: {fileID: 12}
  m_HasExitTime: 0
--- !u!1102 &12
AnimatorState:
  m_Name: Idle
  m_Speed: 1
  m_Motion: {fileID: 7400000, guid: bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb}
""";
        static string Curve(string shape, params int[] values) =>
            "  - curve:\n      m_Curve:\n" + string.Concat(values.Select((value, index) =>
                $"      - time: {index * 0.1m}\n        value: {value}\n")) +
            $"    attribute: blendShape.{shape}\n    path: Body\n    classID: 137\n";
        string closed = "m_FloatCurves:\n" + Curve("Eye_Close_L", 100) + Curve("Eye_Close_R", 100) +
            Curve("Brow_Down_L", 10) + Curve("Brow_Down_R", 10);
        string idle = "m_AnimationClipSettings:\n  m_LoopTime: 0\nm_FloatCurves:\n" +
            Curve("Eye_Close_L", 0, 100, 0) + Curve("Eye_Close_R", 0, 100, 0) +
            Curve("Brow_Down_L", 0, 11, 0) + Curve("Brow_Down_R", 0, 11, 0);

        VrchatBlinkLoop Read(string source = graph, string closedSource = null, string idleSource = null,
            string layerSource = "m_Mask: {fileID: 0}", int gesture = 0)
        {
            var controller = UnityScene.Parse(source);
            using var package = UnityPackage.Open(selected);
            return VrchatBlinkLoop.ReadPaired(package, UnityYaml.ParseFlatDocument(layerSource), controller,
                controller.Doc(10)?.Root, controller.Doc(12)?.Root,
                motion => UnityYaml.ParseFlatDocument(motion?.Guid switch
                {
                    "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa" => closedSource ?? closed,
                    "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb" => idleSource ?? idle,
                    _ => null,
                }), new Dictionary<string, float> { ["GestureRight"] = gesture });
        }

        var blink = Read();
        Check(blink?.Bindings.Count == 2 &&
            blink.Bindings.Any(binding => binding.Preset == "blinkLeft" && binding.BlendShapeName == "Eye_Close_L") &&
            blink.Bindings.Any(binding => binding.Preset == "blinkRight" && binding.BlendShapeName == "Eye_Close_R") &&
            blink.InitialValues.Count == 2 && blink.InitialValues.Values.All(value => value == 0),
            "paired idle pulse yields only synchronized left and right eyelids");
        Check(Read(idleSource: idle.Replace(Curve("Eye_Close_R", 0, 100, 0), "")) == null,
            "one-sided idle pulse is not a paired blink");
        Check(Read(idleSource: idle.Replace(Curve("Eye_Close_R", 0, 100, 0), Curve("Eye_Close_R", 0, 80, 0))) == null,
            "partial right eyelid is rejected");
        Check(Read(idleSource: idle.Replace(Curve("Eye_Close_R", 0, 100, 0),
            Curve("Eye_Close_R", 0, 100, 0).Replace("path: Body", "path: Other"))) == null,
            "eyelids on mismatched renderer paths are rejected");
        Check(Read(idleSource: idle.Replace(Curve("Eye_Close_R", 0, 100, 0), Curve("Eye_Close_R", 0, 0, 100, 0))) == null,
            "out-of-sync right eyelid is rejected");
        Check(Read(closedSource: closed.Replace("Eye_Close_L", "EyeCloseLeft").Replace("Eye_Close_R", "EyeCloseRight"),
            idleSource: idle.Replace("Eye_Close_L", "EyeCloseLeft").Replace("Eye_Close_R", "EyeCloseRight"))?.Bindings.Count == 2,
            "paired eye names with full side words are accepted");
        Check(Read(closedSource: closed.Replace(Curve("Eye_Close_R", 100), Curve("Eye_Close_R", 80))) == null,
            "partial authored closed pose is rejected");
        Check(Read(idleSource: idle.Replace("m_LoopTime: 0", "m_LoopTime: 1")) == null,
            "looping idle motion is rejected");
        string WithPlaybackRange(string source, string start, string stop) =>
            source.Replace("m_LoopTime: 0", $"m_LoopTime: 0\n  m_StartTime: {start}\n  m_StopTime: {stop}");
        Check(Read(idleSource: WithPlaybackRange(idle, "0", "0.05")) == null,
            "a pulse after the clip stop time cannot establish a paired blink");
        Check(Read(idleSource: WithPlaybackRange(idle, "0.15", "0.2")) == null,
            "a pulse before the clip start time cannot establish a paired blink");
        Check(Read(idleSource: WithPlaybackRange(idle, "0", "0.15")) == null,
            "a clip that ends before reopening the eyelids cannot establish a paired blink");
        string paddedIdle = idle.Replace(Curve("Eye_Close_L", 0, 100, 0), Curve("Eye_Close_L", 0, 0, 100, 0, 0))
            .Replace(Curve("Eye_Close_R", 0, 100, 0), Curve("Eye_Close_R", 0, 0, 100, 0, 0));
        Check(Read(idleSource: WithPlaybackRange(paddedIdle, "0.1", "0.3"))?.Bindings.Count == 2,
            "a complete paired pulse inside a trimmed clip still establishes a blink");
        string WithBlend(string duration, bool fixedDuration = true) => graph.Replace("  m_HasExitTime: 0",
            $"  m_HasExitTime: 0\n  m_TransitionDuration: {duration}\n  m_HasFixedDuration: {(fixedDuration ? 1 : 0)}");
        Check(Read(WithBlend("0.05"), idleSource: paddedIdle)?.Bindings.Count == 2,
            "a paired pulse after the eyelids fully open following the blend is accepted");
        Check(Read(WithBlend("0.15"), idleSource: paddedIdle) == null,
            "a paired closure without a preceding fully weighted open key is rejected");
        const string twoSecondRange = "m_AnimationClipSettings:\n  m_StartTime: 0\n  m_StopTime: 2\n";
        Check(Read(WithBlend("0.075", fixedDuration: false), twoSecondRange + closed, paddedIdle) == null,
            "a normalized startup blend uses the closed source clip duration");
        Check(Read(source: graph.Replace("  m_HasExitTime: 0", "  m_HasExitTime: 1")) == null,
            "timed startup edge is rejected");
        Check(Read(source: graph.Replace("  m_HasExitTime: 0", "  m_HasExitTime: 0\n  m_Mute: 1")) == null,
            "muted startup edge is rejected");
        Check(Read(gesture: 1) == null, "unmatched startup condition is rejected");
        Check(Read(source: graph.Replace("  m_Name: Idle\n  m_Speed: 1", "  m_Name: Idle\n  m_Speed: 2")) == null,
            "rescaled idle motion is rejected");
        foreach (string clock in new[] { "m_CycleOffset: 0.75", "m_CycleOffsetParameterActive: 1", "m_TimeParameterActive: 1" })
            Check(Read(source: graph.Replace("  m_Name: Idle", $"  m_Name: Idle\n  {clock}")) == null,
                $"idle playback with {clock} does not establish a complete paired pulse");
        Check(Read(idleSource: idle.Replace("m_LoopTime: 0", "m_LoopTime: 0\n  m_CycleOffset: 0.75")) == null,
            "clip cycle offset can skip the paired pulse");
        Check(Read(layerSource: "m_Mask: {fileID: 31900000, guid: 903ce375d5f609d44b9f00b425d6eda9}") != null,
            "verified omitted SDK hand mask permits eyelid curves");
        Check(Read(layerSource: "m_Mask: {fileID: 31900000, guid: cccccccccccccccccccccccccccccccc}") == null,
            "unknown omitted mask is rejected");
        const string maskGuid = "8d6b109f54e04dc58d735b9916c9a7e2";
        string maskPath = asset("Assets/PairedFree.mask", maskGuid,
            "--- !u!319 &31900000\nAvatarMask:\n  m_Elements: []\n");
        Check(Read(layerSource: $"m_Mask: {{fileID: 31900000, guid: {maskGuid}}}") != null,
            "concrete mask without transform restrictions permits eyelids");
        File.WriteAllText(maskPath, "--- !u!319 &31900000\nAvatarMask:\n  m_Elements:\n  - m_Path: Body\n    m_Weight: 0\n");
        Check(Read(layerSource: $"m_Mask: {{fileID: 31900000, guid: {maskGuid}}}") == null,
            "concrete restrictive mask is rejected");

        const string controllerGuid = "4cc811afdc744fe5b80a4817273cc522";
        const string closedGuid = "7e534a26b0834e1bad1b8d68c41f1b0f";
        const string idleGuid = "584632a489e143b89bc7caf5a8415a5b";
        asset("Assets/PairedClosed.anim", closedGuid, "--- !u!74 &7400000\nAnimationClip:\n  " +
            closed.Replace("\n", "\n  "));
        void WriteIdle(string source) => asset("Assets/PairedIdle.anim", idleGuid, "--- !u!74 &7400000\nAnimationClip:\n  " +
            source.Replace("\n", "\n  "));
        WriteIdle(idle);
        VrchatAvatar ParseWithFollowingMotion(string followingGuid, string pairedGraph = graph)
        {
            string source = """
--- !u!91 &91
AnimatorController:
  m_AnimatorParameters:
  - m_Name: GestureRight
    m_Type: 3
    m_DefaultInt: 0
  m_AnimatorLayers:
  - m_Name: Face
    m_StateMachine: {fileID: 10}
    m_DefaultWeight: 1
  - m_Name: Action
    m_StateMachine: {fileID: 20}
    m_DefaultWeight: 1
""" + "\n" + pairedGraph.Replace("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", closedGuid)
                .Replace("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", idleGuid) + "\n" + $$"""
--- !u!1107 &20
AnimatorStateMachine:
  m_DefaultState: {fileID: 21}
--- !u!1102 &21
AnimatorState:
  m_Motion: {fileID: 7400000, guid: {{followingGuid}}}
""";
            asset("Assets/Paired.controller", controllerGuid, source);
            using var package = UnityPackage.Open(selected);
            var avatar = new VrchatAvatar();
            VrchatAnimatorFaceParser.Apply(package, UnityYaml.ParseFlatDocument(
                $"baseAnimationLayers:\n- type: 5\n  animatorController: {{guid: {controllerGuid}}}\n"), avatar);
            return avatar;
        }
        var withProxy = ParseWithFollowingMotion("91e5518865a04934b82b8aba11398609");
        Check(withProxy.Blink?.BlendShapeName == "Eye_Close_L" &&
            withProxy.AdditionalBlinks.SingleOrDefault()?.BlendShapeName == "Eye_Close_R",
            "known omitted SDK proxy does not suppress paired eyelids");
        WriteIdle(paddedIdle);
        Check(ParseWithFollowingMotion("91e5518865a04934b82b8aba11398609", WithBlend("0.05"))
            .AdditionalBlinks.Count == 1 &&
            ParseWithFollowingMotion("91e5518865a04934b82b8aba11398609", WithBlend("0.15")).Blink == null,
            "Animator face import requires the paired pulse to start with a fully open pose after the startup blend");
        WriteIdle(idle);
        string offsetIdle = graph.Replace("  m_HasExitTime: 0", "  m_HasExitTime: 0\n  m_TransitionOffset: 0.75");
        Check(ParseWithFollowingMotion("91e5518865a04934b82b8aba11398609", offsetIdle).Blink == null,
            "Animator face import rejects paired eyelids when the idle transition starts after the closure key");
        WriteIdle(WithPlaybackRange(idle, "0", "0.05"));
        Check(ParseWithFollowingMotion("91e5518865a04934b82b8aba11398609").Blink == null,
            "Animator face import rejects paired eyelids when the played clip excludes the pulse");
        WriteIdle(idle);
        Check(ParseWithFollowingMotion("cccccccccccccccccccccccccccccccc").Blink == null,
            "unknown omitted later motion still blocks paired eyelids");
        asset("Assets/PackagedProxy.anim", "91e5518865a04934b82b8aba11398609",
            "--- !u!74 &7400000\nAnimationClip:\n  m_FloatCurves:\n" + Curve("Eye_Close_L", 100));
        Check(ParseWithFollowingMotion("91e5518865a04934b82b8aba11398609").Blink == null,
            "packaged proxy with an eyelid curve is still a competing motion");
        Console.WriteLine("PASS: paired Animator eyelids and rejections");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
