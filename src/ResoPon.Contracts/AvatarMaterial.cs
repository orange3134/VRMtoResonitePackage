using System;
using System.Collections.Generic;

namespace ResoPon.Contracts
{
    [Serializable]
    public sealed class AvatarMaterial
    {
        public string Name;
        public string Guid;
        public string Path;
        public string ShaderName;
        public string ShaderGuid;
        public string ShaderFile;
        public long ShaderFileId;
        public int RenderQueue;
        public string[] Keywords;
        public List<NumberProperty> Numbers = new List<NumberProperty>();
        public List<VectorProperty> Vectors = new List<VectorProperty>();
        public List<TextureProperty> Textures = new List<TextureProperty>();

        [Serializable]
        public struct NumberProperty
        {
            public string Name;
            public float Value;
        }

        [Serializable]
        public struct VectorProperty
        {
            public string Name;
            public float X, Y, Z, W;
        }

        [Serializable]
        public struct TextureProperty
        {
            public string Name;
            public AvatarTexture Image;
            public float ScaleX, ScaleY;
            public float OffsetX, OffsetY;
        }
    }

    [Serializable]
    public sealed class AvatarTexture
    {
        public string File;
        public string Name;
        public bool SRgb;
        public int AlphaUsage;
        public int WrapU, WrapV;
        public int FilterMode;
    }
}
