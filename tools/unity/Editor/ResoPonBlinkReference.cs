#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;

[Serializable]
internal sealed class ResoPonBlinkReference
{
    [Serializable]
    public sealed class Binding
    {
        public string path, shape, side;
        public int index;
    }

    public string status = "unverified", reason;
    public List<Binding> bindings = new List<Binding>();

    internal static ResoPonBlinkReference Capture(Transform root, List<Component> descriptors)
    {
        var result = new ResoPonBlinkReference();
        if (descriptors.Count != 1) return Unverified("Expected one avatar descriptor, found " + descriptors.Count);
        var descriptor = descriptors[0];
        var data = new SerializedObject(descriptor);
        var eyes = data.FindProperty("enableEyeLook");
        var settings = data.FindProperty("customEyeLookSettings");
        if (eyes == null || settings == null) return Unverified("SDK eye look settings unavailable");
        var facePaths = new HashSet<string>(StringComparer.Ordinal);
        void AddDescriptorFaceRenderer(SkinnedMeshRenderer skin)
        {
            if (skin != null && skin.transform.IsChildOf(root))
                facePaths.Add(AnimationUtility.CalculateTransformPath(skin.transform, root));
        }
        AddDescriptorFaceRenderer(data.FindProperty("VisemeSkinnedMesh")?.objectReferenceValue as SkinnedMeshRenderer);
        if (eyes.boolValue)
        {
            var type = settings.FindPropertyRelative("eyelidType");
            if (type == null || (type.intValue != 0 && type.intValue != 2))
                return Unverified("Eyelid mode outside blendshape comparison");
            if (type.intValue == 2)
            {
                var skin = settings.FindPropertyRelative("eyelidsSkinnedMesh")?.objectReferenceValue as SkinnedMeshRenderer;
                AddDescriptorFaceRenderer(skin);
                var indices = settings.FindPropertyRelative("eyelidsBlendshapes");
                if (indices == null || !indices.isArray || indices.arraySize == 0) return Unverified("SDK eyelid index unavailable");
                // The SDK stores blink, looking up and looking down in that order.
                int index = indices.GetArrayElementAtIndex(0).intValue;
                if (index != -1)
                {
                    if (skin == null || skin.sharedMesh == null || index < 0 || index >= skin.sharedMesh.blendShapeCount ||
                        !skin.transform.IsChildOf(root)) return Unverified("Configured eyelid renderer, mesh or index unavailable");
                    string path = AnimationUtility.CalculateTransformPath(skin.transform, root);
                    if (!UniqueRenderer(root, path)) return Unverified("Ambiguous eyelid renderer path: " + path);
                    result.bindings.Add(new Binding { path = path, shape = skin.sharedMesh.GetBlendShapeName(index),
                        index = index, side = "Combined" });
                    result.status = "captured";
                    return result;
                }
            }
        }

        var customized = data.FindProperty("customizeAnimationLayers");
        var layers = data.FindProperty("baseAnimationLayers");
        if (customized == null || layers == null || !layers.isArray) return Unverified("SDK animation layers unavailable");
        if (customized.boolValue)
        {
            for (int i = 0; i < layers.arraySize; i++)
            {
                var layer = layers.GetArrayElementAtIndex(i);
                var type = layer.FindPropertyRelative("type");
                if (type == null || type.enumValueIndex < 0 || type.enumValueIndex >= type.enumNames.Length)
                    return Unverified("SDK animation layer type unavailable");
                if (type.enumNames[type.enumValueIndex] != "FX") continue;
                var isDefault = layer.FindPropertyRelative("isDefault");
                if (isDefault == null) return Unverified("SDK FX layer settings unavailable");
                if (isDefault.boolValue) break;
                var fx = layer.FindPropertyRelative("animatorController")?.objectReferenceValue as RuntimeAnimatorController;
                if (fx == null) return Unverified("Custom FX controller unavailable");
                var expressionParameters = data.FindProperty("customExpressions")?.boolValue == true
                    ? data.FindProperty("expressionParameters")?.objectReferenceValue
                    : null;
                string error = result.SampleFx(root, descriptor.transform, fx, facePaths, expressionParameters);
                if (error != null) return Unverified(error);
                break;
            }
        }
        if (result.bindings.Count == 0)
        {
            foreach (var merge in descriptor.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (merge == null || !merge.enabled || merge.GetType().FullName != "nadena.dev.modular_avatar.core.ModularAvatarMergeAnimator" ||
                    merge.GetComponentsInParent<Transform>(true).Any(t => t.CompareTag("EditorOnly"))) continue;
                var source = new SerializedObject(merge);
                if (source.FindProperty("layerType")?.intValue == 5 && source.FindProperty("pathMode")?.intValue == 1 &&
                    (source.FindProperty("mergeAnimatorMode")?.intValue ?? 0) == 0 &&
                    source.FindProperty("animator")?.objectReferenceValue is RuntimeAnimatorController fx)
                    return Unverified("Unbaked Merge Animator FX was not sampled: " + fx.name);
            }
        }
        result.status = "captured";
        return result;
    }

