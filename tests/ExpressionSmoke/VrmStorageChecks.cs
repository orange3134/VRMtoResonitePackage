using System.Text;
using System.Text.Json.Nodes;
using VrmToResonitePackage.Vrm;

internal static class VrmStorageChecks
{
    public static void Run(string artifacts)
    {
        foreach (bool vrm1 in new[] { false, true })
        {
            var root = JsonNode.Parse("""
                {"asset":{"version":"2.0"},"buffers":[{"byteLength":156}],
                 "nodes":[{"translation":[-1,0,0]},{"translation":[1,0,0]}],
                 "skins":[{"joints":[0],"inverseBindMatrices":0},{"joints":[1],"inverseBindMatrices":0}],
                 "meshes":[{"primitives":[{"mode":0,"attributes":{"POSITION":1,"TANGENT":3},"targets":[{"POSITION":2,"TANGENT":2}]}]}],
                 "accessors":[{"bufferView":0,"type":"MAT4","componentType":5126,"count":1},
                  {"bufferView":1,"type":"VEC3","componentType":5126,"count":2,
                   "sparse":{"count":1,"indices":{"bufferView":2,"componentType":5121},"values":{"bufferView":3}}},
                  {"type":"VEC3","componentType":5126,"count":2,"min":[0,0,0],"max":[0.25,0,0],
                   "sparse":{"count":1,"indices":{"bufferView":2,"componentType":5121},"values":{"bufferView":4,"byteOffset":4}}},
                  {"bufferView":5,"type":"VEC4","componentType":5126,"count":2}],
                 "bufferViews":[{"buffer":0,"byteOffset":0,"byteLength":64},
                  {"buffer":0,"byteOffset":64,"byteLength":28,"byteStride":16},
                  {"buffer":0,"byteOffset":92,"byteLength":1},{"buffer":0,"byteOffset":96,"byteLength":12},
                  {"buffer":0,"byteOffset":108,"byteLength":16},{"buffer":0,"byteOffset":124,"byteLength":32}]}
                """);
            root["extensions"] = JsonNode.Parse(vrm1
                ? """{"VRMC_vrm":{"humanoid":{"humanBones":{"leftUpperLeg":{"node":0},"rightUpperLeg":{"node":1}}}}}"""
                : """{"VRM":{}}""");
            string input = Path.Combine(artifacts, $"storage-{(vrm1 ? 1 : 0)}.vrm");
            var binary = new byte[156];
            foreach (int offset in new[] { 0, 20, 40, 60 }) Put(offset, 1);
            Put(48, 0.75f); Put(64, 2); Put(80, 3); Put(96, 0.5f); Put(112, 0.25f);
            Put(124, 1); Put(136, -1); Put(140, 1); Put(152, 1);
            var (result, data, baked, mirrored) = Preprocess(input, root, binary);
            if (baked == vrm1 || mirrored != vrm1 || BitConverter.ToSingle(data, 48) != -0.75f)
                throw new Exception("Shared inverse bind matrix was not mirrored exactly once");
            if (vrm1 && (BitConverter.ToSingle(data, 64) != -2 || BitConverter.ToSingle(data, 80) != -3 ||
                BitConverter.ToSingle(data, 96) != -0.5f || BitConverter.ToSingle(data, 112) != -0.25f ||
                BitConverter.ToSingle(data, 124) != -1 || BitConverter.ToSingle(data, 136) != 1 ||
                BitConverter.ToSingle(data, 152) != -1 ||
                result["accessors"][2]["min"][0].GetValue<float>() != -0.25f))
                throw new Exception("Strided base or sparse replacement was not mirrored");

            void Put(int offset, float value) => BitConverter.TryWriteBytes(binary.AsSpan(offset), value);
        }
    }

    internal static (JsonNode Root, byte[] Binary, bool Baked, bool Mirrored) Preprocess(string input, JsonNode root, byte[] binary)
    {
        byte[] json = Encoding.UTF8.GetBytes(root.ToJsonString());
        int padded = (json.Length + 3) & ~3;
        using (var writer = new BinaryWriter(File.Create(input)))
        {
            writer.Write(0x46546C67); writer.Write(2); writer.Write(28 + padded + binary.Length);
            writer.Write(padded); writer.Write(0x4E4F534A); writer.Write(json);
            for (int i = json.Length; i < padded; i++) writer.Write((byte)' ');
            writer.Write(binary.Length); writer.Write(0x004E4942); writer.Write(binary);
        }
        string output = Path.ChangeExtension(input, ".glb");
        bool baked = GlbPreprocessor.CreateImportableGlb(input, output, out bool mirrored);
        using var stream = File.OpenRead(output);
        var result = JsonNode.Parse(VrmParser.ReadGlbJsonChunk(stream));
        using var reader = new BinaryReader(stream);
        int length = reader.ReadInt32();
        if (reader.ReadUInt32() != 0x004E4942 || length % 4 != 0 || stream.Length - stream.Position != length)
            throw new Exception("Invalid GLB binary chunk");
        return (result, reader.ReadBytes(length), baked, mirrored);
    }
}
