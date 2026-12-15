using System;

namespace ResoPon.Contracts
{
    [Serializable]
    public sealed class AvatarRenderer
    {
        public int Node;
        public int Mesh;
        public int[] Bones;
        public float[] Weights;
        public int[] Materials;
        public bool Enabled;
        public bool Skinned;
    }
}
