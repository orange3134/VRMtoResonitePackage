using System;
using System.Collections.Generic;

namespace ResoPon.Contracts
{
    // Unity's JsonUtility serializes fields. Keep the same field names on both sides.
    [Serializable]
    public sealed class AvatarInput
    {
        public List<AvatarAsset> Assets;
        public List<SceneObject> SceneObjects;
    }

    [Serializable]
    public sealed class AvatarAsset
    {
        public string Guid;
        public string LogicalPath;
        public string DiskPath;
    }

    [Serializable]
    public sealed class SceneObject
    {
        public int Id;
        public int Owner;
        public int Parent;
        public string Data;
        public string ScriptGuid;
        public long ScriptId;
        public List<SceneReference> References = new List<SceneReference>();
    }

    [Serializable]
    public sealed class SceneReference
    {
        public string Path;
        public int Target;
    }
}
