using Elements.Assets;
using Elements.Core;
using FrooxEngine;

namespace VrmToResonitePackage.Vrchat;

internal static partial class VrchatMaterialBuilder
{
    private readonly record struct OutlineUse(MeshRenderer Renderer, int Index, float NormalLength);

    private static void ApplySkinnedOutlineWidths(Slot root, Slot assets, VrchatAvatar avatar,
        IReadOnlyDictionary<Slot, string> sources, IReadOnlyDictionary<XiexeToonMaterial, LilToonInfo> materials)
    {
        if (materials.Count == 0) return;
        var uses = materials.Where(pair => pair.Value.OutlineVertexR2Width != 2 && pair.Value.OutlineVectorTexGuid == null)
            .ToDictionary(pair => pair.Key, _ => new List<OutlineUse>());
        foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>())
        {
            var assigned = new List<(XiexeToonMaterial material, int index)>();
            for (int i = 0; i < renderer.Materials.Count; i++)
                if (renderer.Materials[i] is XiexeToonMaterial material && uses.ContainsKey(material))
                    assigned.Add((material, i));
            if (assigned.Count == 0) continue;

            MeshX mesh = renderer.Mesh.Asset?.Data;
            float4x4?[] frames = null;
            float sourceScale = 0;
            if (renderer is SkinnedMeshRenderer skin && mesh is { HasNormals: true, HasBoneBindings: true } &&
                mesh.BoneCount > 0 && skin.Bones.Count > 0 &&
                sources.TryGetValue(renderer.Slot, out string guid) && !string.IsNullOrEmpty(guid))
            {
                sourceScale = avatar.ImportScaleFor(guid);
                if (float.IsFinite(sourceScale) && sourceScale > 0)
                {
                    frames = new float4x4?[mesh.BoneCount];
                    for (int i = 0; i < frames.Length && i < skin.Bones.Count; i++)
                    {
                        Slot bone = skin.Bones[i];
                        if (bone != null && !bone.IsDestroyed)
                            frames[i] = root.GlobalToLocal * bone.LocalToGlobal * mesh.GetBone(i).BindPose;
                    }
                }
            }
            foreach (var (material, index) in assigned)
            {
                float length = frames != null && index < mesh.SubmeshCount
                    ? MeanSkinnedNormalLength(mesh, index, frames, sourceScale) ?? 1f : 1f;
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

    private static float? MeanSkinnedNormalLength(MeshX mesh, int submeshIndex,
        IReadOnlyList<float4x4?> boneTransforms, float sourceScale)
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
            if (MathF.Abs(weightSum - 1f) > 0.01f || !float.IsFinite(magnitude) || magnitude <= 0)
                return null;
            total += magnitude;
            count++;
        }
        if (count == 0) return null;
        float mean = (float)(total / count / sourceScale);
        return float.IsFinite(mean) && mean > 0 ? mean : null;
    }
}
