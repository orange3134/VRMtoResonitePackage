using System.Numerics;
using FrooxEngine;
using ResoPon.Contracts;
using VrmToResonitePackage.Vrchat;
using VrmToResonitePackage.Vrm;

namespace VrmToResonitePackage;

internal static class EditorPhysics
{
    internal static void Apply(AvatarPhysics physics, VrmModel model, Slot[] nodes)
    {
        var springs = new VrchatModelAdapter.Physics(model);
        foreach (var source in physics.Bones)
        {
            int root = source.Root == -1 ? source.Owner : source.Root;
            var bone = new VrchatPhysBone
            {
                RootBoneName = nodes[root].Name,
                Enabled = source.Enabled,
                Radius = source.Radius,
                Gravity = source.Gravity,
                IgnoreMultiChild = source.MultiChildType == 0
            };
            VrchatAvatarParser.ConfigurePhysBone(bone, source.RadiusCurve, new Vector3(source.EndpointPosition),
                source.LimitType, new Vector3(source.LimitRotation), source.MaxAngleX, source.KeyedCurves.Length != 0);
            var chain = springs.AddChain(bone, root, source.Owner == root ? null : source.Owner);
            chain.ExcludedRootNodes.AddRange(source.IgnoreTransforms.Distinct());

            foreach (int index in source.Colliders)
            {
                var shape = physics.Colliders[index];
                if (!shape.Enabled || shape.InsideBounds || shape.ShapeType is not (0 or 1)) continue;
                var collider = new VrchatPhysBoneCollider { Radius = shape.Radius, Offset = new Vector3(shape.Position) };
                if (shape.ShapeType == 1)
                {
                    var rotation = new Quaternion(new Vector3(shape.Rotation), shape.Rotation[3]);
                    collider.SetCapsule(collider.Offset, Vector3.Transform(Vector3.UnitY, rotation), shape.Height);
                }
                springs.AddCollider(chain, shape.Root == -1 ? shape.Owner : shape.Root, collider);
            }
        }
    }
}
