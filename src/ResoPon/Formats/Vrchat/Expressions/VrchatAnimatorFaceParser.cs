using Elements.Core;
using VrmToResonitePackage.Expressions;
using VrmToResonitePackage.Unity;

namespace VrmToResonitePackage.Vrchat;

/// <summary>Extracts simple Animator-driven face bindings without executing an Animator.</summary>
public static class VrchatAnimatorFaceParser
{
    private sealed record Shape(string Renderer, string Name, float Peak);

    private enum BlinkEvidence { None, PackagedPose, NeutralPose, Motion, DescriptorFaceMotion }

    private sealed class StartupBlinks
    {
        public HashSet<Shape> Exact { get; } = new();
        public List<VrchatBlinkLoop> Loops { get; } = new();
        public List<VrchatBlinkLoop> States { get; } = new();
        public List<VrchatBlinkLoop> ExpressionLoops { get; } = new();
        public List<VrchatBlinkLoop> Neutral { get; } = new();
        public List<VrchatBlinkLoop> Recovered { get; } = new();
        public Dictionary<ExpressionBinding, float> InheritedDefaults { get; } = new();
        public BlinkEvidence PreferDescriptorFace(Func<string, bool> isFace)
        {
            bool OnFace(VrchatBlinkLoop loop) => loop.HasDescriptorFacePulse || loop.Bindings.All(b => isFace(b.MeshGameObjectPath));
            if (Loops.Any(OnFace) || States.Any(OnFace) || ExpressionLoops.Any(OnFace) || Exact.Any(s => isFace(s.Renderer)))
            {
                Loops.RemoveAll(loop => !OnFace(loop));
                States.RemoveAll(loop => !OnFace(loop));
                ExpressionLoops.RemoveAll(loop => !OnFace(loop));
                Exact.RemoveWhere(s => !isFace(s.Renderer));
                return BlinkEvidence.DescriptorFaceMotion;
            }
            return Exact.Count + Loops.Count + States.Count + ExpressionLoops.Count > 0 ? BlinkEvidence.Motion :
                Neutral.Count > 0 ? BlinkEvidence.NeutralPose :
                Recovered.Count > 0 ? BlinkEvidence.PackagedPose : BlinkEvidence.None;
        }
    }

    private sealed class MotionWrites
    {
        public HashSet<(string Path, string Shape)> Shapes { get; } = new();
        public HashSet<(string Path, bool Subtree)> CanHide { get; } = new();
        public HashSet<(string Path, bool Subtree)> Shows { get; } = new();
        public HashSet<string> AnimatorParameters { get; } = new(StringComparer.Ordinal);
        public bool Complete { get; set; } = true;
    }

    internal static VrchatLipSync ReadLipSync(YamlNode descriptor) =>
        new(descriptor?["lipSync"]?.AsInt(-1) ?? -1,
            descriptor?["VisemeBlendShapes"]?.Seq?.Select(v => v?.AsString()).ToArray() ?? []);

    public static void Apply(UnityPackage package, YamlNode descriptor, VrchatAvatar avatar)
    {
        if (descriptor?["customizeAnimationLayers"]?.AsBool() == false) return;
        ApplyFx(package, avatar, FxController.FromDescriptor(descriptor), ReadLipSync(descriptor),
            avatar.Blink == null ? VrchatAnimatorDefaults.Defaults(VrchatAnimatorDefaults.ExtractParameters(package, descriptor)) : new());
    }

