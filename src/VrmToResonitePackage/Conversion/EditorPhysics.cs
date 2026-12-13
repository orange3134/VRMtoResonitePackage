using System.Numerics;
using ResoPon.Contracts;
using VrmToResonitePackage.Vrchat;

namespace VrmToResonitePackage;

internal static class EditorPhysics
{
    internal static void Read(AvatarPhysics physics, VrchatAvatar avatar)
    {
        var nodes = avatar.IndexedNodes;
        foreach (var source in physics.Bones)
        {
            int root = source.Root == -1 ? source.Owner : source.Root;
            var bone = new VrchatPhysBone
            {
                RootBoneName = nodes[root].Name,
                RootBoneTarget = nodes[root],
                ComponentOwner = source.Owner == root ? null : nodes[source.Owner],
                Enabled = source.Enabled,
                Radius = source.Radius,
                Gravity = source.Gravity,
                IgnoreMultiChild = source.MultiChildType == 0
            };
            VrchatAvatarParser.ConfigurePhysBone(bone, source.RadiusCurve, new Vector3(source.EndpointPosition),
                source.LimitType, new Vector3(source.LimitRotation), source.MaxAngleX, source.KeyedCurves.Length != 0);
            avatar.PhysBones.Add(bone);
            foreach (int ignored in source.IgnoreTransforms)
            {
                bone.IgnoreBoneNames.Add(nodes[ignored].Name);
                bone.IgnoreBoneTargets.Add(nodes[ignored]);
            }

            foreach (int index in source.Colliders)
            {
                var shape = physics.Colliders[index];
                if (!shape.Enabled || shape.InsideBounds || shape.ShapeType is not (0 or 1)) continue;
                var target = nodes[shape.Root == -1 ? shape.Owner : shape.Root];
                var collider = new VrchatPhysBoneCollider
                {
                    AttachBoneName = target.Name, AttachBoneTarget = target,
                    Radius = shape.Radius, Offset = new Vector3(shape.Position)
                };
                if (shape.ShapeType == 1)
                {
                    var rotation = new Quaternion(new Vector3(shape.Rotation), shape.Rotation[3]);
                    collider.SetCapsule(collider.Offset, Vector3.Transform(Vector3.UnitY, rotation), shape.Height);
                }
                bone.Colliders.Add(collider);
            }
        }
    }
}
