#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEditor;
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
        void AddFace(SkinnedMeshRenderer skin)
        {
            if (skin != null && skin.transform.IsChildOf(root))
                facePaths.Add(AnimationUtility.CalculateTransformPath(skin.transform, root));
        }
        // A retained face reference can identify a possible accessory even when FX handles lip sync.
        AddFace(data.FindProperty("VisemeSkinnedMesh")?.objectReferenceValue as SkinnedMeshRenderer);
        if (eyes.boolValue)
        {
            var type = settings.FindPropertyRelative("eyelidType");
            if (type == null || (type.intValue != 0 && type.intValue != 2))
                return Unverified("Eyelid mode outside blendshape comparison");
            if (type.intValue == 2)
            {
                var skin = settings.FindPropertyRelative("eyelidsSkinnedMesh")?.objectReferenceValue as SkinnedMeshRenderer;
                AddFace(skin);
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
                string error = result.SampleFx(root, descriptor.transform, fx, facePaths);
                if (error != null) return Unverified(error);
                break;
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
        public float minimum = float.PositiveInfinity, maximum = float.NegativeInfinity;
        public float Weight => renderer.GetBlendShapeWeight(binding.index);

        public void Observe(int frame)
        {
            if (reopenedFrame != 0) return;
            if (!renderer.enabled || !renderer.gameObject.activeInHierarchy)
            {
                lastHiddenFrame = frame;
                opened = false;
                closedFrame = 0;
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

    private static readonly Regex Eyelid = new Regex(@"blink|brink|まばたき|瞬き|瞬目|eye[._ -]*close|close[._ -]*(?:lr|[lr])$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Left = new Regex(@"left|左|(?:^|[._ -])l(?:$|[._ -])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Right = new Regex(@"right|右|(?:^|[._ -])r(?:$|[._ -])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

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

    private string SampleFx(Transform root, Transform descriptor, RuntimeAnimatorController fx, HashSet<string> facePaths)
    {
        string editorError = SampleFxPass(root, descriptor, fx, facePaths, false);
        if (bindings.Count != 0) return null;
        string sdkError = SampleFxPass(root, descriptor, fx, facePaths, true);
        return bindings.Count != 0 ? null : editorError ?? sdkError;
    }

    private string SampleFxPass(Transform root, Transform descriptor, RuntimeAnimatorController fx,
        HashSet<string> facePaths, bool applyParameterDrivers)
    {
        var sourceAnimator = descriptor.GetComponent<Animator>();
        if (sourceAnimator == null || !sourceAnimator.isActiveAndEnabled) return "Avatar Animator missing or inactive";
        string prefix = AnimationUtility.CalculateTransformPath(descriptor, root);
        var preview = EditorSceneManager.NewPreviewScene();
        try
        {
            // Preserve the Animator avatar, masks, hierarchy and starting weights. Only the disposable copy is animated.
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
                if (applyParameterDrivers) drivers = new ParameterDriverHook(animator, controller);
                graph.Play();
                const int sampleRate = 60;
                int frame = 0;
                void SampleFrames(int count)
                {
                    for (int step = 0; step < count; step++)
                    {
                        graph.Evaluate(1f / sampleRate);
                        frame++;
                        foreach (var signal in signals) signal.Observe(frame);
                    }
                }
                SampleFrames(120 * sampleRate);
                for (int i = 0; i < controller.GetParameterCount(); i++)
                {
                    var parameter = controller.GetParameter(i);
                    if (parameter.name != "Face_Changing" || parameter.type != AnimatorControllerParameterType.Bool) continue;
                    controller.SetBool(parameter.nameHash, false);
                    SampleFrames(3 * sampleRate);
                    int openFrame = frame;
                    var open = signals.Where(s => s.lastHiddenFrame < openFrame &&
                        Eyelid.IsMatch(s.binding.shape) && s.Weight <= 1f).ToArray();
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
            finally
            {
                drivers?.Dispose();
                graph.Destroy();
            }

            var cycles = signals.Where(s => s.reopenedFrame != 0).ToArray();
            var lids = cycles.Where(s => Eyelid.IsMatch(s.binding.shape)).ToArray();
            var otherRenderers = lids.Select(s => s.binding.path).Where(p => !facePaths.Contains(p)).Distinct().ToArray();
            lids = lids.Where(s => facePaths.Contains(s.binding.path)).ToArray();
            if (lids.Length == 0)
            {
                if (otherRenderers.Length != 0)
                    return "Observed blink only outside descriptor facial renderers: " + string.Join(", ", otherRenderers);
                if (cycles.Length != 0) return "Unidentified blendshape completed an open-close-open cycle";
                if (signals.Any(s => Eyelid.IsMatch(s.binding.shape) && s.maximum - s.minimum > 1f))
                    return "Eyelid moved without an identified full closure and reopening";
                return null;
            }
            foreach (var lid in lids)
            {
                var b = lid.binding;
                if (!UniqueRenderer(root, b.path)) return "Ambiguous eyelid renderer path: " + b.path;
                bool left = Left.IsMatch(b.shape), right = Right.IsMatch(b.shape);
                b.side = left == right ? "Combined" : left ? "Left" : "Right";
            }
            // A unilateral expression is insufficient evidence of a bilateral blink.
            if (lids.Any(s => s.binding.side != "Combined" && !lids.Any(other =>
                other.binding.side == (s.binding.side == "Left" ? "Right" : "Left") &&
                other.closedFrame == s.closedFrame && other.reopenedFrame == s.reopenedFrame))) return "Unpaired unilateral eyelid cycle";
            bindings.AddRange(lids.Select(s => s.binding));
            return null;
        }
        finally { EditorSceneManager.ClosePreviewScene(preview); }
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
