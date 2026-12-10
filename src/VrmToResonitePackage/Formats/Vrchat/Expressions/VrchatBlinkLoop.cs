using System.Text.RegularExpressions;
using VrmToResonitePackage.Expressions;
using VrmToResonitePackage.Unity;

namespace VrmToResonitePackage.Vrchat;

internal sealed partial class VrchatBlinkLoop
{
    public List<VrchatBlink> Bindings { get; } = new();
    public Dictionary<ExpressionBinding, float> InitialValues { get; } = new();
    public bool HasDescriptorFacePulse { get; private set; }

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

    internal static float PlaybackSpeed(YamlNode state, float? multiplier = null)
    {
        if (state == null || state["m_TimeParameterActive"]?.AsBool() == true) return 0;
        float speed = state["m_Speed"]?.AsFloat(float.NaN) ?? 1;
        if (state["m_SpeedParameterActive"]?.AsBool() == true) speed *= multiplier ?? 0;
        return float.IsFinite(speed) ? speed : 0;
    }

    public static VrchatBlinkLoop Read(YamlNode clip, Func<string, string, bool> preferredFaceChannel = null,
        (float Min, float Max)? motionTime = null, Func<ExpressionBinding, bool> allowsCompanion = null,
        float? sampleSpeed = 1)
    {
        if (clip?["m_AnimationClipSettings"]?["m_LoopTime"]?.AsBool() != true) return null;
        return (preferredFaceChannel == null ? null : ReadPulse(clip, null, preferredFaceChannel, motionTime, allowsCompanion, sampleSpeed)) ??
            ReadPulse(clip, null, motionTime: motionTime);
    }

    internal static float? SamplingSpeed(YamlNode state, float speed) =>
        state?["m_TimeParameterActive"]?.AsBool() == true || state?["m_CycleOffsetParameterActive"]?.AsBool() == true ||
        (state?["m_CycleOffset"]?.AsFloat(float.NaN) ?? 0) != 0 ? null : speed;

    public static VrchatBlinkLoop ReadExpressionDefault(YamlNode state, YamlNode clip, Func<string, bool> isDescriptorFace,
        Func<string, string, bool> missingChannel, out bool missingPulse)
    {
        missingPulse = false;
        var settings = clip?["m_AnimationClipSettings"];
        if (settings?["m_LoopTime"]?.AsBool() != true || !UsesUnshiftedPlayback(state) ||
            state["m_Mirror"]?.AsBool() == true || state["m_MirrorParameterActive"]?.AsBool() == true ||
            (settings["m_CycleOffset"]?.AsFloat(float.NaN) ?? 0) != 0) return null;

        ExpressionBinding eyelid = null;
        var bindings = new HashSet<ExpressionBinding>();
        foreach (var curve in clip["m_FloatCurves"]?.Seq ?? new())
        {
            string attribute = curve["attribute"]?.AsString();
            string path = curve["path"]?.AsString();
            if (curve["classID"]?.AsInt() != 137 || !isDescriptorFace(path) ||
                attribute?.StartsWith("blendShape.", StringComparison.Ordinal) != true) continue;
            string shape = attribute["blendShape.".Length..];
            if (!IsBlinkName(shape)) continue;

            var keys = curve["curve"]?["m_Curve"]?.Seq;
            var binding = new ExpressionBinding(path, shape);
            if (missingChannel(path, shape))
            {
                if (keys is { Count: > 0 } && SidePreset(shape) == "blink" && keys[0]["time"] != null &&
                    IsFullPulse(PlayedBlinkKeys(keys, settings))) missingPulse = true;
                continue;
            }
            if (!bindings.Add(binding) || keys == null || keys.Count == 0) return null;
            if (keys.All(key => key["value"]?.AsFloat(float.NaN) == 0 &&
                (key["inSlope"]?.AsFloat(float.NaN) ?? 0) == 0 && (key["outSlope"]?.AsFloat(float.NaN) ?? 0) == 0))
                continue;
            if (eyelid != null || SidePreset(shape) != "blink" || keys[0]["time"] == null ||
                !IsFullPulse(PlayedBlinkKeys(keys, settings))) return null;
            eyelid = binding;
        }

        return eyelid != null && !HasVisibilityCurves(clip, [eyelid]) ? FromOpenBindings(eyelid) : null;
    }

    private static bool IsFullPulse(List<YamlNode> keys) => keys.Count >= 3 &&
        keys[0]["value"]?.AsFloat(float.NaN) == 0 && keys[^1]["value"]?.AsFloat(float.NaN) == 0 &&
        keys.All(key => key["value"]?.AsFloat(float.NaN) is >= 0 and <= 100) &&
        keys.Any(key => key["value"]?.AsFloat(float.NaN) == 100);

