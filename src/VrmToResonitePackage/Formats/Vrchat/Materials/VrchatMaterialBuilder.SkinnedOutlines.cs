using Elements.Assets;
using Elements.Core;
using FrooxEngine;

namespace VrmToResonitePackage.Vrchat;

internal static partial class VrchatMaterialBuilder
{
    private readonly record struct OutlineUse(MeshRenderer Renderer, int Index, float NormalLength);

    private static void ApplySkinnedOutlineWidths(Slot root, Slot assets,
        IReadOnlyDictionary<Slot, float> importScales, IReadOnlyDictionary<XiexeToonMaterial, LilToonInfo> materials)
    {
        var uses = materials.Where(pair => pair.Value.OutlineVertexR2Width != 2 &&
                (pair.Value.IsLilToonLite || pair.Value.OutlineVectorTexGuid == null) &&
                pair.Value.LilToonShaderName?.Contains("lilToonTessellation", StringComparison.Ordinal) != true)
            .ToDictionary(pair => pair.Key, _ => new List<OutlineUse>());
        if (uses.Count == 0) return;
        foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>())
        {
            var assigned = new List<(XiexeToonMaterial material, int index)>();
            for (int i = 0; i < renderer.Materials.Count; i++)
                if (renderer.Materials[i] is XiexeToonMaterial material && uses.ContainsKey(material))
                    assigned.Add((material, i));
            if (assigned.Count == 0) continue;

            MeshX mesh = renderer.Mesh.Asset?.Data;
            float4x4?[] frames = null;
            List<(BlendShapeFrame frame, float factor)> morphFrames = null;
            // Editor meshes already use Unity units. Only imported meshes need a source scale.
            float sourceScale = 1;
            if (renderer is SkinnedMeshRenderer skin && mesh is { HasNormals: true, HasBoneBindings: true } &&
                mesh.BoneCount > 0 && skin.Bones.Count > 0 &&
                (importScales == null || importScales.TryGetValue(renderer.Slot, out sourceScale)))
            {
                if (float.IsFinite(sourceScale) && sourceScale > 0)
                {
                    morphFrames = ActiveMorphFrames(mesh, skin.BlendShapeWeights);
                    frames = new float4x4?[mesh.BoneCount];
                    for (int i = 0; i < frames.Length && i < skin.Bones.Count; i++)
                    {
                        Slot bone = skin.Bones[i];
                        if (bone != null && !bone.IsDestroyed)
                            frames[i] = root.GlobalToLocal * bone.LocalToGlobal * mesh.GetBone(i).BindPose;
                    }
                }
            }
            int lastSubmesh = -1;
            float length = 1f;
            foreach (var (material, index) in assigned)
            {
                if (morphFrames != null && mesh.SubmeshCount > 0)
                {
                    int submeshIndex = Math.Min(index, mesh.SubmeshCount - 1);
                    if (submeshIndex != lastSubmesh)
                        length = MeanSkinnedNormalLength(mesh, submeshIndex, frames, sourceScale, morphFrames) ?? 1f;
                    lastSubmesh = submeshIndex;
                }
                uses[material].Add(new(renderer, index, length));
            }
        }
        foreach (var (source, slots) in uses)
        {
            if (slots.Count == 0) continue;
            float width = source.OutlineWidth.Value;
            if (slots.All(slot => SameLength(slot.NormalLength, slots[0].NormalLength)))
            {
                float length = slots[0].NormalLength;
                if (!SameLength(length, 1f))
                {
                    source.OutlineWidth.Value = width * length;
                    UniLog.Log($"Skinned lilToon outline: {source.Slot.Name}, normal length={length:G8}, width={source.OutlineWidth.Value:G8}");
                }
                continue;
            }
            var variants = new List<(float length, XiexeToonMaterial material)>();
            foreach (var slot in slots)
            {
                float length = slot.NormalLength;
                if (SameLength(length, 1f)) continue;
                XiexeToonMaterial variant = variants.FirstOrDefault(entry => SameLength(entry.length, length)).material;
                if (variant == null)
                {
                    variant = source.Slot.Duplicate(assets).GetComponent<XiexeToonMaterial>();
                    variant.Slot.Name += $" (skin outline x{length:G6})";
                    variant.OutlineWidth.Value = width * length;
                    variants.Add((length, variant));
                }
                slot.Renderer.Materials[slot.Index] = variant;
            }
            foreach (var variant in variants)
                UniLog.Log($"Skinned lilToon outline: {variant.material.Slot.Name}, normal length={variant.length:G8}, width={variant.material.OutlineWidth.Value:G8}");
        }
    }

    private static bool SameLength(float a, float b) =>
        MathF.Abs(a - b) <= 0.0001f * MathF.Max(a, b);

    private static List<(BlendShapeFrame frame, float factor)> ActiveMorphFrames(
        MeshX mesh, IReadOnlyList<float> blendShapeWeights)
    {
        var morphFrames = new List<(BlendShapeFrame frame, float factor)>();
        for (int shapeIndex = 0; shapeIndex < mesh.BlendShapeCount && shapeIndex < blendShapeWeights.Count; shapeIndex++)
        {
            float weight = blendShapeWeights[shapeIndex];
            if (!float.IsFinite(weight)) return null;
            BlendShape shape = mesh.GetBlendShape(shapeIndex);
            if (!shape.HasNormals) continue;
            if (shape.FrameCount == 0) return null;
            for (int frameIndex = 0; frameIndex < shape.FrameCount; frameIndex++)
            {
                BlendShapeFrame frame = shape[frameIndex];
                if (!float.IsFinite(frame.Weight) ||
                    frameIndex > 0 && frame.Weight <= shape[frameIndex - 1].Weight ||
                    frame is DenseBlendShapeFrame dense &&
                    (dense.RawNormals is not { Length: var length } || length < mesh.VertexCount))
                    return null;
            }
            if (weight == 0 && shape[0].Weight >= 0) continue;
            int upper = 0;
            while (upper < shape.FrameCount - 1 && weight > shape[upper].Weight) upper++;
            float lowerWeight = upper == 0 ? 0 : shape[upper - 1].Weight;
            float span = shape[upper].Weight - lowerWeight;
            if (span == 0) return null;
            float fraction = (weight - lowerWeight) / span;
            if (!float.IsFinite(fraction)) return null;
            if (upper > 0 && fraction > 0 && fraction < 1)
                morphFrames.Add((shape[upper - 1], 1f - fraction));
            if (fraction != 0) morphFrames.Add((shape[upper], fraction));
        }
        return morphFrames;
    }

    private static float? MeanSkinnedNormalLength(MeshX mesh, int submeshIndex,
        IReadOnlyList<float4x4?> boneTransforms, float sourceScale,
        IReadOnlyList<(BlendShapeFrame frame, float factor)> morphFrames)
    {
        if (mesh.GetSubmesh(submeshIndex) is not TriangleSubmesh triangles || triangles.Count == 0 ||
            triangles.IndicieCount > triangles.RawIndicies.Length)
            return null;
        var seen = new bool[mesh.VertexCount];
        double total = 0;
        int count = 0;
        foreach (int vertex in triangles.RawIndicies.AsSpan(0, triangles.IndicieCount))
        {
            if ((uint)vertex >= seen.Length) return null;
            if (seen[vertex]) continue;
            seen[vertex] = true;
            float3 normal = mesh.GetNormal(vertex);
            foreach (var (frame, factor) in morphFrames)
                normal += frame.GetNormalDelta(vertex) * factor;
            if (!float.IsFinite(normal.x) || !float.IsFinite(normal.y) || !float.IsFinite(normal.z))
                return null;
            BoneBinding binding = mesh.RawBoneBindings[vertex];
            float3 skinned = float3.Zero;
            float weightSum = 0;
            for (int i = 0; i < 4; i++)
            {
                float weight = binding.GetWeight(i);
                if (!float.IsFinite(weight) || weight < 0) return null;
                if (weight == 0) continue;
                int bone = binding.GetBoneIndex(i);
                if ((uint)bone >= boneTransforms.Count || boneTransforms[bone] is not { } transform)
                    return null;
                skinned += transform.TransformVector(normal) * weight;
                weightSum += weight;
            }
            float magnitude = skinned.Magnitude;
            if (MathF.Abs(weightSum - 1f) > 0.01f || !float.IsFinite(magnitude))
                return null;
            if (magnitude == 0) continue;
            total += magnitude;
            count++;
        }
        if (count == 0) return null;
        float mean = (float)(total / count / sourceScale);
        return float.IsFinite(mean) && mean > 0 ? mean : null;
    }
}
