using Elements.Core;
using VrmToResonitePackage.Vrm;

namespace VrmToResonitePackage.Vrchat;

/// <summary>
/// Converts a parsed <see cref="VrchatAvatar"/> to the <see cref="AvatarModel"/> that VRM and VRChat
/// share for rig and spring bone setup. Synthetic node and mesh indices preserve prefab and model
/// identities where available, alongside GameObject names, Animator paths and shape names and indices.
/// </summary>
public static class VrchatModelAdapter
{
    public static AvatarModel ToAvatarModel(VrchatAvatar avatar)
    {
        var model = new AvatarModel
        {
            Source = ModelSource.VrchatFbx,
            Title = avatar.Name,
            RigViewpoint = avatar.RigViewpoint,
            FxExpressions = avatar.Expressions,
            BaseExpressionInitialValues = avatar.BaseExpressionInitialValues,
            BlinkInitialValues = avatar.BlinkInitialValues,
        };

        foreach (var target in avatar.IndexedNodes)
        {
            model.NodeTargets.Add(model.NodeNames.Count, target);
            model.NodeNames.Add(target.Name);
            model.NodeMeshIndices.Add(-1);
        }
        if (avatar.IndexedNodes.Count > 0) model.MeshBindingRootPath = "";

        // Intern bone/mesh names into a synthetic node table (index -> name).
        var nodeIndexByName = new Dictionary<string, int>(StringComparer.Ordinal);
        int NodeFor(string name, VrchatBoneTarget target = null)
        {
            if (target?.NodeIndex is int node) return node;
            if (string.IsNullOrEmpty(name))
            {
                return -1;
            }
            bool prefabIdentity = target?.PrefabGuid != null && target.TransformFileId != 0;
            string key = prefabIdentity ? $"prefab:{target.PrefabGuid}:{target.TransformFileId}" :
                target?.FbxGuid != null ? $"fbx:{target.FbxGuid}:{target.Path ?? name}" : name;
            if (!nodeIndexByName.TryGetValue(key, out int index))
            {
                index = model.NodeNames.Count;
                model.NodeNames.Add(name);
                model.NodeMeshIndices.Add(-1);
                nodeIndexByName[key] = index;
                if (prefabIdentity || target?.FbxGuid != null) model.NodeTargets[index] = target;
            }
            return index;
        }

        // Humanoid bones.
        foreach ((string vrmBone, string boneName) in avatar.HumanBones)
        {
            var target = avatar.HumanBoneTargets.GetValueOrDefault(vrmBone)
                ?? (avatar.FbxGuid != null ? new VrchatBoneTarget(avatar.FbxGuid, boneName) : null);
            int node = NodeFor(boneName, target);
            if (node >= 0)
            {
                model.HumanBones[vrmBone] = node;
            }
        }
        // The descriptor may reference eye bones absent from, or different to, the humanoid map.
        if (avatar.LeftEyeBoneTarget?.NodeIndex != null || !string.IsNullOrEmpty(avatar.LeftEyeBoneName))
            model.HumanBones["leftEye"] = NodeFor(avatar.LeftEyeBoneName, avatar.LeftEyeBoneTarget);
        if (avatar.RightEyeBoneTarget?.NodeIndex != null || !string.IsNullOrEmpty(avatar.RightEyeBoneName))
            model.HumanBones["rightEye"] = NodeFor(avatar.RightEyeBoneName, avatar.RightEyeBoneTarget);

        // One synthetic mesh per face/eyelid GameObject that owns blendshapes.
        var meshIndexByGameObject = new Dictionary<(string Name, string Path, VrchatBoneTarget Target), int>();
        int MeshFor(string gameObjectName, string bindingPath, VrchatBoneTarget target)
        {
            gameObjectName ??= target?.Name;
            // A null/empty name (variant-of-FBX stripped mesh) maps to a mesh with no node hint, so
            // the blendshape resolver falls back to matching by name across every imported renderer.
            var key = (gameObjectName ?? "", bindingPath, target);
            if (!meshIndexByGameObject.TryGetValue(key, out int meshIndex))
            {
                meshIndex = meshIndexByGameObject.Count;
                if (bindingPath != null) model.MeshBindingPaths[meshIndex] = bindingPath;
                int node = avatar.IndexedNodes.Count > 0 ? target?.NodeIndex ?? -1 : NodeFor(gameObjectName, target);
                model.MeshToNodes[meshIndex] = node < 0 ? [] : [node];
                meshIndexByGameObject[key] = meshIndex;
            }
            return meshIndex;
        }

        if (avatar.ExpressionFaceTarget != null || avatar.ExpressionFacePath != null)
            model.ExpressionFaceMeshIndex = MeshFor(avatar.ExpressionFaceTarget?.Name,
                avatar.ExpressionFacePath, avatar.ExpressionFaceTarget);
        AddFace(avatar, model, MeshFor);

        var physics = new Physics(model);
        foreach (VrchatPhysBone pb in avatar.PhysBones)
        {
            int rootNode = NodeFor(pb.RootBoneName, pb.RootBoneTarget);
            if (rootNode < 0)
            {
                continue;
            }
            var chain = physics.AddChain(pb, rootNode, pb.ComponentOwner is { } owner ? NodeFor(owner.Name, owner) : null);
            foreach (var (ignoredBoneName, ignoredIndex) in pb.IgnoreBoneNames.Select((name, index) => (name, index)))
            {
                int ignoredNode = NodeFor(ignoredBoneName, pb.IgnoreBoneTargets.ElementAtOrDefault(ignoredIndex));
                if (ignoredNode >= 0 && !chain.ExcludedRootNodes.Contains(ignoredNode))
                {
                    chain.ExcludedRootNodes.Add(ignoredNode);
                }
            }
            // StaticColliders uses its referenced spheres even when their component is disabled.
            foreach (VrchatPhysBoneCollider collider in pb.EnabledColliders)
            {
                int node = NodeFor(collider.AttachBoneName, collider.AttachBoneTarget);
                if (node >= 0) physics.AddCollider(chain, node, collider);
            }
        }

        return model;
    }

