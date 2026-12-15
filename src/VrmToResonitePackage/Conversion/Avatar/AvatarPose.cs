using Elements.Core;
using FrooxEngine;
using ResoPon.Contracts;
using Vector3 = System.Numerics.Vector3;
using Quaternion = System.Numerics.Quaternion;

namespace VrmToResonitePackage;

internal readonly record struct AvatarPose(float3 Position, floatQ Rotation, float3 Scale)
{
    internal static AvatarPose FromUnity(Vector3 position, Quaternion rotation, Vector3 scale,
        float parentUnits = 1, float scaleFactor = 1) =>
        new(new float3(position.X, position.Y, position.Z) / parentUnits,
            new floatQ(rotation.X, rotation.Y, rotation.Z, rotation.W),
            new float3(scale.X, scale.Y, scale.Z) * scaleFactor);

    internal static AvatarPose FromEditor(AvatarNode node) =>
        new(new float3(node.Position[0], node.Position[1], node.Position[2]),
            new floatQ(node.Rotation[0], node.Rotation[1], node.Rotation[2], node.Rotation[3]),
            new float3(node.Scale[0], node.Scale[1], node.Scale[2]));

    internal Slot Place(Slot parent, string name, Slot existing = null)
    {
        var slot = existing ?? parent.AddSlot(name);
        if (existing != null && parent != null && slot.Parent != parent) slot.Parent = parent;
        ApplyTo(slot);
        return slot;
    }

    internal void ApplyTo(Slot slot)
    {
        slot.LocalPosition = Position;
        slot.LocalRotation = Rotation;
        slot.LocalScale = Scale;
    }
}