    internal static void ApplyFx(UnityPackage package, VrchatAvatar avatar, IEnumerable<FxController> layers,
        VrchatLipSync lipSync, Dictionary<string, (int Type, float Value)> expressionParameters)
    {
        var clips = new Dictionary<string, YamlNode>(StringComparer.OrdinalIgnoreCase);
        var visemes = new Dictionary<int, HashSet<Shape>>();
        var unsupportedVisemes = new HashSet<int>();
        var editorBlinks = new StartupBlinks();
        var sdkBlinks = new StartupBlinks();
        var rendererChannels = new Dictionary<string, IReadOnlyList<string>>(avatar.DescriptorFaceChannels, StringComparer.Ordinal);
        Func<string, string, bool> preferredFaceChannel = avatar.VisemeRendererPath != null || avatar.EyelidRendererPath != null
            ? (path, shape) => IsDescriptorFace(path) && !MissingFaceChannel(path, shape) : null;
        foreach (var fx in layers)
        {
            UnityAsset asset = package.ByGuid(fx.Guid);
            UnityScene controller = package.ReadController(fx.Guid, fx.FileId);
            if (controller == null) continue;
            YamlNode settings = controller.Documents.Values.FirstOrDefault(d => d.ClassId == 91)?.Root;
            var defaults = new Dictionary<string, float>(StringComparer.Ordinal);
            var sdkDefaults = new Dictionary<string, float>(StringComparer.Ordinal);
            var parameterTypes = new Dictionary<string, int>(StringComparer.Ordinal);
            bool hasExpressionDefaults = false;
            foreach (YamlNode parameter in settings?["m_AnimatorParameters"]?.Seq ?? new())
            {
                string name = parameter["m_Name"]?.AsString();
                if (name == null) continue;
                int type = parameter["m_Type"]?.AsInt() ?? 0;
                parameterTypes[name] = type;
                defaults[name] = type switch
                {
                    4 => parameter["m_DefaultBool"]?.AsBool() == true ? 1 : 0,
                    3 => parameter["m_DefaultInt"]?.AsInt() ?? 0,
                    _ => parameter["m_DefaultFloat"]?.AsFloat() ?? 0,
                };
                if (expressionParameters.TryGetValue(name, out var expression) && expression.Type == type)
                {
                    sdkDefaults[name] = expression.Value;
                    hasExpressionDefaults = true;
                }
                else sdkDefaults[name] = defaults[name];
            }
            var sdkStates = VrchatAnimatorDefaults.Resolve(controller, settings, sdkDefaults,
                parameterTypes, hasExpressionDefaults ? Clip : null);
            var initialStates = hasExpressionDefaults
                ? VrchatAnimatorDefaults.Resolve(controller, settings, new(defaults), parameterTypes) : sdkStates;
            Dictionary<long, YamlNode> editorStates = null;
            var graph = new VrchatAnimatorGraph(controller);
            var owners = graph.Owners;
            var animatorLayers = settings?["m_AnimatorLayers"]?.Seq ?? new();
            // Unity's first layer has implicit weight 1 even when serialized as 0.
            // Only its constant startup curves define our neutral expression stream;
            // later gesture/menu/accessory layers are not flattened into that baseline.
            var baseLayer = animatorLayers.FirstOrDefault();
            if (baseLayer != null && (baseLayer["m_AvatarMask"]?.FileID ?? 0) == 0 &&
                (baseLayer["m_SyncedLayerIndex"]?.AsInt() ?? -1) < 0 &&
                !graph.Reachable(baseLayer["m_StateMachine"]?.FileID ?? 0).Any(id =>
                    (controller.Doc(id)?.Root?["m_Conditions"]?.Seq?.Count ?? 0) > 0) &&
                initialStates.TryGetValue(baseLayer["m_StateMachine"]?.FileID ?? 0, out var baseState))
                foreach (var entry in VrchatExpressionDefaults.Read(baseState, Clip(baseState?["m_Motion"])))
                    avatar.BaseExpressionInitialValues[entry.Key] = entry.Value;
            var layerBindings = animatorLayers.Select((item, index) =>
                index == 0 || (item["m_DefaultWeight"]?.AsFloat() ?? 0) != 0
                    ? LayerBindings(item) : new MotionWrites()).ToArray();
            int layerIndex = 0;
            foreach (YamlNode animatorLayer in settings?["m_AnimatorLayers"]?.Seq ?? new())
            {
                // Inferred drivers emit full-weight expressions; partial or additive contributions
                // cannot be represented without changing the deformation.
                if (layerIndex++ > 0 && ((animatorLayer["m_DefaultWeight"]?.AsFloat() ?? 0) != 1f ||
                    animatorLayer["m_BlendingMode"]?.AsInt() == 1)) continue;
                var reachable = graph.Reachable(animatorLayer["m_StateMachine"]?.FileID ?? 0);
                // Permanent drivers cannot preserve a toggle/parameter gate, even when
                // its startup default is enabled. Reject such layers conservatively.
                bool gated = reachable.Any(id => (controller.Doc(id)?.Root?["m_Conditions"]?.Seq ?? new())
                    .Any(condition => condition["m_ConditionEvent"]?.AsString() != "Viseme"));
                var voiceChannels = lipSync.ParameterDriven
                    ? VrchatVoiceVisemes.Read(controller, animatorLayer, Clip, avatar.VisemeRendererName,
                        lipSync.Shapes, reachable) : null;
                if (voiceChannels != null && !Enumerable.Range(layerIndex, animatorLayers.Count - layerIndex)
                    .Any(i => OverridesVoice(i, voiceChannels)))
                {
                    for (int i = 0; i < voiceChannels.Length; i++)
                        if (voiceChannels[i] != default)
                            RecordViseme(i, new() { new Shape(voiceChannels[i].Path, voiceChannels[i].Name, 100) });
                }
                else if (lipSync.ParameterDriven && !gated)
                {
                    foreach (long id in reachable)
                    {
                        YamlNode transition = controller.Doc(id)?.Root;
                        var conditions = transition?["m_Conditions"]?.Seq;
                        // Only an unambiguous Viseme == N binding is directly representable.
                        if (conditions?.Count != 1 || transition["m_Mute"]?.AsBool() == true) continue;
                        YamlNode condition = conditions[0];
                        if (condition["m_ConditionEvent"]?.AsString() != "Viseme" ||
                            condition["m_ConditionMode"]?.AsInt() != 6) continue;
                        float threshold = condition["m_EventTreshold"]?.AsFloat(-1) ?? -1;
                        if (threshold < 0 || threshold > 14 || threshold != MathF.Truncate(threshold)) continue;
                        YamlNode state = Destination(transition, (int)threshold, new());
                        var shapes = StableShapes(state, (int)threshold);
                        RecordViseme((int)threshold, shapes);
                    }
                    // Some controllers use an unconditional entry fallback for silence,
                    // after explicit entries for all fourteen spoken phonemes.
                    YamlNode machine = controller.Doc(animatorLayer["m_StateMachine"]?.FileID ?? 0)?.Root;
                    var entries = VrchatAnimatorDefaults.ActiveTransitions(controller, machine?["m_EntryTransitions"]?.Seq)
                        .Where(e => reachable.Contains(e.FileID ?? 0))
                        .Select(e => controller.Doc(e.FileID ?? 0)?.Root).ToList();
                    var spoken = entries.Take(Math.Max(0, entries.Count - 1)).Select(e => e?["m_Conditions"]?.Seq)
                        .Where(c => c?.Count == 1 && c[0]["m_ConditionEvent"]?.AsString() == "Viseme" &&
                            c[0]["m_ConditionMode"]?.AsInt() == 6)
                        .Select(c => c[0]["m_EventTreshold"]?.AsFloat(-1) ?? -1).ToHashSet();
                    YamlNode fallback = entries.LastOrDefault();
                    if (Enumerable.Range(1, 14).All(i => spoken.Contains(i)) &&
                        fallback?["m_Conditions"]?.Seq?.Count == 0 && fallback["m_Mute"]?.AsBool() != true)
                    {
                        var shapes = StableShapes(Destination(fallback, 0, new()), 0);
                        RecordViseme(0, shapes);
                    }
                }
                if (avatar.Blink == null)
                {
                    editorStates ??= VrchatAnimatorDefaults.Resolve(controller, settings, defaults,
                        driverParameterTypes: null, hasExpressionDefaults ? Clip : null);
                    ReadStartupBlink(editorStates, defaults, editorBlinks);
                    ReadStartupBlink(sdkStates, sdkDefaults, sdkBlinks);
                }

                void ReadStartupBlink(Dictionary<long, YamlNode> states, Dictionary<string, float> parameters,
                    StartupBlinks blinks)
                {
                    long machineId = animatorLayer["m_StateMachine"]?.FileID ?? 0;
                    var machine = controller.Doc(machineId)?.Root;
                    states.TryGetValue(machineId, out YamlNode state);
                    YamlNode clip = Clip(state?["m_Motion"]);
                    bool usesMotionTime = state?["m_TimeParameterActive"]?.AsBool() == true;
                    string parameter = usesMotionTime ? state["m_TimeParameter"]?.AsString() :
                        state?["m_SpeedParameterActive"]?.AsBool() == true ? state["m_SpeedParameter"]?.AsString() : null;
                    var values = ReadPlaybackParameter(parameter, machineId, states, parameters);
                    var motionTime = usesMotionTime && values is { } time && time.Min < time.Max ? values : null;
                    float? multiplier = values switch
                    {
                        { Min: >= 0 } speed => speed.Max,
                        { Max: <= 0 } speed => speed.Min,
                        _ => null,
                    };
                    float playbackSpeed = VrchatBlinkLoop.PlaybackSpeed(state, multiplier);
                    bool playsMotion = motionTime != null || playbackSpeed != 0;
                    float? sampleSpeed = state?["m_SpeedParameterActive"]?.AsBool() == true && values is { } range && range.Min != range.Max
                        ? null : VrchatBlinkLoop.SamplingSpeed(state, playbackSpeed);
                    bool AllowsCompanion(ExpressionBinding binding) => !MissingChannel(binding.Path, binding.Shape) &&
                        !BlocksBlink([binding], states);
                    var loop = playsMotion ? VrchatBlinkLoop.Read(clip, preferredFaceChannel, motionTime, AllowsCompanion, sampleSpeed) : null;
                    var candidates = blinks.Loops;
                    bool unmasked = (animatorLayer["m_Mask"]?.FileID ?? 0) == 0 &&
                        (animatorLayer["m_AvatarMask"]?.FileID ?? 0) == 0;
                    bool independent = (animatorLayer["m_SyncedLayerIndex"]?.AsInt() ?? -1) < 0;
                    if (loop == null && independent && unmasked)
                    {
                        candidates = blinks.States;
                        loop = VrchatBlinkLoop.ReadTimed(controller, machine, parameters, Clip,
                            binding => ReadBlinkBaseline(binding, states) == 0);
                        if (loop == null)
                        {
                            loop = VrchatBlinkLoop.ReadConnected(controller, state, parameters, Clip,
                                binding => ReadBlinkBaseline(binding, states), out var inherited);
                            if (inherited is { } entry && !MissingFaceChannel(entry.Key.Path, entry.Key.Shape) && !BlocksBlink([entry.Key], states))
                                blinks.InheritedDefaults[entry.Key] = entry.Value;
                        }
                        if (loop == null && state == null && blinks == editorBlinks)
                            loop = VrchatBlinkLoop.ReadSwitchable(controller, machine, settings, Clip, preferredFaceChannel, AllowsCompanion);
                    }
                    if (loop == null && independent)
                    {
                        candidates = blinks.States;
                        loop = VrchatBlinkLoop.ReadPaired(package, animatorLayer, controller, machine, state, Clip, parameters);
                    }
                    if (loop == null && hasExpressionDefaults && independent && unmasked && state != null)
                    {
                        candidates = blinks.ExpressionLoops;
                        loop = VrchatBlinkLoop.ReadExpressionDefault(state, clip, IsDescriptorFace, MissingFaceChannel, out bool missingPulse);
                        avatar.HasMissingAnimatorBlinkChannel |= missingPulse;
                    }
                    if (loop == null && clip != null)
                    {
                        candidates = blinks.Neutral;
                        loop = VrchatBlinkLoop.ReadNeutral(clip);
                    }
                    if (loop == null && clip == null && independent && unmasked && playsMotion)
                    {
                        candidates = blinks.Recovered;
                        loop = VrchatBlinkLoop.RecoverMissingMotion(package, asset, controller, machine,
                            state?["m_Motion"], avatar.VisemeRendererPath);
                    }
                    if (loop != null)
                    {
                        if (loop.Bindings.RemoveAll(b => MissingFaceChannel(b.MeshGameObjectPath, b.BlendShapeName)) > 0 &&
                            !loop.Bindings.Any(b => b.Preset == "blink") &&
                            !(loop.Bindings.Any(b => b.Preset == "blinkLeft") && loop.Bindings.Any(b => b.Preset == "blinkRight")))
                        {
                            avatar.HasMissingAnimatorBlinkChannel = true;
                            return;
                        }
                        foreach (var binding in loop.InitialValues.Keys.Where(b => MissingFaceChannel(b.Path, b.Shape)).ToArray())
                            loop.InitialValues.Remove(binding);
                        if (BlocksBlink(loop.InitialValues.Keys, states))
                            UniLog.Log($"Animator blink skipped: another layer may hide or override {state?["m_Name"]?.AsString()}.");
                        else
                        {
                            candidates.Add(loop);
                            return;
                        }
                    }
                    if (!playsMotion || clip?["m_AnimationClipSettings"]?["m_LoopTime"]?.AsBool() != true) return;
                    var exact = (preferredFaceChannel == null ? null : ExactBlink(clip, IsDescriptorFace, motionTime)) ??
                        ExactBlink(clip, motionTime: motionTime);
                    if (exact != null && !HasCompetingBindings([exact]) &&
                        !BlocksBlink([new(exact.Renderer, exact.Name)], states))
                    {
                        if (MissingFaceChannel(exact.Renderer, exact.Name)) avatar.HasMissingAnimatorBlinkChannel = true;
                        else blinks.Exact.Add(exact);
                    }
                }

                bool HasCompetingBindings(List<Shape> shapes) =>
                    shapes.Any(shape => layerBindings.Where((_, index) => index != layerIndex - 1)
                        .Any(bindings => bindings.Shapes.Contains((shape.Renderer, shape.Name))));

                float? ReadBlinkBaseline(ExpressionBinding binding, Dictionary<long, YamlNode> states)
                {
                    float remainingWeight = 1;
                    for (int i = layerIndex - 2; i >= 0; i--)
                    {
                        var earlierLayer = animatorLayers[i];
                        float weight = i == 0 ? 1 : earlierLayer["m_DefaultWeight"]?.AsFloat() ?? 0;
                        if (weight == 0) continue;
                        long earlierMachine = earlierLayer["m_StateMachine"]?.FileID ?? 0;
                        if (!states.TryGetValue(earlierMachine, out var earlierState) || earlierState == null)
                        {
                            if (layerBindings[i].Shapes.Contains((binding.Path, binding.Shape))) return null;
                            continue;
                        }
                        var motion = earlierState["m_Motion"];
                        var bindings = MotionBindings(motion, out bool complete);
                        if (!complete) return null;
                        if (!bindings.Shapes.Contains((binding.Path, binding.Shape))) continue;
                        if ((earlierLayer["m_SyncedLayerIndex"]?.AsInt() ?? -1) >= 0 ||
                            earlierLayer["m_BlendingMode"]?.AsInt() == 1 ||
                            (earlierLayer["m_Mask"]?.FileID ?? 0) != 0 ||
                            (earlierLayer["m_AvatarMask"]?.FileID ?? 0) != 0 ||
                            !VrchatExpressionDefaults.Read(earlierState, Clip(motion)).TryGetValue(binding, out float value))
                            return null;
                        if (weight == 1) return value * remainingWeight;
                        if (value != 0 || !float.IsFinite(weight) || weight < 0 || weight > 1) return null;
                        remainingWeight *= 1 - weight;
                    }
                    return VrchatBlinkLoop.HasSerializedOpenWeight(avatar, binding) ? 0 : null;
                }

                bool BlocksBlink(IEnumerable<ExpressionBinding> blinkBindings,
                    Dictionary<long, YamlNode> resolvedStates)
                {
                    var shown = new HashSet<(string Path, bool Subtree)>();
                    for (int i = animatorLayers.Count - 1; i >= 0; i--)
                    {
                        var layer = animatorLayers[i];
                        float weight = i == 0 ? 1 : layer["m_DefaultWeight"]?.AsFloat() ?? 0;
                        if (i == layerIndex - 1 || weight == 0) continue;
                        resolvedStates.TryGetValue(layer["m_StateMachine"]?.FileID ?? 0, out var state);
                        bool complete = true;
                        var writes = state == null ? layerBindings[i] : MotionBindings(state["m_Motion"], out complete);
                        if (i >= layerIndex && (!complete || blinkBindings.Any(b => writes.Shapes.Contains((b.Path, b.Shape)))))
                            return true;
                        if (writes.CanHide.Any(target => !shown.Contains(target) && blinkBindings.Any(b =>
                            b.Path == target.Path || target.Subtree &&
                            (target.Path.Length == 0 || b.Path.StartsWith(target.Path + "/", StringComparison.Ordinal)))))
                            return true;
                        if (writes.Shows.Count > 0 && weight == 1 && (i == 0 || layer["m_BlendingMode"]?.AsInt() != 1) &&
                            (layer["m_SyncedLayerIndex"]?.AsInt() ?? -1) < 0 &&
                            (layer["m_Mask"]?.FileID ?? 0) == 0 && (layer["m_AvatarMask"]?.FileID ?? 0) == 0 &&
                            Clip(state?["m_Motion"]) != null)
                            shown.UnionWith(writes.Shows);
                    }
                    return false;
                }

                YamlNode Destination(YamlNode transition, int viseme, HashSet<long> visited)
                {
                    if (transition == null || transition["m_IsExit"]?.AsBool() == true) return null;
                    long state = transition["m_DstState"]?.FileID ?? 0;
                    if (state != 0) return controller.Doc(state)?.Root;
                    long machine = transition["m_DstStateMachine"]?.FileID ?? 0;
                    if (machine == 0 || !visited.Add(machine)) return null;
                    YamlNode node = controller.Doc(machine)?.Root;
                    // Entry routing preserves the incoming phoneme. Apply list priority and
                    // Solo/Mute before falling back to the nested machine's default state.
                    foreach (var reference in VrchatAnimatorDefaults.ActiveTransitions(controller, node?["m_EntryTransitions"]?.Seq))
                    {
                        YamlNode entry = controller.Doc(reference.FileID ?? 0)?.Root;
                        if (!(entry?["m_Conditions"]?.Seq ?? new()).All(condition =>
                            condition["m_ConditionEvent"]?.AsString() == "Viseme" && VrchatAnimatorGraph.Matches(condition, viseme))) continue;
                        return Destination(entry, viseme, visited);
                    }
                    return controller.Doc(node?["m_DefaultState"]?.FileID ?? 0)?.Root;
                }

                List<Shape> StableShapes(YamlNode state, int viseme)
                {
                    // A permanent driver cannot reproduce an expression that departs while
                    // this phoneme is still active, even if departure waits for exit time.
                    foreach (YamlNode reference in VrchatAnimatorDefaults.ActiveTransitions(controller, state?["m_Transitions"]?.Seq))
                    {
                        YamlNode departure = controller.Doc(reference.FileID ?? 0)?.Root;
                        if (departure == null || (departure["m_Conditions"]?.Seq ?? new()).All(condition =>
                            condition["m_ConditionEvent"]?.AsString() != "Viseme" || VrchatAnimatorGraph.Matches(condition, viseme)))
                            return new();
                    }
                    var visited = new HashSet<YamlNode>();
                    var current = state;
                    while (current != null && owners.TryGetValue(current, out var machine) && visited.Add(machine))
                    {
                        foreach (var reference in VrchatAnimatorDefaults.ActiveTransitions(controller, machine["m_AnyStateTransitions"]?.Seq))
                        {
                            var departure = controller.Doc(reference.FileID ?? 0)?.Root;
                            if (departure == null) return new();
                            if (!(departure["m_Conditions"]?.Seq ?? new()).All(condition =>
                                condition["m_ConditionEvent"]?.AsString() != "Viseme" || VrchatAnimatorGraph.Matches(condition, viseme))) continue;
                            bool self = controller.Doc(departure["m_DstState"]?.FileID ?? 0)?.Root == state;
                            if (!self) return new();
                            if (departure["m_CanTransitionToSelf"]?.AsBool() == false) continue;
                            // A self route retains this motion and can shadow later departures.
                            if (departure["m_HasExitTime"]?.AsBool() != true) break;
                        }
                        current = machine;
                    }
                    var shapes = ActiveShapes(Clip(state?["m_Motion"]), requireConstant: true);
                    // Even a constant zero curve in another contributing layer can override
                    // this expression. Partial/gated layers also compete despite not being
                    // eligible to supply a permanent driver themselves.
                    if (HasCompetingBindings(shapes)) return new();
                    return shapes;
                }

            }

            bool OverridesVoice(int index, (string Path, string Name)[] channels)
            {
                if (!channels.Any(layerBindings[index].Shapes.Contains)) return false;
                long machine = animatorLayers[index]["m_StateMachine"]?.FileID ?? 0;
                // An expression may replace the mouth while selected. An empty
                // resting pose leaves the voice bank active during ordinary speech.
                if (!initialStates.TryGetValue(machine, out var state) || Clip(state?["m_Motion"]) == null ||
                    graph.Reachable(machine).Any(id => controller.Doc(id)?.Root?["m_Conditions"]?.Seq?.Any(
                        c => c["m_ConditionEvent"]?.AsString() is "Voice" or "Viseme") == true)) return true;
                var resting = MotionBindings(state["m_Motion"], out bool complete);
                return !complete || channels.Any(resting.Shapes.Contains);
            }

            MotionWrites LayerBindings(YamlNode animatorLayer)
            {
                var bindings = new MotionWrites();
                foreach (long id in graph.Reachable(animatorLayer["m_StateMachine"]?.FileID ?? 0))
                    if (controller.Doc(id) is { ClassId: 1102 } state)
                    {
                        MotionBindings(state.Root?["m_Motion"], out bool complete, bindings);
                        bindings.Complete &= complete;
                    }
                return bindings;
            }

            (float Min, float Max)? ReadPlaybackParameter(string name, long blinkMachine, Dictionary<long, YamlNode> states,
                Dictionary<string, float> parameters)
            {
                if (name == null || parameterTypes.GetValueOrDefault(name) != 1) return null;
                (float Min, float Max)? values = parameters.TryGetValue(name, out float value) && float.IsFinite(value)
                    ? (value, value) : null;
                if (!layerBindings.Any(writes => writes.AnimatorParameters.Contains(name))) return values;
                if (graph.Reachable(blinkMachine).Any(id => controller.Doc(id)?.Root?["m_Conditions"]?.Items
                    .Any(condition => condition["m_ConditionEvent"]?.AsString() == name) == true)) return null;

                for (int i = 0; i < animatorLayers.Count; i++)
                {
                    var layer = animatorLayers[i];
                    float weight = i == 0 ? 1 : layer["m_DefaultWeight"]?.AsFloat(float.NaN) ?? 0;
                    if (weight == 0) continue;
                    var writes = layerBindings[i];
                    bool synced = (layer["m_SyncedLayerIndex"]?.AsInt() ?? -1) >= 0;
                    if (!writes.Complete || synced) values = null;
                    if (!writes.AnimatorParameters.Contains(name)) continue;

                    long machine = layer["m_StateMachine"]?.FileID ?? 0;
                    states.TryGetValue(machine, out var writer);
                    var clip = Clip(writer?["m_Motion"]);
                    var curve = clip?["m_FloatCurves"]?.Items.Where(curve => AnimatorParameter(curve) == name).Take(2).ToArray();
                    var written = weight is > 0 and <= 1 && !synced &&
                        (layer["m_Mask"]?.FileID ?? 0) == 0 && (layer["m_AvatarMask"]?.FileID ?? 0) == 0 &&
                        curve is { Length: 1 } && !graph.Reachable(machine).Any(id => controller.Doc(id)?.ClassId == 1101)
                        ? ReadParameterRange(writer, clip, curve[0]["curve"]?["m_Curve"]?.Items) : null;

                    if (i > 0 && layer["m_BlendingMode"]?.AsInt() == 1)
                    {
                        if (written is not { } additive || additive.Min != additive.Max ||
                            clip["m_AnimationClipSettings"]?["m_HasAdditiveReferencePose"]?.AsBool() == true) values = null;
                    }
                    else if (weight == 1) values = written;
                    else if (values is { } lower && written is { } upper &&
                        (lower.Min == lower.Max || upper.Min == upper.Max))
                        values = (lower.Min * (1 - weight) + upper.Min * weight, lower.Max * (1 - weight) + upper.Max * weight);
                    else values = null;
                }
                return values;
            }

            MotionWrites MotionBindings(YamlNode motion, out bool complete, MotionWrites bindings = null)
            {
                bindings ??= new MotionWrites();
                var active = new HashSet<(string, long)>();
                complete = VisitMotion(motion, controller, asset.Guid);
                return bindings;
                bool VisitMotion(YamlNode reference, UnityScene owner, string ownerGuid)
                {
                    if ((reference?.FileID ?? 0) == 0) return true;
                    var clip = Clip(reference);
                    foreach (var curve in clip?["m_FloatCurves"]?.Seq ?? new())
                    {
                        string attribute = curve["attribute"]?.AsString();
                        if (curve["path"]?.AsString() is not string path) continue;
                        int type = curve["classID"]?.AsInt() ?? 0;
                        if (AnimatorParameter(curve) is string parameter)
                            bindings.AnimatorParameters.Add(parameter);
                        else if (type == 137 && attribute?.StartsWith("blendShape.", StringComparison.Ordinal) == true)
                            bindings.Shapes.Add((path, attribute["blendShape.".Length..]));
                        else if (type == 137 && attribute == "m_Enabled" || type == 1 && attribute == "m_IsActive")
                        {
                            var keys = curve["curve"]?["m_Curve"]?.Seq;
                            bool staysShown = keys is { Count: > 0 } && keys.All(k => k["value"]?.AsFloat() == 1);
                            for (int i = 1; staysShown && i < keys.Count; i++)
                            {
                                float outgoing = keys[i - 1]["outSlope"]?.AsFloat(float.NaN) ?? 0;
                                float incoming = keys[i]["inSlope"]?.AsFloat(float.NaN) ?? 0;
                                staysShown = float.IsPositiveInfinity(outgoing) || float.IsPositiveInfinity(incoming) ||
                                    outgoing == 0 && incoming == 0;
                            }
                            (staysShown ? bindings.Shows : bindings.CanHide).Add((path, type == 1));
                        }
                    }
                    if (clip != null) return true;
                    // The VRChat SDK proxy_stand_still clip has only humanoid muscle curves.
                    // Unity packages may omit it; an included asset must still be inspected.
                    if (reference.FileID == 7400000 &&
                        reference.Guid?.Equals("91e5518865a04934b82b8aba11398609", StringComparison.OrdinalIgnoreCase) == true &&
                        package.ByGuid(reference.Guid)?.HasContent != true) return true;
                    if (reference.Guid != null)
                    {
                        var source = package.ByGuid(reference.Guid);
                        if (source?.HasContent != true || source.Extension is not (".asset" or ".controller")) return false;
                        owner = package.ReadScene(source); ownerGuid = source.Guid;
                    }
                    long id = reference.FileID.Value;
                    var tree = owner.Doc(id);
                    if (tree?.ClassId != 206 || !active.Add((ownerGuid, id))) return false;
                    bool resolved = true;
                    foreach (var child in tree.Root["m_Childs"]?.Seq ?? tree.Root["m_Children"]?.Seq ?? new())
                        resolved &= VisitMotion(child["m_Motion"], owner, ownerGuid);
                    active.Remove((ownerGuid, id));
                    return resolved;
                }
            }
        }
        foreach ((string preset, int index) in VrchatConstants.VisemeToVrcSlot())
        {
            if (unsupportedVisemes.Contains(index) || !visemes.TryGetValue(index, out var candidates) || candidates.Count != 1) continue;
            Shape shape = candidates.Single();
            // A proven FX binding is the effective assignment for this phoneme.
            // Keep the descriptor connection for phonemes with no driven pose.
            avatar.Visemes.RemoveAll(v => v.ResonitePreset == preset);
            avatar.Visemes.Add(new VrchatViseme { ResonitePreset = preset, MeshGameObjectPath = shape.Renderer,
                MeshGameObjectName = shape.Renderer.Split('/').Last(), BlendShapeName = shape.Name });
        }
        bool IsDescriptorFace(string path) => path != null && (path == avatar.VisemeRendererPath || path == avatar.EyelidRendererPath);
        bool MissingFaceChannel(string path, string shape) => IsDescriptorFace(path) && MissingChannel(path, shape);
        bool MissingChannel(string path, string shape)
        {
            if (!rendererChannels.TryGetValue(path, out var names))
            {
                var renderer = VrchatBlinkLoop.FindSourceRenderer(avatar, path);
                names = renderer?.SourcePath == null && renderer?.PrefabObjectKey == null ? null :
                    avatar.BlendShapeNamesFor(renderer.FbxGuid, renderer.RendererGameObjectName, renderer.PrefabObjectKey, renderer.SourcePath);
                rendererChannels[path] = names;
            }
            return names != null && !names.Contains(shape, StringComparer.Ordinal);
        }
        var selected = editorBlinks.PreferDescriptorFace(IsDescriptorFace) >= sdkBlinks.PreferDescriptorFace(IsDescriptorFace)
            ? editorBlinks : sdkBlinks;
        var (preferred, source) = selected.Loops.Count > 0 || selected.Exact.Count > 0 ? (selected.Loops, "Animator blink loop") :
            selected.States.Count > 0 ? (selected.States, "Animator blink states") :
            selected.ExpressionLoops.Count > 0 ? (selected.ExpressionLoops, "Animator expression default blink loop") :
            selected.Neutral.Count > 0 ? (selected.Neutral, "Animator neutral blink fallback") :
            (selected.Recovered, "Missing Animator motion: inferred blink from packaged pose");
        if (avatar.Blink == null && preferred.Count == 1)
        {
            var loop = preferred[0];
            if (preferred == selected.Neutral) avatar.BlinkFallbackSource = "neutral-pose";
            if (preferred == selected.Recovered) avatar.BlinkFallbackSource = "packaged-pose";
            avatar.Blink = loop.Bindings[0];
            avatar.AdditionalBlinks.AddRange(loop.Bindings.Skip(1));
            foreach (var entry in loop.InitialValues) avatar.BlinkInitialValues.Add(entry.Key, entry.Value);
            UniLog.Log(source + ": " + string.Join(", ", loop.Bindings.Select(b =>
                $"{b.MeshGameObjectPath}/{b.BlendShapeName} -> {b.Preset}")) +
                $"; {loop.InitialValues.Count} open/reset values. Animator timing and parameter gates are replaced by native blinking.");
        }
        else if (avatar.Blink == null && selected.Loops.Count == 0 && selected.Exact.Count == 1)
        {
            Shape shape = selected.Exact.Single();
            avatar.Blink = new VrchatBlink { MeshGameObjectPath = shape.Renderer,
                MeshGameObjectName = shape.Renderer.Split('/').Last(), BlendShapeName = shape.Name, BlendShapeIndex = -1 };
        }
        foreach (var entry in selected.InheritedDefaults)
            avatar.BlinkInitialValues.TryAdd(entry.Key, entry.Value);
        UniLog.Log($"Animator face bindings: {avatar.Visemes.Count} viseme(s), blink={avatar.Blink?.BlendShapeName ?? "(descriptor/none)"}");

        void RecordViseme(int index, List<Shape> shapes)
        {
            // Do not let an unsupported competing motion disappear from the ambiguity check.
            // A DirectVisemeDriver can represent only one full-weight shape per phoneme.
            if (shapes.Count != 1 || MathF.Abs(shapes[0].Peak - 100) >= 0.01f)
            {
                unsupportedVisemes.Add(index);
                return;
            }
            if (!visemes.TryGetValue(index, out var candidates)) visemes[index] = candidates = new();
            candidates.Add(shapes[0]);
        }

        YamlNode Clip(YamlNode motion)
        {
            string guid = motion?.Guid;
            if (guid == null) return null;
            string key = guid + ":" + motion.FileID;
            if (clips.TryGetValue(key, out var cached)) return cached;
            UnityAsset asset = package.ByGuid(guid);
            // SDK proxy_hands_idle contains only humanoid hand-muscle curves. Packages
            // commonly omit SDK assets. Recognize this exact missing reference, never
            // an arbitrary missing motion or a packaged asset reusing the same GUID.
            if (asset?.HasContent != true && motion.FileID == 7400000 &&
                guid.Equals("14980fc5fe40191418954549174fe63e", StringComparison.OrdinalIgnoreCase))
                return clips[key] = UnityYaml.ParseFlatDocument("m_FloatCurves: []");
            var document = asset?.HasContent == true && asset.Extension is ".anim" or ".asset"
                ? package.ReadScene(asset).Doc(motion.FileID ?? 7400000) : null;
            YamlNode clip = document?.ClassId == 74 ? document.Root : null;
            clips[key] = clip;
            return clip;
        }
    }