    private static void AddFace(VrchatAvatar avatar, AvatarModel model, Func<string, string, VrchatBoneTarget, int> meshFor)
    {
        model.ExpressionVisemeNames.UnionWith(avatar.ExpressionVisemeNames);

        // Visemes (resolved by blendshape name on the viseme mesh).
        foreach (VrchatViseme viseme in avatar.Visemes)
        {
            int meshIndex = meshFor(viseme.MeshGameObjectName, viseme.MeshGameObjectPath, viseme.MeshTarget);
            var expression = new VrmExpression { Preset = viseme.ResonitePreset, Name = viseme.ResonitePreset };
            expression.Binds.Add(new VrmExpressionBind { MeshIndex = meshIndex, Target = new MorphTarget.Named(viseme.BlendShapeName), Weight = 1f,
                RequiredRendererName = viseme.RequireNamedRenderer ? viseme.MeshGameObjectName : null });
            model.Expressions.Add(expression);
        }

        // Blink (resolved by blendshape index on the eyelid mesh; VRChat stores an index, not a name).
        foreach (var sourceBlink in new[] { avatar.Blink }.Concat(avatar.AdditionalBlinks).Where(b => b != null))
        {
            string shapeName = sourceBlink.BlendShapeName;
            if (shapeName == null && sourceBlink.MeshGameObjectName != null &&
                avatar.FbxBlendShapeNames.TryGetValue(sourceBlink.MeshGameObjectName, out var shapes) &&
                sourceBlink.BlendShapeIndex >= 0 && sourceBlink.BlendShapeIndex < shapes.Count)
                shapeName = shapes[sourceBlink.BlendShapeIndex];
            var blink = model.Expressions.FirstOrDefault(e => e.Preset == sourceBlink.Preset);
            if (blink == null)
            {
                blink = new VrmExpression { Preset = sourceBlink.Preset, Name = sourceBlink.Preset };
                model.Expressions.Add(blink);
            }
            blink.Binds.Add(new VrmExpressionBind
            {
                MeshIndex = meshFor(sourceBlink.MeshGameObjectName, sourceBlink.MeshGameObjectPath, sourceBlink.MeshTarget),
                Target = shapeName != null ? new MorphTarget.Named(shapeName) : new MorphTarget.Indexed(sourceBlink.BlendShapeIndex),
                Weight = 1f,
            });
        }
    }

    private sealed class Physics(AvatarModel model)
    {
        private readonly Dictionary<(int Node, System.Numerics.Vector3 Center,
            System.Numerics.Vector3 Direction, float Height, float Radius), int> colliderIndices = new();

        internal VrmSpringChain AddChain(VrchatPhysBone pb, int rootNode, int? owner)
        {
            var chain = new VrmSpringChain
            {
                Name = pb.RootBoneName,
                Enabled = pb.Enabled,
                HitRadius = MathX.Max(0f, pb.Radius),
                BuildRadiusCurve = pb.BuildRadiusCurve,
                IgnoreMultiChild = pb.IgnoreMultiChild,
                AngleSegment = pb.AngleSegment,
                ComponentOwnerNode = owner,
                ComponentOwnerTemplate = pb.ComponentOwnerTemplate
            };
            chain.RootNodes.Add(rootNode);
            model.SpringChains.Add(chain);
            return chain;
        }

        internal void AddCollider(VrmSpringChain chain, int node, VrchatPhysBoneCollider collider)
        {
            var (center, direction, height) = collider.Geometry();
            var signature = (node, center, direction, height, collider.Radius);
            if (!colliderIndices.TryGetValue(signature, out int colliderIndex))
            {
                colliderIndex = model.SpringColliders.Count;
                model.SpringColliders.Add(new VrmSpringCollider
                {
                    NodeIndex = node,
                    Offset = center,
                    CapsuleDirection = direction,
                    CapsuleHeight = height,
                    Radius = collider.Radius,
                });
                colliderIndices[signature] = colliderIndex;
            }
            if (!chain.ColliderIndices.Contains(colliderIndex))
                chain.ColliderIndices.Add(colliderIndex);
        }
    }
}
