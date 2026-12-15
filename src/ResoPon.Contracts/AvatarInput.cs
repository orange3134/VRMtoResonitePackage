using System;
using System.Collections.Generic;

namespace ResoPon.Contracts
{
    // Unity's JsonUtility serializes fields. Keep the same field names on both sides.
    [Serializable]
    public sealed class AvatarInput
    {
        public List<AvatarNode> Nodes = new List<AvatarNode>();
        public List<AvatarRenderer> Renderers = new List<AvatarRenderer>();
        public List<AvatarMaterial> Materials = new List<AvatarMaterial>();
        public List<HumanBone> HumanBones = new List<HumanBone>();
        public AvatarDescriptor Descriptor;
        public AvatarPhysics Physics;
    }

    [Serializable]
    public sealed class AvatarNode
    {
        public string Name;
        public int Parent;
        public bool Active;
        public float[] Position;
        public float[] Rotation;
        public float[] Scale;
    }

    [Serializable]
    public struct HumanBone
    {
        public string Name;
        public int Node;
    }

    [Serializable]
    public sealed class AvatarDescriptor
    {
        public float[] ViewPosition;
        public bool EnableEyeLook;
        public int LeftEye = -1, RightEye = -1;
        public int LipSync;
        public int VisemeNode = -1;
        public string[] Visemes;
        public int EyelidNode = -1;
        public int BlinkIndex = -1;
        public List<AnimationAsset> Animations = new List<AnimationAsset>();
        public List<ControllerReference> Fx = new List<ControllerReference>();
        public List<ExpressionParameter> Parameters = new List<ExpressionParameter>();
    }

    [Serializable]
    public struct ControllerReference
    {
        public string Guid;
        public long FileId;
    }

    [Serializable]
    public struct AnimationAsset
    {
        public string Guid;
        public string Path;

        public static bool IsSupportedExtension(string extension)
        {
            var ext = extension?.ToLowerInvariant();
            return ext == ".controller" || ext == ".anim" || ext == ".asset" || ext == ".mask";
        }
    }

    [Serializable]
    public struct ExpressionParameter
    {
        public string Name;
        public int Type;
        public float Value;
    }
}