    private static ResoPonBlinkReference Unverified(string reason) => new ResoPonBlinkReference { reason = reason };

    private static bool UniqueRenderer(Transform root, string path)
        => root.GetComponentsInChildren<SkinnedMeshRenderer>(true).Count(r =>
            AnimationUtility.CalculateTransformPath(r.transform, root) == path) == 1;

    private sealed class Signal
    {
        public SkinnedMeshRenderer renderer;
        public Binding binding;
        public bool opened;
        public int closedFrame, reopenedFrame;
        public int lastHiddenFrame;
        public readonly HashSet<(int Layer, AnimationClip Clip)> closureSources = new HashSet<(int, AnimationClip)>();
        public float minimum = float.PositiveInfinity, maximum = float.NegativeInfinity;
        public float Weight => renderer.GetBlendShapeWeight(binding.index);
        public bool Visible => renderer.enabled && renderer.gameObject.activeInHierarchy;
        public bool IsEyelid => Eyelid.IsMatch(binding.shape) || PairedEyelid.IsMatch(binding.shape) &&
            Left.IsMatch(binding.shape) != Right.IsMatch(binding.shape);

        public void Observe(int frame)
        {
            if (reopenedFrame != 0) return;
            if (!Visible)
            {
                opened = false;
                closedFrame = 0;
                closureSources.Clear();
                return;
            }
            float value = Weight;
            minimum = Mathf.Min(minimum, value);
            maximum = Mathf.Max(maximum, value);
            if (value <= 1f)
            {
                opened = true;
                if (closedFrame != 0) reopenedFrame = frame;
            }
            else if (opened && value >= 99f && closedFrame == 0) closedFrame = frame;
        }
    }

