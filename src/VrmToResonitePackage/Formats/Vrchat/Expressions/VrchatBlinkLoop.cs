using System.Text.RegularExpressions;
using VrmToResonitePackage.Expressions;
using VrmToResonitePackage.Unity;

namespace VrmToResonitePackage.Vrchat;

/// <summary>Resolves native eyelid bindings from Animator clips and state transitions.</summary>
internal sealed partial class VrchatBlinkLoop
{
    public List<VrchatBlink> Bindings { get; } = new();
    public Dictionary<ExpressionBinding, float> InitialValues { get; } = new();

    private static VrchatBlinkLoop FromOpenBindings(params ExpressionBinding[] bindings)
    {
        var loop = new VrchatBlinkLoop();
        foreach (var binding in bindings)
        {
            loop.Bindings.Add(new VrchatBlink
            {
                MeshGameObjectPath = binding.Path, MeshGameObjectName = binding.Path.Split('/').Last(),
                BlendShapeName = binding.Shape, BlendShapeIndex = -1, Preset = SidePreset(binding.Shape),
            });
            loop.InitialValues.Add(binding, 0);
        }
        return loop;
    }

    // Some avatars only hold a neutral face in their startup loop. A unique,
    // explicitly named binocular blink at zero can opt into native blinking.
    // Never treat arbitrary zero-valued expression helpers as eyelid bindings.
    public static VrchatBlinkLoop ReadNeutral(YamlNode clip)
    {
        if (clip?["m_AnimationClipSettings"]?["m_LoopTime"]?.AsBool() != true) return null;
        var result = new VrchatBlinkLoop();
        foreach (var curve in clip["m_FloatCurves"]?.Seq ?? new())
        {
            string attribute = curve["attribute"]?.AsString(), path = curve["path"]?.AsString();
            if (curve["classID"]?.AsInt() != 137 || path == null ||
                attribute?.StartsWith("blendShape.", StringComparison.Ordinal) != true) continue;
            var keys = curve["curve"]?["m_Curve"]?.Seq;
            if (keys == null || keys.Count == 0) return null;
            float value = keys[0]["value"]?.AsFloat() ?? float.NaN;
            if (!float.IsFinite(value) || keys.Any(k => (k["value"]?.AsFloat() ?? float.NaN) != value)) return null;
            for (int i = 0; i + 1 < keys.Count; i++)
                if ((keys[i]["outSlope"]?.AsFloat() ?? 0) != 0 || (keys[i + 1]["inSlope"]?.AsFloat() ?? 0) != 0)
                    return null;
            string name = attribute["blendShape.".Length..];
            if (value != 0 || !(name.Equals("blink", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("vrc.blink", StringComparison.OrdinalIgnoreCase) || name is "まばたき" or "瞬き" or "瞬目")) continue;
            result.Bindings.Add(new VrchatBlink { MeshGameObjectPath = path, MeshGameObjectName = path.Split('/').Last(),
                BlendShapeName = name, BlendShapeIndex = -1 });
            if (!result.InitialValues.TryAdd(new(path, name), 0)) return null;
        }
        return result.Bindings.Count == 1 && !HasVisibilityCurves(clip, result.InitialValues.Keys) ? result : null;
    }

    public static VrchatBlinkLoop Read(YamlNode clip)
    {
        if (clip?["m_AnimationClipSettings"]?["m_LoopTime"]?.AsBool() != true) return null;
        return ReadPulse(clip, null);
    }

    public static VrchatBlinkLoop ReadExpressionDefault(YamlNode state, YamlNode clip, string facePath)
    {
        var settings = clip?["m_AnimationClipSettings"];
        if (settings?["m_LoopTime"]?.AsBool() != true || !UsesUnshiftedPlayback(state) ||
            state["m_Mirror"]?.AsBool() == true || state["m_MirrorParameterActive"]?.AsBool() == true ||
            (settings["m_CycleOffset"]?.AsFloat(float.NaN) ?? 0) != 0) return null;

        float start = settings["m_StartTime"]?.AsFloat(float.NaN) ?? 0;
        ExpressionBinding eyelid = null;
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var curve in clip["m_FloatCurves"]?.Seq ?? new())
        {
            string attribute = curve["attribute"]?.AsString();
            if (curve["classID"]?.AsInt() != 137 || curve["path"]?.AsString() != facePath ||
                attribute?.StartsWith("blendShape.", StringComparison.Ordinal) != true) continue;
            string shape = attribute["blendShape.".Length..];
            if (!IsBlinkName(shape)) continue;

            var keys = curve["curve"]?["m_Curve"]?.Seq;
            if (!names.Add(shape) || keys == null || keys.Count == 0) return null;
            if (keys.All(key => key["value"]?.AsFloat(float.NaN) == 0 &&
                (key["inSlope"]?.AsFloat(float.NaN) ?? 0) == 0 && (key["outSlope"]?.AsFloat(float.NaN) ?? 0) == 0))
                continue;
            if (eyelid != null || SidePreset(shape) != "blink" || !IsFullPulse(keys)) return null;
            eyelid = new(facePath, shape);
        }

        return eyelid != null && !HasVisibilityCurves(clip, [eyelid]) ? FromOpenBindings(eyelid) : null;

        bool IsFullPulse(List<YamlNode> keys)
        {
            float first = keys[0]["time"]?.AsFloat(float.NaN) ?? float.NaN;
            float last = keys[^1]["time"]?.AsFloat(float.NaN) ?? float.NaN;
            float stop = settings["m_StopTime"]?.AsFloat(float.NaN) ?? last;
            if (keys.Count < 3 || !float.IsFinite(start) || !float.IsFinite(stop) || first < start || last > stop ||
                keys[0]["value"]?.AsFloat(float.NaN) != 0 || keys[^1]["value"]?.AsFloat(float.NaN) != 0) return false;

            float previous = float.NegativeInfinity;
            bool fullyClosed = false;
            foreach (var key in keys)
            {
                float time = key["time"]?.AsFloat(float.NaN) ?? float.NaN;
                float value = key["value"]?.AsFloat(float.NaN) ?? float.NaN;
                if (!float.IsFinite(time) || time <= previous || !float.IsFinite(value) || value < 0 || value > 100)
                    return false;
                fullyClosed |= value == 100;
                previous = time;
            }
            return fullyClosed;
        }
    }