    private static string AnimatorParameter(YamlNode curve) => curve["classID"]?.AsInt() == 95 &&
        curve["path"]?.AsString() == "" ? curve["attribute"]?.AsString() : null;

    private static (float Min, float Max)? ReadParameterRange(YamlNode writer, YamlNode clip, IReadOnlyList<YamlNode> keys)
    {
        if (keys is not { Count: > 0 }) return null;
        var values = keys.Select(key => key["value"]?.AsFloat(float.NaN) ?? float.NaN).ToArray();
        if (values.Any(value => !float.IsFinite(value))) return null;
        float min = values.Min(), max = values.Max();
        var settings = clip["m_AnimationClipSettings"];
        if (min != max && (settings?["m_LoopTime"]?.AsBool() != true || VrchatBlinkLoop.PlaybackSpeed(writer) == 0)) return null;
        var times = keys.Select(key => key["time"]?.AsFloat(float.NaN) ?? float.NaN).ToArray();
        float start = settings?["m_StartTime"]?.AsFloat(float.NaN) ?? 0;
        float stop = settings?["m_StopTime"]?.AsFloat(float.NaN) ?? times[^1];
        if (min != max && (!float.IsFinite(start) || !float.IsFinite(stop) || stop <= start ||
            times[0] < start || times[^1] > stop)) return null;

        // The Bezier control points bound each Hermite segment. If all stay between
        // the keyed extrema, the same interval bounds playback and is swept each loop.
        for (int i = 1; i < keys.Count; i++)
        {
            float outgoing = keys[i - 1]["outSlope"]?.AsFloat(float.NaN) ?? 0;
            float incoming = keys[i]["inSlope"]?.AsFloat(float.NaN) ?? 0;
            if (min == max && outgoing == 0 && incoming == 0) continue;
            if (min == max && (float.IsPositiveInfinity(outgoing) || float.IsPositiveInfinity(incoming))) continue;
            if ((keys[i - 1]["weightedMode"]?.AsInt() & 2) == 2 || (keys[i]["weightedMode"]?.AsInt() & 1) == 1) return null;
            double third = ((double)times[i] - times[i - 1]) / 3;
            double leftControl = values[i - 1] + outgoing * third, rightControl = values[i] - incoming * third;
            if (!double.IsFinite(third) || third <= 0 || !(leftControl >= min && leftControl <= max &&
                rightControl >= min && rightControl <= max)) return null;
        }
        return (min, max);
    }