    internal static bool MotionTimeReachesBlink(YamlNode clip, IReadOnlyList<YamlNode> keys, (float Min, float Max) sweep)
    {
        if (sweep.Min <= 0 && sweep.Max >= 1) return true;
        var settings = clip["m_AnimationClipSettings"];
        float start = settings?["m_StartTime"]?.AsFloat(float.NaN) ?? 0;
        float stop = settings?["m_StopTime"]?.AsFloat(float.NaN) ?? (clip["m_FloatCurves"]?.Items ?? [])
            .SelectMany(curve => curve["curve"]?["m_Curve"]?.Items ?? [])
            .Select(key => key["time"]?.AsFloat(float.NaN) ?? float.NaN).DefaultIfEmpty(float.NaN).Max();
        float duration = stop - start;
        if (!float.IsFinite(duration) || duration <= 0) return false;
        bool open = false, closed = false;
        foreach (var key in keys)
        {
            float normalized = ((key["time"]?.AsFloat(float.NaN) ?? float.NaN) - start) / duration;
            if (!(normalized >= sweep.Min && normalized <= sweep.Max)) continue;
            float weight = key["value"]?.AsFloat(float.NaN) ?? float.NaN;
            open |= MathF.Abs(weight) < 0.01f;
            closed |= MathF.Abs(weight - 100) < 0.01f;
        }
        return open && closed;
    }

