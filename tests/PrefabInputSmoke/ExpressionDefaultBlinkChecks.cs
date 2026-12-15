using VrmToResonitePackage.Unity;
using VrmToResonitePackage.Vrm;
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
        string Curve(string name, params int[] values) => CurveAt("Head/Face", name, values);
        string CurveAt(string path, string name, params int[] values) =>
            "  - curve:\n      m_Curve:\n" + string.Concat(values.Select((value, index) =>
                $"      - time: {index}\n        value: {value}\n")) +
                $"    attribute: blendShape.{name}\n    path: {path}\n    classID: 137\n";
        const string clipHeader = "--- !u!74 &7400000\nAnimationClip:\n";
        const string loopClip = clipHeader + "  m_AnimationClipSettings:\n    m_LoopTime: 1\n  m_FloatCurves:\n";
        string pulse = loopClip + Curve("まばたき", 0, 100, 0, 100, 0);
        string clip = pulse + Curve("eyeBlinkLeft", 0) + Curve("eyeBlinkRight", 0) +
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
        string[] faceChannels = null;
        string descriptorFace = "Head/Face";
        VrchatAvatar Parse(string graph, string motion, string settings, params YamlNode[] mergeAnimators)
        {
            asset("Assets/DefaultFace.controller", controllerGuid, graph);
            asset("Assets/DefaultFace.anim", clipGuid, motion);
            using var package = UnityPackage.Open(selected);
            var avatar = new VrchatAvatar { VisemeRendererPath = descriptorFace };
            if (faceChannels != null)
            {
                const string model = "74ba0100000000000000000000000091";
                foreach (string path in new[] { "Pet/Face", "Head/Face" })
                {
                    avatar.RendererMaterials.Add(new VrchatRendererMaterials
                        { FbxGuid = model, SourcePath = path, RendererGameObjectName = "Face" });
                    avatar.ModelBlendShapeNamesByPath[new(model, path)] = path == "Head/Face" ? faceChannels : ["DeletedBlink"];
                }
            }
            var source = UnityYaml.ParseFlatDocument(settings);
            VrchatAnimatorFaceParser.Apply(package, VrchatModularExpressionInputs.Create(source, mergeAnimators), avatar);
            return avatar;
        }

        asset("Assets/EmptyFace.anim", emptyGuid, empty);
        string overridePose = clipHeader + "  m_FloatCurves:\n" + Curve("まばたき", 0);
        asset("Assets/OverrideFace.anim", overrideGuid, overridePose);
        WriteParameters(2);
        var detected = Parse(controller, clip, descriptor);
        Check(detected.Blink is { MeshGameObjectPath: "Head/Face", BlendShapeName: "まばたき", Preset: "blink" } &&
            detected.AdditionalBlinks.Count == 0 && detected.BlinkInitialValues.Count == 1 &&
            detected.BlinkInitialValues.Single().Value == 0,
            "descriptor expression defaults select the authored blink in a mixed startup loop");
        Check(VrchatModelAdapter.ToAvatarModel(detected).Expressions.Single(e => e.Preset == "blink")
            .Binds.Single().Weight == 1, "the selected eyelid reaches the avatar adapter at full weight");
        string StartupPlayback(string properties, int speedMultiplier = 0) => controller
            .Replace("  m_AnimatorLayers:", $$"""
  - m_Name: BlinkTime
    m_Type: 1
    m_DefaultFloat: 0
  - m_Name: BlinkSpeed
    m_Type: 1
    m_DefaultFloat: {{speedMultiplier}}
  m_AnimatorLayers:
""")
            .Replace("--- !u!1102 &302\nAnimatorState:", "--- !u!1102 &302\nAnimatorState:\n" + properties);
        const string speedParameter = "  m_SpeedParameterActive: 1\n  m_SpeedParameter: BlinkSpeed";
        const string timeParameter = "  m_TimeParameterActive: 1\n  m_TimeParameter: BlinkTime";
        string exact = loopClip + Curve("blink", 0, 100);
        foreach (var (path, motion, shape) in new[] { ("direct pulse", pulse, "まばたき"), ("mixed expression", clip, "まばたき"),
            ("exact loop", exact, "blink") })
        {
            Check(Parse(StartupPlayback("  m_Speed: 1"), motion, descriptor).Blink?.BlendShapeName == shape,
                $"a playing SDK startup state supplies the {path} blink");
            foreach (var (mode, playback) in new[] { ("zero speed", "  m_Speed: 0"),
                ("Motion Time", timeParameter),
                ("a zero speed multiplier", speedParameter) })
            {
                var stopped = Parse(StartupPlayback(playback), motion, descriptor);
                Check(stopped.Blink == null && stopped.AdditionalBlinks.Count == 0 && stopped.BlinkInitialValues.Count == 0,
                    $"an SDK startup state with {mode} cannot supply the {path} blink");
            }
        }
        foreach (int speed in new[] { -1, 2 })
        {
            string playing = StartupPlayback($"  m_Speed: {speed}");
            Check(Parse(playing, pulse, descriptor).Blink?.BlendShapeName == "まばたき" &&
                Parse(playing, exact, descriptor).Blink?.BlendShapeName == "blink",
                $"a state speed of {speed} plays direct and exact blink loops");
        }
        foreach (int multiplier in new[] { -1, 1, 2 })
        {
            string playing = StartupPlayback(speedParameter, multiplier);
            Check(Parse(playing, pulse, descriptor).Blink?.BlendShapeName == "まばたき" &&
                Parse(playing, exact, descriptor).Blink?.BlendShapeName == "blink",
                $"a speed multiplier of {multiplier} plays direct and exact blink loops");
        }
        var playbackFailures = new List<string>();
        CheckPlayback("speed written to zero", "BlinkSpeed", "0", "0", plays: false, defaultSpeed: 1);
        CheckPlayback("speed written to one", "BlinkSpeed", "1", "1", plays: true);
        CheckPlayback("speed curves from zero to forward", "BlinkSpeed", "0", "1", plays: true);
        CheckPlayback("speed curves from zero to reverse", "BlinkSpeed", "0", "-1", plays: true);
        CheckPlayback("upper speed one overrides base zero", "BlinkSpeed", "1", "1", plays: true, baseValue: "0");
        CheckPlayback("upper speed zero overrides base one", "BlinkSpeed", "0", "0", plays: false, baseValue: "1");
        CheckPlayback("half-weight speed one", "BlinkSpeed", "1", "1", plays: true, writerWeight: "0.5");
        CheckPlayback("half-weight speed zero", "BlinkSpeed", "0", "0", plays: true, defaultSpeed: 1, writerWeight: "0.5");
        CheckPlayback("additive constant one over default zero", "BlinkSpeed", "1", "1", plays: false, additive: true);
        CheckPlayback("additive constant zero over default one", "BlinkSpeed", "0", "0", plays: true, defaultSpeed: 1, additive: true);
        CheckPlayback("full Motion Time ramp", "BlinkTime", "0", "1", plays: true);
        CheckPlayback("reversed Motion Time ramp", "BlinkTime", "1", "0", plays: true);
        CheckPlayback("Motion Time with zero target speed", "BlinkTime", "0", "1", plays: true, targetSpeed: 0);
        CheckPlayback("Motion Time reaches both pulse poses", "BlinkTime", "0", "0.6", plays: true, exactPlays: false);
        CheckPlayback("Motion Time reaches only the closed pose", "BlinkTime", "0.1", "0.4", plays: false);
        CheckPlayback("partial Motion Time ramp", "BlinkTime", "0", "0.1", plays: false);
        CheckPlayback("constant Motion Time", "BlinkTime", "0.25", "0.25", plays: false);
        CheckPlayback("stopped Motion Time writer", "BlinkTime", "0", "1", plays: false, writerSpeed: 0);
        CheckPlayback("zero-weight Motion Time writer", "BlinkTime", "0", "1", plays: false, writerWeight: "0");
        CheckPlayback("trimmed Motion Time writer", "BlinkTime", "0", "1", plays: false, writerStop: "0.1");
        Check(playbackFailures.Count == 0, string.Join("\n", playbackFailures));
        asset("Assets/OverrideFace.anim", overrideGuid, overridePose);

        void CheckPlayback(string name, string parameter, string from, string to, bool plays,
            int defaultSpeed = 0, string writerWeight = "1", int writerSpeed = 1, string writerStop = "1",
            string baseValue = null, bool additive = false, int targetSpeed = 1, bool? exactPlays = null)
        {
            string Writer(string start, string end, string stop) => $$"""
{{clipHeader}}  m_AnimationClipSettings:
    m_StartTime: 0
    m_StopTime: {{stop}}
    m_LoopTime: 1
  m_FloatCurves:
  - curve:
      m_Curve:
      - time: 0
        value: {{start}}
      - time: 1
        value: {{end}}
    attribute: {{parameter}}
    path:
    classID: 95
    flags: 16
""";
            asset("Assets/OverrideFace.anim", overrideGuid, Writer(from, to, writerStop));
            string playback = parameter == "BlinkTime" ? timeParameter : speedParameter;
            string graph = StartupPlayback(playback + $"\n  m_Speed: {targetSpeed}", defaultSpeed)
                .Replace("    m_DefaultWeight: 0", $"    m_DefaultWeight: {writerWeight}")
                .Replace("--- !u!1102 &501\nAnimatorState:", $"--- !u!1102 &501\nAnimatorState:\n  m_Speed: {writerSpeed}");
            if (additive)
                graph = graph.Replace("- m_StateMachine: {fileID: 500}", "- m_StateMachine: {fileID: 500}\n    m_BlendingMode: 1");
            if (baseValue != null)
            {
                const string baseWriterGuid = "74ba0100000000000000000000000007";
                asset("Assets/BasePlayback.anim", baseWriterGuid, Writer(baseValue, baseValue, "1"));
                graph = graph.Replace("--- !u!1102 &101\nAnimatorState:\n  m_Motion: {fileID: 0}",
                    $"--- !u!1102 &101\nAnimatorState:\n  m_Motion: {{fileID: 7400000, guid: {baseWriterGuid}}}");
            }
            foreach (var (motion, shape, expected) in new[] { (pulse, "まばたき", plays), (exact, "blink", exactPlays ?? plays) })
            {
                var blink = Parse(graph, motion, descriptor);
                if (expected ? blink.Blink?.BlendShapeName != shape :
                    blink.Blink != null || blink.AdditionalBlinks.Count != 0 || blink.BlinkInitialValues.Count != 0)
                    playbackFailures.Add($"{name} ({shape}) expected {(expected ? shape : "no blink")}, found {blink.Blink?.BlendShapeName ?? "no blink"}");
            }
        }
        var neutral = Parse(StartupPlayback("  m_Speed: 0"),
            loopClip + Curve("まばたき", 0) + Curve("Smile", 37), descriptor);
        Check(neutral.Blink?.BlendShapeName == "まばたき" && neutral.BlinkInitialValues.Values.Single() == 0,
            "a genuinely neutral blink pose remains valid at zero speed");

        const string pet = "Pet/Face";
        string petPulse = CurveAt(pet, "PetBlink", 0, 100, 0);
        var faceAndPet = Parse(controller, pulse + petPulse, descriptor);
        var faceAndPetModel = VrchatModelAdapter.ToAvatarModel(faceAndPet);
        var faceBinds = faceAndPetModel.Expressions.Single(e => e.Preset == "blink").Binds;
        Check(faceBinds.Count == 1 && faceAndPetModel.MeshBindingPaths[faceBinds[0].MeshIndex] == "Head/Face" &&
            faceBinds[0].Target is MorphTarget.Named("まばたき") &&
            faceAndPet.BlinkInitialValues.Keys.Select(key => key.Path).SequenceEqual(["Head/Face"]),
            "a clip shared with a pet supplies a native face blink and resets only the face");
        Check(Parse(controller, loopClip + petPulse, descriptor).Blink?.MeshGameObjectPath == pet,
            "a separate eyelid renderer still supplies the blink when the viseme renderer has no blink motion");
        string pair = loopClip + Curve("eyeBlinkLeft", 0, 100, 0) + Curve("eyeBlinkRight", 0, 100, 0);
        var facePair = Parse(controller, pair + petPulse, descriptor);
        Check(facePair.Blink?.Preset == "blinkLeft" && facePair.AdditionalBlinks.Count == 1 &&
            facePair.AdditionalBlinks[0].Preset == "blinkRight" &&
            facePair.BlinkInitialValues.Keys.All(key => key.Path == "Head/Face"),
            "a pet's binocular pulse cannot collapse the face's left and right blink");
        string petReset = CurveAt(pet, "PetBlink", 0);
        asset("Assets/OverrideFace.anim", overrideGuid, clipHeader + "  m_FloatCurves:\n" + petReset);
        var petOverride = Parse(controller.Replace("    m_DefaultWeight: 0", "    m_DefaultWeight: 1"),
            pulse + petReset, descriptor);
        Check(petOverride.Blink?.BlendShapeName == "まばたき" &&
            petOverride.BlinkInitialValues.Keys.Select(key => key.Path).SequenceEqual(["Head/Face"]),
            "an overriding pet layer does not block the face blink or publish the pet reset");
        var exactFace = Parse(controller, exact + petReset, descriptor);
        Check(exactFace.Blink is { BlendShapeName: "blink", MeshGameObjectPath: "Head/Face" } &&
            exactFace.AdditionalBlinks.Count == 0 && exactFace.BlinkInitialValues.Count == 0,
            "an exact face blink can reopen at the loop boundary without adopting a pet reset");
        asset("Assets/OverrideFace.anim", overrideGuid, overridePose);
        descriptorFace = null;
        var lashes = Parse(controller, pair + CurveAt("Lashes", "lashBlinkLeft", 0, 100, 0) +
            CurveAt("Lashes", "lashBlinkRight", 0, 100, 0), descriptor);
        var lashModel = VrchatModelAdapter.ToAvatarModel(lashes);
        Check(lashModel.Expressions.Count == 2 &&
            lashModel.Expressions.All(e => e.Binds.Count == 2 &&
                e.Binds.Select(b => lashModel.MeshBindingPaths[b.MeshIndex]).ToHashSet().SetEquals(["Head/Face", "Lashes"])),
            "without a descriptor face the paired eyelash renderer still blinks alongside the eyes");
        descriptorFace = "Head/Face";
        string PairAt(string path, string name, params int[] values) =>
            CurveAt(path, name + "Left", values) + CurveAt(path, name + "Right", values);
        string companionCurves = PairAt("Head/Lashes", "lashBlink", 0, 100, 0);
        string otherCycles = PairAt("Pet/Face", "eyeBlink", 0, 100, 0) + PairAt("Pet/Lashes", "lashBlink", 0, 100, 0) +
            PairAt("Head/Pet", "lashBlink", 0, 100, 0) + PairAt("Head/LashesLate", "lashBlink", 0, 0, 100, 0);
        string direct = $$"""
--- !u!91 &9100000
AnimatorController:
  m_AnimatorLayers:
  - m_StateMachine: {fileID: 100}
--- !u!1107 &100
AnimatorStateMachine:
  m_DefaultState: {fileID: 101}
--- !u!1102 &101
AnimatorState:
  m_Motion: {fileID: 7400000, guid: {{clipGuid}}}
""";
        foreach (var (graph, name) in new[] { (direct, "direct loop"), (controller, "expression default loop") })
        {
            CheckLashPair(Parse(graph, pair + companionCurves, descriptor), name);
            CheckLashPair(Parse(graph, pair + companionCurves + otherCycles, descriptor), name + " with other cycles");
        }
        CheckPlayedLashCurves((curves, speed) => Parse(direct + $"\n  m_Speed: {speed}\n", loopClip + curves, descriptor));
        descriptorFace = "Face";
        CheckLashPair(Parse(direct, loopClip + PairAt("Face", "eyeBlink", 0, 100, 0) +
            PairAt("Eyelashes", "lashBlink", 0, 100, 0) + PairAt("Pet", "lashBlink", 0, 100, 0) +
            PairAt("Pet/Lashes", "lashBlink", 0, 100, 0), descriptor), "root-level face and lashes", "Face", "Eyelashes");
        descriptorFace = "Head/Face";
        string disabledFx = "customizeAnimationLayers: 0\n" + descriptor;
        Check(Parse(controller, clip, disabledFx).Blink == null,
            "disabled custom playable layers ignore a retained descriptor FX controller");
        var mergedFx = UnityYaml.ParseFlatDocument($$"""
m_Script: {guid: {{VrchatModularExpressionInputs.MergeAnimatorGuid}}}
layerType: 5
pathMode: 1
animator: {fileID: 9100000, guid: {{controllerGuid}}}
""");
        Check(Parse(controller, clip, disabledFx, mergedFx).Blink?.BlendShapeName == "まばたき",
            "an MA Merge Animator supplies FX even when the descriptor has disabled its custom layers");
        string DriverController(string parameter = "BlinkEnabled", string value = "1", int mode = 1,
            string threshold = "0", int bank = 2) => controller
            .Replace("  m_AnimatorLayers:", """
  - m_Name: BlinkEnabled
    m_Type: 4
    m_DefaultBool: 0
  - m_Name: BlinkMode
    m_Type: 3
    m_DefaultInt: 0
  - m_Name: BlinkWeight
    m_Type: 1
    m_DefaultFloat: 0
  m_AnimatorLayers:
""")
            .Replace("--- !u!1102 &101\nAnimatorState:", "--- !u!1102 &101\nAnimatorState:\n  m_StateMachineBehaviours:\n  - {fileID: 601}")
            .Replace("  m_EntryTransitions:\n  - {fileID: 401}\n", "")
            .Replace("--- !u!1102 &201\nAnimatorState:", "--- !u!1102 &201\nAnimatorState:\n  m_Transitions:\n  - {fileID: 401}")
            .Replace("--- !u!1109 &401\nAnimatorTransition:", "--- !u!1101 &401\nAnimatorStateTransition:")
            .Replace("m_DefaultState: {fileID: 301}", "m_DefaultState: {fileID: 302}")
            .Replace("m_EventTreshold: 2", $"m_EventTreshold: {bank}\n  - m_ConditionMode: {mode}\n" +
                $"    m_ConditionEvent: {parameter}\n    m_EventTreshold: {threshold}")
            + "\n" + $$"""
--- !u!114 &601
MonoBehaviour:
  m_Script: {fileID: -706344726, guid: 67cc4cb7839cd3741b63733d5adf0442}
  parameters:
  - type: 0
    name: {{parameter}}
    value: {{value}}
""";
        Check(Parse(DriverController(bank: 0), pulse, descriptor).Blink == null,
            "a blink cannot combine the controller's face bank with an SDK parameter driver");
        Check(Parse(DriverController(), pulse, descriptor).Blink?.BlendShapeName == "まばたき",
            "the SDK uses expression parameters together with its parameter drivers");
        Check(Parse(DriverController(bank: 0).Replace("m_DefaultBool: 0", "m_DefaultBool: 1"), pulse, descriptor)
            .Blink?.BlendShapeName == "まばたき", "normal Animator playback uses the controller defaults together");
        foreach (string value in new[] { "0.25", "0.5" })
            Check(Parse(DriverController(value: value), pulse, descriptor).Blink == null,
                $"SDK Bool Set {value} leaves the blink disabled");
        Check(Parse(DriverController(value: "0.75"), pulse, descriptor).Blink?.BlendShapeName == "まばたき",
            "SDK Bool Set above 0.5 enables the blink");
        foreach (string value in new[] { "1.5", "2.5" })
            Check(Parse(DriverController("BlinkMode", value, 6, "2"), pulse, descriptor).Blink?.BlendShapeName == "まばたき",
                $"SDK Int Set {value} rounds to the even blink mode 2");
        Check(Parse(DriverController("BlinkWeight", "0.375", 3, "0.25"), pulse, descriptor).Blink?.BlendShapeName == "まばたき",
            "SDK Float Set preserves a fractional blink weight");
        Check(Parse(DriverController("UndeclaredBlink"), pulse, descriptor).Blink == null,
            "an SDK driver cannot enable a blink with an undeclared Animator parameter");
        const string editorClipGuid = "74ba0100000000000000000000000006";
        string editorMotion = $"m_Motion: {{fileID: 7400000, guid: {editorClipGuid}}}";
        string editorPulse = pulse.Replace("blendShape.まばたき", "blendShape.vrc.blink");
        string twoBanks = controller.Replace("--- !u!1102 &201\nAnimatorState:\n  m_Motion: {fileID: 0}",
            "--- !u!1102 &201\nAnimatorState:\n  " + editorMotion);
        asset("Assets/EditorBank.anim", editorClipGuid, pair + companionCurves + otherCycles);
        CheckLashPair(Parse(twoBanks, pulse, descriptor), "editor loop when the SDK has a face-only blink");
        asset("Assets/EditorBank.anim", editorClipGuid, editorPulse);
        Check(Parse(twoBanks, pulse, descriptor).Blink?.BlendShapeName == "vrc.blink",
            "normal Animator playback takes precedence when both banks blink with different shapes");
        string splitBanks = controller.Replace("    m_DefaultWeight: 0", "    m_DefaultWeight: 1")
            .Replace("  m_DefaultState: {fileID: 501}", "  m_ChildStates:\n  - m_State: {fileID: 501}\n  - m_State: {fileID: 504}\n" +
                "  m_EntryTransitions:\n  - {fileID: 503}\n  m_DefaultState: {fileID: 501}")
            .Replace($"m_Motion: {{fileID: 7400000, guid: {overrideGuid}}}", editorMotion) + "\n" + """
--- !u!1109 &503
AnimatorTransition:
  m_DstState: {fileID: 504}
  m_Conditions:
  - m_ConditionMode: 6
    m_ConditionEvent: FaceBank
    m_EventTreshold: 2
--- !u!1102 &504
AnimatorState:
  m_Motion: {fileID: 0}
""";
        Check(Parse(splitBanks, pulse, descriptor).Blink?.BlendShapeName == "vrc.blink",
            "normal Animator playback also takes precedence across different FX layers");
        asset("Assets/EditorBank.anim", editorClipGuid, editorPulse.Replace("path: Head/Face", "path: Pet/Face"));
        foreach (string graph in new[] { twoBanks, splitBanks })
        {
            var model = VrchatModelAdapter.ToAvatarModel(Parse(graph, pulse, descriptor));
            var bind = model.Expressions.Single(e => e.Preset == "blink").Binds.Single();
            Check(model.MeshBindingPaths[bind.MeshIndex] == "Head/Face" &&
                bind.Target is MorphTarget.Named("まばたき") && bind.Weight == 1,
                "the SDK blink drives the descriptor face when normal playback blinks only an accessory");
        }
        faceChannels = ["まばたき", "vrc.blink"];
        string deleted = editorPulse.Replace("vrc.blink", "DeletedBlink");
        asset("Assets/EditorBank.anim", editorClipGuid, deleted);
        var knownFace = VrchatModelAdapter.ToAvatarModel(Parse(twoBanks, pulse, descriptor));
        var surviving = knownFace.Expressions.Single(e => e.Preset == "blink").Binds.Single();
        Check(knownFace.MeshBindingPaths[surviving.MeshIndex] == "Head/Face" &&
            surviving.Target is MorphTarget.Named("まばたき"),
            "a channel present only on a namesake renderer cannot displace the SDK face blink");
        var missing = Parse(twoBanks, deleted, descriptor);
        Check(missing.HasMissingAnimatorBlinkChannel && missing.Blink == null && missing.BlinkInitialValues.Count == 0 &&
            VrchatModelAdapter.ToAvatarModel(missing).Expressions.All(e => e.Preset != "blink"),
            "two banks whose named channels have disappeared cannot create a blink");
        asset("Assets/EditorBank.anim", editorClipGuid, deleted + Curve("vrc.blink", 0, 100, 0));
        var partial = Parse(twoBanks, pulse, descriptor);
        Check(partial.Blink?.BlendShapeName == "vrc.blink" && partial.AdditionalBlinks.Count == 0 &&
            partial.BlinkInitialValues.Keys.Single().Shape == "vrc.blink",
            "normal playback preserves its surviving blink and drops the obsolete channel and reset");
        string eyePair = editorPulse.Replace("vrc.blink", "eyeBlinkLeft") + Curve("eyeBlinkRight", 0, 100, 0);
        asset("Assets/EditorBank.anim", editorClipGuid, eyePair);
        foreach (string survivingSide in new[] { "eyeBlinkLeft", "eyeBlinkRight" })
        {
            faceChannels = ["まばたき", survivingSide, "Mouth"];
            var fallback = VrchatModelAdapter.ToAvatarModel(Parse(twoBanks, pulse, descriptor));
            Check(fallback.Expressions.Single(e => e.Preset == "blink").Binds.Single().Target is MorphTarget.Named("まばたき") &&
                fallback.Expressions.All(e => e.Preset is not ("blinkLeft" or "blinkRight")),
                "a stale half of an editor pair leaves the complete SDK blink in control");
        }
        foreach (bool obsoleteFirst in new[] { false, true })
        {
            string mixed = (obsoleteFirst ? deleted + Curve("まばたき", 0, 100, 0) : pulse + Curve("DeletedBlink", 0, 100, 0)) +
                Curve("Mouth", 0, 40, 0);
            var sdk = Parse(controller, mixed, descriptor);
            Check(sdk.Blink?.BlendShapeName == "まばたき" && sdk.AdditionalBlinks.Count == 0,
                "an obsolete curve in the SDK facial expression cannot compete with the real eyelid");
        }
        var missingMixed = Parse(controller, deleted + Curve("Mouth", 0, 40, 0), descriptor);
        Check(missingMixed.Blink == null && missingMixed.HasMissingAnimatorBlinkChannel,
            "a mixed SDK expression with only an obsolete eyelid still reports the missing channel");
        faceChannels = null;
        asset("Assets/EditorBank.anim", editorClipGuid, editorPulse.Replace("value: 100", "value: 0"));
        Check(Parse(twoBanks, pulse, descriptor).Blink?.BlendShapeName == "まばたき",
            "a real SDK blink takes precedence over a neutral editor eyelid");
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

    private static void CheckPlayedLashCurves(Func<string, int, VrchatAvatar> parse)
    {
        string Key(string time, int value, string incoming = "0", string outgoing = "0", string weights = "") =>
            $"      - time: {time}\n        value: {value}\n        inSlope: {incoming}\n        outSlope: {outgoing}\n{weights}";
        string Weight(int mode, string incoming, string outgoing) =>
            $"        weightedMode: {mode}\n        inWeight: {incoming}\n        outWeight: {outgoing}\n";
        string Pair(string path, string name, string keys) => string.Concat(new[] { "Left", "Right" }.Select(side =>
            $"  - curve:\n      m_Curve:\n{keys}    attribute: blendShape.{name}{side}\n    path: {path}\n    classID: 137\n"));
        VrchatAvatar Parse(string face, string lashes, int speed = 1) =>
            parse(Pair("Head/Face", "eyeBlink", face) + Pair("Head/Lashes", "lashBlink", lashes), speed);

        string afterHold = Key("1", 0) + Key("2", 100) + Key("3", 0);
        string held = Key("0", 0) + afterHold;
        string smooth = Key("0", 0) + Key("2", 100) + Key("4", 0);
        string line = Key("0", 0, outgoing: "50") + Key("2", 100, "50", "-50") + Key("4", 0, incoming: "-50");
        string stepped = Key("0", 0, outgoing: "Infinity") + Key("2", 100, outgoing: "Infinity") + Key("4", 0);
        string Eased(string outgoing = "0", string incoming = "0", string peak = "0.5") =>
            Key("0", 0) + Key("0.25", 0, outgoing: outgoing) + Key(peak, 100, incoming: incoming) + Key("1", 0);
        var failures = new List<string>();
        foreach (var (name, face, lashes) in new[]
        {
            ("extra open hold key", held, Key("0", 0) + Key("0.5", 0) + afterHold),
            ("unused weights", smooth, Key("0", 0, weights: Weight(0, "0.2", "0.7")) + Key("2", 100) + Key("4", 0)),
            ("subdivided Hermite segment", smooth, Key("0", 0) + Key("1", 50, "75", "75") + Key("2", 100) + Key("4", 0)),
            ("sub-frame Hermite segment", Key("0", 0) + Key("0.005", 100) + Key("0.01", 0),
                Key("0", 0) + Key("0.0025", 50, "30000", "30000") + Key("0.005", 100) + Key("0.01", 0)),
            ("subdivided linear segment", line, Key("0", 0, outgoing: "50") + Key("1", 50, "50", "50") +
                Key("2", 100, "50", "-50") + Key("4", 0, incoming: "-50")),
            ("weighted linear segment", line, Key("0", 0, outgoing: "50", weights: Weight(2, "0", "0.2")) +
                Key("2", 100, "50", "-50", Weight(1, "0.7", "0")) + Key("4", 0, incoming: "-50")),
            ("subdivided step", stepped, Key("0", 0) + Key("1", 0, outgoing: "Infinity") +
                Key("2", 100, "Infinity") + Key("4", 0, "Infinity")),
            ("different easing with the same closure", Eased(), Eased(outgoing: "20")),
            ("later approach with the same closure", Eased(), Eased(incoming: "1100")),
        })
        {
            try { CheckLashPair(Parse(face, lashes), name); }
            catch (Exception ex) { failures.Add(ex.Message); }
        }
        Check(failures.Count == 0, string.Join("\n", failures));
        CheckLashPair(Parse(Eased(), Eased(outgoing: "1050"), speed: 3), "different easing synchronized at the state speed");

        foreach (var (name, face, lashes) in new[]
        {
            ("shifted closure", Eased(), Eased(peak: "0.75")),
            ("earlier closure from a different tangent", Eased(), Eased(outgoing: "1050")),
            ("different active weight", smooth, Key("0", 0, weights: Weight(2, "0", "0.7")) + Key("2", 100) + Key("4", 0)),
            ("different step timing", stepped, Key("0", 0, outgoing: "Infinity") + Key("2", 100) + Key("4", 0)),
            ("duplicate time", smooth, Key("0", 0) + Key("2", 0) + Key("2", 100) + Key("4", 0)),
            ("missing value", smooth, smooth.Replace("        value: 0\n", "")),
            ("invalid tangent", smooth, Key("0", 0, outgoing: "invalid") + Key("2", 100) + Key("4", 0)),
            ("invalid active weight", smooth, Key("0", 0, weights: Weight(2, "0", "2")) + Key("2", 100) + Key("4", 0)),
        })
        {
            var avatar = Parse(face, lashes);
            Check(avatar.Blink?.Preset == "blinkLeft" && avatar.AdditionalBlinks.SingleOrDefault()?.Preset == "blinkRight" &&
                avatar.BlinkInitialValues.Count == 2 && avatar.BlinkInitialValues.Keys.All(key => key.Path == "Head/Face"),
                name + " imports only the descriptor face blink");
        }
    }

    private static void CheckLashPair(VrchatAvatar avatar, string name, string facePath = "Head/Face", string lashPath = "Head/Lashes")
    {
        var model = VrchatModelAdapter.ToAvatarModel(avatar);
        Check(model.Expressions.Count == 2, name + " retains separate left and right blink expressions");
        foreach (string side in new[] { "Left", "Right" })
        {
            var binds = model.Expressions.Single(expression => expression.Preset == "blink" + side).Binds;
            Check(binds.Count == 2 && binds.All(bind => bind.Weight == 1) && binds.Any(bind =>
                    model.MeshBindingPaths[bind.MeshIndex] == facePath && bind.Target is MorphTarget.Named(var face) && face == "eyeBlink" + side) &&
                binds.Any(bind => model.MeshBindingPaths[bind.MeshIndex] == lashPath &&
                    bind.Target is MorphTarget.Named(var lashes) && lashes == "lashBlink" + side),
                name + " drives the descriptor eyelid and its synchronized lash for " + side + ": " +
                string.Join(", ", binds.Select(bind => model.MeshBindingPaths[bind.MeshIndex] + "/" + bind.Target)));
        }
        Check(avatar.BlinkInitialValues.Count == 4 && avatar.BlinkInitialValues.All(entry => entry.Value == 0 &&
            (entry.Key.Path == facePath && entry.Key.Shape is "eyeBlinkLeft" or "eyeBlinkRight" ||
                entry.Key.Path == lashPath && entry.Key.Shape is "lashBlinkLeft" or "lashBlinkRight")),
            name + " resets only the four imported eyelid and lash shapes");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
