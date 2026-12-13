using System;
using System.Collections.Generic;

namespace ResoPon.Contracts
{
    [Serializable]
    public sealed class AvatarPhysics
    {
        public List<AvatarPhysBone> Bones = new List<AvatarPhysBone>();
        public List<AvatarPhysBoneCollider> Colliders = new List<AvatarPhysBoneCollider>();
    }

    [Serializable]
    public sealed class AvatarPhysBone
    {
        public int Owner;
        public int Root = -1;
        public bool Enabled;
        public int[] IgnoreTransforms;
        public int[] Colliders;
        public int MultiChildType;
        public float Radius;
        public PhysBoneCurveKey[] RadiusCurve;
        public float[] EndpointPosition;
        public int LimitType;
        public float[] LimitRotation;
        public float MaxAngleX;
        public float Gravity;
        public string[] KeyedCurves;
    }

    [Serializable]
    public sealed class PhysBoneCurveKey
    {
        public float Time;
        public float Value;
        public float InSlope;
        public float OutSlope;
        public bool InStep;
        public bool OutStep;
        public float InWeight;
        public float OutWeight;
        public int WeightedMode;
    }

    [Serializable]
    public sealed class AvatarPhysBoneCollider
    {
        public int Owner;
        public int Root = -1;
        public bool Enabled;
        public int ShapeType;
        public bool InsideBounds;
        public float Radius;
        public float Height;
        public float[] Position;
        public float[] Rotation;
    }
}