    private static Shape ExactBlink(YamlNode clip, Func<string, bool> includesRenderer = null,
        (float Min, float Max)? motionTime = null)
    {
        var shapes = ActiveShapes(clip, requireOpen: true, includesRenderer: includesRenderer, motionTime: motionTime);
        return shapes.Count == 1 && MathF.Abs(shapes[0].Peak - 100) < 0.01f &&
            string.Equals(shapes[0].Name, "blink", StringComparison.OrdinalIgnoreCase) ? shapes[0] : null;
    }

    private static List<Shape> ActiveShapes(YamlNode clip, bool requireConstant = false, bool requireOpen = false,
        Func<string, bool> includesRenderer = null, (float Min, float Max)? motionTime = null)
    {
        var result = new List<Shape>();
        foreach (YamlNode curve in clip?["m_FloatCurves"]?.Seq ?? new())
        {
            string attribute = curve["attribute"]?.AsString();
            string path = curve["path"]?.AsString();
            if (curve["classID"]?.AsInt() != 137 || attribute?.StartsWith("blendShape.", StringComparison.Ordinal) != true ||
                path == null || includesRenderer?.Invoke(path) == false) continue;
            var keys = curve["curve"]?["m_Curve"]?.Seq;
            // A looping closed-eye pose must not become a driver that opens the eyes.
            // Require an authored fully open value as well as the closed peak.
            if (requireOpen)
            {
                if (keys == null || keys.Count == 0) return new();
                keys = VrchatBlinkLoop.PlayedBlinkKeys(keys, clip["m_AnimationClipSettings"]);
                if (keys.Count == 0 || keys.Any(key => !float.IsFinite(key["value"]?.AsFloat(float.NaN) ?? float.NaN)) ||
                    MathF.Abs(keys.Min(key => key["value"].AsFloat())) >= 0.01f ||
                    motionTime is { } sweep && !VrchatBlinkLoop.MotionTimeReachesBlink(clip, keys, sweep)) return new();
            }
            if (requireConstant)
            {
                // Peak weights describe a blink, but a permanent viseme must retain its
                // value throughout the clip. Equal endpoints alone do not rule out a
                // tangent-driven excursion between keys (including on neutral curves).
                if (keys == null || keys.Count == 0) return new();
                float value = keys[0]["value"]?.AsFloat() ?? 0;
                if (!float.IsFinite(value) || keys.Any(key => (key["value"]?.AsFloat() ?? 0) != value)) return new();
                for (int i = 0; i + 1 < keys.Count; i++)
                    if ((keys[i]["outSlope"]?.AsFloat() ?? 0) != 0 ||
                        (keys[i + 1]["inSlope"]?.AsFloat() ?? 0) != 0) return new();
            }
            float peak = keys?.Select(key => key["value"]?.AsFloat() ?? 0).DefaultIfEmpty().Max() ?? 0;
            // Neutral curves are requirements too: prefab/FBX initial weights may
            // be nonzero. Keep every face curve
            // so the single-shape check rejects motions requiring additional resets.
            result.Add(new Shape(path, attribute["blendShape.".Length..], peak));
        }
        // A face driver cannot reproduce visibility authored alongside the shape.
        // Even constant enable curves may differ from the prefab's initial state.
        foreach (YamlNode curve in clip?["m_FloatCurves"]?.Seq ?? new())
        {
            string path = curve["path"]?.AsString();
            if (path == null) continue;
            string attribute = curve["attribute"]?.AsString();
            int classId = curve["classID"]?.AsInt() ?? 0;
            if (result.Any(shape =>
                (classId == 137 && attribute == "m_Enabled" && path == shape.Renderer) ||
                (classId == 1 && attribute == "m_IsActive" &&
                    (path.Length == 0 || path == shape.Renderer || shape.Renderer.StartsWith(path + "/", StringComparison.Ordinal)))))
                return new();
        }
        return result;
    }
}
