using ResoPon.Contracts;
using VrmToResonitePackage;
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
  - {fileID: 204}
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
  - m_ConditionMode: 1
    m_ConditionEvent: Face_Changing
  m_DstState: {fileID: 103}
--- !u!1101 &203
AnimatorStateTransition:
  m_Conditions:
  - m_ConditionMode: 2
    m_ConditionEvent: Face_Changing
  m_DstState: {fileID: 101}
--- !u!1101 &204
AnimatorStateTransition:
  m_Conditions:
  - m_ConditionMode: 1
    m_ConditionEvent: Face_Changing
  - m_ConditionMode: 2
    m_ConditionEvent: Face_Sleep
  m_DstState: {fileID: 102}
""";

        VrchatAvatar Parse(string source, bool descriptor = false, float? initialWeight = 0,
            bool modelRenderer = false)
        {
            asset("Assets/ConnectedBlink.controller", controllerGuid, source);
            using var package = UnityPackage.Open(selected);
            var avatar = new VrchatAvatar();
            if (modelRenderer)
            {
                const string modelGuid = "a8b10000000000000000000000000004";
                var model = new VrchatModelRendererReference(modelGuid, "RootNode/Body");
                avatar.ModelBlendShapeNamesByPath[model] = new[] { "vrc.blink" };
                if (initialWeight is float modelWeight)
                    avatar.FbxBlendShapeDefaultWeights[model] = new[] { modelWeight };
                avatar.RendererMaterials.Add(new VrchatRendererMaterials
                {
                    FbxGuid = modelGuid, SourcePath = model.Path, RendererGameObjectName = "Body"
                });
            }
            else if (initialWeight is float weight)
            {
                avatar.FbxBlendShapeNames["Body"] = new[] { "vrc.blink" };
                var renderer = new VrchatRendererMaterials
                {
                    RendererGameObjectName = "Body", HasAuthoredWeightArray = true
                };
                renderer.InitialBlendShapes.Add((0, weight));
                avatar.RendererMaterials.Add(renderer);
            }
            if (descriptor)
                avatar.Blink = new VrchatBlink { MeshGameObjectPath = "Body", MeshGameObjectName = "Body",
                    BlendShapeName = "explicit", BlendShapeIndex = 9 };
            VrchatAnimatorFaceParser.Apply(package, UnityYaml.ParseFlatDocument(
                $"baseAnimationLayers:\n- type: 5\n  animatorController: {{guid: {controllerGuid}}}\n"), avatar);
            return avatar;
        }

        string AddCondition(string source, int transition, string parameter, int mode)
        {
            string marker = $"--- !u!1101 &{transition}\nAnimatorStateTransition:\n";
            int start = source.IndexOf(marker, StringComparison.Ordinal);
            int destination = source.IndexOf("  m_DstState:", start, StringComparison.Ordinal);
            return source.Insert(destination,
                $"  - m_ConditionMode: {mode}\n    m_ConditionEvent: {parameter}\n");
        }

        string Shadow(string source, int transition, int shadow, int mode, int destination) =>
            source.Replace($"  - {{fileID: {transition}}}",
                $"  - {{fileID: {shadow}}}\n  - {{fileID: {transition}}}") +
            $"\n--- !u!1101 &{shadow}\nAnimatorStateTransition:\n  m_Conditions:\n" +
            $"  - m_ConditionMode: {mode}\n    m_ConditionEvent: Face_Changing\n" +
            $"  m_DstState: {{fileID: {destination}}}\n";

        var detected = Parse(controller);
        Check(detected.Blink?.BlendShapeName == "vrc.blink" && detected.Blink.MeshGameObjectPath == "Body" &&
            detected.BlinkInitialValues.Count == 1 && detected.BlinkInitialValues.Single().Value == 0,
            "connected closed and open FX states identify one eyelid without resetting unrelated shapes");
        Check(VrchatModelAdapter.ToAvatarModel(detected).Expressions.Single(e => e.Preset == "blink")
            .Binds.Single().Weight == 1, "connected FX eyelid reaches the avatar model");
        var closedAtStartup = Parse(controller, initialWeight: 100);
        Check(closedAtStartup.Blink == null && closedAtStartup.BlinkInitialValues.Count == 0 &&
            closedAtStartup.RendererMaterials.Single().InitialBlendShapes.Single().Weight == 100,
            "a motionless startup preserves the authored closed eyelid");
        Check(Parse(controller, initialWeight: null).Blink == null,
            "a motionless startup requires a known initial eyelid weight");
        VrchatAvatar EditorBlink(float weight, bool ambiguous = false)
        {
            string directory = Path.GetDirectoryName(selected)!;
            var face = new AvatarDescriptor { ViewPosition = new float[3], Visemes = [] };
            face.Fx.Add(new() { Guid = controllerGuid, FileId = 91 });
            void Add(string guid, string extension, string text)
            {
                File.WriteAllText(Path.Combine(directory, guid + extension), text);
                face.Animations.Add(new() { Guid = guid, Path = "Assets/" + guid + extension });
            }
            Add(controllerGuid, ".controller", controller);
            Add(openGuid, ".anim", open);
            Add(closedGuid, ".anim", closed);
            var input = new AvatarInput { Descriptor = face, Physics = new() };
            input.Nodes.Add(new() { Name = "Avatar", Parent = -1 });
            var channels = new Dictionary<int, string[]>();
            for (int i = 1; i <= (ambiguous ? 2 : 1); i++)
            {
                input.Nodes.Add(new() { Name = "Body", Parent = 0 });
                input.Renderers.Add(new() { Node = i, Skinned = true, Weights = [weight] });
                channels[i] = ["vrc.blink"];
            }
            return EditorAvatar.Parse(input, directory, channels);
        }
        Check(EditorBlink(0).Blink?.BlendShapeName == "vrc.blink" && EditorBlink(100).Blink == null &&
            EditorBlink(0, ambiguous: true).Blink == null,
            "Editor FX startup uses the open weight of a uniquely identified renderer");
        Check(Parse(controller, initialWeight: null, modelRenderer: true).Blink?.BlendShapeName == "vrc.blink",
            "a parsed FBX shape with no nonzero source defaults starts open");
        Check(Parse(controller, initialWeight: 45, modelRenderer: true).Blink == null,
            "a nonzero FBX default cannot establish an open eyelid baseline");
        const string baselineGuid = "a8b10000000000000000000000000006";
        string baselineLayer = controller.Replace("  - m_StateMachine: {fileID: 100}\n",
            "  - m_StateMachine: {fileID: 90}\n    m_DefaultWeight: 0\n  - m_StateMachine: {fileID: 100}\n") + $$"""

