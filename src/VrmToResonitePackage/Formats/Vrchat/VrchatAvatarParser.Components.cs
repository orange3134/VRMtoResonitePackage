using Elements.Core;
using System.Numerics;

namespace VrmToResonitePackage.Vrchat;

public static partial class VrchatAvatarParser
{
    internal static VrchatAvatar Parse(VrchatAvatarInput input)
    {
        var avatar = input.Scene;
        ApplyHumanoid(avatar, input.Humanoid);
        var face = ApplyDescriptor(avatar, input.Descriptor);
        var fx = input.Fx;
        VrchatAnimatorFaceParser.ApplyFx(input.Assets, avatar, fx.Controllers, face.LipSync,
            avatar.Blink == null ? VrchatAnimatorDefaults.Defaults(fx.Parameters) : new());
        avatar.Expressions = VrchatExpressionParser.ParseFx(input.Assets, fx.Controllers, fx.ModularComponents);
        VrchatExpressionDefaults.KeepImportedBindings(avatar);
        if (avatar.BaseExpressionInitialValues.Count > 0)
            UniLog.Log($"Animator base expression defaults: {avatar.BaseExpressionInitialValues.Count} constant binding(s).");

        // An FX binding identifies a renderer by path. Only direct scene nodes can
        // be looked up this way, since prefab paths may be relative to a model.
        static VrchatBoneTarget Target(string path, AuthoredFaceRenderer primary, AuthoredFaceRenderer fallback) =>
            path == null ? null : path == primary?.BindingPath ? primary.Target :
            path == fallback?.BindingPath ? fallback.Target : null;
        foreach (var viseme in avatar.Visemes)
            viseme.MeshTarget ??= Target(viseme.MeshGameObjectPath, face.Mouth, face.Eyelids);
        foreach (var blink in avatar.AdditionalBlinks.Prepend(avatar.Blink))
            if (blink != null) blink.MeshTarget ??= Target(blink.MeshGameObjectPath, face.Eyelids, face.Mouth);

        ApplyPhysics(avatar, input.Physics);
        if (input.Prefab != null)
            FinishPrefab(input, (face.UseMouthForExpressions ? input.Descriptor.Mouth : input.Descriptor.Eyelids)?.Identity ?? default);
        return avatar;
    }

    private static void ApplyHumanoid(VrchatAvatar avatar, IReadOnlyList<HumanBoneInput> humanoid)
    {
        foreach (var bone in humanoid)
        {
            // The skeleton mapper already returns VRM roles, including the thumb remapping.
            string role = bone.Inferred ? bone.Role : VrchatConstants.NormalizeHumanName(bone.Role);
            if (role == null) continue;
            avatar.HumanBones[role] = bone.Target.Name;
            avatar.HumanBoneTargets[role] = bone.Target;
        }
        UniLog.Log($"ヒューマノイドボーンを {avatar.HumanBones.Count} 個取得しました。");
    }

    private static VrchatFaceDescriptor ApplyDescriptor(VrchatAvatar avatar, DescriptorInput input)
    {
        void Register(FaceRendererInput renderer)
        {
            if (renderer?.AnimationPath is not {} path || renderer.Channels == null) return;
            if (!avatar.DescriptorFaceChannels.TryAdd(path, renderer.Channels))
                avatar.DescriptorFaceChannels[path] = avatar.DescriptorFaceChannels[path].Union(renderer.Channels).ToArray();
        }
        Register(input.Mouth);
        Register(input.Eyelids);
        avatar.ViewPosition = input.ViewPosition;
        avatar.VisemeRendererPath = input.Mouth?.AnimationPath;
        avatar.EyelidRendererPath = input.Eyelids?.AnimationPath;
        avatar.UnresolvedBlinkRenderer = input.UnresolvedBlinkRenderer;
        int index = input.BlinkIndex;
        var channels = input.Eyelids?.Channels;
        // Prefab meshes may only expose the channel index until the FBX is imported.
        if (input.UnresolvedBlinkRenderer != null ||
            (input.Eyelids?.Renderer.Target?.NodeIndex != null && index >= channels.Count)) index = -1;
        var descriptor = new VrchatFaceDescriptor(input.LipSync, input.Mouth?.Renderer, input.Eyelids?.Renderer,
            input.LeftEye, input.RightEye, index, index < 0 ? null : channels?.ElementAtOrDefault(index));
        descriptor.Apply(avatar);
        bool same = input.Eyelids != null && (input.Mouth?.Identity is {} identity
            ? input.Eyelids.Identity == identity : descriptor.Mouth?.Target == descriptor.Eyelids?.Target);
        if (descriptor.IsExpressionVisemeRenderer(same))
            foreach (var shape in input.LipSync.Shapes)
                if (!string.IsNullOrEmpty(shape)) avatar.ExpressionVisemeNames.Add(shape);
        return descriptor;
    }

    private static void ApplyPhysics(VrchatAvatar avatar, IReadOnlyList<PhysBoneInput> inputs)
    {
        foreach (var source in inputs)
        {
            var root = source.Root ?? source.Owner;
            if (root == null) continue;
            var bone = new VrchatPhysBone
            {
                RootBoneTarget = root, RootBoneName = root.Name,
                ComponentOwner = source.Owner == root ? null : source.Owner,
                Enabled = source.Enabled,
                Radius = source.Radius,
                IgnoreMultiChild = source.MultiChildType == 0,
                Pull = source.Pull, Spring = source.Spring, Stiffness = source.Stiffness,
                Gravity = source.Gravity, GravityFalloff = source.GravityFalloff, Immobile = source.Immobile
            };
            ConfigurePhysBone(bone, source.RadiusCurve, source.Endpoint, source.LimitType,
                source.LimitRotation, source.MaxAngleX, source.HasOtherCurves);
            foreach (var ignored in source.Ignored)
            {
                bone.IgnoreBoneNames.Add(ignored.Name);
                bone.IgnoreBoneTargets.Add(ignored);
            }
            foreach (var shape in source.Colliders)
            {
                // DynamicBoneCollider cannot represent inverted collisions or planes.
                if (shape.InsideBounds || shape.ShapeType is not (0 or 1)) continue;
                var target = shape.Root ?? shape.Owner;
                if (target == null) continue;
                var collider = new VrchatPhysBoneCollider
                {
                    Enabled = shape.Enabled,
                    AttachBoneName = target.Name, AttachBoneTarget = target,
                    Radius = shape.Radius, Offset = shape.Position
                };
                if (shape.ShapeType == 1)
                    collider.SetCapsule(shape.Position, Vector3.Transform(Vector3.UnitY, shape.Rotation), shape.Height);
                bone.Colliders.Add(collider);
            }
            avatar.PhysBones.Add(bone);
        }
        if (inputs.Count > 0) UniLog.Log($"PhysBone を {inputs.Count} 個取得しました。");
    }
}
