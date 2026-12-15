using System.Numerics;
using ResoPon.Contracts;
using VrmToResonitePackage.Vrchat;

namespace VrmToResonitePackage;

internal static class EditorPhysics
{
    internal static PhysBoneInput[] Read(AvatarPhysics physics, VrchatBoneTarget[] nodes)
    {
        VrchatBoneTarget Root(int id) => id < 0 ? null : nodes[id];
        var colliders = physics.Colliders.Select(c => new ColliderInput(nodes[c.Owner], Root(c.Root),
            c.Enabled, c.InsideBounds, c.ShapeType, c.Radius, c.Height, new Vector3(c.Position),
            new Quaternion(new Vector3(c.Rotation), c.Rotation[3]))).ToArray();
        return physics.Bones.Select(source =>
        {
            var bone = new PhysBoneInput
            {
                Owner = nodes[source.Owner],
                Root = Root(source.Root),
                Enabled = source.Enabled,
                Radius = source.Radius,
                Pull = source.Pull,
                Spring = source.Spring,
                Stiffness = source.Stiffness,
                Gravity = source.Gravity,
                GravityFalloff = source.GravityFalloff,
                Immobile = source.Immobile,
                MultiChildType = source.MultiChildType,
                RadiusCurve = source.RadiusCurve,
                Endpoint = new Vector3(source.EndpointPosition),
                LimitType = source.LimitType,
                LimitRotation = new Vector3(source.LimitRotation),
                MaxAngleX = source.MaxAngleX,
                HasOtherCurves = source.KeyedCurves.Length != 0
            };
            bone.Ignored.AddRange(source.IgnoreTransforms.Select(id => nodes[id]));
            bone.Colliders.AddRange(source.Colliders.Select(id => colliders[id]));
            return bone;
        }).ToArray();
    }
}