--- !u!1107 &90
AnimatorStateMachine:
  m_DefaultState: {fileID: 92}
  m_ChildStates:
  - m_State: {fileID: 92}
--- !u!1102 &92
AnimatorState:
  m_Motion: {fileID: 7400000, guid: {{baselineGuid}}}
""";
        string laterLayer = baselineLayer.Replace("  - m_StateMachine: {fileID: 90}\n    m_DefaultWeight: 0\n  - m_StateMachine: {fileID: 100}",
            "  - m_StateMachine: {fileID: 100}\n  - m_StateMachine: {fileID: 90}");
        string VisibilityKey(int time, int value, string incoming = "Infinity", string outgoing = "Infinity") =>
            $"      - time: {time}\n        value: {value}\n        inSlope: {incoming}\n        outSlope: {outgoing}\n";
        string VisibilityClip(string path, string property, int classId, string keys) => Clip(
            "  - curve:\n      m_Curve:\n" + keys +
            $"    attribute: {property}\n    path: \"{path}\"\n    classID: {classId}\n");
        foreach (var (path, property, classId, value, visible) in new[] {
            ("Body", "m_Enabled", 137, 0, false), ("", "m_IsActive", 1, 0, false),
            ("Body", "m_Enabled", 137, 1, true), ("Accessory", "m_IsActive", 1, 0, true) })
        {
            asset("Assets/ConnectedBaseline.anim", baselineGuid, VisibilityClip(path, property, classId, VisibilityKey(0, value)));
            Check((Parse(laterLayer).Blink != null) == visible, $"later {path}/{property}={value} controls visible blink");
            Check((Parse(baselineLayer).Blink != null) == visible, $"earlier {path}/{property}={value} controls visible blink");
        }
        foreach (var (outgoing, incoming, endValue, visible) in new[] {
            ("Infinity", "-8", 1, true), ("-8", "Infinity", 1, true), ("0", "0", 1, true),
            ("-8", "0", 1, false), ("Infinity", "Infinity", 0, false) })
        {
            string clip = VisibilityClip("Body", "m_Enabled", 137,
                VisibilityKey(0, 1, "-8", outgoing) + VisibilityKey(1, endValue, incoming, "8"));
            asset("Assets/ConnectedBaseline.anim", baselineGuid, clip);
            Check((Parse(laterLayer).Blink != null) == visible,
                $"renderer visibility across 1 to {endValue} with tangents {outgoing}, {incoming}");
        }
        const string showGuid = "a8b10000000000000000000000000007";
        string showLayer = baselineLayer.Replace("--- !u!1107 &100",
            "  - m_StateMachine: {fileID: 95}\n    m_DefaultWeight: 1\n--- !u!1107 &100") +
            "\n--- !u!1107 &95\nAnimatorStateMachine:\n  m_DefaultState: {fileID: 96}\n" +
            "  m_ChildStates:\n  - m_State: {fileID: 96}\n--- !u!1102 &96\nAnimatorState:\n" +
            $"  m_Motion: {{fileID: 7400000, guid: {showGuid}}}\n";
        asset("Assets/ConnectedShow.anim", showGuid, VisibilityClip("Body", "m_Enabled", 137, VisibilityKey(0, 1)));
        asset("Assets/ConnectedBaseline.anim", baselineGuid, VisibilityClip("Body", "m_Enabled", 137, VisibilityKey(0, 0)));
        Check(Parse(showLayer).Blink?.BlendShapeName == "vrc.blink",
            "a higher layer can restore the renderer hidden by a lower one");
        asset("Assets/ConnectedBaseline.anim", baselineGuid, VisibilityClip("", "m_IsActive", 1, VisibilityKey(0, 0)));
        Check(Parse(showLayer).Blink == null, "showing the renderer cannot reactivate its hidden parent");
        asset("Assets/ConnectedBaseline.anim", baselineGuid, Clip(Curve("vrc.blink", 100)));
        var closedByLayer = Parse(baselineLayer);
        Check(closedByLayer.Blink == null && closedByLayer.BlinkInitialValues.Single().Value == 1 &&
            closedByLayer.BaseExpressionInitialValues.Single().Value == 1,
            "a motionless startup preserves the closed weight from an earlier FX layer without native blink");
        Check(Parse(baselineLayer.Replace("  - {fileID: 201}", "")).BlinkInitialValues.Count == 0,
            "a disconnected pose cannot add an initial eyelid override");
        asset("Assets/ConnectedBaseline.anim", baselineGuid, Clip(Curve("vrc.blink", 0)));
        Check(Parse(baselineLayer, initialWeight: 100).Blink?.BlendShapeName == "vrc.blink",
            "an earlier FX layer can establish an open eyelid even when the prefab starts closed");
        asset("Assets/ConnectedBaseline.anim", baselineGuid, Clip(Curve("vrc.blink", 100, "Other/Body")));
        Check(Parse(baselineLayer).Blink?.BlendShapeName == "vrc.blink",
            "an earlier curve on a different renderer leaves the eyelid at its serialized weight");
        string explicitOpen = controller.Replace("  m_Motion: {fileID: 0}",
            $"  m_Motion: {{fileID: 7400000, guid: {openGuid}}}");
        Check(Parse(explicitOpen, initialWeight: 100).Blink?.BlendShapeName == "vrc.blink",
            "the startup clip can explicitly open a serialized closed eyelid");
        asset("Assets/ConnectedBaseline.anim", baselineGuid, Clip(Curve("vrc.blink", 100)));
        Check(Parse(baselineLayer.Replace("  m_Motion: {fileID: 0}",
            $"  m_Motion: {{fileID: 7400000, guid: {openGuid}}}")).Blink?.BlendShapeName == "vrc.blink",
            "the startup clip can explicitly open an eyelid closed by an earlier FX layer");
        Check(Parse(controller, descriptor: true).Blink?.BlendShapeName == "explicit",
            "descriptor eyelid remains authoritative");
        Check(Parse(controller.Replace("  - {fileID: 201}", "")).Blink == null,
            "an unconnected named blink pose is not imported");
        Check(Parse(controller.Replace("  - {fileID: 202}", "")).Blink == null,
            "a closed state without its open transition is not imported");
        Check(Parse(controller.Replace("  - {fileID: 203}", "")).Blink == null,
            "an open state without a gated return to idle is not imported");
        Check(Parse(controller.Replace("  - {fileID: 204}", "")).Blink == null,
            "an open state without a repeated close route is not a blink cycle");
        Check(Parse(controller.Replace("  m_DstState: {fileID: 102}\n--- !u!1101 &202",
            "  m_Mute: 1\n  m_DstState: {fileID: 102}\n--- !u!1101 &202")).Blink == null,
            "a muted entry transition cannot supply a blink");
        asset("Assets/ConnectedOpen.anim", openGuid, Clip(Curve("vrc.blink", 0, "Other/Body")));
        Check(Parse(controller).Blink == null, "the open pose must reset the same renderer");
        asset("Assets/ConnectedOpen.anim", openGuid, open);
        asset("Assets/ConnectedClosed.anim", closedGuid,
            Clip(Curve("E_Blink", 0) + Curve("Smile", 100) + Curve("vrc.blink", 100)));
        Check(Parse(controller).Blink == null, "a mixed facial expression is not an eyelid-only blink");
        asset("Assets/ConnectedClosed.anim", closedGuid, closed);
        Check(Parse(controller.Replace("  m_Name: Empty\n  m_Motion: {fileID: 0}",
            $"  m_Name: Empty\n  m_Motion: {{fileID: 7400000, guid: {closedGuid}}}")).Blink == null,
            "a startup pose that already closes the eyelid cannot supply an open blink baseline");
        foreach (int edge in new[] { 201, 202, 203, 204 })
            Check(Parse(AddCondition(controller, edge, "Face_Changing", edge == 203 ? 1 : 2)).Blink == null,
                $"contradictory bool conditions on edge {edge} cannot form a blink cycle");
        Check(Parse(controller.Replace("m_DefaultBool: 0\n  m_AnimatorLayers:",
            "m_DefaultBool: 1\n  m_AnimatorLayers:")).Blink == null,
            "a non-gate parameter must retain its effective default");
        string mixedGates = controller.Replace(
            "m_ConditionEvent: Face_Changing\n  m_DstState: {fileID: 103}",
            "m_ConditionEvent: Face_Sleep\n  m_DstState: {fileID: 103}")
            .Replace("m_ConditionEvent: Face_Changing\n  m_DstState: {fileID: 101}",
                "m_ConditionEvent: Face_Sleep\n  m_DstState: {fileID: 101}");
        Check(Parse(mixedGates).Blink == null,
            "different bool parameters cannot supply separate edges of one blink cycle");
        foreach (var (edge, shadow, mode, destination) in new[]
        {
            (201, 205, 1, 101), (202, 206, 1, 101),
            (203, 207, 2, 103), (204, 208, 1, 101)
        })
            Check(Parse(Shadow(controller, edge, shadow, mode, destination)).Blink == null,
                $"a higher-priority active transition shadows blink edge {edge}");
        string anyStateShadow = controller.Replace("  m_DefaultState: {fileID: 101}\n",
            "  m_DefaultState: {fileID: 101}\n  m_AnyStateTransitions:\n  - {fileID: 209}\n") +
            "\n--- !u!1101 &209\nAnimatorStateTransition:\n  m_Conditions:\n" +
            "  - m_ConditionMode: 1\n    m_ConditionEvent: Face_Changing\n" +
            "  m_CanTransitionToSelf: 1\n  m_DstState: {fileID: 101}\n";
        Check(Parse(anyStateShadow).Blink == null,
            "an active Any State transition shadows the state-local blink edges");
        string timedOpen = controller.Replace("  m_DstState: {fileID: 103}",
            "  m_DstState: {fileID: 103}\n  m_HasExitTime: 1\n  m_ExitTime: 0.75");
        Check(Parse(timedOpen).Blink == null,
            "a connected blink requires an immediate route to the open pose");
        string immediateBypass = timedOpen.Replace("  - {fileID: 202}", "  - {fileID: 202}\n  - {fileID: 210}") +
            "\n--- !u!1101 &210\nAnimatorStateTransition:\n  m_Conditions:\n" +
            "  - m_ConditionMode: 1\n    m_ConditionEvent: Face_Changing\n" +
            "  m_DstState: {fileID: 101}\n  m_HasExitTime: 0\n";
        Check(Parse(immediateBypass).Blink == null,
            "a later-listed immediate return bypasses the earlier exit-time route to the open pose");

        const string startupGuid = "a8b10000000000000000000000000005";
        string startupWithVisibility = controller.Replace("  m_Motion: {fileID: 0}",
            $"  m_Motion: {{fileID: 7400000, guid: {startupGuid}}}").Replace("  m_Name: Blinking\n",
            "  m_Name: Blinking\n  m_WriteDefaultValues: 0\n").Replace("  m_Name: Blink End\n",
            "  m_Name: Blink End\n  m_WriteDefaultValues: 0\n");
        foreach (var (path, attribute, type) in new[] { ("Body", "m_Enabled", 137), ("", "m_IsActive", 1) })
        {
            asset("Assets/ConnectedStartup.anim", startupGuid, Clip(Curve("vrc.blink", 0) + Curve("unused", 0, path)
                .Replace("blendShape.unused", attribute).Replace("classID: 137", $"classID: {type}")));
            Check(Parse(startupWithVisibility).Blink == null,
                $"a startup clip with {attribute} on the eyelid's renderer or ancestor is rejected");
        }
        Console.WriteLine("PASS: connected FX blink states and rejection cases");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
