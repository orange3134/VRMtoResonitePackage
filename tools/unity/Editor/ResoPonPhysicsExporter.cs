#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using ResoPon.Contracts;
using UnityEngine;
#if VRC_SDK_VRCSDK3
using VRC.SDK3.Dynamics.PhysBone.Components;
#endif

internal static class ResoPonPhysicsExporter
{
    public static AvatarPhysics Export(GameObject root, Func<Transform, int> nodeId)
    {
        var physics = new AvatarPhysics();
#if VRC_SDK_VRCSDK3
        var indices = new Dictionary<Component, int>();
        foreach (var collider in root.GetComponentsInChildren<VRCPhysBoneCollider>(true))
        {
            int owner = nodeId(collider.transform);
            int target = nodeId(collider.rootTransform);
            if (owner < 0 || (collider.rootTransform != null && target < 0)) continue;
            indices.Add(collider, physics.Colliders.Count);
            var rotation = collider.rotation;
            physics.Colliders.Add(new AvatarPhysBoneCollider
            {
                Owner = owner,
                Root = target,
                Enabled = collider.enabled,
                ShapeType = (int)collider.shapeType,
                InsideBounds = collider.insideBounds,
                Radius = collider.radius,
                Height = collider.height,
                Position = Vector(collider.position),
                Rotation = new[] { rotation.x, rotation.y, rotation.z, rotation.w }
            });
        }

        foreach (var bone in root.GetComponentsInChildren<VRCPhysBone>(true))
        {
            int owner = nodeId(bone.transform);
            int target = nodeId(bone.rootTransform);
            if (owner < 0 || (bone.rootTransform != null && target < 0)) continue;
            var curves = new List<string>();
            void Track(string name, AnimationCurve curve)
            {
                if (curve != null && curve.length != 0) curves.Add(name);
            }
            Track(nameof(bone.maxAngleXCurve), bone.maxAngleXCurve);
            Track(nameof(bone.limitRotationXCurve), bone.limitRotationXCurve);
            Track(nameof(bone.limitRotationYCurve), bone.limitRotationYCurve);
            Track(nameof(bone.limitRotationZCurve), bone.limitRotationZCurve);
            Track(nameof(bone.pullCurve), bone.pullCurve);
            Track(nameof(bone.springCurve), bone.springCurve);
            Track(nameof(bone.stiffnessCurve), bone.stiffnessCurve);
            Track(nameof(bone.gravityCurve), bone.gravityCurve);
            Track(nameof(bone.gravityFalloffCurve), bone.gravityFalloffCurve);
            Track(nameof(bone.immobileCurve), bone.immobileCurve);
            Track(nameof(bone.maxStretchCurve), bone.maxStretchCurve);
            Track(nameof(bone.maxSquishCurve), bone.maxSquishCurve);
            Track(nameof(bone.stretchMotionCurve), bone.stretchMotionCurve);
            physics.Bones.Add(new AvatarPhysBone
            {
                Owner = owner,
                Root = target,
                Enabled = bone.enabled,
                IgnoreTransforms = bone.ignoreTransforms.Select(nodeId).Where(id => id >= 0).ToArray(),
                Colliders = bone.colliders.Where(c => c != null && indices.ContainsKey(c)).Select(c => indices[c]).ToArray(),
                MultiChildType = (int)bone.multiChildType,
                Radius = bone.radius,
                RadiusCurve = bone.radiusCurve?.keys.Select(Key).ToArray() ?? Array.Empty<PhysBoneCurveKey>(),
                EndpointPosition = Vector(bone.endpointPosition),
                LimitType = (int)bone.limitType,
                LimitRotation = Vector(bone.limitRotation),
                MaxAngleX = bone.maxAngleX,
                Pull = bone.pull,
                Spring = bone.spring,
                Stiffness = bone.stiffness,
                Gravity = bone.gravity,
                GravityFalloff = bone.gravityFalloff,
                Immobile = bone.immobile,
                KeyedCurves = curves.ToArray()
            });
        }
#endif
        return physics;
    }

#if VRC_SDK_VRCSDK3
    private static float[] Vector(Vector3 v) => new[] { v.x, v.y, v.z };

    // Unity represents a held segment with an infinite tangent. JSON only accepts finite numbers.
    private static PhysBoneCurveKey Key(Keyframe key) => new PhysBoneCurveKey
    {
        Time = key.time,
        Value = key.value,
        InStep = float.IsInfinity(key.inTangent),
        OutStep = float.IsInfinity(key.outTangent),
        InSlope = float.IsInfinity(key.inTangent) ? 0 : key.inTangent,
        OutSlope = float.IsInfinity(key.outTangent) ? 0 : key.outTangent,
        InWeight = key.inWeight,
        OutWeight = key.outWeight,
        WeightedMode = (int)key.weightedMode
    };
#endif
}
#endif