    private static readonly Regex Eyelid = new Regex(@"blink|brink|まばたき|瞬き|瞬目|eye[._ -]*close|^(?:(?:m[._ -]+)?face(?:[._ -]*shape)?\.)?close[._ -]*(?:lr|[lr])$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Left = new Regex(@"left|左|(?:^|[._ -])l(?:$|[._ -])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Right = new Regex(@"right|右|(?:^|[._ -])r(?:$|[._ -])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex PairedEyelid = new Regex(@"eye.*(?:lid|close)|(?:lid|close).*eye|目.*閉|閉.*目",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex EyeSide = new Regex(@"left|right|左|右|(^|[._ -])[lr](?=$|[._ -])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex LashRenderer = new Regex(@"(?:^|[._ -])(?:eye[._ -]?)?lash|eyelash|まつげ|まつ毛|睫毛",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private sealed class ParameterDriverHook : IDisposable
    {
        private readonly FieldInfo field;
        private readonly Delegate handler;
        private readonly Animator animator;
        private readonly AnimatorControllerPlayable controller;
        private readonly Dictionary<string, AnimatorControllerParameter> parameters =
            new Dictionary<string, AnimatorControllerParameter>(StringComparer.Ordinal);

        public ParameterDriverHook(Animator animator, AnimatorControllerPlayable controller)
        {
            this.animator = animator;
            this.controller = controller;
            for (int i = 0; i < controller.GetParameterCount(); i++)
            {
                var parameter = controller.GetParameter(i);
                parameters[parameter.name] = parameter;
            }
            var type = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("VRC.SDKBase.VRC_AvatarParameterDriver")).FirstOrDefault(t => t != null);
            field = type?.GetField("OnApplySettings", BindingFlags.Static | BindingFlags.Public);
            if (field == null) return;
            handler = Delegate.CreateDelegate(field.FieldType, this, GetType().GetMethod(nameof(OnApply)));
            field.SetValue(null, Delegate.Combine(field.GetValue(null) as Delegate, handler));
        }

        public void OnApply(StateMachineBehaviour behaviour, Animator active)
        {
            if (active != animator) return;
            var commands = new SerializedObject(behaviour).FindProperty("parameters");
            if (commands == null || !commands.isArray) return;
            for (int i = 0; i < commands.arraySize; i++)
            {
                var command = commands.GetArrayElementAtIndex(i);
                var type = command.FindPropertyRelative("type");
                var name = command.FindPropertyRelative("name");
                var value = command.FindPropertyRelative("value");
                // VRChat parameter-driver type 0 is Set. Other commands need their own semantics.
                if (type == null || type.intValue != 0 || name == null || value == null ||
                    !parameters.TryGetValue(name.stringValue, out var parameter)) continue;
                switch (parameter.type)
                {
                    case AnimatorControllerParameterType.Bool: controller.SetBool(parameter.nameHash, value.floatValue > 0.5f); break;
                    case AnimatorControllerParameterType.Int: controller.SetInteger(parameter.nameHash, Mathf.RoundToInt(value.floatValue)); break;
                    case AnimatorControllerParameterType.Float: controller.SetFloat(parameter.nameHash, value.floatValue); break;
                }
            }
        }

        public void Dispose()
        {
            if (field != null) field.SetValue(null, Delegate.Remove(field.GetValue(null) as Delegate, handler));
        }
    }

    private static void ApplyExpressionDefaults(AnimatorControllerPlayable controller, UnityEngine.Object expressionParameters)
    {
        if (expressionParameters == null) return;
        var parameters = new SerializedObject(expressionParameters).FindProperty("parameters");
        if (parameters == null || !parameters.isArray) return;
        var animatorParameters = Enumerable.Range(0, controller.GetParameterCount()).Select(controller.GetParameter)
            .ToDictionary(p => p.name, StringComparer.Ordinal);
        for (int i = 0; i < parameters.arraySize; i++)
        {
            var parameter = parameters.GetArrayElementAtIndex(i);
            var name = parameter.FindPropertyRelative("name")?.stringValue;
            if (string.IsNullOrEmpty(name) || !animatorParameters.TryGetValue(name, out var animatorParameter)) continue;
            var type = parameter.FindPropertyRelative("valueType");
            var defaultValue = parameter.FindPropertyRelative("defaultValue");
            if (type == null || defaultValue == null || type.enumValueIndex < 0 || type.enumValueIndex >= type.enumNames.Length) continue;
            float value = defaultValue.floatValue;
            if (float.IsNaN(value) || float.IsInfinity(value)) continue;
            switch (type.enumNames[type.enumValueIndex])
            {
                case "Bool" when animatorParameter.type == AnimatorControllerParameterType.Bool:
                    controller.SetBool(animatorParameter.nameHash, value != 0f);
                    break;
                case "Int" when animatorParameter.type == AnimatorControllerParameterType.Int &&
                    value >= int.MinValue && (double)value <= int.MaxValue:
                    controller.SetInteger(animatorParameter.nameHash, (int)value);
                    break;
                case "Float" when animatorParameter.type == AnimatorControllerParameterType.Float:
                    controller.SetFloat(animatorParameter.nameHash, value);
                    break;
            }
        }
    }

    private string SampleFx(Transform root, Transform descriptor, RuntimeAnimatorController fx, HashSet<string> facePaths,
        UnityEngine.Object expressionParameters)
    {
        var gates = ConnectedGates(fx).ToArray();
        var observedLidPaths = new HashSet<string>(StringComparer.Ordinal);
        string Sample(bool applySdkSettings)
        {
            string error = SampleFxPass(root, descriptor, fx, facePaths, observedLidPaths, applySdkSettings, expressionParameters, null);
            foreach (var gate in gates)
            {
                string gateError = SampleFxPass(root, descriptor, fx, facePaths, observedLidPaths, applySdkSettings, expressionParameters, gate);
                error = error ?? gateError;
            }
            return error;
        }
        string error = Sample(false);
        if (bindings.Count == 0)
        {
            string sdkError = Sample(true);
            error = error ?? sdkError;
        }
        foreach (var path in observedLidPaths)
            if (!UniqueRenderer(root, path)) return "Ambiguous eyelid renderer path: " + path;
        return bindings.Count != 0 ? null : error;
    }

    private sealed class ConnectedGate
    {
        public int layer, startup, closed, opened;
        public string parameter;
        public bool active;
    }

    private static IEnumerable<ConnectedGate> ConnectedGates(RuntimeAnimatorController runtime)
    {
        while (runtime is AnimatorOverrideController overrides) runtime = overrides.runtimeAnimatorController;
        if (!(runtime is AnimatorController fx)) yield break;
        var bools = new HashSet<string>(fx.parameters.Where(p => p.type == AnimatorControllerParameterType.Bool)
            .Select(p => p.name), StringComparer.Ordinal);
        var layers = fx.layers;
        for (int layer = 0; layer < layers.Length; layer++)
        {
            var paths = new Dictionary<AnimatorState, int>();
            var any = new Dictionary<AnimatorState, AnimatorStateTransition[]>();
            void Index(AnimatorStateMachine machine, string path, AnimatorStateTransition[] inherited)
            {
                var edges = inherited.Concat(machine.anyStateTransitions).ToArray();
                foreach (var child in machine.states)
                {
                    paths[child.state] = Animator.StringToHash(path + "." + child.state.name);
                    any[child.state] = edges;
                }
                foreach (var child in machine.stateMachines)
                    Index(child.stateMachine, path + "." + child.stateMachine.name, edges);
            }
            Index(layers[layer].stateMachine, layers[layer].name, Array.Empty<AnimatorStateTransition>());
            foreach (var startup in paths.Keys)
            foreach (var entry in startup.transitions)
            {
                var closed = entry.destinationState;
                if (entry.mute || entry.hasExitTime || closed == null || !paths.ContainsKey(closed) ||
                    !Eyelid.IsMatch(closed.name)) continue;
                foreach (var condition in entry.conditions)
                {
                    bool active = condition.mode == AnimatorConditionMode.If;
                    if ((!active && condition.mode != AnimatorConditionMode.IfNot) || !bools.Contains(condition.parameter)) continue;
                    bool Uses(AnimatorStateTransition edge, bool value) => !edge.mute && !edge.hasExitTime &&
                        edge.conditions.Any(c => c.parameter == condition.parameter &&
                        c.mode == (value ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot));
                    var exits = closed.transitions.Concat(any[closed]);
                    foreach (var opened in exits.Where(e => Uses(e, active)).Select(e => e.destinationState).Distinct())
                    {
                        if (opened == null || opened == closed || opened == startup || !paths.ContainsKey(opened)) continue;
                        var returns = opened.transitions.Concat(any[opened]);
                        if (returns.Any(e => e.destinationState == closed && Uses(e, active)) &&
                            returns.Any(e => e.destinationState == startup && Uses(e, !active)))
                            yield return new ConnectedGate { layer = layer, startup = paths[startup], closed = paths[closed],
                                opened = paths[opened], parameter = condition.parameter, active = active };
                    }
                }
            }
        }
    }

    private string SampleFxPass(Transform root, Transform descriptor, RuntimeAnimatorController fx,
        HashSet<string> facePaths, HashSet<string> observedLidPaths, bool applySdkSettings,
        UnityEngine.Object expressionParameters, ConnectedGate gate)
    {
        var sourceAnimator = descriptor.GetComponent<Animator>();
        if (sourceAnimator == null || !sourceAnimator.isActiveAndEnabled) return "Avatar Animator missing or inactive";
        string prefix = AnimationUtility.CalculateTransformPath(descriptor, root);
        var preview = EditorSceneManager.NewPreviewScene();
        try
        {
            var holder = new GameObject("Blink FX sample");
            SceneManager.MoveGameObjectToScene(holder, preview);
            var copy = UnityEngine.Object.Instantiate(descriptor.gameObject, holder.transform, false);
            var animator = copy.GetComponent<Animator>();
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            var signals = new List<Signal>();
            foreach (var skin in copy.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (skin.sharedMesh == null) continue;
                string relative = AnimationUtility.CalculateTransformPath(skin.transform, copy.transform);
                string path = prefix.Length == 0 ? relative : relative.Length == 0 ? prefix : prefix + "/" + relative;
                for (int i = 0; i < skin.sharedMesh.blendShapeCount; i++)
                {
                    string name = skin.sharedMesh.GetBlendShapeName(i);
                    signals.Add(new Signal { renderer = skin, binding = new Binding { path = path, shape = name, index = i } });
                }
            }
            var graph = PlayableGraph.Create("Blink FX");
            ParameterDriverHook drivers = null;
            try
            {
                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var controller = AnimatorControllerPlayable.Create(graph, fx);
                AnimationPlayableOutput.Create(graph, "FX", animator).SetSourcePlayable(controller);
                if (applySdkSettings)
                {
                    ApplyExpressionDefaults(controller, expressionParameters);
                    drivers = new ParameterDriverHook(animator, controller);
                }
                graph.Play();
                if (gate != null)
                    SampleConnectedGate(copy, graph, controller, gate, signals);
                else
                    SampleDefaultFx(copy, graph, controller, signals);
            }
            finally
            {
                drivers?.Dispose();
                graph.Destroy();
            }

            var cycles = signals.Where(s => s.reopenedFrame != 0).ToArray();
            var eyelids = cycles.Where(s => s.IsEyelid).ToArray();
            var lids = eyelids.Where(s => facePaths.Contains(s.binding.path)).ToArray();
            if (lids.Length == 0)
            {
                var otherRenderers = eyelids.Select(s => s.binding.path).Distinct().ToArray();
                if (otherRenderers.Length != 0)
                    return "Observed blink only outside descriptor facial renderers: " + string.Join(", ", otherRenderers);
                if (cycles.Length != 0) return "Unidentified blendshape completed an open-close-open cycle";
                if (signals.Any(s => s.IsEyelid && s.maximum - s.minimum > 1f))
                    return "Eyelid moved without an identified full closure and reopening";
                return null;
            }
            foreach (var lid in eyelids)
            {
                var b = lid.binding;
                bool left = Left.IsMatch(b.shape), right = Right.IsMatch(b.shape);
                b.side = left == right ? "Combined" : left ? "Left" : "Right";
            }
            bool HasMatchingOppositeLid(Signal lid) => lids.Any(other =>
                other.binding.side == (lid.binding.side == "Left" ? "Right" : "Left") &&
                (Eyelid.IsMatch(lid.binding.shape) || lid.renderer == other.renderer &&
                    EyeSide.Replace(lid.binding.shape, "$1*") == EyeSide.Replace(other.binding.shape, "$1*")) &&
                other.closedFrame == lid.closedFrame && other.reopenedFrame == lid.reopenedFrame);
            if (lids.Any(lid => lid.binding.side != "Combined" && !HasMatchingOppositeLid(lid)))
                return "Unpaired unilateral eyelid cycle";
            var companions = eyelids.Where(lash => !facePaths.Contains(lash.binding.path) && LashRenderer.IsMatch(lash.renderer.name) &&
                lids.Any(lid => lash.renderer.transform.parent == lid.renderer.transform.parent && lash.binding.side == lid.binding.side &&
                    lash.closedFrame == lid.closedFrame && lash.reopenedFrame == lid.reopenedFrame &&
                    lash.closureSources.Overlaps(lid.closureSources)));
            foreach (var lid in lids.Concat(companions).Select(s => s.binding))
            {
                observedLidPaths.Add(lid.path);
                if (!bindings.Any(b => b.path == lid.path && b.index == lid.index)) bindings.Add(lid);
            }
            return null;
        }
        finally { EditorSceneManager.ClosePreviewScene(preview); }
    }

    private static void SampleDefaultFx(GameObject copy, PlayableGraph graph, AnimatorControllerPlayable controller,
        List<Signal> signals)
    {
        const int sampleRate = 60;
        int frame = 0;
        var closing = new List<Signal>();
        var pulseTargets = new Dictionary<AnimationClip, HashSet<Signal>>();
        void SampleFrames(int count, bool observeCycles = false)
        {
            for (int step = 0; step < count; step++)
            {
                graph.Evaluate(1f / sampleRate);
                frame++;
                foreach (var signal in signals)
                    if (observeCycles)
                    {
                        signal.Observe(frame);
                        if (signal.closedFrame == frame && signal.IsEyelid) closing.Add(signal);
                    }
                    else if (!signal.Visible) signal.lastHiddenFrame = frame;
                if (closing.Count > 0)
                {
                    RecordClosureSources(controller, copy, signals, closing, pulseTargets);
                    closing.Clear();
                }
            }
        }
        SampleFrames(120 * sampleRate, observeCycles: true);
        for (int i = 0; i < controller.GetParameterCount(); i++)
        {
            var parameter = controller.GetParameter(i);
            if (parameter.name != "Face_Changing" || parameter.type != AnimatorControllerParameterType.Bool) continue;
            controller.SetBool(parameter.nameHash, false);
            SampleFrames(3 * sampleRate);
            int openFrame = frame;
            var open = signals.Where(s => s.lastHiddenFrame < openFrame &&
                s.IsEyelid && s.Weight <= 1f).ToArray();
            controller.SetBool(parameter.nameHash, true);
            SampleFrames(3 * sampleRate);
            var raised = ActiveClosedLids(copy, controller, open);
            int closedFrame = frame;
            controller.SetBool(parameter.nameHash, false);
            SampleFrames(3 * sampleRate);
            // Other FX layers may attenuate a fully closed authored eyelid pose.
            foreach (var lid in raised.Where(s => s.lastHiddenFrame < openFrame &&
                s.Weight <= 1f && s.reopenedFrame == 0))
            {
                lid.closedFrame = closedFrame;
                lid.reopenedFrame = frame;
            }
        }
    }

    private static void RecordClosureSources(AnimatorControllerPlayable controller, GameObject copy, List<Signal> signals,
        List<Signal> closing, Dictionary<AnimationClip, HashSet<Signal>> pulseTargets)
    {
        for (int layer = 0; layer < controller.GetLayerCount(); layer++)
        {
            if (layer != 0 && controller.GetLayerWeight(layer) <= 0) continue;
            foreach (var source in controller.GetCurrentAnimatorClipInfo(layer).Concat(controller.GetNextAnimatorClipInfo(layer)))
            {
                if (source.weight <= 0) continue;
                var clip = source.clip;
                if (!pulseTargets.TryGetValue(clip, out var targets))
                {
                    targets = new HashSet<Signal>();
                    foreach (var curve in AnimationUtility.GetCurveBindings(clip))
                    {
                        if (curve.type != typeof(SkinnedMeshRenderer) || !curve.propertyName.StartsWith("blendShape.", StringComparison.Ordinal)) continue;
                        var skin = AnimationUtility.GetAnimatedObject(copy, curve);
                        string shape = curve.propertyName.Substring("blendShape.".Length);
                        var lid = signals.FirstOrDefault(s => s.renderer == skin && s.binding.shape == shape);
                        if (lid == null || !lid.IsEyelid) continue;
                        var keys = AnimationUtility.GetEditorCurve(clip, curve).keys;
                        if (keys.Any(key => key.value <= 1f) && keys.Any(key => key.value >= 99f)) targets.Add(lid);
                    }
                    pulseTargets.Add(clip, targets);
                }
                foreach (var lid in closing)
                    if (targets.Contains(lid)) lid.closureSources.Add((layer, clip));
            }
        }
    }

    private static void SampleConnectedGate(GameObject copy, PlayableGraph graph, AnimatorControllerPlayable controller,
        ConnectedGate gate, List<Signal> signals)
    {
        const int rate = 60;
        for (int i = 0; i < 3 * rate; i++) graph.Evaluate(1f / rate);
        int State() => controller.GetCurrentAnimatorStateInfo(gate.layer).fullPathHash;
        if (State() != gate.startup || (gate.layer != 0 && controller.GetLayerWeight(gate.layer) <= 0)) return;
        var candidates = signals.Where(s => s.Visible && s.Weight <= 1f && s.IsEyelid).ToArray();
        if (candidates.Length == 0) return;
        foreach (var lid in candidates) lid.opened = true;
        var poses = new Dictionary<(AnimationClip, bool), HashSet<Signal>>();
        HashSet<Signal> Targets(AnimationClip clip, bool close)
        {
            if (poses.TryGetValue((clip, close), out var targets)) return targets;
            targets = new HashSet<Signal>();
            foreach (var binding in AnimationUtility.GetCurveBindings(clip))
            {
                if (binding.type != typeof(SkinnedMeshRenderer) || !binding.propertyName.StartsWith("blendShape.", StringComparison.Ordinal)) continue;
                var keys = AnimationUtility.GetEditorCurve(clip, binding).keys;
                if (keys.Length == 0 || !keys.All(k => close ? k.value >= 99f : k.value <= 1f)) continue;
                var skin = AnimationUtility.GetAnimatedObject(copy, binding);
                var shape = binding.propertyName.Substring("blendShape.".Length);
                foreach (var lid in candidates.Where(s => s.renderer == skin && s.binding.shape == shape)) targets.Add(lid);
            }
            poses.Add((clip, close), targets);
            return targets;
        }
        controller.SetBool(gate.parameter, gate.active);
        var repeated = new HashSet<Signal>();
        for (int frame = 1; frame <= 3 * rate; frame++)
        {
            graph.Evaluate(1f / rate);
            foreach (var lid in candidates.Where(s => !s.Visible))
            {
                lid.opened = false;
                lid.closedFrame = lid.reopenedFrame = 0;
                repeated.Remove(lid);
            }
            bool close = State() == gate.closed;
            if (!close && State() != gate.opened) continue;
            foreach (var clip in controller.GetCurrentAnimatorClipInfo(gate.layer))
            {
                if (clip.weight <= 0) continue;
                foreach (var lid in Targets(clip.clip, close))
                {
                    if (!lid.Visible) continue;
                    lid.minimum = Mathf.Min(lid.minimum, lid.Weight);
                    lid.maximum = Mathf.Max(lid.maximum, lid.Weight);
                    if (close && lid.opened && lid.Weight >= 99f)
                    {
                        if (lid.reopenedFrame != 0) repeated.Add(lid);
                        else if (lid.closedFrame == 0) lid.closedFrame = frame;
                    }
                    if (!close && lid.Weight <= 1f)
                    {
                        lid.opened = true;
                        if (lid.closedFrame != 0 && lid.reopenedFrame == 0) lid.reopenedFrame = frame;
                    }
                }
            }
            if (!close && repeated.Count > 0 && candidates.All(lid => lid.reopenedFrame == 0 || repeated.Contains(lid))) break;
        }
        controller.SetBool(gate.parameter, !gate.active);
        for (int i = 0; i < 3 * rate; i++) graph.Evaluate(1f / rate);
        bool returned = State() == gate.startup;
        foreach (var lid in candidates)
            if (!returned || !repeated.Contains(lid)) lid.reopenedFrame = 0;
    }

    private static HashSet<Signal> ActiveClosedLids(GameObject copy, AnimatorControllerPlayable controller, Signal[] open)
    {
        var closed = new HashSet<Signal>();
        for (int layer = 0; layer < controller.GetLayerCount(); layer++)
        {
            if (layer != 0 && controller.GetLayerWeight(layer) <= 0) continue;
            foreach (var clip in controller.GetCurrentAnimatorClipInfo(layer))
            {
                if (clip.weight <= 0 || !Eyelid.IsMatch(clip.clip.name)) continue;
                foreach (var curve in AnimationUtility.GetCurveBindings(clip.clip))
                {
                    if (curve.type != typeof(SkinnedMeshRenderer) || !curve.propertyName.StartsWith("blendShape.", StringComparison.Ordinal)) continue;
                    string shape = curve.propertyName.Substring("blendShape.".Length);
                    var target = AnimationUtility.GetAnimatedObject(copy, curve);
                    var lid = open.FirstOrDefault(s => s.renderer == target && s.binding.shape == shape && s.Weight > 1f);
                    if (lid == null) continue;
                    var keys = AnimationUtility.GetEditorCurve(clip.clip, curve).keys;
                    if (keys.Length > 0 && keys.All(k => k.value >= 99f)) closed.Add(lid);
                }
            }
        }
        return closed;
    }
}
#endif