    // Some packages omit the startup motion but include the source blink pose.
    // Require a blink-labelled state sharing that exact missing reference and a
    // unique matching clip in the controller's directory tree.
    public static VrchatBlinkLoop RecoverMissingMotion(UnityPackage package, UnityAsset controllerAsset,
        UnityScene controller, YamlNode machine, YamlNode motion, string facePath)
    {
        if (motion?.Guid == null || motion.FileID != 7400000 || package.ByGuid(motion.Guid) != null ||
            facePath == null) return null;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var child in machine?["m_ChildStates"]?.Seq ?? new())
        {
            var state = controller.Doc(child["m_State"]?.FileID ?? 0)?.Root;
            var reference = state?["m_Motion"];
            string name = state?["m_Name"]?.AsString();
            if (reference?.Guid != motion.Guid || reference.FileID != motion.FileID ||
                !(string.Equals(name, "blink", StringComparison.OrdinalIgnoreCase) ||
                  string.Equals(name, "brink", StringComparison.OrdinalIgnoreCase) || name is "まばたき" or "瞬き")) continue;
            names.Add(name);
            names.Add(name + "_base");
        }
        if (names.Count == 0) return null;
        string directory = controllerAsset.LogicalPath[..(controllerAsset.LogicalPath.LastIndexOf('/') + 1)];
        var candidates = package.ByExtension(".anim").Where(a =>
            a.LogicalPath.StartsWith(directory, StringComparison.OrdinalIgnoreCase) &&
            names.Contains(Path.GetFileNameWithoutExtension(a.LogicalPath))).Take(2).ToArray();
        if (candidates.Length != 1) return null;
        var clip = package.ReadAssetDocument(candidates[0].Guid, 7400000);
        return clip?.ClassId == 74 ? ReadPulse(clip.Root, facePath) : null;
    }

    private static VrchatBlinkLoop ReadPulse(YamlNode clip, string fallbackFacePath)
    {
        var result = new VrchatBlinkLoop();
        var curves = clip["m_FloatCurves"]?.Seq ?? new();
        foreach (var curve in curves)
        {
            string attribute = curve["attribute"]?.AsString(), path = curve["path"]?.AsString();
            if (curve["classID"]?.AsInt() != 137 || path == null ||
                attribute?.StartsWith("blendShape.", StringComparison.Ordinal) != true) continue;
            string name = attribute["blendShape.".Length..];
            // A loop that also needs an unrelated face reset is not an eyelid-only motion.
            if (fallbackFacePath == null && !IsBlinkName(name)) return null;
            var keys = curve["curve"]?["m_Curve"]?.Seq;
            if (keys == null || keys.Count == 0) return null;
            var values = keys.Select(k => k["value"]?.AsFloat() ?? float.NaN).ToArray();
            if (values.Any(v => !float.IsFinite(v) || v < 0 || v > 100) ||
                values[0] != 0 || values[^1] != 0) return null;
            if (values.All(v => v == 0))
            {
                // Equal endpoints with nonzero slopes can still move between keys.
                if (keys.Any(k => (k["inSlope"]?.AsFloat() ?? 0) != 0 ||
                    (k["outSlope"]?.AsFloat() ?? 0) != 0)) return null;
                // Unreferenced source poses commonly key the whole face at zero.
                // Only the moving eyelid supplies evidence for a native driver.
                if (fallbackFacePath != null) continue;
            }
            else
            {
                if (values.Max() != 100 || fallbackFacePath != null &&
                    (path != fallbackFacePath || SidePreset(name) != "blink" ||
                     !(IsBlinkName(name) || name.Contains("eyelash", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("eyelid", StringComparison.OrdinalIgnoreCase)))) return null;
                result.Bindings.Add(new VrchatBlink
                {
                    MeshGameObjectPath = path, MeshGameObjectName = path.Split('/').Last(),
                    BlendShapeName = name, BlendShapeIndex = -1, Preset = SidePreset(name),
                });
            }
            if (!result.InitialValues.TryAdd(new(path, name), 0)) return null;
        }
        if (result.Bindings.Count == 0 || fallbackFacePath != null && result.Bindings.Count != 1) return null;
        if (HasVisibilityCurves(clip, result.InitialValues.Keys)) return null;
        // Unlabelled, mixed, or one-sided sets still support ordinary binocular blinking.
        // Split only complete, unambiguous left/right sets (including eyelash helpers).
        if (result.Bindings.Any(b => b.Preset == "blink") ||
            !result.Bindings.Any(b => b.Preset == "blinkLeft") || !result.Bindings.Any(b => b.Preset == "blinkRight"))
            foreach (var binding in result.Bindings) binding.Preset = "blink";
        return result;
    }

    private static bool HasVisibilityCurves(YamlNode clip, IEnumerable<ExpressionBinding> bindings) =>
        (clip?["m_FloatCurves"]?.Seq ?? new()).Any(curve =>
        {
            string path = curve["path"]?.AsString(), attribute = curve["attribute"]?.AsString();
            if (path == null) return false;
            int type = curve["classID"]?.AsInt() ?? 0;
            return bindings.Any(b =>
                type == 137 && attribute == "m_Enabled" && path == b.Path ||
                type == 1 && attribute == "m_IsActive" &&
                    (path.Length == 0 || path == b.Path || b.Path.StartsWith(path + "/", StringComparison.Ordinal)));
        });

    public static bool HasSerializedOpenWeight(VrchatAvatar avatar, ExpressionBinding binding)
    {
        var candidates = avatar.RendererMaterials.Where(renderer =>
            renderer.SourcePath != null
                ? UnityModelPath.Normalize(renderer.SourcePath) == UnityModelPath.Normalize(binding.Path)
                : binding.Path == renderer.RendererGameObjectName).ToArray();
        if (candidates.Length != 1) return false;
        var selected = candidates[0];
        var names = avatar.BlendShapeNamesFor(selected.FbxGuid, selected.RendererGameObjectName,
            selected.PrefabObjectKey, selected.SourcePath);
        if (names == null) return false;
        int index = -1;
        for (int i = 0; i < names.Count; i++)
            if (names[i] == binding.Shape)
            {
                if (index >= 0) return false;
                index = i;
            }
        if (index < 0) return false;
        var weights = selected.InitialBlendShapes.Where(weight => weight.Index == index).ToArray();
        if (weights.Length == 1) return weights[0].Weight == 0;
        if (weights.Length != 0 || selected.FbxGuid == null || selected.SourcePath == null) return false;
        var source = new VrchatModelRendererReference(selected.FbxGuid, selected.SourcePath);
        if (!avatar.ModelBlendShapeNamesByPath.TryGetValue(source, out var sourceNames) ||
            index >= sourceNames.Count || sourceNames[index] != binding.Shape) return false;
        return !avatar.FbxBlendShapeDefaultWeights.TryGetValue(source, out var defaults) ||
            index < defaults.Count && defaults[index] == 0;
    }

    private static bool IsBlinkName(string name) =>
        name.Contains("blink", StringComparison.OrdinalIgnoreCase) || name.Contains("まばたき") ||
        name.Contains("瞬き") || name.Contains("瞬目");

    private static string SidePreset(string name)
    {
        bool left = name.Contains('左') || name.Contains("left", StringComparison.OrdinalIgnoreCase) ||
            Regex.IsMatch(name, @"(?:^|[_. -])L(?:$|[_. -])", RegexOptions.IgnoreCase);
        bool right = name.Contains('右') || name.Contains("right", StringComparison.OrdinalIgnoreCase) ||
            Regex.IsMatch(name, @"(?:^|[_. -])R(?:$|[_. -])", RegexOptions.IgnoreCase);
        return left == right ? "blink" : left ? "blinkLeft" : "blinkRight";
    }
}