    internal static List<YamlNode> PlayedBlinkKeys(List<YamlNode> keys, YamlNode settings)
    {
        if (settings?["m_StartTime"] == null && settings?["m_StopTime"] == null &&
            keys.All(key => key["time"] == null)) return keys;

        float start = settings?["m_StartTime"]?.AsFloat(float.NaN) ?? 0;
        float stop = settings?["m_StopTime"]?.AsFloat(float.NaN) ?? keys[^1]["time"]?.AsFloat(float.NaN) ?? float.NaN;
        if (!float.IsFinite(start) || !float.IsFinite(stop) || stop <= start) return [];
        int first = -1, last = -1;
        float previous = float.NegativeInfinity;
        for (int i = 0; i < keys.Count; i++)
        {
            float time = keys[i]["time"]?.AsFloat(float.NaN) ?? float.NaN;
            if (!float.IsFinite(time) || time <= previous) return [];
            previous = time;
            if (time < start || time > stop) continue;
            if (first < 0) first = i;
            last = i;
        }
        if (first < 0) return [];
        if (first == 0 && last == keys.Count - 1) return keys;
        if (keys[first]["value"]?.AsFloat(float.NaN) != 0 || keys[last]["value"]?.AsFloat(float.NaN) != 0 ||
            first > 0 && start < keys[first]["time"].AsFloat() && !HoldsOpen(keys[first - 1], keys[first]) ||
            last + 1 < keys.Count && stop > keys[last]["time"].AsFloat() && !HoldsOpen(keys[last], keys[last + 1]))
            return [];
        return keys.GetRange(first, last - first + 1);

        static bool HoldsOpen(YamlNode left, YamlNode right)
        {
            float outgoing = left["outSlope"]?.AsFloat(float.NaN) ?? 0;
            float incoming = right["inSlope"]?.AsFloat(float.NaN) ?? 0;
            return left["value"]?.AsFloat(float.NaN) == 0 && (float.IsPositiveInfinity(outgoing) ||
                float.IsPositiveInfinity(incoming) || outgoing == 0 && incoming == 0 && right["value"]?.AsFloat(float.NaN) == 0);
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

    private static VrchatBlinkLoop ReadPulse(YamlNode clip, string fallbackFacePath,
        Func<string, string, bool> preferredFaceChannel = null, (float Min, float Max)? motionTime = null,
        Func<ExpressionBinding, bool> allowsCompanion = null, float? sampleSpeed = null)
    {
        var result = new VrchatBlinkLoop();
        var curves = clip["m_FloatCurves"]?.Seq ?? new();
        var facePulses = new List<(VrchatBlink Blink, List<YamlNode> Keys)>();
        var otherCurves = new List<(ExpressionBinding Binding, List<YamlNode> Keys)>();
        foreach (var curve in curves)
        {
            string attribute = curve["attribute"]?.AsString(), path = curve["path"]?.AsString();
            if (curve["classID"]?.AsInt() != 137 || path == null ||
                attribute?.StartsWith("blendShape.", StringComparison.Ordinal) != true) continue;
            string name = attribute["blendShape.".Length..];
            var keys = curve["curve"]?["m_Curve"]?.Seq;
            if (preferredFaceChannel?.Invoke(path, name) == false)
            {
                if (IsBlinkName(name)) otherCurves.Add((new(path, name), keys));
                continue;
            }
            // A loop that also needs an unrelated face reset is not an eyelid-only motion.
            if (fallbackFacePath == null && !IsBlinkName(name)) return null;
            if (keys == null || keys.Count == 0) return null;
            if (keys.All(key => key["value"]?.AsFloat(float.NaN) == 0))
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
                var played = fallbackFacePath == null ? PlayedBlinkKeys(keys, clip["m_AnimationClipSettings"]) : keys;
                if (!IsFullPulse(played) || motionTime is { } sweep && !MotionTimeReachesBlink(clip, played, sweep) ||
                    fallbackFacePath != null &&
                    (path != fallbackFacePath || SidePreset(name) != "blink" ||
                     !(IsBlinkName(name) || name.Contains("eyelash", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("eyelid", StringComparison.OrdinalIgnoreCase)))) return null;
                var blink = new VrchatBlink
                {
                    MeshGameObjectPath = path, MeshGameObjectName = path.Split('/').Last(),
                    BlendShapeName = name, BlendShapeIndex = -1, Preset = SidePreset(name),
                };
                result.Bindings.Add(blink);
                if (preferredFaceChannel != null) facePulses.Add((blink, played));
            }
            if (!result.InitialValues.TryAdd(new(path, name), 0)) return null;
        }
        if (result.Bindings.Count == 0 || fallbackFacePath != null && result.Bindings.Count != 1) return null;
        if (HasVisibilityCurves(clip, result.InitialValues.Keys)) return null;
        bool binocular = result.Bindings.Any(b => b.Preset == "blink");
        bool paired = result.Bindings.Any(b => b.Preset == "blinkLeft") && result.Bindings.Any(b => b.Preset == "blinkRight");
        if (preferredFaceChannel != null)
        {
            if (!binocular && !paired) return null;
            result.HasDescriptorFacePulse = true;
            result.AddCompanionPulses(clip, facePulses, otherCurves, allowsCompanion, sampleSpeed);
        }
        if (binocular || !paired)
            foreach (var binding in result.Bindings) binding.Preset = "blink";
        return result;
    }

    private void AddCompanionPulses(YamlNode clip, List<(VrchatBlink Blink, List<YamlNode> Keys)> facePulses,
        List<(ExpressionBinding Binding, List<YamlNode> Keys)> otherCurves, Func<ExpressionBinding, bool> allowsCompanion,
        float? sampleSpeed)
    {
        var settings = clip["m_AnimationClipSettings"];
        if ((settings?["m_CycleOffset"]?.AsFloat(float.NaN) ?? 0) != 0) sampleSpeed = null;
        float start = settings?["m_StartTime"]?.AsFloat(float.NaN) ?? 0;
        float stop = settings?["m_StopTime"]?.AsFloat(float.NaN) ?? (clip["m_FloatCurves"]?.Items ?? [])
            .SelectMany(curve => curve["curve"]?["m_Curve"]?.Items ?? [])
            .Select(key => key["time"]?.AsFloat(float.NegativeInfinity) ?? float.NegativeInfinity)
            .DefaultIfEmpty(float.NegativeInfinity).Max();
        foreach (var curves in otherCurves.GroupBy(curve => curve.Binding))
        {
            if (curves.Count() != 1) continue;
            var (binding, keys) = curves.Single();
            int separator = binding.Path.LastIndexOf('/');
            string name = binding.Path[(separator + 1)..];
            if (keys == null || keys.Count == 0 || !LashRenderer.IsMatch(name)) continue;
            string parent = binding.Path[..(separator + 1)];
            string preset = SidePreset(binding.Shape);
            var played = PlayedBlinkKeys(keys, settings);
            if (!facePulses.Any(face => face.Blink.Preset == preset && face.Blink.MeshGameObjectPath.Length != 0 &&
                face.Blink.MeshGameObjectPath != binding.Path && face.Blink.MeshGameObjectPath.LastIndexOf('/') == separator &&
                face.Blink.MeshGameObjectPath.StartsWith(parent, StringComparison.Ordinal) &&
                UnityWeightedExpressionCurve.HasSynchronizedBlink(face.Keys, played, start, stop, sampleSpeed))) continue;
            if (HasVisibilityCurves(clip, [binding]) || allowsCompanion?.Invoke(binding) == false) continue;
            if (!InitialValues.TryAdd(binding, 0)) continue;
            Bindings.Add(new VrchatBlink { MeshGameObjectPath = binding.Path, MeshGameObjectName = name,
                BlendShapeName = binding.Shape, BlendShapeIndex = -1, Preset = preset });
        }
    }

    private static readonly Regex LashRenderer = new(@"(?:^|[._ -])(?:eye[._ -]?)?lash|eyelash|まつげ|まつ毛|睫毛",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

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

    internal static VrchatRendererMaterials FindSourceRenderer(VrchatAvatar avatar, string path)
    {
        var candidates = avatar.RendererMaterials.Where(renderer =>
            renderer.SourcePath != null
                ? UnityModelPath.Normalize(renderer.SourcePath) == UnityModelPath.Normalize(path)
                : path == renderer.RendererGameObjectName).Take(2).ToArray();
        return candidates.Length == 1 ? candidates[0] : null;
    }

    public static bool HasSerializedOpenWeight(VrchatAvatar avatar, ExpressionBinding binding)
    {
        var selected = FindSourceRenderer(avatar, binding.Path);
        if (selected == null) return false;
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
