using VrmToResonitePackage.Unity;
using VrmToResonitePackage.Vrchat;

internal static class TimedBlinkChecks
{
    public static void Run(Func<string, string, string, string> asset, string selected)
    {
        const string controllerGuid = "abcf2400000000000000000000000001";
        const string neutralGuid = "abcf2400000000000000000000000002";
        const string blinkGuid = "abcf2400000000000000000000000003";

        string Curve(string shape, params int[] values) =>
            "  - curve:\n      m_Curve:\n" + string.Concat(values.Select((value, index) =>
                $"      - time: {index}\n        value: {value}\n")) +
            $"    attribute: blendShape.{shape}\n    path: Body\n    classID: 137\n";
        string Clip(string curves, float duration = 3) => "--- !u!74 &7400000\nAnimationClip:\n" +
            $"  m_AnimationClipSettings:\n    m_StartTime: 0\n    m_StopTime: {duration}\n" +
            "  m_FloatCurves:\n" + curves;
        string Transition(int id, int destination, string conditions = "", bool timed = true, bool muted = false,
            float exitTime = 1, float duration = 0, bool fixedDuration = true) =>
            $"--- !u!1101 &{id}\nAnimatorStateTransition:\n" +
            (conditions.Length == 0 ? "  m_Conditions: []\n" : "  m_Conditions:\n" + conditions) +
            $"  m_DstState: {{fileID: {destination}}}\n  m_HasExitTime: {(timed ? 1 : 0)}\n" +
            FormattableString.Invariant($"  m_ExitTime: {exitTime}\n  m_TransitionDuration: {duration}\n") +
            $"  m_HasFixedDuration: {(fixedDuration ? 1 : 0)}\n" +
            (muted ? "  m_Mute: 1\n" : "");
        string Condition(int mode, string name, int threshold = 0) =>
            $"  - m_ConditionMode: {mode}\n    m_ConditionEvent: {name}\n    m_EventTreshold: {threshold}\n";
        string Controller(string parameters, string states, string transitions, string layer = "") =>
            "--- !u!91 &91\nAnimatorController:\n  m_AnimatorParameters:\n" + parameters +
            "  m_AnimatorLayers:\n  - m_StateMachine: {fileID: 100}\n    m_DefaultWeight: 1\n" + layer +
            "--- !u!1107 &100\nAnimatorStateMachine:\n  m_DefaultState: {fileID: 101}\n" +
            "  m_ChildStates:\n  - m_State: {fileID: 101}\n  - m_State: {fileID: 102}\n" + states + transitions;
        string State(int id, string name, string guid, string transitions, bool writeDefaults = false, int speed = 1) =>
            $"--- !u!1102 &{id}\nAnimatorState:\n  m_Name: {name}\n" +
            $"  m_Motion: {{fileID: 7400000, guid: {guid}}}\n" +
            $"  m_Speed: {speed}\n  m_SpeedParameterActive: 0\n  m_TimeParameterActive: 0\n" +
            $"  m_WriteDefaultValues: {(writeDefaults ? 1 : 0)}\n  m_Transitions:\n{transitions}";
        string IntParameter(string name, int value) =>
            $"  - m_Name: {name}\n    m_Type: 3\n    m_DefaultInt: {value}\n";

        VrchatAvatar Parse(string source, float? initialWeight = 0, bool sourceZero = false)
        {
            asset("Assets/TimedBlink.controller", controllerGuid, source);
            using var package = UnityPackage.Open(selected);
            var avatar = new VrchatAvatar();
            avatar.FbxBlendShapeNames["Body"] = new[] { "vrc.blink" };
            if (sourceZero)
            {
                const string fbxGuid = "abcf2400000000000000000000000004";
                avatar.ModelBlendShapeNamesByPath[new(fbxGuid, "RootNode/Body")] = new[] { "vrc.blink" };
                avatar.RendererMaterials.Add(new VrchatRendererMaterials
                { FbxGuid = fbxGuid, SourcePath = "RootNode/Body", RendererGameObjectName = "Body" });
            }
            else if (initialWeight is float weight)
            {
                var renderer = new VrchatRendererMaterials { RendererGameObjectName = "Body", HasAuthoredWeightArray = true };
                renderer.InitialBlendShapes.Add((0, weight));
                avatar.RendererMaterials.Add(renderer);
            }
            VrchatAnimatorFaceParser.Apply(package, UnityYaml.ParseFlatDocument(
                $"baseAnimationLayers:\n- type: 5\n  animatorController: {{guid: {controllerGuid}}}\n"), avatar);
            return avatar;
        }

        asset("Assets/TimedNeutral.anim", neutralGuid, Clip("[]\n"));
        asset("Assets/TimedClosed.anim", blinkGuid, Clip(Curve("vrc.blink", 100) + Curve("Smile", 75)));
        string fyuettStates = State(101, "Off", neutralGuid, "  - {fileID: 201}\n", true) +
            State(102, "Hold", neutralGuid, "  - {fileID: 202}\n", true) +
            State(103, "Closed", blinkGuid, "  - {fileID: 203}\n");
        string closeEntry = Transition(202, 103, duration: 0.05f);
        string immediateCloseExit = Transition(203, 102, exitTime: 0, duration: 0.05f);
        string fyuettTransitions = Transition(201, 102, Condition(6, "GestureLeft") + Condition(6, "GestureRight") +
            Condition(2, "AFK")) + closeEntry + immediateCloseExit;
        string fyuett = Controller(IntParameter("GestureLeft", 0) + IntParameter("GestureRight", 0) +
            "  - m_Name: AFK\n    m_Type: 4\n    m_DefaultBool: 0\n", fyuettStates, fyuettTransitions)
            .Replace("  - m_State: {fileID: 102}\n", "  - m_State: {fileID: 102}\n  - m_State: {fileID: 103}\n");
        var closedPose = Parse(fyuett);
        Check(closedPose.Blink?.BlendShapeName == "vrc.blink" && closedPose.BlinkInitialValues.Count == 1 &&
            closedPose.BlinkInitialValues.Single().Value == 0, "timed neutral to authored closed pose imports only the eyelid");
        Check(Parse(fyuett.Replace("m_DefaultInt: 0", "m_DefaultInt: 1")).Blink == null,
            "gesture conditions must match the controller's actual parameter defaults");
        Check(Parse(fyuett, null).Blink == null, "empty WD clip needs a known initial eyelid weight");
        Check(Parse(fyuett, 45).Blink == null, "empty WD clip cannot assume a nonzero eyelid opens");
        Check(Parse(fyuett, null, sourceZero: true).Blink?.BlendShapeName == "vrc.blink",
            "a parsed FBX shape with no nonzero source defaults starts open");
        Check(Parse(fyuett.Replace(immediateCloseExit, Transition(203, 102, exitTime: 0))).Blink == null,
            "an instant departure from the closed pose does not establish a blink");
        string heldClosed = fyuett.Replace(immediateCloseExit, Transition(203, 102, exitTime: 0.25f));
        Check(Parse(heldClosed).Blink?.BlendShapeName == "vrc.blink",
            "a single closed key holds its pose after the incoming blend completes and before exit");
        Check(Parse(heldClosed.Replace(closeEntry, Transition(202, 103, duration: 0.75f))).Blink == null,
            "a held closure cannot reach full weight before exit if the blend lasts until exit");

        string steppedNeutral = Curve("B_まばたき", 0).Replace("value: 0\n",
            "value: 0\n        inSlope: Infinity\n        outSlope: Infinity\n");
        asset("Assets/TimedNeutral.anim", neutralGuid, Clip(steppedNeutral + Curve("Smile", 10)));
        asset("Assets/TimedClosed.anim", blinkGuid, Clip(Curve("B_まばたき", 0, 100, 0) + Curve("Smile", 10, 80, 10)));
        const string neutralExits = "  - {fileID: 201}\n  - {fileID: 203}\n";
        const string pulseExit = "  - {fileID: 202}\n";
        string neutralState = State(101, "Neutral", neutralGuid, neutralExits);
        string pulseState = State(102, "Pulse", blinkGuid, pulseExit);
        string nagiyaStates = neutralState + pulseState;
        string nagiyaTransitions = Transition(201, 102, Condition(6, "BlinkRandom")) + Transition(202, 101) +
            Transition(203, 102);
        string nagiya = Controller(IntParameter("BlinkRandom", 0), nagiyaStates, nagiyaTransitions);
        var pulse = Parse(nagiya);
        Check(pulse.Blink?.BlendShapeName == "B_まばたき" && pulse.BlinkInitialValues.Count == 1 &&
            pulse.BlinkInitialValues.Single().Value == 0 && pulse.AdditionalBlinks.Count == 0,
            "timed pulse returns to neutral and does not copy the accompanying smile curve");

        string WithIncomingBlend(float duration, bool fixedDuration = true) => nagiya.Replace(
            Transition(201, 102, Condition(6, "BlinkRandom")),
            Transition(201, 102, Condition(6, "BlinkRandom"), duration: duration, fixedDuration: fixedDuration));
        Check(Parse(WithIncomingBlend(0.5f)).Blink?.BlendShapeName == "B_まばたき",
            "a timed pulse reaching full closure after its incoming blend is accepted");
        Check(Parse(WithIncomingBlend(1.1f)).Blink == null,
            "a timed pulse with its only closure key during its incoming blend is rejected");
        string normalizedBlend = WithIncomingBlend(0.5f, fixedDuration: false);
        Check(Parse(normalizedBlend).Blink == null,
            "a normalized incoming blend uses the source clip duration");
        Check(Parse(normalizedBlend.Replace(neutralState, State(101, "Neutral", neutralGuid, neutralExits, speed: 2)))
            .Blink?.BlendShapeName == "B_まばたき", "a faster source shortens its normalized incoming blend");
        Check(Parse(WithIncomingBlend(0.75f).Replace(pulseState, State(102, "Pulse", blinkGuid, pulseExit, speed: 2)))
            .Blink == null,
            "a faster destination can reach its closure key during a fixed incoming blend");

        string CompetingExit(string transition, bool first = false) => nagiya
            .Replace("  - {fileID: 201}\n  - {fileID: 203}\n", first
                ? "  - {fileID: 204}\n  - {fileID: 201}\n  - {fileID: 203}\n"
                : "  - {fileID: 201}\n  - {fileID: 203}\n  - {fileID: 204}\n")
            .Replace("  - m_State: {fileID: 102}\n", "  - m_State: {fileID: 102}\n  - m_State: {fileID: 103}\n") +
            State(103, "PermanentIdle", neutralGuid, "    []\n") + transition;
        Check(Parse(CompetingExit(Transition(204, 103, exitTime: 0.1f))).Blink == null,
            "a later-listed transition with an earlier exit time preempts the blink cycle");
        Check(Parse(CompetingExit(Transition(204, 103, exitTime: 1.25f), first: true)).Blink?.BlendShapeName == "B_まばたき",
            "a first-listed transition with a later exit time does not preempt the blink cycle");
        Check(Parse(CompetingExit(Transition(204, 103), first: true)).Blink == null &&
            Parse(CompetingExit(Transition(204, 103))).Blink?.BlendShapeName == "B_まばたき",
            "transitions with the same exit time follow the serialized order");
        Check(Parse(CompetingExit(Transition(204, 103, Condition(6, "BlinkRandom", 1), exitTime: 0.1f), first: true))
            .Blink?.BlendShapeName == "B_まばたき", "a transition whose condition is false cannot preempt the blink cycle");
        Check(Parse(CompetingExit(Transition(204, 103, muted: true, exitTime: 0.1f), first: true))
            .Blink?.BlendShapeName == "B_まばたき", "a muted transition cannot preempt the blink cycle");
        Check(Parse(CompetingExit(Transition(204, 103, exitTime: 1.25f) + "  m_Solo: 1\n")).Blink == null,
            "a solo transition suppresses the earlier blink exits");
        Check(Parse(CompetingExit(Transition(204, 103, timed: false))).Blink == null,
            "an enabled immediate transition preempts a timed blink cycle");

        string latePulse = Curve("B_まばたき", 0, 100, 0)
            .Replace("time: 1\n", "time: 0.9\n").Replace("time: 2\n", "time: 1\n");
        asset("Assets/TimedClosed.anim", blinkGuid, Clip(latePulse, 1));
        string earlyExit = nagiya.Replace("m_ExitTime: 1\n", "m_ExitTime: 0.1\n");
        Check(Parse(earlyExit).Blink == null,
            "a zero-duration transition before the sole closed key cannot form a blink");
        string afterClipEnd = nagiya.Replace(Transition(202, 101), Transition(202, 101, exitTime: 2));
        asset("Assets/TimedClosed.anim", blinkGuid, Clip(latePulse, 0.75f));
        Check(Parse(afterClipEnd).Blink == null,
            "an exit time past one cycle cannot make a key beyond the clip stop time playable");
        asset("Assets/TimedClosed.anim", blinkGuid, Clip(latePulse, 1));
        Check(Parse(afterClipEnd).Blink?.BlendShapeName == "B_まばたき",
            "a closed key within the clip can still play before an exit time past one cycle");
        string earlyPulse = latePulse.Replace("time: 0.9\n", "time: 0.05\n");
        asset("Assets/TimedClosed.anim", blinkGuid, Clip(earlyPulse, 1));
        Check(Parse(earlyExit).Blink?.BlendShapeName == "B_まばたき",
            "the closed key inside the played segment remains a timed blink");
        asset("Assets/TimedClosed.anim", blinkGuid, Clip(earlyPulse + Curve("B_まばたき", 0), 1));
        Check(Parse(earlyExit).Blink == null, "duplicate eyelid curves are ambiguous");
        asset("Assets/TimedClosed.anim", blinkGuid, Clip(earlyPulse, 1));
        Check(Parse(earlyExit.Replace("m_TransitionDuration: 0\n",
            "m_TransitionDuration: 0\n  m_TransitionOffset: 0.5\n")).Blink == null,
            "a transition motion offset changes which keys are played");
        Check(Parse(earlyExit.Replace("m_Speed: 1\n", "m_Speed: 1\n  m_CycleOffset: 0.5\n")).Blink == null,
            "a state cycle offset changes which keys are played");
        asset("Assets/TimedClosed.anim", blinkGuid, Clip(Curve("B_まばたき", 0, 100, 0) + Curve("Smile", 10, 80, 10)));

        Check(Parse(nagiya.Replace("  - {fileID: 203}\n", "")).Blink == null,
            "a parameter-only blink route is not a default timed cycle");
        Check(Parse(nagiya.Replace("  m_HasExitTime: 1\n", "  m_HasExitTime: 0\n")).Blink == null,
            "an immediate transition is not a timed blink cycle");
        Check(Parse(nagiya.Replace("  m_Speed: 1\n", "  m_Speed: 0\n")).Blink == null,
            "a stopped state cannot establish a timed blink cycle");
        Check(Parse(nagiya.Replace("  m_SpeedParameterActive: 0\n", "  m_SpeedParameterActive: 1\n")).Blink == null,
            "parameter-driven state speed cannot establish a default timed cycle");
        Check(Parse(nagiya.Replace("  m_TimeParameterActive: 0\n", "  m_TimeParameterActive: 1\n")).Blink == null,
            "manual state time cannot establish a default timed cycle");
        Check(Parse(nagiya.Replace("  m_DstState: {fileID: 101}\n  m_HasExitTime: 1\n",
            "  m_DstState: {fileID: 0}\n  m_HasExitTime: 1\n")).Blink == null,
            "a pulse without a neutral return is not a blink loop");
        Check(Parse(nagiya.Replace("  m_DstState: {fileID: 102}\n  m_HasExitTime: 1\n",
            "  m_DstState: {fileID: 102}\n  m_HasExitTime: 1\n  m_Mute: 1\n")).Blink == null,
            "a muted entry cannot establish a timed blink");
        Check(Parse(nagiya.Replace("    m_DefaultWeight: 1\n", "    m_DefaultWeight: 1\n    m_Mask: {fileID: 31900000}\n")).Blink == null,
            "a masked layer is not used for native blink inference");
        asset("Assets/TimedClosed.anim", blinkGuid, Clip(Curve("B_まばたき_L", 0, 100, 0)));
        Check(Parse(nagiya).Blink == null, "one-sided eyelid motion is not a binocular native blink");
        asset("Assets/TimedClosed.anim", blinkGuid, Clip(Curve("B_まばたき", 0, 100, 0) + Curve("Smile", 10, 80, 10)));
        asset("Assets/TimedNeutral.anim", neutralGuid, Clip(Curve("B_まばたき", 0).Replace("value: 0\n",
            "value: 0\n        outSlope: 1\n") + Curve("Smile", 10)));
        Check(Parse(nagiya).Blink == null, "a moving neutral eyelid cannot establish an open hold state");
        Console.WriteLine("PASS: timed FX blink cycles and rejections");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
